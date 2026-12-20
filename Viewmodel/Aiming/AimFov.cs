using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using EFT.Animations;
using HarmonyLib;

namespace Aero.FPTweak.Aiming
{
    // Absolute aiming field of view settings. The game computes the aiming value inline in
    // ProceduralWeaponAnimation.OnAimOrPoseChanged and OnFovChange as IsOptic ? 35 : HeadBobbing - 15 (HeadBobbing
    // holds the FOV setting) and passes it to CameraManager.SetFov. A transpiler replaces 35 with MagnifiedFov and
    // HeadBobbing - 15 with SightsFov, so the game's own SetFov carries these values; hold-to-zoom divides them while
    // active. Hipfire stays the game's setting (FovRange).
    internal static class AimFov
    {
        private static int _patched;

        // Replaces HeadBobbing - 15 (non-magnified aiming); the setting is on the stack.
        public static float SightsFov(float setting)
        {
            return AimingSettings.SightsFov.Value * Zoom.Factor();
        }

        // Replaces the constant 35 (magnified optics).
        public static float MagnifiedFov()
        {
            return AimingSettings.OpticsFov.Value * Zoom.Factor();
        }

        internal static void Apply(Harmony harmony)
        {
            var transpiler = new HarmonyMethod(typeof(AimFov), nameof(Transpiler));
            foreach (string name in new[] { "OnAimOrPoseChanged", "OnFovChange" })
            {
                MethodInfo m = AccessTools.Method(typeof(ProceduralWeaponAnimation), name);
                if (m == null)
                {
                    Aero.FPTweak.Motion.PluginLog.Logger.LogError($"[Aiming FOV] ProceduralWeaponAnimation.{name} not found; native aiming field of view there");
                    continue;
                }
                _current = name;
                harmony.Patch(m, transpiler: transpiler);
            }
            Aero.FPTweak.Motion.PluginLog.Logger.LogInfo($"[Aiming FOV] ready: {_patched} of 2 methods patched; sights {AimingSettings.SightsFov.Value}, optics {AimingSettings.OpticsFov.Value}");
        }

        private static string _current;

        // Matches exactly one "call get_HeadBobbing; ldc.r4 15; sub" and one "ldc.r4 35"; any other count leaves the
        // method unchanged and logs it. Instructions are changed in place, so branch labels on them stay valid.
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var sights = new List<int>();
            var optics = new List<int>();
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode != OpCodes.Ldc_R4 || !(code[i].operand is float f)) continue;
                if (f == 15f && i > 0 && i + 1 < code.Count && code[i + 1].opcode == OpCodes.Sub
                    && code[i - 1].operand is MethodInfo prev && prev.Name == "get_HeadBobbing")
                {
                    sights.Add(i);
                }
                else if (f == 35f)
                {
                    optics.Add(i);
                }
            }
            if (sights.Count != 1 || optics.Count != 1)
            {
                Aero.FPTweak.Motion.PluginLog.Logger.LogError($"[Aiming FOV] ProceduralWeaponAnimation.{_current}: pattern matched {sights.Count} (setting - 15) and {optics.Count} (35) times, expected 1 each; left native");
                return code;
            }
            code[sights[0]].opcode = OpCodes.Call;
            code[sights[0]].operand = AccessTools.Method(typeof(AimFov), nameof(SightsFov));
            code[sights[0] + 1].opcode = OpCodes.Nop;
            code[sights[0] + 1].operand = null;
            code[optics[0]].opcode = OpCodes.Call;
            code[optics[0]].operand = AccessTools.Method(typeof(AimFov), nameof(MagnifiedFov));
            _patched++;
            return code;
        }
    }
}
