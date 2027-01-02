using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using AutoMiner.Planning;
using UnityEngine;

namespace AutoMiner;

// Covers the mining buildings touched by a placement round and links their power
// nodes into one existing grid. "Complete grid" additionally walks every existing
// network on the planet into one. Planning only reads the world; placement happens
// through ordinary affordable/white prebuilds and the vanilla build validator.
internal sealed class PowerWork : IDisposable
{
    internal const int Tesla = 2201;
    internal const int Substation = 2212;
    // BuildTool_Click rejects two power nodes closer than 3.5 m (12.25 squared).
    // Keep a small margin because planning uses reference-sphere chords and the
    // vanilla check compares world positions after terrain/foundation snapping.
    internal const float NativePowerNodeSpacing = 3.5f;
    internal const float PlannedNodeSpacingMargin = 0.2f;

    internal static float PlannedClearance(float footprint) =>
        Mathf.Max(NativePowerNodeSpacing + PlannedNodeSpacingMargin, footprint * 2.05f);

    private sealed class Building
    {
        internal Vector3 Pos, S;
    }

    private sealed class Cluster
    {
        internal readonly List<Building> Uncovered = new();
        internal readonly HashSet<int> CoverNodes = new();
    }

    private sealed class ChainResult
    {
        internal bool Success;
    }

    private readonly Player player;
    private readonly object session = NebulaPlacement.Session;
    private readonly PlanetData planet;
    private readonly PlanetFactory factory;
    private readonly ItemProto item;
    private readonly string nodeName;
    private readonly bool full;
    private readonly HashSet<int> seedVeins;
    private readonly Func<bool> allowed;
    private readonly float cover, connect, rr;
    private readonly int brush;
    private readonly float footprint;

    private NativeSurvey survey;
    private GridTopology nodes;
    private readonly List<(int Id, int Proto, Vector3 Pos)> pending = new();
    private readonly List<(int Id, int Proto, Vector3 Pos)> existing = new();
    private int pendingWhite;
    private readonly List<VerifiedSite> sites = new();
    private readonly List<Cluster> clusters = new();
    private readonly HashSet<(int, int, int)> tried = new();
    private readonly HashSet<long> failedLinks = new();
    private readonly Stopwatch slice = new();
    private IEnumerator<bool> routine;
    private bool awaiting, confirmed, completed, aborted;
    private NebulaPlacement.Request pendingSubmission;
    private bool serverHalted;
    private int shortfall;
    private bool promptTaken, committing;
    private int processed;
    private PanelTask panelTask;
    private (int Stage, int Done, int Count, int Pending) lastPanelKey = (-1, 0, 0, 0);

    private int totalBuildings, initialCovered, planMissing, networkCountBefore, coverSites, bridgeSites;
    private int committed, fundedCount, whiteCount, failedCommit, foundationsLaid;
    private string summaryZh = "", summaryEn = "";

    internal bool AwaitingConfirmation => awaiting && !confirmed;
    internal PlanetData Planet => planet;
    internal string SummaryZh => summaryZh;
    internal string SummaryEn => summaryEn;
    internal int PlannedSites => sites.Count;
    internal int CommittedSites => committed;
    internal int MissingBuildings => planMissing;
    internal int FailedCommit => failedCommit;
    internal int FundedCount => fundedCount;
    internal int WhiteCount => whiteCount;
    internal int BridgeCount => bridgeSites;
    internal int CoverCount => coverSites;
    internal bool WaitingServer => pendingSubmission != null && !pendingSubmission.Outcome.HasValue;
    internal bool ServerHalted => serverHalted;
    internal bool IsCurrent => WorldSame;
    internal PanelMessage ResultHeading => full ? new("补齐电网 · 本次结果", "Complete grid · Result") : new("自动补电 · 本次结果", "Auto grid · Result");

    internal PanelTask Progress
    {
        get
        {
            var stage = committing ? 2 : AwaitingConfirmation ? 1 : 0;
            var key = (stage, processed, sites.Count, pending.Count);
            if (lastPanelKey == key) return panelTask;
            lastPanelKey = key;
            var title = full ? new PanelMessage("补齐电网", "Complete grid") : new PanelMessage("自动补电", "Auto grid");
            var heading = new PanelMessage(title.Chinese + (committing ? " · 施工中" : " · 只读预估"),
                title.English + (committing ? " · Building" : " · Estimate only"));
            var status = WaitingServer ? new PanelMessage("等待服务器确认节点批次…", "Waiting for server power-node confirmation…") : committing ? new PanelMessage(
                $"已处理 {processed}/{sites.Count} · 绿模 {fundedCount} · 白模 {whiteCount} · 失败 {failedCommit}",
                $"Processed {processed}/{sites.Count} · Funded {fundedCount} · White {whiteCount} · Failed {failedCommit}") :
                AwaitingConfirmation ? new PanelMessage("等待确认补齐电网。", "Waiting for grid confirmation.") : new PanelMessage(
                $"正在规划覆盖与桥接 · 已选 {sites.Count} 个节点 · 已有待建 {pending.Count} 个（白模 {pendingWhite}）",
                $"Planning coverage and links · {sites.Count} new nodes · {pending.Count} pending ({pendingWhite} white)");
            return panelTask = new PanelTask(status, true, processed, committing ? sites.Count : 0, true, heading);
        }
    }

