using System;
using System.Collections.Generic;
using AutoMiner.Planning;
using UnityEngine;

namespace AutoMiner;

internal static class BulkOil
{
    internal enum Occupancy { Empty, Built, Pending, Unsafe }

    internal static BatchResult Queue(Player player, PlanetData planet, ItemProto item, int veinId, PlacementRules rules, Func<bool> current)
    {
        try
        {
            var factory = planet?.factory;
            var physics = planet?.physics;
            if (!IsCurrent()) return BatchResult.Interrupted;
            var desc = item?.prefabDesc;
            if (desc == null || item.ID != WorldOps.Oil || !item.IsEntity || !item.CanBuild ||
                !desc.oilMiner || desc.minerType != EMinerType.Oil || desc.isVeinCollector)
                return Blocked("prefab");

            var product = LDB.veins.Select((int)EVeinType.Oil)?.MiningItem ?? 0;
            if (!TryWell(factory, veinId, product, out var well)) return Blocked("well");
            var wellPos = well.pos;
            var anchor = planet.aux.Snap(wellPos, true);
            if (!(anchor.sqrMagnitude > 1f) || float.IsInfinity(anchor.sqrMagnitude)) return Blocked("anchor");
            var use = ReadOccupancy(factory, veinId, anchor, out var old);
            if (use == Occupancy.Pending || (use == Occupancy.Built && !rules.ReplaceExistingMiners)) return BatchResult.Existing;
            if (use == Occupancy.Unsafe || (old.Id != 0 && !CanRetire(factory, old, veinId, anchor, desc, rules)))
                return Blocked("unsafe");
            if (!WorldOps.CanQueue(player, anchor, rules.AllowOutsideRange)) return Blocked("range");

            // Only an isolated, exact-well built extractor can enter either list.
            // Do not expand the plan to linked objects or mute live hand previews.
            var roots = new List<WorldOps.ObjectStamp>(1);
            var unmasked = new HashSet<int>();
            var masks = unmasked;
            if (old.Id != 0)
            {
                roots.Add(old);
                masks = new HashSet<int> { old.Id };
            }
            using var survey = new NativeSurvey(player, planet, item, desc, null, new Bounds(anchor, Vector3.zero));
            var yaw = old.Id == 0 ? 0f : NativeSurvey.YawAt(anchor, old.Rotation);
            var rotation = Quaternion.identity;
            VerifiedSite plan = null;
            var failure = EBuildCondition.Failure;
            for (var turn = 0; turn < 4; ++turn)
            {
                if (!StillAuthorized()) return IsCurrent() ? BatchResult.Blocked : BatchResult.Interrupted;
                rotation = Maths.SphericalRotation(anchor, yaw + 90f * turn);
                var site = Evaluate(rotation, masks, out failure);
                if (!ExactPlan(site, veinId, anchor, rotation, desc)) continue;
                plan = site;
                break;
            }
            if (!IsCurrent()) return BatchResult.Interrupted;
            if (plan == null && failure == EBuildCondition.NeedGround && AutoMinerPlugin.FoundationEnabled)
            {
                // Water and covered seeps need a platform first; the single-site
                // path did this from the start, the batch path never did.
                var brush = FoundationWork.BrushFor(desc);
                FoundationWork.Estimate(planet, anchor, brush, AutoMinerPlugin.FoundationType, 0, out var cells, out var sand);
                var laid = FoundationWork.TryLay(player, planet, anchor, brush, AutoMinerPlugin.FoundationType, 0, out var why);
                if (!laid && why is not ("sand" or "items") && brush < 10)
                    laid = FoundationWork.TryLay(player, planet, anchor, Mathf.Min(10, brush + 2), AutoMinerPlugin.FoundationType, 0, out why);
                if (!laid)
                {
                    var stock = FoundationWork.Stock(player);
                    AutoMinerPlugin.Note($"oil foundation unavailable: well={veinId}, reason={why}, cells={cells}, sand={sand}, haveCells={stock}, haveSand={player.sandCount}");
                    if (why is "sand" or "items" && FoundationWork.TakeWarn())
                        AutoMinerPlugin.Notify(why == "sand"
                                ? $"缺少沙土：水中油井需要 {sand}，当前 {player.sandCount}。"
                                : $"缺少地基物品：水中油井需要 {cells}，当前 {stock}。",
                            why == "sand"
                                ? $"Not enough soil for the submerged seep: {sand} needed, {player.sandCount} available."
                                : $"Not enough foundation items: {cells} needed, {stock} available.");
                    return why is "sand" or "items" ? BatchResult.NoStock : Blocked($"foundation={why}");
                }
                // The reform moves the seep; the captured Well must move with it
                // or SameWell() rejects the submission and the batch aborts.
                if (!TryWell(factory, veinId, product, out well)) return Blocked("well after foundation");
                wellPos = well.pos;
                anchor = planet.aux.Snap(wellPos, true);
                AutoMinerPlugin.Note($"oil foundation laid: well={veinId}, pos={wellPos}, brush={brush}");
                using var raised = new NativeSurvey(player, planet, item, desc, null, new Bounds(anchor, Vector3.zero));
                for (var turn = 0; turn < 4 && plan == null; ++turn)
                {
                    rotation = Maths.SphericalRotation(anchor, yaw + 90f * turn);
                    var site = raised.Evaluate(new SurveyPose(wellPos, rotation), veinId, masks,
                        null, EVeinType.Oil, 0, out failure, allowOutsideRange: rules.AllowOutsideRange);
                    if (ExactPlan(site, veinId, anchor, rotation, desc)) plan = site;
                }
            }
            if (!IsCurrent()) return BatchResult.Interrupted;
            if (plan == null)
            {
                return Blocked($"native={failure}");
            }
            if (!StillAuthorized()) return IsCurrent() ? BatchResult.Blocked : BatchResult.Interrupted;

            var placed = WorldOps.ApplyReplacement(player, factory, roots, new List<WorldOps.ObjectStamp>(roots),
                new List<VerifiedSite> { plan }, item.ID, rules, StillAuthorized, old.Id == 0 ? null : CheckClearedSite);
            if (placed == 1) return BatchResult.Placed;
            // An unsuccessful submission cannot tell us whether native debit,
            // dismantling or prebuild creation was already attempted.
            AutoMinerPlugin.Warn($"Oil batch submission did not complete: well={veinId}. Inspect the site before retrying.");
            return BatchResult.Interrupted;

            BatchResult Blocked(string why)
            {
                AutoMinerPlugin.Note($"oil batch blocked: well={veinId}, reason={why}, remote={rules.AllowOutsideRange && NativeReach.Available}");
                return BatchResult.Blocked;
            }

            bool IsCurrent() => current != null && current() && factory != null && physics?.nearColliderLogic != null &&
                GameMain.isRunning && GameMain.localPlanet == planet && player != null && GameMain.mainPlayer == player &&
                player.planetData == planet && player.factory == factory && planet.factory == factory && factory.planet == planet &&
                planet.loaded && planet.factoryLoaded && planet.type != EPlanetType.Gas && planet.physics == physics && planet.aux != null &&
                player.controller?.actionBuild?.model != null;

            // Oil amount and miner display registrations are mutable; the well's
            // product, pool slot, position and model/collider identity must not be.
            bool SameWell() => IsCurrent() && item.ID == WorldOps.Oil && ReferenceEquals(item.prefabDesc, desc) &&
                TryWell(factory, veinId, product, out var now) && now.pos.Equals(well.pos) &&
                now.groupIndex == well.groupIndex && now.modelIndex == well.modelIndex && now.modelId == well.modelId &&
                now.colliderId == well.colliderId && planet.aux.Snap(now.pos, true).Equals(anchor);

            bool StillAuthorized()
            {
                if (!SameWell()) return false;
                var now = ReadOccupancy(factory, veinId, anchor, out var found);
                return old.Id == 0 ? now == Occupancy.Empty :
                    now == Occupancy.Built && found.Equals(old) && CanRetire(factory, old, veinId, anchor, desc, rules);
            }

            VerifiedSite Evaluate(Quaternion facing, HashSet<int> excluded, out EBuildCondition reason) =>
                survey.Evaluate(wellPos, facing, veinId, excluded, null, EVeinType.Oil, 0, out reason,
                    allowOutsideRange: rules.AllowOutsideRange);

            bool CheckClearedSite()
            {
                if (!StillCleared()) return false;
                survey.RefreshScene();
                var fresh = Evaluate(rotation, unmasked, out var postFailure);
                if (ExactPlan(fresh, veinId, anchor, rotation, desc) &&
                    fresh.Data.pos.Equals(plan.Data.pos) && fresh.Data.pos2.Equals(plan.Data.pos2) &&
                    fresh.Data.rot.Equals(plan.Data.rot) && fresh.Data.rot2.Equals(plan.Data.rot2) &&
                    fresh.Data.tilt.Equals(plan.Data.tilt) && StillCleared()) return true;
                AutoMinerPlugin.Trace($"oil batch post-removal check rejected: well={veinId}, native={postFailure}");
                return false;
            }

            bool StillCleared() => SameWell() && !WorldOps.TryObject(factory, old.Id, out _) &&
                ReadOccupancy(factory, veinId, anchor, out _) == Occupancy.Empty;
        }
        catch (Exception ex)
        {
            AutoMinerPlugin.Warn($"Oil batch interrupted: well={veinId}; {ex}");
            return BatchResult.Interrupted;
        }
    }

