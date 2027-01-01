using System;
using System.Collections.Generic;
using BlueprintPlus.BulkRemoval;
using UnityEngine;

namespace BlueprintPlus.Decoration
{
    /// <summary>
    /// Lets the stock F1 (single) and F2 (area) dismantle tools remove
    /// decorations and vegetation too. The native preview list is kept for
    /// buildings; vegetation previews are appended with a non-zero condition so
    /// the native delete/query loops skip them, while the preview model still
    /// renders with the native dismantle material. Deletion and undo capture are
    /// handled explicitly here, using the same snapshot/removal primitives as
    /// Ctrl+X and F3.
    ///
    /// Vegetation follows the existing "facilities" filter checkbox: no extra
    /// toolbar control is added. F1 keeps building priority (a building hit is
    /// removed first; vegetation is targeted only when no building is hit).
    /// F2 skips vegetation when a storage/tank/station/battle-base preview could
    /// trigger the native confirmation/break path, so a partial native batch
    /// never leaves only vegetation deleted.
    /// </summary>
    internal static class DecorationDismantleSupport
    {
        private const int SingleCursor = 0;
        private const int AreaCursor = 1;
        private static BuildTool_Dismantle _queryBlockedTool;
        private static bool _queryBlocked;

        private static bool IsEnabled(BuildTool_Dismantle tool)
        {
            return tool != null && tool.factory != null && tool.actionBuild != null &&
                DecorationRuntime.Active && tool.filterFacility &&
                (tool.cursorType == SingleCursor || tool.cursorType == AreaCursor);
        }

        private static bool InputTriggered(BuildTool_Dismantle tool)
        {
            if (tool == null) return false;
            if (tool.cursorType == SingleCursor) return VFInput._buildConfirm.onDown;
            if (tool.cursorType == AreaCursor) return VFInput._buildConfirm.pressing;
            return false;
        }

        private static bool IsCopyable(PlanetFactory factory, int id)
        {
            if (factory == null || factory.vegePool == null || id <= 0 || id >= factory.vegePool.Length) return false;
            VegeData vege = factory.vegePool[id];
            return vege.id == id && DecorationCodec.IsCopyableVege(vege);
        }

        private static bool IsReachable(BuildTool_Dismantle tool, Vector3 pos)
        {
            try
            {
                Player player = tool != null ? tool.player : null;
                if (player == null || player.mecha == null) return false;
                float area = player.mecha.buildArea;
                return (pos - player.position).sqrMagnitude <= area * area;
            }
            catch
            {
                return false;
            }
        }

        private static int FindSingleVege(BuildTool_Dismantle tool)
        {
            if (tool == null || tool.controller == null || tool.castObjectId != 0) return 0;
            try
            {
                RaycastLogic rc = tool.controller.cmd.raycast;
                if (rc == null || rc.castAll == null) return 0;
                int count = Math.Min(rc.castAllCount, rc.castAll.Length);
                int best = 0;
                float bestDist = float.MaxValue;
                for (int i = 0; i < count; i++)
                {
                    RaycastData hit = rc.castAll[i];
                    if (hit.objType != EObjectType.Vegetable) continue;
                    int id = hit.objId;
                    if (!IsCopyable(tool.factory, id)) continue;
                    if (hit.rch.dist >= bestDist) continue;
                    if (!IsReachable(tool, tool.factory.vegePool[id].pos)) continue;
                    best = id;
                    bestDist = hit.rch.dist;
                }
                return best;
            }
            catch
            {
                return 0;
            }
        }

        private static List<int> CollectAreaVege(BuildTool_Dismantle tool)
        {
            var ids = new List<int>();
            if (tool == null || !tool.castGround) return ids;
            try
            {
                PlanetAuxData aux = tool.actionBuild != null ? tool.actionBuild.planetAux : null;
                if (aux == null || aux.activeGrid == null) return ids;
                Vector4 rect = aux.activeGrid.GratboxByCenterSize(tool.castGroundPos, tool.cursorSize);
                BPGratBox box = new BPGratBox { x = rect.x, y = rect.y, z = rect.z, w = rect.w };
                List<int> raw = DecorationSnapshotUtil.CollectInBox(tool.factory, box);
                if (raw == null) return ids;
                for (int i = 0; i < raw.Count; i++)
                {
                    int id = raw[i];
                    if (!IsCopyable(tool.factory, id)) continue;
                    if (!IsReachable(tool, tool.factory.vegePool[id].pos)) continue;
                    ids.Add(id);
                }
            }
            catch (Exception e)
            {
                DecorationLog.WarnOnce("dismantle-collect", "F1/F2 decoration target scan failed: " + e.Message);
            }
            return ids;
        }

        private static bool HasBlockingQuery(BuildTool_Dismantle tool)
        {
            if (tool == null || tool.cursorType != AreaCursor) return false;
            if (!BuildTool_Dismantle.showDemolishContainerQuery) return false;
            if (GameMain.preferences.instantDismantle && GameMain.sandboxToolsEnabled) return false;
            List<BuildPreview> previews = tool.buildPreviews;
            if (previews == null) return false;
            for (int i = 0; i < previews.Count; i++)
            {
                BuildPreview bp = previews[i];
                if (bp == null || bp.condition != 0 || bp.objId <= 0 || bp.desc == null) continue;
                PrefabDesc desc = bp.desc;
                if (desc.isStorage || desc.isTank || desc.isStation || desc.isBattleBase) return true;
            }
            return false;
        }

