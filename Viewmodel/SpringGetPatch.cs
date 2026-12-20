using SPT.Reflection.Patching;
using EFT.Animations;
using System;
using System.Reflection;
using UnityEngine;
using HarmonyLib;
using EFT;

namespace ViewmodelMod.Patches
{
    // Postfix on Spring.Get that adds four offset layers to the hands springs. The layers are added together and each
    // is advanced on its own: stance and ADS are eased with SmoothDamp (the time comes from SmoothTimeForSpeed), and
    // tac sprint, crouch and active aim are stepped as damped springs, with crouch using its own constants while
    // aiming. The result is Spring.Zero passed through unchanged, plus the layers, plus Spring.Current scaled by the
    // sway factor. Crouch follows the raw PoseLevel, so its target moves at once and the spring eases it the same way
    // in both directions. An active aim suppresses the crouch layer: the crouch targets go to zero and the crouch
    // offset eases back while the aim offset eases in.
    public sealed class SpringGetPatch : ModulePatch
    {
        // One layer offset: where it is, where it heads, and how fast it moves.
        private struct OffsetSpring
        {
            public Vector3 Value;
            public Vector3 Target;
            public Vector3 Velocity;

            // Advance Value toward Target with the exact damped-spring step.
            public void Step(DampedSpring spring) => Value = SpringStep(Value, Target, ref Velocity, spring);
            // Advance Value toward Target with a smooth-damp of the given time.
            public void Ease(float smoothTime, float dt) => Value = Vector3.SmoothDamp(Value, Target, ref Velocity, smoothTime, Mathf.Infinity, dt);
            // Drop the motion, keeping the position.
            public void Stop() => Velocity = Vector3.zero;
            // True when Value is within eps (squared distance) of Target.
            public bool Reached(float eps) => (Value - Target).sqrMagnitude < eps;
            // True when Value has reached Target and the motion has died down.
            public bool AtRest(float eps, float veps) => Reached(eps) && Velocity.sqrMagnitude < veps;
        }

        // Inputs seen at the last full update, plus the pose id and the seeded flag.
        private struct StanceInputs
        {
            // Aim state acted on at the last full update.
            public bool Aiming;
            // Holding-firearm state acted on at the last full update.
            public bool Armed;
            // Armed and the pose layer holds a pose other than 0.
            public bool Posed;
            // True once the stance offsets were seeded from a first target.
            public bool Seeded;
            // Pose id at the last pose check.
            public byte Pose;
            // True when any of the three inputs differs from the recorded ones.
            public bool Changed(bool aiming, bool armed, bool posed) => aiming != Aiming || armed != Armed || posed != Posed;
            // Remember the three inputs.
            public void Record(bool aiming, bool armed, bool posed) { Aiming = aiming; Armed = armed; Posed = posed; }
        }
        private static StanceInputs _lastInputs;

        // The shoulder push that plays on aim-in and on a pose change at the hip.
        private static AimPush _aimPush;

        // Ensures targets and SmoothDamps run exactly once per frame.
        private static int _lastSmoothDampFrame = -1;

        // Layer 0: stance and ADS.
        private static OffsetSpring _stanceRot;
        private static OffsetSpring _stancePos;
        private static OffsetSpring _throwRot;

        // Layer 1: tac sprint offset.
        private static bool    _tacSprintOffsetDirty = true;
        private static bool    _cachedTacEnabled      = false;
        // Precomputed spring constants for Layer 1 (derived from speed + damping ratio in rebuild)
        private static float   _cachedTacStiffness    = 0f;
        private static float   _cachedTacDampCoeff    = 0f;
        // Separate damping coefficient applied only during the stamina-out tac sprint to normal sprint handoff. It
        // has the same stiffness as above so the timing matches; only the damping ratio differs.
        private static float   _cachedTacExitDampCoeff = 0f;
        private static Vector3 _cachedTacRotation     = Vector3.zero;
        private static Vector3 _cachedTacPosition     = Vector3.zero;

        private static OffsetSpring _tacRot;
        private static OffsetSpring _tacPos;

        // Handoff state for the stamina-out tac sprint to normal sprint transition. When stamina runs out and the
        // player keeps sprinting, tac sprint flips off while normal sprint engages; the tac sprint layer then uses its
        // handoff damping ratio for a short window so the gun drops into the normal running pose.
        private static bool  _prevTacSprintingForTransition = false;
        private static float _tacToNormalTransitionTimer    = -1f;
        private const float  TAC_TO_NORMAL_TRANSITION_WINDOW = 0.4f;

        // Layer 2: crouch offset.
        private static bool    _crouchValuesDirty       = true;
        private static bool    _cachedCrouchEnabled     = false;
        // Normal spring constants (hip-fire / non-ADS)
        private static float   _cachedCrouchStiffness   = 0f;
        private static float   _cachedCrouchDampCoeff   = 0f;
        // ADS spring constants — overdamped, faster, no oscillation so scope stays on target
        private static float   _cachedCrouchADSStiffness = 0f;
        private static float   _cachedCrouchADSDampCoeff = 0f;
        private static Vector3 _cachedCrouchRotation    = Vector3.zero;
        private static Vector3 _cachedCrouchPosition    = Vector3.zero;

        private static OffsetSpring _crouchRot;
        private static OffsetSpring _crouchPos;

        // Layer 3: active aim offset.
        private static bool    _bracedValuesDirty      = true;
        private static bool    _cachedBracedEnabled    = false;
        // Precomputed spring constants for Layer 3; smooth time kept for scalar sway SmoothDamp
        private static float   _cachedBracedStiffness  = 0f;
        private static float   _cachedBracedDampCoeff  = 0f;
        private static float   _cachedBracedSmoothTime = 0f;
        private static float   _cachedRotSwayReduction = 1f;
        private static float   _cachedPosSwayReduction = 0f;
        // ProceduralWeaponAnimation.LeftStance is the bool that requests left-shoulder mode. It is a public get/set
        // property, so it is accessed directly, which avoids reflection in a per-frame path. InLeftStance (read-only,
        // curve-based) reflects whether the animation is actually blended in; LeftStance is what cancels the request.
        private static bool    _cachedDisableLeftShoulder = true;
        private static Vector3 _cachedBracedRotation  = Vector3.zero;
        private static Vector3 _cachedBracedPosition  = Vector3.zero;

