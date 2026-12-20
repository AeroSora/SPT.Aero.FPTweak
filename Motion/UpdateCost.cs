using System.Diagnostics;
using System.Text;

namespace Aero.FPTweak.Motion
{
    // Diagnostic: times the steps of one Update and logs a single line naming every step of 2 ms or more when the
    // whole call takes 50 ms or more, so a raid log names the step that causes a hitch.
    internal sealed class UpdateCost
    {
        private const double SpikeMs = 50.0, StepMs = 2.0;

        private readonly string _owner;
        private readonly string[] _names;
        private readonly double[] _ms;
        private readonly Stopwatch _total = new Stopwatch();
        private readonly Stopwatch _step = new Stopwatch();

        internal UpdateCost(string owner, params string[] steps)
        {
            _owner = owner;
            _names = steps;
            _ms = new double[steps.Length];
        }

        internal void Begin()
        {
            if (!DeveloperHooks.RoutineLog) return;
            System.Array.Clear(_ms, 0, _ms.Length);
            _total.Restart();
            _step.Restart();
        }

        internal void Mark(int step)
        {
            if (!DeveloperHooks.RoutineLog) return;
            _ms[step] = _step.Elapsed.TotalMilliseconds;
            _step.Restart();
        }

        internal void End()
        {
            if (!DeveloperHooks.RoutineLog) return;
            double total = _total.Elapsed.TotalMilliseconds;
            if (total < SpikeMs) return;
            var sb = new StringBuilder();
            for (int i = 0; i < _ms.Length; i++)
            {
                if (_ms[i] < StepMs) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(_names[i]).Append(' ').Append(_ms[i].ToString("0.0"));
            }
            PluginLog.Logger?.LogInfo($"[FrameCost] spike {_owner} {total:0.0} ms at frame {UnityEngine.Time.frameCount} " +
                                      $"(braced={ViewmodelMod.Patches.SpringGetPatch.IsBraced}): " +
                                      (sb.Length > 0 ? sb.ToString() : "no step of 2 ms or more"));
        }
    }
}
