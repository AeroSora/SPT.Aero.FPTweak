using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Subtle Perlin noise overlay on weapon rotation, so the weapon never looks static. Three independent Perlin
    // samples (pitch, yaw, roll) use the same frequency with separate spatial offsets so they do not synchronize. The
    // output is degrees, converted with Quaternion.Euler and multiplied into the aggregator's totalRotation. On by
    // default, with a very small magnitude.
    internal static class WeaponNoiseController
    {
        // Spatial offsets so the 3 Perlin samples are independent.
        const float OFFSET_X =   0f;
        const float OFFSET_Y = 137f;
        const float OFFSET_Z = 281f;

        static EFT.Player _player;
        static float _breath = 1f;
        static int _breathFrame = -1;

        // Returns the additive rotation contribution as a Quaternion; the caller multiplies it into totalRotation. It
        // is attenuated by aim state (ADS, active aim), scaled by weapon weight, and eased while the player holds
        // breath.
        public static Quaternion GetNoiseRotation(EFT.Player player)
        {
            // The breath factor advances once per frame, also while the magnitude is 0, so it is current when the
            // setting is raised.
            if (!ReferenceEquals(player, _player))
            {
                _player = player;
                _breath = 1f;
                _breathFrame = -1;
            }
            if (_breathFrame != Time.frameCount)
            {
                _breathFrame = Time.frameCount;
                bool holding = player != null && player.Physical != null && player.Physical.HoldingBreath;
                _breath = IdleTremor.StepBreath(_breath, holding, Time.deltaTime);
            }

            if (!FPTweakPlugin.IsIdleHandTremor.Value || FPTweakPlugin.WeaponNoiseMagnitudeDeg.Value <= 0f) return Quaternion.identity;

            // Follows the shared aim and active-aim weights, so the attenuation fades with the aim transition instead
            // of switching in one frame. ADS wins over active aim.
            float stateMulti = SharedTransitionWeights.AimAttenuation(
                FPTweakPlugin.WeaponNoiseAdsAttenuation.Value, FPTweakPlugin.WeaponNoiseActiveAimAttenuation.Value);
            SharedTransitionWeights.NoiseAttenuation = stateMulti;

            float mag = FPTweakPlugin.WeaponNoiseMagnitudeDeg.Value * stateMulti
                        * IdleTremor.WeightFactor(HeldWeaponState.CurrentWeaponWeight) * _breath;
            if (mag < 0.0001f) return Quaternion.identity;

            float t = Time.time * FPTweakPlugin.WeaponNoiseFrequency.Value;

            // Remap Perlin (0..1) to (-1..1) and scale by magnitude.
            float px = (Mathf.PerlinNoise(t, OFFSET_X) * 2f - 1f) * mag;
            float py = (Mathf.PerlinNoise(t, OFFSET_Y) * 2f - 1f) * mag;
            float pz = (Mathf.PerlinNoise(t, OFFSET_Z) * 2f - 1f) * mag;

            return Quaternion.Euler(px, py, pz);
        }

        internal static void ReleaseRaidReferences()
        {
            _player = null;
        }
    }
}
