using EFT;
using EFT.InventoryLogic;

namespace Aero.FPTweak.Motion
{
    // The state of the weapon in the local player's hands: its weight, whether it has a shoulder stock that
    // allows a cheek weld, and whether that stock is folded. UpdateWpnStats refreshes all of it from the
    // weapon item; the other classes only read the fields.
    public static class HeldWeaponState
    {
        public static float CurrentWeaponWeight;
        public static float RawWeaponWeight;
        public static bool IsStocked;
        public static bool IsStockFolded;
        public static bool IsPistol;
        public static bool IsUsingMounted;
        public static bool StatsOutdated;

        public static void UpdateWpnStats(Player.FirearmController firearm)
        {
            Weapon weapon = firearm.Weapon;
            RawWeaponWeight = weapon.TotalWeight;
            CurrentWeaponWeight = RawWeaponWeight * FPTweakPlugin.WeightInfluenceMulti.Value;

            bool weldBefore = HasCheekWeld();
            bool pistol = weapon.WeapClass == "pistol";
            if (pistol != IsPistol) ViewmodelMod.Patches.SpringGetPatch.MarkBracedValuesDirty();
            IsPistol = pistol;

            bool stocked = false;
            string reason = "pistol";
            if (!pistol)
            {
                IsStockFolded = weapon.GetFoldable() != null && weapon.Folded;

                bool hasStockSlot = false;
                string fittedId = null;
                foreach (Slot slot in weapon.AllSlots)
                {
                    if (slot.ID.StartsWith("mod_stock", System.StringComparison.Ordinal)) hasStockSlot = true;
                    if (slot.ContainedItem is Stock stock && StockRule.IsShoulderStock(stock.StringTemplateId, stock.Recoil))
                        fittedId = stock.StringTemplateId;
                }

                bool builtIn = StockRule.HasBuiltInStock(weapon.StringTemplateId, hasStockSlot);
                stocked = fittedId != null || builtIn;
                reason = fittedId != null ? "stock " + fittedId : builtIn ? "built-in stock" : "no stock";
            }
            IsStocked = stocked;

            bool weldAfter = HasCheekWeld();
            if (weldAfter != weldBefore && DeveloperHooks.RoutineLog)
                PluginLog.Logger?.LogInfo($"[Weapon] {weapon.StringTemplateId} cheek weld {weldBefore} -> {weldAfter}, folded {IsStockFolded}, {reason}");
        }

        public static bool HasCheekWeld() => IsStocked && !IsStockFolded;

        public static float GetLookSwayWeight() => SwayGains.LookSwayWeight(CurrentWeaponWeight > 0f ? RawWeaponWeight : 0f, FPTweakPlugin.WeightInfluenceMulti.Value);
    }
}
