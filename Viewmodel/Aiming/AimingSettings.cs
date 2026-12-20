using System;
using BepInEx.Configuration;

namespace Aero.FPTweak.Aiming
{
    public enum ZoomTrigger
    {
        HoldRightMouseWhileAiming,
        HoldBreath,
        Off
    }

    // The settings of the wider field of view slider, the aiming field of view and the zoom.
    internal static class AimingSettings
    {
        // One switch for the field of view and the right mouse button.
        internal static ConfigEntry<bool> FovAndRmbHold;

        // The value of the switch at the start. The patches of both features are applied once, so a change needs a restart.
        internal static bool On;

        internal static ConfigEntry<float> SliderWidening, SightsFov, OpticsFov, Zoom;
        internal static ConfigEntry<ZoomTrigger> Trigger;
        internal static ConfigEntry<float> SightsSensitivity, OpticsSensitivity, WalkSpeedPercent;

        // Lowest value of the field of view slider.
        internal static int SliderMin() => 50 - (int)Math.Round(SliderWidening.Value);

        // Highest value of the field of view slider.
        internal static int SliderMax() => 75 + (int)Math.Round(SliderWidening.Value);

        // The factor the aiming field of view is multiplied by while zoomed.
        internal static float ZoomFactor() => 1f / Zoom.Value;
    }
}
