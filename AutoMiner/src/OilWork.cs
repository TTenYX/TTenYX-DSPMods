using System;
using System.Collections.Generic;
using AutoMiner.Planning;
using UnityEngine;

namespace AutoMiner;

internal static class OilWork
{
    // The well that the most recent single-site Place call queued (0 when it did
    // not queue anything). The plugin uses it to request automatic grid coverage.
    internal static int LastPlacedWell { get; private set; }

    internal static void Place(Player player, PlanetData planet, BuildTool_Click click, ItemProto item, PrefabDesc desc,
        PlacementRules rules, Vector3 aim, float heading, CursorSite cursor)
    {
        LastPlacedWell = 0;
        var factory = planet.factory;
        var ray = player.controller.cmd.raycast;
        if (ray != null && (ray.castEntity.protoId == WorldOps.Oil || ray.castPrebuild.protoId == WorldOps.Oil))
        {
            AutoMinerPlugin.Notify("这个油井已有萃取站或待建造对象。", "This seep already has an extractor or a pending extractor.");
            return;
        }
        var previewWell = cursor?.NativeNodes.Length == 1 ? cursor.NativeNodes[0] : 0;
        if (!TryWell(previewWell, out var well) && !TryWell(ray?.castVein.id ?? 0, out well))
        {
            well = default;
            var point = aim;
            var best = 5f * 5f;
            if (point.sqrMagnitude > 1f)
            {
                var surface = point.normalized * planet.realRadius;
                for (var id = 1; id < factory.veinCursor && id < factory.veinPool.Length; ++id)
                {
                    if (!TryWell(id, out var ore)) continue;
                    var d = (ore.pos.normalized * planet.realRadius - surface).sqrMagnitude;
                    if (d < best) { best = d; well = ore; }
                }
            }
        }
        if (well.id <= 0 || !WorldOps.Visible(planet, well))
        {
            AutoMinerPlugin.Notify("请将光标对准原油井。", "Point at an oil seep.");
            return;
        }
        if (WorldOps.OilOccupied(factory, well))
        {
            AutoMinerPlugin.Notify("这个油井已有萃取站或待建造对象。", "This seep already has an extractor or a pending extractor.");
            return;
        }
        var yaw = Mathf.Round(heading / 90f) * 90f;
        var keep = new HashSet<int>();
        var anchor = planet.aux.Snap(well.pos, true);
        var rotation = well.id == previewWell ? cursor.Pose.Rotation : Maths.SphericalRotation(anchor, yaw);
        using var survey = new NativeSurvey(player, planet, item, desc, click, new Bounds(anchor, Vector3.zero));
        var site = survey.Evaluate(new SurveyPose(well.pos, rotation), well.id, keep, null, EVeinType.Oil, 0,
            out var failure, allowOutsideRange: rules.AllowOutsideRange, allowGround: AutoMinerPlugin.FoundationEnabled);
        if (site != null && site.NeedsGround)
        {
            var brush = FoundationWork.BrushFor(desc);
            var laid = FoundationWork.TryLay(player, planet, anchor, brush, out var why);
            if (!laid && brush < 10)
                laid = FoundationWork.TryLay(player, planet, anchor, Mathf.Min(10, brush + 2), out why);
            if (!laid)
            {
                AutoMinerPlugin.Note($"oil foundation not laid: well={well.id}, brush={brush}, reason={why}, cells={FoundationWork.LastCells}, sand={FoundationWork.LastSand}");
                AutoMinerPlugin.Notify(
                    why == "sand"
                        ? $"沙土不足：这个油井需要 {FoundationWork.LastSand}，当前 {player.sandCount}。补土后再试。"
                        : why == "items"
                            ? $"地基不足：这个油井需要 {FoundationWork.LastCells}，当前 {FoundationWork.Stock(player)}。补地基后再试。"
                            : "缺少地基或沙土，未铺设萃取站。",
                    why == "sand"
                        ? $"Not enough soil: this seep needs {FoundationWork.LastSand}, you have {player.sandCount}."
                        : why == "items"
                            ? $"Not enough foundation items: this seep needs {FoundationWork.LastCells}, you have {FoundationWork.Stock(player)}."
                            : "Foundation items or soil are insufficient. The extractor was not placed.");
                return;
            }
            survey.RefreshScene();
            var raised = factory.veinPool[well.id].pos;
            AutoMinerPlugin.Note($"oil foundation laid: well={well.id}, pos={raised}");
            site = survey.Evaluate(new SurveyPose(raised, rotation), well.id, keep, null, EVeinType.Oil, 0, out failure,
                allowOutsideRange: rules.AllowOutsideRange);
        }
        if (site == null || WorldOps.OilOccupied(factory, factory.veinPool[well.id]))
        {
            AutoMinerPlugin.Note($"oil placement rejected: planet={planet.id}, well={well.id}, previewWell={previewWell}, native={failure}, result={survey.LastRejection}, remote={rules.AllowOutsideRange && NativeReach.Available}, distance={(anchor - player.position).magnitude:F1}");
            if (site != null) AutoMinerPlugin.Notify("这个油井已有萃取站或待建造对象。", "This seep already has an extractor or a pending extractor.");
            else if (survey.LastRejection == NativeSurvey.Rejection.Range && !rules.AllowOutsideRange)
                AutoMinerPlugin.Notify("这个油井超出机甲建造范围，且单点远距铺设已关闭。", "This seep is outside mecha build range, and remote single-site placement is disabled.");
            else if (survey.LastRejection == NativeSurvey.Rejection.NativeCondition && failure != EBuildCondition.Ok)
            {
                var reason = BuildPreview.GetConditionText(failure);
                AutoMinerPlugin.Notify("这个油井无法铺设：" + reason, "Could not place at this seep: " + reason);
            }
            else AutoMinerPlugin.Notify("未能确认这口油井的合法建造位置。", "No valid extractor site was confirmed for this seep.");
            return;
        }
        var count = WorldOps.ApplyReplacement(player, factory, new List<WorldOps.ObjectStamp>(), new List<WorldOps.ObjectStamp>(),
            new List<VerifiedSite> { site }, WorldOps.Oil, rules);
        if (count == 1) LastPlacedWell = well.id;
        if (count != 1)
            AutoMinerPlugin.Notify("未能安排原油萃取站，请检查库存和现场。", "The extractor could not be queued. Check your inventory and the site.");
        else if (!WorldOps.InReach(player, site.Data.pos))
            AutoMinerPlugin.Notify("已放置范围外的原油萃取站绿模，等待无人机建造。", "Funded Oil Extractor queued beyond mecha range; awaiting construction drones.");
        else AutoMinerPlugin.Notify("已安排原油萃取站建造。", "Oil Extractor queued for construction.");

        bool TryWell(int id, out VeinData vein) => WorldOps.TryVein(factory, id, out vein) &&
            vein.type == EVeinType.Oil && WorldOps.Visible(planet, vein);
    }

