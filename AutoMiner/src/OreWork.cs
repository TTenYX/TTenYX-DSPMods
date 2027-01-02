using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using AutoMiner.Planning;
using UnityEngine;

namespace AutoMiner;

internal sealed partial class OreWork : IDisposable
{
    private readonly CancellationTokenSource cancel = new();
    private readonly Task<(Prospect[] Fast, SurfacePose[] Dense)> search;
    private SurfacePose[] denseProbes;
    private int[] fastPlan, firstDensePlan;
    private int denseNext;
    private bool densePhase, denseRefining;
    private const int DenseAnchors = 12;
    private Task<int[]> layoutSearch;
    private readonly bool reuse;
    private readonly VerifiedSite retainedFootprint;
    private List<WorldOps.ObjectStamp> reuseRemoval;
    private HashSet<int> reuseRemovalIds;
    private PlacementRules reuseRules;
    private SurfacePose[] smallProbes;
    private int[] smallBaseline;
    private int smallNext, beforeRefining;
    private readonly Player player;
    private readonly object session = NebulaPlacement.Session;
    private readonly bool safeMultiplayer;
    private readonly PlanetData planet;
    private readonly PlanetFactory factory;
    private readonly BuildTool_Click click;
    private readonly ItemProto item;
    private readonly PrefabDesc desc;
    private readonly bool large;
    private readonly PlacementRules rules;
    private readonly int minimumNodes;
    private readonly int group;
    private readonly EVeinType type;
    private readonly Dictionary<int, Vector3> initialNodes;
    private readonly HashSet<int> targets;
    private readonly int[] targetOrder;
    private readonly DepositUse previousUse;
    private readonly List<WorldOps.ObjectStamp> removal;
    private readonly HashSet<int> removals;
    private readonly Vector3 aim, viewForward;
    private readonly CursorSite cursor;
    private readonly Func<bool> batchCurrent, panelCurrent;
    private readonly BuriedVeins restoration;
    private bool cursorChecked;
    private VerifiedSite exactChoice;
    private int rangeSkipped, maxNativeNodes, maxTargetNodes, foundations, stalledFrames;
    private readonly Dictionary<string, int> rejections = new();
    private readonly List<VerifiedSite> choices = new();
    private readonly List<double> costs = new();
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private NativeSurvey survey;
    private Prospect[] proposals;
    private int next, nativeChecks, stopAfterFull = int.MaxValue;
    private EBuildCondition lastCondition;
    private bool droppedNote;

    private OreWork(Player player, PlanetData planet, BuildTool_Click click, ItemProto item, PrefabDesc desc,
        VeinData selected, Vector3 aim, List<VeinData> ore, Dictionary<int, Vector3> targetSnapshot,
        DepositUse previousUse, List<WorldOps.ObjectStamp> removal, PlacementRules rules,
        CursorSite cursor = null, Func<bool> batchCurrent = null, int groupOverride = int.MinValue, BuriedVeins restoration = null,
        Func<bool> panelCurrent = null, bool unverified = false)
    {
        this.player = player;
        this.planet = planet;
        this.click = click;
        this.item = item;
        this.desc = desc;
        this.aim = aim;
        this.previousUse = previousUse;
        this.removal = removal;
        this.cursor = cursor;

        this.batchCurrent = batchCurrent;
        this.panelCurrent = panelCurrent;
        this.restoration = restoration;
        factory = planet.factory;
        removals = WorldOps.ObjectIds(removal);
        large = item.ID == WorldOps.Large;
        this.rules = rules;
        safeMultiplayer = MultiplayerSafe(session != null, unverified, rules, batchCurrent != null);
        // Reuse protects existing small miners and uses the same isolated
        // large-miner replacement gate whether or not legacy rebuild is enabled.
        reuse = large && rules.ReuseLarge;
        if (reuse && previousUse.Large.Count == 1)
        {
            var old = previousUse.Large[0];
            retainedFootprint = Body(old);
            if (old.Removable && WorldOps.CanRetireIsolated(factory, old.Stamp) &&
                (batchCurrent != null || WorldOps.InReach(player, old.Stamp.Position)))
            {
                reuseRules = new PlacementRules(rules.SmallMinimum, rules.AllowOutsideRange,
                    replaceExistingMiners: true, allowDistantRemoval: batchCurrent != null, restoreBuried: rules.RestoreBuried);
                var roots = new List<WorldOps.ObjectStamp> { old.Stamp };
                var preview = WorldOps.PreviewRemoval(player, factory, roots, reuseRules.AllowDistantRemoval);
                if (WorldOps.SameRemoval(roots, preview))
                {
                    reuseRemoval = roots;
                    reuseRemovalIds = WorldOps.ObjectIds(roots);
                }
            }
        }
        minimumNodes = rules.MinimumFor(!large);
        group = groupOverride == int.MinValue ? selected.groupIndex : groupOverride;
        type = selected.type;
        initialNodes = targetSnapshot;
        targets = new HashSet<int>(targetSnapshot.Keys);
        targetOrder = new int[targets.Count];
        targets.CopyTo(targetOrder);
        Array.Sort(targetOrder);
        viewForward = (cursor?.Pose.Rotation ?? Maths.SphericalRotation(aim, click?.yaw ?? 0f)) * Vector3.forward;
        var north = selected.pos.normalized * 200f;
        var radius = 0f;
        foreach (var p in targetSnapshot.Values) radius = Mathf.Max(radius, (p.normalized * 200f - north).magnitude);
        var radiusSquared = (radius + 50f) * (radius + 50f);
        var samples = new List<OreSample>();
        foreach (var vein in ore)
        {
            var p = vein.pos.normalized * 200f;
            if ((p - north).sqrMagnitude <= radiusSquared)
                samples.Add(new OreSample(vein.id, (int)vein.type, VerifiedSite.ToNum(p), targets.Contains(vein.id)));
        }
        if (reuse)
        {
            BeginStrictSearch(samples.ToArray());
            return;
        }
        var hints = new SurfacePose[previousUse.Roots.Count];
        for (var i = 0; i < hints.Length; ++i)
        {
            var root = previousUse.Roots[i];
            hints[i] = new SurfacePose(VerifiedSite.ToNum(root.Position.normalized), VerifiedSite.ToNum(root.Rotation * Vector3.forward));
        }
        var detached = samples.ToArray();
        var searchAim = VerifiedSite.ToNum(aim);
        var heading = VerifiedSite.ToNum(viewForward);
        var token = cancel.Token;
        var resourceType = (int)type;
        var useLarge = large;
        var dense = !large && batchCurrent == null && rules.DenseSmallMiners;
        var detachedTargets = dense ? Array.ConvertAll(targetOrder, id => VerifiedSite.ToNum(targetSnapshot[id].normalized * 200f)) : null;
        var minimum = minimumNodes;
        search = Task.Run(() => (
            Prospecting.Generate(detached, resourceType, useLarge, searchAim, heading, hints, token),
            dense ? SmallDense.Generate(detachedTargets, heading, minimum, token) : Array.Empty<SurfacePose>()), token);
    }

    private static LocalBox[] LocalBoxes(ColliderData[] source, bool omitNonBuild)
    {
        var boxes = new List<LocalBox>();
        foreach (var mesh in source ?? Array.Empty<ColliderData>())
        {
            if (omitNonBuild && !mesh.isForBuild) continue;
            if (mesh.shape != EColliderShape.Box) continue;
            boxes.Add(new LocalBox(VerifiedSite.ToNum(mesh.pos), VerifiedSite.ToNum(mesh.ext),
                new System.Numerics.Quaternion(mesh.q.x, mesh.q.y, mesh.q.z, mesh.q.w)));
        }
        return boxes.ToArray();
    }

