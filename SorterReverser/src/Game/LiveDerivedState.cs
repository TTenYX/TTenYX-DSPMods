using System;
using UnityEngine;

namespace SorterReverser.Game;

// Prepared, applied, read back and (if necessary) restored inside one settled LogicFrame.
// The caller owns entity/pose/target/animation fields; this adapter owns only the selected
// sorter's derived records plus its hashAddress. No display or pool creation on the live path.
internal sealed class LiveDerivedState
{
    private readonly PlanetFactory factory;
    private readonly PlanetData planet;
    private readonly FactoryModel factoryModel;
    private readonly EntityData[] entities;
    private readonly InserterPose[] poses;
    private readonly EntityData before;
    private readonly EntityData after;
    private readonly InserterPose beforePose;
    private readonly InserterPose afterPose;
    private readonly StaticHashMove hash;
    private readonly PowerSystem powerSystem;
    private readonly PowerRelocation power;
    private readonly PlanetPhysics physics;
    private readonly ColliderContainer colliderChunk;
    private readonly ColliderData[] colliderPool;
    private readonly ColliderData beforeCollider;
    private readonly ColliderData afterCollider;
    private readonly bool beforeColliderDirty;
    private readonly SignData[] signs;
    private readonly SignData beforeSign;
    private readonly SignData afterSign;
    private readonly WarningSystem? warningSystem;
    private readonly WarningData[]? warnings;
    private readonly WarningData beforeWarning;
    private readonly WarningData afterWarning;
    private readonly GPUInstancingManager manager;
    private readonly InserterRenderer renderer;
    private readonly GPUOBJECT[] modelRoots;
    private readonly ADDPOSE[] modelEnds;
    private readonly PowerSystemRenderer powerRenderer;
    private readonly PowerDiskRD[] disks;
    private readonly ComputeBuffer diskBuffer;
    private readonly PowerDiskRD beforeDisk;
    private readonly PowerDiskRD afterDisk;
    private bool colliderChanged;
    private bool signAttempted;
    private bool warningAttempted;
    private bool modelAttempted;
    private bool powerRenderAttempted;
    private bool refreshed;

    internal int AfterHashAddress => hash.AfterAddress;
    // The verified stock box is Y-symmetric and has the same physical centre in either role.
    internal int AfterColliderId => before.colliderId;

    private LiveDerivedState(PlanetFactory factory, PlanetData planet, FactoryModel factoryModel,
        EntityData before, EntityData after, InserterPose beforePose, InserterPose afterPose, StaticHashMove hash,
        PowerSystem powerSystem, PowerRelocation power, PlanetPhysics physics, ColliderContainer colliderChunk,
        ColliderData beforeCollider, ColliderData afterCollider, SignData beforeSign, SignData afterSign,
        WarningSystem? warningSystem, WarningData beforeWarning, WarningData afterWarning,
        GPUInstancingManager manager, InserterRenderer renderer, PowerSystemRenderer powerRenderer,
        PowerDiskRD beforeDisk, PowerDiskRD afterDisk)
    {
        (this.factory, this.planet, this.factoryModel) = (factory, planet, factoryModel);
        entities = factory.entityPool;
        poses = factory.factorySystem.inserterPosePool;
        (this.before, this.after, this.beforePose, this.afterPose, this.hash) = (before, after, beforePose, afterPose, hash);
        (this.powerSystem, this.power, this.physics, this.colliderChunk) = (powerSystem, power, physics, colliderChunk);
        colliderPool = colliderChunk.colliderPool;
        beforeColliderDirty = physics.isPlanetPhysicsColliderDirty;
        (this.beforeCollider, this.afterCollider) = (beforeCollider, afterCollider);
        signs = factory.entitySignPool;
        (this.beforeSign, this.afterSign) = (beforeSign, afterSign);
        this.warningSystem = warningSystem;
        warnings = warningSystem?.warningPool;
        (this.beforeWarning, this.afterWarning) = (beforeWarning, afterWarning);
        (this.manager, this.renderer, this.powerRenderer) = (manager, renderer, powerRenderer);
        (modelRoots, modelEnds) = (renderer.instPool, renderer.pose2Pool);
        (disks, diskBuffer) = (powerRenderer.consumerArr, powerRenderer.consumerBuffer);
        (this.beforeDisk, this.afterDisk) = (beforeDisk, afterDisk);
    }

