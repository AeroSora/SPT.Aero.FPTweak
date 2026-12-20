using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Headbob: camera-side rotation contributions chained into HeadRotationPatch. Three contributions: a footstep
    // camera punch (a discrete pitch and yaw impulse on each footfall with fast decay, yaw kicking opposite per leg),
    // a procedural camera roll opposite the lead foot (alternates sign per step, smoothly lerped), and a sidestep
    // camera lean (Z roll toward the strafe side, full size for pure left or right and 0.7071 of it on diagonals,
    // smoothly engaged and released). All three are Euler degrees, summed into headRot.x (pitch), headRot.y (yaw) and
    // headRot.z (roll), then attenuated by state (hipfire 1, ADS, active aim). It sits next to WeaponDeadzone in the
    // patch chain: deadzone modifies Y only, headbob modifies all three axes additively.
    internal static class HeadbobController
    {
        // Camera kick per sprint step at a Sprint step kick strength of 1.
        const float SPRINT_KICK_PITCH_DEG = 0.5f, SPRINT_KICK_YAW_DEG = 0.2f;

        // Completed per-step outputs (rendered interpolated); footsteps touch only the raw fields below.
        static SampledFloat _outPitch, _outYaw, _outRoll;

        // Punch state (decays per frame).
        static float _punchPitch;
        static float _punchYaw;

        // Procedural roll (lerps to an alternating target per step).
        static float _procRoll;
        static bool  _lastStepLeft;

        // Sidestep lean (lerps to a direction-dependent target).
        static float _sidestepLean;
        // Sideways share of a 45 degree movement (sin 45).
        const float DIAGONAL_SIDE_SHARE = 0.7071f;

        // Called by FootfallTiming.NewStep on every footfall. Triggers the per-step punch impulse and sets the
        // procedural-roll target sign.
        public static void OnFootstep(bool isLeftStep)
        {
            _lastStepLeft = isLeftStep;

            if (FPTweakPlugin.SprintStepKickOn)
            {
                // Sprint uses bigger magnitudes than walk — picked at trigger time so the
                // decay phase is decoupled from sprint-state changes mid-decay.
                bool sprint = MotionReader.IsSprinting;
                float pitchMag = sprint ? FPTweakPlugin.SprintStepKick.Value * SPRINT_KICK_PITCH_DEG
                                        : FPTweakPlugin.HeadbobPunchPitchDeg.Value;
                float yawMag   = sprint ? FPTweakPlugin.SprintStepKick.Value * SPRINT_KICK_YAW_DEG
                                        : FPTweakPlugin.HeadbobPunchYawDeg.Value;
                // Downward pitch on impact. Positive pitch in headRot.x tilts the camera down (the look-at-floor
                // direction) and negative pitch tilts it up; the opposite sign made the screen jump upward on sprint
                // entry.
                _punchPitch = +pitchMag;
                // Asymmetric yaw kick — L step kicks left, R step kicks right.
                _punchYaw   = isLeftStep ? -yawMag : +yawMag;
            }
        }

        // Signed sideways share of the movement: the side sign, scaled down on a diagonal.
        static float SideShare(int side, int forward) => forward != 0 ? side * DIAGONAL_SIDE_SHARE : side;

        // Per-frame tick: decays the punch and lerps the procedural roll and sidestep lean toward their
        // direction-dependent targets.
        public static void Update(float dt)
        {
            _outPitch.BeginStep();
            _outYaw.BeginStep();
            _outRoll.BeginStep();
            // Punch decay toward 0.
            if (FPTweakPlugin.SprintStepKickOn)
            {
                float decay = dt * FPTweakPlugin.HeadbobPunchDecaySpeed.Value;
                _punchPitch = Mathf.Lerp(_punchPitch, 0f, decay);
                _punchYaw   = Mathf.Lerp(_punchYaw,   0f, decay);
            }
            else
            {
                _punchPitch = 0f;
                _punchYaw   = 0f;
            }

            // Procedural roll, alternating sign per step: a left step gives positive roll and a right step negative
            // roll. The sprint variant uses a larger magnitude.
            if (MotionReader.IsPlayerMovement)
            {
                float rollMag = MotionReader.IsSprinting
                    ? FPTweakPlugin.HeadbobRollSprintDeg.Value
                    : FPTweakPlugin.HeadbobRollDeg.Value;
                float rollTarget = _lastStepLeft ? +rollMag : -rollMag;
                _procRoll = Mathf.Lerp(_procRoll, rollTarget, dt * FPTweakPlugin.HeadbobRollLerpSpeed.Value);
            }
            else
            {
                _procRoll = Mathf.Lerp(_procRoll, 0f, dt * FPTweakPlugin.HeadbobRollLerpSpeed.Value);
            }

            // Sidestep lean, scaled by the sideways share of the movement direction (1 for a pure strafe, 0.7071 for
            // a diagonal, 0 for straight forward or back). Left and right keep their sign whether moving forward or
            // backward.
            {
                float sidestepTarget = SideShare(MotionReader.MoveSide, MotionReader.MoveForward) * FPTweakPlugin.HeadbobSidestepLeanDeg.Value;
                _sidestepLean = Mathf.Lerp(_sidestepLean, sidestepTarget, dt * FPTweakPlugin.HeadbobSidestepLeanLerpSpeed.Value);
            }

            _outPitch.Commit(_punchPitch);
            _outYaw.Commit(_punchYaw);
            _outRoll.Commit(_procRoll + _sidestepLean);
        }

        // Returns the total headbob Euler contribution (degrees) to be added to headRot, with state attenuation
        // applied here (hipfire 1, ADS attenuated, active aim attenuated).
        public static Vector3 GetHeadbobRotContribution()
        {
            float stateMulti = SharedTransitionWeights.AdsBlend(
                Mathf.Lerp(1f, FPTweakPlugin.HeadbobActiveAimAttenuation.Value, SharedTransitionWeights.ActiveAim),
                FPTweakPlugin.HeadbobAdsAttenuation.Value);
            SharedTransitionWeights.Publish(SharedTransitionWeights.Layer.Headbob, stateMulti);

            float a = FPTweakPlugin.Instance != null ? FPTweakPlugin.Instance.SimAlpha : 1f;
            return new Vector3(
                _outPitch.Sample(a) * stateMulti,               // X = pitch
                _outYaw.Sample(a)   * stateMulti,               // Y = yaw
                _outRoll.Sample(a)  * stateMulti);              // Z = roll
        }

        // Diagnostic accessors.
        public static float DiagPunchPitch    => _punchPitch;
        public static float DiagPunchYaw      => _punchYaw;
        public static float DiagProcRoll      => _procRoll;
        public static float DiagSidestepLean  => _sidestepLean;
    }
}
