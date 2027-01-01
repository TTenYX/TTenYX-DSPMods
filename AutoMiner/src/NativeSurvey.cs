using System;
using System.Collections.Generic;
using System.Reflection;
using AutoMiner.Planning;
using UnityEngine;
using NumQ = System.Numerics.Quaternion;
using NumV = System.Numerics.Vector3;

namespace AutoMiner;

internal sealed class NativeSurvey : IDisposable
{
    private static readonly FieldInfo ActiveShapes = typeof(NearColliderLogic).GetField("colliderObjs", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo CursorCode = typeof(UICursor).GetField("cursorIndex", BindingFlags.Static | BindingFlags.NonPublic);
    private const float CellSize = 12f;
    private readonly SiteTool tool = new();
    private readonly Player player;
    private readonly PlanetPhysics physics;
    private readonly Dictionary<int, ColliderObject> active;
    private readonly Dictionary<(int, int, int), List<int>> cells = new();
    private readonly List<int> largeShapes = new();
    private readonly BuildTool_Click handTool;
    private readonly ItemProto item;
    private readonly PrefabDesc desc;
    private readonly BuildPreview scratch = new();
    private readonly List<Collider> muted = new();
    private readonly List<BuildPreviewModel> previewModels = new();
    private readonly float footprint;
    private readonly Vector3 regionLow, regionHigh;
    private readonly PlanetData trackedScene;
    internal ulong SceneSignature { get; private set; }

    private sealed class SiteTool : BuildTool_Click
    {
        internal void RefillTestSlot(int proto)
        {
            tmpPackage ??= new StorageComponent(1);
            tmpInhandId = proto;
            tmpInhandCount = 1;
        }
    }

    internal NativeSurvey(Player player, PlanetData planet, ItemProto item, PrefabDesc desc, BuildTool_Click handTool, Bounds origins,
        bool trackScene = false)
    {
        trackedScene = trackScene ? planet : null;
        this.player = player;
        this.item = item;
        this.desc = desc;
        this.handTool = handTool;
        physics = planet.physics;
        active = ActiveShapes?.GetValue(physics.nearColliderLogic) as Dictionary<int, ColliderObject>
            ?? throw new NotSupportedException("Native build collider map is unavailable.");
        if (CursorCode == null || desc.buildColliders == null || desc.buildColliders.Length == 0)
            throw new NotSupportedException("Native cursor state or miner footprint is unavailable.");
        foreach (var shape in desc.buildColliders)
        {
            if (shape.shape != EColliderShape.Box) throw new NotSupportedException("Unknown miner build shape.");
            footprint = Mathf.Max(footprint, shape.pos.magnitude + shape.ext.magnitude);
        }
        var padding = Vector3.one * (footprint + 6f);
        regionLow = origins.min - padding;
        regionHigh = origins.max + padding;
        CaptureShapes();
        player.controller.actionBuild.SetFactoryReferences();
        tool._Init(GameMain.data);
        tool.planet = planet;
        tool.factory = planet.factory;
        tool.handItem = item;
        tool.handPrefabDesc = desc;
        tool.buildPreviews.Add(scratch);
    }

    private static (int, int, int) Cell(Vector3 p) =>
        (Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.y / CellSize), Mathf.FloorToInt(p.z / CellSize));