    internal static bool TryPrepare(PlanetFactory factory, int sorterId, InserterComponent sorter, EntityData before,
        EntityData after, InserterPose beforePose, InserterPose afterPose, out LiveDerivedState? state, out string reason)
    {
        state = null;
        reason = "sorter display or factory is no longer local and loaded";
        PlanetData? planet = factory.planet;
        FactoryModel? model = planet?.factoryModel;
        if (planet is null || !planet.factoryLoaded || !ReferenceEquals(planet.factory, factory) ||
            !ReferenceEquals(GameMain.localPlanet, planet) || model is null || !ReferenceEquals(model.planet, planet) ||
            factory.factorySystem is null || !ReferenceEquals(factory.factorySystem.factory, factory) ||
            !Endpoint.IsLive(factory, sorterId) || !Endpoint.Has(factory.entitySignPool, sorterId) ||
            !Endpoint.Has(factory.factorySystem.inserterPool, before.inserterId) ||
            !Endpoint.Has(factory.factorySystem.inserterPosePool, before.inserterId))
            return false;

        reason = "sorter identity or stock prefab is not supported";
        int grade = before.protoId - 2010;
        if (grade < 1 || grade > 4 || sorter.grade != grade || sorter.id != before.inserterId || sorter.entityId != sorterId ||
            (uint)sorterId > 0xFFFFFFu || !factory.factorySystem.inserterPool[sorter.id].Equals(sorter) || before.id != sorterId ||
            !factory.entityPool[sorterId].Equals(before) || !factory.factorySystem.inserterPosePool[sorter.id].Equals(beforePose) ||
            before.modelIndex != (grade == 4 ? 483 : 40 + grade) || before.modelId <= 0 || before.colliderId <= 0 ||
            before.mmblockId != 0 || before.audioId != 0 || !Endpoint.IsFinite(before.pos) || !Endpoint.IsFinite(beforePose.pos2) ||
            !IsUnit(before.rot) || !IsUnit(beforePose.rot2) || !IsUnit(after.rot) || !IsUnit(afterPose.rot2) ||
            !after.pos.Equals(beforePose.pos2) || !afterPose.pos2.Equals(before.pos) ||
            !SameRotation(after.rot, beforePose.rot2 * new Quaternion(0f, -1f, 0f, 0f), 0.000001f) ||
            !SameRotation(afterPose.rot2, before.rot * new Quaternion(0f, 1f, 0f, 0f), 0.000001f))
            return false;

        EntityData otherFields = after;
        otherFields.pos = before.pos;
        otherFields.rot = before.rot;
        otherFields.alt = before.alt;
        otherFields.simpleHash = before.simpleHash;
        if (!otherFields.Equals(before)) return false;

        ModelProto[] models = LDB.models.modelArray;
        if (!Endpoint.Has(models, before.modelIndex)) return false;
        ModelProto? proto = models[before.modelIndex];
        PrefabDesc? desc = proto?.prefabDesc;
        if (proto is null || proto.ID != before.modelIndex || desc is null || !desc.isInserter || desc.inserterGrade != grade ||
            !string.Equals(proto.PrefabPath, $"Entities/Prefabs/inserter-{grade}", StringComparison.OrdinalIgnoreCase) ||
            !desc.isPowerConsumer || desc.minimapType != 0 || desc.hasAudio || desc.multiLevel ||
            desc.addonType == EAddonType.Storage || desc.colliders is not { Length: 1 } ||
            !Finite(desc.signHeight) || !Finite(desc.signSize)) return false;
        ColliderData prefabCollider = desc.colliders[0];
        if (prefabCollider.shape != EColliderShape.Box || prefabCollider.usage != EColliderUsage.Build ||
            prefabCollider.radius != 0f || !Near(prefabCollider.pos, new Vector3(0f, 0.83f, 0f), 0.000001f) ||
            !Near(prefabCollider.ext, new Vector3(0.26f, 0.15f, 0.115f), 0.000001f) ||
            !SameRotation(prefabCollider.q, Quaternion.identity, 0.000001f)) return false;

        reason = "sorter point-selection collider slot, owner or geometry is invalid";
        PlanetPhysics? physics = planet.physics;
        int block = before.colliderId >> 20;
        int slot = before.colliderId & 0xFFFFF;
        if (physics is null || !ReferenceEquals(physics.planet, planet) || physics.colChunks is null ||
            (uint)block >= (uint)physics.colChunks.Length || physics.colChunks[block] is not { } colliderChunk ||
            !Endpoint.Has(colliderChunk.colliderPool, slot) || slot >= colliderChunk.cursor) return false;
        ColliderData beforeCollider = physics.GetColliderData(before.colliderId);
        if (beforeCollider.objType != EObjectType.None || beforeCollider.objId != sorterId || beforeCollider.link != 0 ||
            !Endpoint.IsFinite(beforeCollider.pos) || PlanetPhysics.HashPhysBlock(beforeCollider.pos) != block ||
            !TryBind(prefabCollider, sorterId, before, beforePose, out ColliderData expectedCollider) ||
            !TryBind(prefabCollider, sorterId, after, afterPose, out ColliderData afterCollider) ||
            beforeCollider.idType != expectedCollider.idType || beforeCollider.radius != expectedCollider.radius ||
            !Near(beforeCollider.ext, expectedCollider.ext, 0.001f) || !Near(beforeCollider.pos, expectedCollider.pos, 0.001f) ||
            !(SameRotation(beforeCollider.q, expectedCollider.q, 0.00001f) ||
                SameRotation(beforeCollider.q, expectedCollider.q * new Quaternion(0f, 1f, 0f, 0f), 0.00001f)) ||
            !Near(expectedCollider.pos, afterCollider.pos, 0.0001f) || !Near(expectedCollider.ext, afterCollider.ext, 0.0001f) ||
            !SameRotation(afterCollider.q, expectedCollider.q * new Quaternion(0f, 1f, 0f, 0f), 0.000001f))
            return false;
        // Float evaluation of LookRotation / Lerp can round the same centre to adjacent cells
        // at cube seams. Use the verified old centre there rather than moving the stock box.
        if (PlanetPhysics.HashPhysBlock(afterCollider.pos) != block) afterCollider.pos = beforeCollider.pos;

        reason = "sorter static hash ownership or destination bucket is invalid";
        if (factory.hashSystemStatic is not { } staticHash ||
            !StaticHashMove.TryPrepare(staticHash, sorterId, before.hashAddress, before.pos, after.pos, out var hash) || hash is null)
            return false;

        reason = "sorter power system is unavailable";
        PowerSystem? powerSystem = factory.powerSystem;
        if (powerSystem is null || !ReferenceEquals(powerSystem.factory, factory) || !ReferenceEquals(powerSystem.planet, planet) ||
            sorter.pcId != before.powerConId) return false;
        if (!PowerRelocation.TryPrepare(powerSystem, sorter.pcId, sorterId, before.pos, after.pos, out var power, out reason) || power is null)
            return false;

        reason = "sorter sign or warning ownership is invalid";
        SignData beforeSign = factory.entitySignPool[sorterId];
        // Reset only a temporary SignData to get the exact vanilla placement. Keep every
        // non-placement field from the live entry, including filter and power warning state.
        SignData placement = default;
        placement.Reset(after.pos, after.rot, desc.signHeight, desc.signSize);
        if (!Finite(placement.x) || !Finite(placement.y) || !Finite(placement.z)) return false;
        SignData afterSign = beforeSign;
        (afterSign.x, afterSign.y, afterSign.z) = (placement.x, placement.y, placement.z);
        WarningSystem? warningSystem = null;
        WarningData beforeWarning = default, afterWarning = default;
        if (before.warningId != 0)
        {
            warningSystem = factory.gameData?.warningSystem;
            if (warningSystem is null || !Endpoint.Has(warningSystem.warningPool, before.warningId)) return false;
            beforeWarning = warningSystem.warningPool[before.warningId];
            if (beforeWarning.id != before.warningId || beforeWarning.objectId != sorterId ||
                beforeWarning.astroId != planet.id || beforeWarning.factoryId != factory.index) return false;
            afterWarning = beforeWarning;
            afterWarning.localPos = after.pos + after.pos.normalized * desc.signHeight;
            if (!Endpoint.IsFinite(afterWarning.localPos)) return false;
        }

        reason = "sorter live render slots are unavailable";
        GPUInstancingManager? manager = model.gpuiManager;
        PowerSystemRenderer? powerRenderer = model.powerSystemRenderer;
        if (manager is null || !ReferenceEquals(manager.activeFactory, factory) ||
            !Endpoint.Has(manager.objectRenderers, before.modelIndex) ||
            manager.objectRenderers[before.modelIndex] is not InserterRenderer renderer || renderer.isPrebuild ||
            !ReferenceEquals(renderer.manager, manager) || !ReferenceEquals(renderer.objectDesc, desc) ||
            !Endpoint.Has(renderer.instPool, before.modelId) || !Endpoint.Has(renderer.pose2Pool, before.modelId) ||
            before.modelId >= renderer.instCursor || renderer.instPool[before.modelId].objId != (uint)sorterId ||
            powerRenderer is null || !ReferenceEquals(powerRenderer.powerSystem, powerSystem) ||
            !Endpoint.Has(powerRenderer.consumerArr, power.ConsumerId) || powerRenderer.consumerBuffer is null)
            return false;

        PowerDiskRD beforeDisk = powerRenderer.consumerArr[power.ConsumerId];
        PowerDiskRD afterDisk = beforeDisk;
        afterDisk.x = power.After.plugPos.x;
        afterDisk.y = power.After.plugPos.y;
        afterDisk.z = power.After.plugPos.z;
        afterDisk.netId = (uint)power.After.networkId;
        var prepared = new LiveDerivedState(factory, planet, model, before, after, beforePose, afterPose, hash, powerSystem,
            power, physics, colliderChunk, beforeCollider, afterCollider, beforeSign, afterSign, warningSystem,
            beforeWarning, afterWarning, manager, renderer, powerRenderer, beforeDisk, afterDisk);
        if (!prepared.MatchesBefore()) return false;
        state = prepared;
        reason = string.Empty;
        return true;
    }

