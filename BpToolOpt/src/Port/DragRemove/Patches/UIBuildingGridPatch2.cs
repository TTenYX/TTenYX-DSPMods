using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintTweaks
{
    // While a drag-remove rectangle is being drawn, the stock grid renderer is
    // reused to show the dismantle tint and the selection grid box. The grid
    // material is a private field of UIBuildingGrid, hence the reflection lookup.
    [HarmonyPatch]
    public static class UIBuildingGridPatch2
    {
        private static readonly int CursorGratBoxId = Shader.PropertyToID("_CursorGratBox");
        private static readonly int ZMinId = Shader.PropertyToID("_ZMin");
        private static readonly int TintColorId = Shader.PropertyToID("_TintColor");
        private static readonly int ReformModeId = Shader.PropertyToID("_ReformMode");

        private static readonly FieldInfo MaterialField = AccessTools.Field(typeof(UIBuildingGrid), "material");

        [HarmonyPatch(typeof(UIBuildingGrid), "Update")]
        [HarmonyPriority(Priority.Last)]
        [HarmonyPostfix]
        public static void UpdateGrid(UIBuildingGrid __instance)
        {
            if (!IsHostGridAvailable()) return;

            DragRemoveBuildTool dragTool = BlueprintTweaksPlugin.tool;
            if (dragTool == null || !dragTool.active || !dragTool.isSelecting) return;

            Material material = MaterialField?.GetValue(__instance) as Material;
            if (material == null) return;

            material.SetColor(TintColorId, __instance.dismantleColor);
            material.SetFloat(ReformModeId, 0f);
            material.SetFloat(ZMinId, -0.5f);
            material.SetVector(CursorGratBoxId, (Vector4)dragTool.selectGratBox);
        }

        // The grid override only applies on a loaded, non-gas planet in normal
        // build mode (not while a blueprint mode owns the grid).
        private static bool IsHostGridAvailable()
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null || planet.type == EPlanetType.Gas) return false;

            Player mainPlayer = GameMain.mainPlayer;
            if (mainPlayer == null) return false;

            PlayerController controller = mainPlayer.controller;
            if (controller == null) return false;

            PlayerAction_Build actionBuild = controller.actionBuild;
            return actionBuild != null && actionBuild.blueprintMode == EBlueprintMode.None;
        }
    }
}