    internal static OreWork Start(Player player, PlanetData planet, BuildTool_Click click, ItemProto item, PrefabDesc desc,
        PlacementRules rules, CursorSite cursor, Vector3 aim, Func<bool> panelCurrent = null, bool unverified = false)
    {
        if (!CursorSite.HasPoint(aim)) return null;
        var picked = PickDeposit(player, planet, desc, cursor, ref aim, rules.RestoreBuried, out var ores, out var buried);
        return StartPicked(player, planet, click, item, desc, rules, cursor, aim, picked, ores, buried, panelCurrent, unverified);
    }

    internal static OreWork StartNearestDense(Player player, PlanetData planet, ItemProto item, PlacementRules rules, Func<bool> current,
        bool unverified = false)
    {
        var picked = ReadNearestDenseDeposit(planet, player.position, rules.RestoreBuried, out var ores, out var buried);
        if (picked.id == 0)
        {
            AutoMinerPlugin.Notify("本地星球没有可选的固体矿簇。", "There is no selectable solid deposit on this planet.");
            return null;
        }
        return StartPicked(player, planet, null, item, item.prefabDesc, rules, null, picked.pos, picked, ores, buried, current, unverified);
    }

    internal static VeinData ReadNearestDenseDeposit(PlanetData planet, Vector3 position, bool allowRestore,
        out List<VeinData> ores, out List<VeinData> buried)
    {
        ores = new List<VeinData>();
        buried = allowRestore ? new List<VeinData>() : null;
        var factory = planet.factory;
        var aim = position.normalized * planet.realRadius;
        var best = float.PositiveInfinity;
        VeinData picked = default;
        for (var id = 1; id < factory.veinCursor && id < factory.veinPool.Length; ++id)
        {
            if (!WorldOps.TryVein(factory, id, out var vein) || vein.type == EVeinType.Oil || vein.groupIndex <= 0) continue;
            if (WorldOps.Visible(planet, vein)) ores.Add(vein);
            else if (buried != null && BuriedVeins.IsBuried(vein.type, planet.realRadius, vein.pos.magnitude)) buried.Add(vein);
            else continue;
            var distance = (vein.pos.normalized * planet.realRadius - aim).sqrMagnitude;
            if (distance < best) (best, picked) = (distance, vein);
        }
        return picked;
    }

    private static OreWork StartPicked(Player player, PlanetData planet, BuildTool_Click click, ItemProto item, PrefabDesc desc,
        PlacementRules rules, CursorSite cursor, Vector3 aim, VeinData picked, List<VeinData> ores, List<VeinData> buried,
        Func<bool> panelCurrent, bool unverified = false)
    {
        var factory = planet.factory;
        if (picked.type == EVeinType.Oil)
        {
            AutoMinerPlugin.Notify("这里是原油井，请手持原油萃取站。", "This is an oil seep; hold an Oil Extractor.");
            return null;
        }
        if (picked.id <= 0 || picked.groupIndex <= 0)
        {
            AutoMinerPlugin.Notify("光标附近没有可选的固体矿点。", "No selectable solid ore near the cursor.");
            return null;
        }
        var restore = BuriedVeins.Capture(player, planet, picked, buried, rules.AllowOutsideRange);
        restore?.AddProjected(ores, ref picked);
        if (!WorldOps.Visible(planet, picked))
        {
            AutoMinerPlugin.Trace($"buried deposit unavailable: group={picked.groupIndex}, seed={picked.id}");
            AutoMinerPlugin.Notify("光标所指的掩埋矿脉无法恢复，请检查建筑、黑雾基地或建造范围。", "The buried deposit cannot be restored. Check buildings, Dark Fog bases, and build range.");
            return null;
        }
        var target = new Dictionary<int, Vector3>();
        var targetIds = new HashSet<int>();
        var cluster = item.ID == WorldOps.Large;
        if (cluster) AddCluster(ores, picked.id, target, targetIds);
        else
            foreach (var ore in ores)
            {
                if (ore.groupIndex != picked.groupIndex || ore.type != picked.type) continue;
                target.Add(ore.id, ore.pos);
                targetIds.Add(ore.id);
            }
        var minimum = rules.MinimumFor(item.ID == WorldOps.Small);
        if (target.Count < minimum)
        {
            AutoMinerPlugin.Notify($"本群不足 {minimum} 个可采矿点，不铺设小矿机。", $"The deposit has fewer than {minimum} available nodes. No Mining Machine was placed.");
            return null;
        }
        var reuseMode = cluster && rules.ReuseLarge;
        var use = DepositUse.Capture(factory, targetIds, rules.ReplaceExistingMiners && !reuseMode);
        if (use.Pending || use.Shared)
        {
            Report(use.Pending ? Problem.Pending : Problem.SharedDeposit);
            return null;
        }
        if (reuseMode && use.Large.Count >= 2)
        {
            AutoMinerPlugin.Notify("这个矿簇已经有两台大矿机了。", "This deposit already has two advanced miners.");
            return null;
        }
        var dismantle = WorldOps.PreviewRemoval(player, factory, use.Roots);
        if (dismantle == null)
        {
            Report(Problem.Connections);
            return null;
        }
        return new OreWork(player, planet, click, item, desc, picked, aim, ores, target, use, dismantle, rules,
            cursor, null, cluster ? -1 : picked.groupIndex, restore, panelCurrent, unverified);
    }

    internal bool PointsToAnotherDeposit(CursorSite cursor, Vector3 aim)
    {
        var picked = PickDeposit(player, planet, desc, cursor, ref aim, rules.RestoreBuried, out _, out _);
        return IsAnotherDeposit(large, type, group, targets, picked);
    }

    internal static bool IsAnotherDeposit(bool large, EVeinType ore, int group, HashSet<int> targets, VeinData picked)
    {
        if (picked.id <= 0 || picked.type == EVeinType.None) return false;
        if (picked.type == EVeinType.Oil) return true;
        if (picked.groupIndex <= 0) return false;
        return picked.type != ore || (large ? !targets.Contains(picked.id) : picked.groupIndex != group);
    }

    // Both starting and repeating a request use the same cursor priority.
    // Picking is read-only: duplicate hotkeys must not stage restoration or launch another job.
    private static VeinData PickDeposit(Player player, PlanetData planet, PrefabDesc desc, CursorSite cursor,
        ref Vector3 aim, bool allowRestore, out List<VeinData> ores, out List<VeinData> buried)
    {
        var factory = planet.factory;
        var ray = player.controller.cmd.raycast;
        ores = new List<VeinData>();
        buried = allowRestore ? new List<VeinData>() : null;
        if (!CursorSite.HasPoint(aim)) return default;
        VeinData picked = default;
        var lockNode = WorldOps.TryVein(factory, ray?.castVein.id ?? 0, out var pointed) && WorldOps.Visible(planet, pointed);
        if (lockNode && pointed.type == EVeinType.Oil) return pointed;
        var fromMiner = new HashSet<int>();
        if (ray != null && !lockNode)
        {
            var pointingAt = ray.castEntity.id > 0 ? ray.castEntity.id : -ray.castPrebuild.id;
            WorldOps.ReadSolidMinerVeins(factory, pointingAt, fromMiner);
        }
        if (lockNode) { picked = pointed; aim = pointed.pos; }
        else if (fromMiner.Count == 0 && cursor != null && WorldOps.TryVein(factory, cursor.PreferredNode(factory, planet, aim), out var shown))
        {
            picked = shown;
            lockNode = true;
        }
        var nearest = fromMiner.Count == 0 ? 12f * 12f : float.PositiveInfinity;
        var surfaceAim = aim.normalized * planet.realRadius;
        for (var id = 1; id < factory.veinCursor && id < factory.veinPool.Length; ++id)
        {
            if (!WorldOps.TryVein(factory, id, out var ore) || ore.type == EVeinType.Oil || ore.groupIndex <= 0) continue;
            if (!WorldOps.Visible(planet, ore))
            {
                if (buried != null && BuriedVeins.IsBuried(ore.type, planet.realRadius, ore.pos.magnitude)) buried.Add(ore);
                continue;
            }
            ores.Add(ore);
            if (lockNode || (fromMiner.Count != 0 && !fromMiner.Contains(id))) continue;
            var d = (ore.pos.normalized * planet.realRadius - surfaceAim).sqrMagnitude;
            if (d < nearest) { nearest = d; picked = ore; }
        }
        if (!lockNode && fromMiner.Count == 0 && cursor != null &&
            WorldOps.TryVein(factory, cursor.PreferredGeometricNode(ores, desc, aim, planet.realRadius), out var covered)) picked = covered;
        if (picked.id == 0 && buried != null)
        {
            var closest = 6f * 6f;
            foreach (var ore in buried)
            {
                var distance = (ore.pos.normalized * planet.realRadius - surfaceAim).sqrMagnitude;
                if (distance < closest) (closest, picked) = (distance, ore);
            }
        }
        return picked;
    }

