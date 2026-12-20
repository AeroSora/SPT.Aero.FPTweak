using EFT.InputSystem;
using HarmonyLib;

namespace Aero.FPTweak.Gestures
{
    // The game rebuilds its working key combinations here (InputManager.Init and every control-settings change,
    // through InputPreset.UpdateBindings; the one live preset is InputManager._currentPreset). The gesture service
    // rescans the Aim binding each time, so a rebind to hold-to-ADS or away from RMB switches the gestures off at
    // once.
    [HarmonyPatch(typeof(InputPreset), nameof(InputPreset.UpdateBindings))]
    internal static class BindingsRebuiltPatch
    {
        [HarmonyPostfix]
        private static void Postfix(InputPreset __instance) => RmbGestures.OnBindingsRebuilt(__instance);
    }
}
