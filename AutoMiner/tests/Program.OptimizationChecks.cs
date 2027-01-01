using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using AutoMiner;
using AutoMiner.Planning;
using Mono.Cecil;
using UnityEngine;

internal static partial class Program
{
    private static void CheckBatchOptimization()
    {
        var random = new System.Random(1227);
        var batch = new BatchTargets();
        void Put(Vector3 p, EVeinType type = EVeinType.Iron) => batch.Add(new VeinData
            { id = batch.Solid.Count + 1, type = type, pos = p });
        // The end points are too far apart, but a third point joins them.
        Put(new Vector3(-20, 200, 0)); Put(new Vector3(20, 200, 0)); Put(new Vector3(0, 200, 0));
        Put(new Vector3(0, 200, 0), EVeinType.Copper);
        batch.BuildClusters();
        Expect(batch.Deposits.Count == 2 && batch.Deposits[0].Seeds.SequenceEqual(new[] {1, 2, 3}),
            "Transitive same-type joins preserve scan order across the origin");
        var near = new NearbyCells(24);
        near.Add(new Vector3(-0.0000001f, 24, 0), 1);
        var ids = new List<int>();
        near.Query(new Vector3(24, 24, 0), ids);
        Expect(ids.SequenceEqual(new[] {1}), "An inclusive float hit across the negative cell boundary survives broad phase");
        for (var round = 0; round < 16; round++)
        {
            batch = new BatchTargets();
            for (var i = 0; i < 220; ++i)
                Put(new Vector3(random.Next(-190,191), random.Next(-190,191), random.Next(-190,191)), (EVeinType)random.Next(1,5));
            batch.BuildClusters();
            EqualGroups(batch, SlowClusters(batch.Solid));
        }
        // Same deterministic inputs on both paths. Wall time is diagnostic only.
        batch = new BatchTargets();
        for (var i = 0; i < 200; ++i)
        {
            var centre = new Vector3(random.Next(-200,201), random.Next(-200,201), random.Next(-200,201)).normalized * 200;
            for (var j = 0; j < 20; ++j) Put(centre + new Vector3(j % 5, 0, j / 5), (EVeinType)(1 + i % 6));
        }
        var clock = new Stopwatch();
        var oldMs = new List<double>(); var newMs = new List<double>();
        for (var run = 0; run <= 5; ++run)
        {
            clock.Restart();
            var expected = SlowClusters(batch.Solid);
            clock.Stop();
            if (run > 0) oldMs.Add(clock.Elapsed.TotalMilliseconds);
            clock.Restart();
            var slices = batch.GroupInSlices().Count();
            clock.Stop();
            if (run > 0) newMs.Add(clock.Elapsed.TotalMilliseconds);
            Expect(slices > 1, "Large grouping cooperatively yields");
            EqualGroups(batch, expected);
        }
        oldMs.Sort(); newMs.Sort();
        Console.WriteLine($"cluster benchmark: {batch.Solid.Count} points, {batch.Deposits.Count} groups, 5-run median: exhaustive {oldMs[2]:F2} ms, cells {newMs[2]:F2} ms (offline)");

        // Drive the real batch accounting without initializing a Unity scene.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        PlanetBatch Work()
        {
            var p = Record<PlanetData>();
            p.factory = Record<PlanetFactory>();
            p.factory.veinPool = new VeinData[1];
            var work = new PlanetBatch(null, p, null, false, false, null, () => true);
            ((BatchTargets)typeof(PlanetBatch).GetField("targets", flags)!.GetValue(work)!).Wells.AddRange(new[] { 6, 8 });
            typeof(PlanetBatch).GetField("clustered", flags)!.SetValue(work, true);
            return work;
        }
        void Process(PlanetBatch work, BatchResult result) =>
            typeof(PlanetBatch).GetMethod("Record", flags)!.Invoke(work, new object[] {result, 0, false});
        using var stopped = Work();
        Process(stopped, BatchResult.Placed);
        stopped.Stop();
        Expect(!stopped.ShouldCover && stopped.TouchedVeins.SetEquals(new[] {6}) && stopped.Progress.Chinese.Contains("已停止"),
            "Stop after one queued well must not activate grid work");
        using var interrupted = Work();
        Process(interrupted, BatchResult.Existing); Process(interrupted, BatchResult.Interrupted);
        Expect(!interrupted.ShouldCover && interrupted.Processed == 1, "Interrupted batch cannot trigger grid work");
        using var done = Work();
        Process(done, BatchResult.Placed); Process(done, BatchResult.Existing);
        Expect(done.ShouldCover && done.TouchedVeins.SetEquals(new[] {6,8}), "Normal finish retains placed and existing seeds");
        using var empty = Work();
        Process(empty, BatchResult.Blocked); Process(empty, BatchResult.NoStock);
        Expect(!empty.ShouldCover, "Finishing with no touched wells never starts a grid");
        Expect(!new PanelTask(default,true,10,0).HasProgress && !new PanelTask(default,false,3,3).HasProgress &&
            new PanelTask(default,true,5,8).Fraction == 0.625f, "Show progress only for countable live work");
    }

