using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutoMiner;

// Orbital collectors are grid buildings: the game snaps them to the planet's
// longitude grid and keeps stellar stations sqrt(14297) apart. Build the 40
// equator grid points first, keep every collector already sitting on one, and
// only rebuild the rest.
internal static class CollectorWork
{
    internal const int Target = 40;
    // Vanilla's collector-vs-collector branch uses the local-station threshold (225 = 15 m),
    // not the stellar-station one (14297 = 119.6 m); see BuildTool_Click.cs collector check.
    internal const float MinimumSpacingSquared = 225f;
    private const float MatchSquared = 1f;

    internal enum Status { Ready, Done, TooMany, TooSmall, NoPower, NotGas }

    internal readonly struct Entry
    {
        internal readonly int ObjectId;
        internal readonly int ProtoId;
        internal readonly Vector3 Pos;
        internal readonly bool IsEntity;
        internal readonly bool Recoverable;

        internal Entry(int objectId, int protoId, Vector3 pos, bool isEntity, bool recoverable)
        {
            ObjectId = objectId;
            ProtoId = protoId;
            Pos = pos;
            IsEntity = isEntity;
            Recoverable = recoverable;
        }
    }

    internal sealed class Plan
    {
        internal readonly List<Vector3> Missing = new();
        internal readonly List<Entry> Dismantle = new();
        internal int Existing;
        internal int Kept;
        internal bool Aligned;
        internal Status Status;
        internal bool IsDone => Status == Status.Done || (Missing.Count == 0 && Dismantle.Count == 0);
    }

    private static ItemProto cached;

    internal static ItemProto Item
    {
        get
        {
            if (cached != null && cached.ID > 0) return cached;
            if (LDB.items == null) return null;
            foreach (var item in LDB.items.dataArray)
                if (item?.prefabDesc?.isCollectStation == true) return cached = item;
            return null;
        }
    }

    internal static bool CanCollect(PlanetData planet) =>
        planet != null && planet.type == EPlanetType.Gas && planet.gasItems != null && planet.gasItems.Length > 0 &&
        planet.loaded && planet.factoryLoaded && planet.factory != null;

    // Gas can power a collector unless the vanilla preview says otherwise.
    internal static bool Powered(PlanetData planet)
    {
        var desc = Item?.prefabDesc;
        if (desc == null) return false;
        if (desc.workEnergyPerTick <= 0f) return true;
        if (planet.gasTotalHeat == 0.0) return true;
        var power = desc.stationCollectSpeed * planet.gasTotalHeat;
        return power != 0.0 && 1.0 - desc.workEnergyPerTick / (power / 60.0) > 0.0;
    }

    internal static Plan Analyze(PlanetData planet)
    {
        var plan = new Plan();
        if (!CanCollect(planet) || Item == null)
        {
            plan.Status = Status.NotGas;
            return plan;
        }
        if (!Powered(planet))
        {
            plan.Status = Status.NoPower;
            return plan;
        }

        var factory = planet.factory;
        var existing = new List<Entry>();
        var entities = factory.entityPool;
        for (var i = 1; i < factory.entityCursor && i < entities.Length; ++i)
        {
            if (entities[i].id != i || !IsCollector(entities[i].protoId)) continue;
            existing.Add(new Entry(i, entities[i].protoId, entities[i].pos, isEntity: true, recoverable: true));
        }
        var prebuilds = factory.prebuildPool;
        for (var i = 1; i < factory.prebuildCursor && i < prebuilds.Length; ++i)
        {
            if (prebuilds[i].id != i || !IsCollector(prebuilds[i].protoId)) continue;
            existing.Add(new Entry(-i, prebuilds[i].protoId, prebuilds[i].pos, isEntity: false,
                recoverable: prebuilds[i].itemRequired == 0));
        }
        plan.Existing = existing.Count;
        if (existing.Count > Target)
        {
            plan.Status = Status.TooMany;
            return plan;
        }

        var targets = Targets(planet, existing, out var aligned, out var tooSmall);
        plan.Aligned = aligned;
        if (tooSmall)
        {
            plan.Status = Status.TooSmall;
            return plan;
        }

        var claimed = new bool[targets.Count];
        foreach (var entry in existing)
        {
            var match = entry.IsEntity ? Match(targets, claimed, entry.Pos) : -1;
            if (match >= 0)
            {
                claimed[match] = true;
                ++plan.Kept;
                continue;
            }
            plan.Dismantle.Add(entry);
        }
        for (var i = 0; i < targets.Count; ++i)
            if (!claimed[i]) plan.Missing.Add(targets[i]);

        plan.Status = plan.Missing.Count == 0 && plan.Dismantle.Count == 0 ? Status.Done : Status.Ready;
        return plan;
    }

