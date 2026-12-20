using BepInEx.Bootstrap;
using EFT.Settings.Game;
using EFT.UI.Settings;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine;

namespace Aero.FPTweak.Aiming
{
    // Widens the game's field of view setting (hipfire) from 50-75 on both sides by the "Wider field of view slider
    // by" setting (vertical degrees, as Camera.fieldOfView). Two places hold the native range in SPT 4.1: the
    // setting's validator, GameSettingsGroup/CG_Ctor.method_0 (Mathf.Clamp(x, 50, 75)), which is registered only for
    // "Settings/Game/FieldOfView" and applied to loaded and edited values, and the slider binding in
    // GameSettingsTab.Show (BindNumberSliderToSetting(_fov, FieldOfView, 50f, 75f)). The viewmodel compensation scale
    // (Player.CalculateScaleValueByFov, InverseLerp(50, 75)) is left native: it stays at its end values outside
    // 50-75.
    internal static class FovRange
    {
        private const float NativeMin = 50f;
        private const float NativeMax = 75f;

        internal static void Apply(Harmony harmony)
        {
            if (Chainloader.PluginInfos.ContainsKey("com.fontaine.fovfix"))
            {
                Aero.FPTweak.Motion.PluginLog.Logger.LogWarning("FOVFix is loaded and also patches the field of view range; remove it from both installs, or turn off 'Field of view and right mouse hold (RESTART)' to use it instead of FPTweak's field of view.");
            }

            Type closure = AccessTools.Inner(typeof(GameSettingsGroup), "CG_Ctor");
            MethodInfo clamp = closure == null ? null : AccessTools.Method(closure, "method_0", new[] { typeof(int) });
            if (clamp == null || clamp.ReturnType != typeof(int))
            {
                Aero.FPTweak.Motion.PluginLog.Logger.LogError("Field of view validator GameSettingsGroup/CG_Ctor.method_0(int) not found; the range stays 50-75.");
                return;
            }
            harmony.Patch(clamp, prefix: new HarmonyMethod(typeof(FovRange), nameof(ClampPrefix)));

            MethodInfo show = AccessTools.Method(typeof(GameSettingsTab), "Show");
            if (show == null)
            {
                Aero.FPTweak.Motion.PluginLog.Logger.LogError("GameSettingsTab.Show not found; the slider keeps 50-75.");
                return;
            }
            harmony.Patch(show, transpiler: new HarmonyMethod(typeof(FovRange), nameof(SliderTranspiler)));
            Aero.FPTweak.Motion.PluginLog.Logger.LogInfo($"Field of view range {AimingSettings.SliderMin()}-{AimingSettings.SliderMax()}: validator patched, slider limits replaced: {_sliderPatched}.");
        }

        private static bool ClampPrefix(int x, ref int __result)
        {
            __result = Mathf.Clamp(x, AimingSettings.SliderMin(), AimingSettings.SliderMax());
            return false;
        }

        private static bool _sliderPatched;

        // Replaces the two limit constants of the _fov slider binding, matched as: ldfld _fov, ldarg.0, ldfld
        // _gameSettings, ldfld FieldOfView, ldc.r4 50, ldc.r4 75, call BindNumberSliderToSetting. Any other shape
        // leaves the method unchanged and is reported.
        private static IEnumerable<CodeInstruction> SliderTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var found = new List<int>();
            for (int i = 0; i + 6 < code.Count; i++)
            {
                if (!(code[i].opcode == OpCodes.Ldfld && code[i].operand is FieldInfo f && f.Name == "_fov")) continue;
                bool shape = code[i + 3].operand is FieldInfo setting && setting.Name == "FieldOfView"
                    && code[i + 4].opcode == OpCodes.Ldc_R4 && code[i + 4].operand is float lo && lo == NativeMin
                    && code[i + 5].opcode == OpCodes.Ldc_R4 && code[i + 5].operand is float hi && hi == NativeMax
                    && code[i + 6].operand is MethodInfo bind && bind.Name == "BindNumberSliderToSetting";
                if (shape) found.Add(i);
            }
            _sliderPatched = found.Count == 1;
            if (!_sliderPatched)
            {
                Aero.FPTweak.Motion.PluginLog.Logger.LogError($"Field of view slider binding matched {found.Count} times (expected 1); the slider keeps 50-75.");
                return code;
            }
            code[found[0] + 4].opcode = OpCodes.Call;
            code[found[0] + 4].operand = AccessTools.Method(typeof(FovRange), nameof(SliderLow));
            code[found[0] + 5].opcode = OpCodes.Call;
            code[found[0] + 5].operand = AccessTools.Method(typeof(FovRange), nameof(SliderHigh));
            return code;
        }

        internal static float SliderLow() => AimingSettings.SliderMin();

        internal static float SliderHigh() => AimingSettings.SliderMax();
    }
}
