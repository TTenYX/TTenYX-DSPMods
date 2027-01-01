using System;
using System.Collections.Generic;
using System.Reflection;
using BlueprintPlus.Config;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.Features;

/// <summary>
/// Adds a foundation step when a building collides with a mineral vein. The
/// vanilla auto-foundation path only runs for NeedGround; a flat-ground vein
/// collision never sets BuildingNeedReform, so Space does nothing. This patch
/// forces the colliding building footprint and the colliding vein cells through
/// the native reform cost/application pipeline, while preserving the previous
/// auto-foundation burial behaviour.
/// </summary>
[HarmonyPatch]
internal static class AutoFoundationCollisionPatch
{
    private static readonly FieldInfo ReformGridIdsField =
        AccessTools.Field(typeof(BuildTool_BlueprintPaste), "reformGridIds");
    private static readonly MethodInfo ComputeReformMethod =
        AccessTools.Method(typeof(BuildTool_BlueprintPaste), "ComputeReform");
    private static readonly MethodInfo AddReformGridIdMethod =
        AccessTools.Method(typeof(BuildTool_BlueprintPaste), "AddReformGridId");
    private static readonly MethodInfo GetLatLngMethod =
        AccessTools.Method(typeof(BuildTool_BlueprintPaste), "GetLatAndLngRadByGridId");

    private static BuildTool_BlueprintPaste _activeTool;
    private static readonly HashSet<int> ForcedCells = new HashSet<int>();
    private static readonly HashSet<int> ForcedExistingCells = new HashSet<int>();
    private static readonly List<Vector2> ForcedCenters = new List<Vector2>();
    private static bool _followup;
    private static bool _warned;