    internal bool MatchesBefore() => OwnsEntity() && entities[before.id].Equals(before) &&
        poses[before.inserterId].Equals(beforePose) && MatchesRecords(afterMove: false) &&
        MatchesModel(before, beforePose) && MatchesPowerDisk(beforeDisk);

    internal bool MatchesAfter()
    {
        EntityData expected = after;
        expected.hashAddress = AfterHashAddress;
        return OwnsEntity() && entities[before.id].Equals(expected) && poses[before.inserterId].Equals(afterPose) &&
            MatchesRecords(afterMove: true) && (refreshed ? MatchesModel(after, afterPose) && MatchesPowerDisk(afterDisk) :
                !modelAttempted && !powerRenderAttempted && MatchesModel(before, beforePose) && MatchesPowerDisk(beforeDisk));
    }

    internal void Apply()
    {
        if (!OwnsEntity() || !entities[before.id].Equals(after) || !poses[before.inserterId].Equals(afterPose) ||
            !MatchesRecords(afterMove: false) || !MatchesModel(before, beforePose) || !MatchesPowerDisk(beforeDisk))
            throw new InvalidOperationException("Sorter derived records changed after preparation.");

        hash.Apply();
        entities[before.id].hashAddress = AfterHashAddress;
        power.Apply();
        if (!afterCollider.Equals(beforeCollider))
        {
            colliderChanged = true;
            physics.SetColliderData(before.colliderId, afterCollider);
        }
        signAttempted = true;
        WriteSign(afterSign);
        if (warnings is not null)
        {
            warningAttempted = true;
            warnings[before.warningId].localPos = afterWarning.localPos;
        }
    }