    internal PowerWork(Player player, PlanetData planet, int proto, bool full, HashSet<int> seedVeins, Func<bool> allowed)
    {
        this.player = player;
        this.planet = planet;
        this.factory = planet.factory;
        this.full = full;
        this.seedVeins = seedVeins;
        this.allowed = allowed;
        item = LDB.items.Select(proto);
        if (item?.prefabDesc == null || item.prefabDesc.powerCoverRadius <= 0f || item.prefabDesc.powerConnectDistance <= 0f)
            throw new InvalidOperationException("Missing power-node prefab: " + proto);
        nodeName = item.name;
        cover = item.prefabDesc.powerCoverRadius;
        connect = item.prefabDesc.powerConnectDistance;
        rr = planet.realRadius + 0.2f;
        brush = FoundationWork.BrushFor(item.prefabDesc);
        var foot = 0f;
        foreach (var shape in item.prefabDesc.buildColliders ?? Array.Empty<ColliderData>())
        {
            var horizontal = new Vector2(shape.pos.x, shape.pos.z).magnitude +
                new Vector2(shape.ext.x, shape.ext.z).magnitude;
            if (horizontal > foot) foot = horizontal;
        }
        footprint = foot;
    }

    // Planning validates against the current scene, so previously accepted (but
    // not yet spawned) planned sites are invisible to the vanilla validator. Keep
    // their conservative horizontal envelopes apart; commit still revalidates.
    private bool TooCloseToPlanned(Vector3 pos)
    {
        return nodes.NearPlanned(Scale(pos), PlannedClearance(footprint));
    }

    private bool WorldSame => session == NebulaPlacement.Session && GameMain.isRunning && GameMain.localPlanet == planet && planet.factory == factory &&
        GameMain.mainPlayer == player && player.factory == factory && planet.factoryLoaded && planet.loaded;

    internal bool Tick()
    {
        if (completed) return true;
        if (!WorldSame)
        {
            Abort("world changed");
            return true;
        }
        if (aborted) return true;
        if (awaiting && !confirmed) return false;
        if (WaitingServer) return false;
        if (allowed != null && !allowed()) return false;
        if (routine == null) routine = Lifecycle();
        slice.Restart();
        while (slice.Elapsed.TotalMilliseconds < 4.0)
        {
            if (!routine.MoveNext())
            {
                routine = null;
                completed = true;
                break;
            }
            if (AwaitingConfirmation || completed || WaitingServer) break;
        }
        return completed;
    }

    internal void Confirm() { if (AwaitingConfirmation && !completed) confirmed = true; }

    // The plugin turns this into one game message box per estimate. A cancel
    // callback simply disposes this work before anything was built.
    internal bool TakeConfirmationPrompt()
    {
        if (!AwaitingConfirmation || promptTaken || sites.Count == 0) return false;
        promptTaken = true;
        return true;
    }

    internal string ConfirmationZh()
    {
        if (NebulaPlacement.Active)
        {
            var online = EstimateAvailable();
            var onlineText = $"将给本星球 {clusters.Count} 个矿簇补电，并合并 {networkCountBefore} 张现存电网。\n" +
                       $"计入原有待建节点 {pending.Count} 个（白模 {pendingWhite}），预计还需覆盖 {totalBuildings - initialCovered} 台矿机。\n" +
                       $"预计新增{nodeName} {sites.Count} 个（覆盖 {coverSites} · 桥接 {bridgeSites}）。\n" +
                       $"联机按本人手持/背包库存：{Math.Min(online, sites.Count)} 个可建绿模；其余 {Math.Max(0, sites.Count - online)} 个暂不施工，补足后重新运行。";
            if (planMissing > 0) onlineText += $"\n其中 {planMissing} 台矿机仍找不到合法覆盖位置，确认后仍会报告缺口。";
            return onlineText;
        }
        var available = EstimateAvailable();
        var text = $"将给本星球 {clusters.Count} 个矿簇补电，并合并 {networkCountBefore} 张现存电网。\n" +
                   $"计入原有待建节点 {pending.Count} 个（白模 {pendingWhite}），预计还需覆盖 {totalBuildings - initialCovered} 台矿机。\n" +
                   $"预计新增{nodeName} {sites.Count} 个（覆盖 {coverSites} · 桥接 {bridgeSites}）。\n" +
                   $"按当前库存：{available} 个可排绿模，{Math.Max(0, sites.Count - available)} 个排白模。";
        if (planMissing > 0) text += $"\n其中 {planMissing} 台矿机仍找不到合法覆盖位置，确认后仍会报告缺口。";
        return text;
    }

    internal string ConfirmationEn()
    {
        if (NebulaPlacement.Active)
        {
            var online = EstimateAvailable();
            var onlineText = $"Cover {clusters.Count} deposit(s) and merge {networkCountBefore} existing grid(s) on this planet.\n" +
                       $"Including {pending.Count} pending node(s) ({pendingWhite} white), {totalBuildings - initialCovered} miner(s) still need coverage.\n" +
                       $"Estimated additions: {nodeName} × {sites.Count} (coverage {coverSites}, bridging {bridgeSites}).\n" +
                       $"Multiplayer uses your own hand and inventory only: {Math.Min(online, sites.Count)} funded, {Math.Max(0, sites.Count - online)} deferred until you restock and run again.";
            if (planMissing > 0) onlineText += $"\n{planMissing} miner(s) still have no legal coverage site; the shortfall will be reported after confirmation.";
            return onlineText;
        }
        var available = EstimateAvailable();
        var text = $"Cover {clusters.Count} deposit(s) and merge {networkCountBefore} existing grid(s) on this planet.\n" +
                   $"Including {pending.Count} pending nodes ({pendingWhite} white), {totalBuildings - initialCovered} miner(s) still need coverage.\n" +
                   $"Estimated additions: {nodeName} × {sites.Count} (coverage {coverSites}, bridging {bridgeSites}).\n" +
                   $"From current stock: {available} funded, {Math.Max(0, sites.Count - available)} white ghost(s).";
        if (planMissing > 0) text += $"\n{planMissing} miner(s) still have no legal coverage site; the shortfall will be reported after confirmation.";
        return text;
    }

