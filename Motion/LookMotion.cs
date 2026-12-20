using EFT;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Look input for the look-driven models: the local player's look rotation, sampled once per render frame before
    // the fixed-step loop, turned into per-step turn and a smoothed look velocity (LookFrameRate, LookRateFilter).
    // Read by WeaponDeadzone and Parallax.
    internal static class LookMotion
    {
        static Player _player;
        static LookFrameRate _frame;
        static LookRateFilter _filter;
        static bool _loggedNonFinite;

        // Yaw turned this step (deg, positive right).
        public static float StepYaw { get; private set; }
        // Pitch turned this step (deg, positive down).
        public static float StepPitch { get; private set; }
        // Smoothed yaw rate (deg/s, positive right).
        public static float YawRate => _filter.YawRate;
        // Smoothed look speed (deg/s), bounded by the look-speed cap.
        public static float Speed => _filter.Speed;
        // Smoothed yaw rate from the frame-spread rate (deg/s, positive right); steady at constant look speed.
        public static float SteadyYawRate => _filter.SteadyYawRate;
        // This frame's yaw rate over the frame's real time (deg/s, positive right).
        public static float SpreadYawRate => _frame.SpreadYawRate;
        // This frame's pitch rate over the frame's real time (deg/s, positive down).
        public static float SpreadPitchRate => _frame.SpreadPitchRate;

        // Called once per render frame, before the fixed-step loop, with the number of steps it will run.
        public static void BeginFrame(Player player, int steps, float frameSeconds)
        {
            if (!ReferenceEquals(player, _player))
            {
                _player = player;
                _frame.Reset();
                _filter.Reset();
                StepYaw = StepPitch = 0f;
            }
            if (_player == null) return;
            Vector2 rotation = _player.Rotation;
            _frame.BeginFrame(rotation.x, rotation.y, steps, FPTweakPlugin.SIM_DT, frameSeconds);
        }

        // One fixed step; runs before the models that read it.
        public static void Simulate(float dt)
        {
            if (_player == null) { StepYaw = StepPitch = 0f; return; }
            _frame.TakeStepTurn(out float yaw, out float pitch);
            StepYaw = yaw;
            StepPitch = pitch;
            float scale = FPTweakPlugin.LookSpeedSmoothing.Value;
            _filter.Step(yaw / dt, _frame.SpreadYawRate, _frame.SpreadPitchRate, dt,
                LookStep.TimeConstantFromRate(scale),
                LookStep.LookSpeedCap(FPTweakPlugin.LookSpeedLimit.Value, scale));
            if (!LookStep.Finite(_filter.YawRate) || !LookStep.Finite(_filter.SteadyYawRate) || !LookStep.Finite(_filter.Speed))
            {
                if (!_loggedNonFinite)
                {
                    _loggedNonFinite = true;
                    PluginLog.Logger?.LogWarning($"[LookMotion] non-finite look rate (turn {yaw}, {pitch}); reset to 0");
                }
                _filter.Reset();
            }
        }
    }
}
