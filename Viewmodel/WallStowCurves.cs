using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ViewmodelMod
{
    // One wall stow curve: an animation curve per axis, evaluated over progress 0..1.
    internal class WallStowCurve
    {
        public AnimationCurve X;
        public AnimationCurve Y;
        public AnimationCurve Z;

        public Vector3 Evaluate(float t)
        {
            return new Vector3(
                X != null ? X.Evaluate(t) : 0f,
                Y != null ? Y.Evaluate(t) : 0f,
                Z != null ? Z.Evaluate(t) : 0f);
        }
    }

    // Loads the wall stow curves from Aero.FPTweak.Curves.json beside this assembly. Load replaces whatever was
    // loaded before. A file that cannot be read in full leaves no curves and logs one error, so the caller sees a
    // missing curve and keeps the vanilla stow.
    internal static class WallStowCurves
    {
        static Dictionary<string, WallStowCurve> _curves = new Dictionary<string, WallStowCurve>(StringComparer.Ordinal);

        public static WallStowCurve Get(string name)
        {
            _curves.TryGetValue(name, out WallStowCurve curve);
            return curve;
        }

        public static void Load()
        {
            _curves = new Dictionary<string, WallStowCurve>(StringComparer.Ordinal);
            string path = null;
            try
            {
                string folder = Path.GetDirectoryName(typeof(WallStowCurves).Assembly.Location);
                path = Path.Combine(folder ?? "", "Aero.FPTweak.Curves.json");
                if (!File.Exists(path))
                {
                    Plugin.Logger?.LogError($"[WallStow] {path} not found; the stow curves are missing.");
                    return;
                }

                var curves = JObject.Parse(File.ReadAllText(path))["curves"] as JObject;
                if (curves == null)
                {
                    Plugin.Logger?.LogError($"[WallStow] {path} has no 'curves' object; the stow curves are missing.");
                    return;
                }

                // Built aside and published at the end, so a bad entry never leaves a partial set.
                var loaded = new Dictionary<string, WallStowCurve>(StringComparer.Ordinal);
                foreach (var property in curves.Properties())
                {
                    loaded[property.Name] = new WallStowCurve
                    {
                        X = ParseAxis(property.Value["X"]),
                        Y = ParseAxis(property.Value["Y"]),
                        Z = ParseAxis(property.Value["Z"]),
                    };
                }
                _curves = loaded;
            }
            catch (Exception e)
            {
                _curves = new Dictionary<string, WallStowCurve>(StringComparer.Ordinal);
                Plugin.Logger?.LogError($"[WallStow] Reading the stow curves failed ({path}): {e.Message}");
            }
        }

        static AnimationCurve ParseAxis(JToken axis)
        {
            var keys = axis?["keys"] as JArray;
            if (keys == null || keys.Count == 0) return null;

            var frames = new Keyframe[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                frames[i] = new Keyframe(
                    Number(keys[i], "time"), Number(keys[i], "value"),
                    Number(keys[i], "inTangent"), Number(keys[i], "outTangent"));
            }
            return new AnimationCurve(frames);
        }

        static float Number(JToken key, string name)
        {
            var value = key[name];
            return value != null ? (float)value : 0f;
        }
    }
}