    private int EstimateAvailable()
    {
        if (NebulaPlacement.Active) return WorldOps.Stock(player, item.ID);
        if (CheatEnablerCompat.ArchitectMode) return sites.Count;
        var stock = WorldOps.Stock(player, item.ID);
        if (stock >= sites.Count) return sites.Count;
        return stock + Math.Min(sites.Count - stock, WorldOps.PlanetStock(factory, item.ID));
    }

    private void Abort(string why)
    {
        if (aborted) return;
        aborted = completed = true;
        summaryZh = $"电网或现场已变化，已停止补电。已排 {committed} 个节点，保留已排建筑，请重新预估。";
        summaryEn = $"Grid or site changed. Stopped after queuing {committed} node(s). Existing orders kept; estimate again.";
        AutoMinerPlugin.Note($"grid work aborted: {why}");
    }

    private IEnumerator<bool> Lifecycle()
    {
        foreach (var _ in Gather()) yield return true;
        if (aborted) yield break;
        foreach (var cluster in clusters)
            foreach (var _ in CoverCluster(cluster)) yield return true;
        if (full)
        {
            foreach (var _ in MergeAll()) yield return true;
        }
        else
        {
            foreach (var cluster in clusters)
                foreach (var _ in LinkCluster(cluster)) yield return true;
        }
        planMissing = 0;
        foreach (var cluster in clusters) planMissing += cluster.Uncovered.Count;
        if (full && sites.Count > 0)
        {
            awaiting = true;
            while (!confirmed) yield return true;
            awaiting = false;
        }
        // Never rely on a cancelled or recycled tower while the confirmation was open.
        if (!PendingStillCurrent(factory, pending) || !BuiltStillCurrent()) { Abort("grid changed before commit"); yield break; }
        if (sites.Count > 0)
        {
            committing = true;
            // Physics may have changed while the estimate dialog was on screen.
            survey.RefreshScene();
            var commit = NebulaPlacement.Active ? CommitRoutineMultiplayer() : CommitRoutine();
            foreach (var _ in commit) yield return true;
            if (aborted) yield break;
            if (serverHalted)
            {
                summaryZh = "联机回播未确认，补电已停止。已排节点保留，请检查现场并重新连接。";
                summaryEn = "Server confirmation failed; grid work stopped. Existing orders kept; check the site and reconnect.";
                completed = true;
                AutoMinerPlugin.Note("grid work halted by server confirmation");
                yield break;
            }
        }
        Summarize();
        completed = true;
    }

    // ---------------------------------------------------------------- geometry
    private Vector3 Scale(Vector3 p)
    {
        var m = p.magnitude;
        return m > 1e-5f ? p * (rr / m) : Vector3.zero;
    }

    // The game compares node/plug positions after normalising each to the same
    // reference sphere (realRadius + 0.2). These pure helpers mirror that for
    // offline checks and keep the chord-distance arithmetic in one place.
    internal static bool InCoverRange(Vector3 nodePos, float coverRadius, Vector3 targetPos, float referenceRadius)
    {
        var a = nodePos.normalized * referenceRadius;
        var b = targetPos.normalized * referenceRadius;
        return (a - b).sqrMagnitude <= coverRadius * coverRadius;
    }

    internal static bool InLinkRange(Vector3 aPos, float aConnection, Vector3 bPos, float bConnection, float referenceRadius)
    {
        var d = (aPos.normalized - bPos.normalized).magnitude * referenceRadius;
        return d <= Mathf.Max(aConnection, bConnection);
    }

    private static (int, int, int) Key(Vector3 p) =>
        (Mathf.RoundToInt(p.x * 20f), Mathf.RoundToInt(p.y * 20f), Mathf.RoundToInt(p.z * 20f));

    private Vector3 Surface(Vector3 dir)
    {
        dir.Normalize();
        var start = dir * (planet.realRadius + 80f);
        return Physics.Raycast(start, -dir, out var hit, 160f, 8720, QueryTriggerInteraction.Collide) && hit.distance > 0f
            ? hit.point : dir * rr;
    }

    private static void Basis(Vector3 up, out Vector3 e1, out Vector3 e2)
    {
        e1 = Vector3.Cross(up, Vector3.up);
        if (e1.sqrMagnitude < 1e-6f) e1 = Vector3.right;
        e1.Normalize();
        e2 = Vector3.Cross(up, e1).normalized;
    }

    // ---------------------------------------------------------------- gathering
    internal static bool PendingNode(in PrebuildData ghost, int slot) => slot > 0 && ghost.id == slot && !ghost.isDestroyed &&
        (ghost.protoId == Tesla || ghost.protoId == Substation) && ghost.itemRequired >= 0 && CursorSite.HasPoint(ghost.pos);

    private bool BuiltStillCurrent()
    {
        var ps = factory.powerSystem;
        var limit = Math.Min(ps?.nodeCursor ?? 0, ps?.nodePool?.Length ?? 0);
        var end = Math.Min(factory.entityCursor, factory.entityPool?.Length ?? 0);
        foreach (var (id, proto, pos) in existing)
        {
            if (id >= end) return false;
            ref var e = ref factory.entityPool[id];
            if (e.id != id || e.protoId != proto || !e.pos.Equals(pos) || e.powerNodeId <= 0 || e.powerNodeId >= limit) return false;
            ref var node = ref ps.nodePool[e.powerNodeId];
            if (node.id != e.powerNodeId || node.entityId != id) return false;
        }
        return true;
    }

