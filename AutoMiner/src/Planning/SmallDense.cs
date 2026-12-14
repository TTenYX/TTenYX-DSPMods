using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace AutoMiner.Planning;

// Detached pose proposals: approximate geometry only guides the native checks.
internal static class SmallDense
{
    internal const int CandidateLimit = 960;
    internal const int RefineLimit = 56;
    private const float Radius = 200f;
    private const float Step = 0.65f;
    private const float Pad = 9.4f;
    private const float CellWidth = 10f;
    private const int DirectionCount = 24;
    private const int GridLimit = 4096;
    private const int CellSketch = 96;
    private const float FineTurn = MathF.PI / 48f;
    private static readonly Vector2[] Directions = MakeDirections();

    // Target-only positions in the same R=200 space as Prospecting. Heading
    // orients the grid and its 24 bearings; zero heading is also supported.
    internal static SurfacePose[] Generate(Vector3[] positionsAt200, Vector3 heading, int minimum,
        CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        minimum = Math.Max(1, minimum);
        if (positionsAt200.Length < minimum) return Array.Empty<SurfacePose>();
        return new Search(heading, minimum, cancellation).Run(positionsAt200);
    }

    private sealed class Search
    {
        private readonly Vector3 heading;
        private readonly int minimum;
        private readonly CancellationToken cancellation;
        private readonly Dictionary<(int, int, int), List<Vector3>> cells = new();
        private readonly List<Trial> trials = new();
        private readonly int[] exact = new int[DirectionCount];
        private readonly int[] soft = new int[DirectionCount];
        private readonly float[] clearance = new float[DirectionCount];

        internal Search(Vector3 heading, int minimum, CancellationToken cancellation)
        {
            this.heading = heading;
            this.minimum = minimum;
            this.cancellation = cancellation;
        }

        internal SurfacePose[] Run(Vector3[] positions)
        {
            var points = new List<Vector3>(positions.Length);
            var sum = Vector3.Zero;
            foreach (var point in positions)
            {
                cancellation.ThrowIfCancellationRequested();
                var squared = point.LengthSquared();
                if (!(squared >= 180f * 180f && squared <= 220f * 220f)) continue;
                points.Add(point);
                sum += point;
                var key = Cell(point, CellWidth);
                if (!cells.TryGetValue(key, out var bucket)) cells.Add(key, bucket = new List<Vector3>());
                bucket.Add(point);
            }
            if (points.Count < minimum) return Array.Empty<SurfacePose>();
            var up = sum.LengthSquared() > 1e-4f ? Vector3.Normalize(sum) : Vector3.Normalize(points[0]);
            Sample(points, up);

            cancellation.ThrowIfCancellationRequested();
            trials.Sort(Compare);
            var selected = new List<SurfacePose>(Math.Min(CandidateLimit, trials.Count));
            var used = new bool[trials.Count];
            // Wide coverage first, then different bearings and finer poses.
            Spread(selected, used, 96, 3.7f, -2f);
            Spread(selected, used, 336, 2.6f, 0.867f);
            Spread(selected, used, 704, 1.35f, 0.924f);
            Spread(selected, used, CandidateLimit, 0.62f, 0.991f);
            cancellation.ThrowIfCancellationRequested();
            return selected.ToArray();
        }

        private void Sample(List<Vector3> points, Vector3 up)
        {
            var frame = new Frame(up, heading);
            var bounds = new Bounds();
            var local = true;
            foreach (var point in points)
            {
                cancellation.ThrowIfCancellationRequested();
                if (Vector3.Dot(up, point) < 0.75f * point.Length()) { local = false; break; }
                bounds.Include(frame.Project(point));
            }
            if (local) { SampleGrid(frame, bounds, GridLimit); return; }

            // A far-flung cluster may not fit one tangent chart. Share the same
            // grid budget among the occupied cube faces and rank them together.
            var frames = new[] { new Frame(Vector3.UnitX, heading), new Frame(-Vector3.UnitX, heading),
                new Frame(Vector3.UnitY, heading), new Frame(-Vector3.UnitY, heading),
                new Frame(Vector3.UnitZ, heading), new Frame(-Vector3.UnitZ, heading) };
            var regions = new Bounds[frames.Length];
            var populated = 0;
            foreach (var point in points)
            {
                cancellation.ThrowIfCancellationRequested();
                var face = Face(point);
                if (!regions[face].HasPoints) ++populated;
                regions[face].Include(frames[face].Project(point));
            }
            for (var i = 0; i < frames.Length; ++i)
                if (regions[i].HasPoints) SampleGrid(frames[i], regions[i], GridLimit / populated);
        }

