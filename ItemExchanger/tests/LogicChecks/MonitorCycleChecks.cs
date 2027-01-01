using ItemExchanger;

internal static partial class Program
{
    private static void MonitorCycleChecks()
    {
        const int minute = 3600;
        Equal(minute, MonitorExchangeCycle.FixedTicks, "fixed cycle in 60 Hz game ticks");
        for (byte mode = 0; mode < 4; mode++)
        {
            Check(!MonitorExchangeCycle.IsActive(false, mode), $"opted-out period unaffected (mode {mode})");
            Equal(mode is 1 or 2, MonitorExchangeCycle.IsActive(true, mode), $"auto mode gate ({mode})");
        }
        int recycle = MonitorExchangeCycle.DefaultTargetBytes(2);
        int exchange = MonitorExchangeCycle.DefaultTargetBytes(1);
        Equal(72000, recycle, "recycle preset: 7200 items/period in tenths");
        Equal(3600, exchange, "exchange preset: 360 items/period in tenths");
        Equal(2.0, PointRules.RatePerTick(1f, minute, recycle), "recycle rate: 2 items/tick");
        Equal(0.1, PointRules.RatePerTick(1f, minute, exchange), "exchange rate: 0.1 item/tick");
        Equal(recycle, MonitorExchangeCycle.RescaleTargetBytes(60, 1200), "legacy 1s / 120 to 60s / 7200");
        Equal(18000, MonitorExchangeCycle.RescaleTargetBytes(minute, 18000), "legacy 60s / 1800 stays unchanged");
        Equal(9480, MonitorExchangeCycle.RescaleTargetBytes(900, 2370), "custom 15s / 237 to 60s / 948");
        Equal(18, MonitorExchangeCycle.RescaleTargetBytes(1440, 7), "migration rounds half a tenth up");
        Equal(6000, MonitorExchangeCycle.RescaleTargetBytes(0, 100), "sub-second old period uses native 60-tick minimum");
        Equal(72000, MonitorExchangeCycle.RescaleTargetBytes(60, int.MaxValue), "migration clamps oversized target without overflow");
        Equal(0, MonitorExchangeCycle.RescaleTargetBytes(60, int.MinValue), "invalid negative target cannot create output");
        Equal(0, MonitorExchangeCycle.RescaleTargetBytes(60, 0), "zero target does not acquire a default");

        double accumulator = 0;
        int output = 0;
        double rate = PointRules.RatePerTick(1f, minute, exchange);
        for (int i = 0; i < 60; i++)
        {
            int batch = PointRules.GenerationBatch(ref accumulator, rate, 5);
            accumulator -= batch;
            output += batch;
        }
        Equal(6, output, "fixed 60-second cycle still outputs in the first second");
    }
}
