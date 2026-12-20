using SPT.Reflection.Patching;
using EFT;
using System.Reflection;
using HarmonyLib;

namespace ViewmodelMod.Patches
{
    // Blocks Player.FirearmController.ChangeLeftStance while the player is in active aim. Active aim does not set
    // IsAiming to true, so any outside caller that reacts to lean events would otherwise call ChangeLeftStance during
    // it; this patch intercepts the call at the source. AllowCall lets SpringGetPatch.UpdateBracedAiming bypass the
    // block when it has to force the right shoulder, for example when active aim starts while already in left stance.
    // The patch has no effect when no outside caller is present.
    public class ChangeLeftStancePatch : ModulePatch
    {
        // Set to true immediately before this mod calls ChangeLeftStance and back to false immediately after, which
        // lets that call through the patch.
        internal static bool AllowCall = false;

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.ChangeLeftStance));
        }

        static readonly AccessTools.FieldRef<Player.FirearmController, Player> _playerRef =
            AccessTools.FieldRefAccess<Player.FirearmController, Player>("_player");

        [PatchPrefix]
        private static bool PatchPrefix(Player.FirearmController __instance)
        {
            // Internal call: always allow.
            if (AllowCall) return true;

            // Local player's firearm only: bots and remote players share this method and must not be blocked by the
            // local player's active aim.
            Player owner = _playerRef(__instance);
            if (owner == null || !owner.IsYourPlayer) return true;

            // Outside caller: block while active aim is on.
            return !SpringGetPatch.IsActiveAimSuppressionActive();
        }
    }
}