    internal void Refresh()
    {
        if (refreshed || !MatchesAfter()) throw new InvalidOperationException("Sorter render targets changed before refresh.");
        modelAttempted = true;
        manager.AlterModel(before.modelIndex, before.modelId, before.id, after.pos, after.rot);
        powerRenderAttempted = true;
        WritePowerDisk(afterDisk);
        // The normal PlanetPhysics.LateUpdate consumes dirty set by SetColliderData, retaining
        // pending refreshes for other objects. SignData is uploaded by FactoryModel.Draw.
        refreshed = true;
    }

    internal bool Restore()
    {
        bool ok = true;
        if (warningAttempted)
        {
            try
            {
                if (warnings is null || !OwnsWarning()) ok = false;
                else
                {
                    Vector3 current = warnings[before.warningId].localPos;
                    if (!current.Equals(beforeWarning.localPos) && !current.Equals(afterWarning.localPos)) ok = false;
                    else warnings[before.warningId].localPos = beforeWarning.localPos;
                }
            }
            catch { ok = false; }
        }
        if (signAttempted)
        {
            try
            {
                if (!ReferenceEquals(factory.entitySignPool, signs) || !ReferenceEquals(factory.entityPool, entities) ||
                    entities[before.id].id != before.id || entities[before.id].inserterId != before.inserterId ||
                    !(MatchesSignPosition(signs[before.id], beforeSign) || MatchesSignPosition(signs[before.id], afterSign))) ok = false;
                else WriteSign(beforeSign);
            }
            catch { ok = false; }
        }
        if (colliderChanged)
        {
            try
            {
                if (!MatchesCollider(beforeCollider) && !MatchesCollider(afterCollider)) ok = false;
                else
                {
                    // Neither Apply nor Refresh consumes the dirty flag: the native near-field
                    // objects still show the old box until LateUpdate. Restore the original dirty
                    // flag on this synchronous rollback, including pending unrelated updates.
                    bool nativeAlreadyRefreshed = !physics.isPlanetPhysicsColliderDirty && MatchesCollider(afterCollider);
                    if (!MatchesCollider(beforeCollider)) physics.SetColliderData(before.colliderId, beforeCollider);
                    physics.isPlanetPhysicsColliderDirty = beforeColliderDirty || nativeAlreadyRefreshed;
                }
            }
            catch { ok = false; }
        }
        try { if (!ReferenceEquals(factory.powerSystem, powerSystem) || !power.Restore()) ok = false; }
        catch { ok = false; }
        try { if (!ReferenceEquals(factory.hashSystemStatic, hash.System) || !hash.Restore()) ok = false; }
        catch { ok = false; }
        // The caller has put back entity/pose/animation; use those old live values for the
        // original sorts' buffers even if a preceding rollback item reported a problem.
        if (modelAttempted)
        {
            try
            {
                if (!OwnsModel() || !OwnsEntity() || !entities[before.id].pos.Equals(before.pos) ||
                    !entities[before.id].rot.Equals(before.rot) || !poses[before.inserterId].Equals(beforePose)) ok = false;
                else manager.AlterModel(before.modelIndex, before.modelId, before.id, before.pos, before.rot);
            }
            catch { ok = false; }
        }
        if (powerRenderAttempted)
        {
            try
            {
                if (!MatchesPowerDisk(beforeDisk) && !MatchesPowerDisk(afterDisk)) ok = false;
                else WritePowerDisk(beforeDisk);
            }
            catch { ok = false; }
        }
        try { return MatchesBefore() && ok; }
        catch { return false; }
    }

    private bool OwnsEntity() => ReferenceEquals(factory.planet, planet) && ReferenceEquals(planet.factory, factory) &&
        planet.factoryLoaded && ReferenceEquals(GameMain.localPlanet, planet) && ReferenceEquals(planet.factoryModel, factoryModel) &&
        ReferenceEquals(factory.entityPool, entities) && entities[before.id].id == before.id &&
        entities[before.id].inserterId == before.inserterId && ReferenceEquals(factory.factorySystem.inserterPosePool, poses);

