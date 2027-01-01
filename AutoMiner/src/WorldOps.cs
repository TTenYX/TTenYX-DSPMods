using System;
using System.Collections.Generic;
using AutoMiner.Planning;
using UnityEngine;

namespace AutoMiner;

internal static partial class WorldOps
{
    internal const int Small = ItemProto.kVeinMinerId;
    internal const int Large = ItemProto.kAdvancedVeinMinerId;
    internal const int Oil = ItemProto.kOilMinerId;
    internal static bool IsSolidMiner(int id) => id == Small || id == Large;
    internal static bool IsTool(int id) => IsSolidMiner(id) || id == Oil;

    internal readonly struct ObjectStamp : IEquatable<ObjectStamp>
    {
        internal readonly int Id, Proto, Model, Collider, Miner, ModelHandle;
        internal readonly Vector3 Position;
        internal readonly Quaternion Rotation;

        internal ObjectStamp(int id, int proto, int model, int collider, int miner, int modelHandle, Vector3 position, Quaternion rotation)
        {
            Id = id; Proto = proto; Model = model; Collider = collider; Miner = miner; ModelHandle = modelHandle;
            Position = position; Rotation = rotation;
        }

        public bool Equals(ObjectStamp other) => Id == other.Id && Proto == other.Proto && Model == other.Model &&
            Collider == other.Collider && Miner == other.Miner && ModelHandle == other.ModelHandle &&
            Position.Equals(other.Position) && Rotation.Equals(other.Rotation);
    }

    internal static bool TryObject(PlanetFactory f, int id, out ObjectStamp value)
    {
        value = default;
        if (id > 0 && id < f.entityCursor && id < f.entityPool.Length)
        {
            ref var part = ref f.entityPool[id];
            if (part.id != id || part.protoId <= 0) return false;
            value = new ObjectStamp(id, part.protoId, part.modelIndex, part.colliderId, part.minerId, part.modelId, part.pos, part.rot);
            return true;
        }
        if (id >= 0 || id == int.MinValue) return false;
        var slot = -id;
        if (slot >= f.prebuildCursor || slot >= f.prebuildPool.Length) return false;
        ref var ghost = ref f.prebuildPool[slot];
        if (ghost.id != slot || ghost.protoId <= 0 || ghost.isDestroyed) return false;
        value = new ObjectStamp(id, ghost.protoId, ghost.modelIndex, ghost.colliderId, 0, ghost.modelId, ghost.pos, ghost.rot);
        return true;
    }

    internal static bool Still(PlanetFactory f, ObjectStamp was) => TryObject(f, was.Id, out var current) && current.Equals(was);

    internal static bool TryMiner(PlanetFactory f, ObjectStamp stamp, EMinerType type, out MinerComponent miner)
    {
        miner = default;
        var pool = f.factorySystem.minerPool;
        if (stamp.Id <= 0 || stamp.Miner <= 0 || stamp.Miner >= pool.Length) return false;
        miner = pool[stamp.Miner];
        return miner.id == stamp.Miner && miner.entityId == stamp.Id && miner.type == type &&
            miner.veins != null && miner.veinCount > 0 && miner.veinCount <= miner.veins.Length;
    }

    internal static int MineralParameterOffset(int proto) => proto == Large ? 2048 : 0;

    internal static void ReadSolidMinerVeins(PlanetFactory f, int objectId, HashSet<int> result)
    {
        if (!TryObject(f, objectId, out var part) || !IsSolidMiner(part.Proto)) return;
        if (objectId > 0)
        {
            if (!TryMiner(f, part, EMinerType.Vein, out var built)) return;
            for (var i = 0; i < built.veinCount; ++i)
                if (built.veins[i] > 0) result.Add(built.veins[i]);
        }
        else
        {
            ref var pending = ref f.prebuildPool[-objectId];
            if (pending.parameters == null) return;
            for (var i = MineralParameterOffset(part.Proto); i < pending.paramCount && i < pending.parameters.Length; ++i)
                if (pending.parameters[i] > 0) result.Add(pending.parameters[i]);
        }
    }

    internal static bool TryVein(PlanetFactory f, int id, out VeinData result)
    {
        result = default;
        if (id <= 0 || id >= f.veinCursor || id >= f.veinPool.Length) return false;
        result = f.veinPool[id];
        return result.id == id && result.amount > 0 && result.pos.sqrMagnitude > 1f && result.colliderId > 0 && result.type != EVeinType.None;
    }

