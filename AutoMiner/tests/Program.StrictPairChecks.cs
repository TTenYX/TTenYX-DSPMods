using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;
using AutoMiner.Planning;
using NV = System.Numerics.Vector3;
using NQ = System.Numerics.Quaternion;
using UV = UnityEngine.Vector3;
using UQ = UnityEngine.Quaternion;
using UP = UnityEngine.Pose;

internal static partial class Program
{
    private const float StrictTestRadius = 200.2f;

    private static void CheckStrictPairSearch()
    {
        var (preview, body) = StrictRuntimeBoxes();
        CheckStrictIron(preview, body);
        CheckStrictTraversal();
        CheckStrictAnchorAndCancellation(preview, body);
    }

    private static (LocalBox[] Preview, LocalBox[] Body) StrictRuntimeBoxes()
    {
        // Model 256's five preview/build boxes from the stock resource catalog.
        // PrefabDesc (29659, initialization) retains the sixth as a runtime
        // 0.1 m half-extent marker only in the built collider list.
        var preview = new[]
        {
            StrictBox(6.9572153f, 0.40995622f, 2.6f, 0.9072151f, 2.59004f),
            StrictBox(6.9572153f, -4.8839655f, 5.65f, 0.9072151f, 2.7341628f),
            StrictBox(6.728694f, -10.377559f, 5.65f, 0.6786938f, 2.7922544f),
            StrictBox(6.728694f, -15.668081f, 5.65f, 0.6786938f, 2.5f),
            StrictBox(7f, -0.4f, 2.4f, 7.5599995f, 2.85f)
        };
        return (preview, preview.Append(StrictBox(4f, -7f, 0.1f, 0.1f, 0.1f)).ToArray());
    }

