using System;
using System.IO;
using System.Reflection;
using BlueprintTweaks.FactoryUndo;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintPlus.Decoration;
using static BlueprintPlus.UI.Loc;

namespace BlueprintPlus.Features;

/// <summary>Read on demand; only the vanilla controller may replace a live blueprint.</summary>
internal static class QuickBlueprintPaste
{
    internal static void Use(int index) => TryUse(index, null);

    private static void TryUse(int index, Confirmation confirmation)
    {
        try
        {
            if (!RuntimeState.WorldEditsAllowed || !QuickBlueprintFeature.Active ||
                (uint)index >= QuickBlueprintShelf.Capacity || QuickBlueprintFeature.Picking >= 0) return;
            var ui = UIRoot.instance.uiGame;
            var player = GameMain.mainPlayer;
            var build = player?.controller?.actionBuild;
            string relative = QuickBlueprintShelf.Get(index);
            if (string.IsNullOrEmpty(relative)) return;
            if (confirmation != null && !confirmation.Matches(build, ui, relative))
            {
                Tip(L("蓝图或选区已改变，请重新双击。", "The blueprint or selection changed. Double-click again."));
                return;
            }
            if (!Ready(ui, player, build, confirmation))
            {
                Tip(L("当前无法切换蓝图，请稍后再试。", "Cannot switch blueprints right now. Try again later."));
                return;
            }
            // Re-resolve and read again after confirmation. Nothing from the shelf is a cached blueprint.
            if (!QuickBlueprintShelf.TryFullPath(GameConfig.blueprintFolder, relative, out string full) || !File.Exists(full))
            {
                QuickBlueprintFeature.MarkInvalid(index);
                Tip(L("找不到原蓝图，请重新绑定。", "Blueprint not found. Rebind this slot."));
                return;
            }
            BlueprintData target;
            try { target = BlueprintData.CreateFromFile(full); }
            catch (IOException) { target = null; }
            if (!Usable(target))
            {
                QuickBlueprintFeature.MarkInvalid(index);
                Tip(L("蓝图为空或无效，请检查原文件。", "Empty or invalid blueprint. Check the library file."));
                return;
            }
            if (GameMain.localPlanet.gasItems?.Length > 0 &&
                (ModConfig.BlueprintOnGasGiants?.Value != true || Array.Exists(target.buildings, b => !LDB.items.Select(b.itemId).BuildInGas)))
            {
                Tip(L("这张蓝图不能在气态巨星上使用。", "Cannot use this blueprint on a gas giant."));
                return;
            }
            if (confirmation == null && (HasWork(build, ui) || BrowserHasDraft()))
            {
                var pending = new Confirmation(build, ui, relative);
                pending.Box = UIMessageBox.Show(L("切换蓝图？", "Switch blueprints?"),
                    L($"切换到第 {index + 1} 格会丢弃当前选区或未保存的编辑。",
                      $"Switching to slot {index + 1} will discard the current selection or unsaved edits."),
                    L("取消", "Cancel"), L("切换", "Switch"), UIMessageBox.QUESTION, null, () => TryUse(index, pending));
                return;
            }

            bool globe = UIGame.viewMode == EViewMode.Globe;
            // The controller clones before closing the old tool. Do not close the browser, clear the
            // clipboard or leave globe view ourselves if the clone or another mod rejects the switch.
            player.controller.OpenBlueprintPasteMode(target, full, !globe);
            if (build.blueprintMode != EBlueprintMode.Paste || !ReferenceEquals(build.blueprintClipboard, target) ||
                build.blueprintPasteTool.blueprint == null)
            {
                Tip(L("未能进入蓝图粘贴模式。", "Could not enter blueprint paste mode."));
                return;
            }
            // Switching from paste to paste skips _OnClose, which normally clears this flag.
            build.blueprintPasteTool.openFromCopy = false;
            if (globe)
            {
                GameCamera.instance.SyncBlueprintModeByPlanetMode();
                ui.globemap.CloseImmediate();
            }
            QuickBlueprintFeature.Refresh();
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log?.LogWarning($"Quick blueprint slot {index + 1}: {e}");
            Tip(L("无法切换蓝图，请检查原文件和当前状态。", "Cannot switch blueprints. Check the file and game state."));
        }
    }