    // One large miner should try the whole vein cluster, not one internal group.
    private static void AddCluster(List<VeinData> ores, int seed, Dictionary<int, Vector3> target, HashSet<int> ids)
    {
        const float reach = 24f;
        var byId = new Dictionary<int, VeinData>();
        foreach (var ore in ores) byId[ore.id] = ore;
        if (!byId.TryGetValue(seed, out var first)) return;
        var queue = new Queue<int>();
        ids.Add(seed);
        target[seed] = first.pos;
        queue.Enqueue(seed);
        while (queue.Count > 0)
        {
            var current = byId[queue.Dequeue()].pos.normalized * 200f;
            foreach (var ore in ores)
            {
                if (ids.Contains(ore.id) || ore.type != first.type) continue;
                if ((ore.pos.normalized * 200f - current).sqrMagnitude > reach * reach) continue;
                ids.Add(ore.id);
                target[ore.id] = ore.pos;
                queue.Enqueue(ore.id);
            }
        }
    }

    private enum Problem { Pending, SharedDeposit, Connections, Materials, Changed, Coverage }

    private static void Report(Problem problem)
    {
        switch (problem)
        {
            case Problem.Pending:
                AutoMinerPlugin.Notify("这片矿已有待建矿机，请先建完或取消。", "A mining machine is already pending here. Build or cancel it first."); break;
            case Problem.SharedDeposit:
                AutoMinerPlugin.Notify("旧矿机同时开采其他矿群，已保留原设施。", "An existing miner also serves another deposit. Nothing was removed."); break;
            case Problem.Connections:
                AutoMinerPlugin.Notify("有矿机正在执行物流任务，或拆除涉及其他设施或超出范围。已保留原设施。",
                    "Existing logistics, connected facilities, or dismantle range prevent replacement. Nothing was removed."); break;
            case Problem.Materials:
                AutoMinerPlugin.Notify("没有足够的采矿机，已保留原设施。", "Not enough mining machines. Nothing was removed."); break;
            case Problem.Changed:
                AutoMinerPlugin.Notify("矿脉或连接已变化，请重试。", "The deposit or its connections changed. Try again."); break;
            case Problem.Coverage:
                AutoMinerPlugin.Notify("没有找到能保留原有矿点覆盖的合法方案。小矿机换小矿机时，累计点次也不能降低。已保留原设施。",
                    "No valid replacement preserves the existing nodes and, for small-to-small replacement, the existing total bindings. Nothing was removed."); break;
        }
    }

    internal static OreWork StartBatch(Player player, PlanetData planet, ItemProto item, BatchDeposit deposit,
        List<VeinData> ores, PlacementRules rules, Func<bool> current, out BatchResult result)
    {
        result = BatchResult.Blocked;
        if (!current()) { result = BatchResult.Interrupted; return null; }
        AutoMinerPlugin.Note($"batch task start: group={deposit.Group}, type={deposit.Type}, seeds={deposit.Seeds.Count}, replace={rules.ReplaceExistingMiners}");
        var factory = planet.factory;
        var target = new Dictionary<int, Vector3>();
        var targets = new HashSet<int>();
        var selected = default(VeinData);
        foreach (var id in deposit.Seeds)
        {
            if (!WorldOps.TryVein(factory, id, out var ore) || !WorldOps.Visible(planet, ore) ||
                ore.type != deposit.Type) continue;
            target.Add(ore.id, ore.pos);
            targets.Add(ore.id);
            if (selected.id == 0) selected = ore;
        }
        if (selected.id == 0)
        {
            AutoMinerPlugin.Note($"batch task blocked: group={deposit.Group}, type={deposit.Type}, seeds={deposit.Seeds.Count}, reason=no live nodes");
            return null;
        }
        var reuseMode = rules.ReuseLarge && item.ID == WorldOps.Large;
        var use = DepositUse.Capture(factory, targets, rules.ReplaceExistingMiners && !reuseMode);
        if (use.Pending || (reuseMode
                ? use.Large.Count >= 2
                : !rules.ReplaceExistingMiners && use.Retained.IsSupersetOf(targets)))
        {
            // Fill mode keeps what is already bound and only skips a cluster
            // that is already served; a partial cluster is still worth a second
            // machine when the native check allows one. Reuse treats two
            // advanced miners, built or pending, as served.
            result = BatchResult.Existing;
            return null;
        }
        if (use.Shared) return null;
        var dismantle = WorldOps.PreviewRemoval(player, factory, use.Roots, rules.AllowDistantRemoval);
        if (dismantle == null)
        {
            AutoMinerPlugin.Note($"batch task blocked: group={deposit.Group}, type={deposit.Type}, nodes={targets.Count}, roots={use.Roots.Count}, reason=dismantle");
            return null;
        }
        return new OreWork(player, planet, null, item, item.prefabDesc, selected, selected.pos, ores, target,
            use, dismantle, rules, null, current, -1);
    }

    internal BatchResult BatchOutcome { get; private set; } = BatchResult.Blocked;
    internal NebulaPlacement.Request Submission { get; private set; }
    internal BatchResult FinalOutcome => Submission?.Outcome ?? BatchOutcome;
    internal static bool MultiplayerSafe(bool active, bool unverified, PlacementRules rules, bool batch) =>
        active && !unverified && !rules.ReplaceExistingMiners && !rules.ReuseLarge && !rules.RestoreBuried &&
        (batch || !rules.AllowOutsideRange);
    internal HashSet<int> TargetVeinIds => targets;
    internal bool IsLarge => large;
    internal int QueueItemId => item.ID;
    internal string QueueLabel(bool chinese) =>
        PanelText.Mineral(type, chinese) + " · " + (large ? (chinese ? "大矿机" : "Advanced miner") : (chinese ? "小矿机" : "Mining machine"));
    internal List<int> Uncovered { get; } = new();
    internal int CoveredNodes { get; private set; }
    internal int TargetNodes { get; private set; }
    internal int ReuseMachines { get; private set; }
    internal int ReuseShared { get; private set; }
    internal bool ReuseDismantled { get; private set; }
    internal int CoverageGap => Math.Max(0, TargetNodes - CoveredNodes);

    private bool WorldSame => GameMain.localPlanet == planet && planet.factory == factory && planet.factoryLoaded &&
        GameMain.mainPlayer == player && player.factory == factory;

