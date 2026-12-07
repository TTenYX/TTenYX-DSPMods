using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutoMiner;

// A restoration plan only contains a single selected solid deposit. Temporary
// geometry is visible to the native checker for one synchronous scope, never to
// UI, saving, drones, or another gameplay frame.
internal sealed class BuriedVeins
{
    private readonly Player player;
    private readonly PlanetData planet;
    private readonly PlanetFactory factory;
    private readonly PlanetPhysics physics;
    private readonly bool allowOutsideRange;
    private readonly List<Move> moves = new();
    private bool staged;
    internal bool Published { get; private set; }
    internal int Count => moves.Count;

    private readonly struct Move
    {
        internal readonly VeinData Old;
        internal readonly ColliderData Collider;
        internal readonly Vector3 Ground, Surface, NewCollider;
        internal Move(VeinData old, ColliderData collider, Vector3 ground, Vector3 surface, Vector3 newCollider)
            => (Old, Collider, Ground, Surface, NewCollider) = (old, collider, ground, surface, newCollider);
    }

    private BuriedVeins(Player player, PlanetData planet, bool allowOutsideRange)
        => (this.player, this.planet, factory, physics, this.allowOutsideRange) = (player, planet, planet.factory, planet.physics, allowOutsideRange);

    internal static bool IsBuried(EVeinType type, float radius, float distance) => type != EVeinType.None && type != EVeinType.Oil &&
        distance > 1f && distance < radius - 45f;

    internal static BuriedVeins Capture(Player player, PlanetData planet, VeinData selected, List<VeinData> buried, bool allowOutsideRange)
    {
        if (buried == null || planet.data == null || planet.physics?.nearColliderLogic == null) return null;
        var hasSelectedVein = false;
        foreach (var vein in buried)
            if (vein.type == selected.type && vein.groupIndex == selected.groupIndex) { hasSelectedVein = true; break; }
        if (!hasSelectedVein) return null;
        var plan = new BuriedVeins(player, planet, allowOutsideRange);
        var protectedNodes = plan.ReservedNodes();
        var scratch = new int[16];
        foreach (var vein in buried)
        {
            if (vein.type != selected.type || vein.groupIndex != selected.groupIndex || vein.minerCount != 0 || protectedNodes.Contains(vein.id) ||
                !IsBuried(vein.type, planet.realRadius, vein.pos.magnitude)) continue;
            var collider = plan.physics.GetColliderData(vein.colliderId);
            if (collider.idType == 0 || collider.objType != EObjectType.Vein || collider.objId != vein.id || collider.link != 0 ||
                !CursorSite.HasPoint(collider.pos) || !plan.OwnsHash(vein)) continue;
            var up = vein.pos.normalized;
            var height = planet.data.QueryModifiedHeight(vein.pos) - 0.13f;
            if (float.IsNaN(height) || float.IsInfinity(height) || height < planet.realRadius - 40f) continue;
            var move = new Move(vein, collider, up * planet.realRadius, up * height, collider.pos.normalized * (height + 0.4f));
            if (PlanetPhysics.HashPhysBlock(move.NewCollider) != vein.colliderId >> 20 || !plan.Free(move, ref scratch)) continue;
            plan.moves.Add(move);
        }
        return plan.moves.Count == 0 ? null : plan;
    }

    internal void AddProjected(List<VeinData> ores, ref VeinData selected)
    {
        foreach (var move in moves)
        {
            var copy = move.Old;
            copy.pos = move.Surface;
            ores.Add(copy);
            if (copy.id == selected.id) selected = copy;
        }
    }

    internal bool Stage()
    {
        if (Published) return true;
        if (GameMain.localPlanet != planet || player.factory != factory || planet.physics != physics || staged) return false;
        foreach (var move in moves)
        {
            if (!WorldOps.TryVein(factory, move.Old.id, out var vein) || !vein.pos.Equals(move.Old.pos) || vein.type != move.Old.type ||
                vein.groupIndex != move.Old.groupIndex || vein.colliderId != move.Old.colliderId || vein.minerCount != 0 ||
                !physics.GetColliderData(vein.colliderId).pos.Equals(move.Collider.pos)) return false;
        }
        staged = true;
        try
        {
            foreach (var move in moves)
            {
                factory.veinPool[move.Old.id].pos = move.Surface;
                physics.GetColliderDataRef(move.Old.colliderId).pos = move.NewCollider;
            }
            Refresh();
            return true;
        }
        catch
        {
            EndFrame();
            throw;
        }
    }

    internal void EndFrame()
    {
        if (!staged) return;
        staged = false;
        if (Published) return;
        foreach (var move in moves)
        {
            ref var vein = ref factory.veinPool[move.Old.id];
            if (vein.id != move.Old.id || vein.colliderId != move.Old.colliderId || !vein.pos.Equals(move.Surface)) continue;
            vein.pos = move.Old.pos;
            physics.GetColliderDataRef(vein.colliderId).pos = move.Collider.pos;
        }
        Refresh();
    }