    private static bool Ready(UIGame ui, Player player, PlayerAction_Build build, Confirmation confirmation)
    {
        // OnButton2Click calls Resp2 BEFORE PopMessage. Only our own sole dialog is permissible.
        if (UIMessageBox.activeCount != (confirmation == null ? 0 : 1) ||
            !ReferenceEquals(UIMessageBox.TopMessage(), confirmation?.Box)) return false;
        var planet = GameMain.localPlanet;
        if (!VFPreload.dbDone || !VFInput.readyToEnterBlueprintMode || VFInput.inputing || DSPGame.IsCombatCutscene ||
            GameMain.isLoading || GameMain.loadErrored || GameMain.history == null || GameMain.history.blueprintLimit == 0 ||
            player == null || !player.isAlive || player.sailing || build?.blueprintPasteTool == null ||
            player.controller.cmd.type == ECommand.Creative || planet == null || !planet.loaded || !planet.factoryLoaded ||
            planet.factory == null || player.planetData != planet || build.blueprintPasteTool.factory != planet.factory ||
            !build.blueprintPasteTool.inited || GameCamera.instance == null || !ui.blueprintPasteInspector.inited ||
            UndoManager.IgnoreAllEvents.Value || BlueprintBatchSettingsFeature.IsOpen ||
            ui.recipePicker.active || ui.itemPicker.active || ui.signalPicker.active || ui.signalTagPicker.active ||
            ui.color256Picker.active || ui.color249Picker.active || ui.simpleColorPicker.active || ui.lootFilter.active) return false;
        if (build.blueprintMode == EBlueprintMode.Paste && build.blueprintPasteTool.isDragging) return false;
        var copy = build.blueprintCopyTool;
        return build.blueprintMode != EBlueprintMode.Copy || (copy != null && !copy.hasErrorInserterData &&
            copy.currSelectMethod == BuildTool_BlueprintCopy.SelectMethod.None);
    }

    // isValid does not check the indices or prototypes ResetStates immediately dereferences.
    // Leave technology limits, placement and inventory to the native preview, including reform-only BPs.
    private static bool Usable(BlueprintData bp)
    {
        if (BlueprintData.IsNullOrEmpty(bp) || (uint)bp.primaryAreaIdx >= bp.areas.Length ||
            (uint)bp.cursorTargetArea >= bp.areas.Length || bp.dragBoxSize_x <= 0 || bp.dragBoxSize_y <= 0) return false;
        for (int i = 0; i < bp.areas.Length; i++)
        {
            var area = bp.areas[i];
            if (area == null || area.areaSegments <= 0 ||
                (i != bp.primaryAreaIdx && (uint)area.parentIndex >= bp.areas.Length)) return false;
        }
        for (int i = 0; i < bp.buildings.Length; i++)
        {
            var b = bp.buildings[i];
            if (b == null || b.index != i || (uint)b.areaIndex >= bp.areas.Length ||
                LDB.items.Select(b.itemId) == null || LDB.models.Select(b.modelIndex)?.prefabDesc == null) return false;
        }
        foreach (var rect in bp.reformData.rects)
            if (rect.areaIndex >= bp.areas.Length || rect.count == 0) return false;
        return true;
    }

    private static bool HasWork(PlayerAction_Build build, UIGame ui)
    {
        if (build.blueprintMode == EBlueprintMode.Copy)
        {
            var copy = build.blueprintCopyTool;
            if (copy.selectedObjIds?.Count > 0 || copy.hasReform || DecorationRuntime.HasCommittedVegetationSelection() ||
                !BlueprintData.IsNullOrEmpty(copy.blueprint)) return true;
            var inspector = ui.blueprintCopyInspector;
            return inspector.active && (ChangedPath(inspector) || !Same(inspector.blueprint, BlueprintData.CreateNew(), true));
        }
        if (build.blueprintMode != EBlueprintMode.Paste) return false;
        var paste = build.blueprintPasteTool;
        var view = ui.blueprintPasteInspector;
        if (view.active && (ChangedPath(view) || !ReferenceEquals(view.blueprint, paste.blueprint))) return true;
        // The clipboard holds the original, the tool edits a clone. A saved edit can be newer
        // than the clipboard. Never trust a missing/unreadable file as proof a draft was saved.
        if (!paste.openFromCopy && Same(paste.blueprint, build.blueprintClipboard)) return false;
        return !view.active || !MatchesLibrary(view);
    }

