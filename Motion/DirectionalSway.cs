using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Directional sway: while moving, the weapon leans into the movement. Sidesteps shift and roll it sideways;
    // walking forward or back pitches it. Strength: pure directions count 1, diagonals 0.5, and moving backward while
    // strafing leans the other way. Targets scale with movement speed (0.1 to 1 of walking pace), weapon weight, the
    // ADS blend and the active-aim weight. Smoothing is exponential in time (1 - e^(-rate*dt)), so the chase does not
    // depend on the simulation step. Losing the cheek weld (stock folded or stockless) fades the sway out at
    // CheekWeldFadeRate instead of zeroing it in one step. Simulate runs in FPTweakPlugin's fixed step; Get is read
    // at render time by the hand-layer patch.
    internal static class DirectionalSway
    {
        const float CheekWeldFadeRate = 10f;

        static float _lateralPos, _projectedPos, _lateralRotDeg, _verticalRotDeg;
        static float _lateralRotDegPrev, _verticalRotDegPrev, _targetYawDeg, _targetPitchDeg;
        static float _lateralPosPrev, _projectedPosPrev;
        static bool _rotOnWeapon;
        static float _cheekWeight = 1f;

        // Lateral and vertical direction values from the movement signs (pure 1, diagonal 0.5). Backward diagonals
        // brace the other way.
        static void DirectionValues(int side, int forward, out float lateral, out float vertical)
        {
            if (side != 0 && forward != 0)
            {
                lateral = 0.5f * side * forward;
                vertical = 0.5f * forward;
            }
            else
            {
                lateral = side;
                vertical = forward;
            }
        }

        // Converts a quaternion-component sized setting value into the equivalent angle in degrees. The rotation is
        // built from angles (Quaternion.Euler); for one axis a component value v equals an angle of 2*asin(v).
        static float ComponentToDegrees(float component) => 2f * Mathf.Asin(Mathf.Clamp(component, -1f, 1f)) * Mathf.Rad2Deg;

        public static void Simulate(float dt)
        {
            if (dt <= 0f) return;
            _lateralRotDegPrev = _lateralRotDeg; _verticalRotDegPrev = _verticalRotDeg;
            _lateralPosPrev = _lateralPos; _projectedPosPrev = _projectedPos;
            DirectionValues(MotionReader.MoveSide, MotionReader.MoveForward, out float lateral, out float vertical);

            float speed = MotionReader.GetNormalSpeed();
            float adsBlend = SharedTransitionWeights.AdsBlend(1f, FPTweakPlugin.SidestepSwayDuringAds.Value);
            SharedTransitionWeights.Publish(SharedTransitionWeights.Layer.DirectionalSway, adsBlend);
            float activeAim = Mathf.Lerp(1f, FPTweakPlugin.DirectionalSwayInActiveAim.Value, SharedTransitionWeights.ActiveAim);

            float cheekTarget = HeldWeaponState.HasCheekWeld() ? 1f : 0f;
            _cheekWeight = Mathf.MoveTowards(_cheekWeight, cheekTarget, CheekWeldFadeRate * dt);

            float scale = Mathf.Clamp(speed, 0.1f, 1f) * HeldWeaponState.CurrentWeaponWeight * adsBlend * activeAim
                          * FPTweakPlugin.SidestepSwayStrength.Value * _cheekWeight;
            float lateralScaled = lateral * scale;
            float verticalScaled = vertical * scale;

            float lateralPosTarget = FPTweakPlugin.SidestepPositionX.Value * lateralScaled;
            float projectedPosTarget = FPTweakPlugin.SidestepPositionZ.Value * lateralScaled;
            float lateralRotTarget = ComponentToDegrees(FPTweakPlugin.SidestepLeanZ.Value * lateralScaled);
            float verticalRotTarget = ComponentToDegrees(FPTweakPlugin.ForwardBackPitchX.Value * verticalScaled);

            _targetYawDeg = lateralRotTarget; _targetPitchDeg = verticalRotTarget;

            float rate = FPTweakPlugin.SidestepSwayChangeSpeed.Value * Mathf.Clamp(speed, 0.5f, 1f);
            float k = 1f - Mathf.Exp(-rate * dt);
            _lateralPos += (lateralPosTarget - _lateralPos) * k;
            _projectedPos += (projectedPosTarget - _projectedPos) * k;
            _lateralRotDeg += (lateralRotTarget - _lateralRotDeg) * k;
            _verticalRotDeg += (verticalRotTarget - _verticalRotDeg) * k;
        }

        // Position terms always; rotation only when includeRotation (false when LookSway carries it about its pivot).
        public static void Get(out Vector3 position, out Quaternion rotation, bool includeRotation = true)
        {
            if (!FPTweakPlugin.DirectionalSwayOn)
            {
                position = Vector3.zero;
                rotation = Quaternion.identity;
                _rotOnWeapon = false;
                return;
            }
            float a = FPTweakPlugin.Instance != null ? FPTweakPlugin.Instance.SimAlpha : 1f;
            position = new Vector3(Mathf.Lerp(_lateralPosPrev, _lateralPos, a), 0f, Mathf.Lerp(_projectedPosPrev, _projectedPos, a));
            rotation = includeRotation
                ? Quaternion.Euler(Mathf.Lerp(_verticalRotDegPrev, _verticalRotDeg, a), 0f, Mathf.Lerp(_lateralRotDegPrev, _lateralRotDeg, a))
                : Quaternion.identity;
            _rotOnWeapon = includeRotation;
        }

        // Movement lean as yaw (weapon-local Z) and pitch (weapon-local X) in degrees, interpolated between sim steps.
        public static float MovementYawDeg(float alpha) => FPTweakPlugin.DirectionalSwayOn ? Mathf.Lerp(_lateralRotDegPrev, _lateralRotDeg, alpha) : 0f;
        public static float MovementPitchDeg(float alpha) => FPTweakPlugin.DirectionalSwayOn ? Mathf.Lerp(_verticalRotDegPrev, _verticalRotDeg, alpha) : 0f;

        public static float DiagTargetYawDeg => _targetYawDeg;
        public static float DiagTargetPitchDeg => _targetPitchDeg;
        public static bool DiagRotOnWeapon => _rotOnWeapon;

        public static float DiagLateralPos => _lateralPos;
        public static float DiagProjectedPos => _projectedPos;
        public static float DiagLateralRotDeg => _lateralRotDeg;
        public static float DiagVerticalRotDeg => _verticalRotDeg;
    }
}