    internal static bool PendingStillCurrent(PlanetFactory factory, List<(int Id, int Proto, Vector3 Pos)> snapshot)
    {
        var ghosts = factory.prebuildPool;
        HashSet<(int Proto, Vector3 Pos)> built = null;
        foreach (var (id, proto, pos) in snapshot)
        {
            if (ghosts != null && id > 0 && id < factory.prebuildCursor && id < ghosts.Length &&
                PendingNode(ghosts[id], id) && ghosts[id].protoId == proto && ghosts[id].pos.Equals(pos)) continue;
            // Drones may finish while a plan is open. Verify the real entity and
            // reciprocal power node, never assume the prebuild ID is an entity ID.
            if (built == null)
            {
                built = new HashSet<(int, Vector3)>();
                var ps = factory.powerSystem;
                var end = Math.Min(ps?.nodeCursor ?? 0, ps?.nodePool?.Length ?? 0);
                var limit = Math.Min(factory.entityCursor, factory.entityPool?.Length ?? 0);
                for (var i = 1; i < end; ++i)
                {
                    ref var node = ref ps.nodePool[i];
                    if (node.id != i || node.entityId <= 0 || node.entityId >= limit) continue;
                    ref var ent = ref factory.entityPool[node.entityId];
                    if (ent.id == node.entityId && ent.powerNodeId == i) built.Add((ent.protoId, ent.pos));
                }
            }
            if (!built.Contains((proto, pos))) return false;
        }
        return true;
    }

    private IEnumerable<bool> Gather()
    {
        if (factory.powerSystem?.nodePool == null || factory.powerSystem.netPool == null || factory.entityPool == null)
        { Abort("power system unavailable"); yield break; }
        var snapshot = ReadNodes();
        var maximum = Math.Max(Math.Max(connect, cover), PlannedClearance(footprint));
        foreach (var n in snapshot) maximum = Math.Max(maximum, Math.Max(n.Connect, n.Cover));
        nodes = new GridTopology(maximum);
        foreach (var n in snapshot)
        {
            nodes.Add(n);
            if ((nodes.Count & 63) == 0) yield return true;
        }
        networkCountBefore = nodes.BuiltNetworks;
        ReadBuildings();
        var checkedBuildings = 0;
        foreach (var cluster in clusters)
        {
            totalBuildings += cluster.Uncovered.Count;
            for (var i = cluster.Uncovered.Count - 1; i >= 0; --i)
            {
                if (nodes.CollectCoverage(cluster.Uncovered[i].S, cluster.CoverNodes))
                {
                    cluster.Uncovered.RemoveAt(i);
                    ++initialCovered;
                }
                if ((++checkedBuildings & 127) == 0) yield return true;
            }
        }
        planMissing = totalBuildings - initialCovered;
        AutoMinerPlugin.Note($"grid plan gathered: clusters={clusters.Count}, buildings={totalBuildings}, coveredBefore={initialCovered}, nodes={nodes.Count}, pending={pending.Count}, white={pendingWhite}, networks={networkCountBefore}, mode={item.ID}, cover={cover}, connect={connect}");
        yield return true;
    }

    private List<GridTopology.Node> ReadNodes()
    {
        var ps = factory.powerSystem;
        var ents = factory.entityPool;
        var nodeEnd = Math.Min(ps.nodeCursor, ps.nodePool.Length);
        var snapshot = new List<GridTopology.Node>(nodeEnd);
        for (var id = 1; id < nodeEnd; ++id)
        {
            ref var node = ref ps.nodePool[id];
            if (node.id != id) continue;
            var e = node.entityId;
            if (e <= 0 || e >= factory.entityCursor || e >= ents.Length) continue;
            ref var ent = ref ents[e];
            if (ent.id != e || ent.powerNodeId != id) continue;
            var s = Scale(ent.pos);
            existing.Add((e, ent.protoId, ent.pos));
            snapshot.Add(new GridTopology.Node(ent.pos, s, node.coverRadius, node.connectDistance, node.networkId, built: true));
        }
        var ghosts = factory.prebuildPool;
        var end = Math.Min(factory.prebuildCursor, ghosts?.Length ?? 0);
        for (var id = 1; id < end; ++id)
        {
            ref var ghost = ref ghosts[id];
            if (!PendingNode(ghost, id)) continue;
            var desc = LDB.items.Select(ghost.protoId)?.prefabDesc;
            if (desc == null || !(desc.powerCoverRadius > 0f) || !(desc.powerConnectDistance > 0f)) continue;
            snapshot.Add(new GridTopology.Node(ghost.pos, Scale(ghost.pos), desc.powerCoverRadius, desc.powerConnectDistance, pending: true));
            pending.Add((id, ghost.protoId, ghost.pos));
            if (ghost.itemRequired > 0) ++pendingWhite;
        }
        return snapshot;
    }

