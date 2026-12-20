using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Animations;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Keeps the local player's laser aligned with the bullet line. EFT squashes the shot's local z by the hands scale
    // (Player.FirearmController.AdjustShotVectors) when ShotNeedsFovAdjustments, but LaserBeam.LateUpdate draws from
    // the unsquashed transform. The laser keeps its origin at the module's rendered position and only its direction
    // is squashed by the hands scale, during non-PiP first-person ADS. The correction applies for LateUpdate only,
    // then the transform is restored.
    internal static class LaserDrawCorrection
    {
        static readonly AccessTools.FieldRef<LaserBeam, bool> _isYourPlayer = AccessTools.FieldRefAccess<LaserBeam, bool>("_isYourPlayer");
        static readonly AccessTools.FieldRef<LaserBeam, Light> _light = AccessTools.FieldRefAccess<LaserBeam, Light>("_light");

        struct State
        {
            public bool Saved;
            public Vector3 LocalPos;
            public Quaternion LocalRot;
        }

        static bool _lastOn;
        static int _lastScaleKey = int.MinValue;
        static bool _logged;

        static bool _lastAiming;
        static EPointOfView _lastPov;
        static bool _lastNonPip;

        static void LogChange(LaserBeam laser, bool on, float scale, bool fov, bool aiming, EPointOfView pov, bool nonPip)
        {
            int key = Mathf.RoundToInt(scale * 1000f);
            if (_logged && on == _lastOn && key == _lastScaleKey && aiming == _lastAiming && pov == _lastPov && nonPip == _lastNonPip) return;
            _logged = true;
            _lastOn = on;
            _lastScaleKey = key;
            _lastAiming = aiming;
            _lastPov = pov;
            _lastNonPip = nonPip;
            if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[LaserDraw] hands-scale direction correction {(on ? "on" : "off")} for {laser.gameObject.name} (scale {scale:F3}, sight FOV adjustment {fov}, aiming {aiming}, view {pov}, non-PiP sight {nonPip})");
        }

        static bool NonPipActive(ProceduralWeaponAnimation pwa)
        {
            var list = pwa.ScopeAimTransforms;
            if (list == null || list.Count <= 0) return false;
            var idx = pwa.AimIndex;
            if (idx < 0) return false;
            var sight = list[idx % list.Count];
            if (sight == null) return false;
            var cache = sight.ScopePrefabCache;
            if (cache == null) return true;
            var id = cache.CurrentModeId;
            if (id < 0 || id >= cache.ModesCount) return false;
            var info = cache.GetScopeModeInfo(id);
            if (info == null) return false;
            return info.OpticSight == null;
        }

        public class LateUpdatePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LaserBeam), "LateUpdate");

            [PatchPrefix]
            [HarmonyPriority(Priority.High)]
            private static void PatchPrefix(LaserBeam __instance, out State __state)
            {
                __state = default;
                if (!_isYourPlayer(__instance)) return;
                Player player = Singleton<GameWorld>.Instance?.MainPlayer;
                var fc = player?.HandsController as Player.FirearmController;
                var pwa = player?.ProceduralWeaponAnimation;
                Transform self = fc?.HandsHierarchy?.Self;
                if (player == null || fc == null || pwa == null || self == null) return;

                float s = player.RibcageScaleCurrent;
                bool fov = pwa.ShotNeedsFovAdjustments;
                Transform t = __instance.transform;
                bool nonPip = NonPipActive(pwa);
                bool on = fov && s < 1f && t.IsChildOf(self) && pwa.IsAiming && player.PointOfView == EPointOfView.FirstPerson && nonPip;
                LogChange(__instance, on, s, fov, pwa.IsAiming, player.PointOfView, nonPip);
                if (!on) return;

                __state.Saved = true;
                __state.LocalPos = t.localPosition;
                __state.LocalRot = t.localRotation;

                Vector3 ld = self.InverseTransformDirection(t.forward);
                Vector3 lu = self.InverseTransformDirection(t.up);
                ld.z *= s; lu.z *= s;
                Vector3 dir = self.TransformDirection(ld).normalized;
                Vector3 up = self.TransformDirection(lu).normalized;
                t.rotation = Quaternion.LookRotation(dir, up);
            }

            [PatchFinalizer]
            private static void PatchFinalizer(LaserBeam __instance, State __state)
            {
                if (!__state.Saved) return;
                Light light = _light(__instance);
                Vector3 lightPos = default;
                Quaternion lightRot = default;
                if (light != null)
                {
                    lightPos = light.transform.position;
                    lightRot = light.transform.rotation;
                }
                Transform t = __instance.transform;
                t.localPosition = __state.LocalPos;
                t.localRotation = __state.LocalRot;
                if (light != null) light.transform.SetPositionAndRotation(lightPos, lightRot);
            }
        }
    }
}
