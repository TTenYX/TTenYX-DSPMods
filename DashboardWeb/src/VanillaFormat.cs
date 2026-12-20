using System.Globalization;
using System.Text;

namespace DashboardWeb;

/// <summary>
/// Reproduces the dashboard's own number formatting so the web page shows exactly what the game shows.
/// The heavy lifting is delegated to the game's StringBuilderUtility / RefSpeedToString where possible.
/// </summary>
internal static class VanillaFormat
{
    private static readonly double[] Divisors = { 1.0, 10.0, 60.0, 600.0, 6000.0 };

    private static StringBuilder Scratch()
    {
        var sb = new StringBuilder("         ", 64);
        return sb;
    }

    /// <summary>StringBuilderUtility.WriteKMG with blank padding, leading padding removed.</summary>
    public static string Kmg(long value)
    {
        StringBuilder sb = Scratch();
        StringBuilderUtility.WriteKMG(sb, 8, value, blank: true);
        return sb.ToString().TrimStart();
    }

    /// <summary>WriteKMG without the thin space: dyson cards show 241k / 63.0M / 180.</summary>
    public static string KmgCompact(long value)
    {
        StringBuilder sb = Scratch();
        StringBuilderUtility.WriteKMG(sb, 8, value);
        return sb.ToString().TrimStart();
    }

    /// <summary>StringBuilderUtility.WriteKMGPower, no space: 0W / 792GW / 1.98TW.</summary>
    public static string KmgPower(long value)
    {
        StringBuilder sb = Scratch();
        StringBuilderUtility.WriteKMGPower(sb, 8, value);
        return sb.ToString().TrimStart();
    }

    /// <summary>StringBuilderUtility.WriteKMG1000 (1000-based scaling used by research speed).</summary>
    public static string Kmg1000(long value)
    {
        StringBuilder sb = Scratch();
        StringBuilderUtility.WriteKMG1000(sb, 8, value);
        return sb.ToString().TrimStart();
    }

    public static string Thousands(long value) => value.ToString("#,##0", CultureInfo.CurrentCulture);

    /// <summary>UIChartAstroItemProduction.ToLevelString.</summary>
    public static string ToLevelString(double value, int level)
    {
        if (value >= 10000.0 || level == 5 || level == 0)
        {
            long num = (long)value;
            if (num <= 0) return num.ToString(CultureInfo.CurrentCulture);
            return Kmg(num).TrimEnd();
        }
        if (value >= 1000.0) return value.ToString("F0", CultureInfo.CurrentCulture);
        if (value >= 100.0 && level != 1) return value.ToString("F1", CultureInfo.CurrentCulture);
        if (value > 0.0) return value.ToString(level == 1 ? "F1" : "F2", CultureInfo.CurrentCulture);
        return value.ToString(CultureInfo.CurrentCulture);
    }

    /// <summary>Preset 1 layout 0 production/consumption text (rate or total).</summary>
    public static string Preset1(double value, int num6)
    {
        if (value < 100.0 && num6 >= 2) return value.ToString("0.00", CultureInfo.CurrentCulture);
        if (value < 10000.0 && num6 >= 1) return value.ToString("#,##0.0", CultureInfo.CurrentCulture);
        return value.ToString("#,##0", CultureInfo.CurrentCulture);
    }

    /// <summary>ProductionExtraInfoCalculator.RefSpeedToString.</summary>
    public static string RefSpeed(float speed)
    {
        StringBuilder sb = Scratch();
        string text = ProductionExtraInfoCalculator.RefSpeedToString(speed, sb);
        return text.TrimStart();
    }

    /// <summary>UIChartTech time text: HH:MM:SS when hours &gt;= 1, otherwise MM:SS.</summary>
    public static string TechTime(long remainSeconds)
    {
        if (remainSeconds < 0) remainSeconds = 0;
        long hours = remainSeconds / 3600;
        if (hours >= 100) return "--";
        long minutes = remainSeconds / 60 % 60;
        long seconds = remainSeconds % 60;
        return hours != 0
            ? string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", hours, minutes, seconds)
            : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", minutes, seconds);
    }

    public static double Divisor(int level) =>
        level >= 0 && level < Divisors.Length ? Divisors[level] : 1.0;

    public static int DecimalLevel(int level) =>
        level >= 2 && level < 5 ? 2 : (level == 1 ? 1 : 0);
}
