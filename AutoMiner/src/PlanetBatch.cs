using System;
using System.Collections.Generic;
using AutoMiner.Planning;

namespace AutoMiner;

internal enum BatchResult { Placed, Existing, Blocked, NoStock, Interrupted }

internal sealed class BatchDeposit
{
    internal readonly int Group;
    internal readonly EVeinType Type;
    internal readonly List<int> Seeds = new();

    internal BatchDeposit(int group, EVeinType type) { Group = group; Type = type; }
}

internal sealed class BatchTargets
{
    internal readonly List<BatchDeposit> Deposits = new();
    internal readonly List<int> Wells = new();
    internal readonly List<VeinData> Solid = new();

    internal static bool HasSelection(HashSet<EVeinType> types, bool solid)
    {
        foreach (var type in types)
            if (type != EVeinType.None && (type != EVeinType.Oil) == solid) return true;
        return false;
    }

    // Null is unfiltered; an explicitly empty selection matches nothing.
    internal void Add(VeinData vein, HashSet<EVeinType> filter = null)
    {
        if (vein.id <= 0 || vein.type == EVeinType.None) return;
        if (filter != null && !filter.Contains(vein.type)) return;
        if (vein.type == EVeinType.Oil) { Wells.Add(vein.id); return; }
        Solid.Add(vein);
    }

    // Merge touching same-type vein groups so one large miner sees the whole
    // cluster instead of a single internal group index.
    internal void BuildClusters()
    {
        foreach (var _ in GroupInSlices()) { }
    }

    internal IEnumerable<bool> GroupInSlices()
    {
        Deposits.Clear();
        var parent = new int[Solid.Count];
        const float reach = 24f;
        var points = new UnityEngine.Vector3[Solid.Count];
        var cells = new NearbyCells(reach);
        var near = new List<int>();
        var comparisons = 0;
        for (var i = 0; i < Solid.Count; ++i)
        {
            parent[i] = i;
            var vein = Solid[i];
            var a = points[i] = vein.pos.normalized * 200f;
            cells.Query(a, near);
            foreach (var j in near)
            {
                if (++comparisons == 4096) { comparisons = 0; yield return true; }
                if (Solid[j].type == vein.type && (points[j] - a).sqrMagnitude <= reach * reach) Union(j, i);
            }
            cells.Add(a, i);
            if ((i & 255) == 255) yield return true;
        }
        // Emit in original scan order, independent of bucket and tree traversal.
        var byRoot = new Dictionary<int, BatchDeposit>();
        for (var i = 0; i < Solid.Count; ++i)
        {
            var root = Find(i);
            if (!byRoot.TryGetValue(root, out var deposit))
            {
                deposit = new BatchDeposit(-1, Solid[i].type);
                byRoot.Add(root, deposit);
                Deposits.Add(deposit);
            }
            deposit.Seeds.Add(Solid[i].id);
            if ((i & 1023) == 1023) yield return true;
        }

        int Find(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        void Union(int a, int b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb) parent[rb] = ra;
        }
    }
}

internal sealed class PlanetBatch : IDisposable
{
    private readonly Player player;
    private readonly object session = NebulaPlacement.Session;
    private readonly PlanetData planet;
    private readonly PlanetFactory factory;
    private readonly ItemProto item;
    private readonly bool large;
    private readonly PlacementRules rules;
    private readonly HashSet<EVeinType> filter = new();
    private readonly Func<bool> allowed;
    private readonly BatchTargets targets = new();
    private readonly int scanEnd;
    private int scan = 1, index, placed, existing, blocked, noStock, stalledFrames, gapClusters, gapNodes, paired, single, rebuilt;
    private IEnumerator<bool> grouping;
    private bool clustered;
    private OreWork ore;
    private bool stopped;

    internal PlanetData Planet => planet;
    internal PanelMessage Progress { get; private set; }
    private int Total => large ? targets.Deposits.Count : targets.Wells.Count;
    internal int Processed => index;
    internal int TargetCount => clustered ? Total : 0;
    internal bool ShouldCover => !stopped && clustered && index == Total && TouchedVeins.Count > 0;
    internal bool WaitingServer => ore?.Submission != null && !ore.Submission.Outcome.HasValue;
    // Vein ids of every deposit this batch added to or found already covered. The
    // plugin turns them into an automatic grid-coverage request after Finish.
    internal readonly HashSet<int> TouchedVeins = new();

    internal PlanetBatch(Player player, PlanetData planet, ItemProto item, bool large, bool replace,
        IReadOnlyCollection<EVeinType> types, Func<bool> allowed)
    {
        this.player = player;
        this.planet = planet;
        this.item = item;
        this.large = large;
        this.allowed = allowed;
        rules = PlacementRules.ForPlanet(replace, AutoMinerPlugin.ReuseLargeEnabled);
        if (types != null) foreach (var type in types) filter.Add(type);
        factory = planet.factory;
        scanEnd = Math.Min(factory.veinCursor, factory.veinPool.Length);
        Progress = new PanelMessage("正在读取当前星球的矿脉…", "Reading deposits on this planet…");
    }

    internal bool SameWorld() => GameMain.localPlanet == planet && planet.factory == factory &&
        GameMain.mainPlayer == player && player.factory == factory && session == NebulaPlacement.Session;

    private bool Current() => !stopped && allowed() && GameMain.localPlanet == planet &&
        planet.factory == factory && GameMain.mainPlayer == player && player.factory == factory;

