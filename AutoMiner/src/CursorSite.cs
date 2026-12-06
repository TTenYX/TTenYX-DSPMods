using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutoMiner;

internal readonly struct SurveyPose
{
    internal readonly Vector3 Position, Position2;
    internal readonly Quaternion Rotation, Rotation2;
    internal readonly float Tilt;

    internal SurveyPose(Vector3 position, Quaternion rotation) : this(position, rotation, position, rotation, 0f) { }
    internal SurveyPose(Vector3 position, Quaternion rotation, Vector3 position2, Quaternion rotation2, float tilt)
    {
        Position = position; Rotation = rotation; Position2 = position2; Rotation2 = rotation2; Tilt = tilt;
    }
    internal SurveyPose(PrebuildData p) : this(p.pos, p.rot, p.pos2, p.rot2, p.tilt) { }
}

// Snapshot the actual native pose, not the direction of a reprojected search point.
// A matching refreshed cursor is required; native checks, costs and commit are still authoritative.
internal sealed class CursorSite
{
    internal readonly SurveyPose Pose;
    internal readonly int[] NativeNodes;
    internal readonly Vector3 Pivot;
    private readonly float yaw;

    private CursorSite(SurveyPose pose, int[] nodes, Vector3 pivot, float yaw)
    {
        Pose = pose;
        NativeNodes = nodes;
        Pivot = pivot;
        this.yaw = yaw;
    }

    internal static CursorSite Capture(BuildTool_Click click, PlanetData planet, ItemProto item, PrefabDesc desc)
    {
        if (click.planet != planet || click.factory != planet.factory || click.handItem?.ID != item.ID || !click.cursorValid ||
            click.buildPreviews == null || click.buildPreviews.Count != 1) return null;
        return FromPreview(click.buildPreviews[0], item.ID, desc, click.cursorTarget, click.yaw);
    }

    internal static CursorSite FromPreview(BuildPreview p, int itemId, PrefabDesc desc, Vector3 pivot, float yaw)
    {
        if (p == null || !WorldOps.IsTool(itemId) || p.item?.ID != itemId || p.desc != desc || p.objId != 0 ||
            p.coverObjId != 0 || p.inputObjId != 0 || p.outputObjId != 0 || p.input != null || p.output != null ||
            !HasPoint(p.lpos) || !HasPoint(p.lpos2) || !HasPoint(pivot)) return null;
        var nodes = new List<int>();
        var seen = new HashSet<int>();
        if ((p.condition == EBuildCondition.Ok || p.condition == EBuildCondition.OutOfReach) && p.parameters != null &&
            p.paramCount <= p.parameters.Length)
        {
            for (var i = WorldOps.MineralParameterOffset(itemId); i < p.paramCount; ++i)
                if (p.parameters[i] > 0 && seen.Add(p.parameters[i])) nodes.Add(p.parameters[i]);
        }
        return new CursorSite(new SurveyPose(p.lpos, p.lrot, p.lpos2, p.lrot2, p.tilt), nodes.ToArray(), pivot, yaw);
    }

    internal static CursorSite FromPivot(Vector3 pivot, Quaternion facing, float yaw) =>
        HasPoint(pivot) ? new CursorSite(new SurveyPose(pivot, facing), Array.Empty<int>(), pivot, yaw) : null;

    internal bool Matches(Vector3 refreshedPivot, float refreshedYaw) => HasPoint(refreshedPivot) &&
        (Pivot - refreshedPivot).sqrMagnitude <= 0.0025f && Math.Abs(yaw - refreshedYaw) <= 0.001f;

    internal static bool HasCandidate(int generatedCount, CursorSite exact) => generatedCount > 0 || exact != null;

    internal static bool HasPoint(Vector3 point)
    {
        var length = point.sqrMagnitude;
        return length > 1f && !float.IsInfinity(length);
    }

    internal int PreferredNode(PlanetFactory factory, PlanetData planet, Vector3 aim)
    {
        var covered = new List<VeinData>(NativeNodes.Length);
        foreach (var id in NativeNodes)
            if (WorldOps.TryVein(factory, id, out var vein) && vein.groupIndex > 0 && vein.type != EVeinType.Oil && WorldOps.Visible(planet, vein))
                covered.Add(vein);
        return PreferredGroup(covered, aim, planet.realRadius);
    }

    internal int PreferredGeometricNode(List<VeinData> visible, PrefabDesc desc, Vector3 aim, float radius)
    {
        // The stock globe has no hand preview. The selected pose's fan/rectangle
        // gives a better group hint than distance from the front of a miner.
        var covered = new List<VeinData>();
        var pose = new Pose(Pose.Position, Pose.Rotation);
        foreach (var vein in visible)
            if (MinerComponent.IsTargetVeinInRange(vein.pos, pose, desc)) covered.Add(vein);
        return PreferredGroup(covered, aim, radius);
    }

    private static int PreferredGroup(List<VeinData> covered, Vector3 aim, float radius)
    {
        var groups = new Dictionary<(int, EVeinType), (int Count, int Id, float Distance)>();
        var surface = aim.normalized * radius;
        foreach (var vein in covered)
        {
            var key = ((int)vein.groupIndex, vein.type);
            var d = (surface - vein.pos.normalized * radius).sqrMagnitude;
            if (!groups.TryGetValue(key, out var bucket)) groups.Add(key, (1, vein.id, d));
            else groups[key] = d < bucket.Distance || (d == bucket.Distance && vein.id < bucket.Id)
                ? (bucket.Count + 1, vein.id, d) : (bucket.Count + 1, bucket.Id, bucket.Distance);
        }
        var best = (Count: 0, Id: 0, Distance: float.MaxValue);
        foreach (var bucket in groups.Values)
            if (bucket.Count > best.Count || (bucket.Count == best.Count &&
                (bucket.Distance < best.Distance || (bucket.Distance == best.Distance && bucket.Id < best.Id)))) best = bucket;
        return best.Id;
    }
}