    private static void EqualGroups(BatchTargets actual, List<List<int>> expected) => Expect(
        actual.Deposits.Count == expected.Count && actual.Deposits.Select((d,i) => d.Seeds.SequenceEqual(expected[i])).All(x => x),
        "Indexed batches match old ordered deposit membership exactly");

    private static List<List<int>> SlowClusters(List<VeinData> solid)
    {
        var roots = Enumerable.Range(0, solid.Count).ToArray();
        int Find(int i)
        {
            while (roots[i] != i) i = roots[i] = roots[roots[i]];
            return i;
        }
        for (var i = 0; i < solid.Count; ++i)
        {
            var a = solid[i].pos.normalized * 200f;
            for (var j = i+1; j < solid.Count; ++j)
            {
                if (solid[j].type != solid[i].type || (solid[j].pos.normalized*200f - a).sqrMagnitude > 24f*24f) continue;
                roots[Find(j)] = Find(i);
            }
        }
        var groups = new Dictionary<int, List<int>>();
        var result = new List<List<int>>();
        for (var i = 0; i < solid.Count; ++i)
        {
            var root = Find(i);
            if (!groups.TryGetValue(root, out var g)) { groups.Add(root, g = new List<int>()); result.Add(g); }
            g.Add(solid[i].id);
        }
        return result;
    }

