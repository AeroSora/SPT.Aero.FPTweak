using EFT;
using EFT.Animations;
using HarmonyLib;

namespace Aero.FPTweak.Motion
{
    // One lookup of the firearm a weapon animation or a player is holding, and of whether it belongs to the
    // local player. The firearm and its player are returned even when the player is not the local one, so a
    // caller can tell "no firearm" from "someone else's firearm".
    internal static class LocalFirearm
    {
        static readonly AccessTools.FieldRef<ProceduralWeaponAnimation, Player.FirearmController> FirearmOf =
            AccessTools.FieldRefAccess<ProceduralWeaponAnimation, Player.FirearmController>("_firearmController");

        static readonly AccessTools.FieldRef<Player.FirearmController, Player> PlayerOf =
            AccessTools.FieldRefAccess<Player.FirearmController, Player>("_player");

        internal static bool TryGet(ProceduralWeaponAnimation pwa, out Player.FirearmController fc, out Player player)
        {
            fc = pwa == null ? null : FirearmOf(pwa);
            player = fc == null ? null : PlayerOf(fc);
            return fc != null && player != null && player.IsYourPlayer;
        }

        internal static bool TryGet(Player player, out Player.FirearmController fc)
        {
            fc = player?.HandsController as Player.FirearmController;
            return fc != null && player.IsYourPlayer;
        }
    }
}
