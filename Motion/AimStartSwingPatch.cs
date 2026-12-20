using EFT;
using EFT.Animations;
using HarmonyLib;
using SPT.Reflection.Patching;
using System.Reflection;

namespace Aero.FPTweak.Motion
{
    // The game picks a random sideways swing when aiming starts, scaled by _aimSwayStrength
    // (set from the weapon variables). Heavy or low-ergonomics weapons overswing. Zero the strength
    // for the local player's animation so the swing never starts.
    internal class AimStartSwingPatch : ModulePatch
    {
        static readonly AccessTools.FieldRef<ProceduralWeaponAnimation, float> AimSwayStrengthOf =
            AccessTools.FieldRefAccess<ProceduralWeaponAnimation, float>("_aimSwayStrength");

        static float _lastLogged = -1f;

        protected override MethodBase GetTargetMethod()
        {
            return typeof(ProceduralWeaponAnimation).GetMethod("UpdateWeaponVariables", BindingFlags.Instance | BindingFlags.Public);
        }

        [PatchPostfix]
        private static void PatchPostfix(ProceduralWeaponAnimation __instance)
        {
            if (__instance == null) return;
            if (!FPTweakPlugin.IsNoAimStartSwing.Value) return;
            if (!(LocalFirearm.TryGet(__instance, out _, out _) || ReferenceEquals(__instance, StanceState.LocalWeaponAnimation))) return;

            float value = AimSwayStrengthOf(__instance);
            if (value > 0f)
            {
                AimSwayStrengthOf(__instance) = 0f;
                if (value != _lastLogged)
                {
                    _lastLogged = value;
                    if (DeveloperHooks.RoutineLog)
                        PluginLog.Logger?.LogInfo($"[AimStartSwing] removed aim-start swing strength {value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}");
                }
            }
        }
    }
}
