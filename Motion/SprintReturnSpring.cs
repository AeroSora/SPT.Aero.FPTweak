using ViewmodelMod;

namespace Aero.FPTweak.Motion
{
    // The sprint pose weight as a damped spring, that returns it to idle the way the tac sprint layer
    // does. The step (the spring constants) comes from the caller, so there is one set of constants. No Unity types,
    // so it is tested without the game.
    internal sealed class SprintReturnSpring
    {
        const float REST_VALUE = 0.001f, REST_SPEED = 0.01f;

        public float Value { get; private set; }
        public float Velocity { get; private set; }
        public bool Active { get; private set; }

        // Starts from a weight already shown, at rest, so the pose does not jump.
        public void Start(float from) { Value = from; Velocity = 0f; Active = true; }

        public void Reset() { Value = 0f; Velocity = 0f; Active = false; }

        // While sprinting the weight follows target; otherwise it returns to 0. The spring ends once it is at rest on
        // its goal: then the value is exactly the goal when not sprinting, and the caller takes the animation weight
        // when sprinting.
        public void Step(bool sprinting, float target, DampedSpring step)
        {
            if (!Active) return;
            float goal = sprinting ? target : 0f;
            float x = Value - goal;
            float v = Velocity;
            Value = goal + x * step.PositionFromPosition + v * step.PositionFromVelocity;
            Velocity = x * step.VelocityFromPosition + v * step.VelocityFromVelocity;
            float off = Value - goal;
            if ((off < 0f ? -off : off) < REST_VALUE && (Velocity < 0f ? -Velocity : Velocity) < REST_SPEED)
            {
                Active = false;
                Velocity = 0f;
                if (!sprinting) Value = 0f;
            }
        }
    }
}
