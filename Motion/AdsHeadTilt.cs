using EFT;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Rolls the head toward the stock while aiming with a cheek weld. The roll scales with the sight's height above
    // the bore axis (lower sights tilt more) and flips with the shoulder. Roll only, so the sight picture stays
    // centred. Update runs once per render frame in FPTweakPlugin.Update after the shared weights are published;
    // HeadRotationPatch adds CurrentRoll to HeadRotation.z.
    internal static class AdsHeadTilt
    {
        // Roll (deg) added to the head this frame.
        internal static float CurrentRoll { get; private set; }

        // Last computed sight height above the bore axis (m); NaN when there is none.
        internal static float LastHeight { get; private set; } = float.NaN;

        static float _amp;
        static float _lastTarget;
        static float _rate;
        static Transform _scopeBone, _fireport;
        static bool _readFailedLogged;
        static float _height = float.NaN;
        static float _tilt;

        internal static void Update(float dt)
        {
            Player player = null;
            if (Comfort.Common.Singleton<GameWorld>.Instantiated)
            {
                player = Comfort.Common.Singleton<GameWorld>.Instance.MainPlayer;
                if (player != null && !player.IsYourPlayer) player = null;
            }
            if (player == null)
            {
                _amp = 0f;
                _lastTarget = 0f;
                _rate = 0f;
                CurrentRoll = 0f;
                _scopeBone = null;
                _fireport = null;
                return;
            }

            float lo = FPTweakPlugin.AdsHeadTiltLow.Value, hi = FPTweakPlugin.AdsHeadTiltHigh.Value;
            bool enabled = FPTweakPlugin.IsAdsHeadTilt.Value && (lo > 0f || hi > 0f);
            float target = 0f;
            if (enabled)
            {
                float t = ComputeTilt(player);
                float sign = StanceState.IsLeftShoulder ? -1f : 1f;
                target = sign * t * (HeldWeaponState.HasCheekWeld() ? 1f : 0f);
            }
            // The rate is latched when the target changes: constant for the whole move, and large enough to cover the
            // full distance (or a full side flip) within one aim fade time, so a leftover tilt reaches 0 even with
            // both tilt settings at 0.
            float fade = Mathf.Max(0.02f, FPTweakPlugin.SharedAimFadeTime.Value);
            if (target != _lastTarget)
            {
                _rate = Mathf.Max(2f * Mathf.Max(lo, hi), Mathf.Abs(target - _amp)) / fade;
                _lastTarget = target;
            }
            _amp = Mathf.MoveTowards(_amp, target, _rate * dt);
            CurrentRoll = _amp * SharedTransitionWeights.Aim * (1f - SharedTransitionWeights.ActiveAim);
        }

        static float ComputeTilt(Player player)
        {
            Transform bone = null, fp = null;
            try
            {
                var fc = player.HandsController as Player.FirearmController;
                var pwa = player.ProceduralWeaponAnimation;
                // The game lists sights for a firearm only, and CurrentScope throws on an empty list.
                bool listed = fc != null && pwa != null && pwa.ScopeAimTransforms != null && pwa.ScopeAimTransforms.Count > 0 && pwa.AimIndex >= 0;
                var scope = listed ? pwa.CurrentScope : null;
                bone = scope != null ? scope.Bone : null;
                fp = fc != null && fc.CurrentFireport != null ? fc.CurrentFireport.Original : null;
            }
            catch (System.Exception e)
            {
                bone = null; fp = null;
                if (!_readFailedLogged) { _readFailedLogged = true; PluginLog.LogWarning("[AdsHeadTilt] sight or fireport read failed: " + e.GetType().Name + ": " + e.Message); }
            }

            if (bone == null || fp == null)
            {
                _scopeBone = null; _fireport = null;
                _height = float.NaN; LastHeight = float.NaN; _tilt = 0f;
                return 0f;
            }

            if (!ReferenceEquals(bone, _scopeBone) || !ReferenceEquals(fp, _fireport))
            {
                _scopeBone = bone; _fireport = fp;
                Vector3 p = fp.InverseTransformPoint(bone.position);
                Vector3 d = player.LocalShotDirection.normalized;
                _height = (p - Vector3.Dot(p, d) * d).magnitude;
                LastHeight = _height;
                _tilt = Map(_height);
                if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[AdsHeadTilt] sight {bone.name} height {_height:0.000} m -> tilt {_tilt:0.0} deg ({(StanceState.IsLeftShoulder ? "left" : "right")} shoulder)");
            }
            // Settings can change at runtime; the mapping is cheap, so refresh it every frame.
            _tilt = Map(_height);
            return _tilt;
        }

        static float Map(float h)
        {
            float lowTilt = FPTweakPlugin.AdsHeadTiltLow.Value, highTilt = FPTweakPlugin.AdsHeadTiltHigh.Value;
            float lowH = FPTweakPlugin.AdsHeadTiltLowHeight.Value, highH = FPTweakPlugin.AdsHeadTiltHighHeight.Value;
            if (highH <= lowH) return h < lowH ? lowTilt : highTilt;
            return Mathf.Lerp(lowTilt, highTilt, Mathf.InverseLerp(lowH, highH, h));
        }
    }
}