        private static bool IsQueryBlocked(BuildTool_Dismantle tool)
        {
            if (_queryBlockedTool == tool) return _queryBlocked;
            return HasBlockingQuery(tool);
        }

        private static List<int> GetTargetIds(BuildTool_Dismantle tool)
        {
            var ids = new List<int>();
            if (!IsEnabled(tool) || IsQueryBlocked(tool)) return ids;
            if (tool.cursorType == SingleCursor)
            {
                int id = FindSingleVege(tool);
                if (id > 0) ids.Add(id);
            }
            else if (tool.cursorType == AreaCursor)
            {
                ids = CollectAreaVege(tool);
            }
            return ids;
        }

        private static bool TryBuildPreview(BuildTool_Dismantle tool, int id, out BuildPreview preview)
        {
            preview = null;
            if (tool == null || !IsCopyable(tool.factory, id)) return false;
            VegeData vege = tool.factory.vegePool[id];
            ModelProto model = LDB.models != null ? LDB.models.Select((int)vege.modelIndex) : null;
            PrefabDesc desc = model != null ? model.prefabDesc : null;
            if (desc == null) return false;
            var bp = new BuildPreview();
            bp.item = LDB.items != null ? LDB.items.Select(DecorationCodec.SandItemId) : null;
            bp.desc = desc;
            bp.lpos = vege.pos;
            bp.lrot = vege.rot;
            bp.lpos2 = vege.pos;
            bp.lrot2 = vege.rot;
            bp.needModel = desc.lodCount > 0;
            bp.isConnNode = false;
            // Non-zero: native DismantleAction / DetermineMorePreviews skip it,
            // but UpdatePreviewModels still renders the red dismantle model.
            bp.condition = EBuildCondition.Failure;
            bp.objId = 0;
            preview = bp;
            return true;
        }

        /// <summary>Postfix of BuildTool_Dismantle.DeterminePreviews.</summary>
        internal static void AppendPreviews(BuildTool_Dismantle tool)
        {
            try
            {
                _queryBlockedTool = tool;
                _queryBlocked = HasBlockingQuery(tool);
                if (!IsEnabled(tool) || _queryBlocked) return;
                List<int> ids = GetTargetIds(tool);
                if (ids.Count == 0) return;
                int added = 0;
                for (int i = 0; i < ids.Count; i++)
                {
                    BuildPreview preview;
                    if (!TryBuildPreview(tool, ids[i], out preview)) continue;
                    tool.buildPreviews.Add(preview);
                    added++;
                }
                if (added == 0 || tool.actionBuild == null || tool.actionBuild.model == null) return;
                BuildModel model = tool.actionBuild.model;
                if (tool.cursorType == SingleCursor)
                {
                    VegeData vege = tool.factory.vegePool[ids[0]];
                    VegeProto proto = LDB.veges != null ? LDB.veges.Select((int)vege.protoId) : null;
                    model.cursorText = "拆除".Translate() + (proto != null ? proto.name : "") + "\r\n" + "连锁拆除提示".Translate();
                    model.cursorState = 0;
                }
                else if (tool.cursorType == AreaCursor && model.cursorState == 0)
                {
                    model.cursorText = "拆除".Translate() + " (" + tool.buildPreviews.Count + ")\r\n" + "连锁拆除提示".Translate();
                }
            }
            catch (Exception e)
            {
                DecorationLog.WarnOnce("dismantle-preview", "F1/F2 decoration preview failed: " + e.Message);
            }
        }

        /// <summary>Captures the vegetation this F1/F2 action is about to delete, before the native call.</summary>
        internal static List<DecorationVegetationSnapshot> CapturePendingSnapshots(BuildTool_Dismantle tool)
        {
            var result = new List<DecorationVegetationSnapshot>();
            try
            {
                if (BlueprintTweaks.FactoryUndo.UndoManager.IgnoreAllEvents.Value) return result;
                if (!IsEnabled(tool) || IsQueryBlocked(tool) || !InputTriggered(tool)) return result;
                List<int> ids = GetTargetIds(tool);
                for (int i = 0; i < ids.Count; i++)
                {
                    DecorationVegetationSnapshot snap;
                    if (DecorationSnapshotUtil.TryCapture(tool.factory, ids[i], out snap) && snap != null)
                        result.Add(snap);
                }
            }
            catch (Exception e)
            {
                DecorationLog.WarnOnce("dismantle-capture", "F1/F2 decoration snapshot capture failed: " + e.Message);
            }
            return result;
        }

        /// <summary>Postfix of BuildTool_Dismantle.DismantleAction.</summary>
        internal static int DeleteAfterAction(BuildTool_Dismantle tool)
        {
            try
            {
                if (BlueprintTweaks.FactoryUndo.UndoManager.IgnoreAllEvents.Value) return 0;
                if (!IsEnabled(tool) || IsQueryBlocked(tool) || !InputTriggered(tool)) return 0;
                List<int> ids = GetTargetIds(tool);
                if (ids.Count == 0) return 0;
                int removed = 0;
                for (int i = 0; i < ids.Count; i++)
                {
                    if (!IsCopyable(tool.factory, ids[i])) continue;
                    if (DecorationSnapshotUtil.Remove(tool.factory, ids[i])) removed++;
                }
                if (removed > 0)
                    DecorationLog.Info("F" + (tool.cursorType + 1) + " dismantled decorations: " + removed);
                return removed;
            }
            catch (Exception e)
            {
                DecorationLog.WarnOnce("dismantle-delete", "F1/F2 decoration deletion failed: " + e.Message);
                return 0;
            }
        }
    }
}
