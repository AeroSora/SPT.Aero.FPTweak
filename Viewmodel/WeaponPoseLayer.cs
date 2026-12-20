using EFT;
using UnityEngine;

namespace ViewmodelMod
{
    // The one extra weapon pose layer the release code reads. Nothing in the release names a stance or the short
    // stock: they reach the weapon only through the layer registered here. With nothing registered every member is
    // neutral (no offsets, scale 1, pose id 0, idle), so the wall stow and tac sprint still work.
    public abstract class WeaponPoseLayer
    {
        sealed class Neutral : WeaponPoseLayer { }

        static WeaponPoseLayer _current = new Neutral();

        // The registered layer, or a neutral one. Never null.
        public static WeaponPoseLayer Current => _current;

        // Registers the layer once. A second layer is refused.
        public static void Register(WeaponPoseLayer layer)
        {
            if (layer == null) return;
            if (!(_current is Neutral))
            {
                Plugin.Logger?.LogError($"[WeaponPoseLayer] {layer.GetType().Name} refused: {_current.GetType().Name} is already registered.");
                return;
            }
            _current = layer;
            Plugin.Logger?.LogInfo($"[WeaponPoseLayer] registered {layer.GetType().Name}");
        }

        public virtual void Reset() { }
        // First part of the frame, before the wall stow: blend threshold, automatic poses, bonuses.
        public virtual void Update(Player player, float dt) { }
        // After the wall stow: wall suspend and resume, then the input.
        public virtual void UpdateAfterWall(Player player) { }
        // From the spring patch, once per frame while the offset layers are moving, with the frame time in seconds.
        public virtual void Tick(float dt, bool aimSuspend, bool sprintSuspend) { }
        // The pose id changed while a firearm is held and the player is not aiming.
        public virtual void PoseChanged(Player player) { }

        public virtual Vector3 Rotation => Vector3.zero;
        public virtual Vector3 Position => Vector3.zero;
        public virtual byte PoseId => 0;
        public virtual float PoseWeight => 0f;
        public virtual bool IsIdle => true;
        public virtual bool IsSettling => false;
        public virtual bool BlocksTacSprint => false;
        public virtual float ParallaxScale => 1f;
        public virtual float ViewDelayScale => 1f;
        public virtual float ShoulderThrowScale => 1f;

        public virtual void UpdateWall(Player player, float dt, float stowWeight, bool stowRetreating) { }
        public virtual Vector3 WallRotation => Vector3.zero;
        public virtual Vector3 WallPosition => Vector3.zero;
        public virtual bool WallHeld => false;
        // True when this layer's wall pose covers the game's pull-back; the game's pose is then scaled by the stow blend.
        public virtual bool SuppliesWallPose => false;
        public virtual float WallLengthScale => 1f;
        public virtual string WallDiagnostics => "";
    }
}
