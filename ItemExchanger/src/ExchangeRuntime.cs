using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ItemExchanger;

/// <summary>
/// Runtime exchange engine. Consumption is settled immediately; generation is
/// deferred until the end of the monitor pass so all consumption credits from
/// this tick are available to every producer in the shared per-save pool.
/// </summary>
internal static class ExchangeRuntime
{
    private const float MinPowerRatio = 0.1f;
    private struct PendingGenerate
    {
        public CargoTraffic Traffic;
        public int MonitorId;
    }

    private static readonly List<PendingGenerate> PendingGenerates = new List<PendingGenerate>(64);
    private static readonly object PendingGate = new object();
    private static volatile bool _insideLogicFrame;
    private static int _parallelExpected;
    private static int _parallelDone;
    internal static int DiagLogicFrames;
    internal static int DiagParallelEnters;
    internal static int DiagParallelExits;
    internal static int DiagParallelFlushes;
    internal static int DiagQueued;
    internal static int DiagDrained;

    public static void BeginLogicFrame()
    {
        System.Threading.Interlocked.Increment(ref DiagLogicFrames);
        // Do not reset the worker tally or clear pending work here: the main
        // thread can enter the next LogicFrame while previous-frame workers are
        // still finishing. The rolling counter is reset only by the last worker
        // that actually drains the queue (or by the serial path postfix).
        _insideLogicFrame = true;
    }

    public static void EndLogicFrame()
    {
        _insideLogicFrame = false;
        // No safety drain here: if the main thread outruns the workers, draining
        // now would violate "all consumption settled before any generation".
        // Serial drains in its factory-pass postfix; parallel drains when the
        // last worker exits.
    }

    public static void BeginMonitorTick()
    {
        if (_insideLogicFrame)
        {
            return;
        }
        lock (PendingGate)
        {
            PendingGenerates.Clear();
        }
    }

    public static void NoteParallelWorkerEnter(int threadCount)
    {
        System.Threading.Interlocked.Increment(ref DiagParallelEnters);
        if (threadCount <= 0)
        {
            return;
        }
        lock (PendingGate)
        {
            _parallelExpected = threadCount;
        }
    }

    public static void NoteParallelWorkerExit()
    {
        System.Threading.Interlocked.Increment(ref DiagParallelExits);
        bool drain = false;
        lock (PendingGate)
        {
            _parallelDone++;
            if (_parallelExpected > 0 && _parallelDone >= _parallelExpected)
            {
                // The last worker finishes the monitor phase before the game's
                // phase barrier opens, and well before statistics consume the
                // per-tick registers.
                _parallelDone = 0;
                drain = true;
            }
        }
        if (drain)
        {
            System.Threading.Interlocked.Increment(ref DiagParallelFlushes);
            DrainPending();
        }
    }

    public static void OnMonitorUpdated(ref MonitorComponent monitor, CargoTraffic traffic, byte savedOperator)
    {
        if (savedOperator == 0 || traffic?.factory == null)
        {
            return;
        }

        monitor.spawnItemOperator = savedOperator;
        if (!ExchangeSaveData.IsEnabled(traffic.factory.planetId, monitor.entityId))
        {
            return;
        }

        if (savedOperator == 2)
        {
            ProcessConsume(ref monitor, traffic);
        }
        else if (savedOperator == 1)
        {
            lock (PendingGate)
            {
                PendingGenerates.Add(new PendingGenerate { Traffic = traffic, MonitorId = monitor.id });
                System.Threading.Interlocked.Increment(ref DiagQueued);
            }
        }
    }

    public static void EndMonitorTick(CargoTraffic traffic)
    {
        if (_insideLogicFrame)
        {
            return;
        }
        DrainPending();
    }

    public static void FlushAfterMonitorPass()
    {
        if (_insideLogicFrame)
        {
            DrainPending();
        }
    }

