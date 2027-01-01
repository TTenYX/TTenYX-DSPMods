using System;
using HarmonyLib;

namespace BlueprintTweaks
{
    // Registers the drag-remove tool once the game has created the stock build
    // tools. The extra entry is appended so every vanilla tool keeps its index.
    [HarmonyPatch]
    public static class PlayerAction_BuildPatch
    {
        [HarmonyPatch(typeof(PlayerAction_Build), "Init")]
        [HarmonyPostfix]
        public static void InitTool(PlayerAction_Build __instance)
        {
            BuildTool[] tools = __instance.tools ?? Array.Empty<BuildTool>();
            int stockToolCount = tools.Length;
            Array.Resize(ref tools, stockToolCount + 1);

            DragRemoveBuildTool dragTool = new DragRemoveBuildTool();
            BlueprintTweaksPlugin.tool = dragTool;
            tools[stockToolCount] = dragTool;

            __instance.tools = tools;
        }
    }
}
