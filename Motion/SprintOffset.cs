using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using System.Reflection;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Sprint pose model: the game's normal-sprint animation plus a configured offset in screen (camera) axes, applied
    // to WeaponRootAnim after the procedural layers. It is additive, so it follows the game's look-dependent sprint
    // pose rather than replacing it, and is on exactly as far as the game's Running animation is blended in. Normal
    // sprint only; tac sprint is untouched. While sprinting with the offset raised, the viewmodel also pans down
    // along camera-up in proportion to how far the player looks down (half the raise at 60 degrees of look-down).
    internal static class SprintOffset
    {
        static float _weight;
        // Applied strength (weight x busy x speed) after and before the latest 120 Hz step; Apply shows the point
        // between them (FPTweakPlugin.SimAlpha) when smoothing is on.
        static float _applied, _appliedPrev;
        // Sprint-speed share of the offset (see Update); 1 = the game's sprint pose fully built up.
        static float _speedKeep, _sprintSpeedPeak;
        const float SPRINT_SPEED_FULL = 1f;
        public static float Weight => _weight;

        // The offset is tied to the game's Running state on the body animator's base layer: its weight is that
        // state's share of the layer (1 inside it, the crossfade progress while blending in or out, 0 elsewhere), so
        // the offset starts when the run animation starts playing and is gone when it has left, with no timer of its
        // own.
        const int BODY_BASE_LAYER = 0;
        static float _runWeight, _runWeightPrevLogged;
        static bool _runReadFailed, _inRunLogged;
        static float _runPhaseTime;
        // Model and stance gate (this model selected, not tac sprinting, not aiming). A gate change while the run
        // animation keeps playing (tac sprint ending mid-run) ramps at the blend speed; aiming clears at once.
        static float _gateKeep;
        // Exit settle state (see Update).
        // _rejoin: sprinting resumed during the tail; the weight holds until the rising animation weight reaches it.
        static bool _exitActive, _rejoin;
        static float _exitFrom, _exitTime, _exitLength, _exitCrossfade, _prevTarget;
        // Return to idle on the tac sprint layer's spring (Smooth return after sprint): the weight on that spring.
        static readonly SprintReturnSpring _spring = new SprintReturnSpring();
        static float _springTime, _springLow;

        // True while the hands run anything but the idle operation (reload, ammo or chamber check, inspect, ...):
        // those animations play on the plain sprint pose, not on the offset one.
        static bool _handsBusy;
        const float BUSY_FADE_TIME = 0.12f;
        static float _busyKeep = 1f;

        public static bool ModelActive => FPTweakPlugin.IsSprintPose?.Value == true;

        // Share of the body animator's base layer held by the Running state (0..1); -1 when the body animator is not
        // a readable UnityEngine.Animator. exitRemaining is the time left in a crossfade out of the Running state
        // (seconds), or -1 when the layer is not leaving it.
        static float ReadRunStateWeight(IAnimator body, out float exitRemaining)
        {
            exitRemaining = -1f;
            Animator a = (body as AnimationSystem.UnityAnimatorWrapper)?.Animator;
            if (a == null || a.layerCount <= BODY_BASE_LAYER) return -1f;
            int run = AnimStateReader._Running;
            AnimatorStateInfo cur = a.GetCurrentAnimatorStateInfo(BODY_BASE_LAYER);
            bool curRun = cur.fullPathHash == run;
            if (!a.IsInTransition(BODY_BASE_LAYER)) return curRun ? 1f : 0f;
            bool nextRun = a.GetNextAnimatorStateInfo(BODY_BASE_LAYER).fullPathHash == run;
            AnimatorTransitionInfo tr = a.GetAnimatorTransitionInfo(BODY_BASE_LAYER);
            float t = Mathf.Clamp01(tr.normalizedTime);
            if (curRun && !nextRun)
            {
                float duration = tr.durationUnit == DurationUnit.Fixed ? tr.duration : tr.duration * cur.length;
                exitRemaining = Mathf.Max(0f, duration * (1f - t));
            }
            return (curRun ? 1f - t : 0f) + (nextRun ? t : 0f);
        }

        public static void Update(float dt)
        {
            if (dt <= 0f) return;
            _appliedPrev = _applied;
            var player = Comfort.Common.Singleton<EFT.GameWorld>.Instance?.MainPlayer;
            float speed = Mathf.Max(FPTweakPlugin.RunCarryBlendSpeed.Value, 0.1f);
            _busyKeep = Mathf.MoveTowards(_busyKeep, _handsBusy ? 0f : 1f, dt / BUSY_FADE_TIME);

            float run = -1f, exitRemaining = -1f;
            if (!_runReadFailed && player != null)
            {
                try { run = ReadRunStateWeight(player.BodyAnimatorCommon, out exitRemaining); }
                catch (System.Exception ex)
                {
                    _runReadFailed = true;
                    PluginLog.Logger?.LogWarning($"[SprintOffset] reading the body animator's Running state failed ({ex.GetType().Name}: {ex.Message}); the offset falls back to a timed blend on the sprint flag");
                }
            }
            // Without a readable body animator the offset blends on the sprint flag at the blend speed.
            _runWeight = run >= 0f ? run : Mathf.MoveTowards(_runWeight, MotionReader.IsSprinting ? 1f : 0f, dt * speed);
            LogRunPhase(dt, run >= 0f);

            bool gate = ModelActive && !ViewmodelMod.StanceManager.IsTacSprintActive && !MotionReader.IsAiming;
            // Outside the run animation the gate takes its value at once, so the offset starts with the animation.
            if (MotionReader.IsAiming || _runWeight <= 0f) _gateKeep = gate ? 1f : 0f;
            else _gateKeep = Mathf.MoveTowards(_gateKeep, gate ? 1f : 0f, dt * speed);
            float target = _runWeight * _gateKeep;
            // Exit settle: the game's run-to-idle crossfade is linear, so an offset that followed it would stop dead
            // at the idle pose. On the way out the offset follows the larger of the animation weight and an ease-out
            // from where the exit began, w0 * (1 - t/T)^2. T is twice the time left in the game's crossfade (read
            // from the transition), so the ease starts leaving at exactly the crossfade's rate, stays at or above the
            // animation weight throughout, and comes to rest with zero speed; the setting is the minimum T. Only a
            // rising animation weight (sprinting again) ends the settle early; aiming clears at once.
            float settle = FPTweakPlugin.SprintOffsetExitSettleSeconds?.Value ?? 0f;
            // With Smooth return after sprint on, the weight is 0 or on the spring whenever the player is not sprinting; a return starts from
            // the weight shown (none from 0), and the spring keeps the weight until it is at rest, also if the setting is turned off meanwhile.
            bool springOn = !MotionReader.IsAiming && (_spring.Active || (FPTweakPlugin.IsSmoothSprintReturn?.Value == true && !MotionReader.IsSprinting));
            if (MotionReader.IsAiming)
            {
                _spring.Reset();
                _weight = target; _exitActive = _rejoin = false;
            }
            else if (springOn)
            {
                // Nothing to return from a weight of 0.
                if (_spring.Active || _weight != 0f)
                {
                    if (!_spring.Active)
                    {
                        _spring.Start(_weight);
                        _springTime = 0f; _springLow = _weight;
                        if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[SprintOffset] return on the tac sprint spring started from weight {_weight:F2}");
                    }
                    _springTime += dt;
                    _spring.Step(MotionReader.IsSprinting, target, ViewmodelMod.Patches.SpringGetPatch.TacSprintReturnStep(dt));
                    _weight = !_spring.Active && MotionReader.IsSprinting ? target : _spring.Value;
                    if (_weight < _springLow) _springLow = _weight;
                    if (!_spring.Active && DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[SprintOffset] return on the tac sprint spring ended after {_springTime:F2} s (lowest weight {_springLow:F2})");
                }
                _exitActive = _rejoin = false;
            }
            else if (settle <= 1e-3f)
            {
                _weight = target; _exitActive = _rejoin = false;
            }
            else if (_rejoin)
            {
                // Holding after an interrupted settle: follow the animation once it reaches the held weight; if it
                // falls again first, the next frame starts a new settle from the held weight.
                if (target >= _weight) { _rejoin = false; _weight = target; }
                else if (target < _prevTarget - 1e-4f) _rejoin = false;
            }
            else if (_exitActive)
            {
                if (target > _prevTarget + 1e-4f)
                {
                    // Sprinting again during the tail: the displayed weight holds (it is not dropped to the lower
                    // animation weight) until the rising animation weight reaches it, so the pose does not jump.
                    if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[SprintOffset] exit settle interrupted after {_exitTime:F2} s of {_exitLength:F2} s (run animation weight rising, {target:F2}; holding {_weight:F2} until it catches up)");
                    _exitActive = false;
                    if (target >= _weight) _weight = target; else _rejoin = true;
                }
                else
                {
                    _exitTime += dt;
                    float u = Mathf.Clamp01(_exitTime / _exitLength);
                    _weight = Mathf.Max(target, _exitFrom * (1f - u) * (1f - u));
                    if (u >= 1f)
                    {
                        _exitActive = false;
                        if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[SprintOffset] exit settled in {_exitTime:F2} s from weight {_exitFrom:F2} (crossfade time left at the start {_exitCrossfade:F2} s; run animation weight now {target:F2})");
                    }
                }
            }
            else if (target < _weight - 1e-5f)
            {
                _exitActive = true; _exitFrom = _weight; _exitTime = dt;
                _exitCrossfade = exitRemaining;
                _exitLength = Mathf.Max(settle, exitRemaining > 0f ? 2f * exitRemaining : 0f);
                float u = Mathf.Clamp01(_exitTime / _exitLength);
                _weight = Mathf.Max(target, _exitFrom * (1f - u) * (1f - u));
                if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[SprintOffset] exit settle started from weight {_exitFrom:F2}: crossfade time left {exitRemaining:F2} s, settle {_exitLength:F2} s");
            }
            else
            {
                _weight = target;
            }
            _prevTarget = target;

            // From a standstill the game enables sprint at once but ramps MovementContext.SprintSpeed from 0.01
            // (SprintAcceleration), and its setter feeds the body animator's sprint-speed parameter, so the sprint
            // pose builds up with that speed. The offset scales with it while sprinting and holds the last value on
            // exit (the Running state's crossfade takes it out from there).
            var mc = player?.MovementContext;
            if (gate && _runWeight > 0f && MotionReader.IsSprinting && mc != null)
            {
                _speedKeep = Mathf.Clamp01(mc.SprintSpeed / SPRINT_SPEED_FULL);
                _sprintSpeedPeak = Mathf.Max(_sprintSpeedPeak, mc.SprintSpeed);
            }
            else if (_sprintSpeedPeak > 0f && !MotionReader.IsSprinting)
            {
                if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[SprintOffset] sprint ended: peak sprint speed {_sprintSpeedPeak:F2} (offset full at {SPRINT_SPEED_FULL:F2})");
                _sprintSpeedPeak = 0f;
            }
            if (_weight <= 1e-4f && !_spring.Active) _speedKeep = 0f;
            _applied = _weight * _busyKeep * _speedKeep;
        }

        // One line when the Running state starts blending in, one when it is fully in, and one when it has fully
        // left, with the time each phase took, so the offset's timing can be read against the animation.
        static void LogRunPhase(float dt, bool fromAnimator)
        {
            if (!DeveloperHooks.RoutineLog) return;
            _runPhaseTime += dt;
            string src = fromAnimator ? "body animator Running state" : "sprint flag (timed)";
            if (_runWeightPrevLogged <= 0f && _runWeight > 0f)
            {
                PluginLog.Logger?.LogInfo($"[SprintOffset] run animation blending in ({src}, weight {_runWeight:F2}, sprinting={MotionReader.IsSprinting})");
                _runPhaseTime = 0f; _inRunLogged = false;
            }
            else if (!_inRunLogged && _runWeight >= 1f)
            {
                PluginLog.Logger?.LogInfo($"[SprintOffset] run animation fully in after {_runPhaseTime:F2} s ({src})");
                _inRunLogged = true; _runPhaseTime = 0f;
            }
            else if (_runWeightPrevLogged > 0f && _runWeight <= 0f)
            {
                PluginLog.Logger?.LogInfo($"[SprintOffset] run animation left; offset weight {_weight:F2}, " + (_exitActive ? "exit settle still easing it out" : "no settle running") + $" ({src}, {_runPhaseTime:F2} s since the last phase, sprinting={MotionReader.IsSprinting})");
                _runPhaseTime = 0f;
            }
            _runWeightPrevLogged = _runWeight;
        }

        // True while the firearm controller runs a hands action (reload, check, inspect, any utility or other
        // non-idle operation).
        public static bool IsHandsBusy(EFT.Player.FirearmController fc)
        {
            // Utility actions (ammo or chamber checks, inspect, and ones added by other code) derive from
            // UtilityOperation : Idling, so "not Idling" alone misses them. An active underbarrel launcher idles in
            // LauncherIdling, with LauncherUtilityOperation as its utility action.
            var op = fc?.CurrentOperation;
            bool idle = (op is EFT.Player.FirearmController.Idling && !(op is EFT.Player.FirearmController.UtilityOperation))
                     || (op is EFT.Player.FirearmController.LauncherIdling && !(op is EFT.Player.FirearmController.LauncherUtilityOperation));
            return fc != null && !idle;
        }

        static float _panDownM, _appliedWeight;
        static int _panDownFrame = -1;
        public static float DiagPanDownM => _panDownM;
        public static float DiagAppliedWeight => _appliedWeight;

        public static void Apply(Transform weaponRootAnim, Transform cam, EFT.Player.FirearmController fc, EFT.Player player)
        {
            _panDownM = 0f; _appliedWeight = 0f; _diagFrame = -1;
            bool busy = IsHandsBusy(fc);
            if (busy != _handsBusy && DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo("[SprintOffset] hands " + (busy ? "busy (" + fc.CurrentOperation?.GetType().Name + "): offset blends out" : "idle"));
            _handsBusy = busy;
            bool smooth = FPTweakPlugin.SmoothBobAndSprintOffset?.Value ?? false;
            float w = smooth && FPTweakPlugin.Instance != null ? Mathf.Lerp(_appliedPrev, _applied, FPTweakPlugin.Instance.SimAlpha) : _applied;
            // The latest step's gates win over the in-between sample: once the offset is off (settle finished, run
            // animation gone) or the player aims, nothing of the previous step is shown.
            if ((Mathf.Abs(_applied) <= 1e-4f && !_spring.Active) || MotionReader.IsAiming || !ModelActive) w = 0f;
            if (weaponRootAnim == null || cam == null || Mathf.Abs(w) <= 1e-4f) return;
            // Linear: Unity crossfades blend poses linearly in time, and the weight follows one. BusyKeep clears the
            // offset within BUSY_FADE_TIME of an action starting, whatever crossfade the weight follows.
            Vector3 rot = new Vector3(FPTweakPlugin.RunCarryPitch.Value, FPTweakPlugin.RunCarryYaw.Value, FPTweakPlugin.RunCarryRoll.Value) * w;
            Vector3 off = new Vector3(FPTweakPlugin.RunCarrySide.Value, FPTweakPlugin.RunCarryUp.Value, FPTweakPlugin.RunCarryForward.Value) * w;
            // Running pan-down: the raised viewmodel drops along camera-up as the player looks down (pitch positive =
            // down). The pan is applied after PlayerBones.ShiftWeaponRoot (see PanDownAfterShiftWeaponRoot), not
            // here.
            if (!DeveloperHooks.DisableRunningPanDown)
            {
                float lookDown = player != null ? player.Rotation.y : 0f;
                float pan = RunPanDownModel.Drop(FPTweakPlugin.RunCarryUp.Value, lookDown, FPTweakPlugin.RunPanDownFullAngle.Value, FPTweakPlugin.RunPanDownStrength.Value, w);
                _panDownM = pan;
                _panDownFrame = Time.frameCount;
            }
            _appliedWeight = w;
            // Rotation about the camera's own axes (x right, y up, z forward), pivoting at the weapon root, then a
            // translation along the same axes.
            Quaternion qCam = Quaternion.AngleAxis(rot.z, Vector3.forward) * Quaternion.AngleAxis(rot.y, Vector3.up) * Quaternion.AngleAxis(rot.x, Vector3.right);
            Quaternion qWorld = cam.rotation * qCam * Quaternion.Inverse(cam.rotation);
            weaponRootAnim.SetPositionAndRotation(weaponRootAnim.position + cam.TransformVector(off),
                                                  qWorld * weaponRootAnim.rotation);
            _diagFrame = Time.frameCount; _diagRoot = weaponRootAnim;
            _diagRootPos = weaponRootAnim.position; _diagRootRot = weaponRootAnim.rotation;
            _diagCamPos = cam.position; _diagCamRot = cam.rotation;
        }

        // Diagnostic: the pose right after the Apply write, for ReleaseMeasures to compare with the render-time pose.
        static int _diagFrame = -1;
        static Transform _diagRoot;
        static Vector3 _diagRootPos, _diagCamPos;
        static Quaternion _diagRootRot, _diagCamRot;
        internal static bool TryGetApplyPose(out int frame, out Transform root, out Vector3 rootPos, out Quaternion rootRot, out Vector3 camPos, out Quaternion camRot)
        {
            frame = _diagFrame; root = _diagRoot; rootPos = _diagRootPos; rootRot = _diagRootRot; camPos = _diagCamPos; camRot = _diagCamRot;
            return _diagFrame >= 0 && _diagRoot != null;
        }

        internal class PanDownAfterShiftWeaponRoot : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(PlayerBones), nameof(PlayerBones.ShiftWeaponRoot));

            [PatchPostfix]
            [HarmonyPriority(Priority.Last)]
            static void Postfix(PlayerBones __instance)
            {
                var player = Comfort.Common.Singleton<GameWorld>.Instance?.MainPlayer;
                if (player == null || !ReferenceEquals(player.PlayerBones, __instance)) return;
                if (_panDownFrame != Time.frameCount || _panDownM <= 0f) return;
                var root = __instance.Weapon_Root_Anim;
                var cam = Camera.main?.transform;
                if (root == null || cam == null) return;
                root.position -= cam.up * _panDownM;
            }
        }

        public static void Reset() { _spring.Reset(); _springTime = _springLow = 0f; _panDownFrame = -1; _diagFrame = -1; _diagRoot = null; _panDownM = _appliedWeight = 0f; _weight = 0f; _applied = _appliedPrev = 0f; _handsBusy = false; _busyKeep = 1f; _speedKeep = 0f; _sprintSpeedPeak = 0f; _runWeight = _runWeightPrevLogged = 0f; _gateKeep = 0f; _exitActive = _rejoin = false; _exitFrom = _exitTime = _exitLength = _exitCrossfade = _prevTarget = 0f; _inRunLogged = false; _runPhaseTime = 0f; }
    }
}