    internal static bool Visible(PlanetData p, VeinData v) => v.pos.magnitude >= p.realRadius - 40f;
    internal static bool InReach(Player p, Vector3 point) => (point - p.position).sqrMagnitude <= p.mecha.buildArea * p.mecha.buildArea;
    internal static bool CanQueue(Player p, Vector3 point, bool allowOutsideRange) =>
        CursorSite.HasPoint(point) && PlacementRules.CanQueue(!allowOutsideRange && InReach(p, point), allowOutsideRange, NativeReach.Available);
    internal static int Stock(Player p, int proto) => p.package.GetItemCount(proto) + (p.inhandItemId == proto ? p.inhandItemCount : 0);

    // Items already on this planet but not aboard the mecha. Placement counts them
    // so a stocked logistics tower is not treated as an empty inventory; TopUp
    // moves what is needed into the package before the prebuild is funded.
    internal static int PlanetStock(PlanetFactory factory, int proto)
    {
        var total = 0;
        var storage = factory?.factoryStorage?.storagePool;
        var entities = factory?.entityPool;
        if (storage != null && entities != null)
            for (var i = 1; i < factory.entityCursor && i < entities.Length; ++i)
            {
                var id = entities[i].storageId;
                if (entities[i].id != i || id <= 0 || id >= storage.Length || entities[i].assemblerId > 0) continue;
                var component = storage[id];
                if (component == null || component.id != id) continue;
                var grids = component.grids;
                for (var g = 0; g < component.size && g < grids.Length; ++g)
                    if (grids[g].itemId == proto && grids[g].count > 0) total += grids[g].count;
            }
        var transport = factory?.transport;
        var stations = transport?.stationPool;
        if (stations != null)
            for (var i = 1; i < transport.stationCursor && i < stations.Length; ++i)
            {
                var station = stations[i];
                if (station == null || station.id != i || station.storage == null) continue;
                foreach (var slot in station.storage)
                    if (slot.itemId == proto && slot.count > 0) total += slot.count;
            }
        return total;
    }

    // Move up to `count` items from planet storage into the mecha. Reserved
    // logistics slots (local/remote orders) are left alone, and nothing is taken
    // from assemblers because their inputs may be mid-recipe.
    internal static int TopUp(Player player, PlanetFactory factory, int proto, int count)
    {
        if (player == null || factory == null || proto <= 0 || count <= 0) return 0;
        var moved = 0;
        var storage = factory.factoryStorage?.storagePool;
        var entities = factory.entityPool;
        if (storage != null && entities != null)
            for (var i = 1; i < factory.entityCursor && i < entities.Length && moved < count; ++i)
            {
                var id = entities[i].storageId;
                if (entities[i].id != i || id <= 0 || id >= storage.Length || entities[i].assemblerId > 0) continue;
                var component = storage[id];
                if (component == null || component.id != id) continue;
                while (moved < count && component.GetItemCount(proto) > 0)
                {
                    var taken = component.TakeItem(proto, 1, out var inc);
                    if (taken <= 0) break;
                    // TryAddItemToPackage overflows into the delivery package and
                    // still reports the hand count, so verify the mecha package
                    // itself grew. Never swallow stock when it cannot.
                    var before = player.package.GetItemCount(proto);
                    player.TryAddItemToPackage(proto, 1, inc, false);
                    if (player.package.GetItemCount(proto) == before)
                    {
                        component.AddItem(proto, 1, inc, out _);
                        return moved;
                    }
                    moved++;
                }
            }
        var transport = factory.transport;
        var stations = transport?.stationPool;
        if (stations != null)
            for (var i = 1; i < transport.stationCursor && i < stations.Length && moved < count; ++i)
            {
                var station = stations[i];
                if (station == null || station.id != i || station.storage == null) continue;
                var slots = station.storage;
                for (var s = 0; s < slots.Length && moved < count; ++s)
                {
                    if (slots[s].itemId != proto || slots[s].count <= 0 || slots[s].localOrder != 0 || slots[s].remoteOrder != 0) continue;
                    var take = Math.Min(count - moved, slots[s].count);
                    slots[s].count -= take;
                    if (slots[s].count <= 0) slots[s].itemId = 0;
                    var before = player.package.GetItemCount(proto);
                    player.TryAddItemToPackage(proto, take, slots[s].inc, false);
                    var added = player.package.GetItemCount(proto) - before;
                    if (added < take)
                    {
                        // Refund the part the mecha refused.
                        var back = take - added;
                        slots[s].itemId = proto; slots[s].count += back;
                    }
                    moved += added;
                }
            }
        return moved;
    }

