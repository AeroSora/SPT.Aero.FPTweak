using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using System.Reflection;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Publishes the weight PlayerBones.ShiftWeaponRoot blends the weapon root by, and records the last sprint stop
    // it sees. Changes nothing in the game. Weight and NativeWeight are both the native weight, computed from the
    // arguments the way ShiftWeaponRoot's first-person branches take it, every first-person frame, for
    // Patch_WeaponSizeOverride and the shot diagnostic.
    internal static class SprintExitFade
    {
        public static float Weight = 1f;
        public static float NativeWeight = 1f;
        public static int Frame = -1;
        // Time.time of the last normal or tactical sprint stop seen by ShiftWeaponRoot; -1 before any.
        public static float LastStopTime = -1f;
        public static bool LastStopWasTac;

        static bool _prevInSprint, _sprintWasTac;

        static bool TacNow =>
            ViewmodelMod.StanceManager.IsTacSprintActive || ViewmodelMod.StanceManager.IsTacSprintOrResetting
            || ViewmodelMod.StanceManager.IsAnimSizeSmoothing;

        public static void Reset()
        {
            _prevInSprint = false; _sprintWasTac = false;
            Weight = 1f; NativeWeight = 1f; Frame = -1;
        }

        internal class Patch : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
                => AccessTools.Method(typeof(PlayerBones), nameof(PlayerBones.ShiftWeaponRoot));

            [PatchPrefix]
            [HarmonyPriority(Priority.First)]
            private static void Prefix(PlayerBones __instance, EPointOfView pv, float thirdPersonAuthority,
                float positionCacheValue, float leftStanceCurveValue, bool inSprint,
                bool isAnimatedInteraction, bool isLeftHandUsing)
            {
                Player player = Comfort.Common.Singleton<GameWorld>.Instance?.MainPlayer;
                if (player == null || !ReferenceEquals(player.PlayerBones, __instance)) return;
                if (pv != EPointOfView.FirstPerson) return;

                bool leftFull = leftStanceCurveValue >= 1f && !inSprint;
                bool usePosCache = !leftFull && positionCacheValue > 0f;
                bool authorityOnly = isAnimatedInteraction || isLeftHandUsing;
                float native = leftFull ? 1f
                    : usePosCache ? positionCacheValue
                    : authorityOnly ? thirdPersonAuthority
                    : Mathf.Max(leftStanceCurveValue, thirdPersonAuthority);

                if (inSprint) _sprintWasTac |= TacNow;
                bool stopped = _prevInSprint && !inSprint;
                _prevInSprint = inSprint;
                if (stopped)
                {
                    LastStopTime = Time.time;
                    LastStopWasTac = _sprintWasTac;
                    _sprintWasTac = false;
                }

                Weight = NativeWeight = native;
                Frame = Time.frameCount;
            }
        }
    }
}
