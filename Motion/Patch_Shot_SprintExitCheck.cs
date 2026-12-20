using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using System.Reflection;

namespace Aero.FPTweak.Motion
{
    // Diagnostic for the sprint exit: logs each local shot fired within 1.5 s of a sprint stop, with the shot origin
    // and direction relative to the camera (the values InitiateShot passes on to the ballistics), the time since
    // the stop, and the native weight with the frame it was set in.
    internal class Patch_InitiateShot_SprintExitCheck : ModulePatch
    {
        const float WINDOW = 1.5f;
        static readonly AccessTools.FieldRef<Player.FirearmController, Player> _playerRef =
            AccessTools.FieldRefAccess<Player.FirearmController, Player>("_player");

        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(Player.FirearmController), "InitiateShot");

        [PatchPrefix]
        private static void PatchPrefix(Player.FirearmController __instance, UnityEngine.Vector3 shotPosition, UnityEngine.Vector3 shotDirection)
        {
            if (!DeveloperHooks.RoutineLog) return;
            Player player = __instance != null ? _playerRef(__instance) : null;
            if (player == null || !player.IsYourPlayer) return;
            if (SprintExitFade.LastStopTime < 0f) return;
            float since = UnityEngine.Time.time - SprintExitFade.LastStopTime;
            if (since > WINDOW) return;
            UnityEngine.Camera cam = UnityEngine.Camera.main;
            if (cam == null) return;
            UnityEngine.Vector3 p = cam.transform.InverseTransformPoint(shotPosition) * 1000f;
            UnityEngine.Vector3 d = cam.transform.InverseTransformDirection(shotDirection);
            float pitch = UnityEngine.Mathf.Atan2(d.y, UnityEngine.Mathf.Sqrt(d.x * d.x + d.z * d.z)) * UnityEngine.Mathf.Rad2Deg;
            float yaw = UnityEngine.Mathf.Atan2(d.x, d.z) * UnityEngine.Mathf.Rad2Deg;
            PluginLog.Logger?.LogInfo($"[SprintExitShot] {since:F3} s after the {(SprintExitFade.LastStopWasTac ? "tactical" : "normal")} sprint stop: origin ({p.x:F1},{p.y:F1},{p.z:F1}) mm direction pitch {pitch:F2} yaw {yaw:F2} deg (camera relative) | aiming {__instance.IsAiming} | native weight {SprintExitFade.NativeWeight:F3} (frame {SprintExitFade.Frame}, shot frame {UnityEngine.Time.frameCount})");
        }
    }
}
