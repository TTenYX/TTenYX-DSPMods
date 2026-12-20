using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// Helpers shared by the undo/redo operations: repairing inserter links on
    /// build previews, re-opening a build tool, and capturing a blueprint of
    /// the objects an action is about to change.
    /// </summary>
    public static class UndoUtils
    {
        private static readonly FieldInfo TempPackageField = AccessTools.Field(typeof(BuildTool), "tmpPackage");

        public static void CheckInserters(this BuildTool_Click tool)
        {
            List<BuildPreview> previews = tool.buildPreviews;
            if (previews == null) return;

            MethodInfo match = null;
            for (int i = 0; i < previews.Count; i++)
            {
                BuildPreview preview = previews[i];
                if (preview == null || preview.desc == null || !preview.desc.isInserter) continue;

                // MatchInserter is private in the runtime game assembly.
                if (match == null)
                    match = AccessTools.Method(tool.GetType(), "MatchInserter", new[] { typeof(BuildPreview) });
                if (match != null) match.Invoke(tool, new object[] { preview });
            }
        }

        public static void InitTool(this BuildTool tool)
        {
            PlayerAction_Build actionBuild = tool.controller.actionBuild;

            if (actionBuild.model == null)
            {
                BuildModel model = new BuildModel();
                actionBuild.model = model;
                model.Init(actionBuild);
            }
            actionBuild.model.Open();

            tool.SetFactoryReferences();
            PrepareTempPackage(tool);
            tool._Init(GameMain.data);
        }

        private static void PrepareTempPackage(BuildTool tool)
        {
            StorageComponent playerPackage = tool.player.package;

            // BuildTool.tmpPackage is protected and the runtime assembly is not
            // publicized, so the field is read and written through reflection.
            StorageComponent tempPackage = (StorageComponent)TempPackageField.GetValue(tool);
            if (tempPackage == null)
            {
                tempPackage = new StorageComponent(playerPackage.size);
                TempPackageField.SetValue(tool, tempPackage);
            }

            if (tempPackage.size != playerPackage.size)
                tempPackage.SetSize(playerPackage.size);

            Array.Copy(playerPackage.grids, tempPackage.grids, tempPackage.size);
        }

        public static BlueprintData GenerateBlueprint(List<int> objectIds, out Vector3 position)
        {
            position = Vector3.zero;

            PlayerController controller = GameMain.mainPlayer?.controller;
            if (controller == null || GameMain.localPlanet == null)
                return BlueprintData.CreateNew();

            BuildTool_BlueprintCopy copy = controller.actionBuild.blueprintCopyTool;
            BlueprintData previousBlueprint = copy.blueprint?.Clone();
            string previousPath = copy.blueprintPath;
            BlueprintData generated = null;

            try
            {
                using (UndoManager.IgnoreAllEvents.On())
                {
                    copy.InitTool();
                    copy.DetermineSegment();

                    HashSet<int> selection = copy.selectedObjIds;
                    selection.Clear();
                    if (objectIds != null)
                    {
                        foreach (int objectId in objectIds)
                            selection.Add(objectId);
                    }

                    copy.blueprint = BlueprintData.CreateNew();
                    copy.GenerateGratBox();
                    copy.GenerateBlueprintData();

                    Vector2 minCorner = FindMinLongLat(objectIds, copy.factory);
                    float radius = GameMain.localPlanet.realRadius;
                    Vector3 corner = BlueprintUtils.GetDir(minCorner.x, minCorner.y) * radius;
                    position = copy.actionBuild.planetAux.Snap(corner, true);

                    generated = copy.blueprint;
                }
            }
            finally
            {
                copy.blueprint = previousBlueprint;
                copy.blueprintPath = previousPath;
            }

            return generated ?? BlueprintData.CreateNew();
        }

        private static Vector2 FindMinLongLat(List<int> objectIds, PlanetFactory factory)
        {
            float minLongitude = float.MaxValue;
            float minLatitude = float.MaxValue;
            float longitude = 0f;
            float latitude = 0f;
            bool found = false;

            if (objectIds != null)
            {
                foreach (int objectId in objectIds)
                {
                    Vector3 pos;

                    if (objectId > 0)
                    {
                        ref EntityData entity = ref factory.entityPool[objectId];
                        if (entity.id != objectId) continue;
                        pos = entity.pos;
                    }
                    else if (objectId < 0)
                    {
                        ref PrebuildData prebuild = ref factory.prebuildPool[-objectId];
                        if (prebuild.id != -objectId) continue;
                        pos = prebuild.pos;
                    }
                    else
                    {
                        continue;
                    }

                    BlueprintUtils.GetLongitudeLatitudeRad(pos.normalized, ref longitude, ref latitude);
                    found = true;

                    if (longitude < minLongitude) minLongitude = longitude;
                    if (latitude < minLatitude) minLatitude = latitude;
                }
            }

            return found ? new Vector2(minLongitude, minLatitude) : Vector2.zero;
        }
    }
}