    // Exactly one active sub-job; do not tie the lifetime to whether the menu is open.
    // All world reads and construction calls stay on the main thread.
    internal bool Tick()
    {
        if (!Current())
        {
            if (SameWorld() && ++stalledFrames < 300) return false;
            Stop();
            return true;
        }
        stalledFrames = 0;
        if (scan < scanEnd)
        {
            var until = Math.Min(scan + 512, scanEnd);
            for (; scan < until; ++scan)
            {
                if (WorldOps.TryVein(factory, scan, out var vein) && (vein.type != EVeinType.Oil) == large &&
                    WorldOps.Visible(planet, vein)) targets.Add(vein, filter);
            }
            if (scan < scanEnd) return false;
        }
        if (!clustered)
        {
            if (large)
            {
                grouping ??= targets.GroupInSlices().GetEnumerator();
                var start = System.Diagnostics.Stopwatch.GetTimestamp();
                while (grouping.MoveNext())
                    if (System.Diagnostics.Stopwatch.GetTimestamp() - start >= System.Diagnostics.Stopwatch.Frequency / 500) return false;
                grouping.Dispose();
                grouping = null;
            }
            clustered = true;
            UpdateProgress(false, false);
        }
        if (index >= Total)
        {
            UpdateProgress(true, false);
            return true;
        }

        if (large)
        {
            if (ore == null)
            {
                ore = OreWork.StartBatch(player, planet, item, targets.Deposits[index], targets.Solid, rules, Current, out var skipped);
                if (ore == null) return Record(skipped);
            }
            // Once submitted, wait for the exact server replay outcome before
            // counting this cluster or starting the next one. Do not re-tick
            // OreWork while the request is in flight.
            if (ore.Submission == null && !ore.Tick()) return false;
            if (ore.Submission != null && !ore.Submission.Outcome.HasValue) return false;
            var outcome = ore.FinalOutcome;
            if ((outcome == BatchResult.Placed || outcome == BatchResult.Existing) && ore.Uncovered.Count > 0)
            {
                ++gapClusters;
                gapNodes += ore.Uncovered.Count;
            }
            var machines = ore.ReuseMachines;
            var dismantled = ore.ReuseDismantled;
            ore.Dispose();
            ore = null;
            return Record(outcome, machines, dismantled);
        }
        return Record(BulkOil.Queue(player, planet, item, targets.Wells[index], rules, Current));
    }

    private bool Record(BatchResult outcome, int reuseMachines = 0, bool dismantled = false)
    {
        var nodes = targets.Deposits.Count > index ? targets.Deposits[index].Seeds.Count : 0;
        if (outcome == BatchResult.Placed || outcome == BatchResult.Existing)
        {
            if (large && index < targets.Deposits.Count)
                foreach (var seed in targets.Deposits[index].Seeds) TouchedVeins.Add(seed);
            else if (!large && index < targets.Wells.Count) TouchedVeins.Add(targets.Wells[index]);
        }
        AutoMinerPlugin.Note($"planet batch task {index + 1}/{Total}: {outcome}, nodes={nodes}, holes={targets.Wells.Count}");
        if (outcome == BatchResult.Interrupted) { Stop(); return true; }
        switch (outcome)
        {
            case BatchResult.Placed:
                ++placed;
                if (reuseMachines >= 2) ++paired;
                else if (reuseMachines == 1) ++single;
                if (dismantled) ++rebuilt;
                break;
            case BatchResult.Existing:
                ++existing;
                if (reuseMachines == 1) ++single;
                break;
            case BatchResult.Blocked:
                ++blocked;
                if (reuseMachines == 1) ++single; // Unchanged old miner, not a new single placement.
                break;
            case BatchResult.NoStock: ++noStock; break;
        }
        ++index;
        var done = index >= Total;
        UpdateProgress(done, false);
        return done;
    }

    private void UpdateProgress(bool complete, bool cancelled)
    {
        var total = Total;
        var state = cancelled ? new PanelMessage("已停止", "Stopped") : complete ? new PanelMessage("已完成", "Finished") :
            large ? new PanelMessage("正在铺设固体矿", "Queuing solid deposits") : new PanelMessage("正在铺设油井", "Queuing oil seeps");
        var gapZh = gapClusters > 0 ? $" · 未满覆盖 {gapClusters} 簇/{gapNodes} 点" : "";
        var gapEn = gapClusters > 0 ? $" · {gapClusters} cluster(s) short by {gapNodes} node(s)" : "";
        var reuseZh = paired + single > 0 ? $" · 成对 {paired} · 单台 {single}" : "";
        var reuseEn = paired + single > 0 ? $" · Paired {paired} · Single {single}" : "";
        var rebuiltZh = rebuilt > 0 ? $" · 重排 {rebuilt}" : "";
        var rebuiltEn = rebuilt > 0 ? $" · Repaired {rebuilt}" : "";
        Progress = new PanelMessage($"{state.Chinese} {index}/{total} · 已排 {placed} · 已有 {existing} · 受阻 {blocked} · 缺料 {noStock}{reuseZh}{rebuiltZh}{gapZh}",
            $"{state.English} {index}/{total} · Queued {placed} · Existing {existing} · Blocked {blocked} · No stock {noStock}{reuseEn}{rebuiltEn}{gapEn}");
    }

    internal void Stop()
    {
        if (stopped) return;
        stopped = true;
        UpdateProgress(false, true);
        Dispose();
    }

    public void Dispose()
    {
        grouping?.Dispose();
        grouping = null;
        ore?.Dispose();
        ore = null;
    }
}
