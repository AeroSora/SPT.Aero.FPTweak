using System.Reflection;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Forces the body animator's WEAPON_SIZE_MODIFIER to a configured value during normal sprint, so all wide
    // primaries play a uniform-length running animation. Tac sprint (StanceManager), pistols and narrow weapons are
    // left alone. When the run ends the natural cell size is restored once, held until the first-person weapon has
    // stopped following the body-animated weapon root or HOLD_CAP seconds pass. "Following" is the weight
    // PlayerBones.ShiftWeaponRoot blends by in first person, as published by SprintExitFade; it must be below
    // RELEASE_WEIGHT. In the full left-shoulder stance the weight stays 1, so the restore waits for HOLD_CAP.
    // Restoring on the stop frame, while that weight was still about 1, changed the body animator's weapon pose in
    // one frame and showed as a barrel dip.
    public class Patch_WeaponSizeOverride : ModulePatch
    {
        private const float RELEASE_WEIGHT = 0.02f;
        private const float HOLD_CAP       = 1.5f;

        private static bool  _overrideActive       = false;
        private static float _lastNaturalCellSize  = -1f;   // for one-shot exit restore
        private static float _holdTime             = -1f;   // seconds since the normal sprint ended; -1 = not holding
        private static object _holdItem            = null;

        // CalculateCellSize walks the item's slot tree, which is not free per LateUpdate frame, so the result is
        // cached on (item reference, Folded): a weapon swap and fold or unfold are the two mid-raid changes of cell
        // width.
        private static object _cellSizeItem   = null;
        private static bool   _cellSizeFolded = false;
        private static float  _cellSizeCached = 1f;

        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(Player), nameof(Player.LateUpdate));

        [PatchPostfix]
        private static void PatchPostfix(Player __instance)
        {
            if (__instance == null || !__instance.IsYourPlayer) return;
            if (FPTweakPlugin.IsRunningWeapSizeOverrideEnabled?.Value != true)
            {
                // Feature disabled: restore once if an override was active.
                if (_overrideActive && _lastNaturalCellSize > 0f)
                {
                    __instance.BodyAnimatorCommon.SetFloat(
                        PlayerAnimator.WEAPON_SIZE_MODIFIER_PARAM_HASH,
                        _lastNaturalCellSize);
                    _overrideActive = false;
                }
                return;
            }
            // Yield while StanceManager's smooth tac-exit transition drives the parameter (stamina-out handoff).
            // Writing both per frame makes the parameter thrash between two values, and the animator samples
            // whichever is current. That transition lands on this override value, so the override takes over on the
            // frame it finishes.
            if (ViewmodelMod.StanceManager.IsAnimSizeSmoothing) return;

            if (!(__instance.HandsController is Player.FirearmController fc)) return;
            if (fc.Item == null) return;

            // Cell size, cached on (item, Folded); see the field comment.
            bool folded = fc.Item.Folded;
            if (!ReferenceEquals(fc.Item, _cellSizeItem) || folded != _cellSizeFolded)
            {
                _cellSizeItem   = fc.Item;
                _cellSizeFolded = folded;
                _cellSizeCached = fc.Item.CalculateCellSize().X;
            }
            float naturalCellSize = _cellSizeCached;
            _lastNaturalCellSize = naturalCellSize;   // for one-shot exit restore

            bool tacInactive = !ViewmodelMod.StanceManager.IsTacSprintActive
                            && !ViewmodelMod.StanceManager.IsTacSprintOrResetting;

            // Only true 4-wide or wider primaries (rifles, DMRs, snipers) get the uniform override; some weapons that
            // read as 2 wide report a CalculateCellSize().X of 3, so narrower weapons stay as the game plays them.
            int minCellWidth = FPTweakPlugin.RunningOverrideMinCellWidth?.Value ?? 4;

            bool shouldOverride =
                AnimStateReader.IsRunning
                && tacInactive
                && naturalCellSize >= (float)minCellWidth
                && !HeldWeaponState.IsPistol;

            if (shouldOverride)
            {
                float val = FPTweakPlugin.RunningWeapSizeOverride?.Value ?? 4f;
                __instance.BodyAnimatorCommon.SetFloat(
                    PlayerAnimator.WEAPON_SIZE_MODIFIER_PARAM_HASH, val);
                _overrideActive = true;
                _holdTime = -1f;
            }
            else if (_overrideActive && tacInactive && !HeldWeaponState.IsPistol
                     && (_holdTime < 0f || ReferenceEquals(fc.Item, _holdItem)))
            {
                // Normal sprint ended: keep the run value until the first-person weapon no longer follows the body
                // pose, then restore (see the class comment).
                if (_holdTime < 0f) { _holdTime = 0f; _holdItem = fc.Item; }
                else _holdTime += Time.deltaTime;
                // A weight older than this frame means ShiftWeaponRoot did not run in first person; treat it as still
                // following so only the cap can release.
                float weight = SprintExitFade.Frame == Time.frameCount ? SprintExitFade.Weight : 1f;
                if (weight > RELEASE_WEIGHT && _holdTime < HOLD_CAP)
                {
                    __instance.BodyAnimatorCommon.SetFloat(
                        PlayerAnimator.WEAPON_SIZE_MODIFIER_PARAM_HASH,
                        FPTweakPlugin.RunningWeapSizeOverride?.Value ?? 4f);
                    return;
                }
                __instance.BodyAnimatorCommon.SetFloat(
                    PlayerAnimator.WEAPON_SIZE_MODIFIER_PARAM_HASH, naturalCellSize);
                _overrideActive = false;
                if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[WeaponSizeOverride] normal sprint exit: run value {FPTweakPlugin.RunningWeapSizeOverride?.Value ?? 4f:F1} held {_holdTime:F2} s, restored to {naturalCellSize:F0} at body-pose weight {weight:F3}{(_holdTime >= HOLD_CAP ? " (time cap)" : "")}");
                _holdTime = -1f;
            }
            else if (_overrideActive)
            {
                _holdTime = -1f;
                // Exit: restore the natural cell size so the animator returns to its native pose. Done once, so other
                // writers are not fought (StanceManager during tac sprint, the game during a weapon swap).
                __instance.BodyAnimatorCommon.SetFloat(
                    PlayerAnimator.WEAPON_SIZE_MODIFIER_PARAM_HASH,
                    naturalCellSize);
                _overrideActive = false;
            }
        }

        internal static void ReleaseRaidReferences()
        {
            _holdItem = null;
            _cellSizeItem = null;
        }
    }
}
