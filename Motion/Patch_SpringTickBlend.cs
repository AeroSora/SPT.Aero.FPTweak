using System.Reflection;
using EFT.Animations;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Local player only. The ProcessEffectors prefix latches the draw time and the spring references once per frame,
    // so reads later in the frame repeat the same value. The FixedUpdate postfix records real steps only. Nothing
    // here writes to a game spring.
    internal static class Patch_SpringTickBlend
    {
        public static void Enable()
        {
            PatchRegistration.Register("SpringBlend", PatchRegistration.NoRequirements,
                new BeginFramePatch(), new StepPatch(), new RelativePatch(), new WeaponTimePatch(), new CameraTimePatch());
        }

        static bool IsMain(ProceduralWeaponAnimation pwa)
            => pwa != null && ReferenceEquals(ViewmodelMod.StanceManager.FrameWorld()?.MainPlayer?.ProceduralWeaponAnimation, pwa);

        static void UseFrameTime(ProceduralWeaponAnimation pwa, ref float dt)
        {
            if (IsMain(pwa)) dt = SpringTickBlend.FrameTime(dt, Time.deltaTime, Time.fixedDeltaTime);
        }

        class BeginFramePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ProceduralWeaponAnimation), nameof(ProceduralWeaponAnimation.ProcessEffectors));

            static bool _logged;

            [PatchPrefix]
            static void Prefix(ProceduralWeaponAnimation __instance)
            {
                if (!IsMain(__instance) || __instance.HandsContainer == null) return;
                if (!_logged)
                {
                    _logged = true;
                    PluginLog.LogInfo($"[SpringTickBlend] active, fixed step {Time.fixedDeltaTime * 1000f:F1} ms");
                }
                var s = __instance.HandsContainer;
                SpringTickBlend.BeginFrame(s.HandsRotation, s.HandsPosition, s.CameraRotation, s.CameraPosition, Time.timeAsDouble, Time.fixedDeltaTime);
            }
        }

        class StepPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Spring), nameof(Spring.FixedUpdate));

            [PatchPostfix]
            static void Postfix(Spring __instance)
            {
                if (!SpringTickBlend.Tracks(__instance)) return;
                SpringTickBlend.Step(__instance, __instance.Current, __instance.Velocity, Time.fixedTimeAsDouble);
            }
        }

        class RelativePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Spring), nameof(Spring.GetRelative));

            [PatchPostfix]
            static void Postfix(Spring __instance, ref Vector3 __result)
            {
                if (!SpringTickBlend.Tracks(__instance)) return;
                __result += SpringTickBlend.Drawn(__instance, __instance.Current) - __instance.Current;
            }
        }

        class WeaponTimePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(FirstPersonStrategy), nameof(FirstPersonStrategy.ApplyTransformations));

            [PatchPrefix]
            static void Prefix(ProceduralWeaponAnimation pwa, ref float dt) => UseFrameTime(pwa, ref dt);
        }

        class CameraTimePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(FirstPersonStrategy), nameof(FirstPersonStrategy.ApplyCameraTransformations));

            [PatchPrefix]
            static void Prefix(ProceduralWeaponAnimation pwa, ref float dt) => UseFrameTime(pwa, ref dt);
        }
    }
}