    private static void CheckStrictIron(LocalBox[] preview, LocalBox[] body)
    {
        // Giausar III post-incident detachment: only the 53 target vein
        // positions, in ID order. No world obstacles, save or scene are loaded.
        var deposits = new[]
        {
            new NV[] // #01, IDs 1–13
            {
                new(170.718246f, -100.394112f, 28.3602829f), new(171.66626f, -98.6034164f, 28.9147415f),
                new(171.599945f, -99.3172913f, 26.7868176f), new(170.053635f, -101.878029f, 27.0302563f),
                new(172.715927f, -96.7881317f, 28.7970867f), new(172.668289f, -97.54216f, 26.4422417f),
                new(171.130493f, -98.9147491f, 30.9217682f), new(169.841599f, -102.717896f, 25.1169701f),
                new(173.580399f, -95.6887283f, 27.230854f), new(172.1698f, -98.8307724f, 24.8603802f),
                new(170.971832f, -100.719673f, 25.5377998f), new(174.613266f, -93.9091568f, 26.819231f),
                new(169.47966f, -102.28952f, 29.0085793f)
            },
            new NV[] // #02, IDs 14–27
            {
                new(127.041267f, 145.953461f, 50.8537178f), new(128.55954f, 144.997528f, 49.7610855f),
                new(127.872452f, 146.146912f, 48.1426849f), new(127.873825f, 144.702301f, 52.3214226f),
                new(129.733154f, 143.589691f, 50.7868347f), new(125.493568f, 147.358337f, 50.6446762f),
                new(126.607162f, 147.544083f, 47.2162628f), new(129.437943f, 145.047729f, 47.2756424f),
                new(129.060654f, 143.280304f, 53.3114662f), new(130.153275f, 143.913544f, 48.7546463f),
                new(125.712372f, 146.50209f, 52.5503464f), new(124.98938f, 148.877304f, 47.3414001f),
                new(124.574333f, 148.61171f, 49.232151f), new(127.788765f, 147.04744f, 45.55299f)
            },
            new NV[] // #03, IDs 28–40
            {
                new(32.0421295f, -50.9104195f, -190.812576f), new(33.9877853f, -50.1292229f, -190.682709f),
                new(31.1753445f, -49.0992126f, -191.429779f), new(35.9142609f, -50.7798233f, -190.156708f),
                new(33.1811829f, -48.2900505f, -191.298416f), new(29.1581116f, -48.6932144f, -191.850922f),
                new(32.7499924f, -52.7849808f, -190.181961f), new(35.5763741f, -52.7950058f, -189.670807f),
                new(34.9370995f, -47.1384544f, -191.27301f), new(27.0829964f, -48.6436615f, -192.167374f),
                new(31.6370049f, -54.5391998f, -189.873077f), new(37.6243668f, -52.4407501f, -189.373627f),
                new(26.9589329f, -50.6772614f, -191.65863f)
            },
            new NV[] // #04, IDs 41–53
            {
                new(-100.918922f, 171.877609f, -17.3623657f), new(-99.1966095f, 172.934097f, -16.7877865f),
                new(-99.5431519f, 172.52623f, -18.8112431f), new(-102.478935f, 170.851608f, -18.3248348f),
                new(-101.168823f, 171.485168f, -19.6394482f), new(-103.245316f, 170.586838f, -16.3870773f),
                new(-100.633469f, 172.239426f, -15.3128948f), new(-99.7962189f, 172.143936f, -20.8609695f),
                new(-104.749962f, 169.562592f, -17.4347496f), new(-98.1076279f, 173.703552f, -15.1650658f),
                new(-102.879265f, 170.399704f, -20.1941185f), new(-100.913704f, 172.247925f, -13.2314854f),
                new(-101.349236f, 171.11351f, -21.8290634f)
            }
        };
        var expected = new[] { (19, 6), (19, 5), (20, 7), (18, 5) };
        var firstId = 1;
        var desc = new PrefabDesc { veinMiner = true, isVeinCollector = true };
        for (var i = 0; i < deposits.Length; ++i)
        {
            var points = deposits[i];
            var ores = points.Select((p, n) => new OreSample(firstId + n, 1, StrictAt200(p), true)).ToArray();
            var name = $"Giausar III Iron #{i + 1:00}";
            var clock = Stopwatch.StartNew();
            var cursor = StrictPairSearch.Build(ores, points[0], StrictTestRadius, preview, body, null, null, CancellationToken.None);
            var buildMs = clock.ElapsedMilliseconds;
            clock.Restart();
            var best = (0, 0);
            var examined = 0;
            while (cursor.TryNext(out var pair, CancellationToken.None))
            {
                var bound = (pair.Bindings, pair.Shared);
                if (bound.CompareTo(best) <= 0) break; // No later rank can beat native reach + full boxes.
                ++examined;
                var a = StrictPose(pair.First);
                var b = StrictPose(pair.Second);
                var hitsA = NativeHits(a);
                var hitsB = NativeHits(b);
                var actual = (hitsA.Length + hitsB.Length, hitsA.Intersect(hitsB).Count());
                Expect(hitsA.Length <= pair.First.Bindings && hitsB.Length <= pair.Second.Bindings && actual.Item2 <= pair.Shared,
                    name + ": installed stock reach is bounded at the returned poses");
                // Unlike the worker's conservative prefilter, check both full
                // OBB directions without shrinking a single collider here.
                if (hitsA.Length == 0 || hitsB.Length == 0 || StrictHit(a, b, preview, body, 0f)) continue;
                if (actual.CompareTo(best) > 0) best = actual;
            }
            Expect(best == expected[i], name + ": best native reach score with both unshrunk stock hulls clear");
            Console.WriteLine($"strict pair iron #{i + 1:00}: {cursor.CandidateCount} poses, {best.Item1}/{best.Item2}, {examined} checked, build {buildMs} ms, rank proof {clock.ElapsedMilliseconds} ms (offline)");
            firstId += points.Length;

            int[] NativeHits(UP pose) => Enumerable.Range(0, points.Length)
                .Where(n => MinerComponent.IsTargetVeinInRange(StrictUnity(points[n]), pose, desc)).ToArray();
        }
    }