        private void SampleGrid(Frame chart, Bounds region, int limit)
        {
            var min = region.Min - new Vector2(Pad);
            var span = region.Max - region.Min + new Vector2(2f * Pad);
            var step = Step;
            int nx, ny;
            do
            {
                // Even subdivision counts always include the middle of the chart.
                nx = 2 * (int)MathF.Ceiling(span.X / (2f * step));
                ny = 2 * (int)MathF.Ceiling(span.Y / (2f * step));
                if ((nx + 1) * (ny + 1) <= limit) break;
                step *= 1.15f;
            } while (true);
            for (var y = 0; y <= ny; ++y)
            for (var x = 0; x <= nx; ++x)
            {
                cancellation.ThrowIfCancellationRequested();
                var up = chart.Unproject(min.X + x * (span.X / nx), min.Y + y * (span.Y / ny));
                Score(up, Tangent(up, chart.X));
            }
        }

        private void Score(Vector3 up, Vector3 xAxis)
        {
            var yAxis = Vector3.Cross(up, xAxis);
            var origin = Radius * up;
            var lo = Cell(origin - new Vector3(CellWidth), CellWidth);
            var hi = Cell(origin + new Vector3(CellWidth), CellWidth);
            Array.Clear(exact, 0, DirectionCount);
            Array.Clear(soft, 0, DirectionCount);
            Array.Clear(clearance, 0, DirectionCount);
            for (var x = lo.X; x <= hi.X; ++x)
            for (var y = lo.Y; y <= hi.Y; ++y)
            for (var z = lo.Z; z <= hi.Z; ++z)
            {
                if (!cells.TryGetValue((x, y, z), out var bucket)) continue;
                var samples = Math.Min(bucket.Count, CellSketch);
                for (var i = 0; i < samples; ++i)
                {
                    var delta = bucket[(int)((long)i * bucket.Count / samples)] - origin;
                    if (delta.LengthSquared() > CellWidth * CellWidth) continue;
                    var height = MathF.Abs(Vector3.Dot(up, delta));
                    if (height > 2.35f) continue;
                    var along = Vector3.Dot(xAxis, delta);
                    var side = Vector3.Dot(yAxis, delta);
                    var tangentSquared = along * along + side * side;
                    for (var k = 0; k < DirectionCount; ++k)
                    {
                        var bearing = Directions[k];
                        var projected = along * bearing.X + side * bearing.Y;
                        var rear = -projected - 1.2f;
                        var reachSquared = tangentSquared + 2.4f * projected + 1.44f;
                        // Squared cone test; share the tangent projection across all bearings.
                        var edge = rear * rear - (0.73f * 0.73f) * reachSquared;
                        if (height <= 2f && rear > 0f && reachSquared > 1e-8f &&
                            reachSquared <= 7.75f * 7.75f && edge >= 0f)
                        {
                            ++exact[k];
                            ++soft[k];
                            clearance[k] += MathF.Min(edge, (7.75f * 7.75f - reachSquared) * 0.35f);
                        }
                        else
                        {
                            // Keep near-boundary hints since the live pose and height can differ.
                            var eased = rear + 0.25f;
                            if (eased > 0f && reachSquared <= 8.1f * 8.1f &&
                                eased * eased >= (0.68f * 0.68f) * reachSquared) ++soft[k];
                        }
                    }
                }
            }
            for (var k = 0; k < DirectionCount; ++k)
            {
                if (soft[k] < minimum) continue;
                var bearing = Directions[k];
                var pose = new SurfacePose(up, Vector3.Normalize(bearing.X * xAxis + bearing.Y * yAxis));
                trials.Add(new Trial(pose, exact[k], soft[k], clearance[k], trials.Count));
            }
        }

        private void Spread(List<SurfacePose> selected, bool[] used, int limit, float distance, float headingDot)
        {
            var neighbors = new Dictionary<(int, int, int), List<SurfacePose>>();
            foreach (var pose in selected) Register(pose, Cell(pose.Up * Radius, distance));
            var squared = distance * distance / (Radius * Radius);
            for (var i = 0; i < trials.Count && selected.Count < limit; ++i)
            {
                if ((i & 63) == 0) cancellation.ThrowIfCancellationRequested();
                if (used[i]) continue;
                var pose = trials[i].Pose;
                var key = Cell(pose.Up * Radius, distance);
                if (Near(pose, key)) continue;
                used[i] = true;
                selected.Add(pose);
                Register(pose, key);
            }

            bool Near(SurfacePose pose, (int X, int Y, int Z) key)
            {
                for (var x = key.X - 1; x <= key.X + 1; ++x)
                for (var y = key.Y - 1; y <= key.Y + 1; ++y)
                for (var z = key.Z - 1; z <= key.Z + 1; ++z)
                {
                    if (!neighbors.TryGetValue((x, y, z), out var bucket)) continue;
                    foreach (var other in bucket)
                        if (Vector3.DistanceSquared(pose.Up, other.Up) < squared &&
                            Vector3.Dot(pose.Forward, other.Forward) > headingDot) return true;
                }
                return false;
            }

            void Register(SurfacePose pose, (int, int, int) key)
            {
                if (!neighbors.TryGetValue(key, out var bucket)) neighbors.Add(key, bucket = new List<SurfacePose>());
                bucket.Add(pose);
            }
        }
    }

