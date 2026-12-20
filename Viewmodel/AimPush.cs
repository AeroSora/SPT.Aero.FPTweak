using UnityEngine;

namespace ViewmodelMod
{
    // The shoulder push that plays when the weapon is raised to aim or changes pose at the hip. One push runs at a
    // time: it starts on the aim-in or pose-change event, scales its pace and reach by the weapon's aiming speed, and
    // ends when its duration elapses or the player leaves the state it belongs to.
    internal struct AimPush
    {
        private enum Phase { None, Aim, Pose }

        // The running push and the time it started.
        private Phase _phase;
        private float _start;

        // Spring speed multiplier for the current frame.
        public float Speed;
        // Position offset of the push.
        public Vector3 Position;
        // Rotation offset of the push in degrees.
        public Vector3 Rotation;
        // True while a push is running.
        public bool Active => _phase != Phase.None;

        // Advance the push for this frame and refresh the outputs.
        public void Update(float now, bool aiming, bool aimStarted, bool poseChanged, float aimingSpeed, float poseScale)
        {
            float strength = (Plugin._AimPushEnabled?.Value ?? true) ? (Plugin._AimPushStrength?.Value ?? 0f) : 0f;
            float stanceSpeed = Plugin._PoseMoveSpeed?.Value ?? 1f;
            if (!(strength > 0f))
            {
                _phase = Phase.None;
                Position = Vector3.zero;
                Rotation = Vector3.zero;
                Speed = aiming ? 1f : stanceSpeed;
                return;
            }

            bool poseToo = Plugin._WeightAffectsPoses?.Value ?? true;
            float aimAmount = (Plugin._WeightScalesMotion?.Value ?? true) ? (Plugin._WeightScaleAmount?.Value ?? 1f) : 0f;
            float poseAmount = poseToo ? (Plugin._PoseMoveAccent?.Value ?? 1f) : 0f;
            WeaponFactors(aimingSpeed, aimAmount, out float aimPace, out float aimReach);
            WeaponFactors(aimingSpeed, poseAmount, out float posePace, out float poseReach);

            if (aimStarted) { _phase = Phase.Aim; _start = now; }
            if (poseChanged && poseToo) { _phase = Phase.Pose; _start = now; }

            float duration = Plugin._AimPushDuration?.Value ?? 0.15f;
            if ((_phase == Phase.Aim && !aiming) || (_phase == Phase.Pose && aiming)
                || (_phase == Phase.Aim && now - _start >= duration * aimReach)
                || (_phase == Phase.Pose && now - _start >= duration * poseReach))
                _phase = Phase.None;

            float throwSpeed = Plugin._AimPushSpeed?.Value ?? 2f;
            if (_phase == Phase.Aim) Speed = throwSpeed * aimPace;
            else if (_phase == Phase.Pose) Speed = throwSpeed * posePace;
            else if (aiming) Speed = (Plugin._AimPushSettleSpeed?.Value ?? 1.5f) * aimPace;
            else Speed = stanceSpeed * posePace;

            if (_phase == Phase.None)
            {
                Position = Vector3.zero;
                Rotation = Vector3.zero;
                return;
            }

            bool inAim = _phase == Phase.Aim;
            float reach = inAim ? aimReach : poseReach;
            float gain = inAim ? strength : poseScale;
            Position = new Vector3(0f, Plugin._AimPushUp?.Value ?? -0.015f, Plugin._AimPushForward?.Value ?? 0.02f) * reach * gain;
            Rotation = new Vector3(Plugin._AimPushPitch?.Value ?? 0f, Plugin._AimPushYaw?.Value ?? 0f, Plugin._AimPushRoll?.Value ?? 0f) * reach * gain;
        }

        // Pace and reach multipliers for a weapon: amount 0 gives 1 for both, 1 applies the full aiming speed.
        private static void WeaponFactors(float aimingSpeed, float amount, out float pace, out float reach)
        {
            pace = Mathf.LerpUnclamped(1f, aimingSpeed, amount);
            reach = Mathf.LerpUnclamped(1f, 1f / Mathf.Max(aimingSpeed, 0.5f), amount);
        }
    }
}