    private static bool TryWell(PlanetFactory factory, int veinId, int product, out VeinData well)
    {
        well = default;
        return product > 0 && factory.veinPool != null && WorldOps.TryVein(factory, veinId, out well) && well.type == EVeinType.Oil &&
            well.productId == product && !float.IsInfinity(well.pos.sqrMagnitude) && WorldOps.Visible(factory.planet, well) &&
            OwnsCollider(factory.planet.physics, well.colliderId, EObjectType.Vein, veinId);
    }

    private static bool OwnsCollider(PlanetPhysics physics, int colliderId, EObjectType type, int objectId)
    {
        var chunks = physics.colChunks;
        var chunkIndex = colliderId >> 20;
        var slot = colliderId & 0xFFFFF;
        if (colliderId <= 0 || chunks == null || chunkIndex >= chunks.Length || slot <= 0) return false;
        var chunk = chunks[chunkIndex];
        if (chunk?.colliderPool == null || slot >= chunk.cursor || slot >= chunk.colliderPool.Length) return false;
        ref var shape = ref chunk.colliderPool[slot];
        return shape.idType != 0 && shape.objType == type && shape.objId == objectId;
    }

    internal static Occupancy ReadOccupancy(PlanetFactory factory, int veinId, Vector3 anchor, out WorldOps.ObjectStamp old)
    {
        old = default;
        var prebuilds = factory.prebuildPool;
        var system = factory.factorySystem;
        var miners = system?.minerPool;
        if (miners == null || prebuilds == null || factory.entityPool == null ||
            system.minerCursor < 1 || system.minerCursor > miners.Length ||
            factory.prebuildCursor < 1 || factory.prebuildCursor > prebuilds.Length) return Occupancy.Unsafe;
        var pending = false;
        for (var i = 1; i < factory.prebuildCursor; ++i)
        {
            ref var ghost = ref prebuilds[i];
            if (ghost.id != i || !WorldOps.IsTool(ghost.protoId)) continue;
            if (!References(ghost.parameters, WorldOps.MineralParameterOffset(ghost.protoId), ghost.paramCount, veinId))
            {
                // An oil ghost with missing or foreign parameters at this exact
                // location is still protected, never treated as a spare body.
                if (ghost.protoId == WorldOps.Oil && AtOrigin(ghost.pos, anchor)) return Occupancy.Unsafe;
                continue;
            }
            if (pending || ghost.protoId != WorldOps.Oil || ghost.isDestroyed || ghost.ruinId != 0 || ghost.paramCount != 1)
                return Occupancy.Unsafe;
            pending = true;
        }
        if (pending) return Occupancy.Pending;

        // VeinData.minerCount/slots are for display and cannot prove exclusivity.
        for (var i = 1; i < system.minerCursor; ++i)
        {
            ref var miner = ref miners[i];
            if (miner.id != i || !References(miner.veins, 0, miner.veinCount, veinId)) continue;
            if (old.Id != 0 || miner.veinCount != 1 || !WorldOps.TryObject(factory, miner.entityId, out var built) ||
                built.Proto != WorldOps.Oil || built.Miner != i || !WorldOps.TryMiner(factory, built, EMinerType.Oil, out _))
                return Occupancy.Unsafe;
            old = built;
        }
        return old.Id == 0 ? Occupancy.Empty : Occupancy.Built;
    }

