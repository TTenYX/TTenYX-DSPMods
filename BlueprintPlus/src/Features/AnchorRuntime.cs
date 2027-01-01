using BlueprintPlus.Core;
using BlueprintPlus.Data;
using HarmonyLib;

namespace BlueprintPlus.Features;

/// <summary>
/// Keeps a blueprint's saved anchor in the side table and applies it when the
/// paste tool opens or the player cycles the anchor with the game's rotate key.
/// </summary>
[HarmonyPatch]
internal static class AnchorRuntime
{
    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "_OnOpen")]
    [HarmonyPostfix]
    private static void AfterPasteToolOpen(BuildTool_BlueprintPaste __instance)
    {
        if (!RuntimeState.WorldEditsAllowed || __instance == null || __instance.blueprint == null) return;
        byte anchor = BlueprintExtStore.GetAnchor(__instance.blueprint);
        if (anchor == 0) return;
        __instance.anchorType = anchor;
        UIBlueprintInspector inspector = GetInspector(__instance);
        if (inspector != null) inspector.Refresh(true, true, true, false);
    }

    [HarmonyPatch(typeof(PlayerController), "OpenBlueprintPasteMode")]
    [HarmonyPostfix]
    private static void AfterOpenPasteMode(PlayerController __instance)
    {
        if (!RuntimeState.WorldEditsAllowed) return;
        BuildTool_BlueprintPaste tool = __instance.actionBuild.blueprintPasteTool;
        if (tool == null || tool.blueprint == null) return;
        byte anchor = BlueprintExtStore.GetAnchor(tool.blueprint);
        if (anchor != 0) tool.anchorType = anchor;
    }

    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "DeterminAnchorType")]
    [HarmonyPostfix]
    private static void AfterAnchorCycled(BuildTool_BlueprintPaste __instance, bool __result)
    {
        if (!__result || !RuntimeState.WorldEditsAllowed || __instance == null || __instance.blueprint == null) return;
        BlueprintExtStore.SetAnchor(__instance.blueprint, (byte)__instance.anchorType);
        UIBlueprintInspector inspector = GetInspector(__instance);
        if (inspector != null) inspector.Refresh(true, true, true, false);
    }

    private static UIBlueprintInspector GetInspector(BuildTool_BlueprintPaste tool)
    {
        return AccessTools.Field(typeof(BuildTool_BlueprintPaste), "uiInspector").GetValue(tool) as UIBlueprintInspector;
    }
}
