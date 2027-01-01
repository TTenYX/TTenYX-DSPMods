using System;

namespace ItemExchanger;

/// <summary>Automatic belt exchange uses the native 60 Hz, tenths-per-cycle units.</summary>
internal static class MonitorExchangeCycle
{
    internal const int FixedTicks = 3600;
    private const int MinimumNativeTicks = 60;
    private const int MaxTargetBytes = 72000;

    internal static bool IsActive(bool enabled, byte mode) => enabled && (mode == 1 || mode == 2);

    internal static int DefaultTargetBytes(byte mode) => mode switch
    {
        1 => 3600,           // 360 items per minute when exchanging
        2 => MaxTargetBytes, // 7,200 items per minute when recycling
        _ => 0
    };

    internal static int RescaleTargetBytes(int oldTicks, int oldTargetBytes)
    {
        // Vanilla corrected periods below 60 ticks before the old MOD read the rate.
        int ticks = Math.Max(oldTicks, MinimumNativeTicks);
        long scaled = (long)Math.Max(0, oldTargetBytes) * FixedTicks;
        // Native targets have one decimal place; round to the nearest tenth, ties up.
        return (int)Math.Min(MaxTargetBytes, (scaled + ticks / 2) / ticks);
    }
}