    internal static bool HasConnection(PlanetFactory f, int id)
    {
        for (var slot = 0; slot < 16; ++slot)
        {
            f.ReadObjectConn(id, slot, out _, out var neighbor, out _);
            if (neighbor != 0) return true;
        }
        return false;
    }

    internal static bool OilOccupied(PlanetFactory f, VeinData well, int exceptEntity = 0)
    {
        // Vein display registration is not authoritative for occupancy.
        var system = f.factorySystem;
        var miners = system?.minerPool;
        if (miners != null)
        {
            for (var i = 1; i < system.minerCursor && i < miners.Length; ++i)
            {
                ref var miner = ref miners[i];
                if (miner.id != i || miner.entityId == exceptEntity || miner.veins == null ||
                    !TryObject(f, miner.entityId, out var owner) || owner.Miner != i) continue;
                for (var j = 0; j < miner.veinCount && j < miner.veins.Length; ++j)
                    if (miner.veins[j] == well.id) return true;
            }
        }
        for (var i = 1; i < f.prebuildCursor && i < f.prebuildPool.Length; ++i)
        {
            ref var ghost = ref f.prebuildPool[i];
            if (ghost.id == i && ghost.protoId == Oil && ghost.paramCount > 0 && ghost.parameters != null &&
                ghost.parameters.Length > 0 && ghost.parameters[0] == well.id) return true;
        }
        return false;
    }

    // Use the game's non-chain preview expansion as the selection authority; never
    // invoke a live demolition tool or synthesize its button/confirmation state.
    internal static List<ObjectStamp> PreviewRemoval(Player player, PlanetFactory factory, List<ObjectStamp> roots,
        bool allowDistantRemoval = false)
    {
        var result = new List<ObjectStamp>();
        if (roots.Count == 0) return result;
        if (allowDistantRemoval)
        {
            // The confirmed planet-wide rebuild is narrower than single-site
            // demolition: never expand it into belts or unrelated facilities.
            var ids = new HashSet<int>();
            foreach (var root in roots)
            {
                if (!ids.Add(root.Id) || !CanRetireIsolated(factory, root)) return null;
                result.Add(root);
            }
            return result;
        }
        const int maximum = 96;
        var visited = new HashSet<int>();
        var rootIds = new HashSet<int>();
        foreach (var root in roots)
        {
            rootIds.Add(root.Id);
            if (!CanRetireMiner(factory, root) || !InReach(player, root.Position)) return null;
        }
        foreach (var root in roots)
            if (HasForeignFacility(factory, root.Id, rootIds)) return null;
        var probe = new BuildTool_Dismantle();
        probe._Init(GameMain.data);
        probe.planet = factory.planet;
        probe.factory = factory;
        try
        {
            // Compute ordinary single-click membership for every root, then union.
            foreach (var root in roots)
            {
                var item = LDB.items.Select(root.Proto);
                var desc = LDB.models.Select(root.Model)?.prefabDesc;
                if (item == null || desc == null || !desc.veinMiner || desc.isVeinCollector != (root.Proto == Large)) return null;
                probe.buildPreviews.Clear();
                probe.buildPreviews.Add(new BuildPreview { objId = root.Id, item = item, desc = desc, condition = EBuildCondition.Ok });
                probe.DetermineMorePreviews();
                if (probe.buildPreviews.Count > maximum) return null;
                foreach (var preview in probe.buildPreviews)
                {
                    var id = preview.objId;
                    if (!visited.Add(id)) continue;
                    if (result.Count >= maximum || !TryObject(factory, id, out var part) || !InReach(player, part.Position)) return null;
                    var prefab = LDB.models.Select(part.Model)?.prefabDesc;
                    if (prefab == null || (!rootIds.Contains(id) && !prefab.isBelt && !prefab.isInserter)) return null;
                    // Protect shared infrastructure: a native expansion across a different
                    // facility's port would break that facility, so decline this replacement.
                    if (!rootIds.Contains(id) && HasForeignFacility(factory, id, rootIds)) return null;
                    result.Add(part);
                }
            }
        }
        finally { probe._Free(); }
        return result;
    }

