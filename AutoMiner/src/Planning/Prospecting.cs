using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace AutoMiner.Planning;

internal readonly struct OreSample
{
    internal readonly int Id;
    internal readonly int Type;
    internal readonly Vector3 At200;
    internal readonly bool Target;

    internal OreSample(int id, int type, Vector3 at200, bool target)
    {
        Id = id;
        Type = type;
        At200 = at200;
        Target = target;
    }
}

internal readonly struct SurfacePose
{
    internal readonly Vector3 Up;
    internal readonly Vector3 Forward;

    internal SurfacePose(Vector3 up, Vector3 forward)
    {
        Up = up;
        Forward = forward;
    }
}

internal sealed class Prospect
{
    internal readonly SurfacePose Pose;
    internal readonly int[] EstimatedIds;
    internal readonly int TargetCount;

    internal Prospect(SurfacePose pose, int[] estimatedIds, int targetCount)
    {
        Pose = pose;
        EstimatedIds = estimatedIds;
        TargetCount = targetCount;
    }
}

internal static class Prospecting
{
    private const float Radius = 200f;
    private const float LargeOffset = 10f;
    private const float SmallOffset = 1.2f;
    private const float SmallReach = 7.75f;
    private const float SmallRearCos = 0.73f;
    private const float NormalizeEpsilon = 1e-5f;
    private const float CellWidth = 10f;
    private const int ResultLimit = 224;
    private const int DispersedSeeds = 26;
    private const int DirectionCount = 16;
    private const int RefineStarts = 36;
    private const int ExtraInspections = 128;
    private const int ExtraSlots = 16;

    internal static Prospect[] Generate(OreSample[] ores, int type, bool large, Vector3 aim,
        Vector3 heading, SurfacePose[] extra, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var search = new Search(ores, type, large, aim, heading, cancellation);
        return search.Run(extra);
    }

    internal static bool Contains(Vector3 pointAt200, SurfacePose pose, bool large) =>
        new Footprint(pose, large).Margin(pointAt200) >= 0f;

    // The same inclusive shape test is used for scoring and for reporting IDs.
    // The nonnegative value only measures clearance inside the shape; it never expands it.
    private readonly struct Footprint
    {
        internal readonly Vector3 Center;
        internal readonly float BoxRadius;
        private readonly SurfacePose pose;
        private readonly Vector3 right;
        private readonly bool large;

        internal Footprint(SurfacePose pose, bool large)
        {
            this.pose = pose;
            this.large = large;
            Center = pose.Up * Radius - pose.Forward * (large ? LargeOffset : SmallOffset);
            right = large ? Vector3.Cross(pose.Up, pose.Forward) : Vector3.Zero;
            BoxRadius = large ? 10.01f : 8.02f; // small bound > sqrt(2² + 7.75²)
        }

        internal float Margin(Vector3 point)
        {
            Vector3 delta = point - Center;
            if (large)
            {
                float lengthSquared = delta.LengthSquared();
                float across = MathF.Abs(Vector3.Dot(delta, right));
                float along = MathF.Abs(Vector3.Dot(delta, pose.Forward));
                if (!(lengthSquared <= 100f && across <= 6.25f && along <= 7.75f))
                    return -1f;
                return MathF.Min((100f - lengthSquared) / 100f,
                    MathF.Min((6.25f - across) / 6.25f, (7.75f - along) / 7.75f));
            }

            float axial = Vector3.Dot(delta, pose.Up);
            if (!(MathF.Abs(axial) <= 2f))
                return -1f;
            Vector3 tangent = delta - axial * pose.Up;
            float reach = tangent.Length();
            if (!(reach > NormalizeEpsilon && reach <= SmallReach))
                return -1f; // Normalizing a near-zero vector gives zero, outside the cone.
            float rearCos = Vector3.Dot(tangent / reach, -pose.Forward);
            if (!(rearCos >= SmallRearCos))
                return -1f;
            return MathF.Min((2f - MathF.Abs(axial)) / 2f,
                MathF.Min((SmallReach - reach) / SmallReach,
                    (rearCos - SmallRearCos) * (reach / SmallReach) / (1f - SmallRearCos)));
        }
    }

