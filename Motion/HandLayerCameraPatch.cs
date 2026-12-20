using EFT;
using EFT.Animations;
using HarmonyLib;
using SPT.Reflection.Patching;
using System.Reflection;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // The aggregator. Postfix on PWA.CalculateCameraPosition that adds FPTweak's per-controller position and rotation
    // contributions to WeaponRootAnim, inside the accumulation block below, once per render frame.
    internal class HandLayerCameraPatch : ModulePatch
    {
        // Render frame of the last write; CalculateCameraPosition can run several times per frame.
        static int _lastWriteFrame = -1;

        protected override MethodBase GetTargetMethod()
        {
            return typeof(ProceduralWeaponAnimation).GetMethod("CalculateCameraPosition", BindingFlags.Instance | BindingFlags.Public);
        }

        static int _cornerFrame = -1;

        // Diagnostic: fixed offset on WeaponRootAnim in camera axes (pitch yaw roll about camera right/up/forward,
        // then x y z along them), for checking whether this layer reaches the screen in a given state.
        static void ApplyDiagHandLayerOffset(Transform weaponRootAnim, Transform cam)
        {
            Vector3 r = DeveloperHooks.HandLayerRotation, p = DeveloperHooks.HandLayerPosition;
            if (weaponRootAnim == null || cam == null || (r == Vector3.zero && p == Vector3.zero)) return;
            Quaternion q = Quaternion.AngleAxis(r.z, cam.forward) * Quaternion.AngleAxis(r.y, cam.up) * Quaternion.AngleAxis(r.x, cam.right);
            weaponRootAnim.SetPositionAndRotation(weaponRootAnim.position + cam.right * p.x + cam.up * p.y + cam.forward * p.z,
                q * weaponRootAnim.rotation);
        }

        [PatchPostfix]
        private static void PatchPostfix(ProceduralWeaponAnimation __instance)
        {
            if (__instance == null) return;

            if (!LocalFirearm.TryGet(__instance, out var fc, out var player)) return;

            // Shared transition weights: once per frame, after the game's UpdateAimWeight for this frame.
            SharedTransitionWeights.Update(player, __instance, fc);

            // The only place that refreshes the mounted state.
            HeldWeaponState.IsUsingMounted = __instance.IsMountedState;

            // No layers during blindfire or on a mounted weapon.
            if (AnimStateReader.IsBlindfire || HeldWeaponState.IsUsingMounted)
            {
                CornerBend.Clear();
                return;
            }

            // Corner adjust: side-wall sensing, then the smoothed pose target, once per rendered frame
            // (this method can fire several times per frame; smoothing must advance only once).
            if (Time.frameCount != _cornerFrame)
            {
                _cornerFrame = Time.frameCount;
                CornerSensor.Update(player, fc, __instance);
                CornerPose.Update(Time.deltaTime);
            }

            var weaponRootAnim = __instance.HandsContainer.WeaponRootAnim;

            // Idempotency: PWA.CalculateCameraPosition may fire multiple times per render frame. The frame-counter
            // guard makes the contributions accumulate exactly once per render frame, so their total magnitude does
            // not scale with EFT's internal call frequency.
            int frame = Time.frameCount;
            bool shouldWrite = frame != _lastWriteFrame;

            if (shouldWrite)
            {
                _lastWriteFrame = frame;
                Camera main = Camera.main;
                Transform mainCam = main != null ? main.transform : null;

                Vector3 totalPosition = Vector3.zero;
                Quaternion totalRotation = Quaternion.identity;
                if (FPTweakPlugin.LookSwayOn)
                {
                    LookSway.GetWeaponSway(out Vector3 weaponSwayPos, out Quaternion weaponSwayRot);
                    totalPosition += weaponSwayPos;
                    totalRotation *= weaponSwayRot;
                }

                // Directional sway.
                Vector3 dirSwayPos;
                Quaternion dirSwayRot;
                // Movement lean rides LookSway's pivot (shoulders, arms and weapon together) when it carries it.
                bool carried = LookSway.CarriesMovement(player, mainCam);
                DirectionalSway.Get(out dirSwayPos, out dirSwayRot, includeRotation: !carried);
                totalPosition += dirSwayPos;
                totalRotation *= dirSwayRot;
                HandLayerStages.DirectionalSway = dirSwayPos;

                // Parallax, horizontal part (FPTweak's own, Parallax.cs); the vertical part is applied after the write.
                if (FPTweakPlugin.ParallaxOn)
                {
                    Vector3 parallaxPos;
                    Quaternion parallaxRot;
                    Parallax.Get(player, out parallaxPos, out parallaxRot);
                    totalPosition += parallaxPos;
                    totalRotation *= parallaxRot;
                    HandLayerStages.Parallax = parallaxPos;
                }
                else
                {
                    HandLayerStages.Parallax = Vector3.zero;
                }

                // Extra weapon rotation on lean: additive cant, pitch and yaw on Q/E body lean. Rides the same
                // conjugation as the other rotation contributions below, so it stays in the un-tilted frame during
                // active aim.
                if (FPTweakPlugin.LeanWeaponTurnOn)
                    totalRotation *= LeanRotationController.GetLeanRotation();

                // Perlin noise rotation overlay (weapon-side). Applied last so it layers on top of all other
                // rotations as a subtle wander.
                totalRotation *= WeaponNoiseController.GetNoiseRotation(player);

                if (FPTweakPlugin.IsActiveAimCrossAxisFix.Value)
                {
                    // The full active-aim Euler rotation tilts WeaponRootAnim's local X and Z axes, so the X (pitch)
                    // and Z (roll) sway contributions would rotate around tilted axes and produce diagonal motion;
                    // the rotations are conjugated by the active-aim rotation to cancel this. Position offsets need
                    // no correction: WeaponRootAnim.localPosition adds in the parent (Weapon_root) frame, which
                    // active aim does not affect. Only the rotation needs conjugation.
                    Quaternion R_aa = GetActiveAimRotation();
                    if (R_aa != Quaternion.identity)
                    {
                        totalRotation = Quaternion.Inverse(R_aa) * totalRotation * R_aa;
                    }
                }

                Vector3 trAnimPos = weaponRootAnim.localPosition; Quaternion trAnimRot = weaponRootAnim.localRotation;
                weaponRootAnim.localPosition += totalPosition;
                weaponRootAnim.localRotation *= totalRotation;
                // Vertical parallax in camera axes, outside the active-aim conjugation (Parallax.ApplyVertical).
                if (FPTweakPlugin.ParallaxOn)
                    Parallax.ApplyVertical(weaponRootAnim, mainCam);
                // Look sway: the weapon turns with the lagging upper body about its pivot (the shoulders follow in the
                // IkProcess prefix, Patch_LookSwayShoulders).
                LookSway.ApplyToWeapon(player, weaponRootAnim, mainCam);
                ShoulderPivotBob.Apply(weaponRootAnim, player.PlayerBones?.Fireport?.Original, mainCam);
                Vector3 trLayerPos = weaponRootAnim.localPosition; Quaternion trLayerRot = weaponRootAnim.localRotation;
                SprintOffset.Apply(weaponRootAnim, mainCam, fc, player);
                Vector3 trOffsetPos = weaponRootAnim.localPosition; Quaternion trOffsetRot = weaponRootAnim.localRotation;
                Patch_SprintBodyCoupling.SampleAtCamera(player);
                ApplyDiagHandLayerOffset(weaponRootAnim, mainCam);
                CornerBend.CapturePre(player, __instance);
                CornerPose.Apply(weaponRootAnim, mainCam);
                CornerBend.Prepare(player, fc, __instance, Time.deltaTime);
                HandLayerStages.Frame = frame;
                HandLayerStages.GamePosition = trAnimPos; HandLayerStages.GameRotation = trAnimRot;
                HandLayerStages.LayersPosition = trLayerPos; HandLayerStages.LayersRotation = trLayerRot;
                HandLayerStages.OffsetPosition = trOffsetPos; HandLayerStages.OffsetRotation = trOffsetRot;
                HandLayerStages.FinalPosition = weaponRootAnim.localPosition; HandLayerStages.FinalRotation = weaponRootAnim.localRotation;
                HandLayerStages.Total = totalPosition;
            }
        }

        // The active-aim rotation tilting the weapon frame this frame: the active-aim layer's current spring value
        // (pitch, yaw, roll; the pistol or rifle pose, whichever the layer is driving), not its configured target.
        // The conjugation must undo exactly the tilt that is on screen: using the full target from the frame the key
        // went down would re-express the hand-layer rotations (walk bob, sway) through a tilt the pose has not
        // reached yet, so the weapon would jump while walking before the pose moved. Identity when the layer is at
        // rest.
        private static Quaternion GetActiveAimRotation()
        {
            Vector3 tilt = ViewmodelMod.Patches.SpringGetPatch.CurrentBracedRotation;
            if (Mathf.Abs(tilt.x) < 0.01f && Mathf.Abs(tilt.y) < 0.01f && Mathf.Abs(tilt.z) < 0.01f)
                return Quaternion.identity;
            return Quaternion.Euler(tilt.x, tilt.y, tilt.z);
        }
    }
}
