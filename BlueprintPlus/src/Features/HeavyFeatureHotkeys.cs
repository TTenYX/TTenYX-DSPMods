using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintTweaks.FactoryUndo;
using HarmonyLib;

namespace BlueprintPlus.Features;

internal static class UndoRedoFeature
{
    internal static void Undo()
    {
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.FactoryUndo.Value) return;
        if (GameMain.localPlanet == null || GameMain.localPlanet.factory == null) return;
        UndoManager.TryUndo();
    }

    internal static void Redo()
    {
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.FactoryUndo.Value) return;
        if (GameMain.localPlanet == null || GameMain.localPlanet.factory == null) return;
        UndoManager.TryRedo();
    }
}

internal static class DragRemoveFeature
{
    internal static void Toggle()
    {
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.DragRemove.Value) return;
        if (GameMain.mainPlayer?.controller == null) return;
        UIBuildMenu menu = UIRoot.instance?.uiGame?.buildMenu;
        if (menu == null || !menu.isDismantleMode) return;
        BuildTool_Dismantle tool = GameMain.mainPlayer.controller.actionBuild.dismantleTool;
        if (tool == null) return;
        tool.cursorType = tool.cursorType == 2 ? 0 : 2;
        try
        {
            AccessTools.Method(typeof(UIBuildMenu), "UpdateUXPanel")?.Invoke(menu, null);
        }
        catch { }
    }

    internal static void SyncConfig()
    {
        if (ModConfig.DragRemove.Value && RuntimeState.WorldEditsAllowed) return;
        if (GameMain.mainPlayer?.controller == null) return;
        BuildTool_Dismantle tool = GameMain.mainPlayer.controller.actionBuild.dismantleTool;
        if (tool != null && tool.cursorType == 2) tool.cursorType = 0;
    }
}
