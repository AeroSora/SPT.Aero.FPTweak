using EFT;
using UnityEngine;

namespace ViewmodelMod
{
    // Owns the port-arms wall stow and the smoothed wall pose the registered pose layer reads. It takes the raw wall
    // pose from the layer, crossfades it into the stow pose by the stow weight, and eases the result with SmoothDamp.
    // Frame order: the layer's wall servo updates first and is given the stow weight and direction left by the
    // previous frame, then the stow advances. Passing the current frame's weight to the servo would change the feel
    // the motion was tuned with.
    public static class WallStow
    {
        // Port-arms stow: hand-keyed curves, crossfaded with the layer's wall pose. The game's stow decision
        // (TurnAway blend) is the trigger; Patch_TurnAwayStow fades the game's pull-back out by StowShare.
        static WallStowCurve _stowEnterPos, _stowEnterRot, _stowExitPos, _stowExitRot;
        static bool _stowCurvesOk, _stowOnExit = true; // which authored curve is active
        static int _stowDir; // +1 forward along it, -1 reversing
        public static bool StowCurvesOk => _stowCurvesOk;
        static float _stowT = 1f; // progress along the active stow curve (enter or exit), 0..1
        // 0 = no stow .. 1 = fully in the port-arms pose (along the active curve).
        public static float StowWeight => !_stowCurvesOk ? 0f : (_stowOnExit ? 1f - _stowT : _stowT);
        // True while the stow weight is falling: playing the exit curve, or reversing the entry.
        static bool StowRetreating => _stowOnExit ? _stowDir > 0 : _stowDir < 0;

        // The stow weight smoothed by the same spring as the stow pose: how much of the game's pull-back the stow has taken over.
        static float _share, _shareVel;
        public static float StowShare => _share;

        // SmoothDamp output state.
        static Vector3 _rot, _rotVel, _pos, _posVel;
        const float SMOOTH_TIME   = 0.11f;
        // ADS clears the wall poses in step with the game's aim weight.
        static readonly HarmonyLib.AccessTools.FieldRef<EFT.Animations.ProceduralWeaponAnimation, float> _aimingWeightRef =
            HarmonyLib.AccessTools.FieldRefAccess<EFT.Animations.ProceduralWeaponAnimation, float>("_aimingWeight");

        // 0 = wall poses fully shown, 1 = suppressed for ADS. Shared with CornerPose.
        public static float AimSuppression { get; private set; }

        public static Vector3 Rotation { get; private set; }
        public static Vector3 Position { get; private set; }

        // True while the wall response is owned here (drawback suppressed, gestures blocked). Includes the smoothed
        // tail so vanilla does not pop back in.
        public static bool IsActive => WeaponPoseLayer.Current.WallHeld || _rot.sqrMagnitude > 1e-6f || _pos.sqrMagnitude > 1e-8f;

        public static void LoadStowPoses()
        {
            _stowEnterPos = WallStowCurves.Get("aero_stow_enter_position");
            _stowEnterRot = WallStowCurves.Get("aero_stow_enter_rotation");
            _stowExitPos  = WallStowCurves.Get("aero_stow_exit_position");
            _stowExitRot  = WallStowCurves.Get("aero_stow_exit_rotation");
            _stowCurvesOk = _stowEnterPos != null && _stowEnterRot != null && _stowExitPos != null && _stowExitRot != null;
            if (!_stowCurvesOk) Plugin.Logger?.LogError("[WallStow] stow curves missing — custom stow falls back to vanilla.");
        }

