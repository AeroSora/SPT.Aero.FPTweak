using EFT;
using EFT.Animations;
using HarmonyLib;
using SPT.Reflection.Patching;
using System.Reflection;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Prefix on ProceduralWeaponAnimation.SetHeadRotation(Vector3 headRot): adds the weapon deadzone yaw offset to
    // the head rotation, then scales the head yaw by "Head yaw scale with deadzone". Each frame Player.Look calls
    // SetHeadRotation(HeadRotation); this prefix applies the deadzone and the yaw scale, writes player.HeadRotation
    // and the _headRotationVec field, and returns false to suppress the original. It also adds a read-only
    // contribution from the Camera_animated bone's delta from rest, scaled by (effectiveMulti - 1); the bone itself
    // is never changed. It is skipped when the player is null or not local, is Stationary, or when none of
    // the parts (deadzone, headbob, vanilla bob, settle impulse, jump pitch, ADS tilt) has anything to add.
    public class HeadRotationPatch : ModulePatch
    {
        // One-shot head pitch impulse fired by SpringGetPatch when the settle timer reaches the configured fraction.
        // It decays exponentially each frame at a rate of about 3 / recoverySecs, which gives 95% decay at
        // recoverySecs. SpringGetPatch writes it; this prefix reads and decays it below.
        public static Vector3 BracedSettleImpulse = Vector3.zero;

        // FieldRefAccess, because this prefix runs every frame and a FieldInfo GetValue/SetValue pair would box a
        // Vector3 per frame on the write side.
        static AccessTools.FieldRef<ProceduralWeaponAnimation, Vector3> _headRotationVecRef;

        protected override MethodBase GetTargetMethod()
        {
            _headRotationVecRef = AccessTools.FieldRefAccess<ProceduralWeaponAnimation, Vector3>("_headRotationVec");
            return typeof(ProceduralWeaponAnimation).GetMethod("SetHeadRotation", BindingFlags.Instance | BindingFlags.Public);
        }

        [PatchPrefix]
        private static bool Prefix(ProceduralWeaponAnimation __instance, Vector3 headRot)
        {
            bool deadzoneOn = FPTweakPlugin.ViewDelayOn;
            bool headbobOn  = FPTweakPlugin.IsHeadbob.Value;
            float vanillaMulti = GetEffectiveVanillaBobMulti();
            bool vanillaBobOn = !Mathf.Approximately(vanillaMulti, 1f);
            bool impulseOn = BracedSettleImpulse.sqrMagnitude > 1e-6f;
            float jumpPitch = JumpFeel.Pitch;
            bool jumpOn = Mathf.Abs(jumpPitch) > 0.001f;
            bool tiltOn = Mathf.Abs(AdsHeadTilt.CurrentRoll) > 0.001f;
            if (!deadzoneOn && !headbobOn && !vanillaBobOn && !impulseOn && !jumpOn && !tiltOn) return true;
            if (__instance == null) return true;

            if (!LocalFirearm.TryGet(__instance, out var fc, out var player))
            {
                if (fc != null) return true;
                // No firearm in hands (knife, grenade, empty hands): only the jump pitch applies, on the local
                // player's PWA. The original only stores headRot into _headRotationVec.
                if (!jumpOn) return true;
                Player main = Comfort.Common.Singleton<GameWorld>.Instance?.MainPlayer;
                if (main == null || !ReferenceEquals(__instance, main.ProceduralWeaponAnimation)) return true;
                Vector3 pitched = main.HeadRotation;
                pitched.x += jumpPitch;
                main.HeadRotation = pitched;
                _headRotationVecRef(__instance) = pitched;
                return false;
            }

            if (player.MovementContext.CurrentState.Name == EPlayerState.Stationary) return true;

            Vector3 adjustedHeadRot = headRot;

            if (deadzoneOn)
            {
                adjustedHeadRot = WeaponDeadzone.Apply(adjustedHeadRot);
                // "Head yaw scale with deadzone" (default 1.5) scales the whole head yaw, the game's own plus the
                // deadzone offset.
                adjustedHeadRot.y *= FPTweakPlugin.DeadzoneHeadYawScale.Value;
            }

            if (headbobOn)
            {
                // Headbob contributions are Euler degrees added to all 3 axes (X=pitch, Y=yaw, Z=roll).
                // Applied AFTER deadzone's Y boost so headbob magnitudes match config values directly.
                adjustedHeadRot += HeadbobController.GetHeadbobRotContribution();
            }

            // ADS head tilt: roll toward the stock, after the deadzone yaw scale so it is not scaled.
            adjustedHeadRot.z += AdsHeadTilt.CurrentRoll;

            // Vanilla bob additive: read Camera_animated's delta from rest and add a scaled copy to HeadRotation. The
            // bone is never written; vanilla EFT keeps driving it unchanged. A multiplier of 1 adds nothing, 3 adds
            // 2x the vanilla delta (3x total perceived bob), 0 subtracts the vanilla delta (bob cancelled) and 5 adds
            // 4x (5x total).
            if (vanillaBobOn)
            {
                ApplyVanillaBobAdditive(ref adjustedHeadRot, vanillaMulti);
            }

            // One-shot Active Aim settle impulse. The decay rate is 3 / recoverySecs, so recoverySecs gives about 95%
            // decay, independent of frame rate through the exponential decay.
            if (impulseOn)
            {
                adjustedHeadRot += BracedSettleImpulse;
                float recoverySecs = ViewmodelMod.Plugin._ActiveAimSettleDipRecovery?.Value ?? 0.6f;
                float rate = 3f / Mathf.Max(0.05f, recoverySecs);
                BracedSettleImpulse = Vector3.Lerp(BracedSettleImpulse, Vector3.zero,
                    1f - Mathf.Exp(-rate * Time.deltaTime));
                if (BracedSettleImpulse.sqrMagnitude < 1e-5f) BracedSettleImpulse = Vector3.zero;
            }

            // Jump and landing pitch (JumpFeel), positive = down.
            if (jumpOn) adjustedHeadRot.x += jumpPitch;

            player.HeadRotation = adjustedHeadRot;
            _headRotationVecRef(__instance) = adjustedHeadRot;

            return false; // suppress the original; the modified value is already written via the field
        }

        // Returns 1.0 while the switch is off. Otherwise picks the effective multiplier in priority order: the tuner's live override (slider open and same weapon,
        // for real-time comparison), then the file override (Aero.FPTweak.Overrides.txt) for this weapon ID, then the
        // master slider. Returns 1.0 when no rest is captured yet (no-op).
        static float GetEffectiveVanillaBobMulti()
        {
            if (!FPTweakPlugin.IsWeaponCameraBob.Value) return 1f;
            if (!Patch_VanillaHeadbobScale.HasRest) return 1f;
            string id = Patch_VanillaHeadbobScale.DiagCurrentWeaponId;
            if (VanillaBobTuner.TryGetLiveOverride(id, out float live))
                return live;
            float multi = FPTweakPlugin.VanillaHeadbobIntensity.Value;
            if (id.Length > 0 && VanillaBobOverrideLoader.TryGetIntensity(id, out float over))
                multi = over;
            return multi;
        }

        // Computes the Camera_animated delta from rest as Euler degrees, scales it by (multi - 1) and adds it to
        // adjustedHeadRot. The bone is never changed.
        static void ApplyVanillaBobAdditive(ref Vector3 adjustedHeadRot, float multi)
        {
            var bone = Patch_VanillaHeadbobScale.CurrentBone;
            if (bone == null) return;

            float addScale = multi - 1f;   // multi=1 already filtered upstream; this is non-zero

            // Delta in bone-local frame. Near rest this is close to identity, so .eulerAngles
            // is stable (gimbal lock is at delta-pitch ±90°, well beyond normal anim peaks).
            Quaternion delta = bone.localRotation * Quaternion.Inverse(Patch_VanillaHeadbobScale.RestRot);
            Vector3 deltaEuler = delta.eulerAngles;
            // Wrap to [-180, 180] so the scaled additive uses signed degrees.
            if (deltaEuler.x > 180f) deltaEuler.x -= 360f;
            if (deltaEuler.y > 180f) deltaEuler.y -= 360f;
            if (deltaEuler.z > 180f) deltaEuler.z -= 360f;

            // Direct Euler-to-Euler add. Bone-local axes may not exactly match HeadRotation's camera-frame
            // convention; the mapping assumes the rig axes line up.
            adjustedHeadRot += deltaEuler * addScale;
        }
    }
}