    internal bool Current => session == NebulaPlacement.Session && GameMain.isRunning && GameMain.localPlanet == planet && planet.factory == factory &&
        planet.factoryLoaded && player == GameMain.mainPlayer && (batchCurrent != null ? batchCurrent() : panelCurrent != null ? panelCurrent() :
            (player.inhandItemId == 0 || player.inhandItemId == item.ID) && player.controller.cmd.stage == 0 && player.controller.actionBuild.activeTool == click &&
            (click != null || UIGame.viewMode == EViewMode.Globe) && player.controller.actionBuild.blueprintMode == EBlueprintMode.None &&
            rules.ReplaceExistingMiners == AutoMinerPlugin.ReplacementEnabled && (!large || rules.ReuseLarge == AutoMinerPlugin.ReuseLargeEnabled));

    internal bool Tick()
    {
        if (restoration == null || restoration.Published || !Current) return TickCore();
        if (search is { IsCompleted: false } || layoutSearch is { IsCompleted: false } ||
            strictBuild is { IsCompleted: false } || strictBatch is { IsCompleted: false }) return false;
        if (!restoration.Stage())
        {
            AutoMinerPlugin.Trace($"buried deposit changed before validation: group={group}");
            Report(Problem.Changed);
            return true;
        }
        try { return TickCore(); }
        finally { restoration.EndFrame(); }
    }

    private bool TickCore()
    {
        if (!Current)
        {
            // A batch must ride out a UI flicker (paused frame, dialog, planet
            // detail refresh). Only a lost world context may drop the task.
            if (batchCurrent == null && !droppedNote)
            {
                droppedNote = true;
                AutoMinerPlugin.Note($"single job dropped: group={group}, targets={targets.Count}, planet={planet.id}, hand={player.inhandItemId}/{item.ID}, stage={player.controller.cmd.stage}, replace={rules.ReplaceExistingMiners}/{AutoMinerPlugin.ReplacementEnabled}, reuse={rules.ReuseLarge}/{AutoMinerPlugin.ReuseLargeEnabled}");
            }
            if (batchCurrent != null && WorldSame && ++stalledFrames < 300) return false;
            if (batchCurrent != null)
                AutoMinerPlugin.Note($"batch task dropped: group={group}, type={type}, targets={targets.Count}, planet={planet.id}, loaded={planet.factoryLoaded}, player={GameMain.mainPlayer == player}, local={GameMain.localPlanet?.id ?? 0}");
            return true;
        }
        stalledFrames = 0;
        if (reuse) return TickStrictSearch();
        if (layoutSearch != null)
        {
            if (!layoutSearch.IsCompleted) return false;
            var plan = layoutSearch.GetAwaiter().GetResult();
            layoutSearch = null;
            if (!large && !densePhase && smallProbes == null && BeginSmallRefinement(plan)) return false;
            if (!densePhase && denseProbes.Length > 0) return BeginDensePhase(plan);
            if (densePhase && !denseRefining && plan.Length > 0 && BeginSmallRefinement(plan, dense: true))
            {
                firstDensePlan = plan;
                denseRefining = true;
                return false;
            }
            LogLayout(plan);
            Commit(plan);
            return true;
        }
        if (proposals == null)
        {
            if (!search.IsCompleted) return false;
            (proposals, denseProbes) = search.GetAwaiter().GetResult();
            if (!CursorSite.HasCandidate(proposals.Length + denseProbes.Length, cursor)) { NoPlacement(); return true; }
            var localRadius = planet.realRadius + 0.2f;
            var bounds = new Bounds(cursor != null ? cursor.Pose.Position :
                VerifiedSite.ToUnity(proposals.Length > 0 ? proposals[0].Pose.Up : denseProbes[0].Up) * localRadius, Vector3.zero);
            foreach (var proposal in proposals) bounds.Encapsulate(VerifiedSite.ToUnity(proposal.Pose.Up) * localRadius);
            foreach (var pose in denseProbes) bounds.Encapsulate(VerifiedSite.ToUnity(pose.Up) * localRadius);
            if (!large) bounds.Expand(2f * SmallPlacement.MaxOffset);
            survey = new NativeSurvey(player, planet, item, desc, click, bounds);
        }
        if (!cursorChecked && cursor != null)
        {
            cursorChecked = true;
            var exact = Validate(cursor.Pose, removals, cursor.Pivot, AutoMinerPlugin.FoundationEnabled);
            AutoMinerPlugin.Trace($"cursor survey: group={group}, preview={cursor.NativeNodes.Length}, raw={survey.LastNativeNodes}, inGroup={survey.LastTargetNodes}, radius={survey.LastSearchRadius:F2}, native={lastCondition}, result={survey.LastRejection}");
            if (exact != null)
            {
                exactChoice = exact;
                Accept(exact, cursor.Pose.Rotation);
            }
        }
        const int maxProbesPerTick = 12;
        const double maxProbeMilliseconds = 3.5;
        var frame = Stopwatch.StartNew();
        var attempted = 0;
        while (next < proposals.Length && next < stopAfterFull && attempted < maxProbesPerTick &&
            frame.Elapsed.TotalMilliseconds < maxProbeMilliseconds)
        {
            var probe = proposals[next++];
            ++attempted;
            var found = ProbeSurface(probe.Pose, AutoMinerPlugin.FoundationEnabled);
            if (found == null) continue;
            // Full coverage is only an upper bound for a single large miner.
            // Ordinary miners can still add bindings even with the whole group covered.
            if (large && found.OreIds.Length == targets.Count && stopAfterFull == int.MaxValue)
                stopAfterFull = Math.Min(proposals.Length, next + 24);
            if (next >= stopAfterFull) break;
        }
        if (next < proposals.Length && next < stopAfterFull) return false;
        if (densePhase)
        {
            while (denseNext < denseProbes.Length && attempted < maxProbesPerTick && frame.Elapsed.TotalMilliseconds < maxProbeMilliseconds)
            {
                ++attempted;
                ProbeSurface(denseProbes[denseNext++], allowGround: false);
            }
            if (denseNext < denseProbes.Length) return false;
        }
        if (smallProbes != null)
        {
            while (smallNext < smallProbes.Length && attempted < maxProbesPerTick && frame.Elapsed.TotalMilliseconds < maxProbeMilliseconds)
            {
                var probe = smallProbes[smallNext++];
                ++attempted;
                ProbeSurface(probe, allowGround: false);
            }
            if (smallNext < smallProbes.Length) return false;
            AutoMinerPlugin.Trace($"small miner refinement: group={group}, probes={smallNext}, added={choices.Count - beforeRefining}");
            if (choices.Count == beforeRefining)
            {
                if (!densePhase && denseProbes.Length > 0) return BeginDensePhase(smallBaseline);
                LogLayout(smallBaseline);
                Commit(smallBaseline);
                return true;
            }
        }
        if (choices.Count == 0)
        {
            if (!densePhase && denseProbes.Length > 0) return BeginDensePhase(Array.Empty<int>());
            NoPlacement();
            return true;
        }
        if (large) PolishBest();
        if (!SnapshotStillCurrent()) { if (batchCurrent == null) Report(Problem.Changed); return true; }
        SearchLayout(smallBaseline ?? fastPlan, densePhase);
        return false;
    }

    private bool BeginDensePhase(int[] incumbent)
    {
        fastPlan = incumbent;
        densePhase = true;
        smallProbes = null;
        smallBaseline = null;
        AutoMinerPlugin.Trace($"dense small miner search: group={group}, baseline={incumbent.Length}/{Bindings(incumbent)}, extra={denseProbes.Length}");
        return false;
    }

