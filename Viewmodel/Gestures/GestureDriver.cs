using UnityEngine;

namespace Aero.FPTweak.Gestures
{
    // Steps the RMB gesture service every frame (if no hook did earlier) and logs its transitions.
    internal sealed class GestureDriver : MonoBehaviour
    {
        private void Update() => RmbGestures.DriverUpdate();
    }
}
