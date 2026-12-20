using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Aim-down-sights walk loop for the WalkLoop model. One stride (two steps) per loop. Each frame holds the screen
    // angles, in degrees from the loop mean (x right, y up), of the front sight and the rear sight.
    internal static class AimWalkLoop
    {
        public const string FileName = "Aero.FPTweak.AimWalkLoop.json";

        static Vector2[] _front;
        static Vector2[] _rear;
        public static int FrameCount { get; private set; }
        public static int StepsPerLoop { get; private set; } = 2;

        public static void Load(string pluginDirectory)
        {
            string path = Path.Combine(pluginDirectory, FileName);
            try
            {
                var root = JObject.Parse(File.ReadAllText(path));
                var rows = (JArray)root["frames"];
                StepsPerLoop = (int)root["steps_per_loop"];
                _front = new Vector2[rows.Count];
                _rear = new Vector2[rows.Count];
                for (int i = 0; i < rows.Count; i++)
                {
                    var r = rows[i];
                    _front[i] = new Vector2((float)r[0], (float)r[1]);
                    _rear[i] = new Vector2((float)r[2], (float)r[3]);
                }
                FrameCount = rows.Count;
                PluginLog.Logger?.LogInfo($"[AimWalkLoop] Loaded {FrameCount} frames, {StepsPerLoop} steps per loop, from {path}");
            }
            catch (Exception e)
            {
                _front = null; _rear = null; FrameCount = 0;
                PluginLog.Logger?.LogError($"[AimWalkLoop] Could not load {path}: {e.Message}. Aiming keeps the reduced hipfire walk.");
            }
        }

        // Front and rear sight screen angles (degrees) at each loop phase, from 0 to 1.
        public static void Sample(float phase, out Vector2 front, out Vector2 rear)
        {
            float x = Mathf.Repeat(phase, 1f) * FrameCount;
            int a = (int)x % FrameCount, b = (a + 1) % FrameCount;
            float f = x - Mathf.Floor(x);
            front = Vector2.Lerp(_front[a], _front[b], f);
            rear = Vector2.Lerp(_rear[a], _rear[b], f);
        }
    }
}
