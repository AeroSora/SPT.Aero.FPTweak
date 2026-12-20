using EFT.Animations;
using HarmonyLib;
using SPT.Reflection.Patching;
using System.Reflection;

namespace Aero.FPTweak.Motion
{
    // After the weapon animation moves the camera, the local player's body animation state and movement
    // information are refreshed and the game's sway factors are recomputed, so look sway reads current values.
    public class CameraSwayRefreshPatch
        : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            MethodBase target = typeof(ProceduralWeaponAnimation).GetMethod("LerpCamera", BindingFlags.Instance | BindingFlags.Public);
            return target;
        }

        [PatchPostfix]
        static void PatchPostfix(ProceduralWeaponAnimation __instance)
        {
            if (!LocalFirearm.TryGet(__instance, out _, out var holder)) return;

            int stateHash = holder.MovementContext.CurrentState.AnimatorStateHash;
            AnimStateReader.SetCurrentBodyAnimState(stateHash);
            MotionReader.Refresh(holder);
            if (!holder.IsInventoryOpened) __instance.UpdateSwayFactors();
        }
    }
}
