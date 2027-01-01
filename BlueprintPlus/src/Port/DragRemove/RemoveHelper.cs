using System;
using System.Collections.Generic;
using BlueprintTweaks.FactoryUndo;
using BlueprintPlus.BulkRemoval;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintPlus.Decoration;
using UnityEngine;

namespace BlueprintTweaks
{
    // Shared dismantle path for drag remove, Ctrl+X blueprint selection and
    // factory undo. The blueprint is captured before deletion, but the undo
    // entry is projected onto and committed for the objects that were REALLY
    // deleted (partial success included).
    public static class RemoveHelper
    {
        public static bool ShouldExcludeStations => BlueprintTweaksPlugin.excludeStations.Value;

        /// <summary>Legacy entry point (drag remove, undo/redo replay): planned ids only.</summary>
        public static DismantleResult SwitchDelete(PlanetFactory factory, List<int> objectIds, bool excludeStations)
        {
            return ExecutePlannedRemoval(factory, objectIds, excludeStations, null, null);
        }

        /// <summary>
        /// Main-thread execution kernel. All arguments and the snapshot were
        /// frozen on the main thread; the planner itself never runs here.
        /// </summary>
        public static DismantleResult ExecutePlannedRemoval(
            PlanetFactory factory,
            IReadOnlyList<int> plannedIds,
            bool excludeStations,
            RemovalSnapshot expectedSnapshot,
            IReadOnlyList<DecorationVegetationSnapshot> vegetation)
        {
            int plannedCount = plannedIds == null ? 0 : plannedIds.Count;
            int vegetationCount = vegetation == null ? 0 : vegetation.Count;
            DismantleResult result = new DismantleResult(plannedCount + vegetationCount);
            if (factory == null || (plannedCount == 0 && vegetationCount == 0)) return result;

            var ledger = new RemovalLedger();
            PlayerAction_Build actionBuild = GameMain.mainPlayer?.controller?.actionBuild;

            if (actionBuild == null || !RuntimeState.WorldEditsAllowed)
            {
                for (int i = 0; i < plannedCount; i++)
                {
                    int id = plannedIds[i];
                    ledger.Add(id, id > 0 ? "building" : "prebuild", RemovalOutcome.Excluded, RemovalPhase.Precheck, "world edits not allowed");
                    result.ExcludedIds.Add(id);
                    result.SkippedIds.Add(id);
                }
                for (int i = 0; i < vegetationCount; i++)
                {
                    DecorationVegetationSnapshot snap = vegetation[i];
                    ledger.Add(snap == null ? 0 : snap.Id, "vegetation", RemovalOutcome.Excluded, RemovalPhase.Precheck, "world edits not allowed");
                }
                result.ExcludedVegetationCount = vegetationCount;
                return result;
            }

            BuildTool tool = actionBuild.noneTool;

            // ---------- precheck (no live mutation) ----------
            var eligibleBuildings = new List<int>(plannedCount);
            var expectedNodes = new Dictionary<int, RemovalNode>(plannedCount);
            for (int i = 0; i < plannedCount; i++)
            {
                int id = plannedIds[i];
                if (id == 0)
                {
                    ledger.Add(0, "building", RemovalOutcome.Excluded, RemovalPhase.Precheck, "id 0 is a placeholder");
                    result.ExcludedIds.Add(0);
                    result.SkippedIds.Add(0);
                    continue;
                }

                RemovalNode expected = null;
                if (expectedSnapshot != null) expectedSnapshot.TryGet(id, out expected);
                bool present = RemovalSnapshotBuilder.TryReadNode(factory, tool, id, out RemovalNode live);
                if (expected == null && present) expected = live; // legacy call: freeze identity now
                if (expected != null) expectedNodes[id] = expected;

                PrecheckStatus status = RemovalClassification.Precheck(
                    present,
                    expected == null || (live != null && expected.SameIdentity(live)),
                    excludeStations && (present ? live.IsStation : (expected != null && expected.IsStation)));

                string kind = id > 0 ? "building" : "prebuild";
                if (status == PrecheckStatus.Ready)
                {
                    eligibleBuildings.Add(id);
                    continue;
                }
                RecordPrecheck(ledger, result, id, kind, status);
            }

            var eligibleVegetation = new List<DecorationVegetationSnapshot>(vegetationCount);
            for (int i = 0; i < vegetationCount; i++)
            {
                DecorationVegetationSnapshot snap = vegetation[i];
                if (snap == null || snap.Id == 0)
                {
                    ledger.Add(0, "vegetation", RemovalOutcome.Excluded, RemovalPhase.Precheck, "invalid vegetation snapshot");
                    result.ExcludedVegetationCount++;
                    continue;
                }
                if (!DecorationRuntime.Active)
                {
                    ledger.Add(snap.Id, "vegetation", RemovalOutcome.Excluded, RemovalPhase.Precheck, "decoration runtime inactive");
                    result.ExcludedVegetationCount++;
                    continue;
                }
                if (!DecorationSnapshotUtil.TryCapture(factory, snap.Id, out DecorationVegetationSnapshot liveV))
                {
                    ledger.Add(snap.Id, "vegetation", RemovalOutcome.AlreadyGone, RemovalPhase.Precheck);
                    result.AlreadyGoneVegetationCount++;
                    continue;
                }
                if (!DecorationSnapshotUtil.SameIdentity(snap, liveV))
                {
                    ledger.Add(snap.Id, "vegetation", RemovalOutcome.Stale, RemovalPhase.Precheck, "vegetation identity mismatch");
                    result.StaleIds.Add(snap.Id);
                    result.SkippedIds.Add(snap.Id);
                    continue;
                }
                eligibleVegetation.Add(snap);
            }

            // ---------- undo capture (before any deletion) ----------
            BlueprintData capturedBlueprint = null;
            List<int> capturedOrder = null;
            Vector3 capturedAnchor = Vector3.zero;
            bool undoWanted = ModConfig.FactoryUndo.Value && !UndoManager.IgnoreAllEvents.Value;
            if (undoWanted && eligibleBuildings.Count > 0)
            {
                try
                {
                    // Undo captures a BUILDINGS-ONLY blueprint. While the
                    // decoration copy session is alive, GenerateBlueprintData
                    // would append every vegetation inside the generated area
                    // boxes (and the committed deco selection) as placeholder
                    // buildings; rebuilding that undo would replant vegetation
                    // a second time on top of the explicit vegetation restore.
                    // Drop that transient copy session for the capture; the
                    // caller's vegetation snapshots were already captured.
                    BuildTool_BlueprintCopy copyTool = actionBuild.blueprintCopyTool;
                    if (copyTool != null)
                    {
                        try { DecorationRuntime.DropSessionSelection(copyTool); }
                        catch (Exception dropError)
                        {
                            BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                                "BulkRemoval could not drop the decoration copy session before undo capture: " + dropError.Message);
                        }
                    }

                    List<int> ordered = new List<int>(eligibleBuildings);
                    BlueprintData blueprint = UndoUtils.GenerateBlueprint(ordered, out Vector3 anchor);
                    if (blueprint != null && blueprint.buildings != null &&
                        blueprint.buildings.Length == ordered.Count && blueprint.buildings.Length > 0 &&
                        !anchor.Equals(Vector3.zero))
                    {
                        capturedBlueprint = blueprint;
                        capturedOrder = ordered;
                        capturedAnchor = anchor;
                    }
                    else
                    {
                        BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                            "BulkRemoval undo snapshot unavailable: blueprint buildings=" +
                            (blueprint == null || blueprint.buildings == null ? -1 : blueprint.buildings.Length) +
                            ", eligible buildings=" + ordered.Count + ", anchor=" + anchor +
                            ". Deleted buildings will not be undoable.");
                    }
                }
                catch (Exception e)
                {
                    BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("BulkRemoval could not capture undo blueprint: " + e.Message + "\n" + e.StackTrace);
                }
            }

