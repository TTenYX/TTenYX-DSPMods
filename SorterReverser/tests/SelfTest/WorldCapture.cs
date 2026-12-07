using System;
using System.Collections.Generic;
using System.Linq;
using SorterReverser.Game;
using UnityEngine;

namespace SorterReverser.Tests;

// Reads only the open panel's current sorter. Never changes selection, builds an entity,
// invokes a production write path, advances simulation, or saves a game.
internal static class WorldCapture
{
    internal static bool TryRead(List<string> lines)
    {
        UIRoot root = UIRoot.instance;
        if (root == null || !GameMain.isRunning) return false;
        UIInserterWindow? window = root.uiGame?.inserterWindow;
        if (window == null || !window.active || window.factory is not { } factory ||
            !ReferenceEquals(GameMain.localPlanet?.factory, factory) ||
            !ReferenceEquals(GameMain.data?.localLoadedPlanetFactory, factory)) return false;
        FactorySystem system = factory.factorySystem;
        int index = window.inserterId;
        if (system is null || !Endpoint.Has(system.inserterPool, index) || !Endpoint.Has(system.inserterPosePool, index))
            return false;
        InserterComponent s = system.inserterPool[index];
        if (s.id != index || !Endpoint.IsLive(factory, s.entityId)) return false;
        EntityData entity = factory.entityPool[s.entityId];
        if (entity.inserterId != index || !CanReadRow(factory, entity.id)) return false;
        InserterPose p = system.inserterPosePool[index];
        lines.Add($"planet={factory.planetId} tick={GameMain.gameTick} sorter={entity.id}:{index} proto={entity.protoId} model={entity.modelIndex}:{entity.modelId}");
        lines.Add($"stage={s.stage} time={s.time} item={s.itemId}/{s.itemCount}/{s.itemInc}/{s.stackCount} grade={s.grade} filter={s.filter} stack={s.stackInput}/{s.stackOutput} bidirectional={s.bidirectional} careNeeds={s.careNeeds}");
        lines.Add($"pick-pose={Vec(entity.pos)} {Rot(entity.rot)} t1={p.t1}; insert-pose={Vec(p.pos2)} {Rot(p.rot2)} t2={p.t2}");
        lines.Add(FormattableString.Invariant($"alt={entity.alt:R} simpleHash=0x{entity.simpleHash.bits:x8} hashAddress={entity.hashAddress} minimap={entity.mmblockId} audio={entity.audioId} warning={entity.warningId}"));
        ReadPort(lines, factory, entity.id, 1, s.pickTarget, s.pickTargetTypedId, s.pickOffset);
        ReadPort(lines, factory, entity.id, 0, s.insertTarget, s.insertTargetTypedId, s.insertOffset);
        if (factory.powerSystem?.consumerPool is { } consumers && Endpoint.Has(consumers, s.pcId))
        {
            PowerConsumerComponent pc = consumers[s.pcId];
            lines.Add(FormattableString.Invariant($"power={pc.id}:{pc.entityId} network={pc.networkId} plug={Vec(pc.plugPos)} altitude={pc.plugAlt:R} energy={pc.requiredEnergy}/{pc.idleEnergyPerTick}/{pc.workEnergyPerTick}"));
            var nets = factory.powerSystem.netPool;
            if (nets is not null && (uint)pc.networkId < (uint)nets.Length && nets[pc.networkId] is { } net)
                lines.Add($"power member={net.consumers.Contains(pc.id)} nodes={string.Join(",", net.nodes.Where(n => n.consumers.Contains(pc.id)).Select(n => n.id))}");
        }
        int collider = entity.colliderId;
        int block = collider >> 20;
        if (collider > 0 && factory.planet.physics?.colChunks is { } chunks &&
            (uint)block < (uint)chunks.Length && Endpoint.Has(chunks[block]?.colliderPool, collider & 0xFFFFF))
        {
            ColliderData c = chunks[block].colliderPool[collider & 0xFFFFF];
            lines.Add($"collider={collider} block={block} link={c.link} owner={c.objId}:{c.objType} usage={c.usage} pos={Vec(c.pos)} rotation={Rot(c.q)} extents={Vec(c.ext)}");
        }
        return true;
    }

    private static void ReadPort(List<string> lines, PlanetFactory factory, int sorter, int slot, int target, uint typed, short offset)
    {
        factory.ReadObjectConn(sorter, slot, out bool output, out int entityId, out int port);
        lines.Add($"slot={slot} output={output} edge={entityId}:{port} runtime={target} typed=0x{typed:x8} offset={offset}");
        if (!Endpoint.IsLive(factory, entityId) || !CanReadRow(factory, entityId) || (uint)port >= 16) return;
        factory.ReadObjectConn(entityId, port, out bool backOutput, out int backId, out int backSlot);
        EntityData e = factory.entityPool[entityId];
        lines.Add(FormattableString.Invariant($"  reverse-record={backId}:{backSlot} output={backOutput} proto={e.protoId} model={e.modelIndex} pos={Vec(e.pos)} rot={Rot(e.rot)} tilt={e.tilt:R}"));
        if (factory.cargoTraffic is not { } traffic || !Endpoint.Has(traffic.beltPool, e.beltId)) return;
        BeltComponent belt = traffic.beltPool[e.beltId];
        long sample = (long)belt.segIndex + belt.segPivotOffset + offset;
        lines.Add($"  belt={belt.id}:{belt.entityId} path={belt.segPathId} segment={belt.segIndex}+{belt.segLength} pivot={belt.segPivotOffset} nominal-sample={sample}");
        if (Endpoint.Has(traffic.pathPool, belt.segPathId) && traffic.pathPool[belt.segPathId] is { } path &&
            sample >= 0 && sample < path.pathLength && path.pointPos is { } points && sample < points.Length &&
            path.pointRot is { } rotations && sample < rotations.Length)
            lines.Add($"  path={path.id} length={path.pathLength} closed={path.closed} sample-pose={Vec(points[(int)sample])} {Rot(rotations[(int)sample])}");
    }

    private static bool CanReadRow(PlanetFactory factory, int id)
        => factory.entityConnPool != null && id > 0 && (id + 1L) * 16 <= factory.entityConnPool.Length;
    private static string Vec(Vector3 v) => FormattableString.Invariant($"({v.x:R},{v.y:R},{v.z:R})");
    private static string Rot(Quaternion q) => FormattableString.Invariant($"({q.x:R},{q.y:R},{q.z:R},{q.w:R})");
}