        private static bool    _isBraced             = false;
        private static OffsetSpring _bracedRot;
        private static OffsetSpring _bracedPos;
        // Progress of the active aim fade, 0..1, for BracedPoseWeight when the configured pose is zero.
        private static PoseProgress _bracedProgress;
        private static bool _bracedProgressOn;

        // Braced state change tracking — used to reset crouch velocities on transition
        // to prevent overshoot when the crouch layer is suppressed mid-motion.
        private static bool    _prevIsBraced           = false;

        // Active aim settle. On the rising edge of _isBraced the target position briefly bumps forward (a decaying
        // sine curve) so the spring chases it and the gun drops into the configured active aim pose. A separate
        // one-shot head pitch impulse fires when the timer reaches the fraction of the window set by "Active aim
        // settle: dip timing", after the forward peak, so the head catches up to the gun motion. The jab is applied
        // on weapon-local Y, because local Y is forward/back depth in world space (the weapon root has X = 270
        // degrees); local Z is up/down in world.
        private static bool  _bracedSettleActive        = false;
        private static float _bracedSettleTimer         = 0f;
        private static bool  _bracedSettleImpulseFired  = false;
        private const float  BRACED_SETTLE_DURATION     = 0.30f;   // total motion window (s)
        // Settle bump and head dip at "Active aim settle strength" 1.
        private const float SETTLE_JAB_M = -0.2f, SETTLE_HEAD_DIP_DEG = 0.2f;
        // Aim state tracking for crouch layer — zero crouch velocity on aim-state change
        // to prevent momentum carry-over between normal and ADS spring constants.
        private static bool    _prevAimingForCrouch    = false;

        // Mirrors of the RMB gesture service (hybrid aiming).
        private static bool  _rmbIsInActiveAims  = false;
        // Tap-ADS sustain: true while the service maintains ADS from a tap decision.
        private static bool  _tapADSActive       = false;

        // Sway factors — separately SmoothDamped for rot and pos springs
        private static float _currentRotSwayFactor  = 1f;
        private static float _rotSwayFactorVelocity = 0f;
        private static float _currentPosSwayFactor  = 1f;
        private static float _posSwayFactorVelocity = 0f;
        // Previous-frame desired sway (for change detection)
        private static float _lastWantRotSway = 1f;
        private static float _lastWantPosSway = 1f;
        // Sprint look-lag is the body yaw chase in MovePlayerState, not HandsRotation.Current, so the sway factors
        // are not coupled to sprint (see Patch_SprintBodyCoupling).

        // Per-weapon idle supplement (folded into the Layer 0 stance target). Stored so
        // a change (weapon swap / live tuner drag) breaks the stability fast-path and the
        // new offset gets picked up — see the overlayChanged check below.
        private static Vector3 _lastSuppRot = Vector3.zero;
        private static Vector3 _lastSuppPos = Vector3.zero;

        // Set by WeaponOverlapLengthPatch for the duration of the game's WeaponOverlapping() call. The overlap cast's
        // origin is HandsPosition.Get(); if the wall pose were part of that origin, every visual fade (for example
        // the stow yield) would move the measurement, and the feedback loop through the stow blend, the origin and
        // OverlapValue makes the stow boundary flap. In measurement mode the wall terms are excluded, so the cast
        // always measures from the neutral hands position and clearance flows only through the deterministic length
        // scale channel.
        internal static bool OverlapMeasurementMode;

        // True when every layer has reached its target and stopped, so the next frame can skip the update.
        private static bool _layersAtRest;

        // The main player's hands springs, null until the first call that finds them.
        private static Spring _cachedHandsRotation, _cachedHandsPosition;

        // The hands rotation spring the game steps (null until cached). Read by the pose layer's spring tick.
        public static Spring HandsRotationSpring => _cachedHandsRotation;
        // The hands position spring the game steps (null until cached).
        public static Spring HandsPositionSpring => _cachedHandsPosition;

        public static void MarkTacSprintOffsetDirty()    => _tacSprintOffsetDirty    = true;
        public static void MarkCrouchValuesDirty()       => _crouchValuesDirty       = true;
        public static void MarkBracedValuesDirty()       => _bracedValuesDirty       = true;

        // True while the player holds the active aim key.
        public static bool IsBraced => _isBraced;

        // The active-aim layer's current rotation offset (pitch, yaw, roll in degrees), as added to the hands rotation.
        public static Vector3 CurrentBracedRotation => _bracedRot.Value;

        // Testing aid: the add-on setting "Test: hold the active-aim key".
        static bool TestKeyHeld => Aero.FPTweak.Motion.DeveloperHooks.HoldActiveAimKey;

        // 0..1: how far the active-aim pose has travelled toward the configured active-aim pose, following "Active
        // aim: transition speed" and its damping (spring overshoot clamped). When the configured pose is zero there
        // is no travel to measure, so the weight follows a spring of its own with the same constants (PoseProgress).
        public static float BracedPoseWeight
        {
            get
            {
                float rotLen = _cachedBracedRotation.magnitude;
                float posLen = _cachedBracedPosition.magnitude * 100f;   // metres to a scale comparable with degrees
                if (rotLen + posLen < 1e-4f) return _bracedProgress.Weight;
                float travelled = rotLen >= posLen
                    ? Vector3.Dot(_bracedRot.Value, _cachedBracedRotation) / (rotLen * rotLen)
                    : Vector3.Dot(_bracedPos.Value, _cachedBracedPosition) / (_cachedBracedPosition.sqrMagnitude);
                return Mathf.Clamp01(travelled);
            }
        }

