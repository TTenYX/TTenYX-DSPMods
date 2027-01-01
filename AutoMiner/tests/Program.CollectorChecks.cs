using System;
using System.Linq;
using AutoMiner;
using Mono.Cecil;

internal static partial class Program
{
    private static void CheckCollectorResources()
    {
        const int hydrogen = 1120, deuterium = 1121, fireIce = 1011, collector = 2105;
        var gas = Record<PlanetData>();
        gas.type = EPlanetType.Gas;
        gas.loaded = gas.factoryLoaded = true;
        gas.gasTotalHeat = 100;
        gas.gasItems = new[] { hydrogen, deuterium, hydrogen, 0, fireIce };
        gas.gasSpeeds = new[] { 1.25f, 0.25f, 99f };
        var factory = gas.factory = Record<PlanetFactory>();
        factory.entityPool = new EntityData[8];
        factory.prebuildPool = new PrebuildData[6];
        factory.prebuildPool[1] = new PrebuildData { id = 1, protoId = collector };
        factory.prebuildPool[2] = new PrebuildData { id = 2, protoId = collector, itemRequired = 1 };
        factory.prebuildPool[3] = new PrebuildData { id = 9, protoId = collector };
        factory.prebuildPool[4] = new PrebuildData { id = 4, protoId = 2104 };
        factory.prebuildCursor = 100;
        var transport = factory.transport = Record<PlanetTransport>();
        transport.collectorsWorkCost = 20;
        transport.stationCursor = 100;
        transport.stationPool = new StationComponent[8];
        Station(1, true, new[] { hydrogen, deuterium }, new[] { 0.1f, 0.025f },
            Store(hydrogen, 1000, 1000), Store(deuterium, 50, 1000));
        Station(2, true, new[] { deuterium, hydrogen }, new[] { 0.05f, 0.2f },
            Store(deuterium, 1000, 1000), Store(hydrogen, 20, 1000));
        Station(3, true, new[] { deuterium, deuterium }, new[] { 0.01f },
            Store(deuterium, 100, 100), Store(deuterium, 5, 100)); // Even with duplicate slots count one station, and mark full only if all its slots are full.
        Station(4, false, new[] { hydrogen }, new[] { 99f }, Store(hydrogen, 999, 1000));
        Station(5, true, new[] { hydrogen }, new[] { 99f }, Store(hydrogen, 999, 1000));
        factory.entityPool[5].stationId = 6; // Invalid backlink; not a real built collector.
        Station(6, true, new[] { hydrogen }, new[] { 99f }, Store(hydrogen, 999, 1000));
        transport.stationPool[6].id = 7; // Recycled/mismatched slot.
        Station(7, true, new[] { hydrogen }, new[] { 99f }, Store(deuterium, 999, 1000)); // A malformed pair does not count as either resource.

        var snapshot = CollectorCensus.Read(gas, 2f, id => id == collector);
        Expect(snapshot.Built == 4 && snapshot.Pending == 2, "Count finished linked orbital stations separately from valid funded and unfunded collector ghosts");
        Expect(snapshot.Resources.Select(r => r.ItemId).SequenceEqual(new[] { hydrogen, deuterium, fireIce }),
            "Gas resources use native item ids and order, ignoring duplicates and invalid ids");
        var h = snapshot.Resources[0];
        var d = snapshot.Resources[1];
        Expect(h.BasePerSecond == 1.25 && h.Collectors == 2 && h.FullCollectors == 1 && h.Stored == 1020 && h.Capacity == 2000,
            "Read actual hydrogen storage including non-supply slots; full warehouses remain visible");
        Expect(d.BasePerSecond == 0.25 && d.Collectors == 3 && d.FullCollectors == 1 && d.Stored == 1155 && d.Capacity == 2200,
            "Match each station's resource slots by item id, deduplicate stations and count only completely full collectors for that resource");
        Expect(Math.Abs(h.TheoreticalPerMinute - 2430) < 0.001 && Math.Abs(d.TheoreticalPerMinute - 688.5) < 0.001,
            "Use per-tick rates with the native thermal mining-upgrade multiplier even for storage-full stations; do not count pending collectors");
        var f = snapshot.Resources[2];
        Expect(f.BasePerSecond == 0 && f.Collectors == 0 && f.Capacity == 0 && f.TheoreticalPerMinute == 0,
            "Missing optional rate array entries or no collectors still leave the resource visible without fabricated production");
        Expect(CollectorCensus.SpeedScale(100, 20, 1) == 1 && CollectorCensus.SpeedScale(20, 20, 5) == 1 && CollectorCensus.SpeedScale(100, 20, 0) == 0,
            "Honor the native low-heat scale fallback and avoid negative throughput");
        transport.stationPool = null;
        Expect(CollectorCensus.Read(gas, 1, id => id == collector).Resources.All(r => r.Collectors == 0),
            "Uninitialized transport cannot leak old data or hide the planet's resources");
        gas.type = EPlanetType.Desert;
        Expect(ReferenceEquals(CollectorCensus.Read(gas, 1, id => id == collector), CollectorCensus.Empty), "Only a loaded gas giant is scanned");

        var filter = new CollectorFilter();
        filter.Reconcile(snapshot.Resources, true);
        Expect(filter.All && filter.SelectedCount == 3 && filter.Includes(fireIce), "Entering a gas giant starts with all of its resources selected");
        Expect(filter.Toggle(hydrogen) && !filter.Includes(hydrogen) && !filter.Toggle(8) && filter.SelectedCount == 2,
            "Click a known resource to hide it; unknown ids cannot become selected");
        filter.Reconcile(snapshot.Resources, false);
        Expect(!filter.Includes(hydrogen) && filter.Includes(deuterium), "Periodic snapshots never reselect an unchecked resource");
        filter.Reconcile(new[] { h, f }, false);
        Expect(!filter.Includes(deuterium) && filter.SelectedCount == 1 && filter.AvailableCount == 2, "Unavailable resource selections are cleared");
        filter.Reconcile(snapshot.Resources, true);
        Expect(filter.Toggle(0) && filter.SelectedCount == 0 && filter.Toggle(0) && filter.All,
            "ALL clears a complete selection and restores the whole catalog when filtering");
        var grid = new BatchPanelLayout(BatchPanelLayout.GasWidth, 3, 10, isGas: true);
        Expect(BatchPanelLayout.GasNameEnd < BatchPanelLayout.GasBaseX && BatchPanelLayout.GasBaseEnd < BatchPanelLayout.GasCollectorsX &&
            BatchPanelLayout.GasCollectorsEnd < BatchPanelLayout.GasFullX && BatchPanelLayout.GasFullEnd < BatchPanelLayout.GasStockX &&
            BatchPanelLayout.GasStockEnd < BatchPanelLayout.GasRateX && BatchPanelLayout.GasRateEnd < grid.InnerWidth - BatchPanelLayout.DepositScrollbarSpace &&
            grid.DepositContentHeight(0) == grid.DepositContentHeight(3), "Collector columns fit and selecting no gas rows preserves the fixed viewport");

        using var module = ModuleDefinition.ReadModule(typeof(CollectorFilter).Assembly.Location);
        var plugin = module.GetType("AutoMiner.AutoMinerPlugin");
        var start = plugin.Methods.Where(m => m.Name == "StartPlanetBatch").SelectMany(m => m.Body.Instructions);
        Expect(!start.Any(i => i.Operand is MemberReference r && r.DeclaringType?.FullName == typeof(CollectorFilter).FullName),
            "Gas selection cannot filter or rewrite the native collector placement plan");

        void Station(int slot, bool orbital, int[] ids, float[] rates, params StationStore[] storage)
        {
            factory.entityPool[slot] = new EntityData { id = slot, stationId = slot, protoId = collector };
            transport.stationPool[slot] = new StationComponent
            {
                id = slot, entityId = slot, isCollector = orbital, collectionIds = ids, collectionPerTick = rates, storage = storage
            };
        }
    }

    private static StationStore Store(int id, int count, int max) => new() { itemId = id, count = count, max = max };
}
