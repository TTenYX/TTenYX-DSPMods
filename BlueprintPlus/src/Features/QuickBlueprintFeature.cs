using System;
using System.Globalization;
using System.IO;
using BepInEx;
using BlueprintPlus.Core;
using BlueprintPlus.UI;
using HarmonyLib;
using UnityEngine;
using static BlueprintPlus.UI.Loc;

namespace BlueprintPlus.Features;

/// <summary>Session and browser coordination. Only the shelf, never the HUD, goes into a save.</summary>
internal static class QuickBlueprintFeature
{
    private static GameData _world;
    private static UIGame _game;
    private static QuickBlueprintWindow _window;
    private static bool _loaded, _visible, _openFailed, _browserWasOpen, _warned;
    private static bool _legacyPosition;
    private static int _pick = -1, _pickRevision;
    private static QuickClickPair _clicks;
    private static Vector2 _position = new(0.015f, 0.8f);
    private static float _saveAt = -1;
    private static string _activeKey, _activeRelative;
    private static string Preferences => Path.Combine(Paths.ConfigPath, "TTenYX.DSP.BlueprintPlus.quick-window");

    internal static bool Pinned { get; private set; }
    internal static bool Active => _window != null && _window.active && _window.gameObject.activeInHierarchy &&
        _visible && ReferenceEquals(_world, GameMain.data) && CanShow();
    internal static bool Interactive => Active && UIMessageBox.TopMessage() == null;
    internal static int Picking => _pick;
    internal static Vector2 Position => _position;
    internal static bool HasLegacyPosition => _legacyPosition;

    private static bool CanShow() => RuntimeState.WorldEditsAllowed && GameMain.isRunning && !DSPGame.IsMenuDemo &&
        _game != null && _game.active && !GameMain.isPaused && !GameMain.isFullscreenPaused && !_game.escMenu.active &&
        !_game.hideAllUI0 && !_game.hideAllUI1 && !VFInput.inScreenshotMode && !VFInput.inFullscreenGUI &&
        !VFInput.inCombatScreenGUI && DSPGame.milkyWayLogic?.running != true;