    private sealed class Search
    {
        private const int TargetSketchLimit = 96;
        private const int ForeignSketchLimit = 48;

        private readonly OreSample[] ores;
        private readonly bool large;
        private readonly CancellationToken cancellation;
        private readonly Vector3 heading;
        private readonly Dictionary<(int X, int Y, int Z), Bucket> grid = new();
        private readonly List<int> targets = new();
        private readonly List<Trial> trials = new();
        private readonly List<Trial> exactHints = new();
        private readonly Vector3 aim;
        private readonly Vector3 centerUp;
        private int ordinal;

        internal Search(OreSample[] ores, int type, bool large, Vector3 aim, Vector3 heading,
            CancellationToken cancellation)
        {
            this.ores = ores;
            this.large = large;
            this.cancellation = cancellation;
            this.heading = TryUnit(heading, out var unitHeading) ? unitHeading : Vector3.Zero;

            double x = 0, y = 0, z = 0;
            int first = -1;
            for (int i = 0; i < ores.Length; ++i)
            {
                if ((i & 127) == 0)
                    cancellation.ThrowIfCancellationRequested();
                OreSample ore = ores[i];
                float radiusSquared = ore.At200.LengthSquared();
                // No footprint on R=200 reaches outside this deliberately loose radial shell.
                if (!(radiusSquared >= 180f * 180f && radiusSquared <= 220f * 220f))
                    continue;
                var key = CellOf(ore.At200);
                if (!grid.TryGetValue(key, out var bucket))
                    grid.Add(key, bucket = new Bucket());
                if (ore.Type != type)
                {
                    bucket.Foreign.Add(i);
                    continue;
                }
                bucket.SameType.Add(i);
                if (!ore.Target)
                    continue;
                bucket.Targets.Add(i);
                targets.Add(i);
                x += ore.At200.X;
                y += ore.At200.Y;
                z += ore.At200.Z;
                if (first < 0 || CompareSamples(i, first) < 0)
                    first = i;
            }

            cancellation.ThrowIfCancellationRequested();
            aim = TryUnit(aim, out var unitAim) ? unitAim : Vector3.Zero;
            var sum = new Vector3((float)x, (float)y, (float)z);
            centerUp = TryUnit(sum, out var center) ? center
                : aim != Vector3.Zero ? aim
                : first >= 0 ? Vector3.Normalize(ores[first].At200) : Vector3.UnitY;
            this.aim = aim != Vector3.Zero ? aim : centerUp;
        }

        internal Prospect[] Run(SurfacePose[] extra)
        {
            if (targets.Count == 0)
                return Array.Empty<Prospect>();

            if (extra is not null)
                SampleHints(extra);
            SampleTargets();
            SeedClusterGrid();
            cancellation.ThrowIfCancellationRequested();
            trials.Sort(CompareTrials);

            var starts = new List<Trial>(RefineStarts);
            Fill(starts, RefineStarts, 4f, -2f);
            Fill(starts, RefineStarts, 1.8f, 0.60f);
            foreach (Trial start in starts)
                Refine(start);

            cancellation.ThrowIfCancellationRequested();
            trials.Sort(CompareTrials);
            var selected = new List<Trial>(ResultLimit);
            foreach (Trial hint in exactHints)
            {
                if (!Near(hint, selected, 0.12f, 0.9994f))
                    selected.Add(hint);
            }

            // First cover distinct places, then different sets of target IDs, then different headings.
            // Do not stop on full coverage: sampling the other side can still help native placement.
            Fill(selected, 72, large ? 4.2f : 3.2f, -2f);
            Fill(selected, 128, 0.45f, 0.9903f, differentCoverage: true);
            Fill(selected, 192, 1.55f, 0.8192f);
            Fill(selected, ResultLimit, 0.45f, 0.9903f);
            var results = new List<Result>(selected.Count);
            foreach (Trial trial in selected)
            {
                var result = Materialize(trial.Pose);
                if (result.TargetCount > 0 || trial.KeepHint)
                    results.Add(new Result(result, CountForeign(trial.Pose), trial));
            }
            // Other ore types may affect priority, but cannot change which poses survive.
            results.Sort(CompareResults);
            var output = new Prospect[results.Count];
            for (int i = 0; i < output.Length; ++i)
                output[i] = results[i].Prospect;
            cancellation.ThrowIfCancellationRequested();
            return output;
        }

