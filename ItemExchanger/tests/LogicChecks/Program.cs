using System;
using ItemExchanger;

internal static partial class Program
{
    private static int _passed;
    private static int _failed;

    private static void Check(bool condition, string name)
    {
        if (condition)
        {
            _passed++;
        }
        else
        {
            _failed++;
            Console.WriteLine("FAIL: " + name);
        }
    }

    private static void Equal<T>(T expected, T actual, string name)
    {
        Check(Equals(expected, actual), $"{name}: expected {expected}, got {actual}");
    }

    private static int Main()
    {
        Equal(175, ItemPriceTable.Count, "price table count");
        Equal(3, PointRules.GetUnitPrice(1101), "iron ingot rounded price");
        Equal(5, PointRules.GetUnitPrice(1301), "circuit board rounded price");
        Equal(16, PointRules.GetUnitPrice(6001), "electromagnetic matrix rounded price");
        Equal(27387, PointRules.GetUnitPrice(2104), "interstellar station rounded price");
        Equal(101983, PointRules.GetUnitPrice(2105), "orbital collector rounded price");
        Equal(0, PointRules.GetUnitPrice(999999), "unknown item price");

        Equal("0", PointRules.FormatPoints(0), "format zero");
        Equal("1,280", PointRules.FormatPoints(1280), "format below million");
        Equal("999,999", PointRules.FormatPoints(999999), "format just below million");
        Equal("1.00M", PointRules.FormatPoints(1000000), "format million");
        Equal("12.35M", PointRules.FormatPoints(12345678), "format million two decimals");
        Equal("999.99M", PointRules.FormatPoints(999994999), "format million rounds down");
        Equal("1.00G", PointRules.FormatPoints(999995000), "format carries to G");
        Equal("1.00G", PointRules.FormatPoints(1000000000), "format G");
        Equal("1.23T", PointRules.FormatPoints(1230000000000), "format T");
        Equal("1.00P", PointRules.FormatPoints(1000000000000000), "format P");

        Equal(10L, PointRules.CreditForRemoval(1301, 2), "two circuit boards credit");
        Equal(0L, PointRules.CreditForRemoval(999999, 3), "unknown item credit zero");
        Equal(3L, PointRules.CostForInsertion(1101, 1), "one iron ingot cost");
        Equal(0, PointRules.MaxAffordable(4, 1301), "cannot afford one circuit board");
        Equal(1, PointRules.MaxAffordable(9, 1301), "can afford one circuit board");
        Equal(2, PointRules.MaxAffordable(10, 1301), "can afford two circuit boards");

        long balance = 9;
        Check(!PointRules.TryDebit(ref balance, 1301, 2, out long debit), "debit rejects short balance");
        Equal(9L, balance, "rejected debit leaves balance");
        Equal(0L, debit, "rejected debit amount zero");
        Check(PointRules.TryDebit(ref balance, 1301, 1, out debit), "debit accepts affordable");
        Equal(4L, balance, "debit subtracts");
        Equal(5L, debit, "debit amount");

        Equal(2.0, PointRules.RatePerTick(1.0f, 60, 1200), "legacy recycle example rate per tick");
        Equal(0.5, PointRules.RatePerTick(1.0f, 3600, 18000), "legacy exchange example rate per tick");
        Equal(1.0, PointRules.RatePerTick(0.5f, 60, 1200), "half power scales rate");
        Equal(0.0, PointRules.RatePerTick(0.1f, 60, 1200), "native low-power gate");
        Equal(0.0, PointRules.RatePerTick(1.0f, 0, 1200), "zero period guard");
        Equal(1.0, PointRules.AddAccumulator(0.75, 0.5, 1.0), "accumulator cap");
        Equal(1.25, PointRules.AddAccumulator(1.0, 0.25, 4.0), "accumulator adds");

        // Deterministic pacing simulation: 180 ticks at 60 ticks/s.
        double genAcc = 0.0;
        int genItems = 0;
        double genRate = PointRules.RatePerTick(1.0f, 3600, 18000);
        for (int tick = 0; tick < 180; tick++)
        {
            int batch = PointRules.GenerationBatch(ref genAcc, genRate, 5);
            genItems += batch;
            genAcc -= batch;
        }
        Equal(90, genItems, "180 ticks of generation at 0.5 item/tick = 90 items (1800/min)");

        // Consumption: 4-stack blue-belt supply every 2 ticks, target 2 items/tick.
        double conAcc = 0.0;
        int conItems = 0;
        double conRate = PointRules.RatePerTick(1.0f, 60, 1200);
        int availableStack = 0;
        for (int tick = 0; tick < 180; tick++)
        {
            if ((tick & 1) == 0) availableStack = 4;
            conAcc = PointRules.AddAccumulator(conAcc, conRate, 4.0);
            int want = Math.Min((int)Math.Floor(conAcc + 1e-9), 4);
            int take = Math.Min(want, availableStack);
            conItems += take;
            availableStack -= take;
            conAcc -= take;
        }
        Equal(360, conItems, "180 ticks of consumption at 2 items/tick = 360 items (7200/min)");

        try { LedgerChecks(); ShopChecks(); ReplicatorQuoteChecks(); PriceTierChecks(); MonitorCycleChecks(); }
        catch (Exception error) { Check(false, error.ToString()); }
        Console.WriteLine($"SUMMARY PASS={_passed} FAIL={_failed}");
        return _failed == 0 ? 0 : 1;
    }
}
