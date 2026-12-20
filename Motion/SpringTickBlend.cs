using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // One spring's state right after its last fixed step. The drawn value is the spring's Current minus the last
    // step's Velocity scaled by the time left to the next step, so it lies on the line between the last two steps. If
    // Current no longer equals the recorded value (a reset or any outside change) the spring is drawn as it is.
    // Equals is used on purpose, since Unity's == is approximate and would treat a tiny Current as unchanged.
    internal struct SpringTick
    {
        Vector3 _current, _velocity;
        double _time;
        bool _valid;

        public void Record(Vector3 current, Vector3 velocity, double tickTime)
        {
            _current = current;
            _velocity = velocity;
            _time = tickTime;
            _valid = true;
        }

        public void Clear() => _valid = false;

        public Vector3 Drawn(Vector3 current, double drawTime, double fixedDelta)
        {
            if (!_valid || !current.Equals(_current) || fixedDelta <= 0.0) return current;
            double alpha = (drawTime - _time) / fixedDelta;
            if (alpha >= 1.0) return current;
            if (alpha < 0.0) alpha = 0.0;
            return current - _velocity * (float)(1.0 - alpha);
        }
    }

    // Per-frame state for the four weapon springs, matched by reference (taken as object so the class has no game
    // dependency). FrameTime returns the real frame time when it is at least the fixed step and the game's own time
    // otherwise; the aim and camera blends use it.
    internal static class SpringTickBlend
    {
        static object _handsRotation, _handsPosition, _cameraRotation, _cameraPosition;
        static SpringTick _handsRotationTick, _handsPositionTick, _cameraRotationTick, _cameraPositionTick;
        static double _drawTime, _fixedDelta;

        public static void BeginFrame(object handsRotation, object handsPosition, object cameraRotation, object cameraPosition, double drawTime, double fixedDelta)
        {
            Track(ref _handsRotation, ref _handsRotationTick, handsRotation);
            Track(ref _handsPosition, ref _handsPositionTick, handsPosition);
            Track(ref _cameraRotation, ref _cameraRotationTick, cameraRotation);
            Track(ref _cameraPosition, ref _cameraPositionTick, cameraPosition);
            _drawTime = drawTime;
            _fixedDelta = fixedDelta;
        }

        static void Track(ref object known, ref SpringTick tick, object spring)
        {
            if (ReferenceEquals(known, spring)) return;
            known = spring;
            tick.Clear();
        }

        public static bool Tracks(object spring)
            => spring != null && (ReferenceEquals(spring, _handsRotation) || ReferenceEquals(spring, _handsPosition)
                || ReferenceEquals(spring, _cameraRotation) || ReferenceEquals(spring, _cameraPosition));

        public static void Step(object spring, Vector3 current, Vector3 velocity, double tickTime)
        {
            if (spring == null) return;
            if (ReferenceEquals(spring, _handsRotation)) _handsRotationTick.Record(current, velocity, tickTime);
            else if (ReferenceEquals(spring, _handsPosition)) _handsPositionTick.Record(current, velocity, tickTime);
            else if (ReferenceEquals(spring, _cameraRotation)) _cameraRotationTick.Record(current, velocity, tickTime);
            else if (ReferenceEquals(spring, _cameraPosition)) _cameraPositionTick.Record(current, velocity, tickTime);
        }

        public static void Step(ref SpringTick tick, Vector3 current, Vector3 velocity, double tickTime)
        {
            tick.Record(current, velocity, tickTime);
        }

        public static Vector3 Drawn(object spring, Vector3 current)
        {
            if (spring == null) return current;
            if (ReferenceEquals(spring, _handsRotation)) return Drawn(_handsRotationTick, current);
            if (ReferenceEquals(spring, _handsPosition)) return Drawn(_handsPositionTick, current);
            if (ReferenceEquals(spring, _cameraRotation)) return Drawn(_cameraRotationTick, current);
            if (ReferenceEquals(spring, _cameraPosition)) return Drawn(_cameraPositionTick, current);
            return current;
        }

        public static Vector3 Drawn(in SpringTick tick, Vector3 current) => tick.Drawn(current, _drawTime, _fixedDelta);

        public static bool IsCameraRotation(object spring) => spring != null && ReferenceEquals(spring, _cameraRotation);

        public static float FrameTime(float gameDt, float frameDt, float fixedDelta) => frameDt >= fixedDelta ? frameDt : gameDt;

        internal static void ReleaseRaidReferences()
        {
            _handsRotation = null;
            _handsPosition = null;
            _cameraRotation = null;
            _cameraPosition = null;
        }
    }
}
