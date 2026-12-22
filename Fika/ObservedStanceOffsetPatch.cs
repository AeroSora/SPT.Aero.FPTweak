using System.Reflection;
using EFT;
using EFT.Animations;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Aero.FPTweak.Fika
{
    // Postfix on ProceduralWeaponAnimation.ProcessEffectors, which runs for observed players inside Fika's
    // ObservedVisualPass. The patch eases the streamed offset for each observed player once per ProcessEffectors call
    // and binds it to that player's hands springs; ObservedSpringGetPatch adds it in Spring.Get. Remote players only:
    // the local player's stance goes through SpringGetPatch.
    public class ObservedStanceOffsetPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(ProceduralWeaponAnimation),
                nameof(ProceduralWeaponAnimation.ProcessEffectors));

        [PatchPostfix]
        private static void PatchPostfix(ProceduralWeaponAnimation __instance, float deltaTime)
        {
            FikaNetworkHandler.ApplyObservedStanceOffset(__instance, deltaTime);
        }
    }

    // Adds the remote stance offset to the Get result of the observed hands springs (see
    // FikaNetworkHandler.ApplyObservedSpringGet).
    public class ObservedSpringGetPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(Spring), nameof(Spring.Get));

        [PatchPostfix]
        private static void PatchPostfix(Spring __instance, ref Vector3 __result)
        {
            FikaNetworkHandler.ApplyObservedSpringGet(__instance, ref __result);
        }
    }
}