    internal static int HoveredObject(int entity, int entityProto, int ghost, int ghostProto) =>
        entity > 0 ? (entityProto == WorldOps.Oil ? entity : 0) : ghost > 0 && ghostProto == WorldOps.Oil ? -ghost : 0;

    internal static int PendingWell(PrebuildData ghost) => ghost.paramCount == 1 && ghost.parameters is { Length: > 0 }
        ? ghost.parameters[0] : 0;

    internal static void Turn(Player player, PlanetData planet, int id)
    {
        var factory = planet.factory;
        if (!WorldOps.TryObject(factory, id, out var old) || old.Proto != WorldOps.Oil) return;
        var pending = id < 0;
        var miner = default(MinerComponent);
        var wellId = pending ? PendingWell(factory.prebuildPool[-id]) :
            WorldOps.TryMiner(factory, old, EMinerType.Oil, out miner) && miner.veinCount == 1 ? miner.veins[0] : 0;
        if (miner.insertTarget != 0 || WorldOps.HasConnection(factory, id))
        {
            AutoMinerPlugin.Notify("萃取站仍有连接，请先拆除相连的传送带或分拣器。", "Disconnect the extractor's belt or sorter before rotating it.");
            return;
        }
        if (!WorldOps.TryVein(factory, wellId, out var well) || well.type != EVeinType.Oil ||
            !WorldOps.Visible(planet, well) || !WorldOps.InReach(player, old.Position))
        {
            AutoMinerPlugin.Trace($"oil rotation: unavailable target={id}, well={wellId}, inRange={WorldOps.InReach(player, old.Position)}");
            AutoMinerPlugin.Notify("萃取站或原油井不可用，或超出建造范围。", "The extractor or its seep is unavailable or out of build range.");
            return;
        }
        var item = LDB.items.Select(old.Proto);
        var desc = LDB.models.Select(old.Model)?.prefabDesc;
        if (item == null || desc == null || !desc.oilMiner) return;
        var desired = old.Rotation * Quaternion.AngleAxis(90f, Vector3.up);
        var masks = new HashSet<int> { id };
        var handPreview = player.controller.actionBuild.activeTool as BuildTool_Click;
        using var survey = new NativeSurvey(player, planet, item, desc, handPreview, new Bounds(old.Position, Vector3.zero));
        var checkedSite = survey.Evaluate(well.pos, desired, well.id, masks, null, EVeinType.Oil, 0, out var failure);
        // Native oil validation can resnap. Never move an existing extractor as a side effect.
        if (checkedSite == null || (checkedSite.Data.pos - old.Position).sqrMagnitude > 1e-6f ||
            Quaternion.Angle(checkedSite.Data.rot, desired) > 0.1f ||
            !WorldOps.Still(factory, old) || WorldOps.HasConnection(factory, id) ||
            (pending ? PendingWell(factory.prebuildPool[-id]) != well.id :
                !WorldOps.TryMiner(factory, old, EMinerType.Oil, out miner) || miner.insertTarget != 0 ||
                miner.veinCount != 1 || miner.veins[0] != well.id))
        {
            AutoMinerPlugin.Trace($"oil rotation rejected: target={id}, well={well.id}, native={failure}");
            AutoMinerPlugin.Notify("旋转后的朝向不满足原版建造条件，原萃取站未改动。", "The new orientation cannot be built here. The extractor was left unchanged.");
            return;
        }
        if (pending)
        {
            if (RotatePending(factory, old, desc, desired))
            {
                AutoMinerPlugin.Note($"oil rotation: prebuild={-id}, well={well.id}, funded={factory.prebuildPool[-id].itemRequired == 0}");
                AutoMinerPlugin.Notify("原油萃取站预建已旋转 90°，供料状态不变。", "Oil Extractor prebuild rotated 90°. Its funding state is unchanged.");
            }
            else AutoMinerPlugin.Notify("无法刷新预建萃取站，原朝向未改动。", "The extractor prebuild could not be refreshed. Its orientation is unchanged.");
            return;
        }
        var turned = checkedSite.Data;
        turned.pos = turned.pos2 = old.Position;
        turned.rot = turned.rot2 = desired;
        turned.tilt = factory.entityPool[id].tilt;
        var recovery = turned;
        recovery.rot = recovery.rot2 = old.Rotation;
        // A rotation is not a discard command. Preserve the ordinary salvage
        // result even when the sandbox's instant-demolish option would clear oil.
        if (GameMain.sandboxToolsEnabled && GameMain.preferences.instantDismantle)
            factory.factorySystem.TakeBackItems_Miner(player, old.Miner);
        if (!WorldOps.ConsumeBuiltAsset(player, factory, old)) return;
        var pre = WorldOps.SpawnPrebuild(factory, turned);
        var outPose = turned;
        var rotated = pre > 0;
        if (pre <= 0)
        {
            outPose = recovery;
            pre = WorldOps.SpawnPrebuild(factory, recovery);
        }
        if (pre <= 0)
        {
            player.TryAddItemToPackage(WorldOps.Oil, 1, 0, true);
            AutoMinerPlugin.Notify("原版建造未完成，已返还萃取站。", "The game did not rebuild the extractor. Its item was returned.");
            return;
        }
        if (!WorldOps.MatchesPrebuild(factory, pre, outPose))
        {
            AutoMinerPlugin.Notify("萃取站重建状态已改变，请检查现场。", "The extractor's rebuild state changed. Check the site.");
            return;
        }
        var entity = 0;
        void Built(PlanetFactory f, int actual, int ghost)
        {
            if (f == factory && ghost == pre) entity = actual;
        }
        PlanetFactory.onFactoryBuildEntity += Built;
        try { factory.BuildFinally(player, pre, autoRefresh: true, flattenTerrain: false); }
        finally { PlanetFactory.onFactoryBuildEntity -= Built; }
        if (WorldOps.TryObject(factory, entity, out var renewed) && renewed.Proto == WorldOps.Oil && renewed.Model == old.Model &&
            renewed.Position.Equals(outPose.pos) && Quaternion.Angle(renewed.Rotation, outPose.rot) < 0.1f &&
            WorldOps.TryMiner(factory, renewed, EMinerType.Oil, out var next) && next.veinCount == 1 && next.veins[0] == well.id)
        {
            // Contents use the ordinary native salvage path. Carry over only timing, not
            // old entity references, electrical state or the pre-existing output buffer.
            ref var saved = ref factory.factorySystem.minerPool[renewed.Miner];
            saved.costFrac = miner.costFrac;
            saved.time = miner.time;
            if (rotated)
            {
                AutoMinerPlugin.Note($"oil rotation: entity={entity}, well={well.id}");
                AutoMinerPlugin.Notify("原油萃取站已旋转 90°。", "Oil Extractor rotated 90°.");
            }
            else AutoMinerPlugin.Notify("新朝向未建成，已恢复原朝向。", "The rotation could not be built; the original orientation was restored.");
            return;
        }
        AutoMinerPlugin.Notify("原版没有完成已付萃取站的重建，请检查现场。", "The game did not finish rebuilding the paid extractor. Check the site.");
    }

