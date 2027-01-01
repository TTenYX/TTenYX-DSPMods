using BlueprintPlus.Config;
using BlueprintPlus.Core;

namespace BlueprintPlus.Features;

internal static class MirrorFeature
{
    internal static void Initialize()
    {
        BlueprintTweaks.BlueprintUtilsPatch2.Init();
    }

    internal static void ToggleLongitude()
    {
        if (!Usable() || RefuseDecorationMirror()) return;
        BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong = !BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong;
        BlueprintTweaks.BlueprintUtilsPatch2.UpdateBlueprintDisplay();
    }

    internal static void ToggleLatitude()
    {
        if (!Usable() || RefuseDecorationMirror()) return;
        BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat = !BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat;
        BlueprintTweaks.BlueprintUtilsPatch2.UpdateBlueprintDisplay();
    }

    internal static void SyncConfig()
    {
        if (ModConfig.MirrorBlueprints.Value && RuntimeState.WorldEditsAllowed) return;
        if (BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong || BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat)
        {
            BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong = false;
            BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat = false;
            BlueprintTweaks.BlueprintUtilsPatch2.UpdateBlueprintDisplay();
        }
    }

    // Decoration placeholder positions/scales need a dedicated transform. Until
    // that is implemented, never silently run the building-only mirror over a
    // blueprint containing them: clear any active mirror and leave data intact.
    private static bool RefuseDecorationMirror()
    {
        if (!ModConfig.DecorationBlueprint.Value) return false;
        UIBlueprintInspector[] inspectors;
        try { inspectors = UnityEngine.Object.FindObjectsOfType<UIBlueprintInspector>(true); }
        catch { return false; }
        for (int i = 0; i < inspectors.Length; i++)
        {
            UIBlueprintInspector inspector = inspectors[i];
            if (inspector == null || inspector.blueprint == null || !inspector.gameObject.activeInHierarchy) continue;
            if (!BlueprintPlus.UI.DecorationInspectorRules.ContainsDecorations(inspector.blueprint.buildings)) continue;
            bool changed = BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong || BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat;
            BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong = false;
            BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat = false;
            if (changed) BlueprintTweaks.BlueprintUtilsPatch2.UpdateBlueprintDisplay();
            UIRealtimeTip.Popup(BlueprintPlus.UI.Loc.L("含装饰的蓝图不支持镜像，已保持原样", "Mirroring a blueprint with decorations is not supported; left unchanged"));
            return true;
        }
        return false;
    }

    private static bool Usable()
    {
        return RuntimeState.WorldEditsAllowed && ModConfig.MirrorBlueprints.Value;
    }
}