    // Build the 40 grid points, choosing the phase that keeps the most
    // already-built collectors. Snapping through the planet grid is what makes
    // the result match the in-game construction grid.
    private static List<Vector3> Targets(PlanetData planet, List<Entry> existing, out bool aligned, out bool tooSmall)
    {
        var grid = planet.aux?.mainGrid;
        var segment = grid?.segment ?? (int)(planet.radius / 4f + 0.1f) * 4;
        var gridPoints = PlanetGrid.DetermineLongitudeSegmentCount(0, segment) * 5;
        aligned = gridPoints > 0 && gridPoints % Target == 0;
        var phaseCount = aligned ? gridPoints / Target : 1;
        var altitude = planet.realRadius + 0.2f + planet.realRadius * 0.025f;

        List<Vector3> best = null;
        var bestMatches = -1;
        for (var phase = 0; phase < phaseCount; ++phase)
        {
            var targets = new List<Vector3>(Target);
            var step = aligned ? gridPoints / Target : 0;
            for (var k = 0; k < Target; ++k)
            {
                var lon = aligned
                    ? (phase + k * step) * (Mathf.PI * 2f) / gridPoints
                    : k * (Mathf.PI * 2f) / Target;
                var dir = grid != null ? grid.SnapTo(lon, 0f) : new Vector3(Mathf.Sin(lon), 0f, -Mathf.Cos(lon));
                dir.y = 0f;
                targets.Add(dir.normalized * altitude);
            }
            var claimed = new bool[targets.Count];
            var matches = 0;
            foreach (var entry in existing)
                if (entry.IsEntity && Match(targets, claimed, entry.Pos) >= 0) ++matches;
            if (matches <= bestMatches) continue;
            best = targets;
            bestMatches = matches;
        }
        best ??= new List<Vector3>();
        tooSmall = !Spaced(best);
        return best;
    }

    internal static bool Spaced(List<Vector3> targets)
    {
        for (var i = 0; i < targets.Count; ++i)
            if ((targets[i] - targets[(i + 1) % targets.Count]).sqrMagnitude < MinimumSpacingSquared) return false;
        return true;
    }

    internal static int Match(List<Vector3> targets, bool[] claimed, Vector3 pos)
    {
        for (var i = 0; i < targets.Count; ++i)
            if (!claimed[i] && (targets[i] - pos).sqrMagnitude < MatchSquared) return i;
        return -1;
    }

    internal static bool IsCollector(int protoId) => LDB.items.Select(protoId)?.prefabDesc?.isCollectStation == true;

    // Dismantle off-grid collectors first (their refunds fund the rebuild),
    // then create the missing grid collectors and build funded ones at once.
    internal static (int Built, int Dismantled, int Unfunded) Execute(Player player, PlanetData planet, Plan plan)
    {
        var factory = planet.factory;
        var item = Item;
        var desc = item?.prefabDesc;
        var built = 0;
        var dismantled = 0;
        var unfunded = 0;
        if (player == null || factory == null || desc == null) return (0, 0, 0);

        foreach (var entry in plan.Dismantle)
            if (Remove(player, factory, entry)) ++dismantled;

        foreach (var pos in plan.Missing)
        {
            var rot = Maths.SphericalRotation(pos, 0f);
            var data = new PrebuildData
            {
                protoId = (short)item.ID,
                modelIndex = (short)desc.modelIndex,
                pos = pos,
                pos2 = pos,
                rot = rot,
                rot2 = rot
            };
            var funded = Take(player, item.ID);
            data.itemRequired = funded ? 0 : 1;
            var id = Spawn(factory, data);
            if (id <= 0)
            {
                if (funded) player.TryAddItemToPackage(item.ID, 1, 0, true);
                continue;
            }
            if (!funded)
            {
                ++unfunded;
                continue;
            }
            if (planet.factoryLoaded) factory.BuildFinally(player, id);
            else factory.BuildFinally(player, id, autoRefresh: false, flattenTerrain: false);
            ++built;
        }
        return (built, dismantled, unfunded);
    }

    private static bool Remove(Player player, PlanetFactory factory, Entry entry)
    {
        if (entry.IsEntity) return player.controller.actionBuild.DoDismantleObject(entry.ObjectId);
        if (entry.Recoverable && entry.ProtoId > 0)
            player.TryAddItemToPackage(entry.ProtoId, 1, 0, true);
        factory.RemovePrebuildWithComponents(-entry.ObjectId);
        return true;
    }

    private static int Spawn(PlanetFactory factory, PrebuildData data)
    {
        if (data.parameters != null) data.parameters = (int[])data.parameters.Clone();
        return factory.AddPrebuildDataWithComponents(data);
    }

    private static bool Take(Player player, int item)
    {
        if (player.inhandItemId == item && player.inhandItemCount > 0)
        {
            player.UseHandItems(1, out _);
            return true;
        }
        var count = 1;
        var id = item;
        player.package.TakeTailItems(ref id, ref count, out _);
        return count == 1;
    }
}