    internal static bool CanRetireMiner(PlanetFactory factory, ObjectStamp root)
    {
        if (!IsSolidMiner(root.Proto) || !Still(factory, root) || !TryMiner(factory, root, EMinerType.Vein, out _)) return false;
        var id = factory.entityPool[root.Id].stationId;
        if (root.Proto == Small) return id == 0;
        // Advanced miners own a station. Do not silently retire one while it is
        // participating in active logistics work. Stored ore is returned by vanilla.
        var transport = factory.transport;
        var stations = transport?.stationPool;
        if (stations == null || id <= 0 || id >= transport.stationCursor || id >= stations.Length) return false;
        var station = stations[id];
        if (station == null || station.id != id || station.entityId != root.Id || station.minerId != root.Miner ||
            !station.isVeinCollector || station.isStellar || station.isCollector ||
            station.workDroneCount != 0 || station.workShipCount != 0 || station.storage == null || station.storage.Length == 0)
            return false;
        // Incoming logistics can reserve material without using the miner's own drones.
        foreach (var store in station.storage)
            if (store.localOrder != 0 || store.remoteOrder != 0) return false;
        return true;
    }

    internal static bool CanRetireIsolated(PlanetFactory factory, ObjectStamp root)
    {
        if (root.Id <= 0 || !IsTool(root.Proto) || !Still(factory, root) || factory.entityConnPool == null ||
            root.Id >= factory.entityConnPool.Length / 16 || HasConnection(factory, root.Id)) return false;
        var type = root.Proto == Oil ? EMinerType.Oil : EMinerType.Vein;
        if (!(root.Proto == Oil || CanRetireMiner(factory, root)) ||
            !TryMiner(factory, root, type, out var miner) || miner.insertTarget != 0) return false;
        if (root.Proto == Large)
        {
            var slots = factory.transport.stationPool[factory.entityPool[root.Id].stationId].slots;
            if (slots == null) return false;
            foreach (var slot in slots)
                if (slot.beltId != 0) return false;
        }
        var system = factory.factorySystem;
        var inserters = system.inserterPool;
        if (inserters == null || system.inserterCursor < 1 || system.inserterCursor > inserters.Length) return false;
        for (var i = 1; i < system.inserterCursor; ++i)
        {
            ref var inserter = ref inserters[i];
            if (inserter.id == i && (inserter.pickTarget == root.Id || inserter.insertTarget == root.Id)) return false;
        }
        return true;
    }

    internal static int CountMatchingBodies(IReadOnlyList<ObjectStamp> roots, int proto)
    {
        if (!IsTool(proto)) return 0;
        var count = 0;
        foreach (var root in roots)
            if (root.Id > 0 && root.Proto == proto) ++count;
        return count;
    }

    private static bool HasForeignFacility(PlanetFactory f, int id, HashSet<int> roots)
    {
        for (var slot = 0; slot < 16; ++slot)
        {
            f.ReadObjectConn(id, slot, out _, out var neighbor, out _);
            if (neighbor == 0 || roots.Contains(neighbor)) continue;
            if (!TryObject(f, neighbor, out var entry)) return true;
            var desc = LDB.models.Select(entry.Model)?.prefabDesc;
            if (desc == null || (!desc.isBelt && !desc.isInserter)) return true;
        }
        return false;
    }

    internal static bool SameRemoval(List<ObjectStamp> first, List<ObjectStamp> second)
    {
        if (second == null || first.Count != second.Count) return false;
        for (var i = 0; i < first.Count; ++i)
            if (!first[i].Equals(second[i])) return false;
        return true;
    }

    internal static HashSet<int> ObjectIds(List<ObjectStamp> list)
    {
        var ids = new HashSet<int>();
        foreach (var entry in list) ids.Add(entry.Id);
        return ids;
    }