        // Source of the stance offset stream sent over Fika: the live output of the remote-visible layers, which are
        // the weapon pose layer (curves, crossfade, spring finish, trims, suspend), the active aim layer and the wall
        // stow. Streaming this instead of a state byte carries every keyframe detail exactly as the sender's
        // first-person pipeline computes it each frame. Consumed by FPTweakPlugin.PollFikaBroadcast.
        public static Vector3 SyncedStanceRotation =>
            WeaponPoseLayer.Current.Rotation + _bracedRot.Value
            + WallStow.Rotation;
        public static Vector3 SyncedStancePosition =>
            WeaponPoseLayer.Current.Position + _bracedPos.Value
            + WallStow.Position;

        public static bool IsActiveAimSuppressionActive(Player player = null)
        {
            RebuildCachedBracedValues();

            if (!_cachedBracedEnabled || !(Plugin._BracedDisableLeftShoulder?.Value ?? true))
                return false;

            if (_isBraced || _rmbIsInActiveAims)
            {
                return true;
            }

            // RMB-hold active aim, read from the gesture service (stepped now if the game's input ran first this frame).
            if (Aero.FPTweak.Gestures.RmbGestures.Current("FPTweak suppression").ActiveAim)
            {
                return true;
            }

            KeyCode key = Plugin._BracedKey?.Value ?? KeyCode.None;
            bool active = (key != KeyCode.None && UnityEngine.Input.GetKey(key)) || TestKeyHeld;

            return active;
        }

        public static bool IsCrouchViewmodelActive(Player player)
        {
            if (!_cachedCrouchEnabled || player?.MovementContext == null)
                return false;

            if (player.MovementContext.IsInPronePose)
                return false;

            if (!(player.HandsController is Player.FirearmController))
                return false;

            return Mathf.Clamp01(1f - player.MovementContext.PoseLevel) > 0f;
        }

        // Called from Plugin.Update. Drops the spring references unless the hands container still holds exactly them.
        public static void CheckBoundSprings()
        {
            if (_cachedHandsRotation == null) return;
            var pwa = LocalHandsAnimation();
            if (pwa == null
                || _cachedHandsRotation != pwa.HandsContainer.HandsRotation
                || _cachedHandsPosition != pwa.HandsContainer.HandsPosition)
            {
                _cachedHandsRotation = null; _cachedHandsPosition = null;
            }
        }

        // The local player's weapon animation when it has a hands container, else null.
        private static ProceduralWeaponAnimation LocalHandsAnimation()
        {
            var pwa = StanceManager.FrameWorld()?.MainPlayer?.ProceduralWeaponAnimation;
            return pwa?.HandsContainer == null ? null : pwa;
        }

        // True when the spring is one of the two bound hands springs.
        private static bool IsBoundSpring(Spring spring)
            => spring == _cachedHandsRotation || spring == _cachedHandsPosition;

        // Called from Plugin.Update after TickTacSprint. Hybrid Aiming RMB mechanic (when enabled): a first RMB tap
        // enters ADS (toggle on, sustained via IsAimingSetterPatch), a second tap exits ADS, a RMB hold enters active
        // aim from the hip or zooms in tap ADS (see RmbGestureMachine), and sprint clears everything. The primary ADS
        // block is in IsAimingSetterPatch.PatchPrefix through GetMouseButton(1), so the block is set synchronously
        // with the game's setter call regardless of Update order.
        public static void UpdateBracedAiming(GameWorld gameWorld)
        {
            RebuildCachedBracedValues();

            // The setter patch may end the tap sustain on its own (operation yield: a reload or swap started and tore
            // aim down legitimately). Reconcile the mirror flag so the tap state machine tracks reality.
            if (_tapADSActive && !IsAimingSetterPatch.TapADSActive)
                _tapADSActive = false;

            if (!_cachedBracedEnabled)
            {
                ClearRMBState(gameWorld?.MainPlayer);
                _isBraced = false;
                return;
            }

            var player = gameWorld?.MainPlayer;
            if (player == null)
            {
                ClearRMBState(null);
                _isBraced = false;
                return;
            }

            // Sprint cancels everything
            if (player.IsSprintEnabled)
            {
                ClearRMBState(player);
                _isBraced = false;
                return;
            }

            bool aimingNow = player.ProceduralWeaponAnimation?.IsAiming == true;

            // The service owns tap ADS and the hold gestures; this method mirrors its state into the flags the
            // viewmodel layers and the IsAiming patches read.
            {
                var g = Aero.FPTweak.Gestures.RmbGestures.Current("FPTweak update");
                _rmbIsInActiveAims               = g.ActiveAim;
                _tapADSActive                    = g.TapAdsActive;
                IsAimingSetterPatch.TrackGestureTap(g.TapAdsActive);
                IsAimingSetterPatch.TapADSActive = g.TapAdsActive;
                IsAimingSetterPatch.IsBlocking   = g.BlockAdsOn;
            }

            if (_rmbIsInActiveAims)
            {
                _isBraced = true;
                SuppressLeftStance(player);
                return;
            }

            // Hold-key active aim ends whenever the weapon is aimed (tap ADS included).
            if (aimingNow)
            {
                _isBraced = false;
                return;
            }

            KeyCode key = Plugin._BracedKey?.Value ?? KeyCode.None;
            _isBraced = (key != KeyCode.None && UnityEngine.Input.GetKey(key)) || TestKeyHeld;
            SuppressLeftStance(player);
        }

        // Clears the mirrors of the gesture service and lifts the ADS block. The service itself resets on sprint,
        // gestures off and player change, and leaves ADS through FirearmController.SetAim.
        private static void ClearRMBState(Player player)
        {
            _rmbIsInActiveAims               = false;
            _tapADSActive                    = false;
            IsAimingSetterPatch.IsBlocking   = false;
            IsAimingSetterPatch.TapADSActive = false;
        }