    private bool MatchesRecords(bool afterMove) => ReferenceEquals(factory.hashSystemStatic, hash.System) && hash.Matches(afterMove) &&
        ReferenceEquals(factory.powerSystem, powerSystem) && (afterMove ? power.MatchesAfter() : power.MatchesBefore()) &&
        MatchesCollider(afterMove ? afterCollider : beforeCollider) && MatchesSign(afterMove) && MatchesWarning(afterMove);

    private bool MatchesCollider(ColliderData expected)
    {
        int block = before.colliderId >> 20;
        int slot = before.colliderId & 0xFFFFF;
        return ReferenceEquals(planet.physics, physics) && physics.colChunks is { } chunks && (uint)block < (uint)chunks.Length &&
            ReferenceEquals(chunks[block], colliderChunk) && ReferenceEquals(colliderChunk.colliderPool, colliderPool) &&
            slot < colliderChunk.cursor && colliderPool[slot].Equals(expected);
    }

    private bool MatchesSign(bool afterMove) => ReferenceEquals(factory.entitySignPool, signs) &&
        signs[before.id].Equals(afterMove ? afterSign : beforeSign);

    private static bool MatchesSignPosition(SignData current, SignData expected) =>
        current.x.Equals(expected.x) && current.y.Equals(expected.y) && current.z.Equals(expected.z);

    private bool OwnsWarning() => warnings is not null && ReferenceEquals(factory.gameData?.warningSystem, warningSystem) &&
        ReferenceEquals(warningSystem?.warningPool, warnings) && warnings[before.warningId].id == beforeWarning.id &&
        warnings[before.warningId].objectId == beforeWarning.objectId && warnings[before.warningId].factoryId == beforeWarning.factoryId &&
        warnings[before.warningId].astroId == beforeWarning.astroId;

    private bool MatchesWarning(bool afterMove) => warnings is null ||
        (OwnsWarning() && warnings[before.warningId].Equals(afterMove ? afterWarning : beforeWarning));

    private bool OwnsModel() => ReferenceEquals(planet.factoryModel, factoryModel) &&
        ReferenceEquals(factoryModel.gpuiManager, manager) && ReferenceEquals(manager.activeFactory, factory) &&
        Endpoint.Has(manager.objectRenderers, before.modelIndex) && ReferenceEquals(manager.objectRenderers[before.modelIndex], renderer) &&
        ReferenceEquals(renderer.instPool, modelRoots) && ReferenceEquals(renderer.pose2Pool, modelEnds) &&
        before.modelId < renderer.instCursor && modelRoots[before.modelId].objId == (uint)before.id;

    private bool MatchesModel(EntityData entity, InserterPose pose)
    {
        if (!OwnsModel()) return false;
        GPUOBJECT root = modelRoots[before.modelId];
        ADDPOSE end = modelEnds[before.modelId];
        return root.posx.Equals(entity.pos.x) && root.posy.Equals(entity.pos.y) && root.posz.Equals(entity.pos.z) &&
            root.rotx.Equals(entity.rot.x) && root.roty.Equals(entity.rot.y) && root.rotz.Equals(entity.rot.z) && root.rotw.Equals(entity.rot.w) &&
            end.px.Equals(pose.pos2.x) && end.py.Equals(pose.pos2.y) && end.pz.Equals(pose.pos2.z) &&
            end.rx.Equals(pose.rot2.x) && end.ry.Equals(pose.rot2.y) && end.rz.Equals(pose.rot2.z) && end.rw.Equals(pose.rot2.w) &&
            end.t1.Equals((float)pose.t1) && end.t2.Equals((float)pose.t2);
    }

    private bool OwnsPowerDisk() => ReferenceEquals(planet.factoryModel, factoryModel) &&
        ReferenceEquals(factoryModel.powerSystemRenderer, powerRenderer) &&
        ReferenceEquals(powerRenderer.powerSystem, powerSystem) && ReferenceEquals(powerRenderer.consumerArr, disks) &&
        ReferenceEquals(powerRenderer.consumerBuffer, diskBuffer);

    private bool MatchesPowerDisk(PowerDiskRD value) => OwnsPowerDisk() && disks[power.ConsumerId].Equals(value);

    private void WritePowerDisk(PowerDiskRD value)
    {
        if (!OwnsPowerDisk()) throw new InvalidOperationException("Power display allocation no longer owns the sorter.");
        // Equivalent to the relevant row in RefreshPowerConsumers, without scanning the
        // entire consumer pool or uploading the unmodified node/generator/exchanger buffers.
        disks[power.ConsumerId] = value;
        diskBuffer.SetData(disks, power.ConsumerId, power.ConsumerId, 1);
    }

    private void WriteSign(SignData value)
    {
        ref SignData sign = ref signs[before.id];
        (sign.x, sign.y, sign.z) = (value.x, value.y, value.z);
    }