    internal static bool BrowserHasDraft()
    {
        try
        {
            var browser = UIRoot.instance.uiGame.blueprintBrowser;
            if (browser == null || !browser.active) return false;
            if (browser.inspector.active && !MatchesLibrary(browser.inspector)) return true;
            var book = browser.boolInspector;
            if (book == null || !book.active) return false;
            if (book.originalPath != book.newPath || string.IsNullOrEmpty(book.originalPath)) return true;
            var field = typeof(UIBlueprintBookInspector).GetField("header", BindingFlags.NonPublic | BindingFlags.Instance);
            if (!(field?.GetValue(book) is BlueprintBookHeader current)) return true;
            var saved = new BlueprintBookHeader();
            saved.LoadFromConfig(book.originalPath);
            return current.headerStr != saved.headerStr || book.descTextInput.text != current.desc;
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log?.LogDebug("Quick blueprint: keeping browser open: " + e.Message);
            return true;
        }
    }

    private static bool ChangedPath(UIBlueprintInspector inspector)
    {
        string baseline = inspector.originalPath;
        if (string.IsNullOrEmpty(baseline))
            baseline = Path.GetFileNameWithoutExtension(BlueprintData.GenerateNewFileName(null));
        return inspector.newPath != baseline || inspector.savePathInput.text != inspector.newPath;
    }

    private static bool MatchesLibrary(UIBlueprintInspector inspector)
    {
        if (string.IsNullOrEmpty(inspector.originalPath) || ChangedPath(inspector) ||
            !QuickBlueprintShelf.TryFullPath(GameConfig.blueprintFolder, inspector.originalPath + ".txt", out string path)) return false;
        try { return Same(inspector.blueprint, BlueprintData.CreateFromFile(path)); }
        catch (IOException) { return false; }
    }

    // Compare only at a user action, not per frame. Refresh(forModify:true) is also called on
    // clean previews (e.g. restoring a saved anchor), and false can mean a string was pasted.
    private static bool Same(BlueprintData a, BlueprintData b, bool emptyCopy = false)
    {
        if (a == null || b == null) return false;
        if (emptyCopy) b.time = a.time; // b is a new, disposable blank blueprint.
        if (a.headerStr != b.headerStr || a.buildings.Length != b.buildings.Length ||
            a.areas.Length != b.areas.Length || a.reformData.rects.Length != b.reformData.rects.Length) return false;
        using var left = new MemoryStream();
        using var right = new MemoryStream();
        using var w1 = new BinaryWriter(left);
        using var w2 = new BinaryWriter(right);
        a.Export(w1);
        b.Export(w2);
        return left.Length == right.Length && left.GetBuffer().AsSpan(0, (int)left.Length)
            .SequenceEqual(right.GetBuffer().AsSpan(0, (int)right.Length));
    }

    // Scoped to the native dialog's callback: no static draft, session or pending action to reset.
    private sealed class Confirmation
    {
        internal UIMessageBox Box;
        private readonly int _revision = QuickBlueprintShelf.Revision;
        private readonly GameData _world = GameMain.data;
        private readonly PlanetFactory _factory = GameMain.localPlanet.factory;
        private readonly string _relative;
        private readonly PlayerAction_Build _build;
        private readonly EBlueprintMode _mode;
        private readonly BlueprintData _copy, _paste, _browser, _clipboard;
        private readonly string _book;

        internal Confirmation(PlayerAction_Build build, UIGame ui, string relative)
        {
            _build = build;
            _mode = build.blueprintMode;
            _relative = relative;
            _copy = build.blueprintCopyTool.blueprint;
            _paste = build.blueprintPasteTool.blueprint;
            _clipboard = build.blueprintClipboard;
            _browser = ui.blueprintBrowser.inspector.blueprint;
            _book = ui.blueprintBrowser.boolInspector.originalPath;
        }

        internal bool Matches(PlayerAction_Build build, UIGame ui, string relative) =>
            _revision == QuickBlueprintShelf.Revision && _relative == relative && ReferenceEquals(_world, GameMain.data) &&
            ReferenceEquals(_factory, GameMain.localPlanet?.factory) && ReferenceEquals(_build, build) && _mode == build.blueprintMode &&
            ReferenceEquals(_copy, build.blueprintCopyTool.blueprint) && ReferenceEquals(_paste, build.blueprintPasteTool.blueprint) &&
            ReferenceEquals(_clipboard, build.blueprintClipboard) && ReferenceEquals(_browser, ui.blueprintBrowser.inspector.blueprint) &&
            _book == ui.blueprintBrowser.boolInspector.originalPath;
    }

    private static void Tip(string message)
    {
        if (UIRoot.instance != null && UIRoot.instance.uiGame != null && UIRoot.instance.uiGame.active)
            UIRealtimeTip.Popup(message, false);
    }
}
