using System.Reflection;
using EFT;
using EFT.Animations;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Two stow upgrades on TurnAwayEffector.Process, for the local player's effector only and not while prone. Quick
    // stow: the game stows (Blend to 1) only after OverlapValue has ramped past 1, late when the face is already at an
    // obstacle. When the gun touches geometry and the camera is within the configured radius of solid geometry, the
    // overlap is forced past the thresholds so the stow engages at once. Custom stow: WallStow supplies the pose. The
    // game's pull-back is rebuilt from the real depth and fades out by the stow's share, so the weapon is not released
    // before the stow takes it; with a layer that supplies the wall pose, the game's pose is scaled by 1 - Blend.
    public class Patch_TurnAwayStow : ModulePatch
    {
        // The local player's objects, read from StanceState.
        internal static Player LocalPlayer => StanceState.LocalPlayer;
        internal static TurnAwayEffector LocalTurnAway => StanceState.LocalWeaponAnimation?.TurnAway;
        internal static Transform LocalCameraTransform => StanceState.LocalWeaponAnimation?.HandsContainer?.CameraTransform;

        static string _lastBlockReason;

        // The unforced overlap depth, kept by the prefix, and the game's overlap value followed from it.
        static float _realDepth, _followed;

        // Reason the stow is suppressed this frame, or null when allowed. Sprint reads the live player flag because
        // the cached MotionReader.IsSprinting lags it by a frame and let one clear frame re-arm the stow. Airborne
        // reads the movement state because raw IsGrounded flips every few frames while idle on a ledge.
        static string StowBlockReason(Player player)
        {
            if (player == null) return null;
            if (player.IsSprintEnabled) return "sprint";
            if (ViewmodelMod.StanceManager.IsTacSprintActive) return "tac sprint";
            var fc = player.HandsController as Player.FirearmController;
            if (fc != null && SprintOffset.IsHandsBusy(fc))
                return "hands busy (" + fc.CurrentOperation?.GetType().Name + ")";
            var mc = player.MovementContext;
            if (mc != null)
            {
                if (mc.CurrentState is JumpPlayerState || mc.CurrentState is JumpLandingState || mc.CurrentState is VaultingFallDownState) return "airborne";
                if (mc.PlayerAnimatorGetIsVaulting() || mc.CurrentState is VaultState || mc.CurrentState is ClimbState || JumpFeel.MovementClimbAssisting())
                    return "vault/climb";
            }
            return null;
        }

        // Active-aim right elbow offset, applied to the local player only: half of the tac sprint elbow Y default.
        // Observed players take their pose from the streamed stance offset alone.
        static readonly Vector3 AIM_ELBOW = new Vector3(0f, -0.15f, 0f);

        // Diagnostic: true while the face is at a wall but the weapon reports no overlap.
        static bool _faceNoOverlap;

        // Latched once a stow is forced against a wall; keeps forcing while the face stays near even if the short
        // weapon stops overlapping.
        static bool _heldAtWall;

        static void ReleaseHeldAtWall(string reason)
        {
            if (!_heldAtWall) return;
            _heldAtWall = false;
            if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[StowDiag] released | frame={0} reason={1}", Time.frameCount, reason));
        }

        static void LogFaceNoOverlap(bool entering, float depth)
        {
            if (!DeveloperHooks.RoutineLog) return;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            if (!entering)
            {
                PluginLog.Logger?.LogInfo(string.Format(ci, "[StowDiag] cleared | frame={0}", Time.frameCount));
                return;
            }
            string weaponLn = "n/a", inGeo = "none", hit = "none", dist = "none";
            var fc = LocalPlayer != null ? LocalPlayer.HandsController as Player.FirearmController : null;
            if (fc != null)
            {
                weaponLn = fc.WeaponLn.ToString("F3", ci);
                Transform fp = LocalPlayer.PlayerBones?.Fireport?.Original;
                if (fp != null && LocalCameraTransform != null)
                {
                    Vector3 muzzle = fp.position;
                    Vector3 cam = LocalCameraTransform.position;
                    inGeo = Physics.CheckSphere(muzzle, 0.02f, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore).ToString();
                    hit = Physics.Linecast(cam, muzzle, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore).ToString();
                    dist = Vector3.Distance(cam, muzzle).ToString("F3", ci);
                }
            }
            PluginLog.Logger?.LogInfo(string.Format(ci,
                "[StowDiag] face at wall, no weapon overlap | frame={0} depth={1:F4} weaponLn={2} muzzleInGeometry={3} camToMuzzleHit={4} camToMuzzle_m={5}",
                Time.frameCount, depth, weaponLn, inGeo, hit, dist));
        }

        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(TurnAwayEffector), nameof(TurnAwayEffector.Process));

        [PatchPrefix]
        private static void PatchPrefix(TurnAwayEffector __instance, ref float __state)
        {
            __state = float.NaN;
            if (!ReferenceEquals(__instance, LocalTurnAway)) return;
            _realDepth = __instance.OverlapDepth;
            WallPullBack.Apply(__instance, FPTweakPlugin.IsWallPullBack?.Value == true, FPTweakPlugin.WallPullBackPoseRate?.Value ?? 9f, FPTweakPlugin.WallPullBackInRate?.Value ?? 14f, FPTweakPlugin.WallPullBackOutRate?.Value ?? 8f);
            if (__instance._isInProne) { ReleaseHeldAtWall("prone"); return; }

            string reason = StowBlockReason(LocalPlayer);
            if (reason != _lastBlockReason)
            {
                _lastBlockReason = reason;
                if (DeveloperHooks.RoutineLog)
                {
                    string diag = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        " | frame={0} state={1} cachedSprint={2} liveSprint={3}",
                        Time.frameCount,
                        LocalPlayer?.MovementContext?.CurrentState?.GetType().Name ?? "none",
                        MotionReader.IsSprinting,
                        LocalPlayer != null ? LocalPlayer.IsSprintEnabled.ToString() : "none");
                    PluginLog.Logger?.LogInfo((reason != null ? "[StowGate] stow blocked: " + reason : "[StowGate] stow allowed") + diag);
                }
            }
            if (reason != null)
            {
                ReleaseHeldAtWall(reason);
                float thr = __instance.OverlapsWithPlayer ? __instance._playerOverlapThreshold : __instance._turnAwayThreshold;
                if (thr > 0f && __instance.OverlapDepth > thr * 0.99f)
                {
                    __state = __instance.OverlapDepth;
                    __instance.OverlapDepth = thr * 0.99f;
                }
                if (__instance.OverlapValue > 1f) __instance.OverlapValue = 1f;
                return;
            }

            // Quick stow, in the prefix so the input (OverlapDepth) is forced rather than the output: setting
            // OverlapValue after Process lets the next frame's body lerp pull it back below 1 before the Blend target
            // check (OverlapValue > 1), so Blend never engages. Forcing OverlapDepth above both thresholds makes the
            // body's own lerp carry OverlapValue past 1 and hold it there.
            if (FPTweakPlugin.IsWallStow?.Value == true
                && LocalCameraTransform != null)
            {
                float radius = FPTweakPlugin.QuickStowFaceDistance?.Value ?? 0.4f;
                bool faceNear = Physics.CheckSphere(LocalCameraTransform.position, radius,
                        LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore);
                bool noOverlap = faceNear && __instance.OverlapDepth <= 0.0001f;
                if (noOverlap != _faceNoOverlap)
                {
                    _faceNoOverlap = noOverlap;
                    LogFaceNoOverlap(noOverlap, __instance.OverlapDepth);
                }
                bool overlapping = __instance.OverlapDepth > 0.0001f;
                if (!faceNear) ReleaseHeldAtWall("faceNear false");
                if (faceNear && (overlapping || _heldAtWall))
                {
                    if (!_heldAtWall && overlapping)
                    {
                        _heldAtWall = true;
                        if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "[StowDiag] hold at wall | frame={0} depth={1:F4}", Time.frameCount, __instance.OverlapDepth));
                    }
                    float forcedDepth = Mathf.Max(__instance._turnAwayThreshold,
                                                  __instance._playerOverlapThreshold) * 1.5f;
                    if (__instance.OverlapDepth < forcedDepth) __instance.OverlapDepth = forcedDepth;
                    // Jump-start the smoothed value too so the very first forced frame already passes the > 1 blend
                    // gate (the lerp keeps it there after).
                    if (__instance.OverlapValue < 1.01f) __instance.OverlapValue = 1.01f;
                }
            }
            else
            {
                _heldAtWall = false;
            }
        }

        // Tac-sprint right-elbow blend weight (0..1); smooths the IK offset in and out so the elbow does not snap
        // when tac sprint starts or ends.
        static float _tacElbowBlend;

        [PatchPostfix]
        private static void PatchPostfix(TurnAwayEffector __instance, float deltaTime, float __state)
        {
            if (!ReferenceEquals(__instance, LocalTurnAway)) return;
            if (!float.IsNaN(__state)) __instance.OverlapDepth = __state;

            // Right-elbow IK during tac sprint and active aim. _rElbowShift is zeroed at the top of every Process
            // call, so writing it here holds for the frame; the player's bend goal reads it, as it does the custom
            // stow's left elbow. Runs before the prone gate (tac sprint cannot happen prone, the blend just decays).
            // Active aim blends toward the fixed half-value elbow.
            bool tacElbowActive = FPTweakPlugin.IsTacSprintRightElbowEnabled?.Value == true
                && ViewmodelMod.StanceManager.IsTacSprintActive;
            bool aimElbowActive = !tacElbowActive && ViewmodelMod.Patches.SpringGetPatch.IsBraced;
            _tacElbowBlend = Mathf.Lerp(_tacElbowBlend, (tacElbowActive || aimElbowActive) ? 1f : 0f,
                1f - Mathf.Exp(-8f * Mathf.Max(deltaTime, 0f)));
            if (_tacElbowBlend > 0.001f)
            {
                Vector3 elbowTarget = tacElbowActive
                    ? new Vector3(
                        FPTweakPlugin.TacSprintRightElbowX?.Value ?? 0f,
                        FPTweakPlugin.TacSprintRightElbowY?.Value ?? 0f,
                        FPTweakPlugin.TacSprintRightElbowZ?.Value ?? 0f)
                    : AIM_ELBOW;
                __instance._rElbowShift = Vector3.Lerp(__instance._rElbowShift, elbowTarget, _tacElbowBlend);
            }

            // WallStow owns the wall response while it is active: the game's progressive drawback
            // pose is scaled by the stow Blend instead of hard-gated, so full stow (Blend 1) is untouched and the
            // Blend decay fades the game's pose out in lockstep, leaving the wall pose underneath.
            bool suppliesWall = ViewmodelMod.WeaponPoseLayer.Current.SuppliesWallPose;
            // The game runs several steps in a slow frame and writes the depth once; a forced depth left here would be
            // read as the real one by the next step.
            if (!suppliesWall) __instance.OverlapDepth = _realDepth;
            if (suppliesWall && ViewmodelMod.WallStow.IsActive && __instance._blend < 0.999f)
            {
                __instance._position *= __instance._blend;
                __instance._rotation *= __instance._blend;
            }

            bool useStow = FPTweakPlugin.IsWallStow?.Value == true && ViewmodelMod.WallStow.StowCurvesOk;
            float threshold = __instance.OverlapsWithPlayer ? __instance._playerOverlapThreshold : __instance._turnAwayThreshold;
            _followed = StowHandover.Follow(_followed, _realDepth, threshold, __instance._inSmoothTime, __instance._outSmoothTime,
                deltaTime, __instance._isInMountState);

            if (__instance._isInProne) return;

            // The game's pull-back, rebuilt from the unforced depth and faded by the stow's share (blend weight 0).
            // Without real contact it is zero: the forced overlap can keep the game's own stow pose on until then.
            if (!suppliesWall && useStow)
            {
                Vector3 pos = Vector3.zero, rot = Vector3.zero;
                foreach (var a in __instance._currentShift.Pos) a.Process(ref pos, _followed, __instance._pov, 0f);
                pos.y = Mathf.Clamp(pos.y * __instance._fovScale, 0f, __instance._maxZShift - __instance.OriginZShift);
                foreach (var a in __instance._currentShift.Rot) a.Process(ref rot, _followed, __instance._pov, 0f);
                float keep = _followed > 0.001f ? 1f - ViewmodelMod.WallStow.StowShare : 0f;
                __instance._position = pos * keep;
                __instance._rotation = rot * keep;
            }

            // Custom stow pose. Mirrors the body's own active gate (OverlapValue > 0.001): Blend is not reset when
            // overlap ends (the body early-outs and zeroes the pose vectors), so keying on Blend alone would re-apply
            // the pose with no collision. The stow pose itself is played by WallStow; here the
            // game's stow component is removed (its pose scaled by 1 - Blend, keeping any drawback), so the game's
            // stow decision only triggers it.
            float blend = __instance._blend;
            if (useStow
                && __instance.OverlapValue > 0.001f
                && blend > 0.0001f)
            {
                if (suppliesWall) { __instance._rotation *= 1f - blend; __instance._position *= 1f - blend; }

                // Left elbow IK bend goal, eased by the stow weight. LElbowShift is added to the elbow bend-goal
                // position as a player-frame offset (x right, y up, z forward).
                Vector3 lElbow = new Vector3(
                    FPTweakPlugin.StowLeftElbowX?.Value ?? -0.15f,
                    FPTweakPlugin.StowLeftElbowY?.Value ?? -0.15f,
                    FPTweakPlugin.StowLeftElbowZ?.Value ?? 0f);
                // Right-side stow: the left arm reaches across, so its elbow sits lower.
                if (ViewmodelMod.WallStow.StowRight) lElbow.y -= FPTweakPlugin.StowRightLeftElbowDown?.Value ?? 0.2f;
                __instance._lElbowShift = Vector3.Lerp(__instance._lElbowShift, lElbow, ViewmodelMod.WallStow.StowWeight);
            }
        }
    }
}