    private static bool TryBind(ColliderData original, int entityId, EntityData entity, InserterPose pose, out ColliderData bound)
    {
        bound = default;
        Vector3 delta = pose.pos2 - entity.pos;
        Vector3 up = entity.rot * Vector3.up + pose.rot2 * Vector3.up;
        if (!Endpoint.IsFinite(delta) || !Endpoint.IsFinite(up) || delta.sqrMagnitude < 0.0001f || up.sqrMagnitude < 0.0001f ||
            Vector3.Cross(delta.normalized, up.normalized).sqrMagnitude < 0.0001f) return false;
        Vector3 centre = Vector3.Lerp(entity.pos, pose.pos2, 0.5f);
        Quaternion rotation = Quaternion.LookRotation(delta, up.normalized);
        original.ext.z = Mathf.Max(0.1f, Vector3.Distance(pose.pos2, entity.pos) * 0.5f + original.ext.z);
        bound = original.BindToObject(entityId, 0, EObjectType.None, centre, rotation);
        return Endpoint.IsFinite(bound.pos) && Endpoint.IsFinite(bound.ext) && Endpoint.IsFinite(bound.q);
    }

    private static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
    private static bool Near(Vector3 a, Vector3 b, float tolerance) => (a - b).sqrMagnitude <= tolerance * tolerance;
    private static bool IsUnit(Quaternion q) => Math.Abs(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w - 1f) < 0.01f;
    private static bool SameRotation(Quaternion a, Quaternion b, float squaredTolerance)
    {
        float d = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
        float s = d < 0f ? -1f : 1f;
        float x = a.x - b.x * s, y = a.y - b.y * s, z = a.z - b.z * s, w = a.w - b.w * s;
        return x * x + y * y + z * z + w * w <= squaredTolerance;
    }

    // The persistent address encodes (bucket, in-bucket slot), not a backing-array offset.
    // In the ordinary case touch two entries, two cursors and at most one recycle slot.
    // Only a full destination bucket gets a prepared (unpublished) copy of the three packed
    // buffers. Growing a segment never changes any other object's encoded address.
    internal sealed class StaticHashMove
    {
        private const int Shift = 22;
        private const int SlotMask = (1 << Shift) - 1;
        internal HashSystem System { get; }
        internal int AfterAddress { get; }
        private readonly int objectId, oldBucket, newBucket, sourceSlot, targetSlot;
        private readonly int sourceCursor, sourceRecycleCount, targetCursor, targetRecycleCount;
        private readonly int sourceRecycleValue, targetValue;
        private readonly int sourceBase, sourceEnd, targetBase, targetEnd;
        private readonly int nextSourceBase, nextSourceEnd, nextTargetBase, nextTargetEnd;
        private readonly int[] oldPool, oldRecycle, oldOffsets, cursors, recycleCursors;
        private readonly int[] nextPool, nextRecycle, nextOffsets;
        private readonly int[]? originalCursors, originalRecycleCursors;
        private readonly bool grow;
        private bool attempted;
        private bool ChangesBucket => oldBucket != newBucket;
        private int SourceRecycleIndex => sourceBase + sourceRecycleCount;
        private int TargetIndex => nextTargetBase + targetSlot;

        private StaticHashMove(HashSystem system, int objectId, int oldBucket, int newBucket, int sourceSlot,
            int targetSlot, bool grow, int[] nextPool, int[] nextRecycle, int[] nextOffsets)
        {
            System = system;
            (this.objectId, this.oldBucket, this.newBucket, this.sourceSlot, this.targetSlot, this.grow) =
                (objectId, oldBucket, newBucket, sourceSlot, targetSlot, grow);
            (oldPool, oldRecycle, oldOffsets, cursors, recycleCursors) =
                (system.hashPool, system.hashRecycle, system.bucketOffsets, system.bucketCursors, system.bucketRecycleCursors);
            (this.nextPool, this.nextRecycle, this.nextOffsets) = (nextPool, nextRecycle, nextOffsets);
            (sourceBase, sourceEnd) = (oldOffsets[oldBucket], oldOffsets[oldBucket + 1]);
            (targetBase, targetEnd) = (oldOffsets[newBucket], oldOffsets[newBucket + 1]);
            (nextSourceBase, nextSourceEnd) = (nextOffsets[oldBucket], nextOffsets[oldBucket + 1]);
            (nextTargetBase, nextTargetEnd) = (nextOffsets[newBucket], nextOffsets[newBucket + 1]);
            sourceCursor = cursors[oldBucket];
            sourceRecycleCount = recycleCursors[oldBucket];
            targetCursor = cursors[newBucket];
            targetRecycleCount = recycleCursors[newBucket];
            sourceRecycleValue = ChangesBucket ? oldRecycle[SourceRecycleIndex] : 0;
            targetValue = ChangesBucket ? nextPool[TargetIndex] : objectId;
            if (grow)
            {
                originalCursors = (int[])cursors.Clone();
                originalRecycleCursors = (int[])recycleCursors.Clone();
            }
            AfterAddress = (newBucket << Shift) | targetSlot;
        }

        internal static bool TryPrepare(HashSystem system, int id, int address, Vector3 oldPos, Vector3 newPos,
            out StaticHashMove? result)
        {
            result = null;
            if (!Endpoint.IsFinite(oldPos) || !Endpoint.IsFinite(newPos) || HashSystem.bucketMap is null ||
                HashSystem.cellSize <= 0f || !Finite(HashSystem.cellSize) || system.bucketCursors?.Length != HashSystem.bucketCount)
                return false;
            return TryPrepareSlots(system, id, address, system.GetBucketIdxAtPoint(oldPos), system.GetBucketIdxAtPoint(newPos), out result);
        }