    private void ReadBuildings()
    {
        var ents = factory.entityPool;
        var map = new Dictionary<long, Cluster>();
        var sys = factory.factorySystem;
        var entityEnd = Math.Min(factory.entityCursor, ents.Length);
        var minerEnd = Math.Min(sys?.minerCursor ?? 0, sys?.minerPool?.Length ?? 0);
        var miningEntities = new List<int>();
        for (var i = 1; i < minerEnd; ++i)
        {
            ref var miner = ref sys.minerPool[i];
            if (miner.id != i || miner.entityId <= 0 || miner.entityId >= entityEnd || miner.veins == null || miner.veinCount <= 0) continue;
            ref var ent = ref ents[miner.entityId];
            if (ent.id != miner.entityId || !WorldOps.IsTool(ent.protoId) || ent.minerId != i) continue;
            miningEntities.Add(ent.id);
        }
        // Preserve the original entity order: the first building breaks scoring ties.
        miningEntities.Sort();
        foreach (var id in miningEntities)
        {
            ref var ent = ref ents[id];
            ref var miner = ref sys.minerPool[ent.minerId];
            AddBuilding(map, ent.pos, miner.veins, 0, miner.veinCount);
        }
        var ghosts = factory.prebuildPool;
        if (ghosts != null)
        {
            var end = Math.Min(factory.prebuildCursor, ghosts.Length);
            for (var i = 1; i < end; ++i)
            {
                ref var ghost = ref ghosts[i];
                if (ghost.id != i || ghost.isDestroyed || !WorldOps.IsTool(ghost.protoId) || ghost.parameters == null) continue;
                var first = WorldOps.MineralParameterOffset(ghost.protoId);
                if (first < 0 || first >= ghost.paramCount) continue;
                AddBuilding(map, ghost.pos, ghost.parameters, first, ghost.paramCount);
            }
        }
        clusters.AddRange(map.Values);
    }

    private void AddBuilding(Dictionary<long, Cluster> map, Vector3 pos, int[] binds, int start, int count)
    {
        var first = 0;
        for (var k = start; k < count && k < binds.Length; ++k)
        {
            var id = binds[k];
            if (id <= 0 || (seedVeins != null && !seedVeins.Contains(id))) continue;
            if (id >= factory.veinPool.Length || factory.veinPool[id].id != id) continue;
            first = id;
            break;
        }
        if (first == 0) return;
        ref var vein = ref factory.veinPool[first];
        long key;
        if (vein.type == EVeinType.Oil) key = ((long)(int)EVeinType.Oil << 32) | (uint)first;
        else
        {
            var group = vein.groupIndex > 0 ? vein.groupIndex : first;
            key = ((long)(int)vein.type << 32) | (uint)group;
        }
        if (!map.TryGetValue(key, out var cluster)) map.Add(key, cluster = new Cluster());
        cluster.Uncovered.Add(new Building { Pos = pos, S = Scale(pos) });
    }

    private int AddNode(VerifiedSite siteAdded, bool bridge)
    {
        var pos = siteAdded.Data.pos;
        var index = nodes.Add(new GridTopology.Node(pos, Scale(pos), cover, connect));
        sites.Add(siteAdded);
        if (bridge) ++bridgeSites; else ++coverSites;
        return index;
    }

    // ------------------------------------------------------------- validation
    private bool TryValidate(Vector3 pos, out VerifiedSite site)
    {
        site = null;
        // An already covered star needs no physics survey at all.
        survey ??= new NativeSurvey(player, planet, item, item.prefabDesc,
            player.controller?.actionBuild?.activeTool as BuildTool_Click,
            new Bounds(Vector3.zero, Vector3.one * (planet.realRadius * 4f + 100f)));
        var rotated = Maths.SphericalRotation(pos.normalized, 0f);
        var found = survey.EvaluatePower(new SurveyPose(pos, rotated), out _, true,
            AutoMinerPlugin.FoundationEnabled && FoundationWork.Available);
        if (found == null) return false;
        if (survey.LastNeedsGround)
        {
            if (!AutoMinerPlugin.FoundationEnabled || !FoundationWork.Available) return false;
            if (!FoundationWork.Estimate(player, planet, found.Data.pos, brush, out var cells, out var sand)) return false;
            found.NeedsGround = true;
            found.GroundCells = cells;
            found.GroundSand = sand;
            if (FoundationWork.Stock(player) < cells || player.sandCount < sand) return false;
        }
        site = found;
        return true;
    }

    // -------------------------------------------------------------- candidates
    private IEnumerable<bool> CoverCandidates(Cluster c, List<(Vector3 Pos, int Count)> list)
    {
        var probes = 0;
        var seen = new HashSet<(int, int, int)>();
        // Local density buckets: clusters in a full-planet pass can hold hundreds
        // of miners, and a candidate only needs to inspect its own cover cell and
        // the 26 neighbours.
        var buckets = new NearbyCells(cover);
        var near = new List<int>();
        for (var i = 0; i < c.Uncovered.Count; ++i) buckets.Add(c.Uncovered[i].S, i);
        foreach (var b in c.Uncovered)
        {
            var u = b.Pos.normalized;
            Basis(u, out var e1, out var e2);
            for (var ring = 0; ring < 4; ++ring)
            {
                var d = ring == 0 ? 0f : cover * (ring == 1 ? 0.45f : ring == 2 ? 0.8f : 0.97f);
                var n = ring == 0 ? 1 : 12;
                for (var k = 0; k < n; ++k)
                {
                    if ((++probes & 15) == 0) yield return true;
                    var angle = 2f * Mathf.PI * k / n;
                    var dir = (u + e1 * (d / rr * Mathf.Cos(angle)) + e2 * (d / rr * Mathf.Sin(angle))).normalized;
                    var pos = Surface(dir);
                    var key = Key(pos);
                    if (tried.Contains(key) || TooCloseToPlanned(pos) || !seen.Add(key)) continue;
                    var s = Scale(pos);
                    var count = 0;
                    buckets.Query(s, near);
                    foreach (var i in near)
                        if ((s - c.Uncovered[i].S).sqrMagnitude <= cover * cover) ++count;
                    if (count > 0) list.Add((pos, count));
                }
            }
        }
        // Stable and deterministic: most uncovered first, then nearer the cluster's
        // first building (which is usually an extreme that steers compact layouts).
        var anchor = c.Uncovered.Count > 0 ? c.Uncovered[0].S : Vector3.zero;
        list.Sort((x, y) =>
        {
            var byCount = y.Count.CompareTo(x.Count);
            if (byCount != 0) return byCount;
            return (Scale(x.Pos) - anchor).sqrMagnitude.CompareTo((Scale(y.Pos) - anchor).sqrMagnitude);
        });
    }