    internal static int ApplyReplacement(Player player, PlanetFactory f, List<ObjectStamp> roots,
        List<ObjectStamp> removals, List<VerifiedSite> sites, int item, PlacementRules rules,
        Func<bool> stillRequested = null, Func<bool> checkClearedSite = null, List<DeferredBuild> deferFinish = null,
        Func<int, VerifiedSite> prepareSite = null, Action<int, int, bool> recordGhost = null)
    {
        // Append-only requests must never receive a demolition plan (including
        // attached belts). Oil placement uses the same non-destructive path.
        if (!rules.AcceptsRemoval(roots.Count, removals.Count) ||
            (roots.Count != 0 && (stillRequested == null || checkClearedSite == null)) ||
            (roots.Count != 0 && !IsSolidMiner(item) && !(item == Oil && rules.AllowDistantRemoval && roots.Count == 1)) ||
            (rules.AllowDistantRemoval && roots.Count != removals.Count)) return 0;
        var proto = LDB.items.Select(item);
        if (sites.Count == 0 || proto == null || !proto.IsEntity || !proto.CanBuild || !CheckState()) return 0;
        var oilRedeem = item == Oil && roots.Count == 1;
        if (oilRedeem && (sites.Count != 1 || sites[0].OreIds.Length != 1)) return 0;
        // Fund as many as the inventory and reusable bodies allow; the rest
        // become vanilla unfunded prebuilds (white ghosts) that drones fund later.
        // Reuse stages both machines before instant build. Architect gives a
        // virtual supply; never turn a rejected virtual unit into a real refund.
        var freeArchitect = prepareSite != null && CheatEnablerCompat.ArchitectMode;
        var stock = freeArchitect ? sites.Count : Stock(player, item);
        var recycle = oilRedeem ? Math.Min(1, CountMatchingBodies(roots, item))
            : Math.Min(Math.Max(0, sites.Count - stock), CountMatchingBodies(roots, item));
        var funded = Math.Min(sites.Count, stock + recycle);
        if ((roots.Count > 0 && funded == 0) || recycle > CountMatchingBodies(roots, item)) return 0;
        var reusable = new List<ObjectStamp>(recycle);
        var retired = new HashSet<int>();
        foreach (var root in roots)
        {
            if (reusable.Count == recycle) break;
            if (root.Proto != item || root.Id <= 0) continue;
            if (!retired.Add(root.Id)) return 0;
            reusable.Add(root);
        }
        var created = BuildBatch.Submit(funded, Math.Min(recycle, funded), Take, CheckAfterDebit,
            index => ConsumeBuiltAsset(player, f, reusable[index], rules.AllowDistantRemoval), roots.Count != 0 ? RemoveAll : null, Place,
            inc => { if (!freeArchitect) player.TryAddItemToPackage(item, 1, inc, true); });
        if (created != funded || funded == sites.Count) return created;
        // Unfunded remainder: roots may already be gone, so never run the old
        // demolition/stock gate here. Revalidate this site in the current scene.
        for (var i = funded; i < sites.Count; ++i)
        {
            if (!CurrentFactory() || (i == 0 && !CheckState())) return i;
            var site = Prepare(i);
            if (site == null || !CanPlace(site)) return i;
            var white = site.Data;
            white.itemRequired = 1;
            var id = SpawnPrebuild(f, white);
            if (id <= 0 || !MatchesPrebuild(f, id, white, allowUnfunded: true)) return i;
            recordGhost?.Invoke(i, id, true);
            MinerSpeed.Track(f, id);
            if (CheatEnablerCompat.ArchitectMode)
            {
                // CE's architect mode funds ghosts for free; mirror that when it is on.
                if (deferFinish != null) deferFinish.Add(new DeferredBuild(id, white, Free: true));
                else
                {
                    f.prebuildPool[id].itemRequired = 0;
                    Finalize(player, f, id);
                }
            }
        }
        return sites.Count;

        bool CurrentFactory() => GameMain.localPlanet?.factory == f && player.factory == f;
        VerifiedSite Prepare(int index)
        {
            if (prepareSite == null) return sites[index];
            var verified = prepareSite(index);
            if (verified != null) sites[index] = verified;
            return verified;
        }
        bool CheckState()
        {
            if (!CurrentFactory() || (stillRequested != null && !stillRequested())) return false;
            foreach (var root in roots)
                if (rules.AllowDistantRemoval ? (root.Proto == Oil) != (item == Oil) || !CanRetireIsolated(f, root) : !CanRetireMiner(f, root)) return false;
            foreach (var target in removals)
                if (!Still(f, target) || (!rules.AllowDistantRemoval && !InReach(player, target.Position))) return false;
            foreach (var site in sites)
                if (!CanPlace(site, item == Oil && roots.Count == 1 ? roots[0].Id : 0)) return false;
            return true;
        }
        bool CanPlace(VerifiedSite site, int oldOil = 0)
        {
            if (site.Data.protoId != item || site.Data.itemRequired != 0 || site.Data.isDestroyed ||
                site.OreIds.Length < rules.MinimumFor(item == Small) || !CanQueue(player, site.Data.pos, rules.AllowOutsideRange)) return false;
            if (oldOil != 0 && (!TryMiner(f, roots[0], EMinerType.Oil, out var miner) || miner.veinCount != 1 ||
                site.OreIds.Length != 1 || miner.veins[0] != site.OreIds[0])) return false;
            foreach (var node in site.OreIds)
                if (!TryVein(f, node, out var ore) || !Visible(f.planet, ore) ||
                    (site.Data.filterId != 0 && ore.productId != site.Data.filterId) ||
                    (item == Oil && (ore.type != EVeinType.Oil || OilOccupied(f, ore, oldOil)))) return false;
            return true;
        }
        bool CheckAfterDebit() => CheckState() && (roots.Count == 0 || SameRemoval(removals, PreviewRemoval(player, f, roots, rules.AllowDistantRemoval)));
        (bool, int) Take() => freeArchitect ? (true, 0) : (TakeOne(player, item, out var inc), inc);
        bool RemoveAll()
        {
            foreach (var old in removals)
            {
                if (retired.Contains(old.Id)) continue;
                if ((rules.AllowDistantRemoval ? !CanRetireIsolated(f, old) : IsSolidMiner(old.Proto) && !CanRetireMiner(f, old)) ||
                    !Dismantle(player, f, old, rules.AllowDistantRemoval)) return false;
            }
            f.planet.physics.RefreshColliders();
            return checkClearedSite == null || checkClearedSite();
        }
        BuildBatch.Result Place(int index)
        {
            if (!CurrentFactory()) return BuildBatch.Result.Rejected;
            var site = Prepare(index);
            if (site == null || !CanPlace(site)) return BuildBatch.Result.Rejected;
            var data = site.Data;
            var id = SpawnPrebuild(f, data);
            if (id <= 0) return BuildBatch.Result.Rejected;
            if (!MatchesPrebuild(f, id, data)) return BuildBatch.Result.Uncertain;
            recordGhost?.Invoke(index, id, false);
            // Construction drones may fund this later; keep following it until then.
            MinerSpeed.Track(f, id);
            // CheatEnabler finishes prebuilds only on planet arrival; finish ours
            // now or after the whole pair was successfully checked against its ghosts.
            if (CheatEnablerCompat.InstantBuild || freeArchitect)
            {
                if (deferFinish != null) deferFinish.Add(new DeferredBuild(id, data, Free: false));
                else Finalize(player, f, id);
            }
            return BuildBatch.Result.Created;
        }
    }