        // Bucket selection remains native. The slot transaction is independently testable
        // without replacing the shared planet grid in a running game.
        internal static bool TryPrepareSlots(HashSystem system, int id, int address, int expectedOldBucket, int newBucket,
            out StaticHashMove? result)
        {
            result = null;
            if (id <= 0 || id > 0xFFFFFFF || address < 0 ||
                system.hashPool is null || system.hashRecycle is null || system.hashRecycle.Length != system.hashPool.Length ||
                system.bucketOffsets is null || system.bucketCursors is null || system.bucketRecycleCursors is null) return false;
            int count = system.bucketCursors.Length;
            if (count <= 0 || count > 512 || system.bucketOffsets.Length != count + 1 ||
                system.bucketRecycleCursors.Length != count) return false;
            int oldBucket = address >> Shift, sourceSlot = address & SlotMask;
            if (expectedOldBucket != oldBucket || (uint)oldBucket >= (uint)count ||
                (uint)newBucket >= (uint)count || !ValidBucket(system, oldBucket) || !ValidBucket(system, newBucket) ||
                sourceSlot >= system.bucketCursors[oldBucket] || system.hashPool[system.bucketOffsets[oldBucket] + sourceSlot] != id)
                return false;

            int[] pool = system.hashPool, recycle = system.hashRecycle, offsets = system.bucketOffsets;
            int sourceRecycleCount = system.bucketRecycleCursors[oldBucket];
            int sourceCursor = system.bucketCursors[oldBucket];
            int srcBase = offsets[oldBucket];
            if (sourceRecycleCount >= sourceCursor) return false;
            for (int i = 0; i < sourceRecycleCount; i++)
                if (recycle[srcBase + i] == sourceSlot) return false;
            for (int i = 0; i < sourceCursor; i++)
                if (i != sourceSlot && pool[srcBase + i] == id) return false;

            int targetSlot = sourceSlot;
            bool grow = false;
            if (oldBucket != newBucket)
            {
                int targetBase = offsets[newBucket];
                if (oldBucket < newBucket ? offsets[oldBucket + 1] > targetBase : offsets[newBucket + 1] > srcBase)
                    return false;
                int targetRecycleCount = system.bucketRecycleCursors[newBucket];
                int targetCursor = system.bucketCursors[newBucket];
                int capacity = offsets[newBucket + 1] - targetBase;
                for (int i = 0; i < targetCursor; i++)
                    if (pool[targetBase + i] == id) return false;
                if (targetRecycleCount > 0)
                {
                    targetSlot = recycle[targetBase + targetRecycleCount - 1];
                    if ((uint)targetSlot >= (uint)targetCursor || pool[targetBase + targetSlot] != 0) return false;
                    for (int i = 0; i < targetRecycleCount - 1; i++)
                        if (recycle[targetBase + i] == targetSlot) return false;
                }
                else
                {
                    targetSlot = targetCursor;
                    if (targetSlot > SlotMask) return false;
                    // Native Add expands on equality too; do not publish a full live segment
                    // at the limit without the expected spare slot for the next native Add.
                    if (targetSlot >= capacity - 1)
                    {
                        grow = true;
                        int end = offsets[newBucket + 1], used = offsets[count];
                        if (end > used || used > pool.Length || capacity > (SlotMask + 1) / 2 || used > int.MaxValue - capacity)
                            return false;
                        for (int i = 1; i <= count; i++)
                            if (offsets[i] <= offsets[i - 1]) return false;
                        int length = Math.Max(pool.Length, used + capacity);
                        var grownPool = new int[length];
                        var grownRecycle = new int[length];
                        var grownOffsets = (int[])offsets.Clone();
                        Array.Copy(pool, 0, grownPool, 0, end);
                        Array.Copy(pool, end, grownPool, end + capacity, used - end);
                        Array.Copy(recycle, 0, grownRecycle, 0, end);
                        Array.Copy(recycle, end, grownRecycle, end + capacity, used - end);
                        for (int i = newBucket + 1; i <= count; i++) grownOffsets[i] += capacity;
                        pool = grownPool;
                        recycle = grownRecycle;
                        offsets = grownOffsets;
                    }
                    if (pool[offsets[newBucket] + targetSlot] != 0) return false;
                }
            }
            result = new StaticHashMove(system, id, oldBucket, newBucket, sourceSlot, targetSlot, grow, pool, recycle, offsets);
            return result.Matches(false);
        }

        private static bool ValidBucket(HashSystem system, int bucket)
        {
            int begin = system.bucketOffsets[bucket], end = system.bucketOffsets[bucket + 1];
            int cursor = system.bucketCursors[bucket], recycled = system.bucketRecycleCursors[bucket];
            return begin >= 0 && end > begin && end <= system.hashPool.Length && cursor >= 0 && cursor <= end - begin &&
                recycled >= 0 && recycled <= cursor && end - begin <= SlotMask + 1;
        }

