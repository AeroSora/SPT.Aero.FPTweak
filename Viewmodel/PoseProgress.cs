using System;

namespace ViewmodelMod
{
    // A fade from 0 to 1 and back that moves like the pose springs in SpringGetPatch: the same spring step for one
    // number. It does not use Unity, so it is tested on its own (Tests/PoseStrengths.Tests).
    internal struct PoseProgress
    {
        public float Value;
        public float Velocity;

        // Moves toward 1 when on is true, else toward 0, with the same exact step as SpringGetPatch.SpringStep.
        public void Step(bool on, float stiffness, float dampCoeff, float dt)
        {
            float target = on ? 1f : 0f;
            DampedSpring step = DampedSpring.For(stiffness, dampCoeff, dt);
            float displacement = Value - target;
            float moved = target + displacement * step.PositionFromPosition + Velocity * step.PositionFromVelocity;
            Velocity = displacement * step.VelocityFromPosition + Velocity * step.VelocityFromVelocity;
            Value = moved;
        }

        // The value limited to 0..1 (the spring can overshoot).
        public float Weight => Value < 0f ? 0f : (Value > 1f ? 1f : Value);

        // True when the value and velocity are as close to rest as the pose springs' stability test requires.
        public bool IsSettled(bool on, float eps, float veps)
        {
            float d = Value - (on ? 1f : 0f);
            return d * d < eps && Velocity * Velocity < veps;
        }

        public void Reset()
        {
            Value = 0f;
            Velocity = 0f;
        }
    }
}
