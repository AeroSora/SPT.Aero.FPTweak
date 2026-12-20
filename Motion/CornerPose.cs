using EFT;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // With a wall beside the weapon, the weapon shifts away from it, dips and cants with its top leaning away. A wall
    // on the right moves the rifle about a quarter screen width left, slightly down, with about 30 deg of cant; the
    // sizes are starting values. The signed side is CornerSensor.SideRight - SideLeft (a corridor with walls on both
    // sides cancels). It fades out as the frontal overlap grows, so frontal walls are left to the
    // pose layer and the wall stow, and while aiming unless configured otherwise.
    internal static class CornerPose
    {
        static float _side, _sideVel;   // smoothed signed side, -1 (wall left) .. +1 (wall right)
        static float _held, _holdTimer;
        static float _chosenSide, _switchTimer;
        public static float Side => _side;
        public static float LastBendDeg { get; set; }
        public static float LastTargetDistance { get; private set; }
        static readonly RaycastHit[] _hits = new RaycastHit[16];

        public static void Update(float dt)
        {
            if (dt <= 0f) return;
            float target = 0f;
            if (FPTweakPlugin.CornerPoseOn && CornerSensor.Valid)
            {
                target = Mathf.Clamp(CornerSensor.SideRight - CornerSensor.SideLeft, -1f, 1f);
                // Side hysteresis: once a side is chosen, the other side must win by the margin for the
                // switch time before the pose crosses over; otherwise the chosen side holds (at reduced
                // strength while the reading disagrees).
                if (Mathf.Abs(target) > 1e-4f)
                {
                    float sign = Mathf.Sign(target);
                    if (_chosenSide == 0f) _chosenSide = sign;
                    if (sign != _chosenSide)
                    {
                        bool clear = Mathf.Abs(target) > FPTweakPlugin.CornerSideSwitchMargin.Value;
                        _switchTimer = clear ? _switchTimer + dt : 0f;
                        if (_switchTimer >= FPTweakPlugin.CornerSideSwitchTime.Value) { _chosenSide = sign; _switchTimer = 0f; }
                        else target = 0f;
                    }
                    else _switchTimer = 0f;
                }
                // Frontal walls belong to the pose layer and the stow: hand over gradually as the frontal overlap
                // grows (a wide ramp, so the two crossfade instead of switching).
                float frontal = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.6f, CornerSensor.EftOverlapNormalised));
                target *= 1f - frontal;
            }
            // Hold: a strong reading is kept for the hold time, so a brief sensor drop (the view grazing the wall,
            // a missed cast) does not release the pose. Attack is fast; release is slower, so it settles back smoothly.
            if (Mathf.Abs(target) >= Mathf.Abs(_held) || (Mathf.Abs(target) > 1e-4f && Mathf.Sign(target) != Mathf.Sign(_held))) { _held = target; _holdTimer = FPTweakPlugin.CornerPoseHoldTime.Value; }
            else if ((_holdTimer -= dt) > 0f) target = _held;
            else _held = target;
            bool releasing = Mathf.Abs(target) < Mathf.Abs(_side);
            float time = releasing ? FPTweakPlugin.CornerPoseReleaseTime.Value : FPTweakPlugin.CornerPoseResponseTime.Value;
            _side = Mathf.SmoothDamp(_side, target, ref _sideVel, Mathf.Max(time, 0.01f), Mathf.Infinity, dt);
        }

        // Applies the pose to WeaponRootAnim after the other contributions (world space, camera axes).
        public static void Apply(Transform weaponRootAnim, Transform camera)
        {
            const float SHIFT_M = 0.07f, DIP_M = 0.03f, CANT_DEG = 20f;   // at "Corner adjust strength" 1
            float strength = FPTweakPlugin.CornerPoseStrength.Value;
            if (weaponRootAnim == null || camera == null || Mathf.Abs(_side) < 1e-4f) return;
            // ADS suppression is applied to the output (fast, shared with the wall stow) rather than the
            // target, so aiming is not delayed by the pose's release smoothing.
            float s = _side * Mathf.Lerp(1f, FPTweakPlugin.CornerPoseAdsStrength.Value, ViewmodelMod.WallStow.AimSuppression);
            float a = Mathf.Abs(s);
            Vector3 pos = weaponRootAnim.position
                        - camera.right * (s * strength * SHIFT_M)      // away from the wall
                        - camera.up * (a * strength * DIP_M);          // and a little down
            // Unity: +angle about forward turns up toward left, so a wall on the right (s > 0) leans the top left.
            Quaternion cant = Quaternion.AngleAxis(s * strength * CANT_DEG, camera.forward);
            weaponRootAnim.SetPositionAndRotation(pos, cant * weaponRootAnim.rotation);
        }

        // What the screen centre looks at: the first hit along the camera's forward axis (weapon occlusion
        // layers, own collider ignored), clamped to the minimum distance; the fallback distance when nothing is hit.
        static float _smoothedTargetDistance = -1f;

        // The screen-centre aim point for the shot bend, with its distance smoothed in log space so it glides instead
        // of jumping when the centre ray crosses different geometry.
        public static Vector3 SmoothedScreenCentreTarget(Transform camera, Player player, float dt)
        {
            Vector3 raw = ScreenCentreTarget(camera, player);
            float d = Mathf.Max(LastTargetDistance, 0.1f);
            float k = 1f - Mathf.Exp(-dt / Mathf.Max(FPTweakPlugin.CornerBendDistanceSmoothing.Value, 0.01f));
            _smoothedTargetDistance = _smoothedTargetDistance < 0f ? d : Mathf.Exp(Mathf.Lerp(Mathf.Log(_smoothedTargetDistance), Mathf.Log(d), k));
            return camera.position + camera.forward * _smoothedTargetDistance;
        }

        static Vector3 ScreenCentreTarget(Transform camera, Player player)
        {
            float fallback = FPTweakPlugin.CornerConvergeFallback.Value, minDist = FPTweakPlugin.CornerConvergeMinDistance.Value;
            float dist = fallback;
            int n = Physics.RaycastNonAlloc(new Ray(camera.position, camera.forward), _hits, fallback, EFTHardSettings.Instance.WEAPON_OCCLUSION_LAYERS);
            for (int i = 0; i < n; i++)
            {
                var go = _hits[i].collider != null ? _hits[i].collider.gameObject : null;
                if (go == null || (player != null && go == player.gameObject)) continue;
                if (_hits[i].distance < dist) dist = _hits[i].distance;
            }
            dist = Mathf.Max(dist, minDist);
            LastTargetDistance = dist;
            return camera.position + camera.forward * dist;
        }

        public static void Reset() { _side = _sideVel = _held = _holdTimer = _chosenSide = _switchTimer = 0f; _smoothedTargetDistance = -1f; CornerBend.Clear(); }
    }
}
