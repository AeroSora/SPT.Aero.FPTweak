using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // EFT animator adapters for AnimTransitionFollower. EFT's AnimationSystem.UnityAnimatorWrapper throws
    // NotImplementedException from IAnimator.GetTransitionNormalizedTime, so transitions are read from the wrapped
    // UnityEngine.Animator (GetAnimatorTransitionInfo). Any other IAnimator implementation goes through its IAnimator
    // methods; if those throw, the follower reports it once and ignores that animator.
    internal sealed partial class AnimTransitionFollower
    {
        readonly IAnimator[] _resolvedFrom = new IAnimator[2];
        readonly ITransitionSource[] _resolved = new ITransitionSource[2];

        public float Update(bool target, float dt, float fallbackSpeed, IAnimator hands, IAnimator body)
            => Update(target, dt, fallbackSpeed, Resolve(hands, 0), Resolve(body, 1));

        ITransitionSource Resolve(IAnimator animator, int slot)
        {
            if (animator == null) return null;
            if (!ReferenceEquals(animator, _resolvedFrom[slot]) || _resolved[slot] == null)
            {
                _resolvedFrom[slot] = animator;
                Animator native = (animator as AnimationSystem.UnityAnimatorWrapper)?.Animator;
                _resolved[slot] = native != null ? (ITransitionSource)new NativeSource(native) : new WrappedSource(animator);
                PluginLog.Logger?.LogInfo($"[PoseFollow] {_name}: {(slot == 0 ? "hands" : "body")} animator {_resolved[slot].Describe}");
            }
            return _resolved[slot];
        }

        sealed class NativeSource : ITransitionSource
        {
            readonly Animator _animator;
            public NativeSource(Animator animator) { _animator = animator; }
            public string Describe => "UnityEngine.Animator (via UnityAnimatorWrapper)";
            public int LayerCount => _animator != null ? _animator.layerCount : 0;
            public bool InTransition(int layer) => _animator.IsInTransition(layer);
            public float Progress(int layer) => _animator.GetAnimatorTransitionInfo(layer).normalizedTime;
            public int TransitionHash(int layer) => _animator.GetAnimatorTransitionInfo(layer).fullPathHash;
            public int NextStateHash(int layer) => _animator.GetNextAnimatorStateInfo(layer).fullPathHash;
        }

        sealed class WrappedSource : ITransitionSource
        {
            readonly IAnimator _animator;
            public WrappedSource(IAnimator animator) { _animator = animator; }
            public string Describe => _animator.GetType().FullName + " (IAnimator)";
            public int LayerCount => _animator.layerCount;
            public bool InTransition(int layer) => _animator.IsInTransition(layer);
            public float Progress(int layer) => _animator.GetTransitionNormalizedTime(layer);
            public int TransitionHash(int layer) => 0;
            public int NextStateHash(int layer) => _animator.GetNextAnimatorStateInfo(layer).fullPathHash;
        }
    }
}
