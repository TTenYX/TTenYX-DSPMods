// Price tiers from merged source Q column (白/绿/蓝/紫/红/橙/金).
// Source file: FE原版物品表 暂行版 1218确认版.xlsx (after 2026-12-31 grey/white label merge).
// Source SHA-256 (merged label snapshot): 87bc9e2778a93ea59ccdc3cd2157132cfcaa6944dd56c056bcc1791060fb2deb
// Values/prices are unchanged by the label merge; tiers follow the source table Q column verbatim
// (e.g. item 3001 has raw value 100.295 -> rounded price 100 but tier Blue, matching Q = 蓝(<=500)).
using System.Collections.Generic;

namespace ItemExchanger;

internal enum PriceTier : byte
{
    White, Green, Blue, Purple, Red, Orange, Gold
}

internal static class PriceTierRules
{
    // User-confirmed Palette A (high-contrast dark-UI adaptation, all opaque).
    public static readonly Rgba32 WhiteColor = new Rgba32(0xFF, 0xFF, 0xFF, 0xFF);   // #FFFFFF
    public static readonly Rgba32 GreenColor = new Rgba32(0x22, 0xD6, 0x6B, 0xFF);   // #22D66B
    public static readonly Rgba32 BlueColor = new Rgba32(0x38, 0xB6, 0xFF, 0xFF);    // #38B6FF
    public static readonly Rgba32 PurpleColor = new Rgba32(0xB5, 0x6C, 0xFF, 0xFF);  // #B56CFF
    public static readonly Rgba32 RedColor = new Rgba32(0xFF, 0x40, 0x40, 0xFF);     // #FF4040
    public static readonly Rgba32 OrangeColor = new Rgba32(0xED, 0x7D, 0x31, 0xFF);  // #ED7D31
    public static readonly Rgba32 GoldColor = new Rgba32(0xFF, 0xC0, 0x00, 0xFF);    // #FFC000

    private static readonly Dictionary<int, PriceTier> TierById = new Dictionary<int, PriceTier>
    {
        { 1001, PriceTier.White },
        { 1002, PriceTier.White },
        { 1005, PriceTier.White },
        { 1006, PriceTier.White },
        { 1030, PriceTier.White },
        { 1031, PriceTier.White },
        { 1000, PriceTier.White },
        { 1007, PriceTier.White },
        { 1099, PriceTier.White },
        { 1141, PriceTier.White },
        { 1003, PriceTier.White },
        { 1004, PriceTier.White },
        { 1120, PriceTier.White },
        { 5206, PriceTier.White },
        { 5201, PriceTier.White },
        { 1101, PriceTier.White },
        { 1104, PriceTier.White },
        { 1108, PriceTier.White },
        { 1114, PriceTier.White },
        { 1102, PriceTier.White },
        { 2001, PriceTier.White },
        { 1201, PriceTier.White },
        { 5203, PriceTier.White },
        { 1123, PriceTier.White },
        { 1109, PriceTier.White },
        { 1301, PriceTier.White },
        { 1011, PriceTier.White },
        { 1116, PriceTier.White },
        { 1121, PriceTier.White },
        { 1110, PriceTier.White },
        { 1112, PriceTier.White },
        { 1113, PriceTier.White },
        { 1202, PriceTier.White },
        { 5202, PriceTier.White },
        { 1105, PriceTier.White },
        { 1106, PriceTier.White },
        { 5204, PriceTier.White },
        { 1128, PriceTier.White },
        { 1012, PriceTier.White },
        { 1013, PriceTier.White },
        { 1117, PriceTier.White },
        { 2011, PriceTier.White },
        { 1601, PriceTier.White },
        { 1111, PriceTier.White },
        { 1142, PriceTier.White },
        { 2201, PriceTier.White },
        { 1103, PriceTier.White },
        { 1124, PriceTier.White },
        { 1115, PriceTier.White },
        { 6001, PriceTier.White },
        { 1407, PriceTier.White },
        { 1203, PriceTier.White },
        { 1119, PriceTier.White },
        { 2012, PriceTier.White },
        { 1014, PriceTier.White },
        { 1015, PriceTier.White },
        { 1801, PriceTier.Green },
        { 1302, PriceTier.Green },
        { 1131, PriceTier.Green },
        { 1501, PriceTier.Green },
        { 2002, PriceTier.Green },
        { 6002, PriceTier.Green },
        { 2101, PriceTier.Green },
        { 2020, PriceTier.Green },
        { 1602, PriceTier.Green },
        { 5205, PriceTier.Green },
        { 1404, PriceTier.Green },
        { 1129, PriceTier.Green },
        { 2030, PriceTier.Green },
        { 1118, PriceTier.Green },
        { 1143, PriceTier.Green },
        { 1604, PriceTier.Green },
        { 1405, PriceTier.Green },
        { 1107, PriceTier.Green },
        { 2203, PriceTier.Green },
        { 2301, PriceTier.Green },
        { 1401, PriceTier.Green },
        { 2013, PriceTier.Green },
        { 2302, PriceTier.Green },
        { 1204, PriceTier.Green },
        { 2106, PriceTier.Green },
        { 1303, PriceTier.Green },
        { 1609, PriceTier.Green },
        { 6003, PriceTier.Green },
        { 1607, PriceTier.Green },
        { 2303, PriceTier.Green },
        { 2003, PriceTier.Green },
        { 1402, PriceTier.Green },
        { 1603, PriceTier.Green },
        { 1126, PriceTier.Green },
        { 5101, PriceTier.Green },
        { 5003, PriceTier.Green },
        { 2204, PriceTier.Green },
        { 1130, PriceTier.Green },
        { 2901, PriceTier.Green },
        { 3001, PriceTier.Blue },
        { 1612, PriceTier.Blue },
        { 2306, PriceTier.Blue },
        { 1205, PriceTier.Blue },
        { 1125, PriceTier.Blue },
        { 1206, PriceTier.Blue },
        { 2102, PriceTier.Blue },
        { 2205, PriceTier.Blue },
        { 1210, PriceTier.Blue },
        { 2202, PriceTier.Blue },
        { 2401, PriceTier.Blue },
        { 1605, PriceTier.Blue },
        { 2206, PriceTier.Blue },
        { 1304, PriceTier.Blue },
        { 1016, PriceTier.Blue },
        { 1802, PriceTier.Blue },
        { 2309, PriceTier.Blue },
        { 1122, PriceTier.Blue },
        { 2314, PriceTier.Blue },
        { 2313, PriceTier.Blue },
        { 5102, PriceTier.Blue },
        { 5001, PriceTier.Blue },
        { 1613, PriceTier.Blue },
        { 6004, PriceTier.Blue },
        { 2014, PriceTier.Blue },
        { 1610, PriceTier.Blue },
        { 1403, PriceTier.Blue },
        { 2040, PriceTier.Blue },
        { 2207, PriceTier.Blue },
        { 2304, PriceTier.Blue },
        { 5103, PriceTier.Blue },
        { 1208, PriceTier.Blue },
        { 1127, PriceTier.Blue },
        { 3005, PriceTier.Blue },
        { 2307, PriceTier.Purple },
        { 1209, PriceTier.Purple },
        { 2308, PriceTier.Purple },
        { 2107, PriceTier.Purple },
        { 1606, PriceTier.Purple },
        { 1406, PriceTier.Purple },
        { 1305, PriceTier.Purple },
        { 2213, PriceTier.Purple },
        { 3007, PriceTier.Purple },
        { 3009, PriceTier.Purple },
        { 1211, PriceTier.Purple },
        { 3003, PriceTier.Purple },
        { 3006, PriceTier.Purple },
        { 3002, PriceTier.Purple },
        { 1502, PriceTier.Purple },
        { 6005, PriceTier.Purple },
        { 1611, PriceTier.Purple },
        { 5111, PriceTier.Purple },
        { 3010, PriceTier.Purple },
        { 2212, PriceTier.Purple },
        { 6006, PriceTier.Purple },
        { 2311, PriceTier.Purple },
        { 2305, PriceTier.Purple },
        { 1608, PriceTier.Red },
        { 1803, PriceTier.Red },
        { 5002, PriceTier.Red },
        { 2902, PriceTier.Red },
        { 2211, PriceTier.Red },
        { 3008, PriceTier.Red },
        { 3004, PriceTier.Red },
        { 1503, PriceTier.Red },
        { 2317, PriceTier.Red },
        { 2208, PriceTier.Red },
        { 2315, PriceTier.Red },
        { 2318, PriceTier.Red },
        { 5112, PriceTier.Red },
        { 2209, PriceTier.Red },
        { 2319, PriceTier.Red },
        { 2103, PriceTier.Red },
        { 2316, PriceTier.Orange },
        { 2310, PriceTier.Orange },
        { 2210, PriceTier.Orange },
        { 2104, PriceTier.Orange },
        { 1804, PriceTier.Orange },
        { 2312, PriceTier.Orange },
        { 2105, PriceTier.Gold },
    };