    private static void DrainPending()
    {
        PendingGenerate[] pending;
        lock (PendingGate)
        {
            if (PendingGenerates.Count == 0)
            {
                return;
            }
            pending = PendingGenerates.ToArray();
            PendingGenerates.Clear();
            System.Threading.Interlocked.Add(ref DiagDrained, pending.Length);
        }

        try
        {
            for (int i = 0; i < pending.Length; i++)
            {
                CargoTraffic traffic = pending[i].Traffic;
                int monitorId = pending[i].MonitorId;
                if (traffic?.monitorPool == null || traffic.factory == null ||
                    monitorId <= 0 || monitorId >= traffic.monitorPool.Length)
                {
                    continue;
                }

                ref MonitorComponent monitor = ref traffic.monitorPool[monitorId];
                if (monitor.id != monitorId || monitor.spawnItemOperator != 1)
                {
                    continue;
                }

                if (!ExchangeSaveData.IsEnabled(traffic.factory.planetId, monitor.entityId))
                {
                    continue;
                }

                ProcessGenerate(ref monitor, traffic);
            }
        }
        catch (Exception e)
        {
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: generation pass failed: " + e);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float GetPowerRatio(CargoTraffic traffic, int pcId)
    {
        PowerSystem power = traffic.factory.powerSystem;
        if (pcId <= 0 || pcId >= power.consumerPool.Length)
        {
            return 0f;
        }

        int networkId = power.consumerPool[pcId].networkId;
        if (networkId <= 0 || networkId >= power.netPool.Length)
        {
            return 0f;
        }

        PowerNetwork network = power.netPool[networkId];
        return network == null ? 0f : (float)network.consumerRatio;
    }

    internal static bool TryResolveBelt(MonitorComponent monitor, CargoTraffic traffic, out CargoPath path, out int center)
    {
        path = null;
        center = 0;
        int beltId = monitor.targetBeltId;
        if (beltId <= 0 || beltId >= traffic.beltPool.Length || traffic.beltPool[beltId].id != beltId)
        {
            return false;
        }

        BeltComponent belt = traffic.beltPool[beltId];
        int segPathId = belt.segPathId;
        if (segPathId <= 0 || traffic.pathPool == null || segPathId >= traffic.pathPool.Length)
        {
            return false;
        }

        path = traffic.GetCargoPath(segPathId);
        if (path == null)
        {
            return false;
        }

        center = belt.segIndex + belt.segPivotOffset + monitor.offset;
        return true;
    }

    private static void ProcessConsume(ref MonitorComponent monitor, CargoTraffic traffic)
    {
        float powerRatio = GetPowerRatio(traffic, monitor.pcId);
        if (powerRatio <= MinPowerRatio || !TryResolveBelt(monitor, traffic, out CargoPath path, out int center))
        {
            return;
        }

        int period = monitor.curPeriodTickCount;
        double ratePerTick = PointRules.RatePerTick(powerRatio, period, monitor.targetCargoBytes);
        if (ratePerTick <= 0.0)
        {
            return;
        }

        double cap = Math.Max(4.0, ratePerTick);
        monitor.spawnItemAccumulator = PointRules.AddAccumulator(monitor.spawnItemAccumulator, ratePerTick, cap);
        int want = (int)Math.Floor(monitor.spawnItemAccumulator + 1e-9);
        if (want <= 0)
        {
            return;
        }

        int begin = center - 10;
        if (begin < 0)
        {
            begin = 0;
        }
        int end = center;
        if (end > path.pathLength)
        {
            end = path.pathLength;
        }
        if (begin >= end)
        {
            return;
        }

        int removed = 0;
        int removedItemId = 0;
        long credit = 0L;
        bool all = monitor.cargoFilter == 0;

        lock (path.buffer)
        {
            for (int i = begin; i < end; i++)
            {
                if (path.buffer[i] < 246)
                {
                    continue;
                }

                int cargoIndex = i + 250 - path.buffer[i];
                int cargoId = path.GetCargoIdAtIndex(cargoIndex, 1);
                if (cargoId < 0 || cargoId >= path.cargoContainer.cargoPool.Length)
                {
                    break;
                }

                int itemId = path.cargoContainer.cargoPool[cargoId].item;
                byte stack = path.cargoContainer.cargoPool[cargoId].stack;
                if (!all && itemId != monitor.cargoFilter)
                {
                    i = cargoIndex + 5;
                    continue;
                }

                int take = Math.Min(want, stack);
                if (take >= stack)
                {
                    if (!path.RemoveCargoAtIndex(cargoIndex))
                    {
                        break;
                    }
                }
                else
                {
                    path.cargoContainer.cargoPool[cargoId].stack = (byte)(stack - take);
                }

                removed = take;
                removedItemId = itemId;
                credit = PointRules.CreditForRemoval(itemId, take);
                break;
            }
        }

        if (removed <= 0)
        {
            return;
        }

        monitor.spawnItemAccumulator -= removed;
        if (monitor.spawnItemAccumulator < 0.0)
        {
            monitor.spawnItemAccumulator = 0.0;
        }

        if (credit > 0L)
        {
            ExchangeSaveData.AddBalance(credit);
        }
        RegisterConsume(traffic.factory, removedItemId, removed);

        // The native measurement cache was filled before this postfix removal.
        // Clear references to the removed cargo so the next tick starts clean.
        monitor.lastCargoId = -1;
        monitor.formerCargoId = -1;
        monitor.lastCargoOffset = -1;
        monitor.lastCargoStack = 0;
    }

    private static void ProcessGenerate(ref MonitorComponent monitor, CargoTraffic traffic)
    {
        float powerRatio = GetPowerRatio(traffic, monitor.pcId);
        if (powerRatio <= MinPowerRatio)
        {
            return;
        }

        int itemId = monitor.cargoFilter;
        int unitPrice = PointRules.GetUnitPrice(itemId);
        if (itemId <= 0 || unitPrice <= 0)
        {
            return;
        }

        if (!TryResolveBelt(monitor, traffic, out CargoPath path, out int center))
        {
            return;
        }

        double ratePerTick = PointRules.RatePerTick(powerRatio, monitor.curPeriodTickCount, monitor.targetCargoBytes);
        if (ratePerTick <= 0.0)
        {
            return;
        }

        // Match the native sandbox generation cadence and stack handling while
        // charging points per actually inserted item. The batch ceiling scales
        // with belt speed and requested rate, so at 1800/min on a blue belt it is
        // 3; a normally running empty belt still gets one item every second tick
        // (single-stack), while an occupied belt can be topped up exactly as the
        // vanilla sandbox generator does.
        int beltSpeed = traffic.beltPool[monitor.targetBeltId].speed;
        int speedFactor = beltSpeed == 1 ? 10 : (beltSpeed == 2 ? 5 : 2);
        int maxBatch = (int)(ratePerTick * speedFactor + 0.99996);
        if (maxBatch < 1)
        {
            maxBatch = 1;
        }
        else if (maxBatch > 4)
        {
            maxBatch = 4;
        }

        monitor.spawnItemAccumulator += ratePerTick;
        double accumulatorCap = maxBatch + 0.99996;
        if (monitor.spawnItemAccumulator >= accumulatorCap)
        {
            monitor.spawnItemAccumulator = accumulatorCap;
        }

        int want = (int)(monitor.spawnItemAccumulator + 1e-8);
        if (want >= maxBatch)
        {
            want = maxBatch;
        }
        if (want <= 0)
        {
            return;
        }

        long affordable = ExchangeSaveData.Balance / unitPrice;
        if (affordable <= 0L)
        {
            return;
        }
        if (want > affordable)
        {
            want = (int)Math.Min(affordable, int.MaxValue);
        }
        if (want <= 0)
        {
            return;
        }

        int index = center + 10;
        if (index < 4 || index >= path.pathLength)
        {
            return;
        }

        int inserted = 0;
        lock (path.buffer)
        {
            int atIndex = path.QueryItemAtIndex(index, out byte stack, out _);
            if (atIndex == itemId && stack > 0)
            {
                // On an already occupied belt, top up a matching stack toward
                // the vanilla per-slot cap (4). On an empty blue belt the item
                // is inserted alone in each free slot, preserving single-stack
                // output at the 1800/min preset.
                int room = 4 - stack;
                if (room > 0)
                {
                    int add = Math.Min(want, Math.Min(room, 255 - stack));
                    if (add > 0)
                    {
                        int cargoId = path.GetCargoIdAtIndex(index, 10);
                        if (cargoId >= 0 && cargoId < path.cargoContainer.cargoPool.Length)
                        {
                            path.cargoContainer.cargoPool[cargoId].stack += (byte)add;
                            inserted = add;
                        }
                    }
                }
            }
            else if (path.TryInsertItem(index, itemId, (byte)want, 0))
            {
                inserted = want;
            }
        }

        if (inserted <= 0)
        {
            return;
        }

        long cost = (long)inserted * unitPrice;
        if (!ExchangeSaveData.TrySpend(cost))
        {
            // The balance was checked above on the same main thread; this is only a guard.
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: debit guard tripped after insertion.");
            return;
        }
        RegisterProduce(traffic.factory, itemId, inserted);

        monitor.spawnItemAccumulator -= inserted;
        if (monitor.spawnItemAccumulator < 0.0)
        {
            monitor.spawnItemAccumulator = 0.0;
        }
    }

    private static void RegisterProduce(PlanetFactory factory, int itemId, int count)
    {
        RegisterStat(factory, itemId, count, true);
    }

    private static void RegisterConsume(PlanetFactory factory, int itemId, int count)
    {
        RegisterStat(factory, itemId, count, false);
    }

    /// <summary>
    /// Same destination registers used by vanilla factories and DarkFogWorkshop:
    /// Product/Consume statistics are per-factory arrays consumed by the statistics panel.
    /// </summary>
    private static void RegisterStat(PlanetFactory factory, int itemId, int count, bool produce)
    {
        if (factory == null || itemId <= 0 || count <= 0)
        {
            return;
        }

        try
        {
            ProductionStatistics production = GameMain.statistics != null ? GameMain.statistics.production : null;
            FactoryProductionStat[] pool = production != null ? production.factoryStatPool : null;
            if (pool == null || factory.index < 0 || factory.index >= pool.Length)
            {
                return;
            }

            FactoryProductionStat stat = pool[factory.index];
            if (stat == null)
            {
                return;
            }

            int[] register = produce ? stat.productRegister : stat.consumeRegister;
            if (register == null || itemId >= register.Length)
            {
                return;
            }

            lock (register)
            {
                register[itemId] += count;
            }
        }
        catch (Exception e)
        {
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: statistics write failed: " + e.Message);
        }
    }
}
