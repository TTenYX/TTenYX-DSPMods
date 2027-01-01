using System;
using UnityEngine;

namespace AutoMiner;

// The marker map is an orthographic local chart, not a gnomonic tangent-plane projection.
internal readonly struct DepositProjection
{
    internal DepositProjection(Vector3 up, Vector3 east, Vector3 north, float radius) =>
        (Up, East, North, Radius) = (up, east, north, radius);

    internal readonly Vector3 Up, East, North;
    internal readonly float Radius;

    internal bool IsValid => Radius > 0f && !float.IsInfinity(Radius) &&
        IsUnit(Up) && IsUnit(East) && IsUnit(North) && IsPerpendicular(Up, East) &&
        IsPerpendicular(Up, North) && IsPerpendicular(East, North);

    private static bool IsUnit(Vector3 v) => Math.Abs(v.sqrMagnitude - 1f) < 0.002f;
    private static bool IsPerpendicular(Vector3 a, Vector3 b) => Math.Abs(Vector3.Dot(a, b)) < 0.002f;

    internal Vector2 Project(Vector3 position)
    {
        var square = position.sqrMagnitude;
        if (!(square > 1e-6f) || float.IsInfinity(square)) return Vector2.zero;
        return ProjectDirection(position / Mathf.Sqrt(square));
    }

    internal Vector2 ProjectDirection(Vector3 direction)
    {
        var offset = (direction - Up) * Radius;
        return new Vector2(Vector3.Dot(offset, East), Vector3.Dot(offset, North));
    }
}

internal static class DepositRangeContour
{
    // The original predicate normalizes both positions to this reference sphere.
    private const float NativeRadius = 200f;
    private const int RayCount = 128, RefineSteps = 15;
    // Maximum chordal distance between any two allowed points: 20m for a large
    // miner (both within the same 10m ball); less than 17m for a small miner
    // (both within the 7.75m tangent disc and the +/-2m height slab).
    private const float RayLimit = 24f;
    private const float BoundaryInset = 0.003f;
    private static readonly Vector2[] Rays = MakeRays();

    internal static Vector2[] Build(DepositRow row, DepositMiner miner)
    {
        if (!HasModelAndChart(row.Projection, miner)) return Array.Empty<Vector2>();
        // Instance model wins over the default ItemProto model (including variants).
        var desc = LDB.models?.Select(miner.ModelIndex)?.prefabDesc;
        return Build(row.Projection, miner, desc);
    }