    public static int KnownCount => TierById.Count;
    public static IEnumerable<int> KnownIds => TierById.Keys;

    public static bool TryGetTier(int itemId, out PriceTier tier) => TierById.TryGetValue(itemId, out tier);

    public static PriceTier TierForUnitPrice(int unitPrice)
    {
        if (unitPrice <= 20) return PriceTier.White;
        if (unitPrice <= 100) return PriceTier.Green;
        if (unitPrice <= 500) return PriceTier.Blue;
        if (unitPrice <= 2500) return PriceTier.Purple;
        if (unitPrice <= 10000) return PriceTier.Red;
        if (unitPrice <= 100000) return PriceTier.Orange;
        return PriceTier.Gold;
    }

    public static PriceTier GetTier(int itemId, int unitPrice) =>
        TryGetTier(itemId, out PriceTier tier) ? tier : TierForUnitPrice(unitPrice);

    public static Rgba32 ColorForTier(PriceTier tier) => tier switch
    {
        PriceTier.White => WhiteColor,
        PriceTier.Green => GreenColor,
        PriceTier.Blue => BlueColor,
        PriceTier.Purple => PurpleColor,
        PriceTier.Red => RedColor,
        PriceTier.Orange => OrangeColor,
        PriceTier.Gold => GoldColor,
        _ => WhiteColor
    };

    public static string HexForTier(PriceTier tier) => tier switch
    {
        PriceTier.White => "#FFFFFF",
        PriceTier.Green => "#22D66B",
        PriceTier.Blue => "#38B6FF",
        PriceTier.Purple => "#B56CFF",
        PriceTier.Red => "#FF4040",
        PriceTier.Orange => "#ED7D31",
        PriceTier.Gold => "#FFC000",
        _ => "#FFFFFF"
    };

    public static Rgba32 ColorForItem(int itemId, int unitPrice) => ColorForTier(GetTier(itemId, unitPrice));

    // Two-line monitor label: top label keeps outer Text color; bottom value colored by tier.
    public static string MonitorPriceText(int itemId, int unitPrice, bool zh)
    {
        string label = zh ? "物品单价" : "Item price";
        if (unitPrice <= 0 || !TryGetTier(itemId, out PriceTier tier))
            return label + "\n" + (zh ? "未定价" : "N/A");
        return label + "\n<size=14><color=" + HexForTier(tier) + ">" + PointRules.FormatPoints(unitPrice) + "</color></size>";
    }
}
