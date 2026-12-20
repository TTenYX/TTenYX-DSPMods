using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// Restores factory add-ons (belts or storage connectors) that were placed by
    /// the add-on tool. Their snapped connections have to be recalculated before
    /// the build previews can be executed again.
    /// </summary>
    public class UndoAddon : UndoBuild
    {
        public UndoAddon(PlayerUndo undoData, IEnumerable<int> objectIds) : base(undoData, objectIds) { }

        public override bool Redo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            List<BuildPreview> replay = savedPreviews;
            if (replay == null || replay.Count == 0) return false;

            BuildTool_Addon addonTool = actionBuild.addonTool;
            addonTool.InitTool();
            addonTool.buildPreviews.Clear();
            addonTool.buildPreviews.AddRange(replay);

            bool canBuild;
            using (UndoManager.IgnoreAllEvents.On())
            {
                addonTool.ActiveColliders();
                EAddonType addonType = addonTool.handPrefabDesc.addonType;
                if (addonType == EAddonType.Belt)
                {
                    RebuildBeltConnections(addonTool);
                }
                else if (addonType == EAddonType.Storage)
                {
                    AttachStorageInput(factory, actionBuild, addonTool, replay[0]);
                }

                canBuild = addonTool.CheckBuildConditions();
                if (canBuild)
                {
                    addonTool.CreatePrebuilds();
                }

                trackedIds.Clear();
                List<BuildPreview> builtPreviews = addonTool.buildPreviews;
                for (int i = 0; i < builtPreviews.Count; i++)
                    trackedIds.Add(builtPreviews[i].objId);

                if (trackedIds.Count > 0)
                    StartTrackingChanges();
            }

            replay.Clear();
            savedPreviews = null;
            return canBuild;
        }

        private static void RebuildBeltConnections(BuildTool_Addon addonTool)
        {
            Array.Clear(addonTool.potentialBeltCursorArray, 0, addonTool.potentialBeltCursorArray.Length);
            List<BuildPreview> previews = addonTool.buildPreviews;
            for (int i = 0; i < previews.Count; i++)
            {
                addonTool.FindPotentialBelt(i);
                addonTool.SnapToBelt(i);
                addonTool.SnapToBeltAutoAdjust(i);
            }

            Array.Clear(addonTool.potentialBeltCursorArray, 0, addonTool.potentialBeltCursorArray.Length);
            for (int i = 0; i < previews.Count; i++)
            {
                addonTool.FindPotentialBeltStrict(i);
            }
        }

        private static void AttachStorageInput(
            PlanetFactory factory,
            PlayerAction_Build actionBuild,
            BuildTool_Addon addonTool,
            BuildPreview targetPreview)
        {
            Vector3 targetPos = targetPreview.lpos;
            int count = factory.planet.physics.nearColliderLogic.GetBuildingsInAreaNonAlloc(
                targetPos, 2f, ref probeIds, false);
            for (int i = 0; i < count; i++)
            {
                int candidateId = probeIds[i];
                Pose candidatePose = actionBuild.noneTool.GetObjectPose(candidateId);
                PrefabDesc candidateDesc = actionBuild.noneTool.GetPrefabDesc(candidateId);
                if (candidateDesc == null || !candidateDesc.isStorage) continue;
                if (candidateDesc.colliders == null || candidateDesc.colliders.Length == 0) continue;

                float topOffset = candidateDesc.colliders[0].pos.y + candidateDesc.colliders[0].ext.y;
                Vector3 attachPos = (candidatePose.position.magnitude + topOffset) *
                                    candidatePose.position.normalized;
                if ((targetPos - attachPos).magnitude >= 0.1f) continue;

                targetPreview.inputObjId = candidateId;
                addonTool.castObjectId = candidateId;
                targetPreview.inputFromSlot = 13;
                targetPreview.inputToSlot = 0;
                break;
            }
        }
    }
}
