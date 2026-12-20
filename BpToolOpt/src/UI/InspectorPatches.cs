using BpToolOpt.Core;
using HarmonyLib;

namespace BpToolOpt.UI;

[HarmonyPatch]
internal static class InspectorPatches
{
    [HarmonyPatch(typeof(UIBlueprintInspector), nameof(UIBlueprintInspector.Refresh))]
    [HarmonyPostfix]
    internal static void AfterRefresh(UIBlueprintInspector __instance)
    {
        if (!RuntimeState.CoreUiAllowed) return;
        try
        {
            InspectorView.Ensure(__instance).AfterVanillaRefresh();
        }
        catch (System.Exception e)
        {
            BpToolOptPlugin.Log.LogWarning("Blueprint inspector view failed; native UI left in place: " + e);
        }
        try
        {
            // Merged from BpFieldDragSort: property-row drag handles follow every refresh.
            BpToolOpt.Features.FieldDragSortFeature.OnInspectorRefresh(__instance);
        }
        catch (System.Exception e)
        {
            BpToolOptPlugin.Log.LogWarning("Blueprint property drag-sort hook failed: " + e.Message);
        }
    }

    [HarmonyPatch(typeof(UIBlueprintInspector), "_OnOpen")]
    [HarmonyPostfix]
    internal static void AfterOpen(UIBlueprintInspector __instance)
    {
        if (!RuntimeState.CoreUiAllowed) return;
        InspectorView view = __instance.GetComponent<InspectorView>();
        if (view != null) view.AfterOpen();
    }
}
