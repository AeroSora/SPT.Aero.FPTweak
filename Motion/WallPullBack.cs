namespace Aero.FPTweak.Motion
{
    // Sets the three rates the game's wall effector uses for the pull-back pose, the engage and the return, once per
    // effector. The effector's own values are stored when it is taken over and written back once when the setting is
    // switched off.
    public static class WallPullBack
    {
        static TurnAwayEffector _tuned;
        static float _ownPose, _ownIn, _ownOut;

        public static void Apply(TurnAwayEffector effector, bool enabled, float poseRate, float inRate, float outRate)
        {
            if (effector == null) return;
            if (enabled)
            {
                if (ReferenceEquals(effector, _tuned)) return;
                _tuned = effector;
                _ownPose = effector._blendSpeed;
                _ownIn = effector._inSmoothTime;
                _ownOut = effector._outSmoothTime;
                effector._blendSpeed = poseRate;
                effector._inSmoothTime = inRate;
                effector._outSmoothTime = outRate;
            }
            else if (_tuned != null)
            {
                if (ReferenceEquals(effector, _tuned))
                {
                    effector._blendSpeed = _ownPose;
                    effector._inSmoothTime = _ownIn;
                    effector._outSmoothTime = _ownOut;
                }
                _tuned = null;
            }
        }
    }
}