    private static bool Enabled(BuildTool_BlueprintPaste tool)
    {
        if (tool == null || ModConfig.AutoFoundationBuryVeins == null || !ModConfig.AutoFoundationBuryVeins.Value) return false;
        PlayerAction_Build actionBuild = tool.player != null && tool.player.controller != null
            ? tool.player.controller.actionBuild
            : GameMain.mainPlayer?.controller?.actionBuild;
        BuildTool_Reform reform = actionBuild != null ? actionBuild.reformTool : null;
        return reform != null && reform.buryVeins;
    }

    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "CalculateReformData")]
    [HarmonyPrefix]
    private static void BeforeCalculateReformData(BuildTool_BlueprintPaste __instance)
    {
        try
        {
            RebuildForcedCells(__instance);
        }
        catch (Exception e)
        {
            ClearForcedCells(__instance);
            WarnOnce("collision foundation setup failed; vanilla behaviour kept: " + e.Message);
        }
    }

    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "_OnClose")]
    [HarmonyPrefix]
    private static void BeforeClose(BuildTool_BlueprintPaste __instance)
    {
        if (__instance == _activeTool) ClearForcedCells(__instance);
    }

    private static void RebuildForcedCells(BuildTool_BlueprintPaste tool)
    {
        HashSet<int> gridIds = ReformGridIdsField != null ? ReformGridIdsField.GetValue(tool) as HashSet<int> : null;
        if (gridIds == null) return;

        // Remove only cells this feature added; native NeedGround cells stay.
        foreach (int cell in ForcedCells) gridIds.Remove(cell);
        ForcedCells.Clear();
        ForcedExistingCells.Clear();
        ForcedCenters.Clear();
        _activeTool = tool;

        if (!Enabled(tool) || !tool.useReforms || tool.skipAutoReform) return;
        if (tool.blueprint == null || tool.bpPool == null || tool.bpCursor <= 0) return;

        // A blueprint's own foundation is laid first. Only look for residual
        // building-vein collisions after that stage has completed.
        if (!tool.hasPastedReform && tool.blueprint.reformData != null &&
            tool.blueprint.reformData.rects != null && tool.blueprint.reformData.rects.Length > 0)
            return;

        var previews = new List<BuildPreview>();
        var veinIds = new HashSet<int>();
        CollectCollisions(tool, previews, veinIds);
        if (previews.Count == 0 && veinIds.Count == 0) return;

        var desired = new HashSet<int>();
        ReformGridIdsField.SetValue(tool, desired);
        try
        {
            for (int i = 0; i < previews.Count; i++)
            {
                if (previews[i] != null && ComputeReformMethod != null)
                    ComputeReformMethod.Invoke(tool, new object[] { previews[i] });
            }
            if (AddReformGridIdMethod != null)
            {
                foreach (int veinId in veinIds)
                {
                    if (tool.factory == null || tool.factory.veinPool == null ||
                        veinId <= 0 || veinId >= tool.factory.veinPool.Length) continue;
                    VeinData vein = tool.factory.veinPool[veinId];
                    if (vein.id != veinId) continue;
                    AddReformGridIdMethod.Invoke(tool, new object[] { vein.pos.normalized });
                }
            }
        }
        finally
        {
            ReformGridIdsField.SetValue(tool, gridIds);
        }
        foreach (int cell in desired)
        {
            if (gridIds.Add(cell)) ForcedCells.Add(cell);
            else ForcedExistingCells.Add(cell);
        }
        if ((ForcedCells.Count == 0 && ForcedExistingCells.Count == 0) || GetLatLngMethod == null) return;
        foreach (int cell in ForcedCells) AddForcedCenter(tool, cell);
        foreach (int cell in ForcedExistingCells) AddForcedCenter(tool, cell);
        if (ForcedCells.Count > 0 || ForcedExistingCells.Count > 0)
            BlueprintPlusPlugin.Log?.LogInfo("Auto foundation collision: added " + ForcedCells.Count +
                " new + " + ForcedExistingCells.Count + " existing cell(s) for " + previews.Count +
                " building(s), " + veinIds.Count + " vein(s).");
    }

    private static void AddForcedCenter(BuildTool_BlueprintPaste tool, int cell)
    {
        if (GetLatLngMethod == null) return;
        object[] args = { cell, 0f, 0f };
        GetLatLngMethod.Invoke(tool, args);
        ForcedCenters.Add(new Vector2((float)args[1], (float)args[2]));
    }

    private static void CollectCollisions(BuildTool_BlueprintPaste tool, List<BuildPreview> previews, HashSet<int> veinIds)
    {
        PlanetData planet = tool.planet;
        PlanetFactory factory = tool.factory;
        if (planet == null || planet.physics == null || factory == null || factory.veinPool == null) return;
        var cols = new Collider[96];
        for (int i = 0; i < tool.bpCursor && i < tool.bpPool.Length; i++)
        {
            BuildPreview preview = tool.bpPool[i];
            if (preview == null || preview.desc == null || !preview.desc.hasBuildCollider ||
                preview.condition != EBuildCondition.Collide || preview.desc.veinMiner || preview.desc.oilMiner) continue;
            bool hitVein = false;
            if (preview.desc.isBelt)
            {
                int count = Physics.OverlapSphereNonAlloc(preview.lpos + preview.lpos.normalized * 0.2f, 0.23f,
                    cols, 395264, QueryTriggerInteraction.Collide);
                for (int c = 0; c < count; c++)
                {
                    if (planet.physics.GetColliderData(cols[c], out ColliderData cd) &&
                        cd.objType == EObjectType.Vein && cd.objId > 0 && cd.objId < factory.veinPool.Length &&
                        factory.veinPool[cd.objId].id == cd.objId)
                    {
                        veinIds.Add(cd.objId);
                        hitVein = true;
                    }
                }
            }
            else
            {
                ColliderData[] buildColliders = preview.desc.buildColliders;
                for (int k = 0; k < buildColliders.Length; k++)
                {
                    ColliderData collider = buildColliders[k];
                    collider.pos = preview.lpos + preview.lrot * collider.pos;
                    collider.q = preview.lrot * collider.q;
                    int count = Physics.OverlapBoxNonAlloc(collider.pos, collider.ext, cols, collider.q,
                        395264, QueryTriggerInteraction.Collide);
                    for (int c = 0; c < count; c++)
                    {
                        if (planet.physics.GetColliderData(cols[c], out ColliderData cd) &&
                            cd.objType == EObjectType.Vein && cd.objId > 0 && cd.objId < factory.veinPool.Length &&
                            factory.veinPool[cd.objId].id == cd.objId)
                        {
                            veinIds.Add(cd.objId);
                            hitVein = true;
                        }
                    }
                }
            }
            if (hitVein) previews.Add(preview);
        }
    }

    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "TryComputeFlattenTerrainReform")]
    [HarmonyPostfix]
    private static void AfterTryComputeFlattenTerrainReform(BuildTool_BlueprintPaste __instance,
        float lngRad, float latRad, ref bool hasDepression)
    {
        if (hasDepression || __instance != _activeTool || ForcedCenters.Count == 0) return;
        for (int i = 0; i < ForcedCenters.Count; i++)
        {
            if (Mathf.Abs(lngRad - ForcedCenters[i].x) < 1e-5f && Mathf.Abs(latRad - ForcedCenters[i].y) < 1e-5f)
            {
                hasDepression = true;
                return;
            }
        }
    }

    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "MoveToNextStage")]
    [HarmonyPostfix]
    private static void AfterMoveToNextStage(BuildTool_BlueprintPaste __instance)
    {
        if (_followup || __instance == null || __instance != _activeTool || ForcedCenters.Count == 0) return;
        if (!Enabled(__instance) || !__instance.hasPastedReform) return;
        if ((__instance.result & EBlueprintPasteResult.BuildingNeedReform) == 0) return;
        _followup = true;
        try
        {
            __instance.MoveToNextStage();
        }
        catch (Exception e)
        {
            WarnOnce("collision foundation follow-up failed; vanilla behaviour kept: " + e.Message);
        }
        finally
        {
            _followup = false;
        }
    }

    private static void ClearForcedCells(BuildTool_BlueprintPaste tool)
    {
        HashSet<int> gridIds = ReformGridIdsField != null && tool != null
            ? ReformGridIdsField.GetValue(tool) as HashSet<int> : null;
        if (gridIds != null)
        {
            foreach (int cell in ForcedCells) gridIds.Remove(cell);
        }
        ForcedCells.Clear();
        ForcedExistingCells.Clear();
        ForcedCenters.Clear();
        if (tool == _activeTool) _activeTool = null;
    }

    private static void WarnOnce(string message)
    {
        if (_warned) return;
        _warned = true;
        BlueprintPlusPlugin.Log?.LogWarning("[AutoFoundationCollision] " + message);
    }
}