        public static void Update(Player player, float dt)
        {
            float weightBefore = StowWeight;
            WeaponPoseLayer.Current.UpdateWall(player, dt, weightBefore, StowRetreating);
            Vector3 rawRot = WeaponPoseLayer.Current.WallRotation, rawPos = WeaponPoseLayer.Current.WallPosition;

            // Port-arms stow: progress follows the game's stow decision along the hand-keyed curves, and the layer's
            // wall pose crossfades into it by the same weight (one handover, no gap).
            UpdateStow(player, dt);
            _share = Aero.FPTweak.Motion.StowHandover.Damp(_share, StowWeight, ref _shareVel, SMOOTH_TIME, dt);
            if (_stowCurvesOk && StowWeight > 0f)
            {
                float w = StowWeight;
                Vector3 sRot = _stowOnExit ? _stowExitRot.Evaluate(_stowT) : _stowEnterRot.Evaluate(_stowT);
                Vector3 sPos = _stowOnExit ? _stowExitPos.Evaluate(_stowT) : _stowEnterPos.Evaluate(_stowT);
                if (_stowRight) ToRightSide(ref sRot, ref sPos, _stowOnExit ? 1f - _stowT : _stowT);
                rawRot = Vector3.Lerp(rawRot, sRot, w);
                rawPos = Vector3.Lerp(rawPos, sPos, w);
            }
            // Pose editor preview: hold the full stow on the chosen side.
            if (_stowCurvesOk && Aero.FPTweak.Motion.DeveloperHooks.StowPreviewSide != 0)
            {
                rawRot = _stowEnterRot.Evaluate(1f);
                rawPos = _stowEnterPos.Evaluate(1f);
                if (Aero.FPTweak.Motion.DeveloperHooks.StowPreviewSide > 0) ToRightSide(ref rawRot, ref rawPos, 1f);
            }

            // Smoothed into the output (removes flutter and mode-switch snaps).
            _rot = Vector3.SmoothDamp(_rot, rawRot, ref _rotVel, SMOOTH_TIME, Mathf.Infinity, dt);
            _pos = Vector3.SmoothDamp(_pos, rawPos, ref _posVel, SMOOTH_TIME, Mathf.Infinity, dt);
            // Follow the game's own aim progress, so the wall pose fades exactly as the sights come up and the gun
            // travels straight from the wall pose to ADS. A fixed faster fade reached the right-side hip pose first,
            // sweeping the gun across the screen from a left stow or left corner pose.
            var pwa = player?.ProceduralWeaponAnimation;
            AimSuppression = pwa != null ? Mathf.Clamp01(_aimingWeightRef(pwa)) : 0f;
            float shown = 1f - AimSuppression;
            Rotation = _rot * shown;
            Position = _pos * shown;
            Trace(player?.ProceduralWeaponAnimation?.TurnAway, dt);
        }

        // Per-frame trace for TRACE_WINDOW seconds after a wall servo engage, an unwinding, or a stow start: which
        // input steps when the weapon jolts at a corner (game overlap and stow blend, servo progress, stow weight,
        // corner side pose).
        const float TRACE_WINDOW = 0.4f;
        static float _traceLeft;
        // Starts the trace window (a wall servo engage or an unwinding).
        public static void RequestTrace() => _traceLeft = TRACE_WINDOW;
        static bool _traceStow;
        static void Trace(TurnAwayEffector ta, float dt)
        {
            bool stowOn = StowWeight > 0f;
            if (stowOn && !_traceStow) _traceLeft = TRACE_WINDOW;
            _traceStow = stowOn;
            if (_traceLeft <= 0f) return;
            _traceLeft -= dt;
            if (Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) Plugin.Logger?.LogInfo($"[WallStow] trace f={Time.frameCount} dt={dt * 1000f:F1}ms depth={(ta != null ? ta.OverlapDepth : 0f):F3} overlap={(ta != null ? ta.OverlapValue : 0f):F3} blend={(ta != null ? ta._blend : 0f):F2} {WeaponPoseLayer.Current.WallDiagnostics} stowW={StowWeight:F2} stowT={_stowT:F2} rot={_rot.magnitude:F2} pos={_pos.magnitude * 1000f:F1}mm rotVel={_rotVel.magnitude:F0} posVel={_posVel.magnitude * 1000f:F0}mm/s corner={Aero.FPTweak.Motion.CornerPose.Side:F2}");
        }

