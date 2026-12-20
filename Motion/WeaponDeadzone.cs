using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Weapon deadzone ("viewport delay"): the head follows the look with a lead that grows with the turn rate. The
    // model is HeadFollowModel, driven by the smoothed yaw rate from LookMotion. Gain is the View delay strength
    // times the weapon weight factor times the state strength; the state strength blends normal, pose layer, active
    // aim and ADS with cheek weld by their shared transition weights (precedence ADS, active aim, pose layer,
    // normal). LookStep converts the gain to the model's time constants and lead time. Simulate runs in the fixed
    // step after LookMotion; Apply is called from HeadRotationPatch per render frame.
    internal static class WeaponDeadzone
    {
        static HeadFollowModel _model;
        static SampledFloat _out; // committed per step; Apply samples it between the last two steps
        static bool _loggedNonFinite;

        public static void Simulate(float dt)
        {
            _out.BeginStep();
            float notAds = Mathf.Lerp(
                Mathf.Lerp(1f, ViewmodelMod.WeaponPoseLayer.Current.ViewDelayScale, SharedTransitionWeights.CustomStance),
                FPTweakPlugin.DeadzoneDuringActiveAim.Value, SharedTransitionWeights.ActiveAim);
            float stateStrength = SharedTransitionWeights.AdsBlend(notAds, FPTweakPlugin.ViewDelayWhileAiming.Value, HeldWeaponState.HasCheekWeld() ? 1f : 0f);
            SharedTransitionWeights.Publish(SharedTransitionWeights.Layer.Deadzone, stateStrength);
            float gain = FPTweakPlugin.ViewDelayStrength.Value * HeldWeaponState.CurrentWeaponWeight * stateStrength;

            _model.Step(LookMotion.YawRate, dt,
                LookStep.TimeConstantFromRate(FPTweakPlugin.DeadzoneIntegratorSmoothRate.Value),
                LookStep.DeadzoneLeadSeconds(FPTweakPlugin.DeadzoneHorizRotScale.Value, gain),
                LookStep.TimeConstantFromRate(FPTweakPlugin.HeadFollowWeaponSpeed.Value));

            if (!_model.IsFinite)
            {
                if (!_loggedNonFinite)
                {
                    _loggedNonFinite = true;
                    PluginLog.Logger?.LogWarning($"[WeaponDeadzone] non-finite state (yaw rate {LookMotion.YawRate}, gain {gain}); reset to 0");
                }
                _model.Reset();
                _out.Reset(0f);
            }
            _out.Commit(_model.Offset);
        }

        // Adds the deadzone offset to the head yaw.
        public static Vector3 Apply(Vector3 headRotation)
        {
            float a = FPTweakPlugin.Instance != null ? FPTweakPlugin.Instance.SimAlpha : 1f;
            headRotation.y += _out.Sample(a);
            return headRotation;
        }

        public static float Offset => _model.Offset;
    }
}
