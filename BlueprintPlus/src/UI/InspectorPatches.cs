using System;
using BlueprintPlus.Core;
using HarmonyLib;

namespace BlueprintPlus.UI;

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
            // Runs before the fold view captures the native block heights.
            AfterRefreshDecorationCount(__instance);
        }
        catch (System.Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("[DecorationBlueprint] Inspector decoration count adjustment failed: " + e.Message);
        }
        try
        {
            InspectorView.Ensure(__instance).AfterVanillaRefresh();
        }
        catch (System.Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Blueprint inspector view failed; native UI left in place: " + e);
        }
        try
        {
            // Merged from BpFieldDragSort: property-row drag handles follow every refresh.
            BlueprintPlus.Features.FieldDragSortFeature.OnInspectorRefresh(__instance);
        }
        catch (System.Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Blueprint property drag-sort hook failed: " + e.Message);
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

    /// <summary>
    /// Native inspector groups by itemId and removes every building with a
    /// right-click. Decoration placeholders all share item 1099, so letting
    /// that tile through would delete all vegetation as if it were sand.
    /// Keep the safe decoration-specific actions in the read-only summary and
    /// refuse this native bulk removal when the blueprint contains any.
    /// </summary>
    [HarmonyPatch(typeof(UIBlueprintInspector), nameof(UIBlueprintInspector.OnItemRemove))]
    [HarmonyPrefix]
    internal static bool BeforeNativeItemRemove(UIBlueprintInspector __instance, int itemId)
    {
        try
        {
            if (itemId == 1099 && __instance != null && __instance.blueprint != null &&
                DecorationInspectorRules.ContainsDecorations(__instance.blueprint.buildings))
            {
                BlueprintPlusPlugin.Log.LogInfo("[DecorationBlueprint] Refused native right-click bulk removal of item 1099: blueprint contains decoration placeholders.");
                return false;
            }
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("[DecorationBlueprint] Inspector removal guard failed closed: " + e.Message);
            return false;
        }
        return true;
    }

    /// <summary>Exclude decoration placeholders from the native facility count and hide the merged sand tile.</summary>
    internal static void AfterRefreshDecorationCount(UIBlueprintInspector __instance)
    {
        try
        {
            if (!RuntimeState.CoreUiAllowed || __instance == null || __instance.blueprint == null) return;
            BlueprintBuilding[] all = __instance.blueprint.buildings;
            if (!DecorationInspectorRules.ContainsDecorations(all)) return;
            int count = 0;
            for (int i = 0; i < all.Length; i++) if (!DecorationInspectorRules.IsDecoration(all[i])) count++;
            GameHistoryData history = GameMain.history;
            if (history == null || history.blueprintLimit > 1000000)
                __instance.buildingCountText.text = string.Format("几个蓝图设施无限".Translate(), count);
            else
                __instance.buildingCountText.text = string.Format("几个蓝图设施".Translate(), count, history.blueprintLimit);
            __instance.buildingCountText.color = history != null && count > history.blueprintLimit
                ? __instance.buildingCountExceedColor : __instance.buildingCountNormalColor;
            UIBlueprintComponentItem prefab = __instance.componentPrefab;
            if (prefab != null && prefab.transform != null && prefab.transform.parent != null)
            {
                UIBlueprintComponentItem[] items = prefab.transform.parent.GetComponentsInChildren<UIBlueprintComponentItem>(true);
                var visible = new System.Collections.Generic.List<UIBlueprintComponentItem>();
                for (int i = 0; i < items.Length; i++)
                {
                    UIBlueprintComponentItem item = items[i];
                    if (item == null || item.itemId == 0) continue;
                    if (item.itemId == 1099)
                    {
                        if (item.gameObject.activeSelf) item.gameObject.SetActive(false);
                        continue;
                    }
                    if (item.gameObject.activeSelf) visible.Add(item);
                }
                // Native layout keeps the hidden 1099 tile's slot, leaving a
                // 46px hole before the icons that follow it. Reflow the visible
                // tiles so no empty slot remains.
                visible.Sort((a, b) => a.position.CompareTo(b.position));
                for (int i = 0; i < visible.Count; i++) visible[i].position = i;
                int rows = System.Math.Max(1, (visible.Count + 7) / 8);
                float height = 44f + rows * 46f;
                if (__instance.group2 != null)
                    __instance.group2.sizeDelta = new UnityEngine.Vector2(__instance.group2.sizeDelta.x, height);
            }
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("[DecorationBlueprint] Inspector decoration count adjustment failed: " + e.Message);
        }
    }
}
