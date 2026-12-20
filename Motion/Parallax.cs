using EFT;
using EFT.Animations;
using EFT.AssetsManager;
using EFT.InventoryLogic;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Parallax: while the view turns, the weapon lags behind it and catches up when the turn stops. Each axis is a
    // TurnLagModel driven by the look turn from LookMotion. Yaw gives a sideways shift (weapon-root local X) and a
    // turn about local Z, the weapon's up axis. Pitch drops the weapon and pitches the muzzle down when looking up,
    // and the reverse, scaled by "Parallax vertical strength"; it is built in camera axes because the rig's local Y
    // is the depth axis and the bore axis, and is applied after the hand-layer rotation write. Strength follows the
    // pose layer and active aim by their shared weights, ADS with a cheek weld by the shared aim weight plus the
    // per-shot kick, then ParallaxSightScale. Simulate runs in the fixed step; Get and ApplyVertical are read at
    // render time by the hand-layer patch.
    internal static class Parallax
    {
        // Turn-memory bound before the size multipliers, in the settings' original units (LookStep converts it).
        const float BACKLOG_LIMIT_BASE = 0.2f;
        const float OUTPUT_ROTATION_SCALE = 100f;

        static TurnLagModel _yaw, _pitch;
        static ParallaxShotKickCore _shotKick;
        static Player _player;
        static bool _loggedNonFinite;
        static float _adsAttenuation = 1f;
        static float _weight = 1f;
        static float _sightScale = 1f;

        // Render-time interpolation snapshots: yaw shift (m), yaw turn (deg), vertical drop (m), muzzle pitch (deg).
        static Vector4 _outPrev, _outCurrent;

        public static void Simulate(float dt)
        {
            if (_player == null || dt <= 0f) return;

            float stanceMulti = Mathf.Lerp(
                Mathf.Lerp(1f, ViewmodelMod.WeaponPoseLayer.Current.ParallaxScale, SharedTransitionWeights.CustomStance),
                FPTweakPlugin.ParallaxInActiveAim.Value, SharedTransitionWeights.ActiveAim);
            float backlogLimit = BACKLOG_LIMIT_BASE * FPTweakPlugin.ParallaxDriftSize.Value
                                 * FPTweakPlugin.ParallaxBalanceSubstitute.Value * stanceMulti;

            // Fast turns attenuate the parallax: 1 when still, 0 at ParallaxFadeSpeed and above, squared.
            float still = 1f - Mathf.Clamp01(LookMotion.Speed / LookStep.ParallaxFadeSpeed);
            float pistolExtra = HeldWeaponState.IsPistol ? FPTweakPlugin.PistolParallaxExtra.Value : 1f;
            float strength = FPTweakPlugin.ParallaxStrength.Value * SwayGains.MotionWeight(HeldWeaponState.RawWeaponWeight, FPTweakPlugin.WeightInfluenceMulti.Value) * pistolExtra * stanceMulti
                             * still * still;
            strength = strength * strength / 100f;

            float sprintBoost = (MotionReader.IsSprinting && FPTweakPlugin.SprintLagReduction != null)
                ? 1f + FPTweakPlugin.SprintLagReduction.Value * 3f
                : 1f;
            float chaseTau = LookStep.TimeConstantFromRate(FPTweakPlugin.ParallaxCatchupSpeed.Value * sprintBoost);
            float rotationClamp = HeldWeaponState.IsPistol ? FPTweakPlugin.ParallaxMaxPistols.Value : FPTweakPlugin.ParallaxMaxRifles.Value;
            float smoothTau = LookStep.TimeConstantFromRate(FPTweakPlugin.ParallaxOutputSmoothing.Value);
            float lag = LookStep.ParallaxLagPerDegree(strength);
            float memoryLimit = LookStep.ParallaxMemoryLimit(backlogLimit);

            float memoryTau = LookStep.TimeConstantFromRate(FPTweakPlugin.ParallaxRecoverySpeed.Value);
            _yaw.Step(LookMotion.StepYaw / dt, dt, memoryTau, memoryLimit, lag, chaseTau, rotationClamp, smoothTau);
            _pitch.Step(LookMotion.StepPitch / dt, dt, memoryTau, memoryLimit, lag, chaseTau, rotationClamp, smoothTau);

            // ADS: the shared aim weight toward the ADS strength, only with a cheek weld; plus the shot kick.
            _shotKick.Decay(dt, FPTweakPlugin.ShotKickRecoverySpeed.Value);
            _adsAttenuation = SharedTransitionWeights.AdsBlend(1f, FPTweakPlugin.ParallaxWhileAiming.Value, HeldWeaponState.HasCheekWeld() ? 1f : 0f);
            float sightTarget = SightScaleTarget();
            _sightScale = ParallaxSightScale.Step(_sightScale, sightTarget, dt);
            _weight = (_adsAttenuation + _shotKick.Kick) * _sightScale;
            SharedTransitionWeights.Publish(SharedTransitionWeights.Layer.Parallax, _weight);

            if (!_yaw.IsFinite || !_pitch.IsFinite || float.IsNaN(_weight) || float.IsInfinity(_weight))
            {
                if (!_loggedNonFinite)
                {
                    _loggedNonFinite = true;
                    PluginLog.Logger?.LogWarning($"[Parallax] non-finite state (turn {LookMotion.StepYaw}, {LookMotion.StepPitch}, strength {strength}, weight {_weight}); reset to 0");
                }
                _yaw.Reset();
                _pitch.Reset();
                _shotKick.Kick = 0f;
                _adsAttenuation = 1f;
                _sightScale = float.IsNaN(sightTarget) || float.IsInfinity(sightTarget) ? 1f : sightTarget;
                _weight = _sightScale;
            }

            _outPrev = _outCurrent;
            if (AnimStateReader.IsBlindfire || HeldWeaponState.IsUsingMounted)
            {
                _outCurrent = Vector4.zero;
                return;
            }
            float verticalGain = FPTweakPlugin.ParallaxVerticalStrength.Value;
            _outCurrent = new Vector4(
                _yaw.Position * _weight,
                -_yaw.Rotation * OUTPUT_ROTATION_SCALE * _weight,
                // Looking up makes pitch motion positive (EFT pitch is positive looking down): the weapon drops and
                // its muzzle pitches down, lagging the view.
                _pitch.Position * _weight * verticalGain,
                _pitch.Rotation * OUTPUT_ROTATION_SCALE * _weight * verticalGain);
        }

        static float SightScaleTarget()
        {
            return ParallaxSightScale.Target(HeldWeaponState.HasCheekWeld(), IsIronSights(_player), SharedTransitionWeights.Aim,
                FPTweakPlugin.ParallaxOnIronSights.Value, FPTweakPlugin.ParallaxWithoutStock.Value, FPTweakPlugin.ParallaxWithoutStockOnIronSights.Value);
        }

        // True when the active sight is a built-in or fitted iron sight: not a magnified mode and not a collimator.
        // The sight list and index are checked first because reading CurrentScope throws on an empty list.
        static bool IsIronSights(Player player)
        {
            ProceduralWeaponAnimation pwa = player == null ? null : player.ProceduralWeaponAnimation;
            if (pwa == null || pwa.ScopeAimTransforms == null || pwa.ScopeAimTransforms.Count == 0 || pwa.AimIndex < 0) return false;
            ProceduralWeaponAnimation.SightNBone scope = pwa.CurrentScope;
            if (scope == null || scope.IsOptic) return false;
            ScopePrefabCache cache = scope.ScopePrefabCache;
            return cache == null || !cache.HasCollimators;
        }

        static Vector4 Interpolated()
        {
            return Vector4.Lerp(_outPrev, _outCurrent, FPTweakPlugin.Instance.SimAlpha);
        }

        // Horizontal parallax for the hand-layer accumulation: a shift on weapon-root local X and a turn about local
        // Z. Captures the local player on first use (the simulation runs only while a firearm player is captured).
        public static void Get(Player player, out Vector3 position, out Quaternion rotation)
        {
            if (!ReferenceEquals(player, _player))
            {
                _player = player;
                _sightScale = SightScaleTarget();
                _yaw.Reset();
                _pitch.Reset();
                _outPrev = _outCurrent = Vector4.zero;
            }
            if (_player == null)
            {
                position = Vector3.zero;
                rotation = Quaternion.identity;
                return;
            }
            Vector4 o = Interpolated();
            position = new Vector3(o.x, 0f, 0f);
            rotation = Quaternion.Euler(0f, 0f, o.y);
        }

        // Vertical parallax, in camera axes: drops the weapon along the camera's down axis and pitches it about the
        // camera's right axis (positive = muzzle down). Called after the hand-layer write.
        public static void ApplyVertical(Transform weaponRootAnim, Transform camera)
        {
            if (weaponRootAnim == null || camera == null || _player == null) return;
            Vector4 o = Interpolated();
            float drop = o.z, pitchDeg = o.w;
            if (Mathf.Abs(drop) < 1e-7f && Mathf.Abs(pitchDeg) < 1e-5f) return;

            Vector3 worldOffset = -camera.up * drop;
            Transform parent = weaponRootAnim.parent;
            weaponRootAnim.localPosition += parent != null ? Quaternion.Inverse(parent.rotation) * worldOffset : worldOffset;
            Vector3 axisLocal = Quaternion.Inverse(weaponRootAnim.rotation) * camera.right;
            weaponRootAnim.localRotation *= Quaternion.AngleAxis(pitchDeg, axisLocal);
        }

        // Per-shot kick on aimed shots with a cheek weld (WeaponFiredPatch).
        public static void StartNewShot(Weapon weapon)
        {
            if (!FPTweakPlugin.ParallaxOn || weapon == null || weapon.CurrentAmmoTemplate == null) return;
            _shotKick.Shot(weapon.CurrentAmmoTemplate.BulletMassGram, weapon.Weight,
                FPTweakPlugin.ShotKickWeightScale.Value, FPTweakPlugin.ShotKickScale.Value);
        }

        // Diagnostic accessors for the pre-scaling state.
        public static float DiagYawPosition => _yaw.Position;
        public static float DiagPitchPosition => _pitch.Position;
        public static float DiagYawRotation => _yaw.Rotation;
        public static float DiagPitchRotation => _pitch.Rotation;
        public static float DiagWeight => _weight;

        internal static void ReleaseRaidReferences()
        {
            _player = null;
        }
    }
}
