using System;

namespace Aero.FPTweak.Motion
{
    // Scaling rules of the idle hand tremor. No engine types, so the rules can be tested on their own.
    internal static class IdleTremor
    {
        const float REFERENCE_WEAPON_KG = 3.5f;
        const float HOLDING_BREATH_FACTOR = 0.15f;   // the factor the game applies to its breath and shake intensity while holding breath
        const float BREATH_TIME_CONSTANT = 0.2f;     // seconds

        // Weapon weight relative to a 3.5 kg rifle, limited to 0.5 to 2 so a very light or very heavy weapon stays in
        // range.
        public static float WeightFactor(float kg)
        {
            float f = kg / REFERENCE_WEAPON_KG;
            return f < 0.5f ? 0.5f : (f > 2f ? 2f : f);
        }

        // Moves the breath factor exponentially toward the holding-breath value, or back to 1 when not holding. The
        // result does not depend on how the time is split into frames.
        public static float StepBreath(float current, bool holding, float dt)
        {
            if (dt <= 0f) return current;
            float target = holding ? HOLDING_BREATH_FACTOR : 1f;
            float k = 1f - (float)Math.Exp(-dt / BREATH_TIME_CONSTANT);
            return current + (target - current) * k;
        }
    }
}
