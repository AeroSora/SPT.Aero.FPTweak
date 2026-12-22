using EFT;
using EFT.Animations;
using SPT.Reflection.Patching;
using System.Reflection;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // While look sway is on, the game's own sway factors are zeroed after every computation for the local player, so
    // the two never add up. A player on a mounted stationary weapon keeps the game's values.
    internal class SwayFactorsPatch
        : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            MethodBase target = typeof(ProceduralWeaponAnimation).GetMethod("UpdateSwayFactors", BindingFlags.Instance | BindingFlags.Public);
            return target;
        }

        [PatchPostfix]
        static void PatchPostfix(ProceduralWeaponAnimation __instance)
        {
            if (!FPTweakPlugin.LookSwayOn) return;
            if (!LocalFirearm.TryGet(__instance, out _, out var player)) return;
            if (player.MovementContext.CurrentState.Name == EPlayerState.Stationary) return;

            __instance.MotionReact.SwayFactors = Vector3.zero;
        }
    }
}
