using EFT;
using EFT.InventoryLogic;
using SPT.Reflection.Patching;
using System.Reflection;

namespace Aero.FPTweak.Motion
{
    // After each update of the local player, the shared movement state is refreshed and the weapon state is
    // recomputed when the held weapon changed or something marked it outdated.
    internal class WeaponStatsUpdatePatch
        : ModulePatch
    {
        static Weapon _weapon;

        protected override MethodBase GetTargetMethod()
        {
            MethodBase target = typeof(Player).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.Public);
            return target;
        }

        [PatchPostfix]
        static void PatchPostfix(Player __instance)
        {
            Player local = __instance;
            if (local == null || !local.IsYourPlayer) return;

            StanceState.SetPlayer(local);
            Patch_SprintBodyCoupling.LocalMovementContext = local.MovementContext;
            MotionReader.Refresh(local);

            if (local.HandsController is Player.FirearmController fc)
            {
                if (HeldWeaponState.StatsOutdated || !ReferenceEquals(fc.Weapon, _weapon))
                {
                    _weapon = fc.Weapon;
                    HeldWeaponState.StatsOutdated = false; HeldWeaponState.UpdateWpnStats(fc);
                }
            }
        }

        internal static void ReleaseRaidReferences()
        {
            _weapon = null;
        }
    }
}