            // ---------- execute (main thread, per-item identity revalidation) ----------
            var deletedBuildings = new List<int>(eligibleBuildings.Count);
            var deletedVegetation = new List<DecorationVegetationSnapshot>(eligibleVegetation.Count);
            bool deletedStation = false;

            using (UndoManager.IgnoreAllEvents.On())
            {
                for (int i = 0; i < eligibleBuildings.Count; i++)
                {
                    int id = eligibleBuildings[i];
                    string kind = id > 0 ? "building" : "prebuild";
                    bool presentNow = RemovalSnapshotBuilder.TryReadNode(factory, tool, id, out RemovalNode live);
                    if (!presentNow)
                    {
                        ledger.Add(id, kind, RemovalOutcome.AlreadyGone, RemovalPhase.Execute);
                        result.AlreadyGoneIds.Add(id);
                        result.SkippedIds.Add(id);
                        continue;
                    }
                    expectedNodes.TryGetValue(id, out RemovalNode expected);
                    if (expected != null && !expected.SameIdentity(live))
                    {
                        ledger.Add(id, kind, RemovalOutcome.Stale, RemovalPhase.Execute, "identity changed before delete");
                        result.StaleIds.Add(id);
                        result.SkippedIds.Add(id);
                        continue;
                    }
                    if (excludeStations && live.IsStation)
                    {
                        ledger.Add(id, kind, RemovalOutcome.Excluded, RemovalPhase.Execute, "station exclusion");
                        result.ExcludedIds.Add(id);
                        result.SkippedIds.Add(id);
                        continue;
                    }

                    bool ok = false;
                    bool threw = false;
                    Exception error = null;
                    try
                    {
                        ok = actionBuild.DoDismantleObject(id);
                    }
                    catch (Exception e)
                    {
                        threw = true;
                        error = e;
                    }

                    if (ok)
                    {
                        ledger.Add(id, kind, RemovalOutcome.DeletedNow, RemovalPhase.Execute);
                        deletedBuildings.Add(id);
                        if (live.IsStation) deletedStation = true;
                    }
                    else
                    {
                        bool presentAfter = RemovalSnapshotBuilder.TryReadNode(factory, tool, id, out _);
                        RemovalOutcome outcome = RemovalClassification.AfterCall(false, threw, presentAfter);
                        string detail = error == null ? "DoDismantleObject returned false" : error.GetType().Name + ": " + error.Message;
                        ledger.Add(id, kind, outcome, RemovalPhase.Execute, detail);
                        if (outcome == RemovalOutcome.AlreadyGone)
                        {
                            result.AlreadyGoneIds.Add(id);
                            result.SkippedIds.Add(id);
                        }
                        else
                        {
                            result.FailedIds.Add(id);
                            BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                                "BulkRemoval failed: id=" + id + " kind=" + kind + " phase=Execute threw=" + threw + " detail=" + detail);
                        }
                    }
                }