    // Explicit descriptor overload for offline checks against the real assembly.
    internal static Vector2[] Build(DepositProjection projection, DepositMiner miner, PrefabDesc desc)
    {
        if (!HasModelAndChart(projection, miner) || desc == null || desc.modelIndex != miner.ModelIndex || !desc.veinMiner ||
            desc.isVeinCollector != (miner.Kind == DepositMinerKind.Large)) return Array.Empty<Vector2>();

        var positionLength = miner.WorldPosition.sqrMagnitude;
        var quaternion = miner.WorldRotation;
        var qSquare = quaternion.x * quaternion.x + quaternion.y * quaternion.y + quaternion.z * quaternion.z + quaternion.w * quaternion.w;
        if (!(positionLength > 1e-6f) || float.IsInfinity(positionLength) || !(Math.Abs(qSquare - 1f) < 0.002f))
            return Array.Empty<Vector2>();
        var siteUp = miner.WorldPosition / Mathf.Sqrt(positionLength);
        var pose = new Pose(miner.WorldPosition, quaternion);
        // Native surface buildings are upright in their local radial frame. A
        // sideways/upside-down pose (e.g. imported foreign model) is not a safe
        // input to a single top-down contour. Likewise do not mirror a far-side
        // miner into the front-facing chart.
        if (!(Vector3.Dot(siteUp, pose.up) >= 0.9f) || !(Vector3.Dot(siteUp, projection.Up) > 0f))
            return Array.Empty<Vector2>();
        var behind = -pose.forward;
        var across = Vector3.Cross(behind, siteUp).normalized;
        var along = Vector3.Cross(siteUp, across).normalized;
        var sample = new Sampler(siteUp, across, along, pose, desc);
        if (!TryInterior(sample, desc.isVeinCollector, out var seed)) return Array.Empty<Vector2>();

        var points = new Vector2[RayCount];
        Vector2 first = default, previous = default;
        var area = 0f;
        for (var i = 0; i < Rays.Length; ++i)
        {
            var ray = Rays[i];
            if (sample.Accepts(seed + ray * RayLimit)) return Array.Empty<Vector2>();
            var lo = 0f;
            var hi = RayLimit;
            for (var step = 0; step < RefineSteps; ++step)
            {
                var mid = (lo + hi) * 0.5f;
                if (sample.Accepts(seed + ray * mid)) lo = mid;
                else hi = mid;
            }
            if (lo <= BoundaryInset) return Array.Empty<Vector2>();
            var edge = seed + ray * (lo - BoundaryInset);
            // Approximating the sampled outline with short chords is safe for
            // the normal near-tangent placements. Reject unsupported topology
            // rather than bridging a gap in the native region with a fake fill.
            if (!sample.Accepts(edge) || !sample.Accepts(Vector2.Lerp(seed, edge, 0.5f))) return Array.Empty<Vector2>();
            if (i == 0) first = edge;
            else
            {
                if (!sample.Accepts((previous + edge) * 0.5f)) return Array.Empty<Vector2>();
                area += Cross(previous - seed, edge - seed);
            }
            previous = edge;
            var direction = sample.Point(edge) / NativeRadius;
            if (!(Vector3.Dot(direction, projection.Up) > 0f)) return Array.Empty<Vector2>();
            var local = projection.ProjectDirection(direction);
            var length = local.sqrMagnitude;
            if (float.IsNaN(length) || float.IsInfinity(length)) return Array.Empty<Vector2>();
            points[i] = local;
        }
        if (!sample.Accepts((first + previous) * 0.5f) || area + Cross(previous - seed, first - seed) <= 0.001f)
            return Array.Empty<Vector2>();
        return points;
    }

    private static bool HasModelAndChart(DepositProjection projection, DepositMiner miner) =>
        (miner.Kind == DepositMinerKind.Small || miner.Kind == DepositMinerKind.Large) && miner.ModelIndex > 0 && projection.IsValid;

    private static bool TryInterior(Sampler sample, bool large, out Vector2 seed)
    {
        // Large: near the middle of the offset window. Small: strictly beyond
        // the wedge origin; the native predicate rejects a zero-length tangent.
        var center = (sample.Up * NativeRadius - sample.Pose.forward * (large ? 10f : 3.2f)).normalized * NativeRadius;
        var expected = new Vector2(Vector3.Dot(center, sample.Across), Vector3.Dot(center, sample.Along));
        if (sample.Accepts(expected))
        {
            seed = expected;
            return true;
        }
        // Handle a nontrivial slope without guessing an inside point. These
        // bounds follow the native ranges plus their offsets from the miner.
        var limit = large ? 20 : 10;
        seed = default;
        var best = float.PositiveInfinity;
        for (var y = -limit; y <= limit; ++y)
        for (var x = -limit; x <= limit; ++x)
        {
            var p = new Vector2(x, y);
            var distance = (p - expected).sqrMagnitude;
            if (distance >= best || !sample.Accepts(p)) continue;
            best = distance;
            seed = p;
        }
        return !float.IsInfinity(best);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    private static Vector2[] MakeRays()
    {
        var rays = new Vector2[RayCount];
        for (var i = 0; i < rays.Length; ++i)
        {
            var angle = 2.0 * Math.PI * i / rays.Length;
            rays[i] = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));
        }
        return rays;
    }

    private readonly struct Sampler
    {
        internal readonly Vector3 Up, Across, Along;
        internal readonly Pose Pose;
        private readonly PrefabDesc desc;

        internal Sampler(Vector3 up, Vector3 across, Vector3 along, Pose pose, PrefabDesc desc) =>
            (Up, Across, Along, Pose, this.desc) = (up, across, along, pose, desc);

        internal Vector3 Point(Vector2 local) => Across * local.x + Along * local.y +
            Up * Mathf.Sqrt(NativeRadius * NativeRadius - local.sqrMagnitude);

        internal bool Accepts(Vector2 local) => local.sqrMagnitude < NativeRadius * NativeRadius &&
            MinerComponent.IsTargetVeinInRange(Point(local), Pose, desc);
    }
}