    internal static void SetPendingRotation(ref PrebuildData ghost, Quaternion desired, int collider)
    {
        ghost.rot = ghost.rot2 = desired;
        ghost.colliderId = collider;
    }

    private static bool RotatePending(PlanetFactory factory, WorldOps.ObjectStamp old, PrefabDesc desc, Quaternion desired)
    {
        var physics = factory.planet.physics;
        var gpu = GameMain.gpuiManager;
        var id = -old.Id;
        if (physics == null || gpu == null || gpu.activeFactory != factory || old.ModelHandle <= 0 || old.Collider <= 0 ||
            desc.colliders is not { Length: > 0 } || !WorldOps.Still(factory, old)) return false;
        var newColliders = 0;
        try
        {
            foreach (var shape in desc.colliders)
            {
                var next = physics.AddColliderData(shape.BindToObject(id, newColliders, EObjectType.Prebuild, old.Position, desired));
                if (next <= 0) return false;
                newColliders = next;
            }
            // Updating the stock prebuild renderer retains the paid/unpaid bit.
            // Keep the same ID, drone references, warning and oil parameters.
            gpu.AlterPrebuildModel(old.Model, old.ModelHandle, id, old.Position, desired);
            SetPendingRotation(ref factory.prebuildPool[id], desired, newColliders);
            newColliders = 0;
            physics.RemoveLinkedColliderData(old.Collider);
            return true;
        }
        finally
        {
            if (newColliders > 0) physics.RemoveLinkedColliderData(newColliders);
            physics.SetPlanetPhysicsColliderDirty();
            physics.RefreshColliders();
            physics.raycastLogic?.NotifyObjectRemove(EObjectType.Prebuild, id);
        }
    }

}