    private IEnumerable<bool> CoverCluster(Cluster cluster)
    {
        // A neighbouring cluster may already have selected a tower for these buildings.
        if (sites.Count > 0)
            for (var i = cluster.Uncovered.Count - 1; i >= 0; --i)
                if (nodes.CollectCoverage(cluster.Uncovered[i].S, cluster.CoverNodes)) cluster.Uncovered.RemoveAt(i);
        if (cluster.Uncovered.Count == 0) yield break;
        var guard = 0;
        var candidates = new List<(Vector3 Pos, int Count)>();
        while (cluster.Uncovered.Count > 0 && guard++ < 80)
        {
            candidates.Clear();
            foreach (var _ in CoverCandidates(cluster, candidates)) yield return true;
            var accepted = false;
            foreach (var candidate in candidates)
            {
                var key = Key(candidate.Pos);
                if (tried.Contains(key)) continue;
                tried.Add(key);
                if (!TryValidate(candidate.Pos, out var siteAdded))
                {
                    yield return true;
                    continue;
                }
                var index = AddNode(siteAdded, false);
                cluster.CoverNodes.Add(index);
                for (var i = cluster.Uncovered.Count - 1; i >= 0; --i)
                    if (nodes[index].Covers(cluster.Uncovered[i].S)) cluster.Uncovered.RemoveAt(i);
                accepted = true;
                yield return true;
                break;
            }
            if (!accepted) break;
        }
        yield break;
    }

    private IEnumerable<bool> ChainRoutine(int from, int to, ChainResult result)
    {
        var cur = from;
        for (var guard = 0; guard < 300; ++guard)
        {
            if (nodes.Find(cur) == nodes.Find(to)) { result.Success = true; yield break; }
            var directions = ChainDirections(cur, to);
            var advanced = false;
            foreach (var pos in directions)
            {
                var key = Key(pos);
                if (tried.Contains(key)) continue;
                tried.Add(key);
                if (!TryValidate(pos, out var siteAdded))
                {
                    yield return true;
                    continue;
                }
                cur = AddNode(siteAdded, true);
                advanced = true;
                yield return true;
                break;
            }
            if (!advanced) { result.Success = false; yield break; }
        }
        result.Success = false;
    }

    private List<Vector3> ChainDirections(int from, int to)
    {
        var result = new List<Vector3>();
        var u = nodes[from].Pos.normalized;
        var v = nodes[to].Pos.normalized;
        var angle = Vector3.Angle(u, v) * Mathf.Deg2Rad;
        if (angle < 0.0001f) return result;
        var axis = Vector3.Cross(u, v);
        if (axis.sqrMagnitude < 1e-8f)
        {
            Basis(u, out var e1, out _);
            axis = e1;
        }
        axis.Normalize();
        var maxAngle = 2f * Mathf.Asin(Mathf.Clamp(connect * 0.94f / (2f * rr), 0f, 1f));
        var baseAngle = Mathf.Min(angle, maxAngle);
        var seen = new HashSet<(int, int, int)>();
        foreach (var effort in new[] { 1f, 0.78f, 0.6f, 0.42f })
        {
            var turn = baseAngle * effort * Mathf.Rad2Deg;
            var baseDir = Quaternion.AngleAxis(turn, axis) * u;
            var devs = effort > 0.9f
                ? new[] { 0f, 12f, -12f, 24f, -24f, 36f, -36f, 50f, -50f, 64f, -64f, 80f, -80f }
                : new[] { 0f, 12f, -12f, 24f, -24f, 36f, -36f };
            foreach (var dev in devs)
            {
                var dir = Quaternion.AngleAxis(dev, u) * baseDir;
                var pos = Surface(dir);
                if (!seen.Add(Key(pos)) || TooCloseToPlanned(pos)) continue;
                if ((Scale(pos) - nodes[from].S).sqrMagnitude > connect * connect) continue;
                result.Add(pos);
            }
        }
        return result;
    }

    private List<int> RootsOf(Cluster cluster)
    {
        var roots = new List<int>();
        var seen = new HashSet<int>();
        foreach (var index in cluster.CoverNodes)
        {
            var r = nodes.Find(index);
            if (seen.Add(r)) roots.Add(r);
        }
        return roots;
    }

    private IEnumerable<bool> LinkCluster(Cluster cluster)
    {
        for (var guard = 0; guard < 300; ++guard)
        {
            var roots = RootsOf(cluster);
            if (roots.Count == 0) yield break;
            if (roots.Count == 1 && nodes.HasBuilt(roots[0])) yield break;
            var pair = new GridTopology.Pair();
            var search = roots.Count > 1 ? nodes.Closest(pair, failedLinks, cluster.CoverNodes) :
                nodes.Closest(pair, failedLinks, island: roots[0]);
            foreach (var _ in search) yield return true;
            if (pair.A < 0) yield break;
            var join = new ChainResult();
            foreach (var _ in ChainRoutine(pair.A, pair.B, join)) yield return true;
            if (!join.Success) failedLinks.Add(GridTopology.Key(pair.A, pair.B));
        }
        yield break;
    }

    private IEnumerable<bool> MergeAll()
    {
        for (var guard = 0; guard < 500; ++guard)
        {
            if (nodes.Components <= 1) yield break;
            var pair = new GridTopology.Pair();
            foreach (var _ in nodes.Closest(pair, failedLinks)) yield return true;
            if (pair.A < 0) yield break;
            var result = new ChainResult();
            foreach (var _ in ChainRoutine(pair.A, pair.B, result)) yield return true;
            if (result.Success) continue;
            failedLinks.Add(GridTopology.Key(pair.A, pair.B));
        }
        yield break;
    }

