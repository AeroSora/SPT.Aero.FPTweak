using SPT.Reflection.Patching;
using EFT;
using System.Reflection;
using HarmonyLib;

namespace ViewmodelMod.Patches
{
    // Patches the Player.FirearmController.IsAiming setter. FirearmController.IsAiming is the authoritative aiming
    // state in the game: it calls MovementContext.SetAimingSlowdown (walk speed), SetAimingInAnimator (body and
    // firearm animators) and Firearms.SetAiming, which sets pwa.IsAiming. Patching it in addition to the pwa setter
    // blocks walk speed, crosshair and all other ADS side effects during the detection window and active aim, and
    // restores them on tap-ADS and active aim exit. It takes its block decision from IsAimingSetterPatch.ShouldBlock.
    public class FirearmControllerIsAimingPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.PropertySetter(typeof(Player.FirearmController), "IsAiming");

        // Shares the block decision with IsAimingSetterPatch so both setters apply the same Hybrid Aiming rules. See
        // IsAimingSetterPatch.ShouldBlock for the rationale.
        [PatchPrefix]
        private static bool PatchPrefix(Player.FirearmController __instance, bool value)
        {
            // Local player only: this fires for every player's firearm controller, and blocking other players'
            // setters would break remote ADS visuals.
            var mainPlayer = StanceManager.FrameWorld()?.MainPlayer;
            if (mainPlayer == null
                || !ReferenceEquals(__instance, mainPlayer.HandsController))
                return true;

            return !IsAimingSetterPatch.ShouldBlock(value);
        }
    }
}
