using System.Collections.Generic;

namespace Aero.FPTweak.Gestures
{
    // One working key combination as the binding rule needs it (filled from the game's InputKeyCombination).
    public struct BindingInfo
    {
        public bool IsAim;
        // Exactly one key, and it is the right mouse button.
        public bool BareRmb;
        // The game's press type Press (not Release, Continuous/hold or DoubleClick).
        public bool IsPress;
    }

    // The runtime rules that turn game state into the gesture machine's inputs. They are pure so the adapter's
    // decisions can be unit-tested: the binding gate fails closed, and cancellation covers hands changes,
    // aim-blocking weapon operations, UI and window focus.
    public static class GestureSignals
    {
        // Gestures are allowed only when the working bindings positively contain Aim on bare RMB with Press type. Aim
        // on another key, Aim on RMB with hold (Continuous) or any other type, or no scan yet: not allowed.
        public static bool AimBindingAllowsGestures(IEnumerable<BindingInfo> workingCombinations)
        {
            if (workingCombinations == null) return false;
            bool pressOnRmb = false;
            foreach (var b in workingCombinations)
            {
                if (!b.IsAim || !b.BareRmb) continue;
                if (!b.IsPress) return false; // an RMB Aim with another type owns RMB differently: stay vanilla
                pressOnRmb = true;
            }
            return pressOnRmb;
        }

        // A held gesture ends (and must wait for RMB release) when the hands controller is replaced, or when the
        // firearm's current operation changes to one that does not apply aiming (reload, mod change, utility,
        // checks). Firing and returning to idle never cancel.
        public static bool Cancel(bool handsChanged, bool operationChanged, bool newOperationAllowsAim)
        {
            return handsChanged || (operationChanged && !newOperationAllowsAim);
        }

        // Active aim survives a reload or magazine check; every other gesture still yields to an operation that
        // refuses aim.
        public static bool OperationKeepsGesture(bool newOperationAllowsAim, bool activeAim, bool operationKeepsActiveAim)
        {
            return newOperationAllowsAim || (activeAim && operationKeepsActiveAim);
        }

        // RMB belongs to the game only with the cursor locked to it and the window focused.
        public static bool InGameFocus(bool cursorLocked, bool applicationFocused)
        {
            return cursorLocked && applicationFocused;
        }

        // Whether the game's own ADS-on (IsAiming = true) is held back. Only while the gestures are effectively
        // enabled (consumer switch on, binding positively Aim-on-bare-RMB Press, firearm in hands): otherwise every
        // aim change is vanilla, including hold-to-ADS and Aim on another key.
        public static bool BlockAdsOn(bool gesturesEnabled, bool cursorLocked, bool machineBlocksAdsOn, bool rmbHeld)
        {
            return gesturesEnabled && cursorLocked && (machineBlocksAdsOn || rmbHeld);
        }

        // Whether the game's own ADS-off (IsAiming = false) is held back: only for a tap-ADS the gestures sustain,
        // while RMB is up (the game's own exit) or pressed but still undecided; never against a wall overlap stow,
        // and never with the gestures off. A new hands operation ends the sustain, except that an undecided RMB press
        // is held in every operation that applies aiming (firing, idle), so a tap mid-shot does not drop ADS.
        public static bool BlockAdsOff(bool gesturesEnabled, bool tapAdsActive, bool rmbHeld, bool blockAdsOffWhilePressed,
                                       bool operationChangedSinceTap, bool overlapStow, bool pressUndecided,
                                       bool operationAllowsAim)
        {
            if (!gesturesEnabled || !tapAdsActive) return false;
            if (rmbHeld && !blockAdsOffWhilePressed) return false;
            if (overlapStow) return false;
            if (rmbHeld && pressUndecided && operationAllowsAim) return true;
            return !operationChangedSinceTap;
        }
    }
}