                for (int i = 0; i < eligibleVegetation.Count; i++)
                {
                    DecorationVegetationSnapshot snap = eligibleVegetation[i];
                    if (!DecorationSnapshotUtil.TryCapture(factory, snap.Id, out DecorationVegetationSnapshot liveV))
                    {
                        ledger.Add(snap.Id, "vegetation", RemovalOutcome.AlreadyGone, RemovalPhase.Execute);
                        result.AlreadyGoneVegetationCount++;
                        continue;
                    }
                    if (!DecorationSnapshotUtil.SameIdentity(snap, liveV))
                    {
                        ledger.Add(snap.Id, "vegetation", RemovalOutcome.Stale, RemovalPhase.Execute, "identity changed before delete");
                        result.StaleIds.Add(snap.Id);
                        result.SkippedIds.Add(snap.Id);
                        continue;
                    }

                    bool ok = false;
                    bool threw = false;
                    Exception error = null;
                    try
                    {
                        ok = DecorationSnapshotUtil.Remove(factory, snap.Id);
                    }
                    catch (Exception e)
                    {
                        threw = true;
                        error = e;
                    }

                    if (ok)
                    {
                        ledger.Add(snap.Id, "vegetation", RemovalOutcome.DeletedNow, RemovalPhase.Execute);
                        deletedVegetation.Add(snap);
                    }
                    else
                    {
                        bool presentAfter = DecorationSnapshotUtil.TryCapture(factory, snap.Id, out _);
                        RemovalOutcome outcome = RemovalClassification.AfterCall(false, threw, presentAfter);
                        string detail = error == null ? "RemoveVegetation returned false" : error.GetType().Name + ": " + error.Message;
                        ledger.Add(snap.Id, "vegetation", outcome, RemovalPhase.Execute, detail);
                        if (outcome == RemovalOutcome.AlreadyGone)
                        {
                            result.AlreadyGoneVegetationCount++;
                        }
                        else
                        {
                            result.FailedVegetationCount++;
                            BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                                "BulkRemoval failed: vegetation id=" + snap.Id + " phase=Execute threw=" + threw + " detail=" + detail);
                        }
                    }
                }
            }

            result.DeletedIds.AddRange(deletedBuildings);
            result.DeletedVegetationCount = deletedVegetation.Count;

            // ---------- undo commit: ONLY the actually deleted subset ----------
            if (undoWanted)
            {
                CommitUndo(factory, ledger, result, deletedBuildings, deletedVegetation,
                    capturedBlueprint, capturedOrder, capturedAnchor, deletedStation);
            }

            // ---------- summary log ----------
            if (result.FailedIds.Count > 0 || result.StaleIds.Count > 0 || result.ExcludedIds.Count > 0 ||
                result.FailedVegetationCount > 0)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                    "BulkRemoval finished with issues: planned buildings=" + plannedCount + " deleted=" + result.DeletedIds.Count +
                    " alreadyGone=" + result.AlreadyGoneIds.Count + " stale=" + result.StaleIds.Count +
                    " excluded=" + result.ExcludedIds.Count + " failed=" + result.FailedIds.Count +
                    "; vegetation planned=" + vegetationCount + " deleted=" + deletedVegetation.Count +
                    " alreadyGone=" + result.AlreadyGoneVegetationCount + " failed=" + result.FailedVegetationCount);
            }
            else
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo(
                    "BulkRemoval: planned buildings=" + plannedCount + " deleted=" + result.DeletedIds.Count +
                    " alreadyGone=" + result.AlreadyGoneIds.Count +
                    "; vegetation planned=" + vegetationCount + " deleted=" + deletedVegetation.Count +
                    " alreadyGone=" + result.AlreadyGoneVegetationCount);
            }

            return result;
        }

        private static void RecordPrecheck(RemovalLedger ledger, DismantleResult result, int id, string kind, PrecheckStatus status)
        {
            switch (status)
            {
                case PrecheckStatus.AlreadyGone:
                    ledger.Add(id, kind, RemovalOutcome.AlreadyGone, RemovalPhase.Precheck);
                    result.AlreadyGoneIds.Add(id);
                    result.SkippedIds.Add(id);
                    break;
                case PrecheckStatus.Stale:
                    ledger.Add(id, kind, RemovalOutcome.Stale, RemovalPhase.Precheck, "identity mismatch");
                    result.StaleIds.Add(id);
                    result.SkippedIds.Add(id);
                    break;
                case PrecheckStatus.Excluded:
                    ledger.Add(id, kind, RemovalOutcome.Excluded, RemovalPhase.Precheck, "excluded by policy");
                    result.ExcludedIds.Add(id);
                    result.SkippedIds.Add(id);
                    break;
                default:
                    result.ExcludedIds.Add(id);
                    result.SkippedIds.Add(id);
                    break;
            }
        }

        private static void CommitUndo(
            PlanetFactory factory,
            RemovalLedger ledger,
            DismantleResult result,
            List<int> deletedBuildings,
            List<DecorationVegetationSnapshot> deletedVegetation,
            BlueprintData capturedBlueprint,
            List<int> capturedOrder,
            Vector3 capturedAnchor,
            bool deletedStation)
        {
            if (deletedBuildings.Count == 0 && deletedVegetation.Count == 0) return;

            try
            {
                PlayerUndo history = UndoManager.GetCurrentPlayerData();
                if (history == null) return;

                BlueprintData undoBlueprint = null;
                Vector3[] dots = null;

                if (deletedBuildings.Count > 0)
                {
                    if (capturedBlueprint == null || capturedOrder == null)
                    {
                        BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                            "BulkRemoval: " + deletedBuildings.Count +
                            " building(s) were deleted but no usable blueprint snapshot exists; those buildings are NOT undoable.");
                    }
                    else if (BlueprintProjection.TryProject(capturedBlueprint, capturedOrder, deletedBuildings,
                                 out BlueprintData projected, out int kept, out string error) &&
                             kept == deletedBuildings.Count)
                    {
                        undoBlueprint = projected;
                        dots = new[] { capturedAnchor };
                    }
                    else
                    {
                        BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                            "BulkRemoval: could not project the blueprint onto the actually deleted subset (" + error +
                            "); building undo skipped, vegetation undo kept if any.");
                    }
                }

                if (undoBlueprint == null && deletedVegetation.Count == 0) return;

                var undo = new UndoDismantle(
                    history,
                    new List<int>(deletedBuildings),
                    undoBlueprint ?? BlueprintData.CreateNew(),
                    dots ?? new[] { capturedAnchor },
                    0f,
                    deletedVegetation,
                    deletedStation);
                history.AddUndoItem(undo);

                BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo(
                    "BulkRemoval undo recorded: deleted buildings=" + deletedBuildings.Count +
                    ", vegetation=" + deletedVegetation.Count + " (only actually deleted items are tracked).");
            }
            catch (Exception e)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("BulkRemoval could not commit undo data: " + e.Message + "\n" + e.StackTrace);
            }
        }

        public static bool ContainsStation(PlanetFactory factory, IEnumerable<int> objectIds)
        {
            if (factory == null || objectIds == null) return false;
            foreach (int objectId in objectIds)
            {
                int modelIndex;
                if (objectId > 0)
                {
                    if (objectId >= factory.entityPool.Length || factory.entityPool[objectId].id != objectId) continue;
                    modelIndex = factory.entityPool[objectId].modelIndex;
                }
                else if (objectId < 0)
                {
                    int prebuildIndex = -objectId;
                    if (prebuildIndex >= factory.prebuildPool.Length || factory.prebuildPool[prebuildIndex].id != prebuildIndex) continue;
                    modelIndex = factory.prebuildPool[prebuildIndex].modelIndex;
                }
                else
                {
                    continue;
                }

                ModelProto model = LDB.models.Select(modelIndex);
                if (model?.prefabDesc != null && model.prefabDesc.isStation) return true;
            }
            return false;
        }
    }
}
