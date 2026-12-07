using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutoMiner;

internal readonly struct DepositMining
{
    internal readonly int Small, Large, Oil;
    internal readonly double PerMinute;

    internal DepositMining(int small, int large, int oil, double perMinute) =>
        (Small, Large, Oil, PerMinute) = (small, large, oil, perMinute);
}

internal readonly struct DepositRow
{
    internal DepositRow(EVeinType type, int group, int total, int covered, int bindings, Vector3 position,
        DepositMining mining, DepositMining typeMining)
        => (Type, Group, Total, Covered, Bindings, Position, Mining, TypeMining) = (type, group, total, covered, bindings, position, mining, typeMining);

    public EVeinType Type { get; }
    public int Group { get; }
    public int Total { get; }
    public int Covered { get; }
    public int Bindings { get; }
    internal DepositMining Mining { get; }
    internal DepositMining TypeMining { get; }
    // Planet-local terrain target, or zero if no usable direction/radius was available.
    public Vector3 Position { get; }
}

internal static class DepositCensus
{
    // Read synchronously on the main thread after factory work has settled.
    internal static DepositRow[] Read(PlanetFactory factory, double miningSpeedScale)
    {
        var veins = factory?.veinPool;
        if (veins == null) return Array.Empty<DepositRow>();
        var end = Math.Min(factory.veinCursor, veins.Length);
        var groups = new Dictionary<(EVeinType Type, int Group), Cluster>();

        for (var id = 1; id < end; ++id)
        {
            ref var vein = ref veins[id];
            if (!IsLive(vein, id)) continue;
            var key = (vein.type, (int)vein.groupIndex);
            if (!groups.TryGetValue(key, out var cluster)) groups.Add(key, cluster = new Cluster());
            ++cluster.Total;
            // Burial only changes depth. Average unit directions so buried nodes
            // contribute equally, and use terrain height rather than mine depth.
            var square = vein.pos.sqrMagnitude;
            if (!(square > 0f) || float.IsInfinity(square)) continue;
            var direction = vein.pos.normalized;
            cluster.DirectionSum += direction;
            if (cluster.FirstDirection.sqrMagnitude == 0f) cluster.FirstDirection = direction;
        }

        if (groups.Count == 0) return Array.Empty<DepositRow>();
        var totals = new Dictionary<EVeinType, MiningTally>();
        CountBindings(factory, veins, end, groups, totals, miningSpeedScale);
        var planet = factory.planet;
        var radius = planet?.realRadius ?? 0f;
        var data = planet?.data;
        if (!HasTerrain(data)) data = null;
        var rows = new DepositRow[groups.Count];
        var row = 0;
        foreach (var entry in groups)
        {
            var cluster = entry.Value;
            var direction = cluster.DirectionSum.normalized;
            if (direction.sqrMagnitude == 0f) direction = cluster.FirstDirection;
            totals.TryGetValue(entry.Key.Type, out var typeTotal);
            rows[row++] = new DepositRow(entry.Key.Type, entry.Key.Group, cluster.Total, cluster.Covered,
                cluster.Bindings, SurfaceTarget(direction, radius, data), cluster.Mining.Snapshot, typeTotal.Snapshot);
        }
        Array.Sort(rows, (left, right) => left.Type != right.Type
            ? ((int)left.Type).CompareTo((int)right.Type) : left.Group.CompareTo(right.Group));
        return rows;
    }

    private static bool IsLive(in VeinData vein, int slot) => vein.id == slot && vein.amount > 0 &&
        vein.groupIndex > 0 && MineralFilter.IsTypeId((int)vein.type);