    internal readonly struct DeferredBuild
    {
        internal readonly int Id;
        internal readonly PrebuildData Plan;
        internal readonly bool Free;
        internal DeferredBuild(int id, PrebuildData plan, bool Free) => (Id, Plan, this.Free) = (id, plan, Free);
    }

    // Finish only after every site was checked with the earlier ghosts present.
    // Vanilla BuildFinally may flatten and move veins, so it cannot run between checks.
    internal static void FinishDeferred(Player player, PlanetFactory factory, List<DeferredBuild> queued, string kind = "small miner")
    {
        if (queued == null || queued.Count == 0) return;
        var finalized = 0;
        foreach (var entry in queued)
        {
            if (GameMain.localPlanet?.factory != factory || GameMain.mainPlayer != player || player.factory != factory) break;
            if (!MatchesPrebuild(factory, entry.Id, entry.Plan, entry.Free))
            {
                AutoMinerPlugin.Note($"deferred miner skipped: prebuild={entry.Id}, state changed");
                continue;
            }
            if (entry.Free) factory.prebuildPool[entry.Id].itemRequired = 0;
            Finalize(player, factory, entry.Id);
            ++finalized;
        }
        AutoMinerPlugin.Note($"{kind} deferred build: queued={queued.Count}, finalized={finalized}");
    }

