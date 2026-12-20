using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // An authored walk loop for the WalkLoop bob model. Each frame holds the gun's position delta (metres, Unity
    // camera axes) and its rotation delta in the camera frame (3x3, Unity camera axes), both relative to the loop's
    // own frame 0.
    internal sealed class WalkLoop
    {
        public const string WalkFile = "Aero.FPTweak.WalkLoop.json";

        public static readonly WalkLoop Walk = new WalkLoop("walk");

        readonly string _label;
        Vector3[] _pos;
        Quaternion[] _rot;
        public int FrameCount { get; private set; }
        public int StepsPerLoop { get; private set; } = 8;
        public float Fps { get; private set; } = 30f;
        // Distinct frames in one loop: an export that repeats frame 0 as its last frame has it dropped, so the seam
        // does not hold the same pose twice.
        public int LoopFrames { get; private set; }
        // Loop length at the authored frame rate (seconds).
        public float LoopSeconds => LoopFrames / Fps;
        public bool IsLoaded => LoopFrames > 0;

        WalkLoop(string label) { _label = label; }

        public static void LoadAll(string pluginDirectory)
        {
            Walk.Load(Path.Combine(pluginDirectory, WalkFile));
        }

        void Load(string path)
        {
            try
            {
                var root = JObject.Parse(File.ReadAllText(path));
                var rows = (JArray)root["frames"];
                StepsPerLoop = Mathf.Max((int)root["steps_per_loop"], 1);
                Fps = root["fps"] != null ? (float)root["fps"] : 30f;
                _pos = new Vector3[rows.Count];
                _rot = new Quaternion[rows.Count];
                for (int i = 0; i < rows.Count; i++)
                {
                    var r = rows[i];
                    _pos[i] = new Vector3((float)r[0], (float)r[1], (float)r[2]);
                    // Row-major m[row,col] at index 3 + row*3 + col. The rotated forward and up axes are matrix
                    // columns 2 and 1; LookRotation rebuilds the same rotation from them.
                    Vector3 forward = new Vector3((float)r[3 + 2], (float)r[3 + 5], (float)r[3 + 8]);
                    Vector3 up = new Vector3((float)r[3 + 1], (float)r[3 + 4], (float)r[3 + 7]);
                    _rot[i] = Quaternion.LookRotation(forward, up);
                }
                FrameCount = rows.Count;
                bool closed = FrameCount > 1 && (_pos[FrameCount - 1] - _pos[0]).sqrMagnitude < 1e-12f
                              && Quaternion.Angle(_rot[FrameCount - 1], _rot[0]) < 1e-3f;
                LoopFrames = closed ? FrameCount - 1 : FrameCount;
                PluginLog.Logger?.LogInfo($"[WalkLoop] Loaded {_label}: {FrameCount} frames ({LoopFrames} in the loop, duplicated endpoint {(closed ? "dropped" : "absent")}), {StepsPerLoop} steps per loop, {Fps} fps = {LoopSeconds:F3} s native loop, from {path}");
            }
            catch (Exception e)
            {
                _pos = null; _rot = null; FrameCount = 0; LoopFrames = 0;
                PluginLog.Logger?.LogError($"[WalkLoop] Could not load {_label} from {path}: {e.Message}. That loop is not applied.");
            }
        }

        void Index(float phase, out int i0, out int i1, out float f)
        {
            float x = Mathf.Repeat(phase, 1f) * LoopFrames;
            i0 = (int)x % LoopFrames;
            i1 = (i0 + 1) % LoopFrames;
            f = x - Mathf.Floor(x);
        }

        public Vector3 SamplePosition(float phase)
        {
            Index(phase, out int a, out int b, out float f);
            return Vector3.Lerp(_pos[a], _pos[b], f);
        }

        // Camera-frame rotation delta at a loop position from 0 to 1.
        public Quaternion SampleRotation(float phase)
        {
            Index(phase, out int a, out int b, out float f);
            return Quaternion.Slerp(_rot[a], _rot[b], f);
        }
    }
}
