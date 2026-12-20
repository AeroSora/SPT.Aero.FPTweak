using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Extra weapon rotation while leaning (Q/E body lean). Purely additive: the output Quaternion is multiplied into
    // the aggregator's totalRotation (see HandLayerCameraPatch), so it layers on top of the vanilla viewmodel like
    // sway and parallax and never replaces or writes vanilla state. It does not touch shouldering or left stance; it
    // only reads MotionReader.LeanNormal (MovementContext.Tilt / 5, so -1 is full left and +1 is full right) and
    // produces a rotation. Roll (cant) rotates the gun around its own barrel, so the muzzle keeps pointing forward
    // and the reticle and laser stay aligned. Pitch and yaw move the muzzle and offset the point of aim, so ADS has
    // its own separate, attenuated values to protect sights.
    internal static class LeanRotationController
    {
        static Vector3 _current = Vector3.zero; // smoothed euler output (degrees)
        static Vector3 _currentPrev = Vector3.zero; // _current at the start of the last step (render interpolation)
        static float _immunity;                 // 0..1: lean tilt suppressed while a stance/wall pose is shown

        // Fixed-timestep tick (FPTweakPlugin.Simulate). Reads lean and eases toward the target. Hipfire and ADS have
        // independent pitch, yaw and roll sets so ADS lean can stay tight without touching the hipfire feel; the
        // smoothing eases between them on ADS in and out.
        public static void Simulate(float dt)
        {
            _currentPrev = _current;
            Vector3 target = Vector3.zero;
            if (FPTweakPlugin.LeanWeaponTurnOn)
            {
                float lean = MotionReader.LeanNormal; // -1..1
                Vector3 axes = MotionReader.IsAiming
                    ? new Vector3(
                        FPTweakPlugin.LeanWeaponPitchAds?.Value ?? 0f,
                        FPTweakPlugin.LeanWeaponYawAds?.Value ?? 0f,
                        FPTweakPlugin.LeanWeaponRollAds?.Value ?? 0f)
                    : new Vector3(
                        FPTweakPlugin.LeanWeaponPitch?.Value ?? 0f,
                        FPTweakPlugin.LeanWeaponYaw?.Value ?? 0f,
                        FPTweakPlugin.LeanWeaponRoll?.Value ?? 0f);
                target = axes * lean;
            }
            // Poses of the registered pose layer, the wall stow and the corner adjust carry their own
            // authored orientation; the lean tilt is faded out while one is shown (ADS suspends the pose layer).
            bool stancePose = !MotionReader.IsAiming && ViewmodelMod.WeaponPoseLayer.Current.PoseId != 0;
            bool immune = stancePose || ViewmodelMod.WallStow.IsActive || Mathf.Abs(CornerPose.Side) > 0.05f;
            _immunity = Mathf.MoveTowards(_immunity, immune ? 1f : 0f, dt * 5f);
            target *= 1f - _immunity;
            float rate = Mathf.Clamp01(dt * (FPTweakPlugin.LeanWeaponRotSpeed?.Value ?? 7f));
            _current = Vector3.Lerp(_current, target, rate);
        }

        // Additive rotation to multiply into totalRotation. Close to identity near neutral.
        public static Quaternion GetLeanRotation()
        {
            float a = FPTweakPlugin.Instance != null ? FPTweakPlugin.Instance.SimAlpha : 1f;
            return Quaternion.Euler(Vector3.Lerp(_currentPrev, _current, a));
        }

        // Diagnostic accessor.
        public static Vector3 DiagCurrent => _current;
    }
}
