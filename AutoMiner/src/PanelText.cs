namespace AutoMiner;

internal static class PanelText
{
    // Windows primary language ID for Chinese: includes Simplified and Traditional regions.
    internal static bool UsesChinese(int lcid) => (lcid & 0x3ff) == 4;

    // Default keeps the compact K/M/G form with two decimals; the toggle shows
    // the complete number with thousands separators instead.
    internal static string Rate(double perMinute, bool full)
    {
        if (double.IsNaN(perMinute) || double.IsInfinity(perMinute)) return "0";
        if (full) return perMinute.ToString("#,0.##");
        if (perMinute >= 1e9) return (perMinute / 1e9).ToString("0.##") + "G";
        if (perMinute >= 1e6) return (perMinute / 1e6).ToString("0.##") + "M";
        if (perMinute >= 1e3) return (perMinute / 1e3).ToString("0.##") + "K";
        return perMinute.ToString("#,0.##");
    }

    internal static string Mineral(EVeinType type, bool chinese) => type switch
    {
        EVeinType.Iron => chinese ? "铁矿脉" : "Iron Ore",
        EVeinType.Copper => chinese ? "铜矿脉" : "Copper Ore",
        EVeinType.Silicium => chinese ? "硅石矿脉" : "Silicon Ore",
        EVeinType.Titanium => chinese ? "钛石矿脉" : "Titanium Ore",
        EVeinType.Stone => chinese ? "石矿脉" : "Stone",
        EVeinType.Coal => chinese ? "煤矿脉" : "Coal",
        EVeinType.Oil => chinese ? "原油涌泉" : "Crude Oil Seep",
        EVeinType.Fireice => chinese ? "可燃冰矿脉" : "Fire Ice",
        EVeinType.Diamond => chinese ? "金伯利矿脉" : "Kimberlite Ore",
        EVeinType.Fractal => chinese ? "分形硅石矿脉" : "Fractal Silicon",
        EVeinType.Crysrub => chinese ? "有机晶体矿脉" : "Organic Crystal",
        EVeinType.Grat => chinese ? "光栅石矿脉" : "Optical Grating Crystal",
        EVeinType.Bamboo => chinese ? "刺笋结晶矿脉" : "Spiniform Stalagmite Crystal",
        EVeinType.Mag => chinese ? "单极磁石矿脉" : "Unipolar Magnet",
        _ => chinese ? $"矿物 {(int)type}" : $"Mineral {(int)type}"
    };
}

internal readonly struct PanelMessage
{
    internal readonly string Chinese, English;
    internal PanelMessage(string chinese, string english) { Chinese = chinese; English = english; }
    internal string At(int lcid) => PanelText.UsesChinese(lcid) ? Chinese : English;
}

// UI-only snapshot. Unknown totals (scanning, estimating) never imply 0% or 100%.
internal readonly struct PanelTask
{
    internal readonly PanelMessage Status, Heading;
    internal readonly int Processed, Total;
    internal readonly bool Grid, Active, Queue;
    internal bool HasProgress => Active && Total > 0;
    internal float Fraction => HasProgress ? System.Math.Clamp((float)Processed / Total, 0f, 1f) : 0f;

    internal PanelTask(PanelMessage status, bool active = false, int processed = 0, int total = 0,
        bool grid = false, PanelMessage heading = default, bool queue = false) =>
        (Status, Active, Processed, Total, Grid, Heading, Queue) = (status, active, processed, total, grid, heading, queue);
}
