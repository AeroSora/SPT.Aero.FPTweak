using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Walk-loop weapon bob. Plays the authored walk loop (WalkLoop, lightly smoothed) as a camera-relative offset of
    // WeaponRootAnim, one authored step per measured footfall interval. Applied in HandLayerCameraPatch after the
    // other contributions; it is the only walk bob. The class name is looked up by name from the diagnostic harness.
    internal static class ShoulderPivotBob
    {
        // Footfall timing.
        static float _sinceStep = 999f;
        static float _stepPeriod = 0.5f;   // smoothed interval between footfalls (s)

        // Step phase in footsteps (0..StepCycle; footfalls at whole numbers), shared by every loop, and the sampled,
        // scaled pose: translation in camera axes (metres) and a camera-frame rotation delta.
        const float StepCycle = 8f;   // a multiple of every loop's steps per loop (walk 8, ADS 2)
        static float _stepPhase;
        static float _phaseError;   // footfall phase correction still to be blended in (steps)
        static float _wWalk = 1f;   // walk loop weight: 0 while sprinting
        static float _activity;     // 0 standing .. 1 walking, eased
        static float _dipHold;      // seconds the ground speed has been below the activity with input held
        const float DIP_HOLD_TIME = 0.35f;
        static Vector3 _animPos;
        static Quaternion _animRot = Quaternion.identity;

        // ADS walk (aim loop): 0 hipfire .. 1 aiming, eased; sampled front/rear sight screen angles (degrees).
        static float _adsBlend, _braceBlend;
        static Vector2 _adsFront, _adsRear;

        // The outputs before the latest 120 Hz step. Apply shows the point between these and the latest ones
        // (FPTweakPlugin.SimAlpha), so a frame that ran two steps does not jump twice as far as one that ran one.
        static Vector3 _animPosPrev;
        static Quaternion _animRotPrev = Quaternion.identity;
        static Vector2 _adsFrontPrev, _adsRearPrev;

        // Diagnostic anchor for the harness (read by reflection): the weapon root itself, since this model rotates
        // about it. Valid only while Apply ran this frame or the previous one; otherwise null, so a capture reports
        // no anchor instead of a stale one.
        static Transform _anchorTransform;
        static int _anchorFrame = -10;
        public static Transform VirtualShoulderAnchorTransform =>
            Time.frameCount - _anchorFrame <= 1 ? _anchorTransform : null;
        public static Vector3 VirtualShoulderAnchorLocal => Vector3.zero;

        public static void OnFootstep()
        {
            // Measure the step period from real footfalls; ignore gaps that mean the walk restarted.
            if (_sinceStep > 0.2f && _sinceStep < 1.2f)
                _stepPeriod = Mathf.Lerp(_stepPeriod, _sinceStep, 0.5f);
            _sinceStep = 0f;

            // Queue half the distance to the nearest step; Update bleeds it in so the curves speed up or
            // slow down slightly instead of skipping frames.
            _phaseError = 0.5f * (Mathf.Round(_stepPhase) - _stepPhase);
        }

        public static void Update(float dt)
        {
            if (dt <= 0f) return;
            _animPosPrev = _animPos; _animRotPrev = _animRot;
            _adsFrontPrev = _adsFront; _adsRearPrev = _adsRear;
            _sinceStep += dt;
            var walk = WalkLoop.Walk;
            if (!walk.IsLoaded)
            {
                _animPos = Vector3.zero; _animRot = Quaternion.identity;
                return;
            }

            // Follows the body's actual ground speed, so the loops wind down with the game's deceleration instead of
            // playing on until the position-based movement flag clears.
            float full = Mathf.Max(FPTweakPlugin.WalkLoopFullActivitySpeed.Value, 0.05f);
            float activityTarget = Mathf.Clamp01(MotionReader.GroundSpeed / full);
            // Step-ups, slopes and short drops shrink the controller's horizontal displacement for a few frames while
            // the keys stay held. Hold the activity through such a dip so the loop does not fade out and restart; a
            // released key or a longer slowdown still winds it down with the real speed.
            if (MotionReader.HasMoveInput && activityTarget < _activity)
            {
                if (_dipHold == 0f && _activity - activityTarget > 0.2f && DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[WalkLoop] speed dip held: ground {MotionReader.GroundSpeed:F2} m/s, activity {_activity:F2}");
                _dipHold += dt;
                if (_dipHold < DIP_HOLD_TIME) activityTarget = _activity;
            }
            else _dipHold = 0f;
            _activity = Mathf.MoveTowards(_activity, activityTarget, dt * 7f);

            // Step phase, counted in footsteps over StepCycle steps; each loop samples it at its own steps per loop.
            float stepsPerSecond = 1f / Mathf.Max(_stepPeriod, 0.1f);
            float correction = _phaseError * Mathf.Min(1f, dt * 4f);
            _phaseError -= correction;
            _stepPhase = Mathf.Repeat(_stepPhase + dt * stepsPerSecond + correction, StepCycle);

            // The walk loop fades out while sprinting, since the game's sprint animation owns the weapon there.
            _wWalk = Mathf.MoveTowards(_wWalk, MotionReader.IsSprinting ? 0f : 1f, dt * 5f);

            // Aiming crossfades from the hipfire loop to the ADS walk loop with the shared aim weight. Without the
            // ADS data the hipfire loop stays, scaled by the hipfire-kept setting.
            _adsBlend = SharedTransitionWeights.Aim;
            SharedTransitionWeights.Publish(SharedTransitionWeights.Layer.Walk, _adsBlend);
            float ads = Mathf.Lerp(1f, FPTweakPlugin.WalkLoopAdsStrength.Value, _adsBlend);
            // Active aim (braced, held RMB) is not ADS, so the hipfire loop plays there; reduce it by the setting.
            _braceBlend = SharedTransitionWeights.ActiveAim;
            ads *= Mathf.Lerp(1f, 1f - FPTweakPlugin.WalkLoopActiveAimReduction.Value, _braceBlend);
            if (AimWalkLoop.FrameCount > 0)
            {
                AimWalkLoop.Sample(_stepPhase / Mathf.Max(AimWalkLoop.StepsPerLoop, 1), out Vector2 front, out Vector2 rear);
                float w = (FPTweakPlugin.IsWalkMotion.Value ? FPTweakPlugin.AimWalkIntensity.Value : 0f) * _activity * _adsBlend * _wWalk;
                _adsFront = front * w; _adsRear = rear * w;
            }
            else { _adsFront = _adsRear = Vector2.zero; }

            Vector3 pos = Vector3.zero, rv = Vector3.zero;
            Accumulate(walk, _wWalk, ref pos, ref rv);

            // Per-axis scaling in camera axes (x right, y up, z forward): side = x translation + yaw (about y),
            // vertical = y translation + pitch (about x), roll/push = z translation + roll (about z).
            float size = (FPTweakPlugin.IsWalkMotion.Value ? FPTweakPlugin.WalkLoopExaggeration.Value : 0f) * _activity * ads;
            float side = FPTweakPlugin.WalkLoopSideIntensity.Value, vert = FPTweakPlugin.WalkLoopVerticalIntensity.Value, roll = FPTweakPlugin.WalkLoopRollPushIntensity.Value;
            _animPos = new Vector3(pos.x * side, pos.y * vert, pos.z * roll) * size;
            rv = new Vector3(rv.x * vert, rv.y * side, rv.z * roll) * size;
            float m = rv.magnitude;
            _animRot = m > 1e-6f ? Quaternion.AngleAxis(m, rv / m) : Quaternion.identity;
        }

        // Adds one loop's sampled translation and rotation vector (degrees), weighted.
        static void Accumulate(WalkLoop loop, float weight, ref Vector3 pos, ref Vector3 rv)
        {
            if (weight <= 1e-4f || !loop.IsLoaded) return;
            float phase = _stepPhase / loop.StepsPerLoop;
            pos += loop.SamplePosition(phase) * weight;
            loop.SampleRotation(phase).ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            if (!float.IsInfinity(axis.x) && !float.IsNaN(axis.x)) rv += axis * (angle * weight);
        }

        // Applies the sampled pose to WeaponRootAnim. Call after the other contributions have been written.
        public static void Apply(Transform weaponRootAnim, Transform fireport, Transform camera)
        {
            if (weaponRootAnim == null || camera == null) return;
            _anchorTransform = weaponRootAnim;
            _anchorFrame = Time.frameCount;

            bool smooth = FPTweakPlugin.SmoothBobAndSprintOffset?.Value ?? false;
            float a = smooth && FPTweakPlugin.Instance != null ? FPTweakPlugin.Instance.SimAlpha : 1f;
            Vector3 animPos = smooth ? Vector3.Lerp(_animPosPrev, _animPos, a) : _animPos;
            Quaternion animRot = smooth ? Quaternion.Slerp(_animRotPrev, _animRot, a) : _animRot;
            Vector2 adsFront = smooth ? Vector2.Lerp(_adsFrontPrev, _adsFront, a) : _adsFront;
            Vector2 adsRear = smooth ? Vector2.Lerp(_adsRearPrev, _adsRear, a) : _adsRear;

            // Authored translation, camera axes -> parent space.
            if (weaponRootAnim.parent != null)
                weaponRootAnim.localPosition += weaponRootAnim.parent.InverseTransformVector(camera.TransformVector(animPos));
            // Authored rotation is a camera-frame delta: as a world rotation it is cam * q * cam^-1; re-expressed in
            // WeaponRootAnim's local frame it is wra^-1 * world * wra, applied about the weapon root's own origin.
            Quaternion camRot = camera.rotation;
            Quaternion wraRot = weaponRootAnim.rotation;
            Quaternion world = camRot * animRot * Quaternion.Inverse(camRot);
            weaponRootAnim.localRotation = weaponRootAnim.localRotation * (Quaternion.Inverse(wraRot) * world * wraRot);

            ApplyAds(weaponRootAnim, fireport, camera, adsFront, adsRear);
        }

        // ADS walk loop. The front sight's screen motion becomes a rotation of the whole weapon about the
        // eye (the sight picture drifts as one piece). The rear-minus-front difference becomes a tilt about the
        // muzzle, sized so the weapon root (a proxy for the rear sight) moves by that screen angle:
        // phi = d * z_root / (z_muzzle - z_root), with z the depth along the camera's forward axis.
        static void ApplyAds(Transform weaponRootAnim, Transform fireport, Transform camera, Vector2 adsFront, Vector2 adsRear)
        {
            if (adsFront.sqrMagnitude < 1e-10f && adsRear.sqrMagnitude < 1e-10f) return;
            Vector3 camPos = camera.position;
            Vector3 pos = weaponRootAnim.position;
            Quaternion rot = weaponRootAnim.rotation;

            if (fireport != null)
            {
                Vector3 muzzle = fireport.position;
                float zRoot = Vector3.Dot(pos - camPos, camera.forward);
                float zMuzzle = Vector3.Dot(muzzle - camPos, camera.forward);
                if (zRoot > 0.01f && zMuzzle - zRoot > 0.05f)
                {
                    Vector2 phi = (adsRear - adsFront) * (zRoot / (zMuzzle - zRoot));
                    // Behind the pivot, +yaw moves points left and +pitch (about camera right) moves them up.
                    Quaternion tilt = Quaternion.AngleAxis(-phi.x, camera.up) * Quaternion.AngleAxis(phi.y, camera.right);
                    pos = muzzle + tilt * (pos - muzzle);
                    rot = tilt * rot;
                }
            }

            // In front of the eye, +yaw moves points right and -pitch moves them up.
            Quaternion drift = Quaternion.AngleAxis(adsFront.x, camera.up) * Quaternion.AngleAxis(-adsFront.y, camera.right);
            pos = camPos + drift * (pos - camPos);
            rot = drift * rot;
            weaponRootAnim.SetPositionAndRotation(pos, rot);
        }

        public static void Reset()
        {
            _sinceStep = 999f;
            _activity = 0f;
            _phaseError = 0f;
            _adsBlend = 0f; _braceBlend = 0f;
            _adsFront = _adsRear = Vector2.zero;
            _adsFrontPrev = _adsRearPrev = Vector2.zero;
            _animPos = _animPosPrev = Vector3.zero;
            _animRot = _animRotPrev = Quaternion.identity;
        }

        internal static void ReleaseRaidReferences()
        {
            _anchorTransform = null;
        }
    }
}
