using SPT.Reflection.Patching;
using EFT.Animations;
using System.Reflection;
using HarmonyLib;

namespace ViewmodelMod.Patches
{
    // Patches the ProceduralWeaponAnimation.LeftStance property setter. Intercepting the setter blocks any attempt to
    // set LeftStance = true during active aim at the assignment level, whoever makes it (an outside caller's
    // LateUpdate, this mod's ChangeLeftStance call or anything else). That avoids the Update-versus-LateUpdate
    // ordering problem where the per-frame suppression in UpdateBracedAiming was overwritten by an outside caller
    // later in the same frame. Setting LeftStance = false is always allowed so the return to the right shoulder is
    // never blocked.
    public class LeftStanceSetterPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.PropertySetter(typeof(ProceduralWeaponAnimation), "LeftStance");
        }

        [PatchPrefix]
        private static bool PatchPrefix(ProceduralWeaponAnimation __instance, bool value)
        {
            // Only attempts to enable left stance are blocked; disabling it (value false) is always allowed.
            if (!value) return true;

            // Local player only: bots and Fika peers reach this setter too.
            var mainPlayer = StanceManager.FrameWorld()?.MainPlayer;
            if (mainPlayer == null || !ReferenceEquals(__instance, mainPlayer.ProceduralWeaponAnimation))
                return true;

            // Allow when the active aim feature is off or DisableLeftStance is off.
            if (!(Plugin._BracedEnabled?.Value ?? false))    return true;
            if (!(Plugin._BracedDisableLeftShoulder?.Value ?? true)) return true;

            // Block while active aim is on.
            return !SpringGetPatch.IsActiveAimSuppressionActive();
        }
    }
}
