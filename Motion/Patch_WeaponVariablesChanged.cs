using EFT;
using SPT.Reflection.Patching;
using System.Reflection;

namespace Aero.FPTweak.Motion
{
    // Marks the weapon stats outdated whenever the game recomputes the weapon variables of the
    // local player (fold, stock change, weapon change). Other players share the method and are ignored.
    internal class Patch_WeaponVariablesChanged : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return typeof(EFT.Animations.ProceduralWeaponAnimation).GetMethod("UpdateWeaponVariables", BindingFlags.Instance | BindingFlags.Public);
        }

        [PatchPostfix]
        private static void PatchPostfix(EFT.Animations.ProceduralWeaponAnimation __instance)
        {
            if (__instance == null) return;
            if (!ReferenceEquals(__instance, StanceState.LocalWeaponAnimation)) return;
            HeldWeaponState.StatsOutdated = true;
        }
    }
}
