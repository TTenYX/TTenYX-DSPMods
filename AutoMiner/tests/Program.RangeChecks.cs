using System;
using System.Linq;
using AutoMiner;
using UnityEngine;

internal static partial class Program
{
    private static void CheckDepositRangeContours()
    {
        const int smallModel = 71, largeModel = 72;
        var flat = new DepositProjection(Vector3.up, -Vector3.right, Vector3.forward, 200f);
        var larger = new DepositProjection(flat.Up, flat.East, flat.North, 270f);
        var position = Vector3.up * 200f;
        var a = (float)Math.Sqrt(0.5);
        var rightTurn = new Quaternion(0f, a, 0f, a);
        var tilt = (float)(Math.PI / 18.0);
        var tilted = new Quaternion((float)Math.Sin(tilt), 0f, 0f, (float)Math.Cos(tilt));
        var smallDesc = new PrefabDesc { modelIndex = smallModel, veinMiner = true };
        var largeDesc = new PrefabDesc { modelIndex = largeModel, veinMiner = true, isVeinCollector = true };
        DepositMiner Marker(DepositMinerKind kind, Vector3 p, Quaternion q, int model, bool built = true) =>
            new(kind, built, funded: built, 1, flat.Project(p), p, q, model);

        var small = Marker(DepositMinerKind.Small, position, Quaternion.identity, smallModel);
        var large = Marker(DepositMinerKind.Large, position, Quaternion.identity, largeModel);
        var smallOutline = DepositRangeContour.Build(flat, small, smallDesc);
        var largeOutline = DepositRangeContour.Build(flat, large, largeDesc);
        Expect(smallOutline.Length >= 96 && largeOutline.Length >= 96 && smallOutline[0] != smallOutline[smallOutline.Length - 1] &&
            largeOutline[0] != largeOutline[largeOutline.Length - 1],
            "The native ranges yield bounded, nondegenerate outlines with no repeated closing point");
        Expect(CheckNativeRangeOutline(flat, small, smallDesc, smallOutline) && CheckNativeRangeOutline(flat, large, largeDesc, largeOutline),
            "Every native contour vertex reprojects inside the original 3D predicate on the visible hemisphere");
        Expect(smallOutline.Min(p => p.y) < -8.90f && smallOutline.Max(p => p.y) is > -1.25f and < -1.15f &&
            smallOutline.Max(p => p.x) is > 4.9f and < 5.8f,
            "Small outline faces the real blade direction with the 1.2m origin and angular gate rather than a centered circle");
        Expect(largeOutline.Min(p => p.y) is > -17.78f and < -17.68f && largeOutline.Max(p => p.y) is > -2.33f and < -2.22f &&
            largeOutline.Min(p => p.x) is > -6.27f and < -6.17f && largeOutline.Max(p => p.x) is > 6.17f and < 6.27f,
            "Large outline preserves the 10m center offset and the native cross/along limits");

        var rotatedSmall = Marker(DepositMinerKind.Small, position, rightTurn, smallModel, built: false);
        var rotatedLarge = Marker(DepositMinerKind.Large, position, rightTurn, largeModel, built: false);
        var turnedSmall = DepositRangeContour.Build(flat, rotatedSmall, smallDesc);
        var turnedLarge = DepositRangeContour.Build(flat, rotatedLarge, largeDesc);
        Expect(CheckNativeRangeOutline(flat, rotatedSmall, smallDesc, turnedSmall) &&
            CheckNativeRangeOutline(flat, rotatedLarge, largeDesc, turnedLarge) &&
            turnedSmall.Min(p => p.x) > 1.14f && turnedSmall.Max(p => p.x) > 8.90f &&
            turnedLarge.Min(p => p.x) > 2.21f && turnedLarge.Max(p => p.x) > 17.68f,
            "Both pending contours rotate with the actual quaternion by a quarter turn instead of keeping a north-facing template");
        var samePosePending = Marker(DepositMinerKind.Large, position, Quaternion.identity, largeModel, built: false);
        Expect(largeOutline.SequenceEqual(DepositRangeContour.Build(flat, samePosePending, largeDesc)),
            "Built versus pending status does not change the underlying range geometry");
        var slopeSmall = Marker(DepositMinerKind.Small, position, tilted, smallModel);
        Expect(CheckNativeRangeOutline(flat, slopeSmall, smallDesc, DepositRangeContour.Build(flat, slopeSmall, smallDesc)),
            "A modestly tilted surface pose retains the native height gate rather than just rotating a screen-space wedge");

        var highPosition = Marker(DepositMinerKind.Small, Vector3.up * 280.5f, Quaternion.identity, smallModel);
        var scaleOutline = DepositRangeContour.Build(larger, highPosition, smallDesc);
        Expect(scaleOutline.Length == smallOutline.Length && CheckNativeRangeOutline(larger, highPosition, smallDesc, scaleOutline) &&
            smallOutline.Zip(scaleOutline, (p, q) => (q - p * 1.35f).sqrMagnitude).All(e => e < 1e-5f),
            "The native 200m predicate ignores elevation but drawing in map metres scales with actual planet radius");
        var movedNative = new Quaternion(0f, 0f, (float)Math.Sin(-0.15), (float)Math.Cos(-0.15));
        var moved = Marker(DepositMinerKind.Large, (movedNative * Vector3.up) * 200f, movedNative, largeModel);
        var movedOutline = DepositRangeContour.Build(flat, moved, largeDesc);
        Expect(CheckNativeRangeOutline(flat, moved, largeDesc, movedOutline) && movedOutline.Max(p => p.x) < -45f,
            "A rotated surface pose away from the deposit origin is drawn in the deposit chart, not in a miner-local chart");

        var oil = Marker(DepositMinerKind.Oil, position, Quaternion.identity, smallModel);
        var wrongModel = new PrefabDesc { modelIndex = smallModel + 1, veinMiner = true };
        var wrongKind = new PrefabDesc { modelIndex = smallModel, veinMiner = true, isVeinCollector = true };
        var noMiner = new PrefabDesc { modelIndex = smallModel };
        Expect(DepositRangeContour.Build(flat, small, null).Length == 0 &&
            DepositRangeContour.Build(flat, small, wrongModel).Length == 0 &&
            DepositRangeContour.Build(flat, small, wrongKind).Length == 0 &&
            DepositRangeContour.Build(flat, small, noMiner).Length == 0 &&
            DepositRangeContour.Build(flat, oil, smallDesc).Length == 0,
            "Missing, mismatched and non-vein prefab descriptions are rejected, including oil whose vanilla geometric predicate would return true");
        var farSide = Marker(DepositMinerKind.Large, -position, new Quaternion(0f, 0f, 1f, 0f), largeModel);
        var sideways = Marker(DepositMinerKind.Small, position, new Quaternion(a, 0f, 0f, a), smallModel);
        var badRotation = Marker(DepositMinerKind.Small, position, default, smallModel);
        var badPosition = Marker(DepositMinerKind.Small, new Vector3(float.NaN, 0f, 0f), Quaternion.identity, smallModel);
        Expect(DepositRangeContour.Build(default, small, smallDesc).Length == 0 &&
            DepositRangeContour.Build(flat, farSide, largeDesc).Length == 0 &&
            DepositRangeContour.Build(flat, sideways, smallDesc).Length == 0 &&
            DepositRangeContour.Build(flat, badRotation, smallDesc).Length == 0 &&
            DepositRangeContour.Build(flat, badPosition, smallDesc).Length == 0 &&
            DepositRangeContour.Build(default(DepositRow), default(DepositMiner)).Length == 0,
            "Degenerate chart, invalid pose and far-side mirror cases produce no misleading contour");

        CheckRangeCensusSnapshot(smallDesc, largeDesc);
    }

