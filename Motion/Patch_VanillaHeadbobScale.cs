using EFT;
using EFT.Animations;
using HarmonyLib;
using SPT.Reflection.Patching;
using System.Reflection;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Read-only snapshot source for the vanilla bob amplification: a postfix on
    // ProceduralWeaponAnimation.CalculateCameraPosition that captures the rest rotation of CameraAnimatedFP for the
    // equipped weapon and caches the weapon's template id. It never modifies the bone. The per-weapon intensity
    // override comes from Aero.FPTweak.Overrides.txt next to the DLL, loaded by VanillaBobOverrideLoader; consumers
    // read DiagOverrideIntensity or call VanillaBobOverrideLoader.TryGetIntensity.
    internal class Patch_VanillaHeadbobScale : ModulePatch
    {
        // Per-weapon rest pose snapshot, captured on a bone-reference change. The delta from rest is
        // bone.localRotation times Inverse(_restRot).
        static Transform _lastBone;
        static Quaternion _restRot = Quaternion.identity;
        static bool _hasRest;

        // Template id of the current weapon for the per-weapon override lookup. _lastItemRef caches the Item
        // reference so TemplateId.ToString() (a string allocation) only runs on a weapon change, not every frame.
        static string _currentWeaponId = "";
        static object _lastItemRef;

        // Exposed for the add-on's weapon distance report and the bob consumer.
        internal static Transform CurrentBone => _lastBone;
        internal static Quaternion RestRot => _restRot;
        internal static bool HasRest => _hasRest;
        internal static string DiagCurrentWeaponId => _currentWeaponId;
        internal static bool DiagOverrideActive => _currentWeaponId.Length > 0
            && VanillaBobOverrideLoader.TryGetIntensity(_currentWeaponId, out _);
        internal static float DiagOverrideIntensity =>
            VanillaBobOverrideLoader.TryGetIntensity(_currentWeaponId, out float v) ? v : 0f;
        internal static int DiagOverrideListSize => VanillaBobOverrideLoader.Count;

        protected override MethodBase GetTargetMethod()
        {
            return typeof(ProceduralWeaponAnimation).GetMethod("CalculateCameraPosition", BindingFlags.Instance | BindingFlags.Public);
        }

        [PatchPostfix]
        private static void Postfix(ProceduralWeaponAnimation __instance)
        {
            if (__instance == null) return;
            var hc = __instance.HandsContainer;
            if (hc == null) return;
            var bone = hc.CameraAnimatedFP;
            if (bone == null) return;

            // Snapshot rest on bone-reference change (weapon equipped or swapped).
            bool boneChanged = (bone != _lastBone) || !_hasRest;
            if (boneChanged)
            {
                Quaternion candidate = bone.localRotation;
                // Skip NaN candidates and wait for a clean frame.
                if (float.IsNaN(candidate.x) || float.IsNaN(candidate.y) ||
                    float.IsNaN(candidate.z) || float.IsNaN(candidate.w)) return;

                _lastBone = bone;
                _restRot = candidate;
                _hasRest = true;
            }

            // Cache the current weapon's template id for the override lookup. Keyed by Item reference so the string
            // allocation only happens when the equipped item changes.
            LocalFirearm.TryGet(__instance, out var fc, out _);
            var item = fc?.Item;
            if (!ReferenceEquals(item, _lastItemRef))
            {
                _lastItemRef = item;
                _currentWeaponId = item != null ? item.TemplateId.ToString() : "";
            }
        }

        internal static void ReleaseRaidReferences()
        {
            _lastBone = null;
            _hasRest = false;
            _lastItemRef = null;
            _currentWeaponId = "";
        }
    }
}
