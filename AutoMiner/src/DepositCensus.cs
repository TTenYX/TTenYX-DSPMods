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

internal enum DepositNodeState : byte
{
    Uncovered = 0,
    Pending = 1,
    Built = 2
}

internal enum DepositMinerKind : byte
{
    Small = 0,
    Large = 1,
    Oil = 2
}

internal readonly struct DepositNode
{
    internal DepositNode(int veinId, Vector2 local, DepositNodeState state) =>
        (VeinId, Local, State) = (veinId, local, state);

    internal readonly int VeinId;
    internal readonly Vector2 Local;
    internal readonly DepositNodeState State;
}

internal readonly struct DepositMiner
{
    internal DepositMiner(DepositMinerKind kind, bool built, bool funded, int boundNodes, Vector2 local)
        : this(kind, built, funded, boundNodes, local, default, default, 0) { }

    internal DepositMiner(DepositMinerKind kind, bool built, bool funded, int boundNodes, Vector2 local,
        Vector3 worldPosition, Quaternion worldRotation, int modelIndex) =>
        (Kind, Built, Funded, BoundNodes, Local, WorldPosition, WorldRotation, ModelIndex) =
        (kind, built, funded, boundNodes, local, worldPosition, worldRotation, modelIndex);

    internal readonly DepositMinerKind Kind;
    internal readonly bool Built;
    internal readonly bool Funded;
    internal readonly int BoundNodes;
    internal readonly Vector2 Local;
    // Planet-local coordinates, in the same space as the original build Pose.
    internal readonly Vector3 WorldPosition;
    internal readonly Quaternion WorldRotation;
    internal readonly int ModelIndex;
}

internal readonly struct DepositRow
{
    internal DepositRow(EVeinType type, int group, int total, int covered, int bindings, Vector3 position,
        DepositMining mining, DepositMining typeMining, DepositNode[] nodes = null, DepositMiner[] miners = null)
        : this(type, group, total, covered, bindings, position, mining, typeMining, nodes, miners, default) { }

    internal DepositRow(EVeinType type, int group, int total, int covered, int bindings, Vector3 position,
        DepositMining mining, DepositMining typeMining, DepositNode[] nodes, DepositMiner[] miners, DepositProjection projection)
    {
        (Type, Group, Total, Covered, Bindings, Position, Mining, TypeMining) =
            (type, group, total, covered, bindings, position, mining, typeMining);
        Nodes = nodes ?? Array.Empty<DepositNode>();
        Miners = miners ?? Array.Empty<DepositMiner>();
        Projection = projection;
        var pending = 0;
        for (var i = 0; i < Nodes.Length; ++i)
            if (Nodes[i].State == DepositNodeState.Pending) ++pending;
        PendingCovered = pending;
    }

    public EVeinType Type { get; }
    public int Group { get; }
    public int Total { get; }
    public int Covered { get; }
    public int Bindings { get; }
    internal DepositMining Mining { get; }
    internal DepositMining TypeMining { get; }
    // Planet-local terrain target, or zero if no usable direction/radius was available.
    public Vector3 Position { get; }
    internal DepositNode[] Nodes { get; }
    internal DepositMiner[] Miners { get; }
    internal DepositProjection Projection { get; }
    internal int PendingCovered { get; }
    internal int Uncovered => Total - Covered - PendingCovered;
}

