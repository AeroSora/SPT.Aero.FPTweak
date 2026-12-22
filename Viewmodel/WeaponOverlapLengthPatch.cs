using System.Reflection;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace ViewmodelMod.Patches
{
    // While the registered pose layer reports a wall length scale below 1 (the carry is compressed), the gun is
    // effectively shorter, so the game's overlap cast should probe a shorter length. WeaponLn is scaled inside the
    // WeaponOverlapping call only: the prefix scales and the finalizer restores it, so nothing else ever sees the
    // modified value. Fika's FikaClientFirearmController override calls base.WeaponOverlapping(), which is the method
    // patched here. Local player only.
    public class WeaponOverlapLengthPatch : ModulePatch
    {
        static readonly AccessTools.FieldRef<Player.FirearmController, float> _weaponLnRef =
            AccessTools.FieldRefAccess<Player.FirearmController, float>("WeaponLn");
        static readonly AccessTools.FieldRef<Player.FirearmController, Player> _playerRef =
            AccessTools.FieldRefAccess<Player.FirearmController, Player>("_player");

        static float _saved;
        static bool _scaled;

        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(Player.FirearmController),
                nameof(Player.FirearmController.WeaponOverlapping));

        [PatchPrefix]
        private static void PatchPrefix(Player.FirearmController __instance)
        {
            _scaled = false;
            var player = _playerRef(__instance);
            if (player == null || !player.IsYourPlayer) return;

            // The overlap cast must never see the layer's visual pose (its origin is HandsPosition.Get()), otherwise
            // visual fades feed back into the measurement and the stow boundary flaps. Clearance flows only through
            // the wall length scale below.
            SpringGetPatch.OverlapMeasurementMode = true;

            float scale = WeaponPoseLayer.Current.WallLengthScale;
            if (scale >= 0.999f) return;
            _saved = _weaponLnRef(__instance);
            _weaponLnRef(__instance) = _saved * scale;
            _scaled = true;
        }

        // A finalizer, because a postfix does not run after an exception: the weapon would stay shortened, and the next
        // frame would take the shortened length for the original. The exception itself is passed on.
        [PatchFinalizer]
        private static void PatchFinalizer(Player.FirearmController __instance)
        {
            SpringGetPatch.OverlapMeasurementMode = false;
            if (!_scaled) return;
            _weaponLnRef(__instance) = _saved;
            _scaled = false;
        }
    }
}