    private static void CheckGridOptimization()
    {
        Expect(PowerWork.SupplyDeficit(8, 3, false) == 5 && PowerWork.SupplyDeficit(8, 12, false) == 0 &&
            PowerWork.SupplyDeficit(8, 0, true) == 0, "Only move the real shortfall; free builds never withdraw towers");
        static Vector3 At(float x) => new(x, 200, 0);
        var f = Record<PlanetFactory>();
        f.prebuildPool = new PrebuildData[3]; f.prebuildCursor = 3;
        ref var ghost = ref f.prebuildPool[1];
        ghost = new PrebuildData { id=1, protoId=PowerWork.Tesla, pos=At(22.5f), itemRequired=1 };
        var captured = new List<(int,int,Vector3)> { (1,PowerWork.Tesla,ghost.pos) };
        Expect(PowerWork.PendingNode(ghost, 1) && PowerWork.PendingStillCurrent(f,captured), "Count a valid unfunded power ghost");
        ghost.itemRequired = 0;
        Expect(PowerWork.PendingStillCurrent(f,captured), "Funding a pending ghost does not invalidate coverage");
        ghost.protoId = PowerWork.Substation;
        Expect(PowerWork.PendingNode(ghost, 1) && !PowerWork.PendingStillCurrent(f,captured), "Accept 2212 but reject recycled slots");
        ghost.protoId = WorldOps.Large;
        Expect(!PowerWork.PendingNode(ghost, 1), "A pending miner is not a tower");
        ghost.protoId = PowerWork.Tesla;
        ghost.isDestroyed = true;
        Expect(!PowerWork.PendingNode(ghost, 1) && !PowerWork.PendingStillCurrent(f,captured), "Destroyed ghost cannot support a plan");
        ghost.isDestroyed = false;
        ghost.pos = default;
        Expect(!PowerWork.PendingNode(ghost, 1) && !PowerWork.PendingNode(ghost, 2), "Invalid pose and mismatched IDs rejected");
        f.entityPool = new EntityData[6]; f.entityCursor = 6;
        f.entityPool[5] = new EntityData { id=5, powerNodeId=2, protoId=PowerWork.Tesla, pos=At(22.5f) };
        f.powerSystem = Record<PowerSystem>();
        f.powerSystem.nodePool = new PowerNodeComponent[3]; f.powerSystem.nodeCursor = 3;
        f.powerSystem.nodePool[2] = new PowerNodeComponent { id=2, entityId=5 };
        Expect(PowerWork.PendingStillCurrent(f,captured), "Real completion at same pose, with independent entity ID, preserves a pending plan");
        f.entityPool[5].powerNodeId = 0;
        Expect(!PowerWork.PendingStillCurrent(f,captured), "A missing reciprocal power node is not a completed tower");

        var graph = new GridTopology(53.5f);
        graph.Add(new GridTopology.Node(At(0),At(0),10.5f,22.5f,1,true));
        graph.Add(new GridTopology.Node(At(45),At(45),10.5f,22.5f,2,true));
        Expect(graph.Components == 2, "Two disconnected live networks before pending link");
        graph.Add(new GridTopology.Node(At(22.5f),At(22.5f),10.5f,22.5f,pending:true));
        var covered = new HashSet<int>();
        Expect(graph.Components == 1 && graph.BuiltNetworks == 2 && graph.CollectCoverage(At(22.5f), covered) && covered.SetEquals(new[]{2}),
            "A pending tower bridges two grids inclusively but is not live");
        Expect(graph.NearPlanned(At(22.5f),0.4f) && !graph.NearPlanned(At(0),0.4f), "Ghost clearance excludes live nodes");
        graph.Add(new GridTopology.Node(At(98.5f),At(98.5f),26.5f,53.5f,pending:true));
        Expect(graph.Components == 1 && graph.CollectCoverage(At(125f),covered), "Satellite uses its own larger link and cover range");
        var incomplete = PowerWork.GridResult(true, 3, 2, 1, 1, 1, 0, 1, 0, 2, 1);
        Expect(!incomplete.Chinese.Contains("合为") && !incomplete.English.Contains("Estimated grids"), "Failed placement cannot report planned connectivity");
        var pending = PowerWork.GridResult(true, 0, 0, 0, 0, 0, 0, 1, 0, 2, 1);
        Expect(pending.Chinese.Contains("待建 2") && pending.Chinese.Contains("白模 1") && pending.Chinese.Contains("预计") &&
            pending.English.Contains("Pending at scan"), "An unchanged plan still reports pending dependencies");
        Expect(PowerWork.GridResult(true,0,0,0,0,0,0,0,0,0,0).Chinese.Contains("没有可连接"), "No nodes is not one network");

        var random = new System.Random(532);
        Vector3 Point() => new Vector3(random.Next(-200,201), random.Next(-200,201), random.Next(-200,201)).normalized*200.2f;
        var blocked = new HashSet<long>();
        for (var run = 0; run < 12; ++run)
        {
            graph = new GridTopology(53.5f);
            var parent = Enumerable.Range(0, 160).ToArray();
            int Root(int i) { while (parent[i] != i) i = parent[i]; return i; }
            for (var i = 0; i < parent.Length; ++i)
            {
                var p = Point();
                var big = i%5 == 1;
                var node = new GridTopology.Node(p,p,big?26.5f:10.5f,big?53.5f:22.5f,i%11==0?1:0,i%11==0,i%11==1);
                graph.Add(node);
                for (var j = 0; j < i; ++j)
                {
                    var limit = Math.Max(node.Connect,graph[j].Connect);
                    if ((p-graph[j].S).sqrMagnitude <= limit*limit || node.Net > 0 && node.Net == graph[j].Net)
                        parent[Root(i)] = Root(j);
                }
            }
            Expect(graph.Components == parent.Select(Root).Distinct().Count(), "Spatial unions match exhaustive networks");
            for (var i = 0; i < graph.Count; ++i)
            {
                var p = Point();
                covered.Clear();
                var hit = graph.CollectCoverage(p,covered);
                var wanted = Enumerable.Range(0,graph.Count).Where(j => (p-graph[j].S).sqrMagnitude <= graph[j].Cover*graph[j].Cover).ToArray();
                Expect(hit == (wanted.Length > 0) && covered.SetEquals(wanted), "Spatial cover set matches exhaustive coverage");
                Expect(Enumerable.Range(0,graph.Count).All(j => (Root(i) == Root(j)) == (graph.Find(i) == graph.Find(j))), "Components preserve exact node memberships");
            }
            var restricted = Enumerable.Range(0,graph.Count).Where(i => i%4==0).ToHashSet();
            blocked.Clear();
            foreach (var only in new[] { null, null, restricted })
            {
                var pair = new GridTopology.Pair();
                foreach (var _ in graph.Closest(pair,blocked,only)) { }
                var best = float.MaxValue; int a=-1, b=-1;
                for (var i=0; i<graph.Count; ++i)
                for (var j=i+1; j<graph.Count; ++j)
                {
                    if (Root(i)==Root(j) || only!=null && !(only.Contains(i) && only.Contains(j)) || blocked.Contains(GridTopology.Key(i,j))) continue;
                    var d=(graph[i].S-graph[j].S).sqrMagnitude;
                    if (d<best) { best=d; a=i; b=j; }
                }
                Expect((pair.A,pair.B)==(a,b), "Exact closest pair and failed-link exclusion");
                blocked.Add(GridTopology.Key(a,b));
            }
        }
        blocked.Clear();
        graph = new GridTopology(22.5f);
        for (var i=0; i<1000; ++i) graph.Add(new GridTopology.Node(At(i),At(i),10.5f,22.5f,1,true));
        graph.Add(new GridTopology.Node(At(-30),At(-30),10.5f,22.5f));
        graph.Add(new GridTopology.Node(At(1029),At(1029),10.5f,22.5f));
        var join = new GridTopology.Pair();
        foreach (var _ in graph.Closest(join, blocked, island:graph.Find(1000))) { }
        Expect(join.A == 0 && join.B == 1000 && join.Comparisons == 1000, "Island search skips same-network and unrelated nodes");
        Console.WriteLine($"grid benchmark: {graph.Count} nodes, old loop {graph.Count*(graph.Count-1)/2} pairs vs {join.Comparisons} island pairs (offline)");
        var tied = new GridTopology.Pair();
        foreach (var _ in graph.Closest(tied,blocked)) { }
        Expect(tied.A == 0 && tied.B == 1000, "Distance tie picks lowest scan indices");

        using var module = ModuleDefinition.ReadModule(typeof(AutoMinerPlugin).Assembly.Location);
        var plugin = module.GetType("AutoMiner.AutoMinerPlugin");
        string[] Calls(string name) => plugin.Methods.Single(m => m.Name == name).Body.Instructions.Select(i => i.Operand)
            .OfType<MethodReference>().Select(m => m.Name).ToArray();
        Expect(Calls("StopPanelTask").Contains("CancelPowerWork") && Calls("StopPanelTask").Contains("CancelPlanetBatch") &&
            Calls("FinishPlanetBatch").Contains("get_ShouldCover"), "Live stop and finish paths use the tested transition guards");
        var commit = module.GetType("AutoMiner.PowerWork").NestedTypes.Single(t=>t.Name.StartsWith("<CommitRoutine>"))
            .Methods.Single(m=>m.Name=="MoveNext").Body.Instructions.Select(i=>i.Operand).OfType<MethodReference>().Select(r=>r.Name).ToList();
        Expect(commit.IndexOf("get_LastNeedsGround") > commit.IndexOf("EvaluatePower") && commit.IndexOf("TryLay") > commit.IndexOf("get_LastNeedsGround") &&
            commit.LastIndexOf("EvaluatePower") > commit.IndexOf("TryLay"), "Grid commit reads native ground flag, lays and revalidates");
    }
}
