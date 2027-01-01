using System;
using System.Globalization;

namespace ItemExchanger;

[Flags]
internal enum QuantityModifiers { None = 0, Control = 1, Shift = 2, Alt = 4, AltGr = 8 }

internal static class ShopRules
{
    public const int Columns = 14;
    // 29659 Replicator tab 2, including its gaps. Use item IDs rather than
    // trusting replacement recipes, CanBuild, or modded grid positions.
    internal static readonly int[] Slots =
    {
        2201, 2202, 2212, 2203, 2204, 2205, 2206, 2213, 2211, 2209, 2208, 2210,    0,    0,
        2001, 2002, 2003, 2020, 2040, 2030, 2313, 2101, 2102, 2106, 2107, 2103, 2104, 2105,
        2011, 2012, 2013, 2014, 2301, 2316, 2306, 2307, 2308, 2314, 2309, 2317, 2310,    0,
        2302, 2315, 2319, 2303, 2304, 2305, 2318, 2901, 2902, 2401, 2311, 2312,    0,    0,
        3001, 3005, 3003, 3002, 3004, 3010, 3009, 3006, 3007, 3008,    0,    0,    0,    0,
        1131, 5003, 5001, 5002, 5101, 5102, 5103, 5111, 5112, 1801, 1802, 1803, 1804, 1210
    };
    internal const int MinQuantity = 1, MaxQuantity = 1000;
    internal static bool ValidQuantity(int value) => value >= MinQuantity && value <= MaxQuantity;
    // Sandbox replicator exchange is free only while native "Directly obtain"
    // (直接获得) is ON. With Directly obtain OFF, normal point cost applies.
    internal static bool SandboxFree(bool sandboxToolsEnabled, bool directlyObtain) =>
        sandboxToolsEnabled && directlyObtain;

    internal static int ClampQuantity(int value) => Math.Clamp(value, MinQuantity, MaxQuantity);
    internal static bool TryQuantity(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && ValidQuantity(value);

    // Quantity is always the finished item count. "unit" is the native single
    // obtain amount: recipe output normally, 1 for sandbox direct obtain, or
    // the item's stack size when the native batch switch is active.
    internal static int DefaultQuantity(int nativeMultiplier, int unit)
    {
        long value = (long)Math.Max(1, nativeMultiplier) * Math.Max(1, unit);
        return ClampQuantity(value > MaxQuantity ? MaxQuantity : (int)value);
    }

    internal static int NativeMultiplierFor(int quantity, int unit)
    {
        unit = Math.Max(1, unit);
        int clamped = ClampQuantity(quantity);
        return Math.Clamp((clamped + unit - 1) / unit, 1, MaxQuantity);
    }

    internal static bool TryAdjustQuantity(int value, int direction, QuantityModifiers modifiers,
        int available, int unit, out int quantity)
    {
        quantity = Math.Clamp(value, MinQuantity, MaxQuantity);
        if (direction == 0) return false;
        if (modifiers == QuantityModifiers.Alt)
        {
            if (direction < 0) quantity = MinQuantity;
            else if (available > 0) quantity = Math.Min(MaxQuantity, available);
            else return false;
            return true;
        }

        int factor = modifiers switch
        {
            QuantityModifiers.None => 1,
            QuantityModifiers.Control => 10,
            QuantityModifiers.Shift => 100,
            QuantityModifiers.Control | QuantityModifiers.Shift => 1000,
            _ => 0 // Other chords must not accidentally change an order.
        };
        if (factor == 0) return false;
        long step = (long)Math.Max(1, unit) * factor;
        long next = quantity + Math.Sign(direction) * step;
        quantity = ClampQuantity(next > MaxQuantity ? MaxQuantity : next < MinQuantity ? MinQuantity : (int)next);
        return true;
    }
    internal static bool Listed(int id) => id > 0 && Array.IndexOf(Slots, id) >= 0;

    internal static int SlotRoom(int id, int stack, int held, int filter, int count, int limit)
    {
        if ((held != 0 && held != id) || (filter != 0 && filter != id) || count < 0) return 0;
        int capacity = held == 0 && filter == 0 ? stack : limit;
        return capacity > count ? capacity - count : 0;
    }
}

internal enum ShopStatus { Ready, Unavailable, Locked, Poor, Paused }

internal readonly struct ShopQuote
{
    internal readonly int ItemId, Price, Requested, Count, MaxCount;
    internal readonly long Affordable;
    internal readonly ShopStatus Status;
    internal readonly bool Free;
    internal long Cost => (Status == ShopStatus.Ready || Status == ShopStatus.Poor) && !Free
        ? (long)Price * Requested : 0L;
    internal long ActualCost => (Status == ShopStatus.Ready || Status == ShopStatus.Poor) && !Free
        ? (long)Price * Count : 0L;

    internal ShopQuote(int id, int requested, long balance, bool unlocked, bool paused, bool free,
        int limit = ShopRules.MaxQuantity)
    {
        ItemId = id;
        Price = PointRules.GetUnitPrice(id);
        Free = free;
        Requested = requested >= ShopRules.MinQuantity && requested <= limit ? requested : 0;
        Affordable = Price > 0 ? Math.Max(0L, balance) / Price : 0L;
        Status = !ShopRules.Listed(id) || Price <= 0 || Requested == 0
            ? ShopStatus.Unavailable : !unlocked ? ShopStatus.Locked : paused ? ShopStatus.Paused
            : free ? ShopStatus.Ready
            : Affordable >= Requested ? ShopStatus.Ready : ShopStatus.Poor;
        MaxCount = free ? limit
            : (int)Math.Min(ShopRules.MaxQuantity, Affordable);
        Count = Status == ShopStatus.Ready ? Requested
            : Status == ShopStatus.Poor ? Math.Min(Requested, MaxCount) : 0;
    }
}
