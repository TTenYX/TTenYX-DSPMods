using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutoMiner;

// Advanced miners placed by AutoMiner can run at 300%: MinerComponent.speed is an
// int where 10000 means 100% and 30000 means 300%. Vanilla saves this field with
// the factory and scales power by speed squared, so 300% costs nine times the
// energy. Only machines this mod places are touched.
internal static class MinerSpeed
{
    internal const int Boost = 30000;
    internal const int Vanilla = 10000;
    private const int PendingLimit = 64;

    // Entity ids come from their own pool: vanilla BuildFinally may hand out an
    // id unrelated to the prebuild id. Track the prebuild and resolve the real
    // entity through the game's own build notification.
    private static readonly List<(long Key, int Age)> pending = new();
    private static readonly HashSet<long> known = new();

    private static bool Enabled => AutoMinerPlugin.MinerSpeedEnabled;

    // A prebuild can be funded later by construction drones, so remember it until
    // its entity exists. Cheap enough to run every frame with an almost empty list.
    internal static void Track(PlanetFactory factory, int prebuildId)
    {
        if (!Enabled || factory == null || factory.planet == null || prebuildId <= 0) return;
        PlanetFactory.onFactoryBuildEntity -= OnBuilt;
        PlanetFactory.onFactoryBuildEntity += OnBuilt;
        var key = ((long)factory.planet.id << 32) | (uint)prebuildId;
        if (!known.Add(key)) return;
        if (pending.Count >= PendingLimit) Drop(0);
        pending.Add((key, 0));
    }

    internal static void Tick(PlanetFactory factory)
    {
        Sweep(factory);
        if (pending.Count == 0 || factory == null || factory.planet == null) return;
        for (var i = pending.Count - 1; i >= 0; --i)
        {
            var (key, age) = pending[i];
            var planet = (int)(key >> 32);
            var id = (int)(key & 0xFFFFFFFF);
            if (factory.planet.id == planet && !GhostExists(factory, id))
            {
                // Either the ghost became an entity (the build event handled it)
                // or it was cancelled. Drop both cases once the slot is free.
                Drop(i);
                continue;
            }
            if (++age > 20_000) { Drop(i); continue; }
            pending[i] = (key, age);
        }
    }

    private static float nextSweep;

    // The option is a planet-wide rule, so hand-built advanced miners are raised
    // too. Only built entities are touched; ghosts keep their itemRequired state.
    private static void Sweep(PlanetFactory factory)
    {
        if (factory?.factorySystem?.minerPool == null) return;
        var now = Time.unscaledTime;
        if (now < nextSweep) return;
        nextSweep = now + 2f;
        var miners = factory.factorySystem.minerPool;
        var entities = factory.entityPool;
        if (entities == null) return;
        var enabled = Enabled;
        for (var i = 1; i < factory.factorySystem.minerCursor && i < miners.Length; ++i)
        {
            ref var miner = ref miners[i];
            if (miner.id != i || miner.type != EMinerType.Vein || miner.entityId <= 0) continue;
            if (miner.entityId >= entities.Length || entities[miner.entityId].id != miner.entityId) continue;
            if (entities[miner.entityId].protoId != WorldOps.Large) continue;
            if (enabled)
            {
                if (miner.speed != Boost) miner.speed = Boost;
            }
            else if (miner.speed == Boost)
            {
                // Turning the option off must return the advanced miners this mod raised to
                // vanilla speed, including hand-built ones and saves made before the revert
                // path existed. Vanilla only writes 10000 here, so 30000 is this mod's boost.
                miner.speed = Vanilla;
            }
        }
    }

    private static void OnBuilt(PlanetFactory factory, int entityId, int prebuildId)
    {
        if (factory?.planet == null || prebuildId <= 0 || entityId <= 0) return;
        var key = ((long)factory.planet.id << 32) | (uint)prebuildId;
        if (!known.Remove(key)) return;
        pending.RemoveAll(entry => entry.Key == key);
        try { Apply(factory, entityId); }
        catch (Exception ex) { AutoMinerPlugin.Warn($"miner speed follow-up skipped: {ex.Message}"); }
    }

    // Writes the boosted speed onto a finished advanced miner. Ignored for any
    // other building, a missing pool entry, or a miner that does not belong here.
    internal static bool Apply(PlanetFactory factory, int entityId)
    {
        if (!Enabled || entityId <= 0 || factory?.entityPool == null || factory.factorySystem?.minerPool == null) return false;
        if (entityId >= factory.entityPool.Length) return false;
        ref var entity = ref factory.entityPool[entityId];
        if (entity.id != entityId || entity.protoId != WorldOps.Large) return false;
        var miners = factory.factorySystem.minerPool;
        var index = entity.minerId;
        if (index <= 0 || index >= miners.Length || miners[index].id != index || miners[index].entityId != entityId) return false;
        miners[index].speed = Boost;
        return true;
    }

    private static bool GhostExists(PlanetFactory factory, int id)
    {
        if (factory.prebuildPool == null || id >= factory.prebuildPool.Length) return false;
        ref var ghost = ref factory.prebuildPool[id];
        return ghost.id == id && ghost.protoId > 0 && !ghost.isDestroyed;
    }

    private static void Drop(int index)
    {
        if (index < 0 || index >= pending.Count) return;
        known.Remove(pending[index].Key);
        pending.RemoveAt(index);
    }
}