    private static void CheckStrictTraversal()
    {
        var none = CancellationToken.None;
        var empty = Array.Empty<LocalBox>();
        var aim = NV.UnitY;
        var ores = new[]
        {
            Point(1, 0f, 0f), Point(2, 6f, -1f), Point(3, -4f, 5f), Point(4, 1f, 12f),
            Point(4, 2f, 12f), // Repeated ID at distinct coordinates still scores once.
            new OreSample(99, 2, aim * 200f, false)
        };
        var anchor = new StrictPairSearch.FixedSite(aim * StrictTestRadius, NQ.Identity, new[] {1}, empty, empty);
        // An unblocked anchored cursor enumerates every new site exactly once.
        // Keep a small deterministic subset by stable Index for a brute oracle.
        var scan = StrictPairSearch.Build(ores, aim, StrictTestRadius, empty, empty, null, anchor, none);
        var selected = new HashSet<int>();
        var random = new Random(573);
        while (selected.Count < Math.Min(96, scan.CandidateCount)) selected.Add(random.Next(scan.CandidateCount));
        var subset = new Dictionary<int, StrictPairSearch.Candidate>();
        while (scan.TryNext(out var pair, none))
            if (selected.Contains(pair.Second.Index)) subset.Add(pair.Second.Index, pair.Second);
        Expect(scan.PairsYielded == scan.CandidateCount && subset.Count == 96, "Anchored cursor samples the complete new-site domain");

        var preview = new[] {new LocalBox(new NV(0, 0, -8), new NV(1.8f, 2, 1.7f), NQ.CreateFromAxisAngle(aim, 0.2f))};
        var body = new[] {new LocalBox(new NV(1, 0, -7), new NV(2, 2, 2), NQ.CreateFromAxisAngle(aim, 0.4f))};
        var required = new[] {2};
        var tested = StrictPairSearch.Build(ores, aim, StrictTestRadius, preview, body, required, null, none);
        Expect(tested.CandidateCount == scan.CandidateCount, "Neither anchor nor required IDs narrow new poses before pairing");
        for (var i = 0; i < tested.CandidateCount; ++i)
            if (!subset.ContainsKey(i)) tested.Exclude(i);
        var poses = subset.Values.OrderBy(c => c.Index).Select(c => (c, p: StrictPose(c))).ToArray();
        var masks = poses.Select(v => StrictInflatedMask(ores, v.p)).ToArray();
        Expect(poses.Select((j, i) => j.c.Bindings == masks[i].Count).All(x => x), "Independent inflated reach matches candidate masks");
        var expected = new Dictionary<(int, int), (int, int)>();
        for (var i = 0; i < poses.Length; ++i)
        for (var j = i + 1; j < poses.Length; ++j)
            if (required.All(id => masks[i].Contains(id) || masks[j].Contains(id)) && !StrictHit(poses[i].p, poses[j].p, preview, body, .002f))
                expected.Add((poses[i].c.Index, poses[j].c.Index), (masks[i].Count + masks[j].Count, masks[i].Intersect(masks[j]).Count()));
        Expect(expected.Count > 0 && expected.Values.GroupBy(p => p.Item1).Any(g => g.Select(p => p.Item2).Distinct().Count() > 1),
            "Brute subset exercises descending shared rank at equal total bindings");
        var previous = (int.MaxValue, int.MaxValue);
        while (tested.TryNext(out var pair, none))
        {
            var i = pair.First.Index; var j = pair.Second.Index;
            var rank = (pair.Bindings, pair.Shared);
            Expect(expected.Remove((Math.Min(i, j), Math.Max(i, j)), out var score) && score == rank && previous.CompareTo(rank) >= 0,
                "Cursor matches brute scoring, prior union, both collision directions and descending rank without duplicate pairs");
            previous = rank;
        }
        Expect(expected.Count == 0, "All admissible pairs in the independently scored subset are emitted");
        Expect(!StrictPairSearch.Build(ores, aim, StrictTestRadius, preview, body, new[] {99}, null, none).TryNext(out _, none),
            "A foreign/non-target ID cannot satisfy a required prior mask");

        static OreSample Point(int id, float x, float z) => new(id, 1, StrictAt200(new NV(x, 200f, z)), true);
    }

