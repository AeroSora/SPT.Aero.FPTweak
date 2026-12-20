using System;

namespace Aero.FPTweak.Motion
{
    // Decides from item data alone whether a part is a shoulder stock. Buffer tubes, adapters and end caps share the
    // stock class but reduce recoil far less than a shoulder stock does. The few shoulder stocks that do not reach
    // the threshold are listed by template id.
    public static class StockRule
    {
        const float ShoulderRecoil = -10f;
        const string SawedOffMp43 = "64748cb8de82c85eaf0a273a";

        static readonly string[] ShoulderStockIds =
        {
            "5cc700b9e4a949000f0f0f25",
            "5cebec10d7f00c065703d185",
            "660126161347bc1a5f0f4dba",
            "6615202b96461aa8360271eb",
            "661520fb6f8e1a96340afaa6",
            "66ffac9e316b08f6840a73e6",
            "670fd23798663bc4b10e911a",
            "6719023b612cc94b9008e78c",
            "673cb212e695740be0047a46",
        };

        public static bool IsShoulderStock(string templateId, float recoil)
        {
            if (recoil <= ShoulderRecoil) return true;
            return Array.IndexOf(ShoulderStockIds, templateId) >= 0;
        }

        // A weapon with no stock slot has its stock built into the body, except the sawed-off MP-43.
        public static bool HasBuiltInStock(string weaponTemplateId, bool hasStockSlot)
        {
            return !hasStockSlot && weaponTemplateId != SawedOffMp43;
        }
    }
}