        // Per-weapon idle supplement. Returns the extra rot/pos offset to layer on the idle pose for the equipped
        // weapon, or zero when the caller's true-idle gate (active) is false. The live tuner value (VanillaBobTuner,
        // while open) wins over the saved file value.
        private static void GetIdleSupplement(bool active, out Vector3 suppRot, out Vector3 suppPos)
        {
            suppRot = Vector3.zero;
            suppPos = Vector3.zero;
            if (!active || !(Plugin._CustomWeaponPosition?.Value ?? true)) return;

            string id = Aero.FPTweak.Motion.Patch_VanillaHeadbobScale.DiagCurrentWeaponId;
            if (string.IsNullOrEmpty(id)) return;

            if (Aero.FPTweak.Motion.VanillaBobTuner.TryGetLiveSupplement(id, out Aero.FPTweak.Motion.SupplementOffset live))
            {
                suppRot = live.Rotation;
                suppPos = live.Position;
                return;
            }
            if (Aero.FPTweak.Motion.VanillaBobOverrideLoader.TryGetSupplement(id, out Aero.FPTweak.Motion.SupplementOffset s))
            {
                suppRot = s.Rotation;
                suppPos = s.Position;
            }
        }

        // Forces the weapon back to the right shoulder while active aiming.
        private static void SuppressLeftStance(Player player)
        {
            if (!_cachedDisableLeftShoulder) return;
            var pwa = player.ProceduralWeaponAnimation;
            if (pwa == null || !IsActiveAimSuppressionActive(player)) return;

            if (!pwa.LeftStance) return;

            var fc = player.HandsController as Player.FirearmController;
            if (fc != null)
            {
                ChangeLeftStancePatch.AllowCall = true;
                fc.ChangeLeftStance();
                ChangeLeftStancePatch.AllowCall = false;
            }
            else
            {
                // Setting false is always allowed through LeftStanceSetterPatch.
                pwa.LeftStance = false;
            }
        }

        private static bool IsLeftShoulderActive(Player player)
        {
            if (player?.MovementContext?.LeftStanceEnabled == true)
                return true;

            var pwa = player?.ProceduralWeaponAnimation;
            return pwa != null && pwa.LeftStance;
        }

        // Smooth time for the stance/ADS layer: 0.25 / speed, speed clamped to 0.5..20 (no overshoot).
        private static float SmoothTimeForSpeed(float speed)
            => 0.25f / Mathf.Clamp(speed, 0.5f, 20f);

        // Converts the configured speed and damping ratio into spring constants. omega = speed * sqrt(8), so that a
        // critically damped spring (ratio 1.0) settles in roughly the same time as SmoothDamp at the same speed
        // value. stiffness = omega^2, dampCoeff = 2 * ratio * omega.
        private static void SpeedToSpringConstants(float speed, float dampingRatio,
            out float stiffness, out float dampCoeff)
        {
            float omega = Mathf.Clamp(speed, 0.5f, 20f) * 2.828f; // sqrt(8) ≈ 2.828
            stiffness = omega * omega;
            dampCoeff = 2f * Mathf.Clamp(dampingRatio, 0.1f, 3f) * omega;
        }

        // Exact damped-spring step: the displacement from the target and the velocity move by the precomputed factors
        // of DampedSpring. Underdamped (ratio below 1) overshoots then settles; critically damped settles without
        // overshoot; overdamped is sluggish. The result does not depend on the frame time, and any step is stable.
        // Call once per frame per layer.
        private static Vector3 SpringStep(
            Vector3 current, Vector3 target, ref Vector3 velocity, DampedSpring step)
        {
            Vector3 displacement = current - target;
            Vector3 moved = target + displacement * step.PositionFromPosition + velocity * step.PositionFromVelocity;
            velocity = displacement * step.VelocityFromPosition + velocity * step.VelocityFromVelocity;
            return moved;
        }

        // The tac layer's own step, for the sprint return trial (SprintOffset): the same constants, never copies.
        internal static DampedSpring TacSprintReturnStep(float dt)
        {
            RebuildCachedTacSprintOffsets();
            return DampedSpring.For(_cachedTacStiffness, _cachedTacDampCoeff, dt);
        }

        private static void RebuildCachedTacSprintOffsets()
        {
            if (!_tacSprintOffsetDirty) return;
            float tacStrength = Plugin._TacSprintPoseStrength?.Value ?? 0f;
            _cachedTacEnabled    = tacStrength > 0f;
            SpeedToSpringConstants(
                Plugin._TacSprintViewmodelTransitionSpeed?.Value ?? 3f,
                Plugin._TacSprintViewmodelDamping?.Value         ?? 0.7f,
                out _cachedTacStiffness, out _cachedTacDampCoeff);
            // Handoff damping uses the same stiffness with a different ratio: c = 2 * sqrt(k) * zeta.
            float tacHandoffRatio = Plugin._TacSprintViewmodelExitDamping?.Value ?? 0.5f;
            _cachedTacExitDampCoeff = 2f * Mathf.Sqrt(_cachedTacStiffness) * tacHandoffRatio;
            _cachedTacRotation   = new Vector3(
                Plugin._TacSprintViewmodelPitch?.Value ?? 0f,
                Plugin._TacSprintViewmodelYaw?.Value   ?? 0f,
                Plugin._TacSprintViewmodelRoll?.Value  ?? 0f) * tacStrength;
            _cachedTacPosition   = new Vector3(
                Plugin._TacSprintViewmodelSideways?.Value       ?? 0f,
                Plugin._TacSprintViewmodelUpDown?.Value          ?? 0f,
                Plugin._TacSprintViewmodelForwardBackward?.Value ?? 0f) * tacStrength;
            _tacSprintOffsetDirty = false;
        }