    private static bool CanRetire(PlanetFactory factory, WorldOps.ObjectStamp old, int veinId,
        Vector3 anchor, PrefabDesc desc, PlacementRules rules)
    {
        // WorldOps authorizes oil roots only under the separately confirmed
        // planet-batch demolition policy, even when this root happens to be near.
        if (!rules.ReplaceExistingMiners || !rules.AllowDistantRemoval ||
            old.Id <= 0 || old.Proto != WorldOps.Oil || old.Model != desc.modelIndex ||
            !AtOrigin(old.Position, anchor) || !ValidRotation(old.Rotation) ||
            !WorldOps.Still(factory, old) || !OwnsCollider(factory.planet.physics, old.Collider, EObjectType.None, old.Id) ||
            !WorldOps.TryMiner(factory, old, EMinerType.Oil, out var miner) ||
            miner.veinCount != 1 || miner.veins[0] != veinId || miner.insertTarget != 0 ||
            factory.entityConnPool == null || old.Id >= factory.entityConnPool.Length / 16 || WorldOps.HasConnection(factory, old.Id))
            return false;

        // Vanilla records belt and pending-sorter links in both objects' slots.
        // Also guard against a live sorter still holding a target reference.
        var system = factory.factorySystem;
        var inserters = system.inserterPool;
        if (inserters == null || system.inserterCursor < 1 || system.inserterCursor > inserters.Length) return false;
        for (var i = 1; i < system.inserterCursor; ++i)
        {
            ref var sorter = ref inserters[i];
            if (sorter.id == i && (sorter.pickTarget == old.Id || sorter.insertTarget == old.Id)) return false;
        }
        return true;
    }