    internal void CaptureShapes()
    {
        physics.RefreshColliders();
        cells.Clear();
        largeShapes.Clear();
        var track = trackedScene != null;
        var signature = 14695981039346656037UL;
        for (var chunkId = 0; chunkId < physics.colChunks.Length; ++chunkId)
        {
            var chunk = physics.colChunks[chunkId];
            if (chunk == null || chunk.colliderPool == null) continue;
            for (var slot = 1; slot < chunk.cursor && slot < chunk.colliderPool.Length; ++slot)
            {
                ref var shape = ref chunk.colliderPool[slot];
                if (shape.idType == 0 || (!shape.isForBuild && shape.objType != EObjectType.Vein)) continue;
                var span = Span(shape);
                if (shape.pos.x + span < regionLow.x || shape.pos.x - span > regionHigh.x ||
                    shape.pos.y + span < regionLow.y || shape.pos.y - span > regionHigh.y ||
                    shape.pos.z + span < regionLow.z || shape.pos.z - span > regionHigh.z) continue;
                var colliderId = (chunkId << 20) | slot;
                if (track)
                {
                    Add(colliderId);
                    Add(shape.idType);
                    Add(shape.link);
                    AddVector(shape.pos);
                    AddVector(shape.ext);
                    Add(BitConverter.SingleToInt32Bits(shape.radius));
                    Add(BitConverter.SingleToInt32Bits(shape.q.x));
                    Add(BitConverter.SingleToInt32Bits(shape.q.y));
                    Add(BitConverter.SingleToInt32Bits(shape.q.z));
                    Add(BitConverter.SingleToInt32Bits(shape.q.w));
                }
                if (span > CellSize)
                {
                    largeShapes.Add(colliderId);
                    continue;
                }
                var key = Cell(shape.pos);
                if (!cells.TryGetValue(key, out var list)) cells.Add(key, list = new List<int>());
                list.Add(colliderId);
            }
        }
        if (!track) return;
        var terrain = trackedScene.data?.modData ?? trackedScene.modData;
        Add(terrain?.Length ?? 0);
        if (terrain != null) foreach (var value in terrain) Add(value);
        SceneSignature = signature;

        void Add(int bits) => signature = unchecked((signature ^ (uint)bits) * 1099511628211UL);
        void AddVector(Vector3 v)
        {
            Add(BitConverter.SingleToInt32Bits(v.x));
            Add(BitConverter.SingleToInt32Bits(v.y));
            Add(BitConverter.SingleToInt32Bits(v.z));
        }
    }

    private static float Span(ColliderData shape) => shape.ext.magnitude + Mathf.Max(0f, shape.radius);

    private void Activate(Vector3 point)
    {
        var range = footprint + 4f;
        var pad = Vector3.one * (range + CellSize);
        var (loX, loY, loZ) = Cell(point - pad);
        var (hiX, hiY, hiZ) = Cell(point + pad);
        for (var x = loX; x <= hiX; ++x)
        for (var y = loY; y <= hiY; ++y)
        for (var z = loZ; z <= hiZ; ++z)
            if (cells.TryGetValue((x, y, z), out var ids))
                foreach (var id in ids) Touch(id);
        foreach (var id in largeShapes) Touch(id);

        void Touch(int id)
        {
            var shape = physics.GetColliderData(id);
            if (shape.idType == 0 || (!shape.isForBuild && shape.objType != EObjectType.Vein)) return;
            var reach = range + Span(shape);
            if ((shape.pos - point).sqrMagnitude > reach * reach) return;
            if (active.TryGetValue(id, out var proxy)) proxy.live = true;
            else active.Add(id, new ColliderObject(id, shape));
        }
    }

    internal enum Rejection { None, ValidatorUnavailable, Range, NativeCondition, Occupied, TooFewTargetNodes, InvalidOre }
    internal Rejection LastRejection { get; private set; }
    internal int LastNativeNodes { get; private set; }
    internal int LastTargetNodes { get; private set; }
    internal float LastSearchRadius { get; private set; }
    internal bool LastNeedsGround { get; private set; }

    internal VerifiedSite Evaluate(Vector3 position, Quaternion rotation, int frozenOilWell,
        HashSet<int> removals, HashSet<int> target, EVeinType type, int group, out EBuildCondition failure,
        int minimumNodes = 1, bool allowOutsideRange = false) => Evaluate(new SurveyPose(position, rotation), frozenOilWell,
            removals, target, type, group, out failure, minimumNodes, allowOutsideRange);