        private static void RebuildCachedCrouchValues()
        {
            if (!_crouchValuesDirty) return;
            float crouchStrength = (Plugin._CustomWeaponPosition?.Value ?? true) ? (Plugin._CrouchPoseStrength?.Value ?? 0f) : 0f;
            _cachedCrouchEnabled = crouchStrength > 0f;

            // Normal spring constants (hip-fire)
            SpeedToSpringConstants(
                Plugin._CrouchViewmodelTransitionSpeed?.Value ?? 2f,
                Plugin._CrouchViewmodelDamping?.Value         ?? 0.7f,
                out _cachedCrouchStiffness, out _cachedCrouchDampCoeff);

            // ADS spring constants — faster and overdamped to prevent scope wobble.
            // When the player is ADS and crouches, the gun should glide to its new
            // position cleanly without any oscillation that would throw off eye relief.
            SpeedToSpringConstants(
                Plugin._CrouchViewmodelADSSpeed?.Value    ?? 8f,
                Plugin._CrouchViewmodelADSDamping?.Value  ?? 1.5f,
                out _cachedCrouchADSStiffness, out _cachedCrouchADSDampCoeff);

            _cachedCrouchRotation = new Vector3(
                Plugin._CrouchViewmodelPitch?.Value ?? 0f,
                Plugin._CrouchViewmodelYaw?.Value   ?? 0f,
                Plugin._CrouchViewmodelRoll?.Value  ?? 0f) * crouchStrength;
            _cachedCrouchPosition = new Vector3(
                Plugin._CrouchViewmodelSideways?.Value       ?? 0f,
                Plugin._CrouchViewmodelUpDown?.Value          ?? 0f,
                Plugin._CrouchViewmodelForwardBackward?.Value ?? 0f) * crouchStrength;
            _crouchValuesDirty = false;
        }

        private static void RebuildCachedBracedValues()
        {
            if (!_bracedValuesDirty) return;
            _cachedBracedEnabled     = Plugin._BracedEnabled?.Value          ?? false;
            float bracedSpeed        = Plugin._BracedTransitionSpeed?.Value  ?? 1.5f;
            float bracedRatio        = Plugin._BracedDamping?.Value          ?? 0.7f;
            SpeedToSpringConstants(bracedSpeed, bracedRatio,
                out _cachedBracedStiffness, out _cachedBracedDampCoeff);
            // Scalar sway SmoothDamp uses a separate smooth time (0.5/speed is fine for a scalar)
            _cachedBracedSmoothTime  = 0.5f / Mathf.Clamp(bracedSpeed, 0.5f, 20f);
            _cachedRotSwayReduction   = Plugin._BracedRotSwayReduction?.Value     ?? 1f;
            _cachedPosSwayReduction   = Plugin._BracedPosSwayReduction?.Value     ?? 0f;
            _cachedDisableLeftShoulder = Plugin._BracedDisableLeftShoulder?.Value  ?? true;

            // The pistol has its own pose set. Sway reductions, damping and transition speed stay shared; only the
            // pose offsets differ.
            if (Aero.FPTweak.Motion.HeldWeaponState.IsPistol)
            {
                float pistolStrength = Plugin._PistolActiveAimPoseStrength?.Value ?? 1f;
                _cachedBracedRotation = new Vector3(
                    Plugin._PistolBracedPitch?.Value ?? 0f,
                    Plugin._PistolBracedYaw?.Value   ?? 0f,
                    Plugin._PistolBracedRoll?.Value  ?? 0f) * pistolStrength;
                _cachedBracedPosition = new Vector3(
                    Plugin._PistolBracedSideways?.Value       ?? 0f,
                    Plugin._PistolBracedUpDown?.Value          ?? 0f,
                    Plugin._PistolBracedForwardBackward?.Value ?? 0f) * pistolStrength;
            }
            else
            {
                _cachedBracedRotation = new Vector3(
                    Plugin._BracedPitch?.Value ?? 0f,
                    Plugin._BracedYaw?.Value   ?? 0f,
                    Plugin._BracedRoll?.Value  ?? 0f);
                _cachedBracedPosition = new Vector3(
                    Plugin._BracedSideways?.Value       ?? 0f,
                    Plugin._BracedUpDown?.Value          ?? 0f,
                    Plugin._BracedForwardBackward?.Value ?? 0f);
            }
            _bracedValuesDirty = false;
        }

        // Remember the main player's two hands springs.
        private static void CacheHandsSprings(ProceduralWeaponAnimation pwa)
        {
            var hands = pwa.HandsContainer;
            _cachedHandsRotation = hands.HandsRotation;
            _cachedHandsPosition = hands.HandsPosition;
        }

        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(Spring), nameof(Spring.Get));

