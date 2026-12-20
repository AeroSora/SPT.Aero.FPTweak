using EFT;
using EFT.InventoryLogic;
using SPT.Reflection.Patching;
using System.Reflection;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // A shot by the local player refreshes the weapon state and, with a cheek weld and the sights up, starts the
    // parallax shift for that shot.
    public class WeaponFiredPatch
        : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return typeof(Player).GetMethod("OnMakingShot", BindingFlags.Instance | BindingFlags.Public, null,
                new System.Type[] { typeof(IWeapon), typeof(Vector3) }, null);
        }

        [PatchPostfix]
        static void PatchPostfix(Player __instance)
        {
            if (!LocalFirearm.TryGet(__instance, out var firearm)) return;

            HeldWeaponState.UpdateWpnStats(firearm);
            if (HeldWeaponState.HasCheekWeld() && firearm.IsAiming) Parallax.StartNewShot(firearm.Weapon);
        }
    }
}
