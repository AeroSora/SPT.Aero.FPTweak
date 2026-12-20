using EFT;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Per-frame movement readings of the local player, refreshed from the update patches.
    internal static class MotionReader
    {
        const float DEFAULT_TRACKING_THRESHOLD = 0.001f;
        const float INPUT_DEADZONE_SQR = 0.01f;
        const float SPEED_DIVISOR = 0.6f;
        const float TILT_DIVISOR = 5f;

        public static bool IsAiming;
        public static bool IsSprinting;
        public static bool IsPlayerMovement;
        public static bool HasMoveInput;
        public static float GroundSpeed;
        public static float LeanNormal;
        public static float LastStepTimeAbs;

        // Sign of the sideways input while moving (-1, 0 or 1).
        public static int MoveSide { get; private set; }

        // Sign of the forward input while moving (-1, 0 or 1).
        public static int MoveForward { get; private set; }

        static float _normalSpeed;
        static int _lastFrame = -1;
        static int _stillUpdates;
        static Vector3 _lastPosition = Vector3.zero;

        public static float GetNormalSpeed() => _normalSpeed;

        static int SignOf(float v) => v == 0f ? 0 : (int)Mathf.Sign(v);

        public static void Refresh(Player player)
        {
            if (player == null) return;

            Vector2 input = player.InputDirection;
            Vector3 velocity = player.MovementContext.Velocity;

            IsAiming = player.ProceduralWeaponAnimation.IsAiming;
            IsSprinting = player.IsSprintEnabled;
            _normalSpeed = player.Speed / SPEED_DIVISOR;
            GroundSpeed = Mathf.Sqrt(velocity.x * velocity.x + velocity.z * velocity.z);
            HasMoveInput = input.sqrMagnitude > INPUT_DEADZONE_SQR;
            LastStepTimeAbs = Time.time - player.SinceLastStep;
            LeanNormal = player.MovementContext.Tilt / TILT_DIVISOR;

            if (Time.frameCount == _lastFrame) return;
            _lastFrame = Time.frameCount;

            float threshold = FPTweakPlugin.LookTrackingThreshold != null
                ? FPTweakPlugin.LookTrackingThreshold.Value
                : DEFAULT_TRACKING_THRESHOLD;
            Vector3 position = player.Position;
            bool moved = (position - _lastPosition).magnitude > threshold;
            _lastPosition = position;

            if (moved)
            {
                _stillUpdates = 0;
                IsPlayerMovement = true;
            }
            else if (++_stillUpdates >= 2)
            {
                IsPlayerMovement = false;
            }

            MoveSide = IsPlayerMovement ? SignOf(input.x) : 0;
            MoveForward = IsPlayerMovement ? SignOf(input.y) : 0;
        }
    }
}
