using System;
using System.Collections.Generic;
using UnityEngine;
using BlueprintPlus.BulkRemoval;
using BlueprintPlus.Decoration;

namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// A dismantle is the mirror image of a blueprint paste: undo rebuilds the
    /// saved blueprint, redo removes the rebuilt objects again.
    ///
    /// Undo payloads only ever contain what was REALLY deleted: the blueprint
    /// is projected onto the deleted building subset and only vegetation
    /// snapshots whose live removal succeeded are recorded. Partial batches
    /// stay a single undo step.
    /// </summary>
    public class UndoDismantle : UndoBlueprint
    {
        private readonly List<DecorationVegetationSnapshot> dismantledVegetation;

        public UndoDismantle(PlayerUndo undoData, IEnumerable<int> objectIds, BlueprintData blueprint, Vector3[] dotsSnapped, float yaw)
            : this(undoData, objectIds, blueprint, dotsSnapped, yaw, null)
        {
        }

        public UndoDismantle(PlayerUndo undoData, IEnumerable<int> objectIds, BlueprintData blueprint, Vector3[] dotsSnapped, float yaw,
            IReadOnlyList<DecorationVegetationSnapshot> vegetation, bool removedStations = false)
            : base(undoData, objectIds, blueprint, dotsSnapped, yaw)
        {
            // Base UndoBuild looks for the stations among the tracked ids, but
            // by the time this action is built those ids are already deleted.
            // The executor therefore reports whether a station was really
            // removed so UndoExcludeStations can refuse the whole action.
            if (removedStations) tracksStation = true;
            dismantledVegetation = new List<DecorationVegetationSnapshot>();
            if (vegetation != null)
            {
                for (int i = 0; i < vegetation.Count; i++)
                {
                    if (vegetation[i] != null) dismantledVegetation.Add(vegetation[i]);
                }
            }
        }

        private bool HasBuildingUndo
        {
            get
            {
                return trackedIds != null && trackedIds.Count > 0 &&
                       blueprintData != null && blueprintData.buildings != null && blueprintData.buildings.Length > 0;
            }
        }

        public override bool IsEmpty()
        {
            return base.IsEmpty() && dismantledVegetation.Count == 0;
        }

        public override bool Undo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            if (tracksStation && BlueprintTweaksPlugin.undoExcludeStations.Value)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo("UndoDismantle skipped: this dismantle removed a logistics station and UndoExcludeStations is enabled.");
                return false;
            }

            bool hasBuildings = HasBuildingUndo;
            bool buildingsOk = true;
            if (hasBuildings)
            {
                buildingsOk = RebuildFromBlueprint(actionBuild);
            }

            int restored = 0;
            int failed = 0;
            var kept = new List<DecorationVegetationSnapshot>(dismantledVegetation.Count);
            for (int i = dismantledVegetation.Count - 1; i >= 0; i--)
            {
                DecorationVegetationSnapshot snap = dismantledVegetation[i];
                if (snap == null) continue;
                if (!DecorationRuntime.Active)
                {
                    failed++;
                    BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                        "UndoDismantle: decoration runtime inactive, vegetation id " + snap.Id + " was not restored.");
                    continue;
                }
                int newId = DecorationSnapshotUtil.Restore(factory, snap);
                if (newId > 0)
                {
                    snap.Id = newId; // redo must remove the re-planted vegetation
                    restored++;
                    kept.Add(snap);
                }
                else
                {
                    failed++;
                    BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                        "UndoDismantle: failed to restore vegetation (proto " + snap.ProtoId + ", old id " + snap.Id + ").");
                }
            }

            // A vegetation entry that failed to restore must not be re-done.
            if (failed > 0)
            {
                kept.Reverse();
                dismantledVegetation.Clear();
                dismantledVegetation.AddRange(kept);
            }

            bool vegetationOk = failed == 0;
            if (buildingsOk && vegetationOk)
            {
                // Keep the build listener: RebuildFromBlueprint just started
                // tracking the re-created prebuilds so trackedIds follow their
                // prebuild -> entity conversion before a later Redo.
                return true;
            }

            if (buildingsOk && (restored > 0 || hasBuildings))
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                    "UndoDismantle partial undo: restored " + restored + " vegetation, " + failed +
                    " failed; the undo entry now tracks only the restored part for redo.");
                return true;
            }

            if (!buildingsOk && restored > 0)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                    "UndoDismantle partial undo: building restore failed, but " + restored +
                    " vegetation were restored; the undo entry now tracks only the restored part for redo.");
                return true;
            }

            BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                "UndoDismantle failed: buildingsOk=" + buildingsOk + " restoredVegetation=" + restored +
                " failedVegetation=" + failed);
            return false;
        }

        public override bool Redo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            if (tracksStation && BlueprintTweaksPlugin.undoExcludeStations.Value)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo("UndoDismantle redo skipped: this dismantle removed a logistics station and UndoExcludeStations is enabled.");
                return false;
            }

            bool hasBuildings = trackedIds != null && trackedIds.Count > 0;
            bool buildingsOk = true;
            if (hasBuildings)
            {
                buildingsOk = EraseTrackedObjects(factory);
            }

            int removed = 0;
            int failed = 0;
            int stale = 0;
            for (int i = 0; i < dismantledVegetation.Count; i++)
            {
                DecorationVegetationSnapshot snap = dismantledVegetation[i];
                if (snap == null || snap.Id == 0) continue;

                if (!DecorationSnapshotUtil.TryCapture(factory, snap.Id, out DecorationVegetationSnapshot live))
                {
                    // Already gone: redo is allowed to skip it.
                    removed++;
                    continue;
                }
                if (!DecorationSnapshotUtil.SameIdentity(snap, live))
                {
                    stale++;
                    BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                        "UndoDismantle redo: vegetation id " + snap.Id + " no longer matches its snapshot; left untouched.");
                    continue;
                }

                bool ok = DecorationSnapshotUtil.Remove(factory, snap.Id);
                if (ok)
                {
                    removed++;
                }
                else
                {
                    bool presentAfter = DecorationSnapshotUtil.TryCapture(factory, snap.Id, out _);
                    if (!presentAfter) removed++;
                    else
                    {
                        failed++;
                        BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                            "UndoDismantle redo: failed to remove vegetation id " + snap.Id + ".");
                    }
                }
            }

            bool okAll = buildingsOk && failed == 0 && stale == 0;
            if (okAll)
            {
                return true;
            }
            BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning(
                "UndoDismantle redo incomplete: buildingsOk=" + buildingsOk + " removedVegetation=" + removed +
                " failed=" + failed + " stale=" + stale);
            return false;
        }
    }
}
