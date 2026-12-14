using System;
using System.Collections.Generic;
using System.Linq;
using AutoMiner;
using AutoMiner.Planning;
using NQ = System.Numerics.Quaternion;
using NV = System.Numerics.Vector3;
using NM = System.Numerics.Matrix4x4;
using UQ = UnityEngine.Quaternion;

internal static partial class Program
{
    private static void CheckSmallPlacement()
    {
        var seed = new SurfacePose(NV.UnitY, NV.UnitZ);
        var body = new NV(0.91f, 0.85f, 0.62f);
        var width = SmallPlacement.BodyWidth(body, NQ.Identity);
        Expect(MathF.Abs(width - 1.82f) < 0.0001f && MathF.Abs(
            SmallPlacement.BodyWidth(body, NQ.CreateFromAxisAngle(NV.UnitY, MathF.PI / 2)) - 1.24f) < 0.0001f,
            "Neighbor pitch comes from the local body box projected across the miner");
        var extra = SmallPlacement.Expand(seed, 200f, width).ToArray();
        var smallPlanet = SmallPlacement.Expand(seed, 130f, width).ToArray();
        Expect(extra.Length == SmallPlacement.ProbesPerAnchor && extra.Length * SmallPlacement.MaxAnchors == 180 &&
            extra.Select(p => (p.Up, p.Forward)).Distinct().Count() == extra.Length,
            "Refinement has a deterministic, bounded stencil with no repeated poses per anchor");
        Expect(extra.All(p => MathF.Abs(p.Up.LengthSquared() - 1f) < 0.00001f &&
            MathF.Abs(NV.Dot(p.Up, p.Forward)) < 0.00001f &&
            NV.Distance(seed.Up, p.Up) * 200f <= SmallPlacement.MaxOffset),
            "Refined positions remain on the sphere with a local tangent heading and bounded reach");
        Expect(smallPlanet.Any(p => MathF.Abs(p.Up.X * 130f - 1.90f) < 0.002f &&
            MathF.Abs(p.Up.Z * 130f - 0.72f) < 0.002f),
            "Body spacing and stagger are in physical meters rather than meters at the search's reference radius");
        Expect(SmallPlacement.Expand(seed, 200f, 0f).Count() < extra.Length &&
            SmallPlacement.Expand(seed, 200f, 100f).Count() < extra.Length,
            "Missing or unusually wide body geometry does not remove the bounded local stencil");

        // Offline fixture: give the original coarse search one clear cursor pose and a nearby
        // deposit with two narrow build windows. Actual game code computes node reach; a stand-in
        // models the terrain/obstacle windows because Unity physics is not loaded by this runner.
        var samples = new[] {
            new OreSample(1, 1, Sphere(0.4f, -3.8f), true), new OreSample(2, 1, Sphere(0.74f, -4.0f), true),
            new OreSample(3, 1, Sphere(1.08f, -4.2f), true), new OreSample(4, 1, Sphere(1.42f, -4.4f), true),
            new OreSample(5, 1, Sphere(0.5f, -9f), true)
        };
        var ids = samples.Select(s => s.Id).ToArray();
        var coarse = Prospecting.Generate(samples, 1, false, seed.Up, seed.Forward, new[] { seed }, default);
        var shapes = new[] { Box(NV.Zero, body),
            Box(new NV(1.05f, 0f, -0.7f), new NV(0.12f, 0.2f, 0.2f)),
            Box(new NV(-1.05f, 0f, 0.7f), new NV(0.12f, 0.2f, 0.2f)) };
        var desc = new PrefabDesc { veinMiner = true, minerType = EMinerType.Vein, buildColliders = shapes, colliders = shapes };
        var anchorSite = Site(seed, Array.Empty<int>());
        Expect(anchorSite.Intersects(Site(extra.Single(p => At(p, 1.90f, 0f)), Array.Empty<int>())) &&
            !anchorSite.Intersects(Site(extra.Single(p => At(p, 1.90f, 0.72f)), Array.Empty<int>())),
            "Staggering clears the protruding feet even where an equally wide unstaggered neighbor collides");
        var poses = new List<SurfacePose>();
        var coverage = new List<int[]>();
        var sites = new List<VerifiedSite>();
        foreach (var candidate in coarse) Probe(candidate.Pose);
        var first = Solve();
        Expect(first.Length == 1 && first.Sum(i => coverage[i].Length) == 4,
            "Coarse sampling alone finds the anchor, not the tight body-width gap or offset with the extra node");
        foreach (var additional in SmallPlacement.Expand(poses[first[0]], 200f, width)) Probe(additional);
        var refined = Solve(first);
        Expect(refined.Length == 2 && refined.Sum(i => coverage[i].Length) == 9 &&
            refined.SelectMany(i => coverage[i]).Distinct().Count() == 5 && !sites[refined[0]].Intersects(sites[refined[1]]),
            "Body-width seeding and native-reach local refinement raise 4 to 9 bindings without overlapping or lowering the floor");

        CheckMoreSmallLayouts();
        CheckDenseSmallLayout();
        return;

        int[] Solve(int[] incumbent = null) => Layout.Select(coverage, ids, Array.Empty<int>(), 2, 4,
            (a, b) => sites[a].Intersects(sites[b]), i => i, incumbent: incumbent);

        void Probe(SurfacePose pose)
        {
            if (NV.Dot(pose.Forward, NV.UnitZ) < 0.99999f) return;
            if (!At(pose, 0f, 0f) && !At(pose, 1.90f, 0.72f) && !At(pose, 0f, -0.42f)) return;
            if (poses.Any(other => NV.DistanceSquared(other.Up, pose.Up) < 1e-12f)) return;
            var nativePose = new UnityEngine.Pose(Convert(pose.Up * 200f), Rotation(pose));
            var hits = samples.Where(s => MinerComponent.IsTargetVeinInRange(Convert(s.At200), nativePose, desc)).Select(s => s.Id).ToArray();
            if (hits.Length < 4) return;
            poses.Add(pose);
            coverage.Add(hits);
            sites.Add(Site(pose, hits));
        }

        static bool At(SurfacePose pose, float x, float z) => MathF.Abs(pose.Up.X * 200f - x) < 0.002f &&
            MathF.Abs(pose.Up.Z * 200f - z) < 0.002f;

        VerifiedSite Site(SurfacePose pose, int[] hits) => new(new PrebuildData
            { pos = Convert(pose.Up * 200f), rot = Rotation(pose) }, hits, desc);

        static ColliderData Box(NV at, NV ext) => new() { pos = Convert(at), ext = Convert(ext), q = UQ.identity,
            idType = (int)EColliderShape.Box << 24 | (int)EColliderUsage.Build << 29 };

        static UQ Rotation(SurfacePose pose)
        {
            var right = NV.Cross(pose.Up, pose.Forward);
            var q = NQ.CreateFromRotationMatrix(new NM(right.X, right.Y, right.Z, 0f,
                pose.Up.X, pose.Up.Y, pose.Up.Z, 0f, pose.Forward.X, pose.Forward.Y, pose.Forward.Z, 0f, 0f, 0f, 0f, 1f));
            return new UQ(q.X, q.Y, q.Z, q.W);
        }
    }

