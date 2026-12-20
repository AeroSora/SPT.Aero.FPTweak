using System;

namespace Aero.FPTweak.Motion
{
    // Fixed-step accumulator (FPTweakPlugin's 120 Hz simulation clock). Advance returns the number of steps to run
    // this frame; Alpha is how far the render frame sits between the last two steps. Unity-free so it can be checked
    // offline.
    internal struct FixedStepClock
    {
        readonly float _step;
        readonly int _maxSteps;
        public float Accumulator;
        public float Alpha;

        public FixedStepClock(float step, int maxSteps)
        {
            _step = step;
            _maxSteps = maxSteps;
            Accumulator = 0f;
            Alpha = 0f;
        }

        public int Advance(float dt)
        {
            Accumulator += dt;
            int n = 0;
            while (Accumulator >= _step && n < _maxSteps)
            {
                Accumulator -= _step;
                n++;
            }
            // Step cap hit: drop the backlog instead of catching up forever.
            if (n >= _maxSteps) Accumulator = 0f;
            float a = Accumulator / _step;
            Alpha = a < 0f ? 0f : (a > 1f ? 1f : a);
            return n;
        }
    }

    // A value committed once per simulation step and sampled between the last two committed steps.
    internal struct SampledFloat
    {
        public float Prev;
        public float Current;

        public void BeginStep() { Prev = Current; }
        public void Commit(float v) { Current = v; }
        public void Reset(float v) { Prev = Current = v; }
        public float Sample(float a) => Prev + (Current - Prev) * a;
    }
}
