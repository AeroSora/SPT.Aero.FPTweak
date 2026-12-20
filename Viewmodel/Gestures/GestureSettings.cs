using BepInEx.Configuration;
using UnityEngine;

namespace Aero.FPTweak.Gestures
{
    // The settings of the right mouse button gestures: how long a hold takes and which keys count as modifiers.
    internal static class GestureSettings
    {
        internal static ConfigEntry<float> HoldTime;
        internal static ConfigEntry<KeyCode> ModifierKey1, ModifierKey2;
    }
}