    private void LogLayout(int[] plan)
    {
        if (densePhase)
            AutoMinerPlugin.Note($"dense small miner layout: group={group}, extra={denseNext}, candidates={choices.Count}, baseline={fastPlan.Length}/{Bindings(fastPlan)}, coarseDense={firstDensePlan?.Length ?? 0}, selected={plan.Length}/{Bindings(plan)}, elapsed={elapsed.ElapsedMilliseconds}ms");
        else if (smallBaseline != null)
            AutoMinerPlugin.Trace($"small miner layout: group={group}, coarse={smallBaseline.Length}/{Bindings(smallBaseline)}, refined={plan.Length}/{Bindings(plan)} (planned machines/bindings)");
    }

    private VerifiedSite ProbeSurface(SurfacePose probe, bool allowGround)
    {
        var pos = GroundPoint(VerifiedSite.ToUnity(probe.Up));
        var pose = new SurveyPose(pos, Quaternion.LookRotation(VerifiedSite.ToUnity(probe.Forward), pos.normalized));
        if (!WorldOps.CanQueue(player, pose.Position, rules.AllowOutsideRange)) { ++rangeSkipped; return null; }
        var found = Validate(pose, removals, default, allowGround);
        if (found != null) Accept(found, pose.Rotation);
        return found;
    }

    private int Bindings(int[] plan)
    {
        var count = 0;
        foreach (var i in plan) count += choices[i].OreIds.Length;
        return count;
    }

    private void SearchLayout(int[] incumbent, bool dense = false)
    {
        // A cluster may physically exceed one large miner; allow a second one
        // in a batch, but never in a single click.
        var slots = large ? (batchCurrent != null ? 2 : 1) : PlacementRules.SmallLayoutSlots(targets.Count, dense);
        // Each footprint is immutable; Intersects reads only the captured numeric
        // boxes. No Unity or live factory state is touched by the worker.
        var sites = choices.ToArray();
        var costsAtCapture = costs.ToArray();
        var ore = batchCurrent != null && !rules.ReplaceExistingMiners
            ? Array.ConvertAll(sites, site => Array.FindAll(site.OreIds, id => !previousUse.Retained.Contains(id)))
            : Array.ConvertAll(sites, site => site.OreIds);
        var required = new int[previousUse.Required.Count];
        previousUse.Required.CopyTo(required);
        var retained = new int[previousUse.Retained.Count];
        previousUse.Retained.CopyTo(retained);
        var orderedTargets = targetOrder;
        var threshold = minimumNodes;
        var explore = !large;
        var token = cancel.Token;
        layoutSearch = Task.Run(() => Layout.Select(ore, orderedTargets, required, slots, threshold,
            (a, b) => sites[a].Intersects(sites[b]), i => costsAtCapture[i], token, retained, explore, incumbent, highDensity: dense), token);
    }

    private bool BeginSmallRefinement(int[] plan, bool dense = false)
    {
        var limit = dense ? DenseAnchors : SmallPlacement.MaxAnchors;
        var anchors = new List<(SurfacePose Pose, float Radius)>(limit);
        foreach (var index in plan)
        {
            AddAnchor(choices[index]);
            if (anchors.Count == limit) break;
        }
        // A replacement may have valid individual sites but no coarse layout that
        // satisfies mandatory nodes. Or the winning draft may all need foundation.
        if (anchors.Count == 0)
        {
            var ranked = new List<int>(choices.Count);
            for (var i = 0; i < choices.Count; ++i)
                if (!choices[i].NeedsGround) ranked.Add(i);
            ranked.Sort((a, b) =>
            {
                var order = choices[b].OreIds.Length.CompareTo(choices[a].OreIds.Length);
                if (order != 0) return order;
                order = costs[a].CompareTo(costs[b]);
                return order != 0 ? order : a.CompareTo(b);
            });
            foreach (var index in ranked)
            {
                AddAnchor(choices[index]);
                if (anchors.Count == limit) break;
            }
        }
        if (anchors.Count == 0) return false;

        // Choose just one body box for the seed spacing, not an enclosing box
        // spanning the protrusions. Native validation and layout use all shapes.
        var width = 0f;
        var biggest = 0f;
        foreach (var box in desc.buildColliders)
        {
            var size = box.ext.x * box.ext.y * box.ext.z;
            if (!(size > biggest)) continue;
            biggest = size;
            width = SmallPlacement.BodyWidth(VerifiedSite.ToNum(box.ext), new System.Numerics.Quaternion(box.q.x, box.q.y, box.q.z, box.q.w));
        }
        var probes = new List<SurfacePose>(anchors.Count * (dense ? SmallDense.RefineLimit : SmallPlacement.ProbesPerAnchor));
        foreach (var anchor in anchors)
            probes.AddRange(dense ? SmallDense.Refine(anchor.Pose, anchor.Radius, width) : SmallPlacement.Expand(anchor.Pose, anchor.Radius, width));
        smallNext = 0;
        smallBaseline = plan;
        beforeRefining = choices.Count;
        smallProbes = probes.ToArray();
        return true;

        void AddAnchor(VerifiedSite site)
        {
            if (site.NeedsGround) return;
            var radius = site.Data.pos.magnitude;
            var up = site.Data.pos.normalized;
            var forward = Vector3.ProjectOnPlane(site.Data.rot * Vector3.forward, up).normalized;
            if (!(radius > 0f) || forward.sqrMagnitude < 0.5f) return;
            var pose = new SurfacePose(VerifiedSite.ToNum(up), VerifiedSite.ToNum(forward));
            foreach (var other in anchors)
                if (System.Numerics.Vector3.DistanceSquared(pose.Up, other.Pose.Up) * radius * radius < 0.64f &&
                    System.Numerics.Vector3.Dot(pose.Forward, other.Pose.Forward) > 0.97f) return;
            anchors.Add((pose, radius));
        }
    }

    // The proposal search scores an approximate footprint; the native binder is
    // the only truth. Once the best candidate is known, walk a small metric and
    // angular neighbourhood through the real validator and keep any pose that
    // binds more nodes, so a 23/24 cluster can still reach 24/24.
    private void PolishBest()
    {
        var best = 0;
        for (var i = 1; i < choices.Count; ++i)
            if (choices[i].OreIds.Length > choices[best].OreIds.Length) best = i;
        var start = choices[best];
        if (start.NeedsGround || targets.Count - start.OreIds.Length is <= 0 or > 3) return;
        var up = start.Data.pos.normalized;
        var forward = Vector3.ProjectOnPlane(start.Data.rot * Vector3.forward, up).normalized;
        if (forward.sqrMagnitude < 0.5f) forward = Vector3.ProjectOnPlane(start.Data.rot * Vector3.up, up).normalized;
        var right = Vector3.Cross(up, forward);
        var before = start.OreIds.Length;
        var improved = start;
        for (var a = -1; a <= 1; ++a)
        for (var b = -1; b <= 1; ++b)
        {
            if (a == 0 && b == 0) continue;
            var offset = forward * (a * 1f) + right * (b * 1f);
            var position = GroundPoint((start.Data.pos + offset).normalized);
            for (var yaw = -1; yaw <= 1; ++yaw)
            {
                var rotation = start.Data.rot * Quaternion.AngleAxis(yaw * 7.5f, up);
                var site = Validate(new SurveyPose(position, rotation), removals);
                if (site != null && site.OreIds.Length > improved.OreIds.Length) improved = site;
            }
        }
        if (improved.OreIds.Length == before) return;
        AutoMinerPlugin.Note($"miner polish: group={group}/{type}, before={before}, after={improved.OreIds.Length}, target={targets.Count}");
        choices[best] = improved;
        costs[best] = (improved.Data.pos - aim).sqrMagnitude;
        if (ReferenceEquals(start, exactChoice)) exactChoice = improved;
    }

