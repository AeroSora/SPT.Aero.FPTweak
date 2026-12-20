using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using System.Reflection;

namespace Aero.FPTweak.Motion
{
    // Look sway shoulder hooks. Player.VisualPass runs PlayerBones.SetShoulders, then Player.IkProcess and
    // Player.IkApply, so the shoulders are turned in an IkProcess prefix (after the game has posed them, before the
    // arm IK) and put back in a SetShoulders prefix if nothing else re-posed them since. Local player only.
    internal class Patch_LookSwayIkProcess : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), "IkProcess");

        [PatchPrefix]
        private static void Prefix(Player __instance)
        {
            if (__instance == null || !__instance.IsYourPlayer) return;
            LookSway.ApplyToShoulders(__instance);
        }
    }

    internal class Patch_LookSwaySetShoulders : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(PlayerBones), "SetShoulders");

        [PatchPrefix]
        private static void Prefix(PlayerBones __instance)
        {
            if (__instance == null || __instance.Player == null || !__instance.Player.IsYourPlayer) return;
            LookSway.RestoreShoulders(__instance);
        }
    }
}
