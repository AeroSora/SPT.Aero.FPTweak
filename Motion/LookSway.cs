using EFT;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Look sway. On a look the upper body lags the head: the shoulders, arms and weapon rotate together about the
    // shooting shoulder (where the stock sits) and catch up when the look slows, so the weapon swings about the
    // shoulder instead of being bolted to the head. Each fixed step the look rate (deg/s, smoothed over 40 ms because
    // the view changes per rendered frame) gives a target of -rate x lag time x strength, soft-limited to the maximum
    // angle; a critically damped spring at the response frequency carries the trail to it, so a steady look holds a
    // constant lag and a stop returns it to 0. As the aim weight rises, the stored trail, weapon slide and weapon yaw
    // fade with it (AimCarry), so hipfire sway does not carry into ADS. While look sway is on, EFT's own look sway is
    // zeroed. Strength = setting x weapon weight relative to 3.5 kg (0.5-2x) x the shared aim and active-aim fades.
    internal static class LookSway
    {
        static Player _player;

        // Offsets (deg): yaw positive = torso turned right of the view, pitch positive = torso pitched down.
        // Smoothed look rates (deg/s) are inside the trail.
        static LookTrail _trail;
        const float RATE_SMOOTHING_SECONDS = 0.04f;
        static float _strength = 1f;
        // Aim weight at the previous step; the stored sway fades as it rises.
        static float _aimPrev;

        // Rotation for this rendered frame, shared by the weapon and the shoulders.
        static int _frame = -1;
        static Quaternion _rotation = Quaternion.identity;
        static Vector3 _pivot;
        static bool _active;
        static float _mvYaw, _mvPitch;
        static int _carryFrame = -1;
        static bool _carries;

        // Shoulder restore state: the pose before the rotation and the pose that was written, per shoulder.
        static readonly Vector3[] _basePos = new Vector3[2], _writtenPos = new Vector3[2];
        static readonly Quaternion[] _baseRot = new Quaternion[2], _writtenRot = new Quaternion[2];
        static readonly bool[] _written = new bool[2];
        static bool _loggedShoulders, _loggedNonFinite;

        // Weapon slide (sideways) and yaw (turn about the weapon's up axis) chains, and their per-step outputs.
        static SwayChain _slide, _yawChain;
        static bool _loggedSwayOn, _loggedSwayNonFinite;
        static float _swayPosX, _swayRotZ;

        // Counters for the capture: shoulder writes, and restores (a restore means the game did not re-pose the shoulder
        // between frames, so without it the rotation would have accumulated).
        static int _shoulderWrites, _restores;

        public static float DiagYaw => _trail.Yaw;
        public static float DiagPitch => _trail.Pitch;
        public static float DiagMovementYaw => _mvYaw;
        public static float DiagMovementPitch => _mvPitch;
        public static int DiagShoulderWrites => _shoulderWrites;
        public static int DiagRestores => _restores;

        public static float DiagSwayPosX => _swayPosX;
        public static float DiagSwayRotZ => _swayRotZ;

        // Weapon-local sway for this frame: a sideways slide and a yaw about the weapon's up axis.
        public static void GetWeaponSway(out Vector3 pos, out Quaternion rot)
        {
            pos = Vector3.zero; rot = Quaternion.identity;
            if (_player == null || AnimStateReader.IsBlindfire || HeldWeaponState.IsUsingMounted) return;
            float a = FPTweakPlugin.Instance != null ? FPTweakPlugin.Instance.SimAlpha : 1f;
            float w = HeldWeaponState.GetLookSwayWeight();
            float activeAim = Mathf.Lerp(1f, FPTweakPlugin.LookSwayInActiveAim.Value, Mathf.Clamp01(SharedTransitionWeights.ActiveAim));
            float x = _slide.Sample(a) * FPTweakPlugin.LookSwayWeaponPositionStrength.Value * w * activeAim;
            float z = _yawChain.Sample(a) * FPTweakPlugin.LookSwayWeaponRotationStrength.Value * w * activeAim;
            _swayPosX = x; _swayRotZ = z;
            if (!LookStep.Finite(x) || !LookStep.Finite(z)) return;
            if (!_loggedSwayOn && (x != 0f || z != 0f))
            {
                _loggedSwayOn = true;
                if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[LookSway] weapon sway first output: slide {x}, yaw {z} at weight {HeldWeaponState.RawWeaponWeight} kg x influence {FPTweakPlugin.WeightInfluenceMulti.Value} (sway weight {w} kg)");
            }
            pos = new Vector3(x, 0f, 0f);
            rot = new Quaternion(0f, 0f, z, Mathf.Sqrt(Mathf.Max(0f, 1f - z * z)));
        }

        static void StepWeaponSway(float dt)
        {
            if (!FPTweakPlugin.LookSwayOn) { _slide.Reset(); _yawChain.Reset(); return; }
            var s = new SwaySettings
            {
                Strength = FPTweakPlugin.LookSwayWeaponStrength.Value,
                InputClamp = FPTweakPlugin.LookSwayWeaponInputClamp.Value,
                FinalClamp = FPTweakPlugin.LookSwayWeaponFinalClamp.Value,
                AdsClamp = FPTweakPlugin.LookSwayWeaponAdsClamp.Value,
                PositionSpeed = FPTweakPlugin.LookSwayWeaponPositionSpeed.Value,
                RotationSpeed = FPTweakPlugin.LookSwayWeaponRotationSpeed.Value,
                ReturnSpeed = FPTweakPlugin.LookSwayWeaponReturnSpeed.Value,
                LagBlend = FPTweakPlugin.LookSwayWeaponTrailBlend.Value,
            };
            float sprintBoost = MotionReader.IsSprinting ? 1f + FPTweakPlugin.SprintLagReduction.Value * 3f : 1f;
            float input = SwayGains.Input(LookMotion.SteadyYawRate, in s);
            SwayGains.Compute(SharedTransitionWeights.Aim, HeldWeaponState.HasCheekWeld(), HeldWeaponState.IsPistol,
                              HeldWeaponState.GetLookSwayWeight(), sprintBoost, in s, out SwayGainSet g);
            float settleTau = LookStep.TimeConstantFromRate(FPTweakPlugin.LookSwayWeaponSettleSpeed.Value);
            _slide.Step(input * g.SlideGain, dt, g.SlideTau, float.PositiveInfinity, s.LagBlend, g.ReturnTau, settleTau);
            _yawChain.Step(LookStep.Clamp(input * g.YawGain, -g.YawBound, g.YawBound), dt, g.YawTau, s.FinalClamp, s.LagBlend, g.ReturnTau, settleTau);
            if (!_slide.IsFinite || !_yawChain.IsFinite)
            {
                if (!_loggedSwayNonFinite)
                {
                    _loggedSwayNonFinite = true;
                    PluginLog.Logger?.LogWarning("[LookSway] weapon sway non-finite state; reset to 0");
                }
                _slide.Reset(); _yawChain.Reset();
            }
        }

        public static void Simulate(float dt)
        {
            if (_player == null || dt <= 0f) return;

            float rawYawRate = LookMotion.SpreadYawRate;     // + turning right
            float rawUpRate = -LookMotion.SpreadPitchRate;   // + looking up (EFT pitch + is down)
            // The raw rate is the frame's turn over the frame's real time, so it holds the same value for every step
            // of a frame and does not alternate. LookTrail averages it over RATE_SMOOTHING_SECONDS.
            // CurrentWeaponWeight is the weapon weight in kg; normalised to a 3.5 kg rifle and bounded, so a 10 kg
            // machine gun trails twice as far as a rifle rather than three times.
            float weightFactor = IdleTremor.WeightFactor(HeldWeaponState.CurrentWeaponWeight);
            _strength = FPTweakPlugin.LookSwayMulti.Value * weightFactor
                        * SharedTransitionWeights.AimAttenuation(FPTweakPlugin.LookSwayInAds.Value, FPTweakPlugin.LookSwayInActiveAim.Value);
            SharedTransitionWeights.Publish(SharedTransitionWeights.Layer.LookSway, _strength);
            float aim = SharedTransitionWeights.Aim;
            float keep = AimCarry.Keep(_aimPrev, aim);
            _aimPrev = aim;
            if (keep < 1f)
            {
                _trail.Scale(keep);
                _slide.Scale(keep);
                _yawChain.Scale(keep);
            }
            StepWeaponSway(dt);

            float lag = FPTweakPlugin.LookSwayLagSeconds.Value;
            float max = FPTweakPlugin.LookSwayMaxAngle.Value;
            // The torso lags: turning right leaves it turned left of the view; looking up leaves it pitched down. The
            // maximum is a soft limit (max x tanh(x / max)), so fast looks approach it without a corner.
            // The spring carries the offset to the target (see LookTrail.Step).
            _trail.Step(rawYawRate, -rawUpRate, dt, RATE_SMOOTHING_SECONDS, lag, _strength, FPTweakPlugin.LookSwayVerticalStrength.Value, max, FPTweakPlugin.LookSwayResponse.Value);

            if (!_trail.IsFinite)
            {
                if (!_loggedNonFinite)
                {
                    _loggedNonFinite = true;
                    PluginLog.Logger?.LogWarning($"[LookSway] non-finite state (yaw rate {rawYawRate}, up rate {rawUpRate}, strength {_strength}); reset to 0");
                }
                _trail.Reset();
            }
        }

        // True when this frame's movement lean (DirectionalSway rotation) is carried about the look sway pivot:
        // setting on, directional sway on, first person with a camera, no blindfire or mounted weapon, two shoulder
        // bones. Cached per frame.
        public static bool CarriesMovement(Player player, Transform camera)
        {
            if (Time.frameCount == _carryFrame) return _carries;
            _carryFrame = Time.frameCount;
            Transform[] sh = player != null ? player.PlayerBones?.Shoulders : null;
            _carries = FPTweakPlugin.IsMovementSwayOnPivot.Value && FPTweakPlugin.DirectionalSwayOn
                       && player != null && player.FirstPersonPointOfView && camera != null
                       && !AnimStateReader.IsBlindfire && !HeldWeaponState.IsUsingMounted
                       && sh != null && sh.Length >= 2 && sh[0] != null && sh[1] != null;
            return _carries;
        }

        // Computes this frame's rotation and pivot once; false when nothing is to be applied.
        static bool Prepare(Player player, Transform camera)
        {
            if (Time.frameCount == _frame) return _active;
            _frame = Time.frameCount;
            _active = false;
            _mvYaw = _mvPitch = 0f;
            if (!ReferenceEquals(player, _player))
            {
                _player = player;
                _trail.Reset();
                _slide.Reset(); _yawChain.Reset();
                for (int i = 0; i < 2; i++) _written[i] = false;
            }
            bool carried = CarriesMovement(player, camera);
            if ((!FPTweakPlugin.LookSwayOn && !carried) || player == null || camera == null || !player.FirstPersonPointOfView) return false;
            if (AnimStateReader.IsBlindfire || HeldWeaponState.IsUsingMounted) return false;

            float a = FPTweakPlugin.Instance != null ? FPTweakPlugin.Instance.SimAlpha : 1f;
            bool lsOn = FPTweakPlugin.LookSwayOn;
            float mvYaw = carried ? DirectionalSway.MovementYawDeg(a) : 0f, mvPitch = carried ? DirectionalSway.MovementPitchDeg(a) : 0f;
            float yaw = mvYaw + (lsOn ? Mathf.Lerp(_trail.YawPrev, _trail.Yaw, a) : 0f);
            float pitch = mvPitch + (lsOn ? Mathf.Lerp(_trail.PitchPrev, _trail.Pitch, a) : 0f);
            if (Mathf.Abs(yaw) < 1e-4f && Mathf.Abs(pitch) < 1e-4f) return false;

            // Pivot: the shooting shoulder joint (PlayerBones.Shoulders = Base HumanLUpperarm, Base HumanRUpperarm),
            // where the stock sits, so the weapon turns about the shoulder and the muzzle swings instead of the whole
            // weapon shifting sideways. Both shoulders turn as one system; settings 0 to 1 slide the pivot from the
            // middle between them (a twist about the spine) to the shooting shoulder. A pivot near the eye reads as a
            // shift, because the shoulder sits at about the eye's depth and every point of the weapon then appears to
            // move by about the same angle. Settings 1 to 2 move the pivot to the grip hand and 2 to 3 slide it to
            // the support hand, so the grip and the handguard move in opposite directions and the turn reads as the
            // weapon rotating.
            Transform[] shoulders = player.PlayerBones?.Shoulders;
            if (shoulders == null || shoulders.Length < 2 || shoulders[0] == null || shoulders[1] == null) return false;
            Vector3 middle = (shoulders[0].position + shoulders[1].position) * 0.5f;
            Vector3 shooting = shoulders[StanceState.IsLeftShoulder ? 0 : 1].position;
            float pivotSetting = Mathf.Clamp(FPTweakPlugin.LookSwayPivot.Value, 0f, 3f);
            if (pivotSetting <= 1f)
            {
                _pivot = Vector3.Lerp(middle, shooting, pivotSetting);
            }
            else
            {
                // The grip hand is the palm nearer the shooting shoulder, the support hand the other (last frame's
                // solved pose).
                Transform left = player.PlayerBones.LeftPalm, right = player.PlayerBones.RightPalm;
                Transform grip = right, support = left;
                if (left != null && (right == null || (left.position - shooting).sqrMagnitude < (right.position - shooting).sqrMagnitude))
                {
                    grip = left;
                    support = right;
                }
                if (grip == null)
                    _pivot = shooting;
                else if (pivotSetting <= 2f || support == null)
                    _pivot = Vector3.Lerp(shooting, grip.position, Mathf.Min(pivotSetting, 2f) - 1f);
                else
                    _pivot = Vector3.Lerp(grip.position, support.position, pivotSetting - 2f);
            }
            _rotation = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(pitch, camera.right);
            // Signs: weapon-local Z (up) gives yaw about world up and weapon-local X gives pitch about camera.right,
            // both kept positive.
            _mvYaw = mvYaw; _mvPitch = mvPitch;
            _active = true;
            return true;
        }

        // Rotates the weapon root about the shoulder pivot. Called from the hand-layer pass after its write
        // (HandLayerCameraPatch, inside Player.VisualPass -> ProcessEffectors).
        public static void ApplyToWeapon(Player player, Transform weaponRootAnim, Transform camera)
        {
            if (weaponRootAnim == null || !Prepare(player, camera)) return;
            weaponRootAnim.SetPositionAndRotation(_pivot + _rotation * (weaponRootAnim.position - _pivot),
                                                  _rotation * weaponRootAnim.rotation);
        }

        // Puts a shoulder back to its unrotated pose if it still holds the pose that was written (SetShoulders
        // prefix), so the rotation never accumulates.
        public static void RestoreShoulders(PlayerBones bones)
        {
            Transform[] shoulders = bones?.Shoulders;
            if (shoulders == null) return;
            for (int i = 0; i < 2 && i < shoulders.Length; i++)
            {
                Transform s = shoulders[i];
                if (!_written[i] || s == null) continue;
                _written[i] = false;
                // Local poses, so a parent that moved since (walking, the body turning) does not defeat the check.
                if ((s.localPosition - _writtenPos[i]).sqrMagnitude < 1e-12f && Quaternion.Angle(s.localRotation, _writtenRot[i]) < 1e-3f)
                {
                    s.localPosition = _basePos[i];
                    s.localRotation = _baseRot[i];
                    _restores++;
                }
            }
        }

        // Rotates both shoulder bones by this frame's rotation about the pivot (IkProcess prefix, before the arm IK).
        // Player.IkApply then solves both arms from the turned shoulders to the hand markers on the turned weapon, so
        // the hands stay on the weapon.
        public static void ApplyToShoulders(Player player)
        {
            if (player == null || !player.IsYourPlayer) return;
            // A frame where SetShoulders did not run would otherwise stack this rotation on last frame's.
            RestoreShoulders(player.PlayerBones);
            if (Time.frameCount != _frame || !_active) return;
            Transform[] shoulders = player.PlayerBones?.Shoulders;
            if (shoulders == null) return;
            if (!_loggedShoulders)
            {
                _loggedShoulders = true;
                if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[LookSway] shoulders: {(shoulders.Length > 0 && shoulders[0] != null ? shoulders[0].name : "none")}, " +
                    $"{(shoulders.Length > 1 && shoulders[1] != null ? shoulders[1].name : "none")}; pivot {(StanceState.IsLeftShoulder ? "left" : "right")} shoulder");
            }
            for (int i = 0; i < 2 && i < shoulders.Length; i++)
            {
                Transform s = shoulders[i];
                if (s == null) continue;
                _basePos[i] = s.localPosition;
                _baseRot[i] = s.localRotation;
                s.SetPositionAndRotation(_pivot + _rotation * (s.position - _pivot), _rotation * s.rotation);
                _writtenPos[i] = s.localPosition;
                _writtenRot[i] = s.localRotation;
                _written[i] = true;
                _shoulderWrites++;
            }
        }

        internal static void ReleaseRaidReferences()
        {
            _player = null;
        }
    }
}