internal static class DepositCensus
{
    // Read synchronously on the main thread after factory work has settled.
    internal static DepositRow[] Read(PlanetFactory factory, double miningSpeedScale, HashSet<EVeinType> visible = null)
    {
        var veins = factory?.veinPool;
        if (veins == null) return Array.Empty<DepositRow>();
        var planet = factory.planet;
        var end = Math.Min(factory.veinCursor, veins.Length);
        var groups = new Dictionary<(EVeinType Type, int Group), Cluster>();
        var nodeByVein = new Dictionary<int, NodeRef>(Math.Max(0, end - 1));

        for (var id = 1; id < end; ++id)
        {
            ref var vein = ref veins[id];
            // Construction availability is narrower than the list, which also
            // shows buried groups. Preserve both predicates in one pool walk.
            if (visible != null && planet != null && !visible.Contains(vein.type) &&
                WorldOps.TryVein(factory, id, out var candidate) && WorldOps.Visible(planet, candidate)) visible.Add(candidate.type);
            if (!IsLive(vein, id)) continue;
            var key = (vein.type, (int)vein.groupIndex);
            if (!groups.TryGetValue(key, out var cluster)) groups.Add(key, cluster = new Cluster(key.Item1, key.Item2));
            ++cluster.Total;
            // Burial only changes depth. Average unit directions so buried nodes
            // contribute equally, and use terrain height rather than mine depth.
            var square = vein.pos.sqrMagnitude;
            if (!(square > 0f) || float.IsInfinity(square)) continue;
            var direction = vein.pos.normalized;
            cluster.DirectionSum += direction;
            if (cluster.FirstDirection.sqrMagnitude == 0f) cluster.FirstDirection = direction;
            var index = cluster.Nodes.Count;
            cluster.Nodes.Add(new NodeBuilder(id, direction));
            nodeByVein[id] = new NodeRef(cluster, index);
        }

        if (groups.Count == 0) return Array.Empty<DepositRow>();
        var radius = planet?.realRadius ?? 0f;
        if (!(radius > 0f) || float.IsInfinity(radius)) radius = 200f;
        foreach (var cluster in groups.Values) cluster.PrepareProjection(radius);
        var totals = new Dictionary<EVeinType, MiningTally>();
        CountBindings(factory, veins, end, groups, nodeByVein, totals, miningSpeedScale);
        CountPending(factory, groups, nodeByVein);
        var data = planet?.data;
        if (!HasTerrain(data)) data = null;
        var rows = new DepositRow[groups.Count];
        var row = 0;
        foreach (var entry in groups)
        {
            var cluster = entry.Value;
            cluster.SortMiners();
            var direction = cluster.DirectionSum.normalized;
            if (direction.sqrMagnitude == 0f) direction = cluster.FirstDirection;
            totals.TryGetValue(entry.Key.Type, out var typeTotal);
            rows[row++] = new DepositRow(entry.Key.Type, entry.Key.Group, cluster.Total, cluster.Covered,
                cluster.Bindings, SurfaceTarget(direction, radius, data), cluster.Mining.Snapshot, typeTotal.Snapshot,
                cluster.ToNodes(), cluster.Miners.ToArray(), cluster.Projection);
        }
        Array.Sort(rows, (left, right) => left.Type != right.Type
            ? ((int)left.Type).CompareTo((int)right.Type) : left.Group.CompareTo(right.Group));
        return rows;
    }

    private static bool IsLive(in VeinData vein, int slot) => vein.id == slot && vein.amount > 0 &&
        vein.groupIndex > 0 && MineralFilter.IsTypeId((int)vein.type);