    // Fine translation/yaw and staggered neighbors around a native seed.
    // Radius and body width here are actual world metres, not R=200 units.
    internal static IEnumerable<SurfacePose> Refine(SurfacePose seed, float radius, float bodyWidth)
    {
        if (!(radius > 0f) || !float.IsFinite(radius)) yield break;
        var right = Vector3.Cross(seed.Up, seed.Forward);
        for (var yaw = -3; yaw <= 3; ++yaw)
            if (yaw != 0) yield return At(0f, 0f, yaw);
        for (var x = -1; x <= 1; ++x)
        for (var y = -1; y <= 1; ++y)
        {
            if (x == 0 && y == 0) continue;
            var step = x != 0 && y != 0 ? 0.24f : 0.34f;
            for (var yaw = -1; yaw <= 1; ++yaw) yield return At(x * step, y * step, yaw);
        }
        if (!(bodyWidth > 0f && bodyWidth <= 7f)) yield break;
        for (var side = -1; side <= 1; side += 2)
        {
            for (var gap = 0; gap < 3; ++gap)
            for (var stagger = -1; stagger <= 1; ++stagger)
                yield return At(side * (bodyWidth + 0.03f + gap * 0.23f), stagger * 0.68f, 0);
            for (var sign = -1; sign <= 1; sign += 2)
            for (var yaw = -2; yaw <= 2; yaw += 4)
                yield return At(side * (bodyWidth + 0.18f), sign * 0.37f, yaw);
        }

        SurfacePose At(float across, float along, int yaw)
        {
            var up = Vector3.Normalize(radius * seed.Up + across * right + along * seed.Forward);
            var forward = Tangent(up, seed.Forward);
            if (yaw != 0)
                forward = MathF.Cos(yaw * FineTurn) * forward + MathF.Sin(yaw * FineTurn) * Vector3.Cross(up, forward);
            return new SurfacePose(up, forward);
        }
    }

    private static Vector3 Tangent(Vector3 up, Vector3 heading)
    {
        var tangent = heading - up * Vector3.Dot(up, heading);
        var length = tangent.LengthSquared();
        if (length > 1e-8f && float.IsFinite(length)) return tangent / MathF.Sqrt(length);
        var reference = MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        return Vector3.Normalize(Vector3.Cross(up, reference));
    }

    private static (int X, int Y, int Z) Cell(Vector3 point, float width) =>
        ((int)MathF.Floor(point.X / width), (int)MathF.Floor(point.Y / width), (int)MathF.Floor(point.Z / width));

    private static int Face(Vector3 point)
    {
        var x = MathF.Abs(point.X);
        var y = MathF.Abs(point.Y);
        var z = MathF.Abs(point.Z);
        return x >= y && x >= z ? (point.X >= 0f ? 0 : 1)
            : y >= z ? (point.Y >= 0f ? 2 : 3) : (point.Z >= 0f ? 4 : 5);
    }

    private static Vector2[] MakeDirections()
    {
        var result = new Vector2[DirectionCount];
        for (var i = 0; i < result.Length; ++i)
        {
            var angle = i * (2f * MathF.PI / DirectionCount);
            result[i] = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        }
        return result;
    }

    private static int Compare(Trial a, Trial b)
    {
        var order = b.Exact.CompareTo(a.Exact);
        if (order == 0) order = b.Soft.CompareTo(a.Soft);
        if (order == 0) order = b.Clearance.CompareTo(a.Clearance);
        return order != 0 ? order : a.Ordinal.CompareTo(b.Ordinal);
    }

    private readonly struct Trial
    {
        internal readonly SurfacePose Pose;
        internal readonly int Exact, Soft, Ordinal;
        internal readonly float Clearance;

        internal Trial(SurfacePose pose, int exact, int soft, float clearance, int ordinal)
        {
            Pose = pose;
            Exact = exact;
            Soft = soft;
            Clearance = clearance;
            Ordinal = ordinal;
        }
    }

    private readonly struct Frame
    {
        internal readonly Vector3 Up, X, Y;

        internal Frame(Vector3 up, Vector3 heading)
        {
            Up = up;
            X = Tangent(up, heading);
            Y = Vector3.Cross(Up, X);
        }

        internal Vector2 Project(Vector3 point) => Radius / Vector3.Dot(Up, point) *
            new Vector2(Vector3.Dot(point, X), Vector3.Dot(point, Y));

        internal Vector3 Unproject(float x, float y) => Vector3.Normalize(Radius * Up + x * X + y * Y);
    }

    private struct Bounds
    {
        internal bool HasPoints;
        internal Vector2 Min, Max;

        internal void Include(Vector2 point)
        {
            Min = HasPoints ? Vector2.Min(Min, point) : point;
            Max = HasPoints ? Vector2.Max(Max, point) : point;
            HasPoints = true;
        }
    }
}
