using System;
using SorterReverser.Core;
using UnityEngine;

namespace SorterReverser.Game;

// Stage A: real game objects, but only in a detached factory made by the independent checks.
// The live adapter must also transact the spatial/power/render/physics/warning state. Do not
// remove the detached guard or connect this implementation to an in-game panel.
internal sealed class DetachedReversal : IReversalState
{
    private static readonly Quaternion OutputRole = new Quaternion(0f, 1f, 0f, 0f);
    private static readonly Quaternion InverseOutputRole = new Quaternion(0f, -1f, 0f, 0f);
    private readonly PlanetFactory factory;
    private readonly FactorySystem system;
    private readonly int sorterId;
    private readonly int inserterId;
    private readonly int[] table;
    private readonly EntityData[] entityPool;
    private readonly InserterComponent[] inserterPool;
    private readonly InserterPose[] posePool;
    private readonly EntityData oldEntity;
    private readonly EntityData nextEntity;
    private readonly InserterComponent oldInserter;
    private readonly InserterPose oldPose;
    private readonly InserterPose nextPose;
    private readonly Func<int, PrefabDesc?> resolveModel;
    private readonly ReversalSettings? settings;
    private readonly bool discardHeldCargo;
    private readonly AnimData[]? animPool;
    private readonly AnimData oldAnimation;
    private bool attemptedDiscard;

    internal ConnectionPlan Connections { get; }
    internal Endpoint Pick { get; }
    internal Endpoint Insert { get; }

    internal static bool TryPrepare(PlanetFactory factory, int sorter, Func<int, PrefabDesc?> resolveModel,
        out DetachedReversal? plan, out string reason, ReversalSettings? settings = null)
    {
        plan = null;
        bool discardHeldCargo = settings?.DiscardHeldCargoOnReverse == true;
        if (!IsDetached(factory)) { reason = "live factory writes are not enabled in this build"; return false; }
        FactorySystem? system = factory.factorySystem;
        if (system is null || !ReferenceEquals(system.factory, factory) || !ReferenceEquals(system.planet, factory.planet) ||
            !Endpoint.IsLive(factory, sorter) || factory.entityConnPool is null)
        { reason = "factory or sorter is missing"; return false; }
        EntityData entity = factory.entityPool[sorter];
        int inserterId = entity.inserterId;
        if (!Endpoint.Has(system.inserterPool, inserterId) || !Endpoint.Has(system.inserterPosePool, inserterId))
        { reason = "sorter component is missing"; return false; }
        InserterComponent current = system.inserterPool[inserterId];
        InserterPose pose = system.inserterPosePool[inserterId];
        if (current.id != inserterId || current.entityId != sorter || entity.modelId != 0 || entity.colliderId != 0 ||
            entity.mmblockId != 0 || entity.powerConId != 0 || current.pcId != 0 || entity.audioId != 0 || entity.warningId != 0 ||
            entity.hashAddress != 0 || !Endpoint.IsFinite(entity.pos) || !Endpoint.IsFinite(pose.pos2) ||
            (pose.pos2 - entity.pos).sqrMagnitude < 0.0001f || !ValidRotation(entity.rot) || !ValidRotation(pose.rot2))
        { reason = "sorter identity, detached state or pose is invalid"; return false; }
        if (!discardHeldCargo && !VanillaRules.AtSafePoint(current.bidirectional, current.stage == EInserterStage.Picking, current.time,
                current.itemId, current.itemCount, current.itemInc, current.stackCount))
        { reason = "sorter still carries cargo or has not returned"; return false; }
        if (discardHeldCargo && (!Endpoint.Has(factory.entityAnimPool, sorter) || (uint)current.stage > (uint)EInserterStage.Returning))
        { reason = "sorter animation pool or stage is invalid"; return false; }
        if (!ConnectionPlan.TryCreate(new ArrayConnections(factory.entityConnPool), sorter, out var graph, out var error) || graph is null)
        { reason = $"connection table: {error}"; return false; }
        if (!Endpoint.TryRead(factory, graph.Pick, current.pickOffset, resolveModel, out var pick, out reason))
        { reason = $"pick {graph.Pick}: {reason}"; return false; }
        if (!Endpoint.TryRead(factory, graph.Insert, current.insertOffset, resolveModel, out var insert, out reason))
        { reason = $"insert {graph.Insert}: {reason}"; return false; }
        if (current.pickTarget != pick.Port.Entity || current.insertTarget != insert.Port.Entity ||
            current.pickTargetTypedId != pick.TypedId || current.insertTargetTypedId != insert.TypedId ||
            current.careNeeds != insert.CareNeeds || pose.t1 != pick.PoseType || pose.t2 != insert.PoseType)
        { reason = "connections disagree with native targets, target types, needs or pose flags"; return false; }

        plan = new DetachedReversal(factory, system, graph, pick, insert, resolveModel, settings, discardHeldCargo);
        reason = string.Empty;
        return true;
    }

