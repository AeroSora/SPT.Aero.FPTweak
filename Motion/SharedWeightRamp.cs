using System;

namespace Aero.FPTweak.Motion
{
    // The arithmetic behind SharedTransitionWeights, free of Unity so it can be tested on its own.
    internal static class SharedWeightRamp
    {
        // Seconds without an update after which the weights re-initialise instead of resuming.
        public const float ResetGapSeconds = 0.5f;

        // Linear progress toward the flag at 1 / fade time. A flag change mid-fade continues from the current
        // progress in the other direction.
        public static float Step(float progress, bool on, float fadeTime, float dt)
        {
            float target = on ? 1f : 0f;
            if (fadeTime <= 0f) return target;
            float delta = Math.Max(0f, dt) / fadeTime;
            if (Math.Abs(target - progress) <= delta) return target;
            return progress + Math.Sign(target - progress) * delta;
        }

        // Smoothstep of the linear progress: the published weight.
        public static float Ease(float progress)
        {
            float p = progress < 0f ? 0f : progress > 1f ? 1f : progress;
            return p * p * (3f - 2f * p);
        }

        // ADS wins over active aim: lerp(lerp(1, activeAim, wActiveAim), ads, wAim).
        public static float AimAttenuation(float ads, float activeAim, float wAim, float wActiveAim)
        {
            float notAds = Lerp(1f, activeAim, wActiveAim);
            return Lerp(notAds, ads, wAim);
        }

        // Why the weights re-initialise this update, or null to resume.
        public static string ResetReason(bool initialised, bool samePlayer, float secondsSinceLastUpdate)
        {
            if (!initialised) return "start";
            if (!samePlayer) return "new player";
            if (secondsSinceLastUpdate > ResetGapSeconds) return "no update for " + secondsSinceLastUpdate.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " s";
            return null;
        }

        // Linear progress a ramped state starts from after a reset: its current flag, with no fade.
        public static float ResetProgress(bool on) => on ? 1f : 0f;

        static float Lerp(float a, float b, float t)
        {
            t = t < 0f ? 0f : t > 1f ? 1f : t;
            return a + (b - a) * t;
        }
    }
}
