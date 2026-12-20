using EFT;
using EFT.Animations;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Side-wall sensing for the corner adjust (drives CornerPose). Mirrors the forward probe of EFT's
    // FirearmController.WeaponOverlapping (its OverlapLn cast): a line cast from the hands position along the barrel axis
    // (-WeaponRoot.up) for WeaponLn against EFTHardSettings.WEAPON_OCCLUSION_LAYERS, nearest hit wins, ignoring only
    // the local player's own collider on the Player layer. Two extra casts start from origins shifted
    // along the weapon's right axis, as EFT's left-stance restore does, giving a per-side closeness. Deliberately
    // omitted: OverlapLn's fallback cast from body height to the hands (a weapon already inside geometry, a frontal
    // case the wall stow and the pose layer own), and the restore's WeaponLn + 0.2 length (side casts use WeaponLn,
    // so left, right and centre are comparable).
    internal static class CornerSensor
    {
        // Closeness 0..1 per cast: 0 = clear for the whole weapon length, 1 = blocked at the origin.
        public static float Left { get; private set; }
        public static float Right { get; private set; }
        public static float Centre { get; private set; }
        // Lateral casts straight out to each side (catch walls parallel to the barrel), closeness 0..1.
        public static float LateralLeft { get; private set; }
        public static float LateralRight { get; private set; }
        // Per-side drive for the corner pose: the larger of the barrel-lane and lateral closeness.
        // View padding: casts from the eye fanned out to the padding angle each side of the screen centre.
        public static float PadLeft { get; private set; }
        public static float PadRight { get; private set; }
        // Per-side drive: a weighted sum, not a max. What the barrel would hit counts most, the edge where the
        // view is aimed next, a wall merely beside the gun least. In tight rooms several kinds fire at once
        // (e.g. a wall beside the gun on one side and the corner being aimed around on the other); a max per side
        // made the winner flip frame to frame.
        const float LaneWeight = 1f, PadWeight = 0.7f, LateralWeight = 0.35f;
        public static float SideLeft => Mathf.Clamp01(Left * LaneWeight + PadLeft * PadWeight + LateralLeft * LateralWeight);
        public static float SideRight => Mathf.Clamp01(Right * LaneWeight + PadRight * PadWeight + LateralRight * LateralWeight);
        // EFT's fc.OverlapValue: a raw depth in metres (WeaponLn - hit distance), not normalised.
        public static float EftOverlap { get; private set; }
        // EftOverlap / WeaponLn, the same units as Centre.
        public static float EftOverlapNormalised { get; private set; }
        public static float WeaponLength { get; private set; }
        public static bool Valid { get; private set; }

        static readonly RaycastHit[] _hits = new RaycastHit[16];
        static int _playerLayer = -1;

        public static void Update(Player player, Player.FirearmController fc, ProceduralWeaponAnimation pwa)
        {
            Valid = false;
            if (!FPTweakPlugin.CornerPoseOn) return;
            if (!FPTweakPlugin.CornerSensorEnabled.Value || player == null || fc == null || pwa?.HandsContainer == null) return;
            float ln = fc.WeaponLn;
            Transform weaponRoot = fc.WeaponRoot;
            Transform wra = pwa.HandsContainer.WeaponRootAnim;
            if (ln <= 0f || weaponRoot == null || wra == null || wra.parent == null) return;
            if (_playerLayer < 0) _playerLayer = LayerMask.NameToLayer("Player");

            // Origin exactly as EFT computes it (left stance uses WeaponRootAnim's own space).
            Vector3 hands = pwa.HandsContainer.HandsPosition.Get();
            Vector3 origin = player.MovementContext.LeftStanceEnabled ? wra.TransformPoint(hands) : wra.parent.TransformPoint(hands);
            Vector3 barrel = -weaponRoot.up;
            Vector3 side = weaponRoot.right;
            float offset = FPTweakPlugin.CornerSensorSideOffset.Value;
            int mask = EFTHardSettings.Instance.WEAPON_OCCLUSION_LAYERS;

            Centre = Cast(player, origin, barrel, ln, mask);
            Right = Cast(player, origin + side * offset, barrel, ln, mask);
            Left = Cast(player, origin - side * offset, barrel, ln, mask);
            float reach = FPTweakPlugin.CornerSensorLateralReach.Value;
            LateralRight = Cast(player, origin, side, reach, mask);
            LateralLeft = Cast(player, origin, -side, reach, mask);
            // View padding: from the eye, rays at 1/3, 2/3 and 3/3 of the padding angle each side of the view
            // direction; closeness = 1 - hit distance / padding reach, strongest ray per side.
            PadLeft = PadRight = 0f;
            float padDeg = FPTweakPlugin.CornerPadAngleDeg.Value, padReach = FPTweakPlugin.CornerPadReach.Value;
            Transform cam = Camera.main != null ? Camera.main.transform : null;
            if (cam != null && padDeg > 0f && padReach > 0f)
            {
                for (int k = 1; k <= 3; k++)
                {
                    float a = padDeg * k / 3f;
                    PadRight = Mathf.Max(PadRight, Cast(player, cam.position, Quaternion.AngleAxis(a, cam.up) * cam.forward, padReach, mask));
                    PadLeft = Mathf.Max(PadLeft, Cast(player, cam.position, Quaternion.AngleAxis(-a, cam.up) * cam.forward, padReach, mask));
                }
            }
            EftOverlap = fc.OverlapValue;
            WeaponLength = ln;
            EftOverlapNormalised = Mathf.Clamp01(EftOverlap / ln);
            Valid = true;
        }

        // Closeness along one cast: (ln - nearest hit distance) / ln, or 0 when clear.
        static float Cast(Player player, Vector3 start, Vector3 dir, float ln, int mask)
        {
            int n = Physics.RaycastNonAlloc(new Ray(start, dir), _hits, ln, mask);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = _hits[i];
                var go = h.collider != null ? h.collider.gameObject : null;
                if (go == null) continue;
                if (go.layer == _playerLayer && go == player.gameObject) continue;   // own collider, skipped as the game does
                if (h.distance < best) best = h.distance;
            }
            return best == float.MaxValue ? 0f : Mathf.Clamp01((ln - best) / ln);
        }
    }
}