    private static void CheckDenseSmallLayout()
    {
        var targets = Enumerable.Range(0, 24).Select(i => Sphere((i < 12 ? -10 : 10) + i % 4, -4 + (i % 12) / 4)).ToArray();
        var dense = SmallDense.Generate(targets, NV.UnitZ, 3, default);
        Expect(dense.Length > 224 && dense.Length <= SmallDense.CandidateLimit && dense.Any(p => p.Up.X < -0.04f) &&
            dense.Any(p => p.Up.X > 0.04f), "Dense shortlist spans both lobes under a fixed native-probe budget");
        Expect(dense.Select(p => (p.Up, p.Forward)).SequenceEqual(SmallDense.Generate(targets, NV.UnitZ, 3, default)
            .Select(p => (p.Up, p.Forward))) && dense.All(p => MathF.Abs(NV.Dot(p.Up, p.Forward)) < 1e-4f),
            "Dense shortlist is deterministic and all headings are tangent");
        var fine = SmallDense.Refine(new SurfacePose(NV.UnitY, NV.UnitZ), 200f, 2f).ToArray();
        Expect(fine.Length == SmallDense.RefineLimit && fine.All(p => NV.Distance(p.Up, NV.UnitY) * 200f < SmallPlacement.MaxOffset),
            "Dense refinement covers tight neighborhoods without leaving the native survey bounds");
        try
        {
            SmallDense.Generate(targets, NV.UnitZ, 3, new System.Threading.CancellationToken(true));
            Expect(false, "Cancelled dense work must not generate poses");
        }
        catch (OperationCanceledException) { Expect(true, "Dense generation honors cancellation"); }
        var options = Enumerable.Range(0, 19).Select(_ => new[] { 1, 2, 3 }).ToArray();
        var fast = Layout.Select(options, new[] { 1, 2, 3 }, new[] { 2 }, PlacementRules.SmallLayoutSlots(24, false), 3, (_, _) => false, i => i);
        var packed = Layout.Select(options, new[] { 1, 2, 3 }, new[] { 2 }, PlacementRules.SmallLayoutSlots(24, true), 3, (_, _) => false, i => i,
            incumbent: fast, highDensity: true);
        Expect(fast.Length == 12 && packed.Length == 19 && packed.Distinct().Count() == packed.Length,
            "Dense mode can exceed the ordinary cap while counting repeats across distinct miners");
    }

