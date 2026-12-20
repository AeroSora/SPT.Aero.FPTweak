using System;
using Aero.FPTweak.Gestures;
using Comfort.Common;
using EFT;
using EFT.Animations;
using EFT.CameraControl;
using HarmonyLib;
using Aero.FPTweak.Motion;
using UnityEngine;

namespace Aero.FPTweak.Aiming
{
    // Hold-to-zoom while aiming. The trigger is the right mouse hold in tap-ADS from the gesture service, or holding
    // breath. While zoomed the aiming field of view (AimFov) is divided by the zoom factor: the game's own aiming
    // SetFov carries the result (AimFov reads Factor), and a zoom change sends the aiming value once more. Aiming
    // sensitivity is multiplied by the zoom sensitivity setting.
    internal static class Zoom
    {
        // MovementContext keeps speed caps per Player.ESpeedLimit cause (BarbedWire 0 .. Fall 8) and applies the lowest;
        // the cap is not stored into the player's chosen speed, so removing it restores that speed. The zoom's own cause
        // value lies outside the game's range, so it never replaces or is replaced by a game cap.
        private const Player.ESpeedLimit ZoomSpeedLimit = (Player.ESpeedLimit)100;
        private static MovementContext _limited;

        // Zoom applied this frame.
        internal static bool Active { get; private set; }
        private static bool _optic;

        // The factor the aiming field of view is divided by while zoom is active, else 1.
        internal static float Factor() => Active ? AimingSettings.ZoomFactor() : 1f;

        // Patches the aiming sensitivity.
        internal static void Apply(Harmony harmony)
        {
            harmony.PatchAll(typeof(AimingSensitivityPatch));
            Aero.FPTweak.Motion.PluginLog.Logger.LogInfo("[Zoom] ready: trigger " + AimingSettings.Trigger.Value);
        }

        // Called every frame from the plugin's Update.
        internal static void Tick()
        {
            var player = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.MainPlayer : null;
            var pwa = player?.ProceduralWeaponAnimation;
            var fc = player?.HandsController as Player.FirearmController;
            bool aiming = pwa != null && pwa.IsAiming;

            bool requested;
            switch (AimingSettings.Trigger.Value)
            {
                case ZoomTrigger.HoldRightMouseWhileAiming: requested = RmbGestures.Current("Aero.FPTweak zoom").Zoom; break;
                case ZoomTrigger.HoldBreath: requested = player?.Physical != null && player.Physical.HoldingBreath; break;
                default: requested = false; break;
            }

            bool eligible = fc != null && fc.Weapon != null && aiming && pwa.PointOfView == EPointOfView.FirstPerson
                            && !pwa.Sprint && pwa.ScopeAimTransforms != null && pwa.AimIndex >= 0 && pwa.AimIndex < pwa.ScopeAimTransforms.Count;
            bool active = requested && eligible;
            bool optic = eligible && pwa.CurrentScope != null && pwa.CurrentScope.IsOptic;

            if (pwa == null)
            {
                Active = false;
                UpdateWalkLimit(player, false);
                return;
            }

            bool firstPerson = aiming && pwa.PointOfView == EPointOfView.FirstPerson && fc != null;
            if (active != Active)
            {
                Active = active;
                _optic = optic;
                float fov = optic ? AimFov.MagnifiedFov() : AimFov.SightsFov(pwa.HeadBobbing);
                if (DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger.LogInfo(active
                    ? "[Zoom] on (" + AimingSettings.Trigger.Value + ", " + (optic ? "magnified optic" : "sight") + "): field of view " + fov
                      + ", sensitivity x" + (optic ? AimingSettings.OpticsSensitivity.Value : AimingSettings.SightsSensitivity.Value)
                    : "[Zoom] off: field of view " + fov);
                // The game sends the aiming field of view only on aim, pose and setting changes, so a zoom change sends
                // the new aiming value itself, with the arguments the game uses while aiming (applyFovOnCamera false).
                if (firstPerson) CameraManager.Instance.SetFov(fov, 1f, false);
                UpdateWalkLimit(player, active && AimingSettings.Trigger.Value == ZoomTrigger.HoldRightMouseWhileAiming);
            }
            Active = active;
            _optic = optic;
        }

        // Caps walk speed while the RMB hold zoom is on (a state speed limit under the zoom's own cause).
        private static void UpdateWalkLimit(Player player, bool on)
        {
            if (_limited != null && (!on || player == null || !ReferenceEquals(player.MovementContext, _limited)))
            {
                float capped = _limited.ClampedSpeed;
                _limited.RemoveStateSpeedLimit(ZoomSpeedLimit);
                if (DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger.LogInfo("[Zoom] walk speed cap removed (speed " + capped.ToString("0.00") + " while capped)");
                _limited = null;
            }
            if (on && _limited == null && player?.MovementContext != null)
            {
                var mc = player.MovementContext;
                float before = mc.ClampedSpeed;
                float cap = before * AimingSettings.WalkSpeedPercent.Value / 100f;
                mc.AddStateSpeedLimit(cap, ZoomSpeedLimit);
                _limited = mc;
                if (DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger.LogInfo("[Zoom] walk speed capped at " + cap.ToString("0.00") + " (" + AimingSettings.WalkSpeedPercent.Value + "% of " + before.ToString("0.00") + ")");
            }
        }

        // Aiming sensitivity while zoomed (the local player's firearm only).
        [HarmonyPatch(typeof(Player.FirearmController), nameof(Player.FirearmController.AimingSensitivity), MethodType.Getter)]
        internal static class AimingSensitivityPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Player.FirearmController __instance, ref float __result)
            {
                if (!Active) return;
                var local = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.MainPlayer : null;
                if (local == null || !ReferenceEquals(local.HandsController, __instance)) return;
                __result *= _optic ? AimingSettings.OpticsSensitivity.Value : AimingSettings.SightsSensitivity.Value;
            }
        }
    }
}