    private static bool References(int[] parameters, int start, int count, int veinId)
    {
        if (parameters == null) return false;
        var end = Math.Min(count, parameters.Length);
        for (var i = start; i < end; ++i)
            if (parameters[i] == veinId) return true;
        return false;
    }

    private static bool AtOrigin(Vector3 point, Vector3 anchor) => (point - anchor).sqrMagnitude <= 1e-6f;

    private static bool ValidRotation(Quaternion q) =>
        Mathf.Abs(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w - 1f) < 0.001f;

    private static bool ExactPlan(VerifiedSite site, int veinId, Vector3 anchor, Quaternion rotation, PrefabDesc desc)
    {
        if (site == null) return false;
        var data = site.Data;
        return data.protoId == WorldOps.Oil && data.modelIndex == desc.modelIndex && !data.isDestroyed &&
            data.ruinId == 0 && data.itemRequired == 0 && data.filterId == 0 &&
            data.paramCount == 1 && data.parameters != null && data.parameters.Length != 0 && data.parameters[0] == veinId &&
            site.OreIds.Length == 1 && site.OreIds[0] == veinId && data.pos.Equals(anchor) && data.pos2.Equals(anchor) &&
            data.rot.Equals(data.rot2) && Quaternion.Angle(data.rot, rotation) <= 0.1f;
    }
}
