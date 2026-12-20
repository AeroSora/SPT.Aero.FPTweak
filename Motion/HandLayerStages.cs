using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // The weapon root pose at the steps of the hand-layer write, for the diagnostics in a separate add-on. The
    // hand-layer postfix only writes these values, once per rendered frame; the add-on only reads them.
    internal static class HandLayerStages
    {
        public static int Frame;
        public static Vector3 GamePosition, LayersPosition, OffsetPosition, FinalPosition;
        public static Quaternion GameRotation, LayersRotation, OffsetRotation, FinalRotation;
        public static Vector3 DirectionalSway, Parallax, Total;
    }
}
