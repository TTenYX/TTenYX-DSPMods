using System;
using System.Linq;
using AutoMiner;
using AutoMiner.Planning;
using UnityEngine;

internal static partial class Program
{
    private static void CheckReuse()
    {
        Expect(PlacementRules.DefaultReuseLarge, "Strict pairs still use the existing default-on setting");
        var none = Array.Empty<int>();
        Expect(new PairScore(21, 4).BetterThan(new PairScore(19, 5)) &&
            new PairScore(19, 5).BetterThan(new PairScore(19, 4)) &&
            !new PairScore(19, 5).BetterThan(new PairScore(19, 5)),
            "The objective maximizes total bindings, then shared IDs, without replacing on equality");
        Expect(PairScore.TryMeasure(new[] { 1 }, new[] { 2 }, none, out var disjoint) && disjoint.Equals(new PairScore(2, 0)) &&
            PairScore.TryMeasure(new[] { 1 }, new[] { 1 }, none, out var one) && one.Equals(new PairScore(2, 1)),
            "Zero- and one-shared pairs are valid if both miners can work this deposit");
        Expect(!PairScore.TryMeasure(new[] { 1 }, none, none, out _) &&
            !PairScore.TryMeasure(new[] { 1 }, new[] { 2 }, new[] { 3 }, out _) &&
            PairScore.TryMeasure(new[] { 1 }, new[] { 2 }, new[] { 1, 2 }, out _),
            "No single-site score or rebuild dropping an old vein; preserving the old node union is sufficient");
        CheckAdvancedReuseFootprints();
    }

    private static void CheckAdvancedReuseFootprints()
    {
        // Synthetic counterpart to the reference's 15 distinct veins, 21 bindings, 6 shared.
        // The installed game's pure reach method computes the IDs; the boxes and terrain are not a Unity scene.
        var samplePositions = new (float X, float Z)[]
        {
            (-4.2f, 6.0f), (-3.8f, 6.6f), (3.8f, 6.0f), (4.2f, 6.6f),
            (-1.2f, -1.5f), (0f, -1.5f), (1.2f, -1.5f), (-1.2f, 1.5f), (0f, 1.5f), (1.2f, 1.5f),
            (-4.2f, -6.0f), (-3.8f, -6.5f), (3.55f, -6.1f), (4.1f, -6.5f), (4.8f, -6.3f)
        };
        var veins = samplePositions.Select(point => Convert(Sphere(point.X, point.Z))).ToArray();
        var targets = Enumerable.Range(1, veins.Length).ToArray();
        var body = Box(1.75f);
        var desc = Advanced(body, body);
        var first = Survey(-7f, reverse: true);
        var second = Survey(7f, reverse: false);
        var coincident = Survey(-7f, reverse: true);
        var overlapping = Survey(-5.5f, reverse: true);
        var none = Array.Empty<int>();

        Expect(first.Intersects(coincident) && coincident.Intersects(first),
            "Coincident advanced miner bodies conflict in either survey direction");
        Expect(first.Intersects(overlapping) && overlapping.Intersects(first),
            "Offset but overlapping advanced miner bodies conflict in either survey direction");
        Expect(PairScore.CountShared(first.OreIds, overlapping.OreIds) > 0 &&
            !OreWork.TryPairScore(first, coincident, none, out _) && !OreWork.TryPairScore(first, overlapping, none, out _) &&
            !OreWork.TryPairScore(first, null, none, out _),
            "A seemingly high-scoring overlapping pair or a missing partner never passes the strict commit guard");
        Expect(!first.Intersects(second) && !second.Intersects(first) &&
            first.OreIds.SequenceEqual(Enumerable.Range(1, 10)) && second.OreIds.SequenceEqual(Enumerable.Range(5, 11)) &&
            PairScore.CountShared(first.OreIds, second.OreIds) == 6 && PairScore.CountShared(second.OreIds, first.OreIds) == 6,
            "Separated, opposing advanced miners have 10 and 11 native reach hits with a six-vein intersection");
        Expect(OreWork.TryPairScore(first, second, targets, out var score) && score.Equals(new PairScore(21, 6)) &&
            first.OreIds.Union(second.OreIds).Count() == 15, "The full-footprint pair has 21 bindings and retains all 15 old nodes");

        // The second preview reaches the first placed box, but the reverse test does not reach.
        var narrow = Box(0.6f);
        var narrowSite = Footprint(At(-2f, false), Array.Empty<int>(), Advanced(narrow, narrow));
        var widePreviewSite = Footprint(At(2f, false), Array.Empty<int>(), Advanced(Box(4.25f), narrow));
        Expect(narrowSite.Intersects(widePreviewSite) && widePreviewSite.Intersects(narrowSite),
            "The advanced miner footprint guard checks preview against placed shapes both ways");

        VerifiedSite Survey(float z, bool reverse)
        {
            var pose = At(z, reverse);
            var nodes = targets.Where(id => MinerComponent.IsTargetVeinInRange(veins[id - 1], pose, desc)).ToArray();
            return Footprint(pose, nodes, desc);
        }

        static VerifiedSite Footprint(Pose pose, int[] nodes, PrefabDesc prefab) => new VerifiedSite(
            new PrebuildData { pos = pose.position, rot = pose.rotation }, nodes, prefab, checkLargeFootprints: true);

        static Pose At(float z, bool reverse)
        {
            var halfTilt = 0.5f * MathF.Atan(z / 200f);
            var tilt = new Quaternion(MathF.Sin(halfTilt), 0f, 0f, MathF.Cos(halfTilt));
            return new Pose(Convert(Sphere(0f, z)), reverse ? tilt * new Quaternion(0f, 1f, 0f, 0f) : tilt);
        }

        static PrefabDesc Advanced(ColliderData preview, ColliderData built) => new()
        {
            veinMiner = true, isVeinCollector = true, minerType = EMinerType.Vein, hasBuildCollider = true,
            buildColliders = new[] { preview }, colliders = new[] { built }
        };

        static ColliderData Box(float halfDepth) => new()
        {
            idType = (int)EColliderShape.Box << 24 | (int)EColliderUsage.Build << 29,
            pos = new Vector3(0f, 1.25f, 0f), ext = new Vector3(2.25f, 1.25f, halfDepth), q = Quaternion.identity
        };
    }
}
