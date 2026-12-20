using System;
using System.Reflection;
using EFT;
using EFT.Animations;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // While the corner pose pushes the weapon aside, each fired shot is returned onto the line it would have had
    // without the corner pose (recoil, sway and bob kept), converging at the smoothed screen-centre distance, without
    // moving the weapon. The shot origin is EFT's (muzzle obstruction unchanged) and the rotation is applied to the
    // already-dispersed direction, so spread is preserved. It is applied once per shot at the earliest InitiateShot
    // in the call chain: Fika's FikaClientFirearmController.InitiateShot override (which builds the replicated
    // ShotInfoPacket before calling base) when Fika is installed, otherwise the base FirearmController.InitiateShot.
    // A bend is only used if it was prepared this frame or the previous one, for the same controller, with the
    // setting on.
    internal static class CornerBend
    {
        static Quaternion _bend = Quaternion.identity;
        static Player.FirearmController _bendController;
        static int _bendFrame = -10;
        [ThreadStatic] static bool _appliedThisCall;

        static Vector3 _preMuzzle, _preDir;
        static int _preFrame = -10;

        // Records the shot line before the corner pose moves the weapon (recoil, sway and bob included).
        public static void CapturePre(Player player, ProceduralWeaponAnimation pwa)
        {
            Transform fireport = player?.PlayerBones?.Fireport?.Original;
            if (fireport == null || pwa == null) return;
            _preMuzzle = fireport.position;
            _preDir = fireport.TransformDirection(pwa.ShotDirection).normalized;
            _preFrame = Time.frameCount;
        }

        // Once per frame, after the corner pose: the rotation that returns the shot onto the line it had before the
        // pose (aimed at that line's point at the smoothed screen-centre distance), so only the avoidance
        // displacement is cancelled and recoil/sway are untouched.
        public static void Prepare(Player player, Player.FirearmController fc, ProceduralWeaponAnimation pwa, float dt)
        {
            Clear();
            Transform cam = Camera.main != null ? Camera.main.transform : null;
            Transform fireport = player?.PlayerBones?.Fireport?.Original;
            float a = Mathf.Abs(CornerPose.Side);
            // Never while aiming: a bullet leaving off the sight line would not match the reticle.
            if (MotionReader.IsAiming) return;
            if (!FPTweakPlugin.CornerBendEnabled.Value || cam == null || fireport == null || pwa == null || fc == null || a < 1e-3f) return;
            if (_preFrame != Time.frameCount) return;
            float dist = Vector3.Distance(CornerPose.SmoothedScreenCentreTarget(cam, player, dt), cam.position);
            Vector3 target = _preMuzzle + _preDir * dist;
            Vector3 current = fireport.TransformDirection(pwa.ShotDirection).normalized;
            Vector3 desired = (target - fireport.position).normalized;
            _bend = Quaternion.FromToRotation(current, desired);   // full undo: the pose's own displacement only
            _bendController = fc;
            _bendFrame = Time.frameCount;
            CornerPose.LastBendDeg = Quaternion.Angle(Quaternion.identity, _bend);
        }

        // Drops any prepared bend (suppression, lifecycle reset, ineligible frame).
        public static void Clear()
        {
            _bend = Quaternion.identity;
            _bendController = null;
            _bendFrame = -10;
            CornerPose.LastBendDeg = 0f;
        }

        static void Bend(Player.FirearmController instance, ref Vector3 shotDirection)
        {
            if (_appliedThisCall) return;   // already bent by the outer (Fika) override this shot
            _appliedThisCall = true;
            if (!FPTweakPlugin.CornerBendEnabled.Value || _bend == Quaternion.identity) return;
            if (!ReferenceEquals(instance, _bendController) || Time.frameCount - _bendFrame > 1) return;
            shotDirection = (_bend * shotDirection).normalized;
        }

        // Fika's override: bends before ShotInfoPacket is built, so replicated and local shots agree.
        public class FikaInitiateShotPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
                var t = AccessTools.TypeByName("Fika.Core.Main.ClientClasses.HandsControllers.FikaClientFirearmController");
                return t == null ? null : AccessTools.DeclaredMethod(t, "InitiateShot");
            }

            [PatchPrefix]
            [HarmonyPriority(Priority.First)]
            private static void PatchPrefix(Player.FirearmController __instance, ref Vector3 shotDirection) => Bend(__instance, ref shotDirection);

            // Finalizer runs even when InitiateShot throws, so the per-shot flag can never stay set.
            [PatchFinalizer]
            private static void PatchFinalizer() => _appliedThisCall = false;
        }

        // Base method: bends when no Fika override ran first this shot.
        public class InitiateShotPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
                => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.InitiateShot));

            [PatchPrefix]
            [HarmonyPriority(Priority.First)]
            private static void PatchPrefix(Player.FirearmController __instance, ref Vector3 shotDirection, out bool __state)
            {
                __state = !_appliedThisCall;   // this call is the outermost: it owns the flag
                Bend(__instance, ref shotDirection);
            }

            [PatchFinalizer]
            private static void PatchFinalizer(bool __state) { if (__state) _appliedThisCall = false; }
        }
    }
}
