namespace Aero.FPTweak.Motion
{
    // The additive per-shot parallax kick: set to the larger of its current and the new kick, decays to 0.
    internal struct ParallaxShotKickCore
    {
        public float Kick;

        public void Shot(float bulletMassGram, float weaponWeight, float weightScale, float kickScale)
        {
            float weight = weaponWeight * weightScale;
            if (weight <= 0.0001f) return;
            float kick = bulletMassGram / weight * kickScale;
            if (kick > Kick) Kick = kick;
        }

        public void Decay(float dt, float rate)
        {
            float t = dt * rate;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            Kick += (0f - Kick) * t;
        }
    }
}
