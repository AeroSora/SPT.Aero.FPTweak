using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Values a separate add-on sets for its developer settings. Each one is neutral until the add-on
    // sets it, so without the add-on nothing changes. Only the add-on writes them; the release only reads them.
    internal static class DeveloperHooks
    {
        // Test switches.
        public static bool HoldActiveAimKey;
        public static bool DisableRunningPanDown;

        // Routine log lines are written only while this is on. Warnings, errors, start-up and load lines do not
        // depend on it.
        public static bool RoutineLog;

        // Test offsets added to the stance output layer and to the weapon root after the hand layers.
        public static Vector3 StanceLayerRotation, StanceLayerPosition;
        public static Vector3 HandLayerRotation, HandLayerPosition;

        // The side the pose editor previews the wall stow on: 0 off, 1 right, -1 left.
        public static int StowPreviewSide;
    }
}
