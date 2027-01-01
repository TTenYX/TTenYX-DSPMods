using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BlueprintPlus.BulkRemoval;
using BlueprintPlus.Decoration;

namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// Undo record backed by a blueprint snapshot. Undoing removes the objects
    /// currently tracked; redoing opens the paste tool with the snapshot and
    /// builds the blueprint again at the recorded rotation and snapped dots.
    /// </summary>
    public class UndoBlueprint : UndoBuild
    {
        protected BlueprintData blueprintData;
        protected Vector3[] snapshotDots;
        protected float snapshotYaw;
        /// <summary>Vegetation actually planted by the paste this action tracks (paste Undo removes them, Redo recaptures new ids).</summary>
        protected readonly List<DecorationVegetationSnapshot> trackedVegetation = new List<DecorationVegetationSnapshot>();
        /// <summary>Entries actually committed by the original paste; null on legacy records that replay the whole blueprint.</summary>
        protected readonly bool[] committedEntries;

        public UndoBlueprint(PlayerUndo undoData, IEnumerable<int> objectIds, BlueprintData blueprint, Vector3[] dotsSnapped, float yaw)
            : base(undoData, objectIds)
        {
            blueprintData = blueprint;
            snapshotDots = dotsSnapped;
            snapshotYaw = yaw;
        }

        /// <summary>
        /// Paste variant: additionally tracks the decoration ids actually
        /// planted by that paste (from DecorationPasteRecorder.CapturedIds).
        /// objId=0 decoration placeholders must never enter objectIds.
        /// </summary>
        public UndoBlueprint(PlayerUndo undoData, IEnumerable<int> objectIds, BlueprintData blueprint, Vector3[] dotsSnapped, float yaw,
            IEnumerable<int> decorationIds, bool[] committedEntries = null)
            : this(undoData, objectIds, blueprint, dotsSnapped, yaw)
        {
            CaptureTrackedVegetation(decorationIds);
            if (committedEntries != null) this.committedEntries = (bool[])committedEntries.Clone();
        }

        protected void CaptureTrackedVegetation(IEnumerable<int> decorationIds)
        {
            trackedVegetation.Clear();
            if (decorationIds == null) return;
            PlanetFactory factory = GameMain.localPlanet?.factory;
            foreach (int id in decorationIds)
            {
                if (id == 0) continue;
                if (DecorationSnapshotUtil.TryCapture(factory, id, out DecorationVegetationSnapshot snap) && snap != null)
                {
                    trackedVegetation.Add(snap);
                    DecorationPasteUndoPositions.Track(factory, snap);
                }
                else
                    BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("UndoBlueprint: planted decoration id " + id + " could not be snapshotted for undo.");
            }
        }

        public override bool Undo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            // UndoExcludeStations refuses the whole paste action, not only its
            // buildings: do not remove the plants this paste placed either.
            if (tracksStation && BlueprintTweaksPlugin.undoExcludeStations.Value)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo("Undo skipped: the action involves a logistics station and UndoExcludeStations is enabled.");
                return false;
            }

            bool hasBuildings = trackedIds != null && trackedIds.Count > 0;
            bool buildingsOk = !hasBuildings || EraseTrackedObjects(factory);

            int failed = 0;
            int stale = 0;
            for (int i = trackedVegetation.Count - 1; i >= 0; i--)
            {
                DecorationVegetationSnapshot snap = trackedVegetation[i];
                if (snap == null) { trackedVegetation.RemoveAt(i); continue; }
                if (!DecorationSnapshotUtil.TryCapture(factory, snap.Id, out DecorationVegetationSnapshot live))
                {
                    // Already gone: nothing left to undo for this tree.
                    trackedVegetation.RemoveAt(i);
                    continue;
                }
                if (!DecorationPasteUndoPositions.Matches(factory, snap, live))
                {
                    stale++;
                    trackedVegetation.RemoveAt(i);
                    BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("UndoBlueprint: decoration id " + snap.Id + " no longer matches its snapshot; left untouched.");
                    continue;
                }
                if (DecorationSnapshotUtil.Remove(factory, snap.Id))
                {
                    trackedVegetation.RemoveAt(i);
                }
                else
                {
                    bool presentAfter = DecorationSnapshotUtil.TryCapture(factory, snap.Id, out _);
                    if (!presentAfter) trackedVegetation.RemoveAt(i);
                    else
                    {
                        failed++;
                        BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("UndoBlueprint: failed to remove planted decoration id " + snap.Id + ".");
                    }
                }
            }

            bool ok = buildingsOk && failed == 0 && stale == 0;
            if (ok) StopTrackingChanges();
            else BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("UndoBlueprint undo incomplete: buildingsOk=" + buildingsOk + " failedDecor=" + failed + " staleDecor=" + stale);
            return ok;
        }

        public override bool Redo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            bool ok = RebuildFromBlueprint(actionBuild);
            if (!ok) return false;

            // The paste tool re-planted the blueprint's decoration placeholders;
            // the recorder holds exactly the ids planted by that paste.
            trackedVegetation.Clear();
            try
            {
                IReadOnlyList<int> planted = DecorationPasteRecorder.CapturedIds;
                if (planted != null && planted.Count > 0) CaptureTrackedVegetation(planted);
            }
            catch (Exception e)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("UndoBlueprint: could not read planted decoration ids after redo: " + e.Message);
            }
            if (trackedVegetation.Count > 0) StartTrackingChanges();
            return true;
        }

        public override bool IsEmpty()
        {
            return (trackedIds == null || trackedIds.Count == 0) && trackedVegetation.Count == 0;
        }

        /// <summary>Deletes the objects currently represented by this action.</summary>
        protected bool EraseTrackedObjects(PlanetFactory factory)
        {
            if (tracksStation && BlueprintTweaksPlugin.undoExcludeStations.Value)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo("Redo skipped: the action involves a logistics station and UndoExcludeStations is enabled.");
                return false;
            }

            DismantleResult result;
            // Suppress recording while replaying an undo/redo action. The
            // guard wraps the whole call because SwitchDelete captures its
            // pending record before entering its own IgnoreAllEvents lease.
            using (UndoManager.IgnoreAllEvents.On())
            {
                result = RemoveHelper.SwitchDelete(factory, trackedIds, excludeStations: false);
            }
            // AlreadyGone is tolerated (planned item no longer exists); real
            // failures and stale identities make the replay incomplete.
            if (result.FailedIds.Count > 0 || result.StaleIds.Count > 0 || result.ExcludedIds.Count > 0)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                    $"Redo dismantle was incomplete: {result.DeletedIds.Count}/{result.Requested} deleted, {result.FailedIds.Count} failed, {result.StaleIds.Count} stale, {result.ExcludedIds.Count} excluded, {result.AlreadyGoneIds.Count} already gone.");
                return false;
            }

            StopTrackingBuilds();
            return true;
        }

        /// <summary>Re-creates the saved blueprint with the blueprint paste tool.</summary>
        protected bool RebuildFromBlueprint(PlayerAction_Build actionBuild)
        {
            if (blueprintData == null || snapshotDots == null || snapshotDots.Length == 0)
                return false;
            if (tracksStation && BlueprintTweaksPlugin.undoExcludeStations.Value)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo("Undo/redo placement skipped: the action contains a logistics station and UndoExcludeStations is enabled.");
                return false;
            }

            BuildTool_BlueprintPaste pasteTool = actionBuild.blueprintPasteTool;
            BlueprintData previousBlueprint = pasteTool.blueprint?.Clone();
            string previousPath = pasteTool.blueprintPath;

            bool success = false;
            try
            {
                using (UndoManager.SuppressUI.On())
                {
                    // BuildTool._OnOpen is protected; the runtime game assembly is
                    // not publicized, so call it through reflection.
                    MethodInfo open = AccessTools.Method(pasteTool.GetType(), "_OnOpen");
                    if (open == null) return false;
                    open.Invoke(pasteTool, null);
                    pasteTool.InitTool();
                }

                LoadPasteSnapshot(pasteTool);
                success = ExecutePaste(pasteTool, actionBuild);

                trackedIds.Clear();
                for (int i = 0; i < pasteTool.bpCursor; i++)
                {
                    int objId = pasteTool.bpPool[i].objId;
                    // Decoration placeholders keep objId=0; they are not factory
                    // objects (vegetation is tracked separately via the recorder).
                    if (objId == 0) continue;
                    PlanetFactory pasteFactory = pasteTool.factory;
                    if (objId < 0 && pasteFactory != null && pasteFactory.prebuildPool != null &&
                        -objId < pasteFactory.prebuildPool.Length && pasteFactory.prebuildPool[-objId].id != -objId)
                    {
                        // Instant-build mods already turned this prebuild into an entity.
                        objId = InstantBuildMap.Resolve(objId);
                    }
                    trackedIds.Add(objId);
                }
                InstantBuildMap.Clear();

                if (trackedIds.Count > 0)
                    StartTrackingChanges();
            }
            finally
            {
                if (pasteTool.anchorObj != null && pasteTool.anchorObj.gameObject != null)
                    pasteTool.anchorObj.gameObject.SetActive(false);

                pasteTool.ResetStatesOnClose();
                // A failed/partial redo leaves error tips recorded in the tool's
                // _tmpErrorTipsCursor while rootGridErrors is still null. The vanilla
                // UIBpPasteTipController.Refresh() then throws NullReferenceException
                // every frame (IL_05C3). Clear that transient error state once the redo
                // attempt is over so the tip controller returns to a clean state.
                try { pasteTool.ClearErrorMessage(true); } catch { }
                pasteTool.blueprint = previousBlueprint;
                pasteTool.blueprintPath = previousPath;
            }

            return success;
        }

        private void LoadPasteSnapshot(BuildTool_BlueprintPaste pasteTool)
        {
            pasteTool.yaw = snapshotYaw;

            Vector3[] destination = pasteTool.dotsSnapped;
            Array.Clear(destination, 0, destination.Length);
            for (int i = 0; i < snapshotDots.Length; i++)
                destination[i] = snapshotDots[i];
            pasteTool.dotsCursor = snapshotDots.Length;

            pasteTool.blueprint = blueprintData;
            pasteTool.cursorValid = true;
            pasteTool.GenerateBlueprintGratBoxes();
            pasteTool.DeterminePreviewsPrestage(true);
            BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo("UndoBlueprint redo state: dots=" + pasteTool.dotsCursor +
                " bpCursor=" + pasteTool.bpCursor + " buildings=" + (blueprintData.buildings == null ? -1 : blueprintData.buildings.Length) +
                " yaw=" + pasteTool.yaw + " result=" + pasteTool.result);
        }

        private bool ExecutePaste(BuildTool_BlueprintPaste pasteTool, PlayerAction_Build actionBuild)
        {
            using (UndoManager.IgnoreAllEvents.On())
            {
                bool prestage = pasteTool.CheckBuildConditionsPrestage();
                if (!prestage)
                {
                    BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("UndoBlueprint redo: CheckBuildConditionsPrestage=false, bpCursor=" +
                        pasteTool.bpCursor + " dots=" + pasteTool.dotsCursor + " cursorValid=" + pasteTool.cursorValid);
                    return false;
                }

                pasteTool.ActiveColliders(actionBuild.model);
                bool nativeValid = pasteTool.CheckBuildConditions();
                pasteTool.DeterminePreviews();
                pasteTool.DeactiveColliders(actionBuild.model);
                BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo("UndoBlueprint redo: CheckBuildConditions=" + nativeValid + " bpCursor=" + pasteTool.bpCursor +
                    " result=" + pasteTool.result);
                if (!nativeValid)
                {
                    var bad = new Dictionary<EBuildCondition, int>();
                    for (int i = 0; i < pasteTool.bpCursor; i++)
                    {
                        EBuildCondition c = pasteTool.bpPool[i].condition;
                        if (c == EBuildCondition.Ok) continue;
                        bad.TryGetValue(c, out int count);
                        bad[c] = count + 1;
                    }
                    string text = "";
                    foreach (KeyValuePair<EBuildCondition, int> pair in bad)
                        text += pair.Key + ":" + pair.Value + " ";
                    BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("UndoBlueprint redo: bad previews: " + text);
                }

                bool valid = nativeValid;
                if (committedEntries != null)
                {
                    // A force-paste legitimately commits only its valid entries. Redo
                    // must restore exactly that subset: uncommitted previews (for
                    // example a building that failed NeedGround) are silenced, while
                    // every committed preview still has to pass its own check.
                    if (pasteTool.bpCursor != committedEntries.Length)
                    {
                        BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("UndoBlueprint redo: committed entry count changed; recorded=" +
                            committedEntries.Length + " current=" + pasteTool.bpCursor);
                        pasteTool.result |= EBlueprintPasteResult.HasError;
                        return false;
                    }
                    int kept = 0;
                    int blocked = 0;
                    for (int i = 0; i < pasteTool.bpCursor; i++)
                    {
                        BuildPreview bp = pasteTool.bpPool[i];
                        if (!committedEntries[i])
                        {
                            if (bp != null)
                            {
                                bp.bpgpuiModelId = 0;
                                bp.condition = EBuildCondition.Failure;
                            }
                            continue;
                        }
                        kept++;
                        if (bp == null || bp.bpgpuiModelId <= 0 ||
                            (bp.condition != EBuildCondition.Ok && bp.condition != EBuildCondition.NotEnoughItem))
                        {
                            blocked++;
                            BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("UndoBlueprint redo: committed preview " + i + " is no longer buildable: " +
                                (bp == null ? "null" : bp.condition + " model=" + bp.bpgpuiModelId));
                        }
                    }
                    valid = kept > 0 && blocked == 0;
                    BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo("UndoBlueprint redo committed subset: kept=" + kept + " blocked=" + blocked +
                        " nativeValid=" + nativeValid);
                }

                if (valid)
                    pasteTool.result &= ~EBlueprintPasteResult.HasError;
                else
                    pasteTool.result |= EBlueprintPasteResult.HasError;

                if (!valid)
                    return false;

                pasteTool.CreatePrebuilds();
                return true;
            }
        }
    }
}