    private static void CheckMoreSmallLayouts()
    {
        // 42 mutually exclusive pairs fill the 40-state beam at depth two. A pair with
        // a lower individual score leaves room for a third miner, but the old beam cuts it.
        const int crowded = 84;
        var heavy = Enumerable.Range(1, 6).ToArray();
        var light = Enumerable.Range(1, 5).ToArray();
        var options = Enumerable.Repeat(light, 3).Concat(Enumerable.Repeat(heavy, crowded)).ToArray();
        var coarse = Layout.Select(options.Take(3).ToArray(), heavy, Array.Empty<int>(), 3, 4, Conflict, i => i);
        var beam = Select(false);
        var restarted = Select(true);
        var warm = Select(false, coarse);
        Expect(Bindings(beam) == 12 && Bindings(restarted) == 15 && restarted.Length == 3,
            "A bounded conflict-aware restart escapes beam pruning with a better three-miner packing");
        Expect(Bindings(coarse) == 15 && Bindings(warm) == 15 && warm.SequenceEqual(coarse),
            "An enlarged candidate pool may prune the old winner; explicitly carrying the incumbent protects its score");
        Expect(restarted.SequenceEqual(Select(true)) && restarted.All(i => options[i].Length >= 4) &&
            restarted.All(a => restarted.All(b => a == b || !Conflict(a, b))),
            "Alternative starts are deterministic and obey the individual minimum, collision and slot constraints");
        Expect(Layout.Select(options, heavy, new[] { 6 }, 3, 4, Conflict, i => i, exploreSmall: true)
            .Any(i => options[i].Contains(6)), "A restart cannot win by dropping a mandatory node");
        Expect(Layout.Select(options, heavy, Array.Empty<int>(), 3, 6, Conflict, i => i, exploreSmall: true)
            .All(i => i >= 3), "Alternative starts cannot reintroduce below-threshold candidates");
        return;

        int[] Select(bool explore, int[] incumbent = null) => Layout.Select(options, heavy, Array.Empty<int>(), 3, 4,
            Conflict, i => i, exploreSmall: explore, incumbent: incumbent);
        int Bindings(int[] plan) => plan.Sum(i => options[i].Length);
        bool Conflict(int a, int b)
        {
            if (a < 3 && b < 3) return false;
            if (a < 3 || b < 3) return (Math.Max(a, b) - 3) % 2 == 0;
            return (a - 3) / 2 != (b - 3) / 2;
        }
    }
}
