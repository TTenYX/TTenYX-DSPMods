using System;
using System.Globalization;

namespace ItemExchanger;

/// <summary>
/// Pure arithmetic for point display and transactions. No Unity dependencies,
/// so the same code is exercised by the offline logic checks.
/// </summary>
internal static class PointRules
{
    internal const float MinPowerRatio = 0.1f;
    private static readonly decimal[] Factors =
    {
        1_000_000m, 1_000_000_000m, 1_000_000_000_000m,
        1_000_000_000_000_000m, 1_000_000_000_000_000_000m
    };

    private static readonly string[] Suffixes = { "M", "G", "T", "P", "E" };

    public static string FormatPoints(long points)
    {
        if (points < 0)
        {
            return "-" + FormatPoints(points == long.MinValue ? long.MaxValue : -points);
        }

        if (points < 1_000_000L)
        {
            return points.ToString("N0", CultureInfo.InvariantCulture);
        }

        int unit = 0;
        for (int i = 1; i < Factors.Length; i++)
        {
            if (points >= (long)Factors[i])
            {
                unit = i;
            }
        }

        decimal value = decimal.Round(points / Factors[unit], 2, MidpointRounding.AwayFromZero);
        if (value >= 1000m && unit < Factors.Length - 1)
        {
            unit++;
            value = decimal.Round(points / Factors[unit], 2, MidpointRounding.AwayFromZero);
        }

        return value.ToString("0.00", CultureInfo.InvariantCulture) + Suffixes[unit];
    }

    public static int GetUnitPrice(int itemId)
    {
        return ItemPriceTable.TryGetPrice(itemId, out int price) ? price : 0;
    }

    public static long CreditForRemoval(int itemId, int count)
    {
        if (count <= 0)
        {
            return 0L;
        }

        return (long)count * GetUnitPrice(itemId);
    }

    public static long CostForInsertion(int itemId, int count)
    {
        if (count <= 0)
        {
            return 0L;
        }

        return (long)count * GetUnitPrice(itemId);
    }

    public static int MaxAffordable(long balance, int itemId)
    {
        int price = GetUnitPrice(itemId);
        if (price <= 0 || balance < price)
        {
            return 0;
        }

        long affordable = balance / price;
        return affordable > int.MaxValue ? int.MaxValue : (int)affordable;
    }

    public static bool TryDebit(ref long balance, int itemId, int count, out long debit)
    {
        debit = 0L;
        if (count <= 0)
        {
            return true;
        }

        long cost = CostForInsertion(itemId, count);
        if (cost <= 0 || balance < cost)
        {
            return false;
        }

        balance -= cost;
        debit = cost;
        return true;
    }

    public static long AddBalanceSaturating(long balance, long delta)
    {
        if (delta <= 0)
        {
            return balance;
        }

        return balance > long.MaxValue - delta ? long.MaxValue : balance + delta;
    }

    // Match StorageComponent.split_inc when a partial stack is consumed.
    public static byte RemainingInc(byte stack, byte inc, int taken)
    {
        if (taken <= 0) return inc;
        if (taken >= stack) return 0;
        int left = stack - taken;
        return (byte)(inc / stack * left + Math.Min(inc % stack, left));
    }

    public static int GenerationBatch(ref double accumulator, double rate, int beltSpeed)
    {
        int factor = beltSpeed == 1 ? 10 : beltSpeed == 2 ? 5 : 2;
        int cap = Math.Max(1, Math.Min(4, (int)(rate * factor + 0.99996)));
        accumulator = AddAccumulator(accumulator, rate, cap + 0.99996);
        return Math.Min((int)(accumulator + 1e-8), cap);
    }

    /// <summary>Items per game tick before belt/balance limits.</summary>
    public static double RatePerTick(float powerRatio, int periodTicks, int targetCargoBytes)
    {
        if (!(powerRatio > MinPowerRatio) || periodTicks <= 0 || targetCargoBytes <= 0)
        {
            return 0.0;
        }

        double itemsPerPeriod = targetCargoBytes / 10.0;
        return powerRatio * itemsPerPeriod / periodTicks;
    }

    public static double AddAccumulator(double accumulator, double ratePerTick, double cap)
    {
        if (ratePerTick <= 0.0)
        {
            return Math.Min(accumulator, cap);
        }

        double next = accumulator + ratePerTick;
        return next > cap ? cap : next;
    }
}
