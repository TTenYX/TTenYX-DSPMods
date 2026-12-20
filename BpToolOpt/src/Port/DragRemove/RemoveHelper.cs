using System;
using System.Collections.Generic;
using BlueprintTweaks.FactoryUndo;
using BpToolOpt.Config;
using BpToolOpt.Core;
using HarmonyLib;
using UnityEngine;

namespace BlueprintTweaks
{
    // Shared dismantle path for drag remove and factory undo. Keeping the
    // "record undo first, then delete" order in one place means undo entries
    // always describe the objects that are about to disappear.
    public static class RemoveHelper
    {
        public static bool excludeStationOverride;

        public static bool ShouldExcludeStations => excludeStationOverride || BlueprintTweaksPlugin.excludeStations.Value;

        public static void SwitchDelete(PlanetFactory factory, List<int> objectIds)
        {
            if (objectIds == null || objectIds.Count == 0) return;
            if (!RuntimeState.WorldEditsAllowed) return;

            RecordDismantleUndo(factory, objectIds);
            RegularDeleteEntities(factory, objectIds);
        }

        public static void RegularDeleteEntities(PlanetFactory factory, List<int> targetIds)
        {
            if (targetIds == null || targetIds.Count == 0) return;

            PlayerAction_Build actionBuild = GameMain.mainPlayer.controller.actionBuild;
            using (UndoManager.IgnoreAllEvents.On())
            {
                foreach (int objectId in targetIds)
                {
                    try
                    {
                        if (IsExcludedOrUnknown(actionBuild, objectId)) continue;
                        // PlayerAction_Build.DoDismantleObject is public; call it directly
                        // (the old reverse-patch stub is a no-op without a publicizer).
                        actionBuild.DoDismantleObject(objectId);
                    }
                    catch (Exception e)
                    {
                        BlueprintTweaksPlugin.logger.LogWarning($"Dismantle failed for object {objectId}: {e.Message}\n{e.StackTrace}");
                    }
                }
            }
        }

        // Stores what is needed to put the dismantled buildings back later.
        // Skipped when factory undo is off; stations follow the same exclusion
        // rule as the deletion pass.
        private static void RecordDismantleUndo(PlanetFactory factory, List<int> candidates)
        {
            if (!ModConfig.FactoryUndo.Value) return;
            // Called from drag remove (user action): record it. When called from
            // inside an undo/redo operation (IgnoreAllEvents) the resulting
            // record would push a fresh entry and wipe the redo branch, so skip.
            if (UndoManager.IgnoreAllEvents.Value) return;

            try
            {
                List<int> undoIds = new List<int>(candidates.Count);
                foreach (int objectId in candidates)
                {
                    if (!CanRecord(objectId, factory)) continue;
                    undoIds.Add(objectId);
                }

                if (undoIds.Count == 0) return;

                BlueprintData blueprint = UndoUtils.GenerateBlueprint(undoIds, out Vector3 anchor);
                if (blueprint.buildings.Length == 0 || anchor.Equals(Vector3.zero)) return;

                PlayerUndo history = UndoManager.GetCurrentPlayerData();
                history.AddUndoItem(new UndoDismantle(history, undoIds, blueprint, new[] { anchor }, 0f));
            }
            catch (Exception e)
            {
                BlueprintTweaksPlugin.logger.LogWarning($"Could not record undo data for drag remove: {e.Message}\n{e.StackTrace}");
            }
        }

        private static bool CanRecord(int objectId, PlanetFactory factory)
        {
            int modelIndex;
            if (objectId > 0)
            {
                modelIndex = factory.entityPool[objectId].modelIndex;
            }
            else if (objectId < 0)
            {
                modelIndex = factory.prebuildPool[-objectId].modelIndex;
            }
            else
            {
                return false;
            }

            ModelProto model = LDB.models.Select(modelIndex);
            if (model == null) return false;

            return !model.prefabDesc.isStation || !ShouldExcludeStations;
        }

        private static bool IsExcludedOrUnknown(PlayerAction_Build actionBuild, int objectId)
        {
            PrefabDesc prefab = actionBuild.noneTool.GetPrefabDesc(objectId);
            if (prefab == null) return true;

            return prefab.isStation && ShouldExcludeStations;
        }

    }
}