    internal static bool HasPrebuildBuildCollider(PlanetFactory factory, int prebuildId)
    {
        if (prebuildId <= 0 || !TryObject(factory, -prebuildId, out var stamp)) return false;
        var physics = factory.planet.physics;
        var link = stamp.Collider;
        for (var n = 0; link > 0 && n < 64; ++n)
        {
            var shape = physics.GetColliderData(link);
            if (shape.idType == 0 || shape.objId != prebuildId || shape.objType != EObjectType.Prebuild) return false;
            if (shape.isForBuild) return true;
            link = shape.link;
        }
        return false;
    }

    private static void Finalize(Player player, PlanetFactory f, int id)
    {
        if (f.planet.factoryLoaded) f.BuildFinally(player, id);
        else f.BuildFinally(player, id, autoRefresh: false, flattenTerrain: false);
        // The entity id is allocated by the native build and may differ from the
        // prebuild id, so the tracked native event writes the speed instead.
    }

    internal static bool TakeOne(Player player, int item, out int inc)
    {
        if (player.inhandItemId == item && player.inhandItemCount > 0)
        {
            player.UseHandItems(1, out inc);
            return true;
        }
        var count = 1;
        player.package.TakeTailItems(ref item, ref count, out inc);
        return count == 1;
    }

    internal static bool ConsumeBuiltAsset(Player player, PlanetFactory f, ObjectStamp old, bool allowDistantRemoval = false)
    {
        if (old.Id <= 0 || GameMain.localPlanet?.factory != f || (!allowDistantRemoval && !InReach(player, old.Position))) return false;
        if (allowDistantRemoval ? !CanRetireIsolated(f, old) : old.Proto == Oil ? !Still(f, old) : !CanRetireMiner(f, old)) return false;
        // Native finalization returns contents and cleans up the object. Its caller
        // normally refunds the body; use that body as one paid material instead.
        var proto = old.Proto;
        f.DismantleFinally(player, old.Id, ref proto);
        return !TryObject(f, old.Id, out _);
    }

    internal static int SpawnPrebuild(PlanetFactory f, PrebuildData data)
    {
        // Construction callbacks may edit the pool. Keep the checked plan's
        // parameter array independent so verification cannot alias the pool.
        if (data.parameters != null) data.parameters = (int[])data.parameters.Clone();
        return f.AddPrebuildDataWithComponents(data);
    }

    internal static bool MatchesPrebuild(PlanetFactory f, int id, PrebuildData plan, bool allowUnfunded = false)
    {
        if (id <= 0 || id >= f.prebuildCursor || id >= f.prebuildPool.Length) return false;
        ref var built = ref f.prebuildPool[id];
        if (built.id != id || built.isDestroyed || built.itemRequired != (allowUnfunded ? 1 : 0) || built.protoId != plan.protoId ||
            built.modelIndex != plan.modelIndex || !built.pos.Equals(plan.pos) || !built.rot.Equals(plan.rot) ||
            !built.pos2.Equals(plan.pos2) || !built.rot2.Equals(plan.rot2) || !built.tilt.Equals(plan.tilt) ||
            built.filterId != plan.filterId || built.paramCount != plan.paramCount) return false;
        if (plan.paramCount == 0) return true;
        if (built.parameters == null || plan.parameters == null ||
            built.parameters.Length < built.paramCount || plan.parameters.Length < plan.paramCount) return false;
        for (var i = 0; i < plan.paramCount; ++i)
            if (built.parameters[i] != plan.parameters[i]) return false;
        return true;
    }

    internal static bool Dismantle(Player player, PlanetFactory f, ObjectStamp old, bool allowDistantRemoval = false)
    {
        var build = player.controller.actionBuild;
        build.SetFactoryReferences();
        if (build.factory != f || !Still(f, old) || (!allowDistantRemoval && !InReach(player, old.Position))) return false;
        build.noneTool.SetFactoryReferences();
        return build.noneTool.factory == f && build.DoDismantleObject(old.Id) && !TryObject(f, old.Id, out _);
    }
}
