namespace Aero.FPTweak.Motion
{
    // Plain arithmetic for the wall handover: the game's pull-back at a wall crossfades into the custom stow instead
    // of returning to neutral before the stow has begun. No Unity or game types, so it is testable on its own.
    public static class StowHandover
    {
        // The game's own overlap value (TurnAwayEffector.Process) applied to the unforced depth, held at 1.
        public static float Follow(float value, float depth, float threshold, float inRate, float outRate, float dt, bool mounted)
        {
            float num = threshold > 0f ? depth / threshold : 0f;
            if (mounted) num = num < 0f ? 0f : (num > 1f ? 1f : num);
            float t = (num > value ? inRate : outRate) * dt;
            t = t < 0f ? 0f : (t > 1f ? 1f : t);
            float next = value + (num - value) * t;
            return next > 1f ? 1f : next;
        }

        // Unity's SmoothDamp on a float, same arithmetic as Vector3.SmoothDamp.
        public static float Damp(float current, float target, ref float velocity, float smoothTime, float dt)
        {
            if (dt <= 0f) return current;
            smoothTime = smoothTime > 0.0001f ? smoothTime : 0.0001f;
            float omega = 2f / smoothTime;
            float x = omega * dt;
            float exp = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
            float change = current - target;
            float temp = (velocity + omega * change) * dt;
            velocity = (velocity - omega * temp) * exp;
            float output = target + (change + temp) * exp;
            if ((target - current > 0f) == (output > target))
            {
                output = target;
                velocity = (output - target) / dt;
            }
            return output;
        }
    }
}
