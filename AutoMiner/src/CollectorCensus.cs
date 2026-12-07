using System;
using System.Collections.Generic;

namespace AutoMiner;

internal readonly struct CollectorResource
{
    internal readonly int ItemId, Collectors, FullCollectors;
    internal readonly double BasePerSecond, TheoreticalPerMinute;
    internal readonly long Stored, Capacity;

    internal CollectorResource(int itemId, double basePerSecond, int collectors, int fullCollectors, long stored, long capacity, double perMinute) =>
        (ItemId, BasePerSecond, Collectors, FullCollectors, Stored, Capacity, TheoreticalPerMinute) =
        (itemId, basePerSecond, collectors, fullCollectors, stored, capacity, perMinute);
}

// Read the local planet's native station state, not its planned equator slots or
// the global production counters (which also include hand collection and other factories).
internal sealed class CollectorCensus
{
    internal static readonly CollectorCensus Empty = new(Array.Empty<CollectorResource>(), 0, 0);
    internal readonly CollectorResource[] Resources;
    internal readonly int Built, Pending;

    private CollectorCensus(CollectorResource[] resources, int built, int pending) =>
        (Resources, Built, Pending) = (resources, built, pending);

    internal static CollectorCensus Read(PlanetData planet, float miningSpeedScale, Func<int, bool> isCollectorItem)
    {
        if (!CollectorWork.CanCollect(planet)) return Empty;
        var factory = planet.factory;
        var transport = factory.transport;
        var scale = SpeedScale(planet.gasTotalHeat, transport?.collectorsWorkCost ?? 0d, miningSpeedScale);
        var totals = new List<ResourceTotal>(planet.gasItems.Length);
        var byItem = new Dictionary<int, ResourceTotal>();
        for (var i = 0; i < planet.gasItems.Length; ++i)
        {
            var id = planet.gasItems[i];
            if (id <= 0 || byItem.ContainsKey(id)) continue;
            var rate = planet.gasSpeeds != null && i < planet.gasSpeeds.Length ? Positive(planet.gasSpeeds[i]) : 0d;
            var total = new ResourceTotal(id, rate);
            byItem.Add(id, total);
            totals.Add(total);
        }

        var built = 0;
        var pool = transport?.stationPool;
        var entities = factory.entityPool;
        if (pool != null && entities != null)
            for (var slot = 1; slot < Math.Min(transport.stationCursor, pool.Length); ++slot)
            {
                var station = pool[slot];
                if (station == null || station.id != slot || !station.isCollector) continue;
                var entityId = station.entityId;
                if (entityId <= 0 || entityId >= entities.Length || entities[entityId].id != entityId || entities[entityId].stationId != slot) continue;
                ++built;
                var storage = station.storage;
                var ids = station.collectionIds;
                var rates = station.collectionPerTick;
                if (storage == null || ids == null) continue;
                for (var index = 0; index < Math.Min(storage.Length, ids.Length); ++index)
                {
                    var store = storage[index];
                    var id = ids[index];
                    if (store.itemId != id || !byItem.TryGetValue(id, out var total)) continue;
                    total.Add(slot, store.count, store.max, rates != null && index < rates.Length ? Positive(rates[index]) * scale * 3600d : 0d);
                }
            }

        var pending = 0;
        var prebuilds = factory.prebuildPool;
        if (prebuilds != null)
            for (var i = 1; i < Math.Min(factory.prebuildCursor, prebuilds.Length); ++i)
                if (prebuilds[i].id == i && isCollectorItem(prebuilds[i].protoId)) ++pending;
        var resources = new CollectorResource[totals.Count];
        for (var i = 0; i < resources.Length; ++i) resources[i] = totals[i].Finish();
        return new CollectorCensus(resources, built, pending);
    }

    // Same fixed collection-energy deduction as PlanetTransport.GameTick. Station
    // collectionPerTick already includes its base multiplier and energy cost.
    internal static double SpeedScale(double heat, double workCost, float miningSpeedScale) => heat - workCost <= 0d
        ? 1d : Positive((float)((miningSpeedScale * heat - workCost) / (heat - workCost)));

    private static double Positive(float value) => value > 0f && float.IsFinite(value) ? value : 0d;

    private sealed class ResourceTotal
    {
        private readonly int itemId;
        private readonly double basePerSecond;
        private int lastStation, collectors, fullCollectors;
        private bool lastFull;
        private long stored, capacity;
        private double perMinute;

        internal ResourceTotal(int itemId, double basePerSecond) => (this.itemId, this.basePerSecond) = (itemId, basePerSecond);

        internal void Add(int station, int count, int max, double rate)
        {
            var full = count >= max;
            if (station != lastStation)
            {
                lastStation = station;
                lastFull = full;
                ++collectors;
                if (full) ++fullCollectors;
            }
            else if (lastFull && !full)
            {
                lastFull = false;
                --fullCollectors;
            }
            stored += Math.Max(0, count);
            capacity += Math.Max(0, max);
            perMinute += rate; // Theoretical: stock saturation affects the full count, not this total.
        }

        internal CollectorResource Finish() => new(itemId, basePerSecond, collectors, fullCollectors, stored, capacity, perMinute);
    }
}
