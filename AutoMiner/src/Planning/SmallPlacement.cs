using System;
using System.Collections.Generic;
using System.Numerics;

namespace AutoMiner.Planning;

// These are proposed physical offsets, not clearance or ore acceptance tests.
internal static class SmallPlacement
{
    internal const int MaxAnchors = 6;
    internal const int ProbesPerAnchor = 30;
    internal const float MaxOffset = 8f;
    private const float Turn = MathF.PI / 30f;

    internal static float BodyWidth(Vector3 halfExtents, Quaternion localRotation) => 2f * (
        MathF.Abs(Vector3.Transform(Vector3.UnitX, localRotation).X) * halfExtents.X +
        MathF.Abs(Vector3.Transform(Vector3.UnitY, localRotation).X) * halfExtents.Y +
        MathF.Abs(Vector3.Transform(Vector3.UnitZ, localRotation).X) * halfExtents.Z);

    internal static IEnumerable<SurfacePose> Expand(SurfacePose seed, float radius, float bodyWidth)
    {
        var right = Vector3.Cross(seed.Up, seed.Forward);

        // Try alongside at the real body pitch, including staggered poses where
        // individual feet might clear. Full build/installed shapes still decide fit.
        if (bodyWidth > 0f && bodyWidth + 1f <= MaxOffset)
        {
            for (var side = -1; side <= 1; side += 2)
            for (var gap = 0; gap < 2; ++gap)
            for (var stagger = -1; stagger <= 1; ++stagger)
                yield return At(side * (bodyWidth + 0.08f + gap * 0.23f), stagger * 0.72f, 0f);
        }

        // A pose that scores worse on its own can still fit a better layout;
        // keep each independently validated pose rather than hill-climbing one site.
        yield return At(0f, 0f, -Turn);
        yield return At(0f, 0f, Turn);
        for (var x = -1; x <= 1; ++x)
        for (var z = -1; z <= 1; ++z)
        {
            if (x == 0 && z == 0) continue;
            var diagonal = x != 0 && z != 0;
            var step = diagonal ? 0.28f : 0.42f;
            yield return At(x * step, z * step, 0f);
            if (diagonal) continue;
            yield return At(x * step, z * step, -Turn);
            yield return At(x * step, z * step, Turn);
        }

        SurfacePose At(float across, float along, float turn)
        {
            var up = Vector3.Normalize(seed.Up * radius + right * across + seed.Forward * along);
            var forward = Vector3.Normalize(seed.Forward - up * Vector3.Dot(seed.Forward, up));
            if (turn != 0f) forward = MathF.Cos(turn) * forward + MathF.Sin(turn) * Vector3.Cross(up, forward);
            return new SurfacePose(up, forward);
        }
    }
}