        // A reversal plays the active curve backwards (continuous pose); the other curve only starts from its own
        // start point (exit from the full stow, enter from the shoulder).
        static void UpdateStow(Player player, float dt)
        {
            var ta = player?.ProceduralWeaponAnimation?.TurnAway;
            // Live overlap required: the game keeps _blend when Process returns early after contact ends.
            bool want = _stowCurvesOk && Aero.FPTweak.Motion.FPTweakPlugin.IsWallStow?.Value == true
                        && player?.HandsController is Player.FirearmController
                        && ta != null && !ta._isInProne && ta.OverlapValue > 0.001f && ta._blend > 0.5f;
            // Hold: the stow raises the weapon out of the wall, which clears the game's overlap and would drop the
            // stow, lowering the weapon back into the wall (an endless flip at the boundary distance). While stowing
            // or stowed, contact is instead judged from the camera, which the stow does not move: something within
            // the weapon's length ahead keeps the stow.
            if (!want && StowWeight > 0f && _stowCurvesOk && Aero.FPTweak.Motion.FPTweakPlugin.IsWallStow?.Value == true
                && player?.HandsController is Player.FirearmController fc && ta != null && !ta._isInProne)
                want = CameraBlocked(player, fc.WeaponLn);
            // Release debounce: on uneven or angled geometry the hold test can miss for a frame or two while the
            // weapon is still against the wall; the stow leaves only after STOW_RELEASE_DELAY of continuous clear.
            if (want) _stowClearTimer = 0f;
            else if (StowWeight > 0f && !(_stowOnExit && _stowDir > 0))
            {
                _stowClearTimer += dt;
                if (_stowClearTimer < STOW_RELEASE_DELAY) want = true;
            }
            float tIn = Mathf.Max(Aero.FPTweak.Motion.FPTweakPlugin.StowTransitionTime?.Value ?? 0.36f, 0.05f);
            float tOut = Mathf.Max(Aero.FPTweak.Motion.FPTweakPlugin.StowExitTime?.Value ?? 0.4f, 0.05f);
            int before = _stowDir; bool beforeExit = _stowOnExit;
            if (want)
            {
                // Both authored-path neutral endpoints (exit finished, or entry reversed all the way back) count as a
                // completed cycle: a fresh stow re-chooses its side. Mid-path reversals keep the latched side.
                bool atNeutral = (_stowOnExit && _stowT >= 1f) || (!_stowOnExit && _stowT <= 0f && _stowDir <= 0);
                if (atNeutral) { _stowOnExit = false; _stowT = 0f; _stowDir = 1; _stowRight = ChooseStowRight(player); } // from the shoulder
                else _stowDir = _stowOnExit ? -1 : 1; // reverse exit / keep entering
            }
            else
            {
                if (!_stowOnExit && _stowT >= 1f) { _stowOnExit = true; _stowT = 0f; _stowDir = 1; } // from the full stow
                else _stowDir = _stowOnExit ? 1 : -1; // keep exiting / reverse enter
            }
            if ((before != _stowDir || beforeExit != _stowOnExit) && Aero.FPTweak.Motion.DeveloperHooks.RoutineLog)
                Plugin.Logger?.LogInfo($"[WallStow] stow {(want ? "in" : "out")} curve={(_stowOnExit ? "exit" : "enter")} dir={_stowDir} t={_stowT:F2} clearFor={_stowClearTimer:F2}s {WeaponPoseLayer.Current.WallDiagnostics}");
            _stowT = Mathf.Clamp01(_stowT + _stowDir * dt / (_stowOnExit ? tOut : tIn));
        }

        // The right-side stow is the authored left stow mirrored (rot x,-y,-z; pos -x,y,z) plus a tuned correction,
        // scaled by progress along the path. Mirroring alone renders the gun upright at screen centre, because the
        // pose layer rotates about the hands, not the screen centre.
        static void ToRightSide(ref Vector3 rot, ref Vector3 pos, float progress)
        {
            rot = new Vector3(rot.x, -rot.y, -rot.z);
            pos = new Vector3(-pos.x, pos.y, pos.z);
            rot += new Vector3(Aero.FPTweak.Motion.FPTweakPlugin.StowRightPitch.Value, Aero.FPTweak.Motion.FPTweakPlugin.StowRightYaw.Value, Aero.FPTweak.Motion.FPTweakPlugin.StowRightRoll.Value) * progress;
            pos += new Vector3(Aero.FPTweak.Motion.FPTweakPlugin.StowRightX.Value, Aero.FPTweak.Motion.FPTweakPlugin.StowRightY.Value, Aero.FPTweak.Motion.FPTweakPlugin.StowRightZ.Value) * progress;
        }