    private void NoPlacement()
    {
        var counts = new List<string>();
        foreach (var pair in rejections) counts.Add($"{pair.Key}:{pair.Value}");
        var summary = $"no site: planet={planet.id}, group={group}/{type}, target={targets.Count}, nativePreview={cursor?.NativeNodes.Length ?? 0}, generated={proposals?.Length ?? 0}, probes={nativeChecks}, outsideSkipped={rangeSkipped}, remote={rules.AllowOutsideRange && NativeReach.Available}, aimDistance={(aim - player.position).magnitude:F1}, lastSearchRadius={survey?.LastSearchRadius ?? 0f:F2}, maxNative={maxNativeNodes}, maxGroup={maxTargetNodes}, rejected=[{string.Join(", ", counts)}]";
        AutoMinerPlugin.Note(batchCurrent != null ? "batch " + summary : summary);
        if (batchCurrent != null)
        {
            if (rejections.Count == 1 && rejections.ContainsKey(nameof(EBuildCondition.NeedGround)) &&
                FoundationWork.Shortfall(player, out var lackZh, out var lackEn) && FoundationWork.TakeWarn())
                AutoMinerPlugin.Notify(lackZh, lackEn);
            return;
        }
        rejections.TryGetValue(nameof(NativeSurvey.Rejection.Range), out var rangeRejected);
        if (!rules.AllowOutsideRange && rangeSkipped + rangeRejected > 0 && rangeRejected == nativeChecks)
            AutoMinerPlugin.Notify("候选位置超出机甲建造范围，且单点远距铺设已关闭。", "The candidates are outside mecha build range, and remote single-site placement is disabled.");
        else if (previousUse.Roots.Count > 0) Report(Problem.Coverage);
        else if (rangeSkipped == 0 && rejections.Count == 1 && rejections.ContainsKey(nameof(EBuildCondition.NeedGround)))
            AutoMinerPlugin.Notify("候选位置缺少地基支撑，未铺设矿机。", "The candidate sites need ground support. No miner was queued.");
        else if (!large) AutoMinerPlugin.Notify($"没有找到至少覆盖 {minimumNodes} 个本群矿点的合法小矿机位置。",
            $"No legal Mining Machine site covers at least {minimumNodes} nodes of this deposit.");
        else AutoMinerPlugin.Notify("没有找到符合原版条件的大型采矿机位置，请检查地形或遮挡。",
            "No legal Advanced Mining Machine site found. Check the terrain or obstructions.");
    }

    // Search poses carry a direction only. Trade the sea-level radius for the
    // real surface hit (terrain, platform or water) or every hill pose fails.
    private Vector3 GroundPoint(Vector3 up)
    {
        var start = up * (planet.realRadius + 80f);
        return Physics.Raycast(start, -up, out var hit, 160f, 8720, QueryTriggerInteraction.Collide) && hit.distance > 0f
            ? hit.point
            : up * (planet.realRadius + 0.2f);
    }

    private void Blocked(string why) =>
        AutoMinerPlugin.Note($"batch task blocked: group={group}, type={type}, targets={targets.Count}, native={lastCondition}, reason={why}");

    private bool LayFoundation(Vector3 position, out string reason)
    {
        reason = "disabled";
        if (!AutoMinerPlugin.FoundationEnabled) return false;
        var size = FoundationWork.BrushFor(desc);
        if (FoundationWork.TryLay(player, planet, position, size, out reason))
        {
            survey?.RefreshScene();
            return true;
        }
        // Stock or soil shortfalls cannot be fixed by a different brush size.
        if (reason is "sand" or "items") return false;
        for (var grow = 2; grow <= 4; grow += 2)
        {
            if (!FoundationWork.TryLay(player, planet, position, Mathf.Min(10, size + grow),
                    out reason)) continue;
            survey?.RefreshScene();
            return true;
        }
        return false;
    }

    private VerifiedSite Validate(SurveyPose pose, HashSet<int> blocked, Vector3 probe = default, bool allowGround = false)
    {
        ++nativeChecks;
        var site = survey.Evaluate(pose, 0, blocked, targets, type, group, out lastCondition,
            minimumNodes, rules.AllowOutsideRange, probe, allowGround && restoration == null, checkLargeFootprints: large);
        if (site != null && survey.LastNeedsGround)
        {
            site.NeedsGround = true;
            var brush = FoundationWork.BrushFor(desc);
            if (FoundationWork.Estimate(player, planet, site.Data.pos, brush,
                    out site.GroundCells, out site.GroundSand) &&
                (!allowGround || !AutoMinerPlugin.FoundationEnabled ||
                 (FoundationWork.Stock(player) >= site.GroundCells && player.sandCount >= site.GroundSand)))
            {
                // Affordable here; the commit lays it.
            }
            else
            {
                // Keep searching: another pose on flatter ground may cost less soil.
                site = null;
            }
        }
        maxNativeNodes = Math.Max(maxNativeNodes, survey.LastNativeNodes);
        maxTargetNodes = Math.Max(maxTargetNodes, survey.LastTargetNodes);
        if (site == null)
        {
            var key = survey.LastRejection == NativeSurvey.Rejection.NativeCondition ? lastCondition.ToString() : survey.LastRejection.ToString();
            rejections.TryGetValue(key, out var count);
            rejections[key] = count + 1;
        }
        return site;
    }

    private void Accept(VerifiedSite found, Quaternion rotation)
    {
        foreach (var old in choices)
        {
            if ((old.Data.pos - found.Data.pos).sqrMagnitude < 1e-6f &&
                (Quaternion.Dot(old.Data.rot, found.Data.rot) is > 0.999999f or < -0.999999f) &&
                old.OreIds.AsSpan().SequenceEqual(found.OreIds)) return;
        }
        choices.Add(found);
        var along = 1f - Mathf.Clamp(Vector3.Dot(rotation * Vector3.forward, viewForward), -1f, 1f);
        costs.Add((found.Data.pos - aim).sqrMagnitude + along * 3f);
    }

    // Only the nodes this task captured matter. Scanning every vein of the
    // same type would fail every cluster except the type's only cluster.
    private void RefreshSnapshot()
    {
        foreach (var id in new List<int>(initialNodes.Keys))
            if (WorldOps.TryVein(factory, id, out var vein)) initialNodes[id] = vein.pos;
    }

    private bool SnapshotStillCurrent() => Current && SnapshotMatches();

    private bool SnapshotMatches() => SnapshotSame(initialNodes, type, id =>
        WorldOps.TryVein(factory, id, out var vein) ? (true, vein.pos, vein.type, WorldOps.Visible(planet, vein)) : default);

    // Pure part of the snapshot check: only the nodes this task captured.
    internal static bool SnapshotSame(IReadOnlyDictionary<int, Vector3> captured, EVeinType type,
        Func<int, (bool Found, Vector3 Pos, EVeinType Type, bool Visible)> read)
    {
        foreach (var pair in captured)
        {
            var vein = read(pair.Key);
            if (!vein.Found || vein.Type != type || !vein.Visible || !vein.Pos.Equals(pair.Value)) return false;
        }
        return true;
    }

    internal static bool CommitAuthorized(bool snapshotCurrent, bool recheckRemoval, Func<bool> removalMatches) =>
        snapshotCurrent && (!recheckRemoval || removalMatches());