        internal bool Matches(bool afterMove)
        {
            int[] pool = afterMove ? nextPool : oldPool;
            int[] recycle = afterMove ? nextRecycle : oldRecycle;
            int[] offsets = afterMove ? nextOffsets : oldOffsets;
            if (!ReferenceEquals(System.hashPool, pool) || !ReferenceEquals(System.hashRecycle, recycle) ||
                !ReferenceEquals(System.bucketOffsets, offsets) || !ReferenceEquals(System.bucketCursors, cursors) ||
                !ReferenceEquals(System.bucketRecycleCursors, recycleCursors) || cursors[oldBucket] != sourceCursor ||
                offsets[oldBucket] != (afterMove ? nextSourceBase : sourceBase) ||
                offsets[oldBucket + 1] != (afterMove ? nextSourceEnd : sourceEnd) ||
                offsets[newBucket] != (afterMove ? nextTargetBase : targetBase) ||
                offsets[newBucket + 1] != (afterMove ? nextTargetEnd : targetEnd)) return false;
            int srcBase = offsets[oldBucket];
            if (!ChangesBucket) return pool[srcBase + sourceSlot] == objectId;
            if (pool[srcBase + sourceSlot] != (afterMove ? 0 : objectId) ||
                recycleCursors[oldBucket] != sourceRecycleCount + (afterMove ? 1 : 0) ||
                recycle[srcBase + sourceRecycleCount] != (afterMove ? sourceSlot : sourceRecycleValue) ||
                cursors[newBucket] != targetCursor + (afterMove && targetRecycleCount == 0 ? 1 : 0) ||
                recycleCursors[newBucket] != targetRecycleCount - (afterMove && targetRecycleCount > 0 ? 1 : 0)) return false;
            if (!afterMove && grow && targetSlot >= targetEnd - targetBase) return true;
            int dstBase = offsets[newBucket];
            return pool[dstBase + targetSlot] == (afterMove ? objectId : targetValue) &&
                (targetRecycleCount == 0 || recycle[dstBase + targetRecycleCount - 1] == targetSlot);
        }

        // Expanding is exceptional. Before copying a prepared layout into service (and before
        // republishing old arrays), confirm the packed active entries and recycle stacks did
        // not change elsewhere. Do not discard another object's late legal edit on rollback.
        private bool SameGrownContents(bool afterMove)
        {
            if (originalCursors is null || originalRecycleCursors is null) return false;
            int extra = (targetEnd - targetBase);
            for (int b = 0; b < cursors.Length; b++)
            {
                if (nextOffsets[b] - oldOffsets[b] != (b > newBucket ? extra : 0) ||
                    cursors[b] != originalCursors[b] + (afterMove && b == newBucket ? 1 : 0) ||
                    recycleCursors[b] != originalRecycleCursors[b] + (afterMove && b == oldBucket ? 1 : 0)) return false;
                for (int slot = 0; slot < originalCursors[b]; slot++)
                {
                    if (afterMove && b == oldBucket && slot == sourceSlot) continue;
                    if (oldPool[oldOffsets[b] + slot] != nextPool[nextOffsets[b] + slot]) return false;
                }
                for (int slot = 0; slot < originalRecycleCursors[b]; slot++)
                    if (oldRecycle[oldOffsets[b] + slot] != nextRecycle[nextOffsets[b] + slot]) return false;
            }
            return true;
        }

        internal void Apply()
        {
            if (!Matches(false) || (grow && !SameGrownContents(false)))
                throw new InvalidOperationException("Sorter hash index changed after preparation.");
            if (!ChangesBucket) return;
            attempted = true;
            int srcBase = nextSourceBase;
            nextPool[TargetIndex] = objectId;
            nextPool[srcBase + sourceSlot] = 0;
            nextRecycle[srcBase + sourceRecycleCount] = sourceSlot;
            if (grow)
            {
                System.hashPool = nextPool;
                System.hashRecycle = nextRecycle;
                System.bucketOffsets = nextOffsets;
            }
            recycleCursors[oldBucket] = sourceRecycleCount + 1;
            if (targetRecycleCount > 0) recycleCursors[newBucket] = targetRecycleCount - 1;
            else cursors[newBucket] = targetCursor + 1;
        }

        internal bool Restore()
        {
            if (!attempted || Matches(false)) return Matches(false);
            if (!Matches(true)) return false;
            bool discardExpansion = grow && SameGrownContents(true);
            if (discardExpansion)
            {
                System.hashPool = oldPool;
                System.hashRecycle = oldRecycle;
                System.bucketOffsets = oldOffsets;
            }
            else
            {
                nextPool[nextSourceBase + sourceSlot] = objectId;
                nextPool[TargetIndex] = targetValue;
                nextRecycle[nextSourceBase + sourceRecycleCount] = sourceRecycleValue;
            }
            recycleCursors[oldBucket] = sourceRecycleCount;
            recycleCursors[newBucket] = targetRecycleCount;
            cursors[newBucket] = targetCursor;
            // If another writer intervened, keep its expanded layout rather than restore
            // stale arrays; trigger the outer rollback-failed gate even with this sorter back.
            return (!grow || discardExpansion) && Matches(false);
        }
    }
}
