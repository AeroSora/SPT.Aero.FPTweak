using System.Reflection;
using EFT;
using EFT.Animations;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Aero.FPTweak.Fika
{
    // Postfix on ProceduralWeaponAnimation.ProcessEffectors, which runs for observed players inside Fika's
    // ObservedVisualPass. That pass immediately copies WeaponRootAnim.local* into PlayerBones.Offset and
    // DeltaRotation, the values that drive the arm bones. Writing the streamed stance offset onto
    // WeaponRootAnim.local* here, after ProcessEffectors computes the base and before that copy, makes both the
    // weapon and the hands carry it, and nothing downstream overwrites it. LateUpdate loses the script-order race to
    // the observed pass, and onPreCull runs after the PlayerBones copy so the hands would miss the offset.
    // ProcessEffectors recomputes WeaponRootAnim.local* from scratch on every call, so the offset is added each frame
    // with no baseline tracking. Remote players only: the local player's stance goes through SpringGetPatch.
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