    private static void CountBindings(PlanetFactory factory, VeinData[] veins, int veinEnd,
        Dictionary<(EVeinType, int), Cluster> groups, Dictionary<EVeinType, MiningTally> totals, double miningSpeedScale)
    {
        var system = factory.factorySystem;
        var miners = system?.minerPool;
        var entities = factory.entityPool;
        if (miners == null || entities == null || veinEnd <= 1) return;
        var minerEnd = Math.Min(system.minerCursor, miners.Length);
        var entityEnd = Math.Min(factory.entityCursor, entities.Length);
        int[] lastMinerByVein = null;
        for (var slot = 1; slot < minerEnd; ++slot)
        {
            ref var miner = ref miners[slot];
            var oil = miner.type == EMinerType.Oil;
            var ids = miner.veins;
            var entityId = miner.entityId;
            if (miner.id != slot || (!oil && miner.type != EMinerType.Vein) || entityId <= 0 || entityId >= entityEnd ||
                ids == null || miner.veinCount <= 0 || miner.veinCount > ids.Length) continue;

            ref var entity = ref entities[entityId];
            if (entity.id != entityId || entity.minerId != slot || (oil
                ? entity.protoId != ItemProto.kOilMinerId
                : entity.protoId != ItemProto.kVeinMinerId && entity.protoId != ItemProto.kAdvancedVeinMinerId)) continue;

            // Only built entities have the reciprocal entity/miner link. The
            // component's active entries are not limited to the four display slots.
            var rate = TheoreticalPerBinding(miner.period, miner.speed, miningSpeedScale);
            for (var index = 0; index < miner.veinCount; ++index)
            {
                var id = ids[index];
                if (id <= 0 || id >= veinEnd || !IsLive(veins[id], id) || (veins[id].type == EVeinType.Oil) != oil) continue;
                lastMinerByVein ??= new int[veinEnd];
                if (lastMinerByVein[id] == slot) continue;
                ref var vein = ref veins[id];
                var cluster = groups[(vein.type, vein.groupIndex)];
                if (lastMinerByVein[id] == 0) ++cluster.Covered;
                lastMinerByVein[id] = slot;
                ++cluster.Bindings;
                var perMinute = oil ? (index == 0 ? rate * vein.amount * VeinData.oilSpeedMultiplier : 0) : rate;
                cluster.Mining.Add(slot, entity.protoId, perMinute);
                totals.TryGetValue(vein.type, out var typeTotal);
                typeTotal.Add(slot, entity.protoId, perMinute);
                totals[vein.type] = typeTotal;
            }
        }
    }

    // Same speed / period / tech factor as vanilla production-reference stats, in items per minute.
    // No buffer/energy damper: this is the ceiling at the miner's current speed setting.
    internal static double TheoreticalPerBinding(int period, int speed, double miningSpeedScale) =>
        period > 0 && speed > 0 && miningSpeedScale > 0 && !double.IsInfinity(miningSpeedScale)
            ? 3600.0 / period * speed * miningSpeedScale : 0;

    private static bool HasTerrain(PlanetRawData data)
    {
        if (data == null || data.precision <= 0 || data.indexMapDataLength <= 0) return false;
        var length = data.dataLength;
        return data.indexMap?.Length >= data.indexMapDataLength &&
            data.heightData?.Length >= length && data.vertices?.Length >= length;
    }

    private static Vector3 SurfaceTarget(Vector3 direction, float radius, PlanetRawData data)
    {
        if (direction.sqrMagnitude == 0f || !(radius > 0f) || float.IsInfinity(radius)) return Vector3.zero;
        if (data != null)
        {
            var height = data.modData?.Length >= data.dataLength / 2
                ? data.QueryModifiedHeight(direction) : data.QueryHeight(direction);
            if (height > 0f && !float.IsInfinity(height)) radius = height;
        }
        return direction * radius;
    }

    private sealed class Cluster
    {
        internal int Total, Covered, Bindings;
        internal Vector3 DirectionSum, FirstDirection;
        internal MiningTally Mining;
    }

    private struct MiningTally
    {
        private int lastMiner, small, large, oil;
        private double perMinute;
        internal DepositMining Snapshot => new(small, large, oil, perMinute);

        internal void Add(int miner, int protoId, double rate)
        {
            perMinute += rate;
            if (lastMiner == miner) return;
            lastMiner = miner;
            if (protoId == ItemProto.kVeinMinerId) ++small;
            else if (protoId == ItemProto.kAdvancedVeinMinerId) ++large;
            else if (protoId == ItemProto.kOilMinerId) ++oil;
        }
    }
}