    private void Commit(int[] indices)
    {
        AutoMinerPlugin.Trace($"group={group}; target={targets.Count}; samples={next}; native={nativeChecks}; accepted={choices.Count}; minimum={minimumNodes}; elapsed={elapsed.ElapsedMilliseconds}ms; last={lastCondition}");
        if (indices.Length == 0)
        {
            if (batchCurrent != null && !rules.ReplaceExistingMiners && previousUse.Retained.Count > 0)
            {
                BatchOutcome = BatchResult.Existing; // nothing legal left to add
                Uncovered.Clear();
                foreach (var id in targets)
                    if (!previousUse.Retained.Contains(id)) Uncovered.Add(id);
            }
            else if (batchCurrent != null) Blocked("layout empty");
            else Report(Problem.Coverage);
            return;
        }
        // A second machine is only worth it when it covers nodes the first one
        // cannot reach; repeated bindings alone must not spend another miner.
        // Reuse inverts that rule: the pair is scored by shared bindings instead.
        if (large && indices.Length > 1 && !reuse)
        {
            var union = new HashSet<int>();
            var widest = indices[0];
            foreach (var i in indices)
            {
                union.UnionWith(choices[i].OreIds);
                if (choices[i].OreIds.Length > choices[widest].OreIds.Length) widest = i;
            }
            if (union.Count <= choices[widest].OreIds.Length) indices = new[] { widest };
        }
        if (!SnapshotStillCurrent())
        {
            if (batchCurrent != null) Blocked("snapshot changed");
            else Report(Problem.Changed);
            return;
        }
        var use = DepositUse.Capture(factory, targets, rules.ReplaceExistingMiners);
        var roots = use.Roots;
        var blocked = removals;
        if (rules.ReplaceExistingMiners && (!previousUse.MatchesReplacement(use) ||
            !WorldOps.SameRemoval(removal, WorldOps.PreviewRemoval(player, factory, roots, rules.AllowDistantRemoval))))
        { if (batchCurrent == null) Report(Problem.Changed); return; }
        if (safeMultiplayer)
        {
            // The Nebula path never consumes communal stock, queues unfunded
            // ghosts or submits a stale plan after another player reached the
            // deposit first.
            if (roots.Count != 0 || removal.Count != 0 || restoration != null ||
                !previousUse.Retained.SetEquals(use.Retained) || !previousUse.MatchesAdvanced(use))
            {
                if (batchCurrent == null) Report(Problem.Changed);
                return;
            }
            var available = WorldOps.Stock(player, item.ID);
            if (available <= 0)
            {
                BatchOutcome = BatchResult.Interrupted;
                AutoMinerPlugin.Notify("手中和背包没有可用矿机，已停止铺矿。", "No miners in hand or inventory. Placement stopped.");
                return;
            }
            if (indices.Length > available) Array.Resize(ref indices, available);
        }
        else
        {
            WorldOps.TopUp(player, factory, item.ID, indices.Length);
        }
        survey.RefreshScene();
        var approved = new List<VerifiedSite>();
        var covered = new HashSet<int>();
        var bindings = 0;
        var outside = 0;
        foreach (var i in indices)
        {
            var draft = choices[i];
            var site = Validate(new SurveyPose(draft.Data), blocked, ReferenceEquals(draft, exactChoice) ? cursor.Pivot : default, AutoMinerPlugin.FoundationEnabled);
            if (site == null)
            {
                if (batchCurrent != null) Blocked("site rejected at commit: " + lastCondition);
                else Report(Problem.Changed);
                return;
            }
            if (site.NeedsGround)
            {
                if (!LayFoundation(site.Data.pos, out var reason))
                {
                    AutoMinerPlugin.Note($"foundation not laid: group={group}, pos={site.Data.pos}, reason={reason}, cells={site.GroundCells}, sand={site.GroundSand}");
                    FoundationWork.Estimate(player, planet, site.Data.pos, FoundationWork.BrushFor(desc), out var needCells, out var needSand);
                    var haveCells = FoundationWork.Stock(player);
                    if (FoundationWork.TakeWarn())
                        AutoMinerPlugin.Notify(
                            reason == "sand"
                                ? $"沙土不足：这里需要 {Math.Max(needSand, site.GroundSand)}，当前 {player.sandCount}。补土后再试。"
                                : reason == "items"
                                    ? $"地基不足：这里需要 {Math.Max(needCells, site.GroundCells)}，当前 {haveCells}。补地基后再试。"
                                    : "地基未能铺设，设备未放置。",
                            reason == "sand"
                                ? $"Not enough soil: this site needs {Math.Max(needSand, site.GroundSand)}, you have {player.sandCount}."
                                : reason == "items"
                                    ? $"Not enough foundation items: this site needs {Math.Max(needCells, site.GroundCells)}, you have {haveCells}."
                                    : "The foundation could not be laid. The machine was not placed.");
                    if (batchCurrent != null) Blocked("foundation=" + reason);
                    else if (reason == "sand")
                        AutoMinerPlugin.Notify($"缺少沙土：需要 {site.GroundSand}，当前 {player.sandCount}。先补沙土再试。",
                            $"Not enough soil: {site.GroundSand} needed, {player.sandCount} available.");
                    else if (reason == "items")
                        AutoMinerPlugin.Notify($"缺少地基物品：需要 {site.GroundCells}，当前 {FoundationWork.Stock(player)}。",
                            $"Not enough foundation items: {site.GroundCells} needed, {FoundationWork.Stock(player)} available.");
                    else
                        AutoMinerPlugin.Notify("地基未能铺设，未放置这台设备。", "The foundation could not be laid. This machine was not placed.");
                    return;
                }
                AutoMinerPlugin.Note($"foundation laid: group={group}, pos={draft.Data.pos}, cells={draft.GroundCells}, sand={draft.GroundSand}");
                site = Validate(new SurveyPose(draft.Data), blocked);
                if (site == null || site.NeedsGround)
                {
                    if (batchCurrent != null) Blocked("still invalid after foundation");
                    else Report(Problem.Changed);
                    return;
                }
                ++foundations;
            }
            foreach (var before in approved)
                if (site.Intersects(before))
                {
                    if (batchCurrent != null) Blocked("overlaps an approved site");
                    else Report(Problem.Changed);
                    return;
                }
            approved.Add(site);
            covered.UnionWith(site.OreIds);
            bindings += site.OreIds.Length;
            if (!WorldOps.InReach(player, site.Data.pos)) ++outside;
        }
        // Floor work moves the veins it raises. Without a fresh snapshot every
        // foundation site would look changed and abort the submission.
        if (foundations > 0) RefreshSnapshot();
        if (!Current || (roots.Count > 0 &&
            !PlacementRules.PreservesReplacement(!large && !use.IncludesLarge, use.Required.IsSubsetOf(covered), use.OldBindings, bindings)))
        {
            if (batchCurrent != null) Blocked("context lost or replacement not preserved at commit");
            else Report(Problem.Coverage);
            return;
        }
        if ((batchCurrent != null || safeMultiplayer) && !rules.ReplaceExistingMiners && !reuse && use.Retained.IsSupersetOf(covered))
        {
            if (safeMultiplayer && batchCurrent == null)
                AutoMinerPlugin.Notify("已有矿机覆盖这些矿点。", "These nodes are already covered.");
            BatchOutcome = BatchResult.Existing;
            return;
        }
        if (safeMultiplayer)
        {
            // Native survey has rechecked every site and their mutual footprints.
            // Never fall through to the local demolition, supply or spawn path.
            BatchOutcome = BatchResult.Interrupted;
            if (!SnapshotStillCurrent()) return;
            foreach (var id in targets)
                if (!covered.Contains(id)) Uncovered.Add(id);
            Submission = NebulaPlacement.SubmitMiner(player, factory, item, approved, batchCurrent != null);
            return;
        }
        var placed = 0;
        var demolition = removal;
        var adopted = roots.Count == 0 && approved.Count > 1 ? new List<VerifiedSite>() : null;
        var appendingSmall = !large && adopted != null;
        var submissionStopped = false;
        bool ReplacementStillMatches() => use.MatchesReplacement(DepositUse.Capture(factory, targets, true));
        // Recheck once before the first submission. This sequence has an empty
        // removal list, so later checks must not count its own new miners as
        // external changes to a demolition plan that does not exist.
        if (appendingSmall && !CommitAuthorized(SnapshotStillCurrent(), rules.ReplaceExistingMiners, ReplacementStillMatches))
        {
            Report(Problem.Changed);
            return;
        }
        if (restoration != null)
        {
            if (!restoration.Publish())
            {
                AutoMinerPlugin.Trace($"buried deposit blocked at commit: group={group}");
                Report(Problem.Changed);
                return;
            }
            AutoMinerPlugin.Note($"buried veins restored: group={group}, count={restoration.Count}");
        }
        if (adopted != null)
        {
            var deferred = appendingSmall ? new List<WorldOps.DeferredBuild>() : null;
            try
            {
                for (var j = 0; j < approved.Count; ++j)
                {
                    var site = approved[j];
                    if (!SnapshotStillCurrent())
                    {
                        AutoMinerPlugin.Note($"sequential placement stopped: group={group}, index={j}, changed={(Current ? "vein positions" : "player or world")}");
                        submissionStopped = true;
                        break;
                    }
                    if (j > 0 && (deferred != null || reuse)) planet.physics.RefreshColliders();
                    survey!.RefreshScene();
                    var pivot = appendingSmall && ReferenceEquals(choices[indices[j]], exactChoice) ? cursor.Pivot : default;
                    var fresh = Validate(new SurveyPose(site.Data), blocked, pivot);
                    if (fresh == null)
                    {
                        AutoMinerPlugin.Trace($"sequential candidate rejected: group={group}, index={j}, native={lastCondition}, reason={survey.LastRejection}");
                        if (appendingSmall) continue; // Keep trying the other preflight-approved poses.
                        break;
                    }
                    if (WorldOps.ApplyReplacement(player, factory, roots, demolition, new List<VerifiedSite> { fresh },
                            item.ID, rules, StillAuthorized, null, deferred) != 1)
                    {
                        AutoMinerPlugin.Note($"sequential placement stopped: group={group}, index={j}, native submission not confirmed");
                        submissionStopped = true; // Native creation may already have changed the world.
                        break;
                    }
                    adopted.Add(fresh);
                    ++placed;
                }
            }
            finally { WorldOps.FinishDeferred(player, factory, deferred); }
            if (placed > 0 && placed < approved.Count)
            {
                AutoMinerPlugin.Note($"sequential placement: planned={approved.Count}, placed={placed}, submitStopped={submissionStopped}");
                covered.Clear();
                bindings = 0;
                outside = 0;
                foreach (var site in adopted)
                {
                    covered.UnionWith(site.OreIds);
                    bindings += site.OreIds.Length;
                    if (!WorldOps.InReach(player, site.Data.pos)) ++outside;
                }
            }
        }
        else
            placed = WorldOps.ApplyReplacement(player, factory, roots, demolition, approved, item.ID, rules,
                StillAuthorized, roots.Count == 0 ? null : RecheckWithoutExclusions);

        bool StillAuthorized() => CommitAuthorized(SnapshotStillCurrent(), rules.ReplaceExistingMiners && !appendingSmall, ReplacementStillMatches);

        bool RecheckWithoutExclusions()
        {
            if (!SnapshotStillCurrent()) return false;
            survey.RefreshScene();
            var noExclusions = new HashSet<int>();
            for (var j = 0; j < approved.Count; ++j)
            {
                var plan = approved[j];
                var pivot = ReferenceEquals(choices[indices[j]], exactChoice) ? cursor.Pivot : default;
                var check = Validate(new SurveyPose(plan.Data), noExclusions, pivot);
                if (check != null && check.Data.pos.Equals(plan.Data.pos) && check.Data.rot.Equals(plan.Data.rot) &&
                    check.Data.pos2.Equals(plan.Data.pos2) && check.Data.rot2.Equals(plan.Data.rot2) && check.Data.tilt.Equals(plan.Data.tilt) &&
                    check.OreIds.AsSpan().SequenceEqual(plan.OreIds)) continue;
                AutoMinerPlugin.Trace($"post-removal check rejected: group={group}, native={lastCondition}");
                return false;
            }
            return true;
        }
        if (placed != approved.Count)
        {
            if (adopted != null && placed > 0 && !submissionStopped)
            {
                // Valid sites remain; any skipped pose failed native validation.
                AutoMinerPlugin.Note($"sequential placement kept {placed}/{approved.Count} machines after native revalidation");
            }
            else
            {
                AutoMinerPlugin.Warn($"Placement did not complete: group={group}, planned={approved.Count}, reported={placed}, prior removals={removal.Count}, last native condition={lastCondition}. Inspect the site before retrying.");
                BatchOutcome = BatchResult.Interrupted;
                if (batchCurrent == null)
                    AutoMinerPlugin.Notify("原版没有完成全部操作，请检查现场和 BepInEx 日志，不要重复触发。", "The game did not finish the operation. Check the site and BepInEx log before retrying.");
                return;
            }
        }
        BatchOutcome = BatchResult.Placed;
        CoveredNodes = covered.Count;
        TargetNodes = targets.Count;
        Uncovered.Clear();
        foreach (var id in targets)
            if (!covered.Contains(id)) Uncovered.Add(id);
        if (batchCurrent != null)
        {
            AutoMinerPlugin.Note($"miner placed: group={group}/{type}, machines={placed}, bindings={bindings}, covered={covered.Count}/{targets.Count}, reuse={ReuseMachines}, shared={ReuseShared}, dismantled={ReuseDismantled}");
            return;
        }
        var addedNodes = covered.Count;
        if (!rules.ReplaceExistingMiners)
            foreach (var id in use.Retained)
                if (covered.Contains(id)) --addedNodes;
        var remoteZh = outside > 0 ? $" 其中 {outside} 台是机甲范围外的已供料绿模。" : "";
        var remoteEn = outside > 0 ? $" {outside} funded prebuild(s) are beyond mecha range." : "";
        var retainedZh = !rules.ReplaceExistingMiners && use.Retained.Count != 0 ? $" 保留原矿机，新增覆盖 {addedNodes} 个不同矿点。" : "";
        var retainedEn = !rules.ReplaceExistingMiners && use.Retained.Count != 0 ? $" Existing miners kept; {addedNodes} newly covered nodes." : "";
        if (large && covered.Count < targets.Count)
            AutoMinerPlugin.Notify($"矿簇较大：这台大矿机覆盖 {covered.Count}/{targets.Count} 个矿点，可再点一次补铺或改用小矿机。",
                $"Large cluster: this miner covers {covered.Count}/{targets.Count} nodes. Place again to fill the gap or use ordinary miners.");
        AutoMinerPlugin.Notify($"已安排 {placed} 台采矿机，累计覆盖 {bindings} 点次，不同矿点 {covered.Count}/{targets.Count}。{retainedZh}{remoteZh}",
            $"Queued {placed} mining machine(s): {bindings} total bindings, {covered.Count}/{targets.Count} distinct nodes.{retainedEn}{remoteEn}");
        AutoMinerPlugin.Trace($"submitted={placed}, group={group}, bindings={bindings}, distinct={covered.Count}, outside={outside}, replace={rules.ReplaceExistingMiners}, removed={removal.Count}, elapsed={elapsed.ElapsedMilliseconds}ms");
    }

    public void Dispose()
    {
        cancel.Cancel();
        var pending = (Task)strictBatch ?? (Task)strictBuild ?? (Task)layoutSearch ?? search;
        if (pending == null || pending.IsCompleted)
        {
            _ = pending?.Exception;
            cancel.Dispose();
        }
        else _ = pending.ContinueWith(t => { _ = t.Exception; cancel.Dispose(); }, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        survey?.Dispose();
    }
}