    internal VerifiedSite Evaluate(SurveyPose pose, int frozenOilWell, HashSet<int> removals, HashSet<int> target,
        EVeinType type, int group, out EBuildCondition failure, int minimumNodes = 1, bool allowOutsideRange = false,
        Vector3 cursorProbe = default, bool allowGround = false, bool checkLargeFootprints = false)
    {
        LastRejection = Rejection.None;
        LastNativeNodes = LastTargetNodes = 0;
        LastSearchRadius = 0f;
        LastNeedsGround = false;
        var (position, rotation) = (pose.Position, pose.Rotation);
        var checkPoint = desc.oilMiner ? tool.planet.aux.Snap(position, true) : position;
        if (!WorldOps.CanQueue(player, checkPoint, allowOutsideRange))
        {
            failure = EBuildCondition.OutOfReach;
            LastRejection = NativeReach.Available ? Rejection.Range : Rejection.ValidatorUnavailable;
            return null;
        }
        var state = player.controller.cmd;
        var model = player.controller.actionBuild.model;
        var cursor = CursorCode.GetValue(null);
        var text = model.cursorText;
        var status = model.cursorState;
        muted.Clear();
        try
        {
            Activate(checkPoint);
            foreach (var id in removals)
                MuteObject(id);
            if (handTool != null && model.buildPreviewGroup != null)
            {
                previewModels.Clear();
                model.buildPreviewGroup.GetComponentsInChildren(false, previewModels);
                foreach (var preview in previewModels)
                {
                    if (!handTool.buildPreviews.Contains(preview.buildPreview) || preview.cols == null) continue;
                    foreach (var col in preview.cols) Mute(col);
                }
            }
            Physics.SyncTransforms();

            scratch.ResetAll();
            scratch.item = item;
            scratch.desc = desc;
            scratch.lpos = position;
            scratch.lpos2 = pose.Position2;
            scratch.lrot = rotation;
            scratch.lrot2 = pose.Rotation2;
            scratch.tilt = pose.Tilt;
            tool.yaw = desc.oilMiner || checkLargeFootprints ? YawAt(checkPoint, rotation) : 0f;
            tool.cursorTarget = position;
            tool.castGroundPosSnapped = position;
            tool.RefillTestSlot(item.ID);
            // Use the exact native cursor pivot for cursor poses. Reprobe the terrain
            // at that pivot on every check, including commit and after demolition.
            // A missed ray never skips the game's independent ground checks.
            var anchor = CursorSite.HasPoint(cursorProbe) ? cursorProbe : position;
            var up = anchor.normalized;
            player.controller.cmd.test = !desc.oilMiner && Physics.Raycast(anchor + up * 10f, -up, out var ground,
                20f, (1 << (int)Layer.Terrain) | (1 << (int)Layer.Platform) | (1 << (int)Layer.Water), QueryTriggerInteraction.Collide)
                ? ground.point : anchor;
            LastSearchRadius = player.controller.cmd.test.magnitude;
            var valid = NativeReach.Check(tool, checkPoint, allowOutsideRange);
            failure = scratch.condition;
            var first = WorldOps.MineralParameterOffset(item.ID);
            LastNativeNodes = Math.Max(0, scratch.paramCount - first);
            var needsGround = failure == EBuildCondition.NeedGround && scratch.coverObjId == 0;
            if (needsGround && allowGround) LastNeedsGround = true;
            else if (!valid || failure != EBuildCondition.Ok || scratch.coverObjId != 0)
            {
                LastRejection = scratch.coverObjId != 0 ? Rejection.Occupied : Rejection.NativeCondition;
                return null;
            }
            LastRejection = ReadAcceptedNodes(tool.factory, scratch, valid || LastNeedsGround, first, target, type, group, minimumNodes,
                frozenOilWell, out var selected, out var product, allowGround);
            LastTargetNodes = selected?.Count ?? 0;
            if (LastRejection != Rejection.None) return null;
            var parameters = scratch.parameters;
            var data = new PrebuildData
            {
                protoId = (short)item.ID,
                modelIndex = (short)desc.modelIndex,
                itemRequired = 0, // Applied only after BuildBatch reserves a real machine.
                pos = scratch.lpos, pos2 = scratch.lpos2,
                rot = scratch.lrot, rot2 = scratch.lrot2,
                tilt = scratch.tilt, filterId = desc.oilMiner ? 0 : product
            };
            data.InitParametersArray(first + selected.Count);
            if (first != 0) Array.Copy(parameters, data.parameters, first);
            selected.CopyTo(data.parameters, first);
            selected.Sort();
            return new VerifiedSite(data, selected.ToArray(), desc, checkLargeFootprints);
        }
        finally
        {
            try
            {
                foreach (var col in muted)
                    if (col != null) col.enabled = true;
                if (muted.Count != 0) Physics.SyncTransforms();
            }
            finally
            {
                muted.Clear();
                player.controller.cmd = state;
                model.cursorState = status;
                model.cursorText = text;
                CursorCode.SetValue(null, cursor);
            }
        }

        void Mute(Collider col)
        {
            if (col == null || !col.enabled) return;
            muted.Add(col);
            col.enabled = false;
        }

        void MuteObject(int id)
        {
            if (!WorldOps.TryObject(tool.factory, id, out var stamp)) return;
            var link = stamp.Collider;
            for (var n = 0; link > 0 && n < 64; ++n)
            {
                var shape = physics.GetColliderData(link);
                var expected = id > 0 ? EObjectType.None : EObjectType.Prebuild;
                if (shape.idType == 0 || shape.objId != Math.Abs(id) || shape.objType != expected) break;
                if (shape.isForBuild && active.TryGetValue(link, out var entry)) Mute(entry.collider);
                link = shape.link;
            }
        }
    }

