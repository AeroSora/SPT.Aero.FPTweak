namespace Aero.FPTweak.Gestures
{
    // What the machine needs from the game to change ADS (implemented over FirearmController.SetAim).
    public interface IAimControl
    {
        bool IsAiming { get; }
        // Requests ADS on or off; returns whether the game's aim state now equals the request.
        bool TrySetAim(bool value);
    }

    // One frame of raw input and game context.
    public struct GestureFrame
    {
        public bool RmbDown, RmbHeld, RmbUp;
        // A configured modifier key (slots 1 and 2) is held.
        public bool ModifierHeld;
        public bool Moving;
        public bool Sprinting;
        // Cursor locked to the game (no menu, inventory or other UI).
        public bool CursorLocked;
        // A weapon operation that ends gestures started, or the hands controller changed.
        public bool Cancel;
        public float DeltaTime;
    }

    public enum GestureState
    {
        Idle,
        TapPending,
        ActiveAim,
        Zoom,
        ModifierPress,
        WaitForRelease
    }

    // The RMB gesture state machine. From hipfire: tap toggles ADS on release, hold enters active aim. From tap-ADS:
    // tap leaves ADS on release, hold zooms while held and stays in ADS on release (zoom trigger on the right mouse
    // button), or enters active aim (zoom trigger off). A modifier held when RMB goes down, or pressed before the
    // threshold, leaves the press to the game's modifier command; while moving from hipfire it always enters active
    // aim. It is pure logic: raw input arrives in GestureFrame and ADS changes go through IAimControl.
    public sealed class RmbGestureMachine
    {
        public float HoldThreshold = 0.15f;
        // Hybrid gestures on (hybrid aiming setting on, Aim bound to bare RMB with Press type). Off until the runtime
        // confirms it, so every ADS gate stays vanilla before then.
        public bool GesturesEnabled;
        // Zoom on with the hold-right-mouse trigger. Off: a hold in tap-ADS is active aim.
        public bool ZoomOnRmbHold = true;

        public GestureState State { get; private set; } = GestureState.Idle;
        public bool TapAdsActive { get; private set; }
        public bool ActiveAim => State == GestureState.ActiveAim;
        public bool Zoom => State == GestureState.Zoom;
        // A hold gesture is active (active aim or zoom).
        public bool HoldActive => ActiveAim || Zoom;
        // Block the game's own ADS-on while RMB belongs to a gesture or a modifier press.
        public bool BlockAdsOn => State == GestureState.TapPending || State == GestureState.ActiveAim
                                  || State == GestureState.ModifierPress;
        // Hold back the game's ADS-off while RMB is pressed in tap-ADS (the press is decided on release).
        public bool BlockAdsOffWhilePressed => TapAdsActive && (State == GestureState.TapPending
                                  || State == GestureState.Zoom || State == GestureState.ModifierPress);
        // RMB is pressed and the tap/hold decision is still open (tap window or modifier press).
        public bool PressUndecided => State == GestureState.TapPending || State == GestureState.ModifierPress;
        // Last transition, for the diagnostic log; cleared by the caller.
        public string LastEvent;

        private float _held;
        private float _sinceTap;
        private bool _haveTap;
        private float _press;      // diagnostic only: RMB press time through the decision frame
        private bool _pressing;

        private string Timing()
        {
            string prev = _haveTap ? _sinceTap.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " s after previous tap" : "first tap";
            return " (press " + _press.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " s, " + prev + ")";
        }

        public void Update(GestureFrame f, IAimControl aim)
        {
            if (_haveTap) _sinceTap += f.DeltaTime;
            if (_pressing) _press += f.DeltaTime;
            // The game left ADS on its own (operation yield, overlap stow, death): follow it.
            if (TapAdsActive && !aim.IsAiming)
            {
                TapAdsActive = false;
                if (State == GestureState.Zoom) End("zoom ended: ADS left by the game");
            }

            if (!GesturesEnabled)
            {
                if (State != GestureState.Idle || TapAdsActive) Reset(aim, "gestures off");
                return;
            }

            if (f.Sprinting)
            {
                if (State != GestureState.Idle || TapAdsActive) Reset(aim, "sprint");
                return;
            }

            if (!f.CursorLocked || f.Cancel)
            {
                // Gestures end; a tap-ADS stays (the game decides whether aiming survives). RMB must be let go first.
                if (State != GestureState.Idle && State != GestureState.WaitForRelease)
                    End(f.Cancel ? "cancelled" : "UI opened", f.RmbHeld);
                return;
            }

            switch (State)
            {
                case GestureState.WaitForRelease:
                    if (!f.RmbHeld) State = GestureState.Idle;
                    return;

                case GestureState.Idle:
                    if (!f.RmbDown) return;
                    _press = 0f;
                    _pressing = true;
                    if (f.ModifierHeld) { ResolveModifier(f, aim); return; }
                    State = GestureState.TapPending;
                    _held = 0f;
                    return;

                case GestureState.TapPending:
                    _held += f.DeltaTime;
                    if (f.ModifierHeld && f.RmbHeld) { ResolveModifier(f, aim); return; }
                    // Tolerance: summed frame times fall a hair short of the threshold in float.
                    if (f.RmbHeld && _held >= HoldThreshold - 1e-4f) { StartHold(aim); return; }
                    if (!f.RmbHeld) Tap(aim);
                    return;

                case GestureState.ActiveAim:
                case GestureState.Zoom:
                    if (!f.RmbHeld) End(State == GestureState.Zoom ? "zoom off" : "active aim off");
                    return;

                case GestureState.ModifierPress:
                    if (!f.RmbHeld) { State = GestureState.Idle; _pressing = false; LastEvent = "modifier press released"; }
                    return;
            }
        }

        // Clears everything; leaves ADS if this machine was sustaining it (raid end, sprint, gestures off).
        public void Reset(IAimControl aim, string why)
        {
            if (TapAdsActive && aim != null && aim.IsAiming) aim.TrySetAim(false);
            TapAdsActive = false;
            State = GestureState.Idle;
            _held = 0f;
            _pressing = false;
            _press = 0f;
            _haveTap = false;
            _sinceTap = 0f;
            LastEvent = "reset: " + why;
        }

        private void ResolveModifier(GestureFrame f, IAimControl aim)
        {
            bool hipfire = !TapAdsActive;
            if (hipfire && f.Moving)
            {
                StartHold(aim);
                return;
            }
            State = GestureState.ModifierPress;
            LastEvent = "modifier press: EFT command first";
        }

        private void StartHold(IAimControl aim)
        {
            if (TapAdsActive && ZoomOnRmbHold)
            {
                State = GestureState.Zoom;
                LastEvent = "zoom on" + Timing();
                return;
            }
            // Active aim needs ADS off first; a hands operation can defer it, then retry next frame.
            if (aim.IsAiming && !aim.TrySetAim(false))
            {
                if (State == GestureState.Idle) { State = GestureState.TapPending; _held = HoldThreshold; }
                return;
            }
            TapAdsActive = false;
            State = GestureState.ActiveAim;
            LastEvent = "active aim on" + Timing();
        }

        private void Tap(IAimControl aim)
        {
            State = GestureState.Idle;
            if (TapAdsActive)
            {
                // Follow the game's answer: a refused ADS-off (a hands operation holding aim) keeps tap-ADS, so the
                // next tap tries again and the log does not claim an exit that did not happen.
                bool off = aim.TrySetAim(false);
                TapAdsActive = !off && aim.IsAiming;
                LastEvent = (off ? "tap: ADS off" : "tap: ADS off refused by the game (still aiming)") + Timing();
            }
            else if (aim.TrySetAim(true))
            {
                TapAdsActive = true;
                LastEvent = "tap: ADS on" + Timing();
            }
            else
            {
                LastEvent = "tap: ADS refused by the game" + Timing();
            }
            _pressing = false;
            _haveTap = true;
            _sinceTap = 0f;
        }

        private void End(string why, bool rmbStillHeld = false)
        {
            State = rmbStillHeld ? GestureState.WaitForRelease : GestureState.Idle;
            LastEvent = why + Timing();
            _pressing = false;
            _held = 0f;
        }
    }
}
