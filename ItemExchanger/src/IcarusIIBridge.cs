using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace ItemExchanger;

/// <summary>IcarusII 第三方桥 / 自动测试入口（public static）。</summary>
public static class IcarusIIBridge
{
    public static long Balance() => ExchangeSaveData.Balance;
    public static int EnabledMonitorCount() => ExchangeSaveData.EnabledCount;
    public static bool IsMonitorEnabled(int planetId, int entityId) => ExchangeSaveData.IsEnabled(planetId, entityId);
    public static bool SetMonitorEnabled(int planetId, int entityId, bool enabled) => ExchangeSaveData.SetEnabled(planetId, entityId, enabled);

    public static int GetUnitPrice(int itemId) => ItemPriceTable.TryGetPrice(itemId, out var price) ? price : 0;
    public static long CreditForRemoval(int itemId, int count) => PointRules.CreditForRemoval(itemId, count);
    public static long CostForInsertion(int itemId, int count) => PointRules.CostForInsertion(itemId, count);
    public static int MaxAffordable(long balance, int itemId) => PointRules.MaxAffordable(balance, itemId);

    /// <summary>测试用余额调整：正数充值，负数扣款。返回调整后的余额。</summary>
    public static long AdjustBalance(long delta)
    {
        if (delta > 0L) ExchangeSaveData.AddBalance(delta);
        else if (delta < 0L) ExchangeSaveData.TrySpend(-delta);
        return ExchangeSaveData.Balance;
    }

    public static string Diagnostics() => string.Format(CultureInfo.InvariantCulture,
        "logicFrames={0};parallelEnters={1};parallelExits={2};parallelFlushes={3};queued={4};drained={5}",
        ExchangeRuntime.DiagLogicFrames, ExchangeRuntime.DiagParallelEnters, ExchangeRuntime.DiagParallelExits,
        ExchangeRuntime.DiagParallelFlushes, ExchangeRuntime.DiagQueued, ExchangeRuntime.DiagDrained);
    /// <summary>把当前点数/监测器状态写成 JSON 文件，供外置 e2e runner 断言。</summary>
    public static string WriteSnapshot(string path)
    {
        var sb = new StringBuilder(8192);
        sb.Append("{\"balance\":").Append(ExchangeSaveData.Balance.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"enabledCount\":").Append(ExchangeSaveData.EnabledCount.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"monitors\":[");
        bool first = true;
        var factories = GameMain.data?.factories;
        if (factories != null)
        {
            for (int pi = 0; pi < factories.Length; pi++)
            {
                var f = factories[pi];
                var ct = f?.cargoTraffic;
                if (ct?.monitorPool == null) continue;
                for (int i = 0; i < ct.monitorPool.Length; i++)
                {
                    MonitorComponent m = ct.monitorPool[i];
                    if (m.id == 0) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("{\"planetId\":").Append(f.planetId.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"entityId\":").Append(m.entityId.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"id\":").Append(m.id.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"enabled\":").Append(ExchangeSaveData.IsEnabled(f.planetId, m.entityId) ? "true" : "false");
                    sb.Append(",\"operator\":").Append(m.spawnItemOperator.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"cargoFilter\":").Append(m.cargoFilter.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"targetCargoBytes\":").Append(m.targetCargoBytes.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"periodTicks\":").Append(m.curPeriodTickCount.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"cargoFlow\":").Append(m.cargoFlow.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"totalCargoBytes\":").Append(m.totalCargoBytes.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"accumulator\":").Append(m.spawnItemAccumulator.ToString("R", CultureInfo.InvariantCulture));
                    sb.Append('}');
                }
            }
        }
        sb.Append("],\"diagnostics\":{\"logicFrames\":").Append(ExchangeRuntime.DiagLogicFrames.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"parallelEnters\":").Append(ExchangeRuntime.DiagParallelEnters.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"parallelExits\":").Append(ExchangeRuntime.DiagParallelExits.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"parallelFlushes\":").Append(ExchangeRuntime.DiagParallelFlushes.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"queued\":").Append(ExchangeRuntime.DiagQueued.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"drained\":").Append(ExchangeRuntime.DiagDrained.ToString(CultureInfo.InvariantCulture));
        sb.Append("}}");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return path;
    }

    /// <summary>测试用：设置一个已存在监测器的交换状态与原生生成参数。</summary>
    public static bool PrepareMonitor(int planetId, int entityId, int spawnItemOperator, int cargoFilter,
        int targetCargoBytes, int periodTicks, bool enabled)
    {
        var factories = GameMain.data?.factories;
        if (factories == null) return false;
        for (int fi = 0; fi < factories.Length; fi++)
        {
            var f = factories[fi];
            if (f == null || f.planetId != planetId) continue;
            var ct = f.cargoTraffic;
            if (ct?.monitorPool == null) return false;
            for (int i = 1; i < ct.monitorPool.Length; i++)
            {
                if (ct.monitorPool[i].id == 0 || ct.monitorPool[i].entityId != entityId) continue;
                ref MonitorComponent m = ref ct.monitorPool[i];
                int op = Math.Max(0, Math.Min(2, spawnItemOperator));
                m.SetSpawnOperator((byte)op);
                m.SetCargoFilter(cargoFilter);
                m.SetTargetCargoBytes(Math.Max(0, Math.Min(72000, targetCargoBytes)));
                m.SetPeriodTickCount(Math.Max(0, Math.Min(3600, periodTicks)));
                ExchangeSaveData.SetEnabled(planetId, entityId, enabled);
                return true;
            }
            return false;
        }
        return false;
    }

    /// <summary>测试用：保存当前存档，供外置 e2e runner 做保存/重启读回验证。</summary>
    public static bool SaveGame()
    {
        if (GameMain.data == null) throw new InvalidOperationException("no game data");
        bool ok = GameSave.SaveCurrentGame(GameMain.gameName);
        if (!ok) throw new InvalidOperationException("SaveCurrentGame returned false");
        return true;
    }

    /// <summary>测试用：在监测器扫描窗口内放入一叠货物，模拟上游有货的传送带。</summary>
    public static int InjectTestCargo(int planetId, int entityId, int itemId, int count)
    {
        if (count <= 0) return 0;
        var factories = GameMain.data?.factories;
        if (factories == null) return 0;
        for (int fi = 0; fi < factories.Length; fi++)
        {
            var f = factories[fi];
            if (f == null || f.planetId != planetId) continue;
            var ct = f.cargoTraffic;
            if (ct?.monitorPool == null) return 0;
            for (int i = 1; i < ct.monitorPool.Length; i++)
            {
                if (ct.monitorPool[i].id == 0 || ct.monitorPool[i].entityId != entityId) continue;
                MonitorComponent m = ct.monitorPool[i];
                if (!ExchangeRuntime.TryResolveBelt(m, ct, out CargoPath path, out int center)) return 0;
                int begin = Math.Max(0, center - 10);
                int end = Math.Min(path.pathLength, center);
                int stack = Math.Min(255, count);
                for (int k = begin; k < end; k++)
                {
                    if (path.TryInsertItem(k, itemId, (byte)stack, 0))
                    {
                        ItemExchangerPlugin.Log?.LogInfo($"ItemExchanger: e2e injected cargo item={itemId} count={stack} at={k} center={center}");
                        return stack;
                    }
                }
                return 0;
            }
            return 0;
        }
        return 0;
    }

}