    // ---------------------------------------------------------------- commit
    internal static int SupplyDeficit(int planned, int onHand, bool free) => free ? 0 : Math.Max(0, planned - onHand);
    internal static int PowerAffordableCount(int planned, int onHand) => Math.Min(Math.Max(0, planned), Math.Max(0, onHand));

    // Multiplayer: every batch goes through Nebula's native request/replay path.
    // Only personal hand/inventory stock is used; no communal TopUp and no
    // white ghosts. Foundation runs through the original reform-tool state.
    private IEnumerable<bool> CommitRoutineMultiplayer()
    {
        var affordable = PowerAffordableCount(sites.Count, WorldOps.Stock(player, item.ID));
        shortfall = sites.Count - affordable;
        var batch = new List<VerifiedSite>();
        for (var i = 0; i < affordable; ++i)
        {
            if (!WorldSame) { Abort("world changed while building"); yield break; }
            if (!NebulaPlacement.MayStart()) { serverHalted = true; yield break; }
            processed = i + 1;
            var planned = sites[i];
            var fresh = survey.EvaluatePower(new SurveyPose(planned.Data), out var failure, true,
                AutoMinerPlugin.FoundationEnabled && FoundationWork.Available);
            if (fresh == null)
            {
                ++failedCommit;
                AutoMinerPlugin.Note($"grid node rejected at commit (multiplayer): index={i}, native={failure}, result={survey.LastRejection}");
                yield return true;
                continue;
            }
            if (survey.LastNeedsGround)
            {
                FoundationWork.ResetWarn();
                var laid = FoundationWork.TryLay(player, planet, fresh.Data.pos, brush, out var why);
                if (!laid)
                {
                    if (why is not ("sand" or "items"))
                        laid = FoundationWork.TryLay(player, planet, fresh.Data.pos, Mathf.Min(10, brush + 2), out why);
                    if (!laid)
                    {
                        ++failedCommit;
                        AutoMinerPlugin.Note($"grid foundation not laid (multiplayer): index={i}, reason={why}");
                        yield return true;
                        continue;
                    }
                }
                survey.RefreshScene();
                fresh = survey.EvaluatePower(new SurveyPose(planned.Data), out failure, true, false);
                if (fresh == null || survey.LastNeedsGround)
                {
                    ++failedCommit;
                    AutoMinerPlugin.Note($"grid node still rejected after foundation (multiplayer): index={i}, native={failure}");
                    yield return true;
                    continue;
                }
                ++foundationsLaid;
            }
            batch.Add(fresh);
            if (batch.Count >= NebulaPlacement.PowerBatchSize)
            {
                foreach (var _ in SubmitPowerBatch(batch)) yield return true;
                if (serverHalted) yield break;
                batch.Clear();
            }
            if (i + 1 < affordable) survey.RefreshScene();
            yield return true;
        }
        if (batch.Count > 0 && !serverHalted)
            foreach (var _ in SubmitPowerBatch(batch)) yield return true;
        AutoMinerPlugin.Note($"grid commit (multiplayer): planned={sites.Count}, affordable={affordable}, committed={committed}, funded={fundedCount}, white=0, failed={failedCommit}, shortfall={shortfall}, foundations={foundationsLaid}");
        yield break;
    }

    private IEnumerable<bool> SubmitPowerBatch(List<VerifiedSite> batch)
    {
        var expected = batch.Count;
        if (expected == 0) yield break;
        var request = NebulaPlacement.SubmitPower(player, factory, item, batch);
        if (request == null)
        {
            serverHalted = true;
            AutoMinerPlugin.Note($"grid power request refused before dispatch: count={expected}");
            yield break;
        }
        pendingSubmission = request;
        while (!request.Outcome.HasValue) yield return true;
        pendingSubmission = null;
        if (request.Outcome.Value != BatchResult.Placed)
        {
            serverHalted = true;
            AutoMinerPlugin.Note($"grid power request not confirmed: count={expected}, outcome={request.Outcome.Value}");
            yield break;
        }
        committed += expected;
        fundedCount += expected;
        AutoMinerPlugin.Note($"grid power batch confirmed: count={expected}, committed={committed}, stock={WorldOps.Stock(player, item.ID)}");
    }

