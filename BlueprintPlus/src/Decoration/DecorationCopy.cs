using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.Decoration
{
    /// <summary>
    /// Per-copy-tool state: the committed decoration selection, the box/method of an
    /// in-flight Add/Sub drag, and the "vegetation-only blueprint is being built" flag.
    /// One instance belongs to the one live BuildTool_BlueprintCopy; it is reset when
    /// the tool opens/closes, when the selection is cleared, and when the feature is
    /// disabled. No static set of game ids keeps anything alive across sessions.
    /// </summary>
    internal sealed class DecorationCopySession
    {
        private readonly HashSet<int> _selected = new HashSet<int>();
        private bool _pending;
        private BPGratBox _pendingBox;
        private int _pendingMethod;
        private bool _builtVegeOnly;
        private bool _wholePlanetSelection;
        private BPGratBox _blueprintBounding;
        private bool _hasBlueprintBounding;
        private bool _blueprintBoundingMerged;

        internal DecorationCopySession(BuildTool_BlueprintCopy tool)
        {
            if (tool == null) throw new ArgumentNullException("tool");
        }

        internal int SelectedCount => _selected.Count;

        internal bool IsWholePlanetSelection => _wholePlanetSelection;

        internal bool Contains(int id) => _selected.Contains(id);

        internal BPGratBox BlueprintBounding => _blueprintBounding;

        internal bool HasBlueprintBounding => _hasBlueprintBounding;

        internal bool BlueprintBoundingMerged => _blueprintBoundingMerged;

        /// <summary>
        /// The unextended bounding range the game used for the current blueprint.
        /// Decoration local offsets must be expressed against the same area boxes
        /// as the native building entries, otherwise they paste one grid off.
        /// </summary>
        internal void RememberBlueprintBounding(BPGratBox bounding, bool merged)
        {
            _blueprintBounding = bounding;
            _hasBlueprintBounding = true;
            _blueprintBoundingMerged = merged;
        }

        internal int[] SnapshotSelectedIds()
        {
            if (_selected.Count == 0) return Array.Empty<int>();
            int[] ids = new int[_selected.Count];
            _selected.CopyTo(ids);
            return ids;
        }

        /// <summary>
        /// Alt+A: replace the committed decoration selection with every live,
        /// copyable decoration/vegetation on the local planet (the same whole-planet
        /// scope UXAssist uses for its Select All Buildings).
        /// </summary>
        internal int SelectAllCopyable(PlanetFactory factory)
        {
            _pending = false;
            _wholePlanetSelection = true;
            _selected.Clear();
            if (factory == null || factory.vegePool == null) return 0;
            VegeData[] pool = factory.vegePool;
            int cursor = Math.Min(factory.vegeCursor, pool.Length);
            int count = 0;
            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].id != i) continue;
                if (!DecorationCodec.IsCopyableVege(pool[i])) continue;
                _selected.Add(i);
                count++;
            }
            return count;
        }

        internal void Reset()
        {
            _wholePlanetSelection = false;
            _selected.Clear();
            _pending = false;
            _builtVegeOnly = false;
            _hasBlueprintBounding = false;
            _blueprintBoundingMerged = false;
            _blueprintBounding = default(BPGratBox);
        }

        /// <summary>Captures the current preselect box/method right before the game clears it.</summary>
        internal void RememberPreselect(BuildTool_BlueprintCopy tool)
        {
            if (tool == null) return;
            _pendingBox = tool.preSelectGratBox;
            _pendingMethod = (int)tool.currSelectMethod;
            _pending = _pendingMethod == 1 || _pendingMethod == 2;
        }

        internal void DiscardPendingIfIdle(BuildTool_BlueprintCopy tool)
        {
            if (tool != null && (int)tool.currSelectMethod == 0) _pending = false;
        }

        /// <summary>Commits the dragged Add/Sub box into the committed selection set.</summary>
        internal void CommitPending(BuildTool_BlueprintCopy tool)
        {
            if (!_pending || tool == null || tool.factory == null)
            {
                _pending = false;
                return;
            }
            _pending = false;
            _wholePlanetSelection = false;
            List<int> ids = DecorationCopyLogic.CollectInBox(tool.factory, _pendingBox);
            if (_pendingMethod == 1)
            {
                for (int i = 0; i < ids.Count; i++) _selected.Add(ids[i]);
            }
            else if (_pendingMethod == 2)
            {
                for (int i = 0; i < ids.Count; i++) _selected.Remove(ids[i]);
            }
        }

        internal bool HasVegeOnlySelection(BuildTool_BlueprintCopy tool)
        {
            return tool != null && tool.selectedObjIds != null && tool.selectedObjIds.Count == 0 && !tool.hasReform && _selected.Count > 0;
        }

        internal void BuildVegeOnlyGratBox(BuildTool_BlueprintCopy tool)
        {
            DecorationCopyLogic.BuildVegeOnlyGratBox(tool, _selected);
        }

        internal bool BuildVegeOnlyBlueprint(BuildTool_BlueprintCopy tool)
        {
            _builtVegeOnly = true;
            return DecorationCopyLogic.BuildVegeOnlyBlueprint(tool, _selected);
        }

        internal bool ConsumeBuiltVegeOnly()
        {
            bool was = _builtVegeOnly;
            _builtVegeOnly = false;
            return was;
        }

        internal bool AppendSelectedOrAreaVeges(BuildTool_BlueprintCopy tool)
        {
            return DecorationCopyLogic.AppendSelectedOrAreaVeges(tool, _selected, _blueprintBounding, _hasBlueprintBounding, _blueprintBoundingMerged);
        }

        internal void ShowVeges(BuildTool_BlueprintCopy tool)
        {
            DecorationCopyLogic.ShowVeges(tool, this);
        }
    }

    internal static class DecorationCopyLogic
    {
        private static MethodInfo _setDisplayPreviewCapacity;

        /// <summary>
        /// Pure query: copyable live vegetation inside the given tropic box. A
        /// degenerate box selects vegetation within 2 m of the box direction ray,
        /// matching how the copy tool commits a simple click selection.
        /// </summary>
        internal static List<int> CollectInBox(PlanetFactory factory, BPGratBox box)
        {
            List<int> result = new List<int>();
            if (factory == null || factory.vegePool == null) return result;
            VegeData[] pool = factory.vegePool;
            int cursor = Math.Min(factory.vegeCursor, pool.Length);
            bool degenerate = Mathf.Abs(box.x - box.z) < 0.01f && Mathf.Abs(box.y - box.w) < 0.01f;
            Vector3 point = Vector3.zero;
            if (degenerate) point = BlueprintUtils.GetDir(box.x, box.y);
            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].id != i) continue;
                if (!DecorationCodec.IsCopyableVege(pool[i])) continue;
                if (degenerate)
                {
                    Vector3 delta = pool[i].pos - point * pool[i].pos.magnitude;
                    if (delta.sqrMagnitude < 4f) result.Add(i);
                }
                else if (box.InGratBox(pool[i].pos))
                {
                    result.Add(i);
                }
            }
            return result;
        }

        internal static void CollectInAreas(BuildTool_BlueprintCopy tool, BPGratBox[] boxes, int areaCount, HashSet<int> ids)
        {
            if (tool == null || tool.factory == null || tool.factory.vegePool == null || boxes == null) return;
            VegeData[] pool = tool.factory.vegePool;
            int cursor = Math.Min(tool.factory.vegeCursor, pool.Length);
            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].id != i) continue;
                if (!DecorationCodec.IsCopyableVege(pool[i])) continue;
                if (InAnyArea(boxes, areaCount, pool[i].pos))
                {
                    ids.Add(i);
                }
            }
        }

        private static void CollectInAreasLegacy(BuildTool_BlueprintCopy tool, HashSet<int> ids)
        {
            if (tool == null || tool.factory == null || tool.factory.vegePool == null) return;
            VegeData[] pool = tool.factory.vegePool;
            int cursor = Math.Min(tool.factory.vegeCursor, pool.Length);
            int activeAreas = tool.curActiveAreaGratBoxCursor;
            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].id != i) continue;
                if (!DecorationCodec.IsCopyableVege(pool[i])) continue;
                if (InAnyArea(tool.tropicGratBoxRadRangeArr, activeAreas, pool[i].pos) ||
                    InAnyArea(tool.displayGratBoxArr, activeAreas, pool[i].pos))
                {
                    ids.Add(i);
                }
            }
        }

        private static bool InAnyArea(BPGratBox[] boxes, int count, Vector3 pos)
        {
            if (boxes == null || count <= 0) return false;
            int limit = Math.Min(count, boxes.Length);
            for (int i = 0; i < limit; i++)
            {
                if (boxes[i].InGratBox(pos)) return true;
            }
            return false;
        }

        private static int FindArea(BPGratBox[] areaBoxes, int areaCount, Vector3 pos)
        {
            int limit = Math.Min(areaCount, areaBoxes.Length);
            for (int i = 0; i < limit; i++)
            {
                if (areaBoxes[i].InGratBox(pos)) return i;
            }
            return -1;
        }

        internal static void BuildVegeOnlyGratBox(BuildTool_BlueprintCopy tool, HashSet<int> selected)
        {
            if (tool == null) return;
            tool.curActiveAreaGratBoxCursor = 0;
            BPGratBox bounding;
            if (!TryGetVegeBounding(tool, selected, out bounding)) return;
            bounding = ExtendBounding(bounding, tool.segment);
            int needed = BlueprintUtils.GetAreaCount(bounding.y, bounding.w, tool.segment);
            if (needed <= 0) return;
            if (tool.tropicGratBoxRadRangeArr == null || tool.displayGratBoxArr == null ||
                tool.tropicGratBoxRadRangeArr.Length < needed || tool.displayGratBoxArr.Length < needed)
            {
                DecorationLog.WarnOnce("box-too-large", "Decoration selection spans " + needed + " tropic areas; the copy tool supports at most " +
                    (tool.tropicGratBoxRadRangeArr != null ? tool.tropicGratBoxRadRangeArr.Length : 0) + ".");
                return;
            }
            tool.curActiveAreaGratBoxCursor = BlueprintUtils.SplitGratBoxInTropicAreas(bounding, tool.tropicGratBoxRadRangeArr, tool.displayGratBoxArr, tool.segment);
        }

        internal static bool BuildVegeOnlyBlueprint(BuildTool_BlueprintCopy tool, HashSet<int> selected)
        {
            if (tool == null || tool.blueprint == null) return false;
            BlueprintData blueprint = tool.blueprint;
            blueprint.ResetContentAsEmpty();
            BPGratBox bounding;
            if (!TryGetVegeBounding(tool, selected, out bounding) || tool.planet == null) return false;
            bounding = ExtendBounding(bounding, tool.segment);
            int segment = tool.segment;
            int areaCount = BlueprintUtils.GetAreaCount(bounding.y, bounding.w, segment);
            if (areaCount <= 0) return false;
            BPGratBox[] areaBoxes = new BPGratBox[areaCount];
            BPGratBox[] displayBoxes = new BPGratBox[areaCount];
            BlueprintUtils.SplitGratBoxInTropicAreas(bounding, areaBoxes, displayBoxes, segment);
            FillAreas(blueprint, areaBoxes, bounding, segment);
            List<BlueprintBuilding> buildings = new List<BlueprintBuilding>();
            AppendVeges(tool, tool.planet, areaBoxes, displayBoxes, areaCount, buildings, selected);
            int beforeCheck = buildings.Count;
            blueprint.buildings = buildings.ToArray();
            blueprint.CheckBuildingData();
            DecorationLog.Info("Vege-only blueprint: selected=" + selected.Count + " built=" + beforeCheck +
                " afterCheck=" + blueprint.buildings.Length + " areas=" + areaCount + " bounding=" + bounding +
                " selectedObjIds=" + (tool.selectedObjIds != null ? tool.selectedObjIds.Count : -1) + " hasReform=" + tool.hasReform);
            return blueprint.buildings.Length != 0;
        }

        internal static bool AppendSelectedOrAreaVeges(BuildTool_BlueprintCopy tool, HashSet<int> selected, BPGratBox blueprintBounding, bool hasBlueprintBounding, bool blueprintBoundingMerged)
        {
            if (tool == null || tool.factory == null || tool.blueprint == null || !tool.blueprint.isValid) return false;
            if (tool.curActiveAreaGratBoxCursor <= 0) return false;
            int segment = tool.segment;
            BPGratBox[] areaBoxes = null;
            BPGratBox[] displayBoxes = null;
            int areaCount = 0;
            bool useBlueprintBoxes = hasBlueprintBounding && blueprintBoundingMerged;
            if (useBlueprintBoxes)
            {
                areaCount = BlueprintUtils.GetAreaCount(blueprintBounding.y, blueprintBounding.w, segment);
                if (areaCount > 0 && tool.blueprint.areas != null && areaCount == tool.blueprint.areas.Length)
                {
                    areaBoxes = new BPGratBox[areaCount];
                    displayBoxes = new BPGratBox[areaCount];
                    BlueprintUtils.SplitGratBoxInTropicAreas(blueprintBounding, areaBoxes, displayBoxes, segment);
                }
                else
                {
                    useBlueprintBoxes = false;
                }
            }
            if (areaBoxes == null)
            {
                areaBoxes = tool.tropicGratBoxRadRangeArr;
                displayBoxes = tool.displayGratBoxArr;
                areaCount = tool.curActiveAreaGratBoxCursor;
            }
            HashSet<int> ids = new HashSet<int>(selected);
            if (useBlueprintBoxes) CollectInAreas(tool, displayBoxes, areaCount, ids);
            else CollectInAreasLegacy(tool, ids);
            if (ids.Count == 0) return false;

            List<BlueprintBuilding> buildings = new List<BlueprintBuilding>();
            if (tool.blueprint.buildings != null)
            {
                for (int i = 0; i < tool.blueprint.buildings.Length; i++) buildings.Add(tool.blueprint.buildings[i]);
            }
            int before = buildings.Count;
            // The legacy path keeps the tool's extended area boxes and its old
            // inclusion/find behaviour. The merged (new option) path uses the
            // blueprint's own snapped/display boxes so local offsets paste exactly.
            AppendVeges(tool, tool.planet, areaBoxes, useBlueprintBoxes ? displayBoxes : areaBoxes, areaCount, buildings, ids);
            if (buildings.Count == before) return false;
            tool.blueprint.buildings = buildings.ToArray();
            tool.blueprint.CheckBuildingData();
            DecorationLog.Info("Copied decorations: " + (buildings.Count - before));
            return true;
        }

        private static void AppendVeges(BuildTool_BlueprintCopy tool, PlanetData planet, BPGratBox[] areaBoxes, BPGratBox[] displayBoxes, int areaCount, List<BlueprintBuilding> buildings, HashSet<int> ids)
        {
            if (tool == null || tool.factory == null || planet == null || areaBoxes == null || displayBoxes == null) return;
            VegeData[] pool = tool.factory.vegePool;
            if (pool == null) return;
            int segment = tool.segment;
            float latitudeRadPerGrid = BlueprintUtils.GetLatitudeRadPerGrid(segment);
            int cursor = Math.Min(tool.factory.vegeCursor, pool.Length);
            int dropped = 0;
            float droppedMinLat = float.MaxValue, droppedMaxLat = float.MinValue;
            float droppedMinLng = float.MaxValue, droppedMaxLng = float.MinValue;
            foreach (int id in ids)
            {
                if (id <= 0 || id >= cursor || pool[id].id != id) continue;
                if (!DecorationCodec.IsCopyableVege(pool[id])) continue;
                // Native building generation assigns an area against the 0.5-grid
                // display boxes, while local offsets are measured from the snapped
                // area boxes. Mirror that so edge decorations are not dropped.
                int areaIndex = FindArea(displayBoxes, areaCount, pool[id].pos);
                if (areaIndex < 0) areaIndex = FindArea(areaBoxes, areaCount, pool[id].pos);
                if (areaIndex < 0)
                {
                    dropped++;
                    float lat = BlueprintUtils.GetLatitudeRad(pool[id].pos.normalized);
                    float lng = BlueprintUtils.GetLongitudeRad(pool[id].pos.normalized);
                    if (lat < droppedMinLat) droppedMinLat = lat;
                    if (lat > droppedMaxLat) droppedMaxLat = lat;
                    if (lng < droppedMinLng) droppedMinLng = lng;
                    if (lng > droppedMaxLng) droppedMaxLng = lng;
                    continue;
                }
                if (areaIndex < 0) continue;
                buildings.Add(DecorationCodec.MakeBuilding(planet, pool[id], buildings.Count, areaIndex, areaBoxes[areaIndex], segment, latitudeRadPerGrid));
            }
            if (dropped > 0)
            {
                DecorationLog.Info("Decoration copy dropped " + dropped +
                    " selected vegetation outside every blueprint area (lat " + droppedMinLat.ToString("F3") + ".." + droppedMaxLat.ToString("F3") +
                    ", lng " + droppedMinLng.ToString("F3") + ".." + droppedMaxLng.ToString("F3") + ", areas=" + areaCount + ").");
            }
        }

        /// <summary>
        /// Expand a native building/foundation bounding box so it also contains the
        /// selected decorations and vegetation. The result stays in the game's
        /// longitude convention ([-pi, pi], possibly wrapping); latitude is merged
        /// directly. Longitude is unwrapped around the native box centre so a range
        /// crossing the +/-pi seam is handled without inventing a huge span.
        /// </summary>
        internal static bool TryMergeVegeIntoBounding(BuildTool_BlueprintCopy tool, HashSet<int> selected, BPGratBox native, out BPGratBox merged)
        {
            merged = native;
            if (tool == null || tool.factory == null || tool.factory.vegePool == null || selected == null || selected.Count == 0) return false;
            float span = native.z - native.x;
            if (span < 0f) span += Mathf.PI * 2f;
            bool fullLng = span >= Mathf.PI * 2f - 0.01f;
            float center = 0f;
            float minLng = 0f, maxLng = 0f;
            if (!fullLng)
            {
                float nx = native.x, nz = native.z;
                if (nz < nx) nz += Mathf.PI * 2f;
                center = (nx + nz) * 0.5f;
                center = Mathf.Repeat(center + Mathf.PI, Mathf.PI * 2f) - Mathf.PI;
                nx = UnwrapLongitude(nx, center);
                nz = UnwrapLongitude(nz, center);
                minLng = Math.Min(nx, nz);
                maxLng = Math.Max(nx, nz);
            }
            float minLat = native.y, maxLat = native.w;
            bool any = false;
            VegeData[] pool = tool.factory.vegePool;
            int cursor = Math.Min(tool.factory.vegeCursor, pool.Length);
            foreach (int id in selected)
            {
                if (id <= 0 || id >= cursor || pool[id].id != id) continue;
                if (!DecorationCodec.IsCopyableVege(pool[id])) continue;
                Vector3 normalized = pool[id].pos.normalized;
                float latitudeRad = BlueprintUtils.GetLatitudeRad(normalized);
                if (!fullLng)
                {
                    float longitudeRad = UnwrapLongitude(BlueprintUtils.GetLongitudeRad(normalized), center);
                    if (longitudeRad < minLng) minLng = longitudeRad;
                    if (longitudeRad > maxLng) maxLng = longitudeRad;
                }
                if (latitudeRad < minLat) minLat = latitudeRad;
                if (latitudeRad > maxLat) maxLat = latitudeRad;
                any = true;
            }
            if (!any) return false;
            if (!fullLng)
            {
                merged.x = Mathf.Repeat(minLng + Mathf.PI, Mathf.PI * 2f) - Mathf.PI;
                merged.z = Mathf.Repeat(maxLng + Mathf.PI, Mathf.PI * 2f) - Mathf.PI;
                if (maxLng - minLng >= Mathf.PI * 2f - 0.01f) merged.z = merged.x + Mathf.PI * 2f;
            }
            merged.y = minLat;
            merged.w = maxLat;
            return true;
        }

        private static bool TryGetVegeBounding(BuildTool_BlueprintCopy tool, HashSet<int> selected, out BPGratBox bounding)
        {
            bounding = default(BPGratBox);
            if (tool == null || tool.factory == null || tool.factory.vegePool == null || selected == null || selected.Count == 0) return false;
            VegeData[] pool = tool.factory.vegePool;
            int cursor = Math.Min(tool.factory.vegeCursor, pool.Length);
            bool any = false;
            float minLat = float.MaxValue;
            float maxLat = float.MinValue;
            float minLng = float.MaxValue;
            float maxLng = float.MinValue;
            float origin = 0f;
            foreach (int id in selected)
            {
                if (id <= 0 || id >= cursor || pool[id].id != id) continue;
                Vector3 normalized = pool[id].pos.normalized;
                float latitudeRad = BlueprintUtils.GetLatitudeRad(normalized);
                float longitudeRad = BlueprintUtils.GetLongitudeRad(normalized);
                if (!any)
                {
                    origin = longitudeRad;
                    any = true;
                }
                longitudeRad = UnwrapLongitude(longitudeRad, origin);
                if (latitudeRad < minLat) minLat = latitudeRad;
                if (latitudeRad > maxLat) maxLat = latitudeRad;
                if (longitudeRad < minLng) minLng = longitudeRad;
                if (longitudeRad > maxLng) maxLng = longitudeRad;
            }
            if (!any) return false;
            bounding.x = Mathf.Repeat(minLng + Mathf.PI, Mathf.PI * 2f) - Mathf.PI;
            bounding.y = minLat;
            bounding.z = Mathf.Repeat(maxLng + Mathf.PI, Mathf.PI * 2f) - Mathf.PI;
            bounding.w = maxLat;
            if (maxLng - minLng >= 6.2821856f) bounding.z = bounding.x + Mathf.PI * 2f;
            return true;
        }

        private static float UnwrapLongitude(float longitudeRad, float origin)
        {
            float delta = longitudeRad - origin;
            if (delta > Mathf.PI) longitudeRad -= Mathf.PI * 2f;
            else if (delta < -Mathf.PI) longitudeRad += Mathf.PI * 2f;
            return longitudeRad;
        }

        private static BPGratBox ExtendBounding(BPGratBox bounding, int segment)
        {
            float longitudeRadPerGrid = BlueprintUtils.GetLongitudeRadPerGrid(bounding.startLatitudeRad, segment);
            float latitudeRadPerGrid = BlueprintUtils.GetLatitudeRadPerGrid(segment);
            float extendLng = Math.Max(3f - Mathf.RoundToInt(bounding.width / longitudeRadPerGrid) / 2, 1f);
            float extendLat = Math.Max(3f - Mathf.RoundToInt(bounding.height / latitudeRadPerGrid) / 2, 1f);
            return BlueprintUtils.GetExtendedGratBox(bounding, extendLng, extendLat);
        }

        // Mirrors the area layout of a normal game blueprint so the vanilla paste
        // geometry decoding rebuilds the same world positions and rotations.
        private static void FillAreas(BlueprintData blueprint, BPGratBox[] areaBoxes, BPGratBox bounding, int segment)
        {
            int count = areaBoxes.Length;
            blueprint.areas = new BlueprintArea[count];
            float latitudeRadPerGrid = BlueprintUtils.GetLatitudeRadPerGrid(segment);
            int mainIndex = 0;
            int mostSegments = 0;
            for (int i = 0; i < count; i++)
            {
                int longitudeSegmentCount = BlueprintUtils.GetLongitudeSegmentCount(BlueprintUtils.GetDir(areaBoxes[i].x, areaBoxes[i].y), segment);
                if (longitudeSegmentCount > mostSegments)
                {
                    mostSegments = longitudeSegmentCount;
                    mainIndex = i;
                }
            }
            Vector3 mainDir = BlueprintUtils.GetDir(areaBoxes[mainIndex].x, areaBoxes[mainIndex].y);
            int parentIndex = mainIndex;
            Vector3 parentDir = mainDir;
            for (int i = mainIndex - 1; i >= 0; i--)
            {
                FillChildArea(blueprint, areaBoxes, i, parentIndex, parentDir, segment, latitudeRadPerGrid);
                parentIndex = i;
                parentDir = BlueprintUtils.GetDir(areaBoxes[i].x, areaBoxes[i].y);
            }
            parentIndex = mainIndex;
            parentDir = mainDir;
            for (int i = mainIndex + 1; i < count; i++)
            {
                FillChildArea(blueprint, areaBoxes, i, parentIndex, parentDir, segment, latitudeRadPerGrid);
                parentIndex = i;
                parentDir = BlueprintUtils.GetDir(areaBoxes[i].x, areaBoxes[i].y);
            }

            int mainSegments = BlueprintUtils.GetLongitudeSegmentCount(mainDir, segment);
            float mainLngPerGrid = BlueprintUtils.GetLongitudeRadPerGrid(mainSegments, segment);
            BlueprintArea main = new BlueprintArea();
            main.index = mainIndex;
            main.parentIndex = -1;
            main.areaSegments = mainSegments;
            main.tropicAnchor = 0;
            main.anchorLocalOffsetX = 0;
            main.anchorLocalOffsetY = 0;
            main.width = (int)(areaBoxes[mainIndex].width / mainLngPerGrid + 1.5f);
            main.height = (int)(areaBoxes[mainIndex].height / latitudeRadPerGrid + 1.5f);
            blueprint.areas[mainIndex] = main;

            int totalHeight = 0;
            for (int i = 0; i < blueprint.areas.Length; i++) totalHeight += blueprint.areas[i].height;
            blueprint.dragBoxSize_x = main.width;
            blueprint.dragBoxSize_y = totalHeight;
            if (count == 1)
            {
                blueprint.cursorOffset_x = Mathf.RoundToInt(main.width * 0.5f - 0.01f);
                blueprint.cursorOffset_y = Mathf.RoundToInt(main.height * 0.5f - 0.01f);
            }
            else
            {
                float centerLat = (bounding.w - bounding.y) * 0.5f + bounding.y;
                blueprint.cursorOffset_x = Mathf.RoundToInt(main.width * 0.5f - 0.01f);
                blueprint.cursorOffset_y = Mathf.RoundToInt((centerLat - areaBoxes[mainIndex].y) / latitudeRadPerGrid);
            }
            blueprint.cursorTargetArea = mainIndex;
            blueprint.primaryAreaIdx = mainIndex;
        }

        private static void FillChildArea(BlueprintData blueprint, BPGratBox[] areaBoxes, int index, int parentIndex, Vector3 parentDir, int segment, float latitudeRadPerGrid)
        {
            Vector3 dir = BlueprintUtils.GetDir(areaBoxes[index].x, areaBoxes[index].y);
            int longitudeSegmentCount = BlueprintUtils.GetLongitudeSegmentCount(dir, segment);
            float longitudeRadPerGrid = BlueprintUtils.GetLongitudeRadPerGrid(longitudeSegmentCount, segment);
            BlueprintArea area = new BlueprintArea();
            area.index = index;
            area.parentIndex = parentIndex;
            area.areaSegments = longitudeSegmentCount;
            IntVector2 tropicAnchorOffset = BlueprintUtils.GetTropicAnchorOffset(dir, parentDir, areaBoxes[index].x, true, segment);
            area.tropicAnchor = tropicAnchorOffset.y;
            area.anchorLocalOffsetX = tropicAnchorOffset.x;
            area.anchorLocalOffsetY = Mathf.RoundToInt((areaBoxes[index].y - BlueprintUtils.GetLatitudeRad(parentDir)) / latitudeRadPerGrid);
            area.width = (int)(areaBoxes[index].width / longitudeRadPerGrid + 1.5f);
            area.height = (int)(areaBoxes[index].height / latitudeRadPerGrid + 1.5f);
            blueprint.areas[index] = area;
        }

        // ------------------------------------------------------------------
        // Copy previews: show selected (and currently dragged) vegetation as
        // blueprint preview models, coloured like building preselect/delete.
        // ------------------------------------------------------------------

        internal static void ShowVeges(BuildTool_BlueprintCopy tool, DecorationCopySession session)
        {
            if (tool == null || tool.factory == null || tool.planet == null || tool.planet.factoryModel == null) return;
            if (tool.factory.vegePool == null) return;

            HashSet<int> ids = new HashSet<int>(session.SnapshotSelectedIds());
            int method = (int)tool.currSelectMethod;
            if (method == 1 || method == 2)
            {
                List<int> boxIds = CollectInBox(tool.factory, tool.preSelectGratBox);
                for (int i = 0; i < boxIds.Count; i++)
                {
                    if (method == 1) ids.Add(boxIds[i]);
                    else ids.Remove(boxIds[i]);
                }
            }
            if (ids.Count == 0) return;

            VegeData[] pool = tool.factory.vegePool;
            int cursor = Math.Min(tool.factory.vegeCursor, pool.Length);
            foreach (int id in ids)
            {
                if (id <= 0 || id >= cursor || pool[id].id != id) continue;
                if (!DecorationCodec.IsCopyableVege(pool[id])) continue;
                AddVegePreview(tool, session, pool[id]);
            }

            tool.SyncAnimBuffer();
            BPGPUInstancingManager manager = tool.planet.factoryModel.bpgpuiManager;
            if (manager != null)
            {
                manager.animBuffer = tool.animBuffer;
                manager.SyncAllGPUBuffer();
            }
        }

        private static void AddVegePreview(BuildTool_BlueprintCopy tool, DecorationCopySession session, VegeData vege)
        {
            EnsurePreviewCapacity(tool);
            if (tool.bpPool == null || tool.bpCursor <= 0 || tool.bpCursor >= tool.bpPool.Length) return;
            int index = tool.bpCursor;
            tool.bpCursor = index + 1;
            if (tool.bpPool[index] == null) tool.bpPool[index] = new BuildPreview();
            BuildPreview bp = tool.bpPool[index];
            bp.ResetAll();
            ModelProto model = LDB.models != null ? LDB.models.Select((int)vege.modelIndex) : null;
            ItemProto sand = LDB.items != null ? LDB.items.Select(1099) : null;
            if (sand == null) return;
            bp.item = sand;
            bp.desc = model != null ? model.prefabDesc : null;
            bp.lpos = vege.pos;
            bp.lrot = vege.rot;
            bp.lpos2 = vege.pos;
            bp.lrot2 = vege.rot;
            bp.needModel = bp.desc != null && bp.desc.lodCount > 0;
            bp.previewIndex = index;
            bp.bpgpuiModelId = index;
            bp.condition = EBuildCondition.Ok;
            int method = (int)tool.currSelectMethod;
            if (method == 1 && !session.Contains(vege.id))
                bp.condition = EBuildCondition.BlueprintPreSelectObj;
            else if (method == 2 && session.Contains(vege.id))
                bp.condition = EBuildCondition.BlueprintDeleteSelectObj;
            tool.AddBPGPUIModel(bp);
        }

        private static void EnsurePreviewCapacity(BuildTool_BlueprintCopy tool)
        {
            if (tool.bpPool != null && tool.bpCursor > 0 && tool.bpCursor < tool.bpPool.Length) return;
            int newCapacity = tool.bpPool == null ? 256 : tool.bpPool.Length * 2;
            if (newCapacity <= tool.bpCursor) newCapacity = tool.bpCursor + 256;
            if (_setDisplayPreviewCapacity == null)
                _setDisplayPreviewCapacity = AccessTools.Method(typeof(BuildTool_BlueprintCopy), "SetDisplayPreviewCapacity");
            if (_setDisplayPreviewCapacity == null)
                throw new MissingMethodException("BuildTool_BlueprintCopy.SetDisplayPreviewCapacity not found");
            _setDisplayPreviewCapacity.Invoke(tool, new object[] { newCapacity });
        }
    }
}