    private static bool IsDetached(PlanetFactory factory) => factory.planet is { factoryLoaded: false, physics: null } planet &&
        ReferenceEquals(planet.factory, factory) && factory.gameData is null && factory.hashSystemStatic is null &&
        factory.powerSystem is null && factory.blockContainer is null;

    private static bool ValidRotation(Quaternion q)
    {
        float len2 = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
        return len2 > 0.99f && len2 < 1.01f;
    }

    private DetachedReversal(PlanetFactory factory, FactorySystem system, ConnectionPlan graph,
        Endpoint pick, Endpoint insert, Func<int, PrefabDesc?> resolveModel, ReversalSettings? settings, bool discardHeldCargo)
    {
        this.factory = factory;
        this.system = system;
        this.resolveModel = resolveModel;
        this.settings = settings;
        this.discardHeldCargo = discardHeldCargo;
        Connections = graph;
        Pick = pick;
        Insert = insert;
        sorterId = graph.Sorter;
        table = factory.entityConnPool;
        entityPool = factory.entityPool;
        inserterPool = system.inserterPool;
        posePool = system.inserterPosePool;
        oldEntity = entityPool[sorterId];
        inserterId = oldEntity.inserterId;
        oldInserter = inserterPool[inserterId];
        oldPose = posePool[inserterId];
        if (discardHeldCargo)
        {
            animPool = factory.entityAnimPool;
            oldAnimation = animPool[sorterId];
        }
        nextEntity = oldEntity;
        nextEntity.pos = oldPose.pos2;
        // The role half-turn is local (right multiplication). This preserves the old world tilt.
        nextEntity.rot = oldPose.rot2 * InverseOutputRole;
        nextEntity.alt = nextEntity.pos.magnitude;
        nextEntity.simpleHash.InitHashBits(nextEntity.pos.x, nextEntity.pos.y, nextEntity.pos.z);
        nextPose = oldPose;
        nextPose.pos2 = oldEntity.pos;
        nextPose.rot2 = oldEntity.rot * OutputRole;
        nextPose.t1 = insert.PoseType;
        nextPose.t2 = pick.PoseType;
    }

    internal CommitResult Commit() => CargoModeIsCurrent() ? ReversalTransaction.Run(Connections, this) :
        new CommitResult(CommitStatus.Stale);

    private bool CargoModeIsCurrent() => (settings?.DiscardHeldCargoOnReverse == true) == discardHeldCargo;

    private bool SamePools() => IsDetached(factory) && ReferenceEquals(factory.factorySystem, system) &&
        ReferenceEquals(system.factory, factory) && ReferenceEquals(system.planet, factory.planet) &&
        ReferenceEquals(factory.entityConnPool, table) && ReferenceEquals(factory.entityPool, entityPool) &&
        ReferenceEquals(system.inserterPool, inserterPool) && ReferenceEquals(system.inserterPosePool, posePool) &&
        (animPool is null || ReferenceEquals(factory.entityAnimPool, animPool));

    public bool MatchesBefore() => SamePools() && entityPool[sorterId].Equals(oldEntity) &&
        inserterPool[inserterId].Equals(oldInserter) && posePool[inserterId].Equals(oldPose) &&
        (animPool is null || animPool[sorterId].Equals(oldAnimation)) && SameEndpoints();

    public void ApplyTargets()
    {
        // Use the same order as native entity finalization: output slot 0, then input slot 1.
        system.SetInserterInsertTarget(inserterId, Pick.Port.Entity, Pick.Offset);
        system.SetInserterPickTarget(inserterId, Insert.Port.Entity, Insert.Offset);
        InserterComponent actual = system.inserterPool[inserterId];
        InserterPose pose = system.inserterPosePool[inserterId];
        if (!actual.Equals(ExpectedTargets()) || pose.t1 != nextPose.t1 || pose.t2 != nextPose.t2)
            throw new InvalidOperationException("Native target setters did not retain the expected endpoint state.");
    }

    public void ApplyPose()
    {
        ref EntityData entity = ref factory.entityPool[sorterId];
        entity.pos = nextEntity.pos;
        entity.rot = nextEntity.rot;
        entity.alt = nextEntity.alt;
        entity.simpleHash = nextEntity.simpleHash;
        ref InserterPose pose = ref system.inserterPosePool[inserterId];
        pose.pos2 = nextPose.pos2;
        pose.rot2 = nextPose.rot2;
    }