    private IEnumerable<bool> CommitRoutine()
    {
        var freeArch = CheatEnablerCompat.ArchitectMode;
        var needed = SupplyDeficit(sites.Count, WorldOps.Stock(player, item.ID), freeArch);
        if (needed > 0) WorldOps.TopUp(player, factory, item.ID, needed);
        var funded = freeArch ? sites.Count : Math.Min(sites.Count, WorldOps.Stock(player, item.ID));
        var remainingFunded = funded;
        for (var i = 0; i < sites.Count; ++i)
        {
            if (!WorldSame) { Abort("world changed while building"); yield break; }
            processed = i + 1;
            var planned = sites[i];
            var fresh = survey.EvaluatePower(new SurveyPose(planned.Data), out var failure, true,
                AutoMinerPlugin.FoundationEnabled && FoundationWork.Available);
            if (fresh == null)
            {
                ++failedCommit;
                AutoMinerPlugin.Note($"grid node rejected at commit: index={i}, native={failure}, result={survey.LastRejection}");
                yield return true;
                continue;
            }
            // EvaluatePower reports provisional terrain via LastNeedsGround;
            // a new VerifiedSite has not yet had NeedsGround populated.
            if (survey.LastNeedsGround)
            {
                FoundationWork.ResetWarn();
                var laid = FoundationWork.TryLay(player, planet, fresh.Data.pos, brush, out var why);
                if (!laid)
                {
                    // Same retry ladder as the miner path for non-stock failures.
                    if (why is not ("sand" or "items"))
                        laid = FoundationWork.TryLay(player, planet, fresh.Data.pos, Mathf.Min(10, brush + 2), out why);
                    if (!laid)
                    {
                        ++failedCommit;
                        AutoMinerPlugin.Note($"grid foundation not laid: index={i}, reason={why}, estimatedCells={planned.GroundCells}, estimatedSand={planned.GroundSand}");
                        yield return true;
                        continue;
                    }
                }
                survey.RefreshScene();
                fresh = survey.EvaluatePower(new SurveyPose(planned.Data), out failure, true, false);
                if (fresh == null || survey.LastNeedsGround)
                {
                    ++failedCommit;
                    AutoMinerPlugin.Note($"grid node still rejected after foundation: index={i}, native={failure}");
                    yield return true;
                    continue;
                }
                ++foundationsLaid;
            }
            var data = fresh.Data;
            var id = 0;
            if (remainingFunded > 0 || freeArch)
            {
                var inc = 0;
                if (!freeArch && !WorldOps.TakeOne(player, item.ID, out inc))
                {
                    AutoMinerPlugin.Note($"grid node funding failed: index={i}, stock exhausted unexpectedly");
                    ++failedCommit;
                    yield return true;
                    continue;
                }
                data.itemRequired = 0;
                id = WorldOps.SpawnPrebuild(factory, data);
                if (id <= 0 || !WorldOps.MatchesPrebuild(factory, id, data))
                {
                    if (!freeArch) player.TryAddItemToPackage(item.ID, 1, inc, true);
                    ++failedCommit;
                    AutoMinerPlugin.Note($"grid node spawn not confirmed: index={i}, id={id}");
                    yield return true;
                    continue;
                }
                --remainingFunded;
                ++fundedCount;
                if (CheatEnablerCompat.InstantBuild || freeArch)
                {
                    try { factory.BuildFinally(player, id); }
                    catch (Exception ex) { AutoMinerPlugin.Note($"grid node instant finalize failed: {ex.Message}"); }
                    id = 0; // no prebuild left to refresh from
                }
            }
            else
            {
                data.itemRequired = 1;
                id = WorldOps.SpawnPrebuild(factory, data);
                if (id <= 0 || !WorldOps.MatchesPrebuild(factory, id, data, allowUnfunded: true))
                {
                    ++failedCommit;
                    AutoMinerPlugin.Note($"grid white ghost spawn not confirmed: index={i}, id={id}");
                    yield return true;
                    continue;
                }
                ++whiteCount;
            }
            ++committed;
            if (i + 1 < sites.Count) survey.RefreshScene();
            yield return true;
        }
        AutoMinerPlugin.Note($"grid commit: planned={sites.Count}, funded={fundedCount}, white={whiteCount}, failed={failedCommit}, foundations={foundationsLaid}");
        yield break;
    }

    private void Summarize()
    {
        var unlinked = 0;
        if (!full)
            foreach (var cluster in clusters)
            {
                var roots = RootsOf(cluster);
                if (roots.Count != 1 || !nodes.HasBuilt(roots[0])) ++unlinked;
            }
        var result = GridResult(full, sites.Count, committed, fundedCount, whiteCount, failedCommit, planMissing,
            nodes.Components, unlinked, pending.Count, pendingWhite);
        summaryZh = result.Chinese;
        summaryEn = result.English;
        if (shortfall > 0)
        {
            summaryZh += $"\n本人库存不足：另有 {shortfall} 个节点未施工，补足后重新运行。";
            summaryEn += $"\nNot enough personal stock: {shortfall} node(s) not started; restock and run again.";
        }
        AutoMinerPlugin.Note(summaryEn);
    }

    internal static PanelMessage GridResult(bool full, int planned, int queued, int funded, int white, int failed,
        int missing, int networks, int unlinked, int pending, int pendingWhite)
    {
        var zh = $"已排 {queued}/{planned} · 绿模 {funded} · 白模 {white} · 失败 {failed}";
        var en = $"Queued {queued}/{planned} · Funded {funded} · White {white} · Failed {failed}";
        if (failed > 0 || queued != planned)
            return new PanelMessage(zh + "\n部分节点未排下，无法确认覆盖和并网结果，请重新预估。",
                en + "\nIncomplete plan. Estimate again to check coverage and links.");
        zh += $" · 预计未覆盖 {missing} 台\n";
        en += $" · Est. uncovered {missing}\n";
        if (full)
        {
            zh += networks == 0 ? "没有可连接的节点" : networks == 1 ? "预计合为 1 张网" : $"预计仍有 {networks} 张网";
            en += networks == 0 ? "No nodes" : $"Estimated grids: {networks}";
        }
        else
        {
            zh += $"预计未接入现有电网 {unlinked} 簇";
            en += $"Est. unlinked deposits: {unlinked}";
        }
        if (pending > 0)
        {
            zh += $" · 计入原有待建 {pending} 个（白模 {pendingWhite}）";
            en += $" · Pending at scan: {pending} ({pendingWhite} white)";
        }
        return new PanelMessage(zh + "，以建成后为准。", en + ". Check after construction.");
    }

    public void Dispose()
    {
        routine?.Dispose();
        routine = null;
        survey?.Dispose();
        survey = null;
        if (!completed && !aborted)
        {
            aborted = true;
            AutoMinerPlugin.Note("grid work disposed before completion");
        }
    }
}