    private static void CheckStrictAnchorAndCancellation(LocalBox[] preview, LocalBox[] body)
    {
        var none = CancellationToken.None;
        var a = new OreSample(7, 1, new NV(0, 200f, 0), true);
        var one = StrictPairSearch.Build(new[] { a }, NV.UnitY, StrictTestRadius, preview, body, null, null, none);
        Expect(one.TryNext(out var singleVein, none) && singleVein.Bindings == 2 && singleVein.Shared == 1,
            "Strict stock pair permits a deposit of only one vein, without a shared floor");
        var b = new OreSample(11, 1, StrictAt200(new NV(60, 200, 0)), true);
        var ids = new[] {7, 7, 99};
        var position = 201.037f * NV.UnitY;
        var rotation = NQ.CreateFromAxisAngle(NV.UnitY, 0.73f);
        var anchor = new StrictPairSearch.FixedSite(position, rotation, ids, preview, body);
        Array.Fill(ids, 99);
        var pooled = new[] { a, b, new OreSample(99, 2, b.At200, false) };
        var cursor = StrictPairSearch.Build(pooled, NV.UnitY, StrictTestRadius, preview, body, new[] {7, 11}, anchor, none);
        Expect(anchor.Position == position && anchor.Rotation == rotation && cursor.TryNext(out var first, none),
            "Anchor retains its exact transform and defensively copies its binding list");
        Expect(cursor.TryNext(out var pair, none) && pair.First.Index == -1 && pair.First.Bindings == 1 && pair.Bindings == 2 && pair.Shared == 0,
            "Fixed site can preserve its prior ID and a partner can bind a different target with zero shared IDs");
        cursor.Exclude(pair.Second.Index);
        cursor.Rewind();
        Expect(cursor.TryNext(out var rewound, none) && rewound.Second.Index != pair.Second.Index,
            "Rewind keeps independent site exclusions and reuses indices");
        cursor.Exclude(-1);
        Expect(!cursor.TryNext(out _, none), "An excluded fixed site makes the anchored search empty");

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var stoppedBuild = false;
        var stoppedRead = false;
        try { StrictPairSearch.Build(pooled, NV.UnitY, StrictTestRadius, preview, body, null, anchor, cancellation.Token); }
        catch (OperationCanceledException) { stoppedBuild = true; }
        try { cursor.TryNext(out _, cancellation.Token); }
        catch (OperationCanceledException) { stoppedRead = true; }
        Expect(stoppedBuild && stoppedRead, "Build and TryNext both observe cancellation, even at exhaustion");
    }

    private static LocalBox StrictBox(float y, float z, float xExtent, float yExtent, float zExtent) =>
        new(new NV(0f, y, z), new NV(xExtent, yExtent, zExtent), NQ.Identity);

    private static UP StrictPose(StrictPairSearch.Candidate candidate)
    {
        // Offline equivalent of Maths.SphericalRotation: Unity LookRotation
        // and AngleAxis are engine calls, but IsTargetVeinInRange is managed.
        var point = StrictUnity(candidate.Up * StrictTestRadius);
        var up = point.normalized;
        var east = UV.Cross(up, UV.up).normalized;
        var z = east.sqrMagnitude < .0001f ? UV.forward * (up.y < 0f ? -1f : 1f) : UV.Cross(east, up).normalized;
        var x = UV.Cross(up, z).normalized;
        var y = UV.Cross(z, x);
        var north = new Matrix4x4(x.x, x.y, x.z, 0, y.x, y.y, y.z, 0, z.x, z.y, z.z, 0, 0, 0, 0, 1);
        var q = NQ.Normalize(NQ.CreateFromRotationMatrix(north)) * NQ.CreateFromAxisAngle(NV.UnitY, candidate.Yaw * MathF.PI / 180f);
        return new UP(point, new UQ(q.X, q.Y, q.Z, q.W));
    }

    private static HashSet<int> StrictInflatedMask(OreSample[] ores, UP pose)
    {
        const float eps = .001f;
        var center = pose.position.normalized * 200f - pose.forward * 10f;
        return ores.Where(o =>
        {
            if (!o.Target) return false;
            var d = StrictUnity(o.At200).normalized * 200f - center;
            return d.sqrMagnitude <= (10f + eps) * (10f + eps) && MathF.Abs(UV.Dot(d, pose.forward)) <= 7.75f + eps &&
                MathF.Abs(UV.Dot(d, pose.right)) <= 6.25f + eps;
        }).Select(o => o.Id).ToHashSet();
    }

    private static bool StrictHit(UP first, UP second, LocalBox[] preview, LocalBox[] body, float inset)
    {
        return Any(first, second) || Any(second, first);
        bool Any(UP a, UP b)
        {
            var l = World(a, preview);
            var r = World(b, body);
            return l.Any(x => r.Any(y => x.Touches(y)));
        }
        SolidBox[] World(UP site, LocalBox[] shapes)
        {
            var q = site.rotation;
            var r = new NQ(q.x, q.y, q.z, q.w);
            var p = StrictNum(site.position);
            return shapes.Select(box => new SolidBox(p + NV.Transform(box.Center, r), box.Extent - new NV(inset), r * box.Rotation)).ToArray();
        }
    }

    private static NV StrictAt200(NV point) => StrictNum(StrictUnity(point).normalized * 200f);
    private static UV StrictUnity(NV v) => new(v.X, v.Y, v.Z);
    private static NV StrictNum(UV v) => new(v.x, v.y, v.z);
}
