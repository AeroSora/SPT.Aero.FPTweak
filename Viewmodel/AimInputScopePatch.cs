using System.Reflection;
using EFT.InputSystem;
using HarmonyLib;
using SPT.Reflection.Patching;
using Aero.FPTweak.Gestures;

namespace ViewmodelMod.Patches
{
    // Marks the span in which the game translates the player's aim key (ToggleAlternativeShooting,
    // EndAlternativeShooting), so IsAimingSetterPatch holds back only that input and leaves every other ADS-off to
    // the game.
    public class AimInputScopePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(EFT.FirearmHandsInputTranslator), "TranslateCommand");

        [PatchPrefix]
        private static void PatchPrefix(ECommand command)
            => AimInputScope.Enter(command == ECommand.ToggleAlternativeShooting || command == ECommand.EndAlternativeShooting);

        // The finalizer runs even when the translation throws, so the scope can never stay open.
        [PatchFinalizer]
        private static void PatchFinalizer() => AimInputScope.Exit();
    }
}
