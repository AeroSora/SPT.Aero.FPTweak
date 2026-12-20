using System;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Per-layer animator transition reads used by AnimTransitionFollower.
    internal interface ITransitionSource
    {
        string Describe { get; }
        int LayerCount { get; }
        bool InTransition(int layer);
        // 0..1 progress of the layer's current crossfade.
        float Progress(int layer);
        // Identity of the layer's current transition and of the state it is heading to (for the log).
        int TransitionHash(int layer);
        int NextStateHash(int layer);
    }

    // Drives a 0..1 pose weight from EFT's own animator crossfade instead of an independent timer, so an FPTweak
    // offset moves together with the vanilla motion it accompanies (sprint entry/exit, an action starting) rather
    // than arriving first. When the target flips, the hands and body animator layers that were not crossfading at
    // that moment and begin one within LatchWindow are latched. At the first latched frame the weight is rebased on
    // its current value and the crossfade's progress; it then follows the least advanced latched layer,
    // monotonically, and completes when none is still in transition. When no layer starts a crossfade in the window
    // the weight falls back to a timed blend at the caller's speed. A source whose reads throw is reported once and
    // ignored from then on, so a failure can only cost the following, never the caller's frame.
    internal sealed partial class AnimTransitionFollower
    {
        const float LatchWindow = 0.2f;
        const int MaxLayers = 32;

        readonly string _name;
        bool _target, _initialized, _tracking, _latched;
        float _weight, _from, _sinceFlip, _progress, _latchStart;
        // Per-layer bit sets, one per source slot: [0] hands animator, [1] body animator.
        readonly uint[] _busyAtFlip = new uint[2];
        readonly uint[] _latchedLayers = new uint[2];
        readonly bool[] _failed = new bool[2];
        // Whether the slot's latched layers were still crossfading at its last successful scan.
        readonly bool[] _slotRunning = new bool[2];
        bool _failedThisFrame;
        readonly ITransitionSource[] _failedSource = new ITransitionSource[2];

        public AnimTransitionFollower(string name) { _name = name; }

        public float Weight => _weight;
        // True while the weight follows a latched EFT crossfade (not the timed fallback).
        public bool Following => _tracking && _latched;

        public void Reset(float weight)
        {
            _weight = weight; _target = weight > 0.5f; _initialized = true; _tracking = false; _latched = false;
        }

        // Parameters: target is the desired state (the weight heads to 1 when true, 0 when false); fallbackSpeed is
        // the weight change per second when no EFT crossfade is followed.
        internal float Update(bool target, float dt, float fallbackSpeed, ITransitionSource hands, ITransitionSource body)
        {
            hands = Usable(hands, 0);
            body = Usable(body, 1);
            if (!_initialized) Reset(target ? 1f : 0f);
            if (target != _target)
            {
                _target = target;
                _from = _weight;
                _tracking = true;
                _latched = false;
                _sinceFlip = 0f;
                _progress = 0f;
                _latchStart = -1f;
                _busyAtFlip[0] = InTransitionMask(ref hands, 0);
                _busyAtFlip[1] = InTransitionMask(ref body, 1);
                _latchedLayers[0] = _latchedLayers[1] = 0u;
                _slotRunning[0] = _slotRunning[1] = false;
            }

            float goal = _target ? 1f : 0f;
            if (_tracking)
            {
                _sinceFlip += dt;
                bool anyRunning = false;
                float least = 1f;
                Scan(ref hands, 0, ref anyRunning, ref least);
                Scan(ref body, 1, ref anyRunning, ref least);
                if (_failedThisFrame)
                {
                    // A source failed this frame. If no latched crossfade is still running after both scans, the
                    // failure must not read as completion: hand over to the timed blend from the current weight.
                    _failedThisFrame = false;
                    if (!anyRunning) { _latched = false; _latchStart = -1f; _progress = 0f; }
                }

                if (_latched)
                {
                    if (_latchStart < 0f)
                    {
                        // First frame of the latch: rebase on the weight the fallback has reached and on the
                        // crossfade's current progress, so the handover is continuous.
                        _from = _weight;
                        _latchStart = anyRunning ? least : 1f;
                    }
                    // Remaining crossfade mapped onto the remaining weight; monotonic, so a layer finishing or a
                    // later small transition cannot pull the pose back.
                    float p = anyRunning ? Mathf.Clamp01((least - _latchStart) / Mathf.Max(1f - _latchStart, 1e-4f)) : 1f;
                    _progress = Mathf.Max(_progress, p);
                    _weight = Mathf.Lerp(_from, goal, _progress);
                    if (_progress >= 1f)
                    {
                        _tracking = false;
                        PluginLog.Logger?.LogInfo($"[PoseFollow] {_name} -> {(_target ? "on" : "off")} followed EFT crossfade ({_sinceFlip:F2} s)");
                    }
                    return _weight;
                }
                if (_sinceFlip > LatchWindow)
                {
                    _tracking = false;
                    PluginLog.Logger?.LogInfo($"[PoseFollow] {_name} -> {(_target ? "on" : "off")}: no EFT crossfade, timed blend");
                }
            }
            _weight = Mathf.MoveTowards(_weight, goal, dt * Mathf.Max(fallbackSpeed, 0.01f));
            return _weight;
        }

        ITransitionSource Usable(ITransitionSource source, int slot)
        {
            if (source == null) return null;
            if (_failed[slot] && ReferenceEquals(source, _failedSource[slot])) return null;
            _failed[slot] = false;
            return source;
        }

        void Fail(ref ITransitionSource source, int slot, Exception ex)
        {
            if (!_failed[slot])
                PluginLog.Logger?.LogWarning($"[PoseFollow] {_name}: transition reads failed on {(slot == 0 ? "hands" : "body")} animator {source.Describe} ({ex.GetType().Name}: {ex.Message}); it is ignored, timed blend instead");
            _failed[slot] = true;
            _failedSource[slot] = source;
            _latchedLayers[slot] = 0u;
            // Losing the only latched source mid-transition hands over to the timed blend from the current weight
            // (no jump to the endpoint); a latch on the other animator keeps being followed.
            _slotRunning[slot] = false;
            _failedThisFrame = true;   // Update decides after both scans whether a followed crossfade remains
            source = null;
        }

        void Scan(ref ITransitionSource source, int slot, ref bool anyRunning, ref float least)
        {
            if (source == null) return;
            bool running = false;
            float slotLeast = 1f;
            uint latched = _latchedLayers[slot], busy = _busyAtFlip[slot];
            bool newlyLatched = false;
            try
            {
                int count = Mathf.Min(source.LayerCount, MaxLayers);
                for (int i = 0; i < count; i++)
                {
                    uint bit = 1u << i;
                    bool inTransition = source.InTransition(i);
                    if ((latched & bit) == 0)
                    {
                        // Latch only crossfades that start after the flip, never ones already running at it.
                        if (!inTransition) { busy &= ~bit; continue; }
                        if ((busy & bit) != 0 || _sinceFlip > LatchWindow) continue;
                        float at = Mathf.Clamp01(source.Progress(i));
                        latched |= bit;
                        newlyLatched = true;
                        PluginLog.Logger?.LogInfo($"[PoseFollow] {_name} latched {(slot == 0 ? "hands" : "body")} layer {i} transition {source.TransitionHash(i)} -> state {source.NextStateHash(i)} at t={at:F2}, {_sinceFlip:F2} s after the flip");
                    }
                    if (inTransition)
                    {
                        running = true;
                        slotLeast = Mathf.Min(slotLeast, Mathf.Clamp01(source.Progress(i)));
                    }
                }
            }
            catch (Exception ex)
            {
                Fail(ref source, slot, ex);
                return;
            }
            // Commit only after the whole scan succeeded, so a throw mid-scan leaves no half-latched state.
            _latchedLayers[slot] = latched;
            _busyAtFlip[slot] = busy;
            if (newlyLatched) _latched = true;
            _slotRunning[slot] = running;
            if (running) { anyRunning = true; least = Mathf.Min(least, slotLeast); }
        }

        uint InTransitionMask(ref ITransitionSource source, int slot)
        {
            if (source == null) return 0u;
            try
            {
                uint mask = 0u;
                int count = Mathf.Min(source.LayerCount, MaxLayers);
                for (int i = 0; i < count; i++)
                    if (source.InTransition(i)) mask |= 1u << i;
                return mask;
            }
            catch (Exception ex)
            {
                Fail(ref source, slot, ex);
                return 0u;
            }
        }
    }
}