        // Side of the current stow, latched when it starts from the shoulder and kept through reversals.
        static bool _stowRight;
        public static bool StowRight => _stowRight;
        const float SIDE_PROBE_ANGLE = 35f, SIDE_PROBE_RANGE = 2.5f, SIDE_PROBE_MARGIN = 0.3f;

        // Auto: raise the weapon toward the more blocked side so the more open side stays visible. Ties (within the
        // margin) keep the authored left stow.
        static bool ChooseStowRight(Player player)
        {
            var mode = Aero.FPTweak.Motion.FPTweakPlugin.StowSide?.Value ?? Aero.FPTweak.Motion.FPTweakPlugin.StowSideMode.Auto;
            if (mode != Aero.FPTweak.Motion.FPTweakPlugin.StowSideMode.Auto) return mode == Aero.FPTweak.Motion.FPTweakPlugin.StowSideMode.Right;
            Transform cam = Camera.main != null ? Camera.main.transform : null;
            if (cam == null) return false;
            float left = ClearDistance(player, cam, -SIDE_PROBE_ANGLE), right = ClearDistance(player, cam, SIDE_PROBE_ANGLE);
            bool chooseRight = right + SIDE_PROBE_MARGIN < left;
            if (Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) Plugin.Logger?.LogInfo($"[WallStow] stow side={(chooseRight ? "right" : "left")} mode={mode} clearLeft={left:F2} clearRight={right:F2}");
            return chooseRight;
        }

        static float ClearDistance(Player player, Transform cam, float yaw)
        {
            Vector3 dir = Quaternion.AngleAxis(yaw, cam.up) * cam.forward;
            int n = Physics.RaycastNonAlloc(new Ray(cam.position, dir), _hits, SIDE_PROBE_RANGE,
                EFTHardSettings.Instance.WEAPON_OCCLUSION_LAYERS, QueryTriggerInteraction.Ignore);
            float best = SIDE_PROBE_RANGE;
            for (int i = 0; i < n; i++)
            {
                var go = _hits[i].collider != null ? _hits[i].collider.gameObject : null;
                if (go != null && go != player.gameObject && _hits[i].distance < best) best = _hits[i].distance;
            }
            return best;
        }

        static readonly RaycastHit[] _hits = new RaycastHit[16];
        // Stow hold test: a sphere of about the weapon's half-width swept from the camera, so an angled wall or an
        // edge the weapon still touches keeps the stow (a single centre ray misses those).
        const float STOW_HOLD_RADIUS = 0.07f;
        const float STOW_RELEASE_DELAY = 0.2f;
        static float _stowClearTimer;
        static bool CameraBlocked(Player player, float length)
        {
            Transform cam = Camera.main != null ? Camera.main.transform : null;
            if (cam == null || length <= 0f) return false;
            int n = Physics.SphereCastNonAlloc(new Ray(cam.position, cam.forward), STOW_HOLD_RADIUS, _hits, length,
                EFTHardSettings.Instance.WEAPON_OCCLUSION_LAYERS, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var col = _hits[i].collider;
                if (col != null && col.gameObject != player.gameObject && !col.transform.IsChildOf(player.gameObject.transform)) return true;
            }
            return false;
        }

        public static void Reset()
        {
            _stowOnExit = true; _stowT = 1f; _stowDir = 0; _stowRight = false; _stowClearTimer = 0f;
            _rot = _rotVel = _pos = _posVel = Vector3.zero;
            _share = _shareVel = 0f;
            Rotation = Vector3.zero;
            Position = Vector3.zero;
            AimSuppression = 0f;
            _traceLeft = 0f; _traceStow = false;
        }
    }
}
