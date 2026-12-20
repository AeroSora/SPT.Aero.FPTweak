using EFT;
using ViewmodelMod;
using ViewmodelMod.Patches;

namespace Aero.FPTweak.Motion
{
    // Shared view of the local player's state for the sway, parallax and pose layer code. The local player is set
    // each frame by WeaponStatsUpdatePatch; the stance properties read the pose layer, StanceManager and
    // SpringGetPatch in this same DLL.
    internal static class StanceState
    {
        // Set each frame by WeaponStatsUpdatePatch, so reads of game state need no Player threaded through every
        // consumer.
        static Player _player;
        public static void SetPlayer(Player p) => _player = p;
        public static Player LocalPlayer => _player;
        public static EFT.Animations.ProceduralWeaponAnimation LocalWeaponAnimation => _player != null ? _player.ProceduralWeaponAnimation : null;

        // The pose layer, tac sprint and bracing state live in this same DLL.
        public static bool IsInCustomStance => WeaponPoseLayer.Current.PoseId != 0;
        public static bool IsTacSprint      => StanceManager.IsTacSprintActive;
        public static bool IsActiveAiming   => SpringGetPatch.IsBraced;

        // The animator's current left-shoulder state. It trails the LeftStance request slightly because of the
        // animation blend, and is used because it matches what the player sees.
        public static bool IsLeftShoulder
        {
            get
            {
                if (_player == null) return false;
                return _player.MovementContext.LeftStanceController.LastAnimValue;
            }
        }
    }
}