        // Dense tangent-plane grid over a merged cluster. Generic seeds can miss
        // the pose that covers the whole cluster with one machine.
        private void SeedClusterGrid()
        {
            if (!large || targets.Count < 2) return;
            Vector3 up = centerUp;
            Vector3 tx = Vector3.Cross(up, Vector3.UnitY);
            if (tx.LengthSquared() < 0.01f) tx = Vector3.Cross(up, Vector3.UnitX);
            if (tx.LengthSquared() < NormalizeEpsilon) return;
            tx = Vector3.Normalize(tx);
            Vector3 ty = Vector3.Normalize(Vector3.Cross(up, tx));
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            foreach (int i in targets)
            {
                Vector3 delta = ores[i].At200 - up * Radius;
                float x = Vector3.Dot(delta, tx);
                float y = Vector3.Dot(delta, ty);
                minX = MathF.Min(minX, x); maxX = MathF.Max(maxX, x);
                minY = MathF.Min(minY, y); maxY = MathF.Max(maxY, y);
            }
            float span = MathF.Max(maxX - minX, maxY - minY);
            float step = MathF.Max(1.5f, span / 14f);
            if (((maxX - minX) / step + 1f) * ((maxY - minY) / step + 1f) > 160f) step = span / 12f + 0.01f;
            for (float x = minX; x <= maxX + 0.01f; x += step)
            for (float y = minY; y <= maxY + 0.01f; y += step)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!TryUnit(up * Radius + tx * x + ty * y, out Vector3 seedUp)) continue;
                Vector3 forward = TangentOrDefault(seedUp, heading);
                for (int k = 0; k < 8; ++k)
                    Probe(new SurfacePose(seedUp, Rotate(seedUp, forward, k * (MathF.PI * 0.25f))));
            }
        }

        private void SampleHints(SurfacePose[] extra)        {
            int count = Math.Min(extra.Length, ExtraInspections);
            for (int k = 0; k < count && exactHints.Count < ExtraSlots; ++k)
            {
                cancellation.ThrowIfCancellationRequested();
                int i = count == 1 ? 0 : (int)((long)k * (extra.Length - 1) / (count - 1));
                if (!TryHint(extra[i], out var pose))
                    continue;
                if (Near(pose, exactHints, 0.12f, 0.9994f))
                    continue;
                Trial exact = Score(pose, keepHint: true);
                if (exact.TargetCount == 0 && (!large || !HitsTarget(pose, large: false)))
                    continue;

                // Preserve a relevant old small position even when the new footprint misses there.
                exactHints.Add(exact);
                var basePose = large ? Nudge(pose, LargeOffset - SmallOffset, 0f, 0f) : pose;
                Probe(basePose);
                for (int side = -1; side <= 1; ++side)
                {
                    Probe(Nudge(basePose, -1.5f, side * 1.4f, 0f));
                    Probe(Nudge(basePose, 1.5f, side * 1.4f, 0f));
                }
                Probe(Nudge(basePose, 0f, 0f, -0.20f));
                Probe(Nudge(basePose, 0f, 0f, 0.20f));
            }
        }

        private bool HitsTarget(SurfacePose pose, bool large)
        {
            var footprint = new Footprint(pose, large);
            var cells = new Nearby(grid, footprint);
            int inspected = 0;
            while (cells.MoveNext(out var bucket))
            {
                foreach (int index in bucket.Targets)
                {
                    if ((inspected++ & 127) == 0)
                        cancellation.ThrowIfCancellationRequested();
                    if (footprint.Margin(ores[index].At200) >= 0f)
                        return true;
                }
            }
            return false;
        }

        private void SampleTargets()
        {
            SampleSeed(centerUp, Vector3.Zero);

            // Farthest-first picks points along long or disconnected stretches. Each chosen point
            // also supplies a two-point seed with a nearby partner at a useful footprint scale.
            var nearest = new float[targets.Count];
            Vector3 center = centerUp * Radius;
            for (int j = 0; j < targets.Count; ++j)
            {
                if ((j & 127) == 0)
                    cancellation.ThrowIfCancellationRequested();
                nearest[j] = Vector3.DistanceSquared(center, ores[targets[j]].At200);
            }
            for (int n = 0; n < DispersedSeeds; ++n)
            {
                int furthest = -1;
                float distance = 1.7f * 1.7f;
                for (int j = 0; j < targets.Count; ++j)
                {
                    if ((j & 127) == 0)
                        cancellation.ThrowIfCancellationRequested();
                    if (nearest[j] > distance || (nearest[j] == distance && furthest >= 0
                        && CompareSamples(targets[j], targets[furthest]) < 0))
                    {
                        distance = nearest[j];
                        furthest = j;
                    }
                }
                if (furthest < 0)
                    break;

                Vector3 point = ores[targets[furthest]].At200;
                int partner = -1;
                float pairError = float.PositiveInfinity;
                float preferredLength = large ? 6f : 4f;
                for (int j = 0; j < targets.Count; ++j)
                {
                    if ((j & 127) == 0)
                        cancellation.ThrowIfCancellationRequested();
                    float separation = Vector3.DistanceSquared(point, ores[targets[j]].At200);
                    nearest[j] = MathF.Min(nearest[j], separation);
                    if (separation < 2.25f || separation > 100f)
                        continue;
                    float error = MathF.Abs(MathF.Sqrt(separation) - preferredLength);
                    if (error < pairError || (error == pairError && partner >= 0
                        && CompareSamples(targets[j], targets[partner]) < 0))
                    {
                        pairError = error;
                        partner = j;
                    }
                }

                Vector3 up = Vector3.Normalize(point);
                SampleSeed(up, Vector3.Zero);
                if (partner >= 0)
                {
                    Vector3 other = ores[targets[partner]].At200;
                    if (TryUnit(up + Vector3.Normalize(other), out var mid))
                        SampleSeed(mid, other - point);
                }
            }
        }

        private void SampleSeed(Vector3 up, Vector3 pairAxis)
        {
            Vector3 forward = TangentOrDefault(up, heading);
            for (int i = 0; i < DirectionCount; ++i)
            {
                float angle = i * (2f * MathF.PI / DirectionCount);
                SampleBearing(new SurfacePose(up, Rotate(up, forward, angle)));
            }
            if (TryUnit(Project(up, pairAxis), out var axis))
            {
                SampleBearing(new SurfacePose(up, axis));
                SampleBearing(new SurfacePose(up, -axis));
            }
        }

        private void SampleBearing(SurfacePose seed)
        {
            if (large)
            {
                SampleFan(seed, 6.1f, 2.2f);
                SampleFan(seed, 10f, 2.8f);
                SampleFan(seed, 13.9f, 2.4f);
            }
            else
            {
                SampleFan(seed, 2.45f, 0.75f);
                SampleFan(seed, 4.65f, 1.75f);
                SampleFan(seed, 7.25f, 2.45f);
            }
        }

        private void SampleFan(SurfacePose seed, float retreat, float side)
        {
            Probe(Nudge(seed, retreat, 0f, 0f));
            Probe(Nudge(seed, retreat, -side, 0f));
            Probe(Nudge(seed, retreat, side, 0f));
        }

        private void Refine(Trial start)
        {
            Trial best = start;
            float shift = 1.2f;
            float yaw = 0.17f;
            for (int pass = 0; pass < 3; ++pass)
            {
                SurfacePose here = best.Pose;
                for (int a = -1; a <= 1; ++a)
                for (int b = -1; b <= 1; ++b)
                {
                    if (a == 0 && b == 0)
                        continue;
                    float delta = a != 0 && b != 0 ? shift * 0.7071068f : shift;
                    Improve(Nudge(here, a * delta, b * delta, 0f), ref best);
                }
                Improve(Nudge(here, 0f, 0f, -yaw), ref best);
                Improve(Nudge(here, 0f, 0f, yaw), ref best);
                shift *= 0.5f;
                yaw *= 0.5f;
            }
        }

        private void Improve(SurfacePose pose, ref Trial best)
        {
            var trial = Probe(pose);
            if (CompareTrials(trial, best) < 0)
                best = trial;
        }

        private Trial Probe(SurfacePose pose)
        {
            Trial trial = Score(pose, keepHint: false);
            if (trial.TargetCount > 0)
                trials.Add(trial);
            return trial;
        }

        private Trial Score(SurfacePose pose, bool keepHint)
        {
            cancellation.ThrowIfCancellationRequested();
            var footprint = new Footprint(pose, large);
            var cells = new Nearby(grid, footprint);
            int count = 0, clearance = 0;
            uint coverage = 0;
            while (cells.MoveNext(out var bucket))
            {
                // Cap dense cells for the search. Final IDs are measured without this subsampling.
                List<int> indices = bucket.Targets;
                int checks = Math.Min(indices.Count, TargetSketchLimit);
                for (int n = 0; n < checks; ++n)
                {
                    int i = indices[(int)((long)n * indices.Count / checks)];
                    float margin = footprint.Margin(ores[i].At200);
                    if (margin < 0f)
                        continue;
                    ++count;
                    clearance += (int)(margin * 4096f);
                    coverage ^= MixId(ores[i].Id);
                }
            }
            return new Trial(pose, count, clearance, coverage,
                Vector3.DistanceSquared(pose.Up, aim), Vector3.Dot(pose.Forward, heading), ordinal++, keepHint);
        }

        private int CountForeign(SurfacePose pose)
        {
            var footprint = new Footprint(pose, large);
            var cells = new Nearby(grid, footprint);
            int count = 0;
            while (cells.MoveNext(out var bucket))
            {
                List<int> indices = bucket.Foreign;
                int checks = Math.Min(indices.Count, ForeignSketchLimit);
                for (int n = 0; n < checks; ++n)
                {
                    int i = indices[(int)((long)n * indices.Count / checks)];
                    if (footprint.Margin(ores[i].At200) >= 0f)
                        ++count;
                }
            }
            return count;
        }

        private Prospect Materialize(SurfacePose pose)
        {
            cancellation.ThrowIfCancellationRequested();
            var footprint = new Footprint(pose, large);
            var cells = new Nearby(grid, footprint);
            var ids = new HashSet<int>();
            var targetIds = new HashSet<int>();
            int inspected = 0;
            while (cells.MoveNext(out var bucket))
            {
                foreach (int i in bucket.SameType)
                {
                    if ((inspected++ & 127) == 0)
                        cancellation.ThrowIfCancellationRequested();
                    var ore = ores[i];
                    if (footprint.Margin(ore.At200) < 0f)
                        continue;
                    ids.Add(ore.Id);
                    if (ore.Target)
                        targetIds.Add(ore.Id);
                }
            }
            var result = new int[ids.Count];
            ids.CopyTo(result);
            Array.Sort(result);
            cancellation.ThrowIfCancellationRequested();
            return new Prospect(pose, result, targetIds.Count);
        }

        private void Fill(List<Trial> selected, int limit, float metres, float headingDot,
            bool differentCoverage = false)
        {
            var known = differentCoverage ? new HashSet<(int, uint)>() : null;
            if (known is not null)
            {
                foreach (Trial item in selected)
                    known.Add((item.TargetCount, item.Coverage));
            }
            for (int i = 0; i < trials.Count && selected.Count < limit; ++i)
            {
                if ((i & 31) == 0)
                    cancellation.ThrowIfCancellationRequested();
                Trial trial = trials[i];
                var key = (trial.TargetCount, trial.Coverage);
                if ((known is not null && known.Contains(key)) || Near(trial, selected, metres, headingDot))
                    continue;
                selected.Add(trial);
                known?.Add(key);
            }
        }

        private int CompareSamples(int a, int b)
        {
            OreSample left = ores[a], right = ores[b];
            int cmp = left.Id.CompareTo(right.Id);
            if (cmp != 0) return cmp;
            cmp = left.At200.X.CompareTo(right.At200.X);
            if (cmp != 0) return cmp;
            cmp = left.At200.Y.CompareTo(right.At200.Y);
            return cmp != 0 ? cmp : left.At200.Z.CompareTo(right.At200.Z);
        }
    }

    private sealed class Bucket
    {
        internal readonly List<int> SameType = new();
        internal readonly List<int> Targets = new();
        internal readonly List<int> Foreign = new();
    }

    private struct Nearby
    {
        private readonly Dictionary<(int X, int Y, int Z), Bucket> grid;
        private readonly (int X, int Y, int Z) min, max;
        private int x, y, z;

        internal Nearby(Dictionary<(int X, int Y, int Z), Bucket> grid, Footprint footprint)
        {
            this.grid = grid;
            var r = new Vector3(footprint.BoxRadius);
            min = CellOf(footprint.Center - r);
            max = CellOf(footprint.Center + r);
            (x, y, z) = min;
        }

        internal bool MoveNext(out Bucket bucket)
        {
            while (x <= max.X)
            {
                var key = (x, y, z);
                if (++z > max.Z)
                {
                    z = min.Z;
                    if (++y > max.Y)
                    {
                        y = min.Y;
                        ++x;
                    }
                }
                if (grid.TryGetValue(key, out var found))
                {
                    bucket = found;
                    return true;
                }
            }
            bucket = null!;
            return false;
        }
    }

    private readonly struct Trial
    {
        internal readonly SurfacePose Pose;
        internal readonly int TargetCount, Clearance, Ordinal;
        internal readonly uint Coverage;
        internal readonly float AimDistance, HeadingFit;
        internal readonly bool KeepHint;

        internal Trial(SurfacePose pose, int targetCount, int clearance, uint coverage,
            float aimDistance, float headingFit, int ordinal, bool keepHint)
        {
            Pose = pose;
            TargetCount = targetCount;
            Clearance = clearance;
            Coverage = coverage;
            AimDistance = aimDistance;
            HeadingFit = headingFit;
            Ordinal = ordinal;
            KeepHint = keepHint;
        }
    }

    private readonly struct Result
    {
        internal readonly Prospect Prospect;
        internal readonly int Foreign;
        internal readonly Trial Trial;

        internal Result(Prospect prospect, int foreign, Trial trial)
        {
            Prospect = prospect;
            Foreign = foreign;
            Trial = trial;
        }
    }

    private static int CompareResults(Result a, Result b)
    {
        int cmp = b.Prospect.TargetCount.CompareTo(a.Prospect.TargetCount);
        if (cmp != 0) return cmp;
        cmp = a.Foreign.CompareTo(b.Foreign);
        return cmp != 0 ? cmp : CompareTrials(a.Trial, b.Trial);
    }

    private static int CompareTrials(Trial a, Trial b)
    {
        int cmp = b.TargetCount.CompareTo(a.TargetCount);
        if (cmp != 0) return cmp;
        cmp = b.Clearance.CompareTo(a.Clearance);
        if (cmp != 0) return cmp;
        cmp = a.AimDistance.CompareTo(b.AimDistance);
        if (cmp != 0) return cmp;
        cmp = b.HeadingFit.CompareTo(a.HeadingFit);
        return cmp != 0 ? cmp : a.Ordinal.CompareTo(b.Ordinal);
    }

    private static bool Near(Trial trial, List<Trial> list, float metres, float headingDot) =>
        Near(trial.Pose, list, metres, headingDot);

    private static bool Near(SurfacePose pose, List<Trial> list, float metres, float headingDot)
    {
        float distanceSquared = (metres / Radius) * (metres / Radius);
        foreach (Trial kept in list)
        {
            SurfacePose other = kept.Pose;
            if (Vector3.DistanceSquared(pose.Up, other.Up) < distanceSquared
                && Vector3.Dot(pose.Forward, other.Forward) >= headingDot)
                return true;
        }
        return false;
    }

    private static uint MixId(int id)
    {
        unchecked
        {
            uint x = (uint)id + 0x9e3779b9u;
            x = (x ^ (x >> 16)) * 0x7feb352du;
            x = (x ^ (x >> 15)) * 0x846ca68bu;
            return x ^ (x >> 16);
        }
    }

    private static (int X, int Y, int Z) CellOf(Vector3 p) =>
        ((int)MathF.Floor(p.X / CellWidth), (int)MathF.Floor(p.Y / CellWidth),
            (int)MathF.Floor(p.Z / CellWidth));

    private static SurfacePose Nudge(SurfacePose pose, float along, float across, float yaw)
    {
        Vector3 up = pose.Up;
        if (along != 0f || across != 0f)
        {
            // Retract metres in the tangent plane back onto the sphere, not onto a grid.
            Vector3 right = Vector3.Cross(pose.Up, pose.Forward);
            up = Vector3.Normalize(pose.Up * Radius + along * pose.Forward + across * right);
        }
        Vector3 forward = TangentOrDefault(up, pose.Forward);
        return new SurfacePose(up, yaw == 0f ? forward : Rotate(up, forward, yaw));
    }

    private static Vector3 Rotate(Vector3 up, Vector3 forward, float angle) =>
        TangentOrDefault(up, forward * MathF.Cos(angle) + Vector3.Cross(up, forward) * MathF.Sin(angle));

    private static Vector3 Project(Vector3 up, Vector3 direction) =>
        direction - up * Vector3.Dot(up, direction);

    private static Vector3 TangentOrDefault(Vector3 up, Vector3 direction)
    {
        if (TryUnit(Project(up, direction), out var tangent))
            return tangent;
        Vector3 axis = MathF.Abs(up.X) <= MathF.Abs(up.Y) && MathF.Abs(up.X) <= MathF.Abs(up.Z)
            ? Vector3.UnitX : MathF.Abs(up.Y) <= MathF.Abs(up.Z) ? Vector3.UnitY : Vector3.UnitZ;
        return Vector3.Normalize(Project(up, axis));
    }

    private static bool TryHint(SurfacePose supplied, out SurfacePose pose)
    {
        if (MathF.Abs(supplied.Up.LengthSquared() - 1f) < 0.0001f
            && MathF.Abs(supplied.Forward.LengthSquared() - 1f) < 0.0001f
            && MathF.Abs(Vector3.Dot(supplied.Up, supplied.Forward)) < 0.0001f)
        {
            pose = supplied; // Keep exact values for comparing the old placement.
            return true;
        }
        if (TryUnit(supplied.Up, out var up) && TryUnit(Project(up, supplied.Forward), out var forward))
        {
            pose = new SurfacePose(up, forward);
            return true;
        }
        pose = default;
        return false;
    }

    private static bool TryUnit(Vector3 v, out Vector3 unit)
    {
        float square = v.LengthSquared();
        if (square > NormalizeEpsilon * NormalizeEpsilon && !float.IsInfinity(square))
        {
            unit = v / MathF.Sqrt(square);
            return true;
        }
        unit = Vector3.Zero;
        return false;
    }
}
