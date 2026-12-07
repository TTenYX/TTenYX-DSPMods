using System;
using SorterReverser.Core;

namespace SorterReverser.Game;

// Immutable request fingerprint. Never stores live refs into an element of a game pool.
internal sealed class SorterSelection
{
    internal readonly PlanetFactory Factory;
    internal readonly FactorySystem System;
    internal readonly int EntityId;
    internal readonly int InserterId;
    internal readonly ConnectionPlan Connections;
    internal readonly Endpoint Pick;
    internal readonly Endpoint Insert;
    private readonly int[] connections;
    private readonly EntityData[] entities;
    private readonly InserterComponent[] sorters;
    private readonly InserterPose[] poses;
    private readonly EntityData entity;
    private readonly InserterPose pose;
    private readonly Func<int, PrefabDesc?> resolveModel;
    private readonly short pickOffset;
    private readonly short insertOffset;

    private SorterSelection(PlanetFactory factory, FactorySystem system, EntityData entity, InserterComponent sorter,
        InserterPose pose, ConnectionPlan graph, Endpoint pick, Endpoint insert, Func<int, PrefabDesc?> resolveModel)
    {
        Factory = factory;
        System = system;
        EntityId = entity.id;
        InserterId = sorter.id;
        this.entity = entity;
        this.pose = pose;
        this.resolveModel = resolveModel;
        Connections = graph;
        Pick = pick;
        Insert = insert;
        pickOffset = sorter.pickOffset;
        insertOffset = sorter.insertOffset;
        connections = factory.entityConnPool;
        entities = factory.entityPool;
        sorters = system.inserterPool;
        poses = system.inserterPosePool;
    }

    internal static bool TryRead(PlanetFactory factory, int sorterId, Func<int, PrefabDesc?> resolveModel,
        out SorterSelection? selection, out string reason)
    {
        selection = null;
        FactorySystem? system = factory.factorySystem;
        if (system is null || !ReferenceEquals(system.factory, factory) || !ReferenceEquals(system.planet, factory.planet) ||
            !Endpoint.IsLive(factory, sorterId) || factory.entityConnPool is null)
        { reason = "factory or sorter is missing"; return false; }
        EntityData entity = factory.entityPool[sorterId];
        if (!Endpoint.Has(system.inserterPool, entity.inserterId) || !Endpoint.Has(system.inserterPosePool, entity.inserterId))
        { reason = "sorter component is missing"; return false; }
        InserterComponent sorter = system.inserterPool[entity.inserterId];
        InserterPose pose = system.inserterPosePool[entity.inserterId];
        if (sorter.id != entity.inserterId || sorter.entityId != sorterId || !Endpoint.IsFinite(entity.pos) ||
            !Endpoint.IsFinite(pose.pos2) || (pose.pos2 - entity.pos).sqrMagnitude < 0.0001f ||
            !UnitRotation(entity.rot) || !UnitRotation(pose.rot2))
        { reason = "sorter identity or geometry is invalid"; return false; }
        if (!ConnectionPlan.TryCreate(new ArrayConnections(factory.entityConnPool), sorterId, out var graph, out var graphError) || graph is null)
        { reason = $"connection table: {graphError}"; return false; }
        if (!Endpoint.TryRead(factory, graph.Pick, sorter.pickOffset, resolveModel, out var pick, out reason))
        { reason = $"pick {graph.Pick}: {reason}"; return false; }
        if (!Endpoint.TryRead(factory, graph.Insert, sorter.insertOffset, resolveModel, out var insert, out reason))
        { reason = $"insert {graph.Insert}: {reason}"; return false; }
        if (!TargetsMatch(sorter, pose, pick, insert) || !AllowsSwap(factory, pick, insert, out reason))
        { if (reason.Length == 0) reason = "native sorter targets do not match its connections"; return false; }
        selection = new SorterSelection(factory, system, entity, sorter, pose, graph, pick, insert, resolveModel);
        reason = string.Empty;
        return true;
    }

    internal bool Owns(int id) => id == EntityId || id == Pick.Port.Entity || id == Insert.Port.Entity;

    internal bool SamePools() => ReferenceEquals(Factory.factorySystem, System) &&
        ReferenceEquals(Factory.entityConnPool, connections) && ReferenceEquals(Factory.entityPool, entities) &&
        ReferenceEquals(System.factory, Factory) && ReferenceEquals(System.planet, Factory.planet) &&
        ReferenceEquals(System.inserterPool, sorters) && ReferenceEquals(System.inserterPosePool, poses);

    internal bool MatchesIdentity()
    {
        if (!SamePools()) return false;
        ref EntityData e = ref entities[EntityId];
        ref InserterComponent s = ref sorters[InserterId];
        return e.id == EntityId && e.inserterId == InserterId && s.id == InserterId && s.entityId == EntityId &&
            e.protoId == entity.protoId && e.modelIndex == entity.modelIndex && e.modelId == entity.modelId && s.pcId == entity.powerConId;
    }

    internal bool IsCurrent()
    {
        if (!MatchesIdentity() || !Connections.Matches(reversed: false)) return false;
        ref EntityData e = ref entities[EntityId];
        ref InserterComponent s = ref sorters[InserterId];
        return e.pos.Equals(entity.pos) && e.rot.Equals(entity.rot) && poses[InserterId].Equals(pose) &&
            s.pickOffset == pickOffset && s.insertOffset == insertOffset && TargetsMatch(s, poses[InserterId], Pick, Insert) && SameEndpoints();
    }

    internal bool SameEndpoints() => Endpoint.TryRead(Factory, Pick.Port, Pick.Offset, resolveModel, out var a, out _) &&
        Endpoint.TryRead(Factory, Insert.Port, Insert.Offset, resolveModel, out var b, out _) && Pick.SameAs(a) && Insert.SameAs(b) &&
        AllowsSwap(Factory, a, b, out _);

    internal static short PickupOffset(Endpoint pickup, Endpoint output) =>
        pickup.GeneratorId > 0 && output.GeneratorId > 0 ? checked((short)output.GeneratorId) : pickup.Offset;

    private static bool TargetsMatch(InserterComponent s, InserterPose p, Endpoint pick, Endpoint insert) =>
        s.pickTarget == pick.Port.Entity && s.insertTarget == insert.Port.Entity &&
        s.pickTargetTypedId == pick.TypedId && s.insertTargetTypedId == insert.TypedId &&
        s.careNeeds == insert.CareNeeds && p.t1 == pick.PoseType && p.t2 == insert.PoseType &&
        s.insertOffset == insert.Offset && insert.GeneratorId <= short.MaxValue && s.pickOffset == PickupOffset(pick, insert);

    private static bool AllowsSwap(PlanetFactory factory, Endpoint pick, Endpoint insert, out string reason)
    {
        reason = string.Empty;
        if (pick.GeneratorId == 0 && insert.GeneratorId == 0) return true;
        if (pick.Type == EFactoryIOTargetType.PowerGen && insert.Type == EFactoryIOTargetType.PowerGen &&
            pick.Component <= short.MaxValue && insert.Component <= short.MaxValue &&
            (factory.powerSystem.genPool[pick.Component].fuelMask & factory.powerSystem.genPool[insert.Component].fuelMask) != 0)
            return true;
        reason = "a generator must be paired with a compatible fuel generator to reverse";
        return false;
    }

    private static bool UnitRotation(UnityEngine.Quaternion q)
    {
        float len = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
        return len > 0.99f && len < 1.01f;
    }
}
