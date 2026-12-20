using System;

namespace Aero.FPTweak.Gestures
{
    // Steps RmbGestureMachine at most once per rendered frame, from whichever caller asks first. The game can call
    // the IsAiming setter or run its input update before the plugin's Update in the same frame, so the driver's
    // Update and the native hooks all call EnsureUpdated: the first one steps the machine with that frame's input
    // (frame-stable) and the rest read the result. A call made while the machine is stepping (its own aim change
    // re-entering the setter hook) returns without stepping again.
    public sealed class GestureFrameClock
    {
        private readonly RmbGestureMachine _machine;
        private readonly Func<GestureFrame> _readFrame;
        private readonly IAimControl _aim;
        private int _lastFrame = int.MinValue;

        public GestureFrameClock(RmbGestureMachine machine, Func<GestureFrame> readFrame, IAimControl aim)
        {
            _machine = machine;
            _readFrame = readFrame;
            _aim = aim;
        }

        public RmbGestureMachine Machine => _machine;
        // True while the machine is being stepped (its aim changes are in flight).
        public bool Stepping { get; private set; }
        // Which caller stepped the machine in the last stepped frame (diagnostic).
        public string LastStepper { get; private set; }
        public int LastSteppedFrame => _lastFrame;

        // Returns true if this call stepped the machine.
        public bool EnsureUpdated(int frame, string caller)
        {
            if (Stepping || frame == _lastFrame) return false;
            Stepping = true;
            try
            {
                _lastFrame = frame;
                LastStepper = caller;
                _machine.Update(_readFrame(), _aim);
            }
            finally
            {
                Stepping = false;
            }
            return true;
        }

        // Forgets the last stepped frame (scene change); the next call steps again.
        public void Rewind() => _lastFrame = int.MinValue;
    }
}