    // Power nodes use the same cursor state, collision map and native range
    // validator as the miner survey, but they have no ore parameters to read.
    internal VerifiedSite EvaluatePower(SurveyPose pose, out EBuildCondition failure, bool allowOutsideRange, bool allowGround = false)
    {
        LastRejection = Rejection.None;
        LastNativeNodes = LastTargetNodes = 0;
        LastSearchRadius = 0f;
        LastNeedsGround = false;
        var (position, rotation) = (pose.Position, pose.Rotation);
        if (!WorldOps.CanQueue(player, position, allowOutsideRange))
        {
            failure = EBuildCondition.OutOfReach;
            LastRejection = NativeReach.Available ? Rejection.Range : Rejection.ValidatorUnavailable;
            return null;
        }
        var state = player.controller.cmd;
        var model = player.controller.actionBuild.model;
        var cursor = CursorCode.GetValue(null);
        var text = model.cursorText;
        var status = model.cursorState;
        muted.Clear();
        try
        {
            Activate(position);
            if (handTool != null && model.buildPreviewGroup != null)
            {
                previewModels.Clear();
                model.buildPreviewGroup.GetComponentsInChildren(false, previewModels);
                foreach (var preview in previewModels)
                {
                    if (!handTool.buildPreviews.Contains(preview.buildPreview) || preview.cols == null) continue;
                    foreach (var col in preview.cols) Mute(col);
                }
            }
            Physics.SyncTransforms();

            scratch.ResetAll();
            scratch.item = item;
            scratch.desc = desc;
            scratch.lpos = position;
            scratch.lpos2 = pose.Position2;
            scratch.lrot = rotation;
            scratch.lrot2 = pose.Rotation2;
            scratch.tilt = pose.Tilt;
            tool.yaw = YawAt(position, rotation);
            tool.cursorTarget = position;
            tool.castGroundPosSnapped = position;
            tool.RefillTestSlot(item.ID);
            var up = position.normalized;
            player.controller.cmd.test = Physics.Raycast(position + up * 10f, -up, out var ground,
                20f, (1 << (int)Layer.Terrain) | (1 << (int)Layer.Platform) | (1 << (int)Layer.Water), QueryTriggerInteraction.Collide)
                ? ground.point : position;
            LastSearchRadius = player.controller.cmd.test.magnitude;
            var valid = NativeReach.Check(tool, position, allowOutsideRange);
            failure = scratch.condition;
            var needsGround = failure == EBuildCondition.NeedGround && scratch.coverObjId == 0;
            if (needsGround && allowGround) LastNeedsGround = true;
            else if (!valid || failure != EBuildCondition.Ok || scratch.coverObjId != 0)
            {
                LastRejection = scratch.coverObjId != 0 ? Rejection.Occupied : Rejection.NativeCondition;
                return null;
            }
            var data = new PrebuildData
            {
                protoId = (short)item.ID,
                modelIndex = (short)desc.modelIndex,
                itemRequired = 0,
                pos = scratch.lpos, pos2 = scratch.lpos2,
                rot = scratch.lrot, rot2 = scratch.lrot2,
                tilt = scratch.tilt
            };
            return new VerifiedSite(data, Array.Empty<int>(), desc);
        }
        finally
        {
            try
            {
                foreach (var col in muted)
                    if (col != null) col.enabled = true;
                if (muted.Count != 0) Physics.SyncTransforms();
            }
            finally
            {
                muted.Clear();
                player.controller.cmd = state;
                model.cursorState = status;
                model.cursorText = text;
                CursorCode.SetValue(null, cursor);
            }
        }

        void Mute(Collider col)
        {
            if (col == null || !col.enabled) return;
            muted.Add(col);
            col.enabled = false;
        }
    }