    // Publish only after native validation approved a layout. Refresh the real
    // index and renderer before any spawn/instant-build callback can run.
    internal bool Publish()
    {
        if (Published) return true;
        var gpu = GameMain.gpuiManager;
        if (!staged || gpu == null || gpu.activeFactory != factory) return false;
        var scratch = new int[16];
        var reserved = ReservedNodes();
        foreach (var move in moves)
        {
            var vein = factory.veinPool[move.Old.id];
            if (!vein.pos.Equals(move.Surface) || reserved.Contains(vein.id) || !OwnsHash(vein) || !Free(move, ref scratch)) return false;
        }
        Published = true;
        foreach (var move in moves)
        {
            ref var vein = ref factory.veinPool[move.Old.id];
            vein.hashAddress = factory.hashSystemStatic.UpdateObjectHashAddress(vein.hashAddress, vein.id, vein.pos, EObjectType.Vein);
            if (vein.modelId > 0) gpu.AlterModel(vein.modelIndex, vein.modelId, vein.id, vein.pos, setBuffer: false);
        }
        gpu.SyncAllGPUBuffer();
        GameMain.gameScenario?.NotifyOnVeinReformed(2);
        return true;
    }

    private void Refresh()
    {
        physics.SetPlanetPhysicsColliderDirty();
        physics.RefreshColliders();
        Physics.SyncTransforms();
    }

    private bool OwnsHash(VeinData vein)
    {
        var hash = factory.hashSystemStatic;
        var bucket = vein.hashAddress >> 22;
        var index = vein.hashAddress & 0x3fffff;
        if (hash?.bucketOffsets == null || hash.hashPool == null || bucket < 0 || bucket + 1 >= hash.bucketOffsets.Length) return false;
        var offset = hash.bucketOffsets[bucket];
        return offset >= 0 && index < hash.bucketOffsets[bucket + 1] - offset && offset + index < hash.hashPool.Length &&
            hash.hashPool[offset + index] == (((int)EObjectType.Vein << 28) | vein.id);
    }

    private bool Free(Move move, ref int[] scratch)
    {
        if (!WorldOps.CanQueue(player, move.Surface, allowOutsideRange) ||
            physics.nearColliderLogic.GetEntitiesInAreaWhenReformNonAlloc(move.Ground, move.Collider.radius, ref scratch) != 0) return false;
        var bases = factory.enemySystem?.bases;
        if (bases != null)
            for (var i = 1; i < bases.cursor; ++i)
            {
                var entry = bases[i];
                if (entry == null || entry.id != i || entry.enemyId <= 0 || entry.enemyId >= factory.enemyPool.Length) continue;
                if ((move.Ground - (Vector3)factory.enemyPool[entry.enemyId].pos).sqrMagnitude < 136.5625f) return false;
            }
        // Vanilla's reform query only sees live buildings. Protect pending
        // footprints with a conservative envelope from their real colliders.
        for (var i = 1; i < factory.prebuildCursor && i < factory.prebuildPool.Length; ++i)
        {
            ref var ghost = ref factory.prebuildPool[i];
            if (ghost.id != i || (ghost.pos - move.Surface).sqrMagnitude > 1600f) continue;
            var link = ghost.colliderId;
            for (var length = 0; link > 0 && length < 64; ++length)
            {
                var shape = physics.GetColliderData(link);
                if (shape.objType != EObjectType.Prebuild || shape.objId != i) break;
                var reach = shape.ext.magnitude + shape.radius + move.Collider.radius;
                if (shape.isForBuild && (shape.pos - move.NewCollider).sqrMagnitude <= reach * reach) return false;
                link = shape.link;
            }
        }
        return true;
    }

    private HashSet<int> ReservedNodes()
    {
        var used = new HashSet<int>();
        var system = factory.factorySystem;
        for (var i = 1; i < system.minerCursor && i < system.minerPool.Length; ++i)
        {
            ref var machine = ref system.minerPool[i];
            if (machine.id != i || machine.type != EMinerType.Vein || machine.veins == null) continue;
            for (var j = 0; j < machine.veinCount && j < machine.veins.Length; ++j) used.Add(machine.veins[j]);
        }
        for (var i = 1; i < factory.prebuildCursor && i < factory.prebuildPool.Length; ++i)
        {
            ref var ghost = ref factory.prebuildPool[i];
            if (ghost.id != i || !WorldOps.IsSolidMiner(ghost.protoId) || ghost.parameters == null) continue;
            for (var j = WorldOps.MineralParameterOffset(ghost.protoId); j < ghost.paramCount && j < ghost.parameters.Length; ++j)
                used.Add(ghost.parameters[j]);
        }
        return used;
    }
}
