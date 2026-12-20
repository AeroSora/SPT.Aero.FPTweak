using System;

namespace Aero.FPTweak.Motion
{
    // Parallax strength by weapon and sight. A stocked weapon not on iron sights keeps 1; iron sights and a missing
    // stock each bring their own factor, blended in by the aim weight. Free of game types so it can be tested alone.
    internal static class ParallaxSightScale
    {
        // Time constant of Step, in seconds.
        const float TIME_CONSTANT = 0.1f;

        // The factor for the current weapon and sight: the hipfire factor (1 with a stock, otherwise the unstocked
        // value) toward the aimed factor by the aim weight. Only iron sights change the aimed factor.
        public static float Target(bool stocked, bool ironSights, float aimWeight, float stockedIron, float unstocked, float unstockedIron)
        {
            float hip = stocked ? 1f : unstocked;
            float aimed = ironSights ? (stocked ? stockedIron : unstockedIron) : hip;
            return hip + (aimed - hip) * aimWeight;
        }

        // Moves current toward target exponentially, independent of the frame rate.
        public static float Step(float current, float target, float dt)
        {
            if (dt <= 0f) return current;
            return target + (current - target) * (float)Math.Exp(-dt / TIME_CONSTANT);
        }
    }
}