    internal static void InstallEscapeHook(Harmony harmony)
    {
        try
        {
            // Keep this optional hook separate from PatchAll so version drift
            // cannot disable the rest of the plugin or the manual close button.
            var target = AccessTools.DeclaredMethod(typeof(GameMain), "PausingInputLogic", Type.EmptyTypes);
            if (target == null) throw new MissingMethodException(nameof(GameMain), "PausingInputLogic");
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(QuickBlueprintFeature), nameof(EscapeBeforePause))
                { priority = Priority.Last });
            BlueprintPlusPlugin.Log?.LogInfo("Quick Blueprint Library: Escape before pause installed");
        }
        catch (Exception e) { BlueprintPlusPlugin.Log?.LogWarning("Quick Blueprint Library Escape unavailable: " + e.Message); }
    }

    private static void EscapeBeforePause()
    {
        // Vanilla windows, dialogs and build tools get the initial Escape. If
        // they call UseEscape, it never reaches the delayed pause path.
        if (!VFInput.delayedEscape || VFInput.inputing) return;
        try
        {
            if (!Interactive || GameMain.inOtherScene || GameMain.mainPlayer?.respawning != false) return;
            if (!_window.CloseSettings())
            {
                if (Pinned) return;
                Close();
            }
            VFInput.UseEscape();
        }
        catch (Exception e) { BlueprintPlusPlugin.Log?.LogWarning("Quick Blueprint Library Escape close failed: " + e.Message); }
    }

    internal static void Tick()
    {
        try
        {
            if (!RuntimeState.WorldEditsAllowed || !GameMain.isRunning || DSPGame.IsMenuDemo || GameMain.data == null ||
                UIRoot.instance == null || UIRoot.instance.uiGame == null)
            {
                if (_world != null) Shutdown();
                return;
            }
            if (!ReferenceEquals(_world, GameMain.data) || _game != UIRoot.instance.uiGame)
            {
                Shutdown();
                _world = GameMain.data;
                _game = UIRoot.instance.uiGame;
                if (!DspCoreBridge.QuickSaveRegistered) QuickBlueprintShelf.Reset();
                if (!_loaded) LoadPreferences();
            }
            if (_saveAt >= 0 && Time.unscaledTime >= _saveAt) SavePreferences();
            if (!_visible || _openFailed) return;
            if (!CanShow())
            {
                // Do not let transient menus, hidden HUD or the native Esc path change user intent.
                if (_window != null && _window.active) Hide();
                return;
            }
            if (_window == null || !_window.active) Show();
            bool browser = _game.blueprintBrowser.active;
            if (_pick >= 0 && (!browser || _pickRevision != QuickBlueprintShelf.Revision)) CancelPick();
            if (_browserWasOpen && !browser) Refresh();
            _browserWasOpen = browser;
            _window.Sync();
        }
        catch (Exception e) { Fail(e); }
    }

    internal static void Toggle()
    {
        try
        {
            if (!CanShow() || VFInput.inputing || UIMessageBox.TopMessage() != null || !ReferenceEquals(_world, GameMain.data)) return;
            if (_visible && !_openFailed) { Close(); return; }
            _openFailed = false;
            _visible = true;
            Show();
            SavePreferences();
        }
        catch (Exception e) { Fail(e); }
    }

    private static void Show()
    {
        if (_window == null) _window = QuickBlueprintWindow.Create(_game);
        _window._Open();
        _window.Raise();
        Refresh();
        if (!_warned && !DspCoreBridge.QuickSaveRegistered)
        {
            _warned = true;
            UIRealtimeTip.Popup(L("未接入 DSPCore 存档功能，快速蓝图库的绑定仅在本局有效。",
                "DSPCore save support is unavailable. Quick Blueprint Library bindings will only last for this session."), false);
        }
    }

    private static void Hide()
    {
        _pick = -1;
        _clicks.Clear();
        if (_window != null) _window._Close();
    }

    internal static void Close()
    {
        Hide();
        _visible = false;
        SavePreferences();
    }

    internal static void Shutdown()
    {
        if (_saveAt >= 0) SavePreferences();
        try
        {
            Hide();
            if (_window != null) _window._Destroy();
        }
        catch (Exception e) { BlueprintPlusPlugin.Log?.LogWarning("Quick blueprints close: " + e.Message); }
        _window = null;
        _world = null;
        _game = null;
        _openFailed = _browserWasOpen = _warned = false;
    }

    private static void Fail(Exception error)
    {
        if (!_openFailed) BlueprintPlusPlugin.Log?.LogWarning("Quick blueprints UI unavailable: " + error);
        _openFailed = true;
        Hide();
        if (_window != null) _window._Destroy();
        _window = null;
    }

    internal static void Refresh()
    {
        _clicks.Clear();
        if (_window != null && _window.active) _window.Refresh();
    }

    internal static void MarkInvalid(int index)
    {
        if (Active) _window.MarkInvalid(index);
    }

    internal static void Click(int index, bool right)
    {
        if (!Interactive || (uint)index >= QuickBlueprintShelf.Capacity) return;
        if (_window.DismissMenu() || _pick >= 0) { _clicks.Clear(); return; }
        if (string.IsNullOrEmpty(QuickBlueprintShelf.Get(index)))
        {
            _clicks.Clear();
            if (!right) BeginPick(index);
            return;
        }
        if (right) { _clicks.Clear(); _window.ShowMenu(index); }
        else if (_clicks.Accept(index, Time.unscaledTime)) QuickBlueprintPaste.Use(index);
    }

    internal static void ResetClicks() => _clicks.Clear();

    internal static void TogglePin()
    {
        if (!Interactive) return;
        Pinned = !Pinned;
        _window.UpdatePin();
        if (Pinned) _window.Raise();
        SavePreferences();
    }

    internal static void ConfigureLayout(int rows, int columns, int displayRows)
    {
        if (!Interactive || _pick >= 0) return;
        int previous = QuickBlueprintShelf.Revision;
        if (!QuickBlueprintShelf.Configure(rows, columns, displayRows)) return;
        _clicks.Clear();
        _window.Refresh(previous);
    }

    internal static void BeginPick(int index)
    {
        if (!Interactive || (uint)index >= QuickBlueprintShelf.Capacity || _pick >= 0) return;
        _window.CloseSettings();
        _window.DismissMenu();
        var browser = _game.blueprintBrowser;
        if (!browser.active) _game.OpenBlueprintBrowser();
        if (!browser.active) return;
        _pickRevision = QuickBlueprintShelf.Revision;
        _pick = index;
        _window.Raise();
        Refresh();
    }

    internal static void CancelPick()
    {
        _pick = -1;
        Refresh();
    }

    // A left click on a library card while a quick slot is picked binds that slot directly.
    // The native click still selects the blueprint and opens its inspector.
    internal static void BindFromPick(string fullPath)
    {
        if (!Interactive || _pick < 0 || _pickRevision != QuickBlueprintShelf.Revision) return;
        int index = _pick;
        if (!Bind(index, fullPath)) return;
        CancelPick();
    }

    internal static void BindFromBrowser(int index, string fullPath)
    {
        if (!Interactive || (uint)index >= QuickBlueprintShelf.Capacity) return;
        var owner = _window;
        var revision = QuickBlueprintShelf.Revision;
        var previous = QuickBlueprintShelf.Get(index);
        void Commit()
        {
            if (owner != null && owner == _window && Active && revision == QuickBlueprintShelf.Revision && Bind(index, fullPath))
                CancelPick();
        }
        if (string.IsNullOrEmpty(previous)) { Commit(); return; }
        UIMessageBox.Show(L("替换快速蓝图库的快捷项？", "Replace shortcut in Quick Blueprint Library?"),
            L($"替换第 {index+1} 格的快捷项。蓝图库里的原文件不变。", $"Replace the shortcut in slot {index+1}. Library files are unchanged."),
            L("取消", "Cancel"), L("替换", "Replace"), 0, null, () => Commit());
    }

    private static bool Bind(int index, string fullPath)
    {
        if (TryReadBinding(fullPath, out string relative))
            return QuickBlueprintShelf.Set(index, relative) || QuickBlueprintShelf.Get(index) == relative;
        InvalidBlueprintTip();
        return false;
    }

    // From the live browser this adds one reference (and at most one visible row),
    // then opens or raises the shelf at the new slot. Never closes or selects a file.
    internal static void AddFromLibrary(string fullPath)
    {
        if (!CanShow() || !ReferenceEquals(_world, GameMain.data) || !_game.blueprintBrowser.active ||
            UIMessageBox.TopMessage() != null) return;
        if (!TryReadBinding(fullPath, out string relative)) { InvalidBlueprintTip(); return; }

        var result = QuickBlueprintShelf.AddNext(relative, out int index);
        switch (result)
        {
            case QuickBlueprintShelf.AddResult.Added:
            case QuickBlueprintShelf.AddResult.ExpandedAndAdded:
                CancelPick();
                int columns = QuickBlueprintShelf.Layout.columns;
                int row = index / columns + 1, column = index % columns + 1;
                OpenAfterAdd(index);
                UIRealtimeTip.Popup(L($"已添加到快速蓝图库：第 {row} 行，第 {column} 格。",
                    $"Added to Quick Blueprint Library: row {row}, slot {column}."), false);
                break;
            case QuickBlueprintShelf.AddResult.ExpandedButFull:
                CancelPick();
                if (Active)
                {
                    var layout = QuickBlueprintShelf.Layout;
                    _window.Reveal((layout.rows - 1) * layout.columns);
                }
                UIRealtimeTip.Popup(L("新展开的一行已有蓝图，未覆盖、未添加。",
                    "The expanded row already has blueprints. Nothing was replaced or added."), false);
                break;
            case QuickBlueprintShelf.AddResult.Full:
                UIRealtimeTip.Popup(L($"快速蓝图库已满（{QuickBlueprintShelf.MaxRows} 行），未添加。",
                    $"Quick Blueprint Library is full ({QuickBlueprintShelf.MaxRows} rows). Nothing was added."), false);
                break;
            default:
                InvalidBlueprintTip();
                break;
        }
    }

    // Opening or raising here is a one-shot z-order change, never a pin or a lock.
    private static void OpenAfterAdd(int index)
    {
        if (!_visible || _window == null || !_window.active)
        {
            _visible = true;
            Show();
            SavePreferences();
        }
        else _window.Raise();
        if (Active) _window.Reveal(index);
    }

    // The blueprint currently in the native paste preview, relative to the library root.
    // Cached by root and full path so an unchanged paste performs no filesystem probes per frame.
    internal static string ActiveRelative()
    {
        try
        {
            var build = GameMain.mainPlayer?.controller?.actionBuild;
            var paste = build?.blueprintPasteTool;
            string path = build != null && build.blueprintMode == EBlueprintMode.Paste && paste?.blueprint != null
                ? paste.blueprintPath : null;
            if (string.IsNullOrEmpty(path))
            {
                _activeKey = _activeRelative = null;
                return null;
            }
            string root = GameConfig.blueprintFolder;
            string key = root + "\n" + path;
            if (key == _activeKey) return _activeRelative;
            _activeKey = key;
            _activeRelative = null;
            if (QuickBlueprintShelf.TryRelative(root, path, out string relative)) _activeRelative = relative;
            return _activeRelative;
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log?.LogDebug("Quick blueprint active highlight unavailable: " + e.Message);
            _activeKey = _activeRelative = null;
            return null;
        }
    }

    private static bool TryReadBinding(string fullPath, out string relative)
    {
        relative = null;
        try
        {
            var root = GameConfig.blueprintFolder;
            return QuickBlueprintShelf.TryRelative(root, fullPath, out relative) &&
                QuickBlueprintShelf.TryFullPath(root, relative, out string safe) &&
                !BlueprintData.IsNullOrEmpty(BlueprintData.CreateFromFile(safe));
        }
        catch (Exception e) { BlueprintPlusPlugin.Log?.LogWarning("Quick blueprint binding failed: " + e.Message); }
        return false;
    }

    private static void InvalidBlueprintTip() => UIRealtimeTip.Popup(L("请选择蓝图库中有效的建筑蓝图。格位未改动。",
        "Select a valid factory blueprint. No slots were changed."), false);

    // The browser reads raw mouse coordinates. A shelf hit, even on the title, must consume a drop.
    internal static bool Hit(Vector2 screenPoint, out int index)
    {
        index = -1;
        return Active && (_window.SettingsCovers(screenPoint) || _window.Hit(screenPoint, out index));
    }

    internal static void RaiseForDrop() { if (Interactive) _window.Raise(); }

    internal static void MoveTo(float x, float y)
    {
        Remember(new Vector2(Mathf.Clamp01(x), Mathf.Clamp01(y)));
        if (_window != null) _window.Place();
    }

    internal static void Remember(Vector2 position)
    {
        if (!_legacyPosition && position == _position) return;
        _legacyPosition = false;
        _position = position;
        _saveAt = Time.unscaledTime + 0.4f;
    }

    private static void LoadPreferences()
    {
        _loaded = true;
        try
        {
            string path = Preferences;
            if (!File.Exists(path) && File.Exists(LegacyMigration.LegacyQuickWindowPath))
                path = LegacyMigration.LegacyQuickWindowPath;
            if (!File.Exists(path)) return;
            var fields = File.ReadAllText(path).Split('|');
            bool legacy = fields.Length == 4;
            if ((!legacy && (fields.Length != 5 || fields[4] != "top")) ||
                !bool.TryParse(fields[0], out bool visible) || !bool.TryParse(fields[1], out bool pinned) ||
                !float.TryParse(fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                !float.TryParse(fields[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ||
                !(x >= 0 && x <= 1 && y >= 0 && y <= 1)) throw new InvalidDataException("Invalid window preferences");
            _visible = visible;
            Pinned = pinned;
            _position = new Vector2(x, y);
            _legacyPosition = legacy;
        }
        catch (Exception e) { BlueprintPlusPlugin.Log?.LogWarning("Quick blueprints: using default position: " + e.Message); }
    }

    private static void SavePreferences()
    {
        _saveAt = -1;
        try { File.WriteAllText(Preferences, FormattableString.Invariant($"{_visible}|{Pinned}|{_position.x:R}|{_position.y:R}{(_legacyPosition ? "" : "|top")}")); }
        catch (Exception e) { BlueprintPlusPlugin.Log?.LogWarning("Quick blueprints: could not save window preferences: " + e.Message); }
    }
}