    internal static Rejection ReadAcceptedNodes(PlanetFactory factory, BuildPreview preview, bool valid, int first,
        HashSet<int> target, EVeinType type, int group, int minimum, int frozenWell, out List<int> ids, out int product,
        bool allowNeedGround = false)
    {
        ids = null;
        product = 0;
        if (preview.coverObjId != 0) return Rejection.Occupied;
        var accepted = preview.condition == EBuildCondition.Ok || (allowNeedGround && preview.condition == EBuildCondition.NeedGround);
        if (!accepted || (!valid && preview.condition != EBuildCondition.NeedGround)) return Rejection.NativeCondition;
        var parameters = preview.parameters;
        if (parameters == null || first < 0 || preview.paramCount > parameters.Length || preview.paramCount <= first)
            return Rejection.InvalidOre;
        ids = new List<int>();
        var seen = new HashSet<int>();
        for (var i = first; i < preview.paramCount; ++i)
        {
            var id = parameters[i];
            if (!WorldOps.TryVein(factory, id, out var ore) || ore.type != type || !seen.Add(id)) continue;
            if (frozenWell != 0 ? id == frozenWell : (group < 0 || ore.groupIndex == group) && target != null && target.Contains(id)) ids.Add(id);
        }
        if (ids.Count < Math.Max(1, minimum) || (frozenWell != 0 && preview.paramCount != 1)) return Rejection.TooFewTargetNodes;
        product = factory.veinPool[ids[0]].productId;
        foreach (var id in ids)
            if (product <= 0 || factory.veinPool[id].productId != product) return Rejection.InvalidOre;
        return Rejection.None;
    }

    internal static float YawAt(Vector3 p, Quaternion rotation)
    {
        var local = Quaternion.Inverse(Maths.SphericalRotation(p, 0f)) * (rotation * Vector3.forward);
        return Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
    }

    internal void RefreshScene(bool geometryChanged = false)
    {
        if (geometryChanged) physics.SetPlanetPhysicsColliderDirty();
        CaptureShapes();
    }
    public void Dispose() => tool._Free();
}

internal sealed class VerifiedSite
{
    internal readonly PrebuildData Data;
    internal readonly int[] OreIds;
    internal bool NeedsGround;
    internal int GroundCells;
    internal int GroundSand;
    private readonly SolidBox[] placeShapes, builtShapes;

    internal VerifiedSite(PrebuildData data, int[] oreIds, PrefabDesc desc, bool checkLargeFootprints = false)
    {
        Data = data;
        OreIds = oreIds;
        var needsPairCheck = desc.veinMiner && (!desc.isVeinCollector || checkLargeFootprints);
        placeShapes = needsPairCheck ? Boxes(desc.buildColliders, data, false) : Array.Empty<SolidBox>();
        builtShapes = needsPairCheck ? Boxes(desc.colliders, data, true) : Array.Empty<SolidBox>();
    }

    private static SolidBox[] Boxes(ColliderData[] source, PrebuildData site, bool omitNonBuild)
    {
        var boxes = new List<SolidBox>();
        foreach (var mesh in source ?? Array.Empty<ColliderData>())
        {
            if (omitNonBuild && !mesh.isForBuild) continue;
            if (mesh.shape != EColliderShape.Box)
                throw new NotSupportedException("Unsupported miner obstruction shape.");
            var p = site.pos + site.rot * mesh.pos;
            var r = site.rot * mesh.q;
            boxes.Add(new SolidBox(ToNum(p), ToNum(mesh.ext), new NumQ(r.x, r.y, r.z, r.w)));
        }
        if (boxes.Count == 0) throw new NotSupportedException("Missing miner construction shapes.");
        return boxes.ToArray();
    }

    internal bool Intersects(VerifiedSite other) => Any(placeShapes, other.builtShapes) || Any(other.placeShapes, builtShapes);

    private static bool Any(SolidBox[] left, SolidBox[] right)
    {
        foreach (var a in left)
            foreach (var b in right)
                if (a.Touches(b)) return true;
        return false;
    }

    internal static NumV ToNum(Vector3 p) => new(p.x, p.y, p.z);
    internal static Vector3 ToUnity(NumV p) => new(p.X, p.Y, p.Z);
}
