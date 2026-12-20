using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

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

        public UndoBlueprint(PlayerUndo undoData, IEnumerable<int> objectIds, BlueprintData blueprint, Vector3[] dotsSnapped, float yaw)
            : base(undoData, objectIds)
        {
            blueprintData = blueprint;
            snapshotDots = dotsSnapped;
            snapshotYaw = yaw;
        }

        public override bool Undo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            return EraseTrackedObjects(factory);
        }

        public override bool Redo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            return RebuildFromBlueprint(actionBuild);
        }

        /// <summary>Deletes the objects currently represented by this action.</summary>
        protected bool EraseTrackedObjects(PlanetFactory factory)
        {
            using (UndoManager.IgnoreAllEvents.On())
            {
                RemoveHelper.excludeStationOverride = BlueprintTweaksPlugin.undoExcludeStations.Value;
                try
                {
                    RemoveHelper.SwitchDelete(factory, trackedIds);
                }
                finally
                {
                    RemoveHelper.excludeStationOverride = false;
                }
            }

            StopTrackingBuilds();
            return true;
        }

        /// <summary>Re-creates the saved blueprint with the blueprint paste tool.</summary>
        protected bool RebuildFromBlueprint(PlayerAction_Build actionBuild)
        {
            if (blueprintData == null || snapshotDots == null || snapshotDots.Length == 0)
                return false;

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
            BpToolOpt.BpToolOptPlugin.Log.LogInfo("UndoBlueprint redo state: dots=" + pasteTool.dotsCursor +
                " bpCursor=" + pasteTool.bpCursor + " buildings=" + (blueprintData.buildings == null ? -1 : blueprintData.buildings.Length) +
                " yaw=" + pasteTool.yaw + " result=" + pasteTool.result);
        }

        private static bool ExecutePaste(BuildTool_BlueprintPaste pasteTool, PlayerAction_Build actionBuild)
        {
            using (UndoManager.IgnoreAllEvents.On())
            {
                bool prestage = pasteTool.CheckBuildConditionsPrestage();
                if (!prestage)
                {
                    BpToolOpt.BpToolOptPlugin.Log.LogWarning("UndoBlueprint redo: CheckBuildConditionsPrestage=false, bpCursor=" +
                        pasteTool.bpCursor + " dots=" + pasteTool.dotsCursor + " cursorValid=" + pasteTool.cursorValid);
                    return false;
                }

                pasteTool.ActiveColliders(actionBuild.model);
                bool valid = pasteTool.CheckBuildConditions();
                pasteTool.DeterminePreviews();
                pasteTool.DeactiveColliders(actionBuild.model);
                BpToolOpt.BpToolOptPlugin.Log.LogInfo("UndoBlueprint redo: CheckBuildConditions=" + valid + " bpCursor=" + pasteTool.bpCursor +
                    " result=" + pasteTool.result);
                if (!valid)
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
                    BpToolOpt.BpToolOptPlugin.Log.LogWarning("UndoBlueprint redo: bad previews: " + text);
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
