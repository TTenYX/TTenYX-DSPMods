using System;
using BepInEx.Bootstrap;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintPlus.Decoration;
using BlueprintTweaks.FactoryUndo;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.Features;

internal static class BlueprintSelectAllFeature
{
    private const string UxaGuid = "org.soardev.uxassist";
    private static bool _checkedUxa;
    private static int _lastCompletedFrame = -1;
    private static readonly WeakReference<BlueprintData> LastClipboard = new(null);

    private static bool Enabled => ModConfig.BlueprintSelectAll?.Value == true && RuntimeState.WorldEditsAllowed;

    internal static void Trigger()
    {
        if (!Enabled || !TryGetCopy(out var action, out var tool, out var factory)) return;
        SelectAll(action, tool, factory, "BlueprintPlus key");
    }

    private static bool TryGetCopy(out PlayerAction_Build action, out BuildTool_BlueprintCopy tool, out PlanetFactory factory)
    {
        action = GameMain.mainPlayer?.controller?.actionBuild;
        tool = action?.blueprintCopyTool;
        factory = GameMain.localPlanet?.factory;
        return tool != null && tool.active && action.blueprintMode == EBlueprintMode.Copy &&
            factory != null && ReferenceEquals(tool.factory, factory) && tool.selectedObjIds != null && tool.preSelectObjIds != null;
    }

    private static void SelectAll(PlayerAction_Build action, BuildTool_BlueprintCopy tool, PlanetFactory factory, string source)
    {
        // A non-modal HUD hover is not text entry. Allow the shortcut while the
        // pointer sits over the blueprint inspector, but never commit a drag.
        string blocked = VFInput.inputing ? "text input"
            : VFInput.inFullscreenGUI || VFInput.inCombatScreenGUI || VFInput.inScreenshotMode ? "screen overlay"
            : !GameMain.isRunning || GameMain.isPaused || DSPGame.IsMenuDemo || DSPGame.IsCombatCutscene ? "world not in play"
            : UIMessageBox.TopMessage() != null || BlueprintBatchSettingsFeature.IsOpen ? "another dialog is open"
            : UndoManager.IgnoreAllEvents.Value ? "factory history replay"
            : tool.currSelectMethod != BuildTool_BlueprintCopy.SelectMethod.None ? "selection drag in progress"
            : null;
        if (blocked != null)
        {
            BlueprintPlusPlugin.Log.LogDebug($"Blueprint select all ignored: source={source}; reason={blocked}");
            return;
        }

        int frame = Time.frameCount;
        if (_lastCompletedFrame == frame && action.blueprintClipboard != null &&
            LastClipboard.TryGetTarget(out var last) && ReferenceEquals(last, action.blueprintClipboard)) return;

        try
        {
            // Preselection is rendered as a removal preview when no drag is active.
            // Clear only the pending preview, not any committed foundation cells.
            tool.ClearPreSelection();
            var ids = tool.selectedObjIds;
            ids.Clear();
            var entities = factory.entityPool;
            if (entities != null)
                for (int i = 1, cursor = Math.Min(factory.entityCursor, entities.Length); i < cursor; i++)
                    if (entities[i].id == i) ids.Add(i);
            bool includeUnbuilt = ModConfig.BlueprintSelectAllIncludeUnbuilt == null || ModConfig.BlueprintSelectAllIncludeUnbuilt.Value;
            if (includeUnbuilt)
            {
                var prebuilds = factory.prebuildPool;
                if (prebuilds != null)
                    for (int i = 1, cursor = Math.Min(factory.prebuildCursor, prebuilds.Length); i < cursor; i++)
                        if (prebuilds[i].id == i) ids.Add(-i);
            }

            // Vegetation IDs are in a different pool and must never be written into
            // selectedObjIds. Generate the owned clipboard after both sets commit.
            int decorations = DecorationRuntime.SelectAllCopyableVegetation();
            tool.RefreshBlueprintData();
            tool.DeterminePreviews();
            LastClipboard.SetTarget(action.blueprintClipboard);
            _lastCompletedFrame = frame;
            BlueprintPlusPlugin.Log.LogInfo($"Blueprint select all: source={source}; buildings={ids.Count}; decorations={decorations}; includeUnbuilt={includeUnbuilt}; blueprintEntries={action.blueprintClipboard?.buildings?.Length ?? 0}");
        }
        catch (Exception e) { BlueprintPlusPlugin.Log.LogError("Blueprint select all failed (" + source + "): " + e); }
    }

    // Optional integration, not another key binding. UXA retains its own shortcut,
    // custom keys, enable state and unchanged behavior when BlueprintPlus opts out.
    internal static void TryInstallUxaCompatibility(Harmony harmony)
    {
        if (_checkedUxa || harmony == null) return;
        if (!Chainloader.PluginInfos.TryGetValue(UxaGuid, out var info) || info.Instance == null)
        {
            if (VFPreload.dbDone) _checkedUxa = true;
            return;
        }
        _checkedUxa = true;
        try
        {
            var type = info.Instance.GetType().Assembly.GetType("UXAssist.Functions.FactoryFunctions", false);
            var original = type == null ? null : AccessTools.DeclaredMethod(type, "SelectAllBuildingsInBlueprintCopy", Type.EmptyTypes);
            if (original == null || !original.IsStatic || original.ReturnType != typeof(void))
            {
                BlueprintPlusPlugin.Log.LogDebug("Blueprint select all: unrecognized UXAssist action; its shortcut is unchanged.");
                return;
            }
            harmony.Patch(original, prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(BlueprintSelectAllFeature), nameof(BeforeUxaSelectAll))));
            BlueprintPlusPlugin.Log.LogInfo("Blueprint select all: registered optional UXAssist bridge (no shortcut or setting changes).");
        }
        catch (Exception e) { BlueprintPlusPlugin.Log.LogWarning("Blueprint select all: UXAssist bridge unavailable: " + e.Message); }
    }

    private static bool BeforeUxaSelectAll()
    {
        if (!Enabled || !DecorationGate.Active || !TryGetCopy(out var action, out var tool, out var factory)) return true;
        SelectAll(action, tool, factory, "UXAssist action");
        return false;
    }

    internal static void Reset()
    {
        _checkedUxa = false;
        _lastCompletedFrame = -1;
        LastClipboard.SetTarget(null);
    }
}