    private static bool CheckNativeRangeOutline(DepositProjection chart, DepositMiner miner, PrefabDesc desc, Vector2[] outline)
    {
        if (outline.Length < 96) return false;
        var pose = new Pose(miner.WorldPosition, miner.WorldRotation);
        foreach (var p in outline)
        {
            var x = p.x / chart.Radius;
            var y = p.y / chart.Radius;
            var upSquared = 1f - x * x - y * y;
            if (!(upSquared > 0f)) return false;
            var direction = chart.East * x + chart.North * y + chart.Up * (float)Math.Sqrt(upSquared);
            if (!MinerComponent.IsTargetVeinInRange(direction * chart.Radius, pose, desc)) return false;
        }
        return true;
    }

    private static void CheckRangeCensusSnapshot(PrefabDesc smallDesc, PrefabDesc largeDesc)
    {
        var planet = Record<PlanetData>();
        planet.radius = 200f;
        planet.scale = 1f;
        var factory = Record<PlanetFactory>();
        planet.factory = factory;
        typeof(PlanetFactory).GetProperty(nameof(PlanetFactory.planet))!.GetSetMethod(true)!.Invoke(factory, new object[] { planet });
        factory.veinPool = new VeinData[4];
        factory.veinCursor = 4;
        factory.entityPool = new EntityData[2];
        factory.entityCursor = 2;
        factory.factorySystem = Record<FactorySystem>();
        factory.factorySystem.minerPool = new MinerComponent[2];
        factory.factorySystem.minerCursor = 2;
        factory.prebuildPool = new PrebuildData[2];
        factory.prebuildCursor = 2;

        Vector3 Surface(float x, float z) => new Vector3(x, (float)Math.Sqrt(40000f - x * x - z * z), z);
        void Put(int id, Vector3 pos) => factory.veinPool[id] = new VeinData
        {
            id = id, groupIndex = 11, type = EVeinType.Iron, amount = 100, pos = pos
        };
        // A deliberately divergent snapshot: one existing binding outside the
        // geometric range, one unbound node geometrically inside, and a ghost binding.
        Put(1, Surface(0f, 4f));
        Put(2, Surface(0f, -4f));
        Put(3, Surface(-11f, 0f));
        var builtPos = Surface(0f, 0f);
        var q = (float)Math.Sqrt(0.5);
        var ghostPos = Surface(0.4f, 0f);
        var ghostRot = new Quaternion(0f, q, 0f, q);
        factory.entityPool[1] = new EntityData
        {
            id = 1, minerId = 1, protoId = (short)WorldOps.Small, modelIndex = (short)smallDesc.modelIndex,
            pos = builtPos, rot = Quaternion.identity
        };
        factory.factorySystem.minerPool[1] = new MinerComponent
        {
            id = 1, entityId = 1, type = EMinerType.Vein, veinCount = 1, veins = new[] { 1 }, period = 120, speed = 10
        };
        var ghostOffset = WorldOps.MineralParameterOffset(WorldOps.Large);
        var parameters = new int[ghostOffset + 1];
        parameters[ghostOffset] = 3;
        factory.prebuildPool[1] = new PrebuildData
        {
            id = 1, protoId = (short)WorldOps.Large, modelIndex = (short)largeDesc.modelIndex,
            pos = ghostPos, rot = ghostRot, itemRequired = 1, paramCount = parameters.Length, parameters = parameters
        };

        var row = DepositCensus.Read(factory, 1d).Single();
        var built = row.Miners.Single(m => m.Built);
        var ghost = row.Miners.Single(m => !m.Built);
        Expect(row.Projection.IsValid && row.Projection.Radius == 200f &&
            built.WorldPosition.Equals(builtPos) && built.WorldRotation.Equals(Quaternion.identity) && built.ModelIndex == smallDesc.modelIndex &&
            ghost.WorldPosition.Equals(ghostPos) && ghost.WorldRotation.Equals(ghostRot) && ghost.ModelIndex == largeDesc.modelIndex && !ghost.Funded,
            "The census snapshots each bound entity/prebuild's own native pose/model, without inferring a pose from the map icon");
        var referencePose = new Pose(builtPos, Quaternion.identity);
        Expect(!MinerComponent.IsTargetVeinInRange(factory.veinPool[1].pos, referencePose, smallDesc) &&
            MinerComponent.IsTargetVeinInRange(factory.veinPool[2].pos, referencePose, smallDesc) &&
            CheckNativeRangeOutline(row.Projection, built, smallDesc, DepositRangeContour.Build(row.Projection, built, smallDesc)) &&
            CheckNativeRangeOutline(row.Projection, ghost, largeDesc, DepositRangeContour.Build(row.Projection, ghost, largeDesc)) &&
            row.Total == 3 && row.Covered == 1 && row.PendingCovered == 1 && row.Uncovered == 1 && row.Bindings == 1 &&
            row.Nodes.Select(n => n.State).SequenceEqual(new[] { DepositNodeState.Built, DepositNodeState.Uncovered, DepositNodeState.Pending }) &&
            row.Mining.Small == 1 && row.Mining.Large == 0 && row.Mining.PerMinute == 300d,
            "Native range visualization never reclassifies bound, unbound or pending-only points, and does not change built-only rates");
    }
}
