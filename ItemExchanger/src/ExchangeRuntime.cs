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
    private struct PendingGenerate
    {
        public CargoTraffic Traffic;
        public int MonitorId;
        public int EntityId;
        public int Session;
    }

    private static List<PendingGenerate> PendingGenerates = new List<PendingGenerate>(64);
    private static List<PendingGenerate> _spare = new List<PendingGenerate>(64);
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

    internal static void NormalizeCycle(ref MonitorComponent monitor)
    {
        int oldTicks = monitor.curPeriodTickCount;
        if (oldTicks == MonitorExchangeCycle.FixedTicks) return;

        // The native setter rebuilds the sample buffers and resets the accumulator.
        // Stage both changes so a throwing setter cannot leave the live component
        // partly migrated (or make the postfix settle against half-updated data).
        MonitorComponent normalized = monitor;
        normalized.SetPeriodTickCount(MonitorExchangeCycle.FixedTicks);
        normalized.SetTargetCargoBytes(MonitorExchangeCycle.RescaleTargetBytes(oldTicks, monitor.targetCargoBytes));
        monitor = normalized;
    }

    public static void OnMonitorUpdated(ref MonitorComponent monitor, CargoTraffic traffic, byte savedOperator)
    {
        if (!MonitorExchangeCycle.IsActive(true, savedOperator) || traffic?.factory == null ||
            monitor.curPeriodTickCount != MonitorExchangeCycle.FixedTicks)
        {
            return;
        }

        int session = ExchangeSaveData.Session;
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
                PendingGenerates.Add(new PendingGenerate { Traffic = traffic, MonitorId = monitor.id,
                    EntityId = monitor.entityId, Session = session });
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
        List<PendingGenerate> pending;
        lock (PendingGate)
        {
            if (PendingGenerates.Count == 0)
            {
                return;
            }
            pending = PendingGenerates;
            PendingGenerates = _spare ?? new List<PendingGenerate>(64);
            _spare = null;
            System.Threading.Interlocked.Add(ref DiagDrained, pending.Count);
        }

        try
        {
            for (int i = 0; i < pending.Count; i++)
            {
                PendingGenerate entry = pending[i];
                CargoTraffic traffic = entry.Traffic;
                int monitorId = entry.MonitorId;
                if (traffic?.monitorPool == null || traffic.factory == null ||
                    monitorId <= 0 || monitorId >= traffic.monitorPool.Length)
                {
                    continue;
                }

                ref MonitorComponent monitor = ref traffic.monitorPool[monitorId];
                if (monitor.id != monitorId || monitor.entityId != entry.EntityId ||
                    monitor.spawnItemOperator != 1 || monitor.curPeriodTickCount != MonitorExchangeCycle.FixedTicks ||
                    entry.Session != ExchangeSaveData.Session)
                {
                    continue;
                }

                if (!ExchangeSaveData.IsEnabled(traffic.factory.planetId, monitor.entityId))
                {
                    continue;
                }

                try
                {
                    ProcessGenerate(ref monitor, traffic, entry.Session);
                }
                catch (Exception e)
                {
                    ItemExchangerPlugin.Log?.LogWarning($"ItemExchanger: generator {monitorId} failed: {e.Message}");
                }
            }
        }
        finally
        {
            pending.Clear();
            lock (PendingGate) _spare = pending;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float GetPowerRatio(CargoTraffic traffic, int pcId)
    {
        PowerSystem power = traffic?.factory?.powerSystem;
        if (power?.consumerPool == null || power.netPool == null || pcId <= 0 || pcId >= power.consumerPool.Length)
        {
            return 0f;
        }

        int networkId = power.consumerPool[pcId].networkId;
        if (networkId <= 0 || networkId >= power.netPool.Length)
        {
            return 0f;
        }

        PowerNetwork network = power.netPool[networkId];
        float ratio = network == null ? 0f : (float)network.consumerRatio;
        return ratio > 0f && !float.IsInfinity(ratio) ? ratio : 0f;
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
        if (powerRatio <= PointRules.MinPowerRatio || !TryResolveBelt(monitor, traffic, out CargoPath path, out int center))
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
                    ref Cargo cargo = ref path.cargoContainer.cargoPool[cargoId];
                    cargo.inc = PointRules.RemainingInc(stack, cargo.inc, take);
                    cargo.stack = (byte)(stack - take);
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

    private static void ProcessGenerate(ref MonitorComponent monitor, CargoTraffic traffic, int session)
    {
        float powerRatio = GetPowerRatio(traffic, monitor.pcId);
        if (powerRatio <= PointRules.MinPowerRatio)
        {
            return;
        }

        int itemId = monitor.cargoFilter;
        if (itemId <= 0 || PointRules.GetUnitPrice(itemId) <= 0)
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

        int beltSpeed = traffic.beltPool[monitor.targetBeltId].speed;
        int want = PointRules.GenerationBatch(ref monitor.spawnItemAccumulator, ratePerTick, beltSpeed);
        if (want <= 0)
        {
            return;
        }

        int index = center + 10;
        if (index < 4 || index >= path.pathLength)
        {
            return;
        }

        // The byte is only a hint to avoid a locked probe on clear belt cells.
        // A full slot must be confirmed by the game's locked cargo query.
        // Non-full paths still use Deliver and Insert's locked recheck.
        if (path.buffer[index] != 0 &&
            path.QueryItemAtIndex(index, out byte existingStack, out _) == itemId &&
            existingStack >= BeltTarget.MaxStack)
        {
            return;
        }

        var belt = new BeltTarget { Path = path, Index = index, ItemId = itemId };
        long key = ExchangeSaveData.MakeKey(traffic.factory.planetId, monitor.entityId);
        int inserted = ExchangeSaveData.Deliver(session, key, itemId, want, ref belt);
        if (inserted <= 0) return;
        RegisterProduce(traffic.factory, itemId, inserted);

        monitor.spawnItemAccumulator -= inserted;
        if (monitor.spawnItemAccumulator < 0.0)
        {
            monitor.spawnItemAccumulator = 0.0;
        }
    }

    private struct BeltTarget : IExchangeTarget
    {
        public const int MaxStack = 4;
        public CargoPath Path;
        public int Index, ItemId;

        public void Insert(int quantity, ref int received)
        {
            lock (Path.buffer)
            {
                // Match QueryItemAtIndex: only inspect a cargo ID on an occupied
                // cell. It uses the same 10-byte native search as GetCargoIdAtIndex.
                if (Path.buffer[Index] != 0)
                {
                    int id = Path.GetCargoIdAtIndex(Index, CargoPath.kCargoLength);
                    Cargo[] pool = Path.cargoContainer.cargoPool;
                    if ((uint)id >= (uint)pool.Length) return;
                    ref Cargo cargo = ref pool[id];
                    if (cargo.item == ItemId && cargo.stack > 0)
                    {
                        int add = Math.Min(quantity, MaxStack - cargo.stack);
                        if (add <= 0) return;
                        cargo.stack += (byte)add;
                        received = add;
                        return;
                    }
                }
                if (Path.TryInsertItem(Index, ItemId, (byte)quantity, 0)) received = quantity;
            }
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
