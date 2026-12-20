using EFT;
using SPT.Reflection.Patching;
using System.Reflection;

namespace Aero.FPTweak.Motion
{
    // Each footstep sound the local player makes starts a new step for the footstep motion.
    internal class StepSoundPatch
        : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            MethodBase target = typeof(Player).GetMethod("PlayStepSound", BindingFlags.Instance | BindingFlags.Public);
            return target;
        }

        [PatchPostfix]
        static void PatchPostfix(Player __instance)
        {
            if (__instance == null || !__instance.IsYourPlayer) return;
            FootfallTiming.NewStep();
        }
    }
}