        [PatchPostfix]
        static void PatchPostfix(Spring __instance, ref Vector3 __result)
        {
            if (Aero.FPTweak.Motion.SpringTickBlend.IsCameraRotation(__instance))
            {
                __result += Aero.FPTweak.Motion.SpringTickBlend.Drawn(__instance, __instance.Current) - __instance.Current;
                return;
            }

            // Fast-reject: not a hands spring
            if (_cachedHandsRotation != null && !IsBoundSpring(__instance))
                return;

            var pwa = LocalHandsAnimation();
            if (pwa == null) return;
            if (_cachedHandsRotation == null) CacheHandsSprings(pwa);
            if (!IsBoundSpring(__instance)) return;

            bool isRotSpring = __instance == _cachedHandsRotation;
            bool isPosSpring = __instance == _cachedHandsPosition;

            // One-per-frame update block: all SmoothDamp calls run only on the first spring call of each frame, which
            // prevents double damping because both springs share the same static state.
            bool isFirstThisFrame = Time.frameCount != _lastSmoothDampFrame;
            if (isFirstThisFrame)
            {
                _lastSmoothDampFrame = Time.frameCount;

                // Refresh overlay caches (cheap, dirty-flagged)
                RebuildCachedTacSprintOffsets();
                RebuildCachedCrouchValues();
                // BracedValues already rebuilt in UpdateBracedAiming this frame

                var player          = StanceManager.FrameWorld().MainPlayer;
                bool isAiming = pwa.IsAiming, isHoldingFirearm = StanceManager.HasFirearmInHands();
                byte currentStance = WeaponPoseLayer.Current.PoseId;

                if (_isBraced)
                    SuppressLeftStance(player);

                // Crouch proportional blend, driven from the raw PoseLevel rather than SmoothedPoseLevel.
                // SmoothedPoseLevel inherits the game's asymmetric crouch and stand speeds, which made crouching fast
                // and standing slow. With PoseLevel the target changes immediately, and the crouch spring provides
                // all the visual easing, symmetrically in both directions. PoseLevel 1.0 (standing) gives blend 0;
                // PoseLevel 0.0 (full crouch) gives blend 1.
                float crouchBlend = 0f;
                if (player.MovementContext != null && !player.MovementContext.IsInPronePose)
                    crouchBlend = Mathf.Clamp01(1f - player.MovementContext.PoseLevel);

                // Sprint-overlay gates: BOTH require body animator in the Running hash so
                // engagement only happens during the actual run state (not the accel/speed-up
                // window). The spring's natural ramp from current(0) → target(cached) handles
                // the fade-in transition. Falling edge: target → 0, spring decays naturally.
                bool isTacSprinting = StanceManager.IsTacSprintActive
                    && isHoldingFirearm
                    && Aero.FPTweak.Motion.AnimStateReader.IsRunning;

                bool isNormalSprinting = isHoldingFirearm
                    && Aero.FPTweak.Motion.AnimStateReader.IsRunning
                    && StanceManager.IsActuallySprinting(player)
                    && !StanceManager.IsTacSprintOrResetting;

                Vector3 wantTacRot = (_cachedTacEnabled && isTacSprinting)
                    ? _cachedTacRotation : Vector3.zero;
                Vector3 wantTacPos = (_cachedTacEnabled && isTacSprinting)
                    ? _cachedTacPosition : Vector3.zero;

                // Braced wins: when braced, crouch target is forced to zero so it
                // smoothly retreats while the braced layer smoothly enters.
                bool leftShoulderActive = IsLeftShoulderActive(player);
                bool crouchActive = _cachedCrouchEnabled && isHoldingFirearm && !_isBraced && !leftShoulderActive && crouchBlend > 0f;
                Vector3 wantCrouchRot = crouchActive ? _cachedCrouchRotation * crouchBlend : Vector3.zero;
                Vector3 wantCrouchPos = crouchActive ? _cachedCrouchPosition * crouchBlend : Vector3.zero;

                bool bracedActive = _cachedBracedEnabled && _isBraced && isHoldingFirearm;
                Vector3 wantBracedRot = bracedActive ? _cachedBracedRotation : Vector3.zero;
                Vector3 wantBracedPos = bracedActive ? _cachedBracedPosition : Vector3.zero;

                // When braced state changes, zero the crouch spring velocity.
                // Without this, the velocity built up while the crouch offset was active
                // overshoots past zero, causing an abrupt snap when braced starts/ends.
                if (_isBraced != _prevIsBraced)
                {
                    _crouchRot.Stop(); _crouchPos.Stop();

                    // Rising edge of the active aim engage: arm the settle. The forward jab is applied each frame
                    // below. The head dip is fired once, when the timer reaches the configured fraction of the
                    // window, so it happens near the end of the gun motion and not at the start.
                    if (_isBraced && (Plugin._ActiveAimSettleStrength?.Value ?? 0f) > 0f)
                    {
                        _bracedSettleActive       = true;
                        _bracedSettleTimer        = 0f;
                        _bracedSettleImpulseFired = false;
                    }
                }
                _prevIsBraced = _isBraced;

                float wantRotSway = bracedActive ? (1f - _cachedRotSwayReduction) : 1f;
                float wantPosSway = bracedActive ? (1f - _cachedPosSwayReduction) : 1f;

                // Per-weapon idle supplement: an extra additive transform for a specific weapon, layered on the idle
                // pose only. The true-idle gate is: the pose layer is idle, holding a firearm, not aiming, not
                // active-aiming, not sprinting (tac or normal) and not crouching. The pose persists while running or
                // crouching (those are overlay layers), so without these terms the supplement would stack onto the
                // run, tac sprint and crouch viewmodels. It eases in and out through the Layer 0 spring as the gate
                // flips, so the supplement fades out as the sprint overlay fades in. The live value from
                // VanillaBobTuner is used while it is open.
                bool suppIdle = isHoldingFirearm && !isAiming && !_isBraced
                    && WeaponPoseLayer.Current.IsIdle
                    && !isTacSprinting && !isNormalSprinting
                    && crouchBlend < 0.05f;
                GetIdleSupplement(suppIdle, out Vector3 wantSuppRot, out Vector3 wantSuppPos);

                // Stability fast path: the pose layer (and its suspend fade) must keep ticking, so the fast path is
                // blocked while the layer is not idle or its smoothed output has not settled to zero.
                bool stanceMachineBusy = WeaponPoseLayer.Current.IsSettling
                    || WallStow.IsActive;
                bool isInStanceFull = isHoldingFirearm && WeaponPoseLayer.Current.PoseId != 0;
                bool stateChanged = stanceMachineBusy ||
                    _lastInputs.Changed(isAiming, isHoldingFirearm, isInStanceFull) || currentStance != _lastInputs.Pose;

                // Overlay change detection: crouch blend changes every frame while crouching,
                // so compare targets directly (they incorporate the blend already).
                bool overlayChanged =
                    wantTacRot    != _tacRot.Target     || wantTacPos    != _tacPos.Target    ||
                    wantCrouchRot != _crouchRot.Target  || wantCrouchPos != _crouchPos.Target ||
                    wantBracedRot != _bracedRot.Target  || wantBracedPos != _bracedPos.Target ||
                    bracedActive != _bracedProgressOn ||
                    wantSuppRot != _lastSuppRot || wantSuppPos != _lastSuppPos ||
                    Mathf.Abs(wantRotSway - _lastWantRotSway) > 1e-6f ||
                    Mathf.Abs(wantPosSway - _lastWantPosSway) > 1e-6f;

                if (_layersAtRest && _lastInputs.Seeded && !stateChanged && !overlayChanged)
                    goto ApplyResult; // stable — skip SmoothDamp, jump to output

                bool anyInStance      = WeaponPoseLayer.Current.PoseId != 0;

                // If no feature is active at all, nothing to do
                bool anyFeature = anyInStance || _cachedCrouchEnabled || _cachedTacEnabled || _cachedBracedEnabled;
                if (!anyFeature) return;

                // Layer 0: stance and ADS base.
                bool isInStance        = isHoldingFirearm && WeaponPoseLayer.Current.PoseId != 0;
                bool justStartedAiming = isAiming && !_lastInputs.Aiming;
                bool stanceChanged     = currentStance != _lastInputs.Pose;
                bool poseChangedAtHip  = stanceChanged && isHoldingFirearm && !isAiming;

                Vector3 desiredRot = isHoldingFirearm ? StanceManager.PoseRotation(isAiming) : Vector3.zero;
                Vector3 desiredPos = isHoldingFirearm ? StanceManager.PosePosition(isAiming) : Vector3.zero;

                // Fold the per-weapon idle supplement onto the Layer 0 stance target (it is zero unless the true-idle
                // gate holds).
                desiredRot += wantSuppRot;
                desiredPos += wantSuppPos;

                if (poseChangedAtHip)
                    WeaponPoseLayer.Current.PoseChanged(player);
                _aimPush.Update(Time.time, isAiming, justStartedAiming && isHoldingFirearm, poseChangedAtHip, pwa.AimingSpeed, WeaponPoseLayer.Current.ShoulderThrowScale);
                _lastInputs.Pose = currentStance;

                float l0Time = SmoothTimeForSpeed(_aimPush.Speed);

                _stanceRot.Target = desiredRot;
                _stancePos.Target = desiredPos + _aimPush.Position;
                _throwRot.Target = _aimPush.Rotation;
                _tacRot.Target = wantTacRot;
                _tacPos.Target = wantTacPos;
                _crouchRot.Target = wantCrouchRot;
                _crouchPos.Target = wantCrouchPos;
                _bracedRot.Target = wantBracedRot;
                _bracedPos.Target = wantBracedPos;
                _bracedProgressOn     = bracedActive;

                // During the settle window, additively offset the position target forward (local Y is forward/back in
                // world after the weapon root's X = 270 degree rotation). The curve is a decaying sine that peaks
                // early (around u = 0.2), so the spring chases the bumped target and the gun drops into the final
                // pose. The head dip is a separate one-shot fired when the timer reaches the configured fraction of
                // the window ("Active aim settle: dip timing", falling back to 0.5), so the head reacts as the gun
                // reaches its maximum extension.
                if (_bracedSettleActive)
                {
                    _bracedSettleTimer += UnityEngine.Time.deltaTime;
                    if (_bracedSettleTimer >= BRACED_SETTLE_DURATION || !_isBraced)
                    {
                        _bracedSettleActive = false;
                    }
                    else
                    {
                        float u = _bracedSettleTimer / BRACED_SETTLE_DURATION;          // 0..1
                        float jabAmt = (Plugin._ActiveAimSettleStrength?.Value ?? 0f) * SETTLE_JAB_M;
                        float curve  = (1f - u) * Mathf.Sin(u * Mathf.PI * 2.5f);       // peaks early, decays
                        _bracedPos.Target += new Vector3(0f, jabAmt * curve, 0f);

                        if (!_bracedSettleImpulseFired)
                        {
                            float timingFrac = Plugin._ActiveAimSettleDipTiming?.Value ?? 0.5f;
                            if (u >= timingFrac)
                            {
                                float dip = (Plugin._ActiveAimSettleStrength?.Value ?? 0f) * SETTLE_HEAD_DIP_DEG;
                                Aero.FPTweak.Motion.HeadRotationPatch.BracedSettleImpulse = new Vector3(dip, 0f, 0f);
                                _bracedSettleImpulseFired = true;
                            }
                        }
                    }
                }

                _lastWantRotSway      = wantRotSway;
                _lastWantPosSway      = wantPosSway;
                _lastSuppRot          = wantSuppRot;
                _lastSuppPos          = wantSuppPos;

                if (_lastInputs.Changed(isAiming, isHoldingFirearm, isInStance))
                {
                    if (!_lastInputs.Seeded)
                    {
                        _stanceRot.Value = desiredRot; _stancePos.Value = desiredPos;
                        _currentRotSwayFactor = _currentPosSwayFactor = 1f;
                        _lastInputs.Seeded = true;
                    }
                    _stanceRot.Stop(); _stancePos.Stop();
                    _lastInputs.Record(isAiming, isHoldingFirearm, isInStance);
                }

                // The pose springs step with the exact solution of the damped spring (DampedSpring), so they
                // follow real time at any frame time and stay stable at any step; the frame time is not capped.
                float dt = Time.deltaTime;

                // Layer 6: the weapon pose layer. Active aim counts as ADS here, because its own transform and a pose
                // would otherwise stack into an unusable hybrid. Aim keeps the fast fade; sprint suspends slower so
                // the pose crossfades into the incoming action pose.
                WeaponPoseLayer.Current.Tick(dt, isAiming || _isBraced, player.IsSprintEnabled);

                _stanceRot.Ease(l0Time, dt);
                _stancePos.Ease(l0Time, dt);
                _throwRot.Ease(l0Time, dt);

                // Detect the stamina-out tac sprint to normal sprint handoff. Trigger: tac sprint was active last
                // frame, is not now, and normal sprint is engaging this frame (the player still presses sprint but
                // stamina ran out). It does not apply to tac sprint to idle (sprint released).
                // During the window the tac sprint layer swaps to its handoff damping ratio so the gun drops into the
                // normal running pose. This is independent of, and stacks with, StanceManager's WEAPON_SIZE_MODIFIER
                // smooth transition, which works at the body-animator level.
                if (_prevTacSprintingForTransition && !isTacSprinting && isNormalSprinting)
                {
                    _tacToNormalTransitionTimer = TAC_TO_NORMAL_TRANSITION_WINDOW;
                }
                _prevTacSprintingForTransition = isTacSprinting;
                if (_tacToNormalTransitionTimer > 0f)
                {
                    _tacToNormalTransitionTimer -= dt;
                }
                bool inTacToNormalTransition = _tacToNormalTransitionTimer > 0f;

                // Layer 1: tac sprint (spring simulation with overshoot and settle).
                float tacDampCoeff = inTacToNormalTransition ? _cachedTacExitDampCoeff : _cachedTacDampCoeff;
                DampedSpring tacStep = DampedSpring.For(_cachedTacStiffness, tacDampCoeff, dt);
                _tacRot.Step(tacStep);
                _tacPos.Step(tacStep);

                // Layer 2: crouch (spring simulation). While ADS it uses faster overdamped constants so the scope
                // stays on target. The crouch velocity is zeroed when the aiming state changes, because velocity
                // built in one spring mode would otherwise carry into the other and cause a jag.
                if (isAiming != _prevAimingForCrouch)
                {
                    _crouchRot.Stop(); _crouchPos.Stop();
                    _prevAimingForCrouch = isAiming;
                }
                float crouchK = isAiming ? _cachedCrouchADSStiffness : _cachedCrouchStiffness;
                float crouchD = isAiming ? _cachedCrouchADSDampCoeff : _cachedCrouchDampCoeff;
                DampedSpring crouchStep = DampedSpring.For(crouchK, crouchD, dt);
                _crouchRot.Step(crouchStep);
                _crouchPos.Step(crouchStep);

                // Layer 3: active aim (spring simulation).
                DampedSpring bracedStep = DampedSpring.For(_cachedBracedStiffness, _cachedBracedDampCoeff, dt);
                _bracedRot.Step(bracedStep);
                _bracedPos.Step(bracedStep);
                _bracedProgress.Step(_bracedProgressOn, _cachedBracedStiffness, _cachedBracedDampCoeff, dt);

                // Sway factors stay as SmoothDamp (scalar values).
                _currentRotSwayFactor  = Mathf.SmoothDamp(_currentRotSwayFactor, wantRotSway, ref _rotSwayFactorVelocity, _cachedBracedSmoothTime, Mathf.Infinity, dt);
                _currentPosSwayFactor  = Mathf.SmoothDamp(_currentPosSwayFactor, wantPosSway, ref _posSwayFactorVelocity, _cachedBracedSmoothTime, Mathf.Infinity, dt);

                // Stability: springs can oscillate when underdamped, so check velocity magnitude in addition to
                // position proximity, otherwise the fast path fires while the spring is still mid-oscillation.
                const float eps  = 1e-6f;
                const float veps = 1e-5f; // velocity threshold (slightly looser)
                _layersAtRest =
                    _stanceRot.AtRest(eps, veps) &&
                    _stancePos.AtRest(eps, veps) &&
                    _throwRot.Reached(eps) &&
                    _tacRot.AtRest(eps, veps) &&
                    _tacPos.AtRest(eps, veps) &&
                    _crouchRot.AtRest(eps, veps) &&
                    _crouchPos.AtRest(eps, veps) &&
                    _bracedRot.AtRest(eps, veps) &&
                    _bracedPos.AtRest(eps, veps) &&
                    _bracedProgress.IsSettled(_bracedProgressOn, eps, veps) &&
                    Mathf.Abs(_currentRotSwayFactor - wantRotSway)                 < eps &&
                    Mathf.Abs(_currentPosSwayFactor - wantPosSway)                 < eps &&
                    !_aimPush.Active;

            } // end isFirstThisFrame

            // Apply result (always runs for whichever spring this call is). Spring.Get() returns Zero + Current. Zero
            // is not static: PWA.ZeroAdjustments() writes it every frame (HandsRotation.Zero.y = SmoothedTilt *
            // PossibleTilt for the lean weapon tilt; HandsPosition.Zero = PositionZeroSum + blindfire offset for
            // move-closer and blindfire), and BlendAnimatorPose() adds animator pose-blend offsets into both.
            // Dropping Zero would silently cancel those vanilla behaviors, so it is passed through 1:1 and only
            // Current (the dynamic sway part) is scaled.
            ApplyResult:
            if (isRotSpring)
                __result = __instance.Zero + _stanceRot.Value + _throwRot.Value +
                           _tacRot.Value + _crouchRot.Value + _bracedRot.Value +
                           WeaponPoseLayer.Current.Rotation +
                           (OverlapMeasurementMode ? Vector3.zero : WallStow.Rotation) +
                           Aero.FPTweak.Motion.DeveloperHooks.StanceLayerRotation +
                           Aero.FPTweak.Motion.SpringTickBlend.Drawn(__instance, __instance.Current) * _currentRotSwayFactor;
            else if (isPosSpring)
                __result = __instance.Zero + _stancePos.Value +
                           _tacPos.Value + _crouchPos.Value + _bracedPos.Value +
                           WeaponPoseLayer.Current.Position +
                           (OverlapMeasurementMode ? Vector3.zero : WallStow.Position) +
                           Aero.FPTweak.Motion.DeveloperHooks.StanceLayerPosition +
                           Aero.FPTweak.Motion.SpringTickBlend.Drawn(__instance, __instance.Current) * _currentPosSwayFactor;
        }
    }
}
