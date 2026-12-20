namespace Aero.FPTweak.Motion
{
    // Raises footfalls from the step timer and alternates the foot.
    internal static class FootfallTiming
    {
        static bool _left;
        static bool _movingAtLastStep;
        static float _seenStepTime;

        public static void NewStep()
        {
            bool moving = MotionReader.IsPlayerMovement;
            _left = (!moving && !_movingAtLastStep) || !_left;
            _movingAtLastStep = moving;
            HeadbobController.OnFootstep(_left);
            ShoulderPivotBob.OnFootstep();
        }

        public static void UpdateStep()
        {
            float stepTime = MotionReader.LastStepTimeAbs;
            bool stepped = MotionReader.IsSprinting
                && MotionReader.IsPlayerMovement
                && _seenStepTime > 0f
                && stepTime != _seenStepTime;
            _seenStepTime = stepTime;
            if (stepped) NewStep();
        }
    }
}
