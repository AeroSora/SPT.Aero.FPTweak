using System.Reflection;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Sprint camera coupling. MovePlayerState.UpdateRotation smooths the body yaw toward the commanded yaw, then
    // applies it through MovementContext.ApplyRotation. While walking the aim layer keeps the hands on the camera
    // azimuth, but the sprint animation has no aim layer, so the weapon rides the lagging body. This postfix
    // re-applies the body yaw while sprinting: below the turn-rate threshold it sets the yaw to the commanded yaw
    // exactly, and from the threshold to 1.5 times it fades to the game's own lag. Only the local player is affected. The coupling also runs
    // for 0.35 s after the sprint flag clears, in MovePlayerState and SprintToIdleTransitionState, with the turn rate
    // frozen, so a fast look during sprint-to-idle does not make the gun jump.
    public class Patch_SprintBodyCoupling : ModulePatch
    {
        // Cached by WeaponStatsUpdatePatch (IsYourPlayer-gated) so the postfix can cheaply reject bots and network
        // players running the same state code.
        internal static MovementContext LocalMovementContext;

        // Base chase rate (per second) inside that release band; the rate used is COUPLED_RATE * (1 - release) / release.
        const float COUPLED_RATE = 25f;

        // Smoothed yaw turn rate (deg/s), measured here from the commanded yaw so the gate works regardless of what
        // is in hands.
        static float _prevYaw;
        static float _turnRate;
        static bool _yawInitialized;

        // Frame-order diagnostic: the commanded yaw at the last coupled body rotation and its frame, compared with
        // the commanded yaw and the body's yaw when the camera pose is built (SampleAtCamera). A nonzero "yaw moved
        // after body rotation" means input lands after the body rotation in the frame, which the coupling cannot
        // remove.
        static float _rotYaw;
        static int _rotFrame = -1;
        static int _sumFrames, _sumNoRotation;
        static float _sumMaxMoved, _sumMaxGap, _sumMaxRate;

        // Hold after sprint ends: the coupling keeps running for SPRINT_EXIT_HOLD seconds after the sprint flag clears.
        const float SPRINT_EXIT_HOLD = 0.35f;
        static float _lastSprintTime = -1000f;
        static int _lastTrackerFrame = -1;
        static int _holdFrames;
        static bool _holdOpen;
        static float _holdMaxGap;
        static readonly System.Collections.Generic.List<EPlayerState> _holdStates = new System.Collections.Generic.List<EPlayerState>();

        static void CloseHold(bool restarted)
        {
            if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[SprintCoupling] exit hold: {_holdFrames} frames held, states {string.Join(",", _holdStates)}, max body-to-look gap {_holdMaxGap:F2} deg, sprint restarted {(restarted ? "yes" : "no")}");
            _holdOpen = false; _holdFrames = 0; _holdMaxGap = 0f; _holdStates.Clear();
        }

        internal static void SampleAtCamera(Player player)
        {
            var mc = player?.MovementContext;
            if (mc == null || !ReferenceEquals(mc, LocalMovementContext) || FPTweakPlugin.IsSprintCameraCoupling?.Value != true) return;
            if (mc.IsSprintEnabled)
            {
                if (_holdOpen) CloseHold(true);
            }
            else
            {
                if (!_holdOpen && _sumFrames > 0) { _holdOpen = true; _holdMaxGap = 0f; _holdStates.Clear(); }
                if (_holdOpen)
                {
                    if (Time.time - _lastSprintTime >= SPRINT_EXIT_HOLD) CloseHold(false);
                    else
                    {
                        _holdMaxGap = Mathf.Max(_holdMaxGap, Mathf.Abs(Mathf.DeltaAngle(player.gameObject.transform.eulerAngles.y, mc.Yaw)));
                        EPlayerState? sn = mc.CurrentState?.Name;
                        if (sn.HasValue && !_holdStates.Contains(sn.Value)) _holdStates.Add(sn.Value);
                    }
                }
            }
            if (!mc.IsSprintEnabled)
            {
                if (_sumFrames > 0)
                {
                    if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[SprintCoupling] sprint: {_sumFrames} frames, no coupled body rotation in {_sumNoRotation}, max yaw moved after body rotation {_sumMaxMoved:F2} deg, max body-to-look yaw gap {_sumMaxGap:F2} deg, peak sustained turn {_sumMaxRate:F0} deg/s");
                    _sumFrames = _sumNoRotation = 0; _sumMaxMoved = _sumMaxGap = _sumMaxRate = 0f;
                }
                return;
            }
            _sumFrames++;
            float yaw = mc.Yaw;
            if (_rotFrame != Time.frameCount) _sumNoRotation++;
            else _sumMaxMoved = Mathf.Max(_sumMaxMoved, Mathf.Abs(Mathf.DeltaAngle(_rotYaw, yaw)));
            _sumMaxGap = Mathf.Max(_sumMaxGap, Mathf.Abs(Mathf.DeltaAngle(player.gameObject.transform.eulerAngles.y, yaw)));
            _sumMaxRate = Mathf.Max(_sumMaxRate, _turnRate);
        }

        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(MovePlayerState), nameof(MovePlayerState.UpdateRotation));

        [PatchPostfix]
        private static void PatchPostfix(MovePlayerState __instance, float deltaTime)
        {
            if (FPTweakPlugin.IsSprintCameraCoupling?.Value != true) return;
            Couple(__instance.MovementContext, deltaTime, ref __instance._smoothedYawRotation);
        }

        // Shared by the MovePlayerState and SprintToIdleTransitionState postfixes. smoothedYaw is the calling state's
        // own _smoothedYawRotation.
        internal static void Couple(MovementContext mc, float deltaTime, ref float smoothedYaw)
        {
            if (mc == null || !ReferenceEquals(mc, LocalMovementContext)) return;
            bool held = false;
            if (mc.IsSprintEnabled)
            {
                _lastSprintTime = Time.time;
                // No postfix runs in idle, so the reset below can be missed; a gap in tracker updates means a stale
                // _prevYaw, so start the tracker again.
                if (_lastTrackerFrame < Time.frameCount - 1) _yawInitialized = false;
            }
            else if (Time.time - _lastSprintTime < SPRINT_EXIT_HOLD)
            {
                held = true;
            }
            else
            {
                // Reset the tracker between sprint sessions: a stale _prevYaw would register one bogus turn-rate
                // spike (up to 180 deg / dt) on the first frame of the next sprint and wrongly release the coupling
                // for about 0.3 s.
                _yawInitialized = false;
                return;
            }
            if (deltaTime <= 1e-5f) return;

            float yaw = mc.Yaw;
            if (held)
            {
                // Turn rate stays frozen; only keep _prevYaw current so a restarted sprint sees one frame of turn.
                _prevYaw = yaw; _yawInitialized = true; _lastTrackerFrame = Time.frameCount;
            }
            else
            {
                // Smoothed turn rate of the commanded yaw (deg/s) at 2.5/s, a window of about 0.4 s. A faster rate
                // lets the instantaneous mouse rate through: a casual 45 degree flick peaks at 300-450 deg/s and
                // would break the coupling. The long window reads such a flick as about 90 deg/s (stays coupled)
                // while a sustained 200 deg/s spin still climbs to the threshold and releases.
                if (!_yawInitialized) { _prevYaw = yaw; _yawInitialized = true; }
                float instRate = Mathf.Abs(Mathf.DeltaAngle(_prevYaw, yaw)) / deltaTime;
                _prevYaw = yaw;
                _lastTrackerFrame = Time.frameCount;
                _turnRate = Mathf.Lerp(_turnRate, instRate, 1f - Mathf.Exp(-2.5f * deltaTime));
            }

            // Release ramp: full coupling below the threshold, fading to the game's own lag by 1.5 times the
            // threshold (fast spins keep their weight).
            float thresh = Mathf.Max(FPTweakPlugin.SprintCouplingBreakThreshold?.Value ?? 200f, 10f);
            float release = Mathf.Clamp01((_turnRate - thresh) / (thresh * 0.5f));
            if (release >= 1f) return; // fully released — leave vanilla's result

            // Below the threshold the body takes the commanded yaw exactly: a 25/s chase would leave a gap of turn
            // rate / 25 (about 12 deg at 300 deg/s), which reads as the weapon detaching from the camera on fast
            // sprint turns. Across the release band the chase rate runs from infinite (exact lock) at release 0 down
            // to 0 (the game's value) at release 1, so the per-frame correction k = 1 - exp(-rate * dt) is continuous
            // in turn speed at every frame rate.
            float effRate = release <= 0f ? float.PositiveInfinity : COUPLED_RATE * (1f - release) / release;
            float k = release <= 0f ? 1f : 1f - Mathf.Exp(-effRate * deltaTime);
            smoothedYaw = Mathf.LerpAngle(smoothedYaw, yaw, k);
            _rotYaw = yaw; _rotFrame = Time.frameCount;
            if (held) _holdFrames++;
            mc.ApplyRotation(
                Quaternion.AngleAxis(smoothedYaw, Vector3.up) * mc.AnimatorDeltaRotation);
        }
    }

    // Same coupling for the sprint-to-idle transition state, which has its own UpdateRotation and its own
    // _smoothedYawRotation. Runs the hold after a sprint ends, under the sprint camera coupling setting.
    public class Patch_SprintToIdleBodyCoupling : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(SprintToIdleTransitionState), nameof(SprintToIdleTransitionState.UpdateRotation));

        [PatchPostfix]
        private static void PatchPostfix(SprintToIdleTransitionState __instance, float deltaTime)
        {
            if (FPTweakPlugin.IsSprintCameraCoupling?.Value != true) return;
            Patch_SprintBodyCoupling.Couple(__instance.MovementContext, deltaTime, ref __instance._smoothedYawRotation);
        }
    }
}
