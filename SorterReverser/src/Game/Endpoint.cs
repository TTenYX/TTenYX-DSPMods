using System;
using SorterReverser.Core;
using UnityEngine;

namespace SorterReverser.Game;

internal readonly struct Endpoint
{
    internal readonly Port Port;
    internal readonly EFactoryIOTargetType Type;
    internal readonly int Component;
    internal readonly short Offset;
    internal readonly int PathId;
    internal readonly int Sample;
    internal readonly Vector3 SamplePosition;
    private readonly Quaternion sampleRotation;
    private readonly EntityData entity;
    private readonly CargoPath? cargoPath;
    private readonly int pathLength;
    private readonly BeltComponent belt;
    private readonly Pose buildingSlot;

    private Endpoint(Port port, EFactoryIOTargetType type, int component, short offset, EntityData entity,
        Pose buildingSlot = default, CargoPath? cargoPath = null, BeltComponent belt = default, int sample = -1)
    {
        (Port, Type, Component, Offset, this.entity, this.buildingSlot, this.cargoPath, this.belt, Sample) =
            (port, type, component, offset, entity, buildingSlot, cargoPath, belt, sample);
        PathId = cargoPath?.id ?? 0;
        pathLength = cargoPath?.pathLength ?? 0;
        SamplePosition = cargoPath is null ? default : cargoPath.pointPos[sample];
        sampleRotation = cargoPath is null ? default : cargoPath.pointRot[sample];
    }

    internal uint TypedId => (uint)Type | (uint)Component;
    internal byte PoseType => Type == EFactoryIOTargetType.Belt ? (byte)0 : (byte)1;
    internal bool CareNeeds => entity.assemblerId > 0 || entity.labId > 0 || entity.stationId > 0 ||
        entity.ejectorId > 0 || entity.siloId > 0;
    internal int ProtoId => entity.protoId;
    internal int GeneratorId => entity.powerGenId;

    internal bool SameAs(Endpoint other) => Port.Entity == other.Port.Entity && Port.Slot == other.Port.Slot &&
        TypedId == other.TypedId && Offset == other.Offset && PathId == other.PathId && Sample == other.Sample &&
        entity.protoId == other.entity.protoId && entity.modelIndex == other.entity.modelIndex &&
        entity.pos.Equals(other.entity.pos) && entity.rot.Equals(other.entity.rot) && entity.tilt.Equals(other.entity.tilt) &&
        ReferenceEquals(cargoPath, other.cargoPath) && pathLength == other.pathLength && belt.Equals(other.belt) &&
        SamplePosition.Equals(other.SamplePosition) && sampleRotation.Equals(other.sampleRotation) &&
        buildingSlot.position.Equals(other.buildingSlot.position) && buildingSlot.rotation.Equals(other.buildingSlot.rotation);

    public override string ToString() => Type == EFactoryIOTargetType.Belt
        ? $"{Port} {Type}#{Component} path={PathId} sample={Sample} offset={Offset}"
        : $"{Port} {Type}#{Component}";

    internal static bool TryRead(PlanetFactory factory, Port port, short offset,
        Func<int, PrefabDesc?> resolveModel, out Endpoint endpoint, out string reason)
    {
        endpoint = default;
        if (!IsLive(factory, port.Entity)) { reason = "entity is missing"; return false; }
        EntityData entity = factory.entityPool[port.Entity];
        if (entity.beltId > 0)
        {
            CargoTraffic? traffic = factory.cargoTraffic;
            if (port.Slot < 4 || port.Slot >= 12 || traffic is null || !Has(traffic.beltPool, entity.beltId))
            { reason = "not an existing belt sorter slot"; return false; }
            BeltComponent belt = traffic.beltPool[entity.beltId];
            if (belt.id != entity.beltId || belt.entityId != entity.id ||
                belt.segPathId >= traffic.pathCursor || !Has(traffic.pathPool, belt.segPathId))
            { reason = "belt/path ownership does not match"; return false; }
            CargoPath? path = traffic.pathPool[belt.segPathId];
            if (path is null || path.id != belt.segPathId || path.belts == null || !path.belts.Contains(belt.id) ||
                !VanillaRules.TryKeepBeltSample(belt.segIndex, belt.segLength, belt.segPivotOffset,
                    path.pathLength, offset, out int sample) || path.pointPos is null || path.pointRot is null ||
                sample >= path.pointPos.Length || sample >= path.pointRot.Length ||
                !IsFinite(path.pointPos[sample]) || !IsFinite(path.pointRot[sample]))
            { reason = "the stored belt sample is outside its original segment or would be clamped"; return false; }
            endpoint = new Endpoint(port, EFactoryIOTargetType.Belt, belt.id, offset, entity, cargoPath: path, belt: belt, sample: sample);
        }
        else
        {
            PrefabDesc? desc = resolveModel(entity.modelIndex);
            if (desc?.slotPoses is null || port.Slot < 0 || port.Slot >= desc.slotPoses.Length ||
                (entity.powerGenId <= 0 && offset != 0))
            { reason = "not an original building sorter slot with zero offset"; return false; }
            if (desc.multiLevel && !desc.multiLevelAllowPortsOrSlots)
            {
                factory.ReadObjectConn(entity.id, 14, out _, out int below, out _);
                if (below != 0) { reason = "the original slot is disabled above the base level"; return false; }
            }
            Pose buildingSlot = desc.slotPoses[port.Slot];
            if (!IsFinite(buildingSlot.position) || !IsFinite(buildingSlot.rotation))
            { reason = "the original building slot pose is invalid"; return false; }
            if (entity.assemblerId > 0 && desc.isAssembler && Has(factory.factorySystem.assemblerPool, entity.assemblerId))
            {
                AssemblerComponent assembler = factory.factorySystem.assemblerPool[entity.assemblerId];
                if (assembler.id != entity.assemblerId || assembler.entityId != entity.id)
                { reason = "assembler ownership does not match"; return false; }
                endpoint = new Endpoint(port, EFactoryIOTargetType.Assembler, assembler.id, 0, entity, buildingSlot);
            }
            else if (entity.storageId > 0 && entity.assemblerId == 0 && entity.ejectorId == 0 && entity.siloId == 0 &&
                     entity.battleBaseId == 0 && desc.isStorage && factory.factoryStorage?.storagePool is { } pool && Has(pool, entity.storageId))
            {
                StorageComponent? storage = pool[entity.storageId];
                if (storage is null || storage.id != entity.storageId || storage.entityId != entity.id)
                { reason = "storage ownership does not match"; return false; }
                endpoint = new Endpoint(port, EFactoryIOTargetType.Storage, storage.id, 0, entity, buildingSlot);
            }
            else if (entity.ejectorId > 0 && desc.isEjector && Has(factory.factorySystem.ejectorPool, entity.ejectorId))
            {
                var entry = factory.factorySystem.ejectorPool[entity.ejectorId];
                if (entry.id != entity.ejectorId || entry.entityId != entity.id)
                { reason = "ejector ownership does not match"; return false; }
                endpoint = new Endpoint(port, EFactoryIOTargetType.Ejector, entry.id, 0, entity, buildingSlot);
            }
            else if (entity.siloId > 0 && desc.isSilo && Has(factory.factorySystem.siloPool, entity.siloId))
            {
                var entry = factory.factorySystem.siloPool[entity.siloId];
                if (entry.id != entity.siloId || entry.entityId != entity.id)
                { reason = "silo ownership does not match"; return false; }
                endpoint = new Endpoint(port, EFactoryIOTargetType.Silo, entry.id, 0, entity, buildingSlot);
            }
            else if (entity.stationId > 0 && desc.isStation && factory.transport?.stationPool is { } stations && Has(stations, entity.stationId))
            {
                var entry = stations[entity.stationId];
                if (entry is null || entry.id != entity.stationId || entry.entityId != entity.id || entry.isCollector || entry.isVeinCollector)
                { reason = "station ownership or sorter ports are invalid"; return false; }
                endpoint = new Endpoint(port, EFactoryIOTargetType.Station, entry.id, 0, entity, buildingSlot);
            }
            else if (entity.labId > 0 && desc.isLab && Has(factory.factorySystem.labPool, entity.labId))
            {
                var entry = factory.factorySystem.labPool[entity.labId];
                if (entry.id != entity.labId || entry.entityId != entity.id)
                { reason = "lab ownership does not match"; return false; }
                endpoint = new Endpoint(port, EFactoryIOTargetType.Lab, entry.id, 0, entity, buildingSlot);
            }
            else if (entity.powerGenId > 0 && desc.isPowerGen && factory.powerSystem?.genPool is { } generators && Has(generators, entity.powerGenId))
            {
                var entry = generators[entity.powerGenId];
                if (entry.id != entity.powerGenId || entry.entityId != entity.id || entry.gamma || entry.fuelMask <= 0 || entry.fuelMask >= ItemProto.fuelNeeds.Length)
                { reason = "generator does not support paired fuel transfer"; return false; }
                // The stored pickup offset for a pair is checked separately. It is not geometry.
                endpoint = new Endpoint(port, EFactoryIOTargetType.PowerGen, entry.id, 0, entity, buildingSlot);
            }
            else
            { reason = "this building has no proven reversible sorter port"; return false; }
        }
        if (endpoint.Component > 0xFFFFFF) { reason = "typed component ID exceeds vanilla's 24-bit range"; return false; }
        reason = string.Empty;
        return true;
    }

    internal static bool Has<T>(T[]? pool, int id) => pool is not null && id > 0 && id < pool.Length;
    internal static bool IsLive(PlanetFactory factory, int id)
        => Has(factory.entityPool, id) && factory.entityPool[id].id == id;
    internal static bool IsFinite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
    internal static bool IsFinite(Quaternion q) => Finite(q.x) && Finite(q.y) && Finite(q.z) && Finite(q.w);
    private static bool Finite(float f) => !float.IsInfinity(f) && !float.IsNaN(f);
}
