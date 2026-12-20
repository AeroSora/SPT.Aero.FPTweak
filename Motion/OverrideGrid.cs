using System;

namespace Aero.FPTweak.Motion
{
    // The grid every per-weapon override value lies on: bob intensity in steps of 0.25, supplement
    // angles in steps of 0.5 degrees, supplement positions in steps of 0.005 m. Rounding is done in
    // decimal so a value near a half step does not flip on float noise; halves go away from zero and
    // the result is never negative zero. No Unity types, so it compiles in the tests.
    internal static class OverrideGrid
    {
        public static float Bob(float value) { return Snap(value, 0.25m); }
        public static float Angle(float value) { return Snap(value, 0.5m); }
        public static float Position(float value) { return Snap(value, 0.005m); }

        static float Snap(float value, decimal step)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return value;
            decimal steps = Math.Round((decimal)value / step, MidpointRounding.AwayFromZero);
            if (steps == 0m) return 0f;
            return (float)(steps * step);
        }
    }
}
