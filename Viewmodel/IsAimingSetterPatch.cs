using SPT.Reflection.Patching;
using EFT.Animations;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ViewmodelMod.Patches
{
    // Patches the ProceduralWeaponAnimation.IsAiming setter. The RMB gesture service decides tap, hold and zoom; this
    // patch applies its ADS decisions to the game's own aim changes, stepping the service on demand so update order
    // does not matter. Entering ADS is blocked while RMB belongs to a gesture or is held. Leaving ADS is held back
    // only for the player's own aim key, while tap-ADS is sustained or an RMB press in it is undecided; every
    // gameplay ADS-off (checks, reload, sprint, jump, inventory) stays vanilla. It yields to wall overlap and to a
    // new hands operation, except that an undecided RMB press is held in firing and idle. The service's own SetAim
    // calls pass through (RmbGestures.Bypass).
    public class IsAimingSetterPatch : ModulePatch
    {
        // True while a tap-triggered ADS is being sustained. Set and cleared by UpdateBracedAiming. While true, the
        // game's hold-to-aim "button not held, set false" is intercepted so ADS stays on.
        internal static bool TapADSActive = false;

        // Mirror of the gesture service's ADS-on block flag, set by UpdateBracedAiming.
        internal static bool IsBlocking = false;

        // The hands operation that was current when the tap-ADS engaged. If it changes, a reload, chamber or swap
        // operation has started; its aim teardown is legitimate and the sustain must yield (see ShouldBlock).
        internal static object TapOpInstance;

        // Shared block decision used by both this patch and FirearmControllerIsAimingPatch. Returns true if the
        // IsAiming setter call should be blocked (the Harmony prefix returns !ShouldBlock(value)). Keeping the logic
        // in one place keeps the two patches in lockstep.
        internal static bool ShouldBlock(bool value) => ShouldBlockWithGestureService(value);

        // Tap-ADS edge seen by this patch, so the operation-yield rule knows which operation the tap engaged under.
        private static bool _gestureTapSeen;

        // Records the operation a tap-ADS engaged under (first sight of the tap, from either caller).
        internal static void TrackGestureTap(bool tapAdsActive)
        {
            if (tapAdsActive && !_gestureTapSeen)
                TapOpInstance = (StanceManager.FrameWorld()?.MainPlayer?.HandsController
                                 as EFT.Player.FirearmController)?.CurrentOperation;
            _gestureTapSeen = tapAdsActive;
        }

        // Drops the remembered tap operation (it holds the last raid's FirearmController and Player).
        internal static void ResetTap()
        {
            TapOpInstance = null;
            _gestureTapSeen = false;
        }

        // The block decision from the RMB gesture service. The service is stepped here if the game's setter runs
        // before any Update this frame, so the first RMB press in tap-ADS is already held back. Keeps this patch's
        // operation-yield and overlap exceptions.
        private static bool ShouldBlockWithGestureService(bool value)
        {
            if (Aero.FPTweak.Gestures.RmbGestures.Bypass) return false;
            var g = Aero.FPTweak.Gestures.RmbGestures.Current("IsAiming setter");
            TrackGestureTap(g.TapAdsActive);

            // Every decision is gated on the service's effective switch (FPTweak hybrid aiming on, Aim positively on
            // bare RMB with Press type, firearm in hands): hold-to-ADS, Aim on another key and an unscanned binding
            // stay fully vanilla.
            bool rmbHeld = Input.GetMouseButton(1);
            if (!value)
            {
                // Only the player's own aim key (the game's Aim toggle and hold release) is held back; every gameplay
                // ADS-off (checks, reload, sprint, jump, inventory) stays vanilla.
                if (!Aero.FPTweak.Gestures.AimInputScope.IsPlayerAimInput) return false;
                var fc = StanceManager.FrameWorld()?.MainPlayer?.HandsController as EFT.Player.FirearmController;
                // A new operation ends the sustain, except that an undecided RMB press is held in firing and idle.
                bool operationChanged = fc == null || !ReferenceEquals(fc.CurrentOperation, TapOpInstance);
                // Wall overlap stows the weapon the vanilla way; the game re-aims when it clears.
                bool overlapStow = fc != null && fc.OverlapValue > EFTHardSettings.Instance.STOP_AIMING_AT;
                return Aero.FPTweak.Gestures.GestureSignals.BlockAdsOff(g.GesturesEnabled, g.TapAdsActive, rmbHeld,
                    g.BlockAdsOffWhilePressed, operationChanged, overlapStow, g.PressUndecided,
                    fc != null && Aero.FPTweak.Gestures.RmbGestures.OperationAllowsAim(fc.CurrentOperation));
            }

            bool blockOn = Aero.FPTweak.Gestures.GestureSignals.BlockAdsOn(g.GesturesEnabled,
                Cursor.lockState == CursorLockMode.Locked, g.BlockAdsOn, rmbHeld);
            if (!blockOn && !g.TapAdsActive) Aero.FPTweak.Gestures.RmbGestures.NoteGameAdsOn();
            return blockOn;
        }

        protected override MethodBase GetTargetMethod()
            => AccessTools.PropertySetter(typeof(ProceduralWeaponAnimation), "IsAiming");

        [PatchPrefix]
        private static bool PatchPrefix(ProceduralWeaponAnimation __instance, bool value)
        {
            // Local player only: this setter fires for every player's PWA, including bots and Fika peers applying
            // replicated state. Without this gate, holding RMB locally blocked remote players' IsAiming = true and
            // their ADS was not visible.
            var mainPlayer = StanceManager.FrameWorld()?.MainPlayer;
            if (mainPlayer == null
                || !ReferenceEquals(__instance, mainPlayer.ProceduralWeaponAnimation))
                return true;

            return !ShouldBlock(value);
        }
    }
}