    public void ApplyCargoPolicy()
    {
        if (animPool is null) return;
        if (!CargoModeIsCurrent() || !SamePools() || !Connections.Matches(reversed: true) ||
            !entityPool[sorterId].Equals(nextEntity) || !posePool[inserterId].Equals(nextPose) ||
            !animPool[sorterId].Equals(oldAnimation) || !inserterPool[inserterId].Equals(ExpectedTargets()))
            throw new InvalidOperationException("Cargo state or mode changed before discard.");

        attemptedDiscard = true;
        // No item transfer call: only this arm's cargo is discarded. Its configuration stays intact.
        ref InserterComponent sorter = ref inserterPool[inserterId];
        ResetHand(ref sorter);
        ref AnimData animation = ref animPool[sorterId];
        animation.state = 0;
        animation.time = 0;
        if (sorter.bidirectional) animation.prepare_length = 0;
    }

    public bool MatchesAfter()
    {
        InserterComponent expected = ExpectedTargets();
        if (discardHeldCargo) ResetHand(ref expected);
        return CargoModeIsCurrent() && SamePools() && entityPool[sorterId].Equals(nextEntity) &&
            inserterPool[inserterId].Equals(expected) && posePool[inserterId].Equals(nextPose) &&
            (animPool is null || animPool[sorterId].Equals(ExpectedAnimation())) && SameEndpoints();
    }

    public bool TryRestore()
    {
        if (!SamePools() || entityPool[sorterId].id != sorterId || inserterPool[inserterId].id != inserterId ||
            entityPool[sorterId].inserterId != inserterId || inserterPool[inserterId].entityId != sorterId)
            return false;
        ref EntityData entity = ref factory.entityPool[sorterId];
        entity.pos = oldEntity.pos;
        entity.rot = oldEntity.rot;
        entity.alt = oldEntity.alt;
        entity.simpleHash = oldEntity.simpleHash;
        ref InserterPose pose = ref system.inserterPosePool[inserterId];
        pose = oldPose; // All fields in this struct are owned by targets or pose.
        ref InserterComponent sorter = ref system.inserterPool[inserterId];
        sorter.insertTarget = oldInserter.insertTarget;
        sorter.insertTargetTypedId = oldInserter.insertTargetTypedId;
        sorter.insertOffset = oldInserter.insertOffset;
        sorter.pickTarget = oldInserter.pickTarget;
        sorter.pickTargetTypedId = oldInserter.pickTargetTypedId;
        sorter.pickOffset = oldInserter.pickOffset;
        sorter.careNeeds = oldInserter.careNeeds;
        if (attemptedDiscard && animPool is not null)
        {
            sorter.itemId = oldInserter.itemId;
            sorter.itemCount = oldInserter.itemCount;
            sorter.itemInc = oldInserter.itemInc;
            sorter.stackCount = oldInserter.stackCount;
            sorter.stage = oldInserter.stage;
            sorter.time = oldInserter.time;
            ref AnimData animation = ref animPool[sorterId];
            animation.state = oldAnimation.state;
            animation.time = oldAnimation.time;
            if (oldInserter.bidirectional) animation.prepare_length = oldAnimation.prepare_length;
            attemptedDiscard = false;
        }
        return MatchesBefore();
    }

    private static void ResetHand(ref InserterComponent sorter)
    {
        sorter.itemId = 0;
        sorter.itemCount = 0;
        sorter.itemInc = 0;
        sorter.stackCount = 0;
        sorter.stage = EInserterStage.Picking;
        sorter.time = 0;
    }

    private AnimData ExpectedAnimation()
    {
        AnimData expected = oldAnimation;
        expected.state = 0;
        expected.time = 0;
        if (oldInserter.bidirectional) expected.prepare_length = 0;
        return expected;
    }

    private InserterComponent ExpectedTargets()
    {
        InserterComponent expected = oldInserter;
        expected.pickTarget = Insert.Port.Entity;
        expected.pickTargetTypedId = Insert.TypedId;
        expected.pickOffset = Insert.Offset;
        expected.insertTarget = Pick.Port.Entity;
        expected.insertTargetTypedId = Pick.TypedId;
        expected.insertOffset = Pick.Offset;
        expected.careNeeds = Pick.CareNeeds;
        return expected;
    }

    private bool SameEndpoints() => Endpoint.TryRead(factory, Pick.Port, Pick.Offset, resolveModel, out var a, out _) &&
        Endpoint.TryRead(factory, Insert.Port, Insert.Offset, resolveModel, out var b, out _) && Pick.SameAs(a) && Insert.SameAs(b);
}
