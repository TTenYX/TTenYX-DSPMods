using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.Features;

/// <summary>
/// Axis locking and grid-snap offset for blueprint paste, normal construction
/// and terrain reform. The state is per-process (as in BlueprintTweaks) and is
/// reset when the blueprint paste tool closes if ResetOnBuildModeExit is on.
/// </summary>
[HarmonyPatch]
internal static class AxisGridFeature
{
    private sealed class GridState
    {
        internal bool ShouldSnap;
        internal Vector2 SnapGrid = Vector2.one;
        internal Vector2 SnapOffset = Vector2.zero;
    }

    private static float _lockLongitude;
    private static float _lockLatitude;
    private static bool _lockedLongitude;
    private static bool _lockedLatitude;
    private static readonly GridState Grid = new GridState();

    internal static void ToggleLongitude()
    {
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.AxisLock.Value) return;
        if (!_lockedLongitude)
        {
            if (!TryGetGroundPos(out Vector3 pos)) return;
            BlueprintUtils.GetLongitudeLatitudeRad(pos.normalized, ref _lockLongitude, ref _lockLatitude);
            _lockedLongitude = true;
            _lockedLatitude = false;
        }
        else
        {
            _lockedLongitude = false;
        }
    }

    internal static void ToggleLatitude()
    {
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.AxisLock.Value) return;
        if (!_lockedLatitude)
        {
            if (!TryGetGroundPos(out Vector3 pos)) return;
            BlueprintUtils.GetLongitudeLatitudeRad(pos.normalized, ref _lockLongitude, ref _lockLatitude);
            _lockedLatitude = true;
            _lockedLongitude = false;
        }
        else
        {
            _lockedLatitude = false;
        }
    }

    internal static void ToggleGridOffset()
    {
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.GridControl.Value) return;
        if (Grid.ShouldSnap)
        {
            Grid.ShouldSnap = false;
            return;
        }
        if (GameMain.localPlanet == null || GameMain.localPlanet.aux == null) return;
        if (!TryGetGroundPos(out Vector3 pos)) return;
        BlueprintUtils.GetLongitudeLatitudeRad(pos.normalized, ref _lockLongitude, ref _lockLatitude);
        Grid.ShouldSnap = true;
        CalculateOffset(GameMain.localPlanet.aux, pos, Grid);
    }

    private static bool TryGetGroundPos(out Vector3 pos)
    {
        pos = Vector3.zero;
        if (GameMain.mainPlayer == null || GameMain.mainPlayer.controller == null) return false;
        BuildTool tool = GameMain.mainPlayer.controller.actionBuild.activeTool;
        if (tool == null || VFInput.onGUI || !VFInput.inScreen) return false;
        const int layerMask = 8720;
        if (!Physics.Raycast(tool.mouseRay, out RaycastHit hit, 800f, layerMask, QueryTriggerInteraction.Collide))
            return false;
        pos = hit.point;
        return pos != Vector3.zero;
    }

    private static void ApplyLocks(ref Vector3 pos)
    {
        if (pos == Vector3.zero || !ModConfig.AxisLock.Value) return;
        float longitude = 0f, latitude = 0f;
        BlueprintUtils.GetLongitudeLatitudeRad(pos.normalized, ref longitude, ref latitude);
        if (_lockedLongitude) longitude = _lockLongitude;
        if (_lockedLatitude) latitude = _lockLatitude;
        pos = BlueprintUtils.GetDir(longitude, latitude) * pos.magnitude;
    }

    private static void ApplyPasteState(BuildTool_BlueprintPaste tool)
    {
        if (tool == null || tool.blueprint == null) return;
        Grid.SnapGrid = new Vector2(tool.blueprint.dragBoxSize_x, tool.blueprint.dragBoxSize_y);
        ApplyLocks(ref tool.castGroundPos);
    }

    private static void ApplyClickState(BuildTool_Click tool)
    {
        if (tool == null) return;
        if (tool.handPrefabDesc != null)
        {
            Grid.SnapGrid = tool.handPrefabDesc.blueprintBoxSize;
            Grid.SnapGrid.x = Mathf.Round(Grid.SnapGrid.x);
            Grid.SnapGrid.y = Mathf.Round(Grid.SnapGrid.y);
        }
        ApplyLocks(ref tool.castGroundPos);
    }

    private static void ApplyReformState(BuildTool_Reform tool)
    {
        if (tool == null) return;
        Grid.SnapGrid = new Vector2(Mathf.Max(1, tool.brushSize), Mathf.Max(1, tool.brushSize));
        ApplyLocks(ref tool.castGroundPos);
    }

    internal static Vector3 SnapModified(PlanetAuxData auxData, Vector3 pos, bool onTerrain)
    {
        if (!ModConfig.GridControl.Value) return auxData.Snap(pos, onTerrain);
        return SnapWithGrid(auxData, pos, onTerrain);
    }

    private static Vector3 SnapWithGrid(PlanetAuxData auxData, Vector3 pos, bool onTerrain)
    {
        if (auxData == null || auxData.customGrids == null || auxData.activeGridIndex < 0 ||
            auxData.activeGridIndex >= auxData.customGrids.Count)
            return pos;

        PlanetGrid grid = auxData.customGrids[auxData.activeGridIndex];
        Vector3 vector = SnapModifiedInternal(grid, pos);
        float radius = auxData.planet.realRadius + 0.2f;
        if (!onTerrain)
            radius = Mathf.Max(auxData.planet.radius,
                Mathf.Floor((pos.magnitude - auxData.planet.radius) / 1.33333325386047f) * 1.333333f + auxData.planet.radius) + 0.2f;
        return vector * radius;
    }

    private static Vector3 SnapModifiedInternal(PlanetGrid grid, Vector3 pos)
    {
        pos.Normalize();
        float latitude = BlueprintUtils.GetLatitudeRad(pos);
        float longitude = BlueprintUtils.GetLongitudeRad(pos);
        float latitudeCount = latitude / 6.28318548202515f * grid.segment;
        float longitudeSegmentCount = PlanetGrid.DetermineLongitudeSegmentCount(
            Mathf.FloorToInt(Mathf.Max(0f, Mathf.Abs(latitudeCount) - 0.1f)), grid.segment);
        float longitudeCount = longitude / 6.283185f * longitudeSegmentCount;
        float snappedLatitude = SnapWithOffset(latitudeCount, Grid, 1);
        float snappedLongitude = SnapWithOffset(longitudeCount, Grid, 0);
        float latRad = snappedLatitude / grid.segment * 6.28318548202515f;
        float longRad = snappedLongitude / Mathf.Max(1f, longitudeSegmentCount) * 6.28318548202515f;
        return BlueprintUtils.GetDir(longRad, latRad);
    }

    private static void CalculateOffset(PlanetAuxData auxData, Vector3 pos, GridState state)
    {
        if (auxData.customGrids == null || auxData.activeGridIndex < 0 ||
            auxData.activeGridIndex >= auxData.customGrids.Count) return;
        PlanetGrid grid = auxData.customGrids[auxData.activeGridIndex];
        pos.Normalize();
        float latitude = BlueprintUtils.GetLatitudeRad(pos);
        float longitude = BlueprintUtils.GetLongitudeRad(pos);
        float latitudeCount = latitude / 6.28318548202515f * grid.segment;
        float longitudeSegmentCount = PlanetGrid.DetermineLongitudeSegmentCount(
            Mathf.FloorToInt(Mathf.Max(0f, Mathf.Abs(latitudeCount) - 0.1f)), grid.segment);
        float longitudeCount = longitude / 6.283185f * longitudeSegmentCount;
        float offsetLat = Snap(latitudeCount) * 5f;
        float offsetLong = Snap(longitudeCount) * 5f;
        float gridX = Mathf.Max(1f, state.SnapGrid.x);
        float gridY = Mathf.Max(1f, state.SnapGrid.y);
        state.SnapOffset = new Vector2(offsetLong % gridX, offsetLat % gridY);
    }

    private static float Snap(float value)
    {
        return Mathf.Round(value * 5f) / 5f;
    }

    private static float SnapWithOffset(float value, GridState state, int index)
    {
        if (!state.ShouldSnap) return Snap(value);
        float offset = state.SnapOffset[index];
        float grid = Mathf.Max(1f, state.SnapGrid[index]);
        float snapped = Mathf.Round((value * 5f - offset) / grid);
        return snapped / 5f * grid + offset / 5f;
    }

    private static void ResetState()
    {
        _lockedLongitude = false;
        _lockedLatitude = false;
        Grid.ShouldSnap = false;
    }

    private static readonly MethodInfo SnapCall = AccessTools.Method(typeof(AxisGridFeature), nameof(SnapModified));

    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "UpdateRaycast")]
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> PasteSnap(IEnumerable<CodeInstruction> instructions)
    {
        var list = new List<CodeInstruction>(instructions);
        if (!InsertAfterCastGround(list, typeof(BuildTool_BlueprintPaste),
                AccessTools.Method(typeof(AxisGridFeature), nameof(ApplyPasteState))))
            return instructions;
        ReplaceSnapCalls(list);
        return list;
    }

    [HarmonyPatch(typeof(BuildTool_Click), "UpdateRaycast")]
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> ClickSnap(IEnumerable<CodeInstruction> instructions)
    {
        var list = new List<CodeInstruction>(instructions);
        if (!InsertAfterCastGround(list, typeof(BuildTool_Click),
                AccessTools.Method(typeof(AxisGridFeature), nameof(ApplyClickState))))
            return instructions;
        ReplaceSnapCalls(list);
        return list;
    }

    [HarmonyPatch(typeof(BuildTool_Reform), "UpdateRaycastAndReform")]
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> ReformSnap(IEnumerable<CodeInstruction> instructions)
    {
        var list = new List<CodeInstruction>(instructions);
        if (!InsertAfterCastGround(list, typeof(BuildTool_Reform),
                AccessTools.Method(typeof(AxisGridFeature), nameof(ApplyReformState))))
            return instructions;
        return list;
    }

    private static bool InsertAfterCastGround(List<CodeInstruction> list, Type toolType, MethodInfo applyMethod)
    {
        FieldInfo castField = AccessTools.Field(toolType, "castGroundPos");
        for (int i = 1; i < list.Count; i++)
        {
            if (list[i].opcode != OpCodes.Stfld || !(list[i].operand is FieldInfo f)) continue;
            if (f.Name != "castGroundPos") continue;
            if (castField != null && f.DeclaringType != castField.DeclaringType && f != castField) continue;
            if (!list[i - 1].IsLdloc()) continue;
            list.Insert(i + 1, new CodeInstruction(OpCodes.Ldarg_0));
            list.Insert(i + 2, new CodeInstruction(OpCodes.Call, applyMethod));
            return true;
        }
        BlueprintPlusPlugin.Log.LogWarning("Axis/grid hook did not match " + toolType.Name + ".UpdateRaycast; vanilla snapping kept.");
        return false;
    }

    private static void ReplaceSnapCalls(List<CodeInstruction> list)
    {
        if (SnapCall == null) return;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].opcode != OpCodes.Callvirt) continue;
            if (!(list[i].operand is MethodInfo mi)) continue;
            if (mi.Name != "Snap" || mi.DeclaringType != typeof(PlanetAuxData)) continue;
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 2 || ps[1].ParameterType != typeof(bool)) continue;
            list[i].opcode = OpCodes.Call;
            list[i].operand = SnapCall;
        }
    }

    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "_OnClose")]
    [HarmonyPrefix]
    private static void OnBlueprintPasteClosed()
    {
        if (ModConfig.ResetOnBuildModeExit.Value) ResetState();
    }
}