    private static void CountBindings(PlanetFactory factory, VeinData[] veins, int veinEnd,
        Dictionary<(EVeinType, int), Cluster> groups, Dictionary<int, NodeRef> nodeByVein,
        Dictionary<EVeinType, MiningTally> totals, double miningSpeedScale)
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
            Dictionary<(EVeinType, int), int> perCluster = null;
            for (var index = 0; index < miner.veinCount; ++index)
            {
                var id = ids[index];
                if (id <= 0 || id >= veinEnd || !IsLive(veins[id], id) || (veins[id].type == EVeinType.Oil) != oil) continue;
                lastMinerByVein ??= new int[veinEnd];
                if (lastMinerByVein[id] == slot) continue;
                ref var vein = ref veins[id];
                var key = (vein.type, (int)vein.groupIndex);
                var cluster = groups[key];
                if (lastMinerByVein[id] == 0)
                {
                    ++cluster.Covered;
                    if (nodeByVein.TryGetValue(id, out var nodeRef))
                        nodeRef.Cluster.Nodes[nodeRef.Index].State = DepositNodeState.Built;
                }
                lastMinerByVein[id] = slot;
                ++cluster.Bindings;
                perCluster ??= new Dictionary<(EVeinType, int), int>();
                perCluster.TryGetValue(key, out var count);
                perCluster[key] = count + 1;
                var perMinute = oil ? (index == 0 ? rate * vein.amount * VeinData.oilSpeedMultiplier : 0) : rate;
                cluster.Mining.Add(slot, entity.protoId, perMinute);
                totals.TryGetValue(vein.type, out var typeTotal);
                typeTotal.Add(slot, entity.protoId, perMinute);
                totals[vein.type] = typeTotal;
            }
            if (perCluster == null || !(entity.pos.sqrMagnitude > 1e-6f) || float.IsInfinity(entity.pos.sqrMagnitude)) continue;
            var kind = oil ? DepositMinerKind.Oil : entity.protoId == ItemProto.kAdvancedVeinMinerId
                ? DepositMinerKind.Large : DepositMinerKind.Small;
            foreach (var pair in perCluster)
            {
                var cluster = groups[pair.Key];
                cluster.Miners.Add(new DepositMiner(kind, built: true, funded: true, pair.Value, cluster.Project(entity.pos),
                    entity.pos, entity.rot, entity.modelIndex));
            }
        }
    }

    private static void CountPending(PlanetFactory factory, Dictionary<(EVeinType, int), Cluster> groups,
        Dictionary<int, NodeRef> nodeByVein)
    {
        var pool = factory.prebuildPool;
        if (pool == null) return;
        var end = Math.Min(factory.prebuildCursor, pool.Length);
        for (var slot = 1; slot < end; ++slot)
        {
            ref var ghost = ref pool[slot];
            if (ghost.id != slot || ghost.isDestroyed || ghost.parameters == null || !WorldOps.IsTool(ghost.protoId)) continue;
            var offset = WorldOps.MineralParameterOffset(ghost.protoId);
            if (ghost.paramCount <= offset) continue;
            var limit = Math.Min(ghost.paramCount, ghost.parameters.Length);
            HashSet<int> seen = null;
            Dictionary<(EVeinType, int), int> perCluster = null;
            for (var i = offset; i < limit; ++i)
            {
                var id = ghost.parameters[i];
                if (id <= 0 || !nodeByVein.TryGetValue(id, out var nodeRef)) continue;
                seen ??= new HashSet<int>();
                if (!seen.Add(id)) continue;
                var cluster = nodeRef.Cluster;
                var node = cluster.Nodes[nodeRef.Index];
                if (node.State == DepositNodeState.Uncovered) node.State = DepositNodeState.Pending;
                perCluster ??= new Dictionary<(EVeinType, int), int>();
                var key = (cluster.Type, cluster.Group);
                perCluster.TryGetValue(key, out var count);
                perCluster[key] = count + 1;
            }
            if (perCluster == null || !(ghost.pos.sqrMagnitude > 1e-6f) || float.IsInfinity(ghost.pos.sqrMagnitude)) continue;
            var kind = ghost.protoId == WorldOps.Large ? DepositMinerKind.Large :
                ghost.protoId == WorldOps.Oil ? DepositMinerKind.Oil : DepositMinerKind.Small;
            var funded = ghost.itemRequired == 0;
            foreach (var pair in perCluster)
            {
                var cluster = groups[pair.Key];
                cluster.Miners.Add(new DepositMiner(kind, built: false, funded, pair.Value, cluster.Project(ghost.pos),
                    ghost.pos, ghost.rot, ghost.modelIndex));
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
        internal readonly EVeinType Type;
        internal readonly int Group;
        internal readonly List<NodeBuilder> Nodes = new();
        internal readonly List<DepositMiner> Miners = new();
        internal int Total, Covered, Bindings;
        internal Vector3 DirectionSum, FirstDirection;
        internal DepositProjection Projection;
        internal MiningTally Mining;

        internal Cluster(EVeinType type, int group) => (Type, Group) = (type, group);

        internal void PrepareProjection(float radius)
        {
            var up = DirectionSum.normalized;
            if (up.sqrMagnitude == 0f) up = FirstDirection;
            var north = Vector3.up - up * Vector3.Dot(Vector3.up, up);
            if (north.sqrMagnitude < 1e-6f) north = Vector3.forward - up * Vector3.Dot(Vector3.forward, up);
            if (north.sqrMagnitude < 1e-6f) north = Vector3.right - up * Vector3.Dot(Vector3.right, up);
            north.Normalize();
            Projection = new DepositProjection(up, Vector3.Cross(north, up).normalized, north, radius);
        }

        internal Vector2 Project(Vector3 worldPosition) => Projection.Project(worldPosition);

        internal DepositNode[] ToNodes()
        {
            var nodes = new DepositNode[Nodes.Count];
            for (var i = 0; i < nodes.Length; ++i)
            {
                var node = Nodes[i];
                nodes[i] = new DepositNode(node.Id, Project(node.Direction), node.State);
            }
            return nodes;
        }

        internal void SortMiners() => Miners.Sort((left, right) =>
        {
            if (left.Built != right.Built) return left.Built ? 1 : -1; // Pending first; built icons draw above.
            if (left.Kind != right.Kind) return left.Kind.CompareTo(right.Kind);
            var byX = left.Local.x.CompareTo(right.Local.x);
            if (byX != 0) return byX;
            var byY = left.Local.y.CompareTo(right.Local.y);
            if (byY != 0) return byY;
            return left.BoundNodes.CompareTo(right.BoundNodes);
        });
    }

    private sealed class NodeBuilder
    {
        internal readonly int Id;
        internal readonly Vector3 Direction;
        internal DepositNodeState State;

        internal NodeBuilder(int id, Vector3 direction) => (Id, Direction) = (id, direction);
    }

    private readonly struct NodeRef
    {
        internal readonly Cluster Cluster;
        internal readonly int Index;

        internal NodeRef(Cluster cluster, int index) => (Cluster, Index) = (cluster, index);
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
