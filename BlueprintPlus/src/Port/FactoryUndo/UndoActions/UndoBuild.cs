using System.Collections.Generic;
using UnityEngine;

namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// Reverses placement of a set of buildings. Undoing removes the current
    /// objects after converting them back into build previews; redoing feeds
    /// those previews through the click tool again.
    /// </summary>
    public class UndoBuild : UndoAction
    {
        protected static int[] probeIds = new int[20];
        public static BuildingParameters undoClipboard = BuildingParameters.zero;

        protected List<int> trackedIds;
        protected List<BuildPreview> savedPreviews;
        protected bool tracksStation;

        public UndoBuild(PlayerUndo undoData, int objectId) : base(undoData)
        {
            trackedIds = new List<int>(1) { objectId };
            tracksStation = RemoveHelper.ContainsStation(GameMain.localPlanet?.factory, trackedIds);
        }

        public UndoBuild(PlayerUndo undoData, IEnumerable<int> objectIds) : base(undoData)
        {
            trackedIds = new List<int>(objectIds);
            tracksStation = RemoveHelper.ContainsStation(GameMain.localPlanet?.factory, trackedIds);
        }

        public override void NotifyBuild(int preObjId, int postObjId)
        {
            for (int i = 0; i < trackedIds.Count; i++)
            {
                if (trackedIds[i] == preObjId)
                {
                    trackedIds[i] = postObjId;
                    break;
                }
            }
        }

        public override void NotifyDismantled(int objId)
        {
            trackedIds.Remove(objId);
        }

        public override bool HasAnyPrebuilds()
        {
            for (int i = 0; i < trackedIds.Count; i++)
            {
                if (trackedIds[i] < 0) return true;
            }
            return false;
        }

        public override bool IsEmpty()
        {
            return trackedIds == null || trackedIds.Count == 0;
        }

        public override bool Undo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            if (tracksStation && BlueprintTweaksPlugin.undoExcludeStations.Value)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo("Undo skipped: the action rebuilds a logistics station and UndoExcludeStations is enabled.");
                return false;
            }

            bool captured = CapturePreviews(factory, actionBuild);
            if (!captured) return false;

            bool allDeleted = true;
            using (UndoManager.IgnoreAllEvents.On())
            {
                for (int i = 0; i < trackedIds.Count; i++)
                {
                    int objectId = trackedIds[i];
                    if (objectId == 0) continue;

                    try
                    {
                        if (!actionBuild.DoDismantleObject(objectId)) allDeleted = false;
                    }
                    catch (System.Exception e)
                    {
                        allDeleted = false;
                        BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning($"Undo dismantle failed for object {objectId}: {e.Message}");
                    }
                }
            }

            if (!allDeleted)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("Undo dismantle was incomplete; the action is not reported as applied.");
                return false;
            }

            StopTrackingChanges();
            return true;
        }

        protected bool CapturePreviews(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            savedPreviews = new List<BuildPreview>(trackedIds.Count);
            Dictionary<int, BuildPreview> previewMap = new Dictionary<int, BuildPreview>();
            bool capturedAny = false;

            for (int i = 0; i < trackedIds.Count; i++)
            {
                int id = trackedIds[i];
                if (id > 0)
                {
                    ref EntityData entity = ref factory.entityPool[id];
                    if (entity.id != id) continue;

                    savedPreviews.Add(CreatePreviewFromObject(factory, actionBuild, id, previewMap));
                    capturedAny = true;
                }
                else if (id < 0)
                {
                    int prebuildIndex = -id;
                    ref PrebuildData prebuild = ref factory.prebuildPool[prebuildIndex];
                    if (prebuild.id != prebuildIndex) continue;

                    savedPreviews.Add(CreatePreviewFromObject(factory, actionBuild, -prebuild.id, previewMap));
                    capturedAny = true;
                }
            }

            return capturedAny;
        }

        private static BuildPreview CreatePreviewFromObject(
            PlanetFactory factory,
            PlayerAction_Build actionBuild,
            int objectId,
            Dictionary<int, BuildPreview> previewMap)
        {
            if (!previewMap.TryGetValue(objectId, out BuildPreview preview))
            {
                preview = new BuildPreview();
                preview.ResetAll();
                previewMap.Add(objectId, preview);
            }

            var noneTool = actionBuild.noneTool;
            preview.item = noneTool.GetItemProto(objectId);
            preview.desc = noneTool.GetPrefabDesc(objectId);

            Pose pose = noneTool.GetObjectPose(objectId);
            Pose pose2 = noneTool.GetObjectPose2(objectId);
            preview.lpos = pose.position;
            preview.lrot = pose.rotation;
            preview.lpos2 = pose2.position;
            preview.lrot2 = pose2.rotation;

            undoClipboard.CopyFromFactoryObject(objectId, factory);
            preview.recipeId = undoClipboard.recipeId;
            preview.filterId = undoClipboard.filterId;
            preview.parameters = undoClipboard.parameters;
            if (undoClipboard.parameters != null)
                preview.paramCount = undoClipboard.parameters.Length;

            factory.ReadObjectConn(objectId, 0, out _, out int otherObjId, out _);
            if (otherObjId == 0) return preview;

            if (previewMap.TryGetValue(otherObjId, out BuildPreview outputPreview))
            {
                preview.output = outputPreview;
            }
            else
            {
                outputPreview = new BuildPreview();
                previewMap.Add(otherObjId, outputPreview);
                preview.output = outputPreview;
                preview.objId = otherObjId;
            }
            preview.outputFromSlot = 0;
            preview.outputToSlot = 1;
            return preview;
        }

        public override bool Redo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            if (savedPreviews == null) return false;
            if (tracksStation && BlueprintTweaksPlugin.undoExcludeStations.Value)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo("Redo skipped: the action placement includes a logistics station and UndoExcludeStations is enabled.");
                return false;
            }

            BuildTool_Click clickTool = actionBuild.clickTool;
            clickTool.InitTool();

            List<BuildPreview> replay = savedPreviews;
            if (replay.Count == 1)
                TryAttachMultiLevelParent(factory, actionBuild, replay[0]);

            clickTool.buildPreviews.Clear();
            for (int i = 0; i < replay.Count; i++)
            {
                BuildPreview preview = replay[i];
                clickTool.buildPreviews.Add(preview);
            }

            bool built;
            using (UndoManager.IgnoreAllEvents.On())
            {
                clickTool.CheckInserters();
                built = clickTool.CheckBuildConditions();
                if (built)
                {
                    clickTool.CreatePrebuilds();
                }

                trackedIds.Clear();
                List<BuildPreview> resultPreviews = clickTool.buildPreviews;
                for (int i = 0; i < resultPreviews.Count; i++)
                    trackedIds.Add(resultPreviews[i].objId);

                if (trackedIds.Count > 0)
                    StartTrackingChanges();
            }

            replay.Clear();
            savedPreviews = null;
            return built;
        }

        private static void TryAttachMultiLevelParent(PlanetFactory factory, PlayerAction_Build actionBuild, BuildPreview preview)
        {
            if (!preview.desc.multiLevel) return;

            Vector3 parentPos = preview.lpos - preview.lrot * preview.desc.lapJoint;
            int count = factory.planet.physics.nearColliderLogic.GetBuildingsInAreaNonAlloc(
                parentPos, 0.25f, ref probeIds, false);
            for (int i = 0; i < count; i++)
            {
                int candidateId = probeIds[i];
                Pose candidatePose = actionBuild.noneTool.GetObjectPose(candidateId);
                PrefabDesc candidateDesc = actionBuild.noneTool.GetPrefabDesc(candidateId);
                if (candidateDesc == null || candidateDesc.modelIndex != preview.desc.modelIndex) continue;
                if ((candidatePose.position - parentPos).magnitude >= 0.1f) continue;

                preview.inputObjId = candidateId;
                preview.inputFromSlot = 15;
                preview.inputToSlot = 14;
                break;
            }
        }
    }
}
