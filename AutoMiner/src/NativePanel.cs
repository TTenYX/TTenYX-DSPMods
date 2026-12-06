using System;
using System.Collections.Generic;
using AutoMiner.Planning;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AutoMiner;

internal sealed class NativePanel : IDisposable
{
    private readonly IReadOnlyList<EVeinType> types;
    private readonly HashSet<EVeinType> selected;
    private readonly Action<int> start;
    private readonly Action cancel;
    private UIGame game;
    private GameData session;
    private PlanetData shown;
    private int language;
    private Window main, settings;
    private bool running, pinned;

    internal bool TryEscape()
    {
        if (main == null || !main.active || !main.gameObject.activeInHierarchy) return false;
        if (settings != null && settings.active) settings._Close();
        else TryClose();
        return true;
    }

    private void TryClose()
    {
        if (!pinned) Close();
    }

    private void TogglePin()
    {
        pinned = !pinned;
        ApplyPinOrder();
    }

    private void ApplyPinOrder()
    {
        // Same window layer as PlanetFinder; keep our own settings operable when open.
        if (!pinned || main == null || !main.active) return;
        var upper = settings != null && settings.active ? settings.transform : null;
        var layer = main.transform.parent;
        if (upper == null)
        {
            if (main.transform.GetSiblingIndex() != layer.childCount - 1) main.transform.SetAsLastSibling();
        }
        else if (upper.parent == layer && (main.transform.GetSiblingIndex() != layer.childCount - 2 ||
            upper.GetSiblingIndex() != layer.childCount - 1))
        {
            main.transform.SetAsLastSibling();
            upper.SetAsLastSibling();
        }
    }

    internal bool CapturingShortcut => settings != null && settings.active && settings.Recording;

    // Called before any gameplay shortcut can see the same frame's key press.
    internal bool CaptureInput(bool allowed) => CapturingShortcut && settings.PollShortcut(allowed);

    internal NativePanel(IReadOnlyList<EVeinType> types, HashSet<EVeinType> selected, Action<int> start, Action cancel)
    {
        this.types = types;
        this.selected = selected;
        this.start = start;
        this.cancel = cancel;
    }

    internal void Refresh(UIGame ui, PlanetData planet, bool toggle, bool ready, bool busy, bool replace,
        string progress, bool solids, bool oil, bool collectors)
    {
        var data = ui != null && ui.inited ? ui.gameData : null;
        var lc = Localization.CurrentLanguageLCID;
        bool sameSession = ui == game && data == session;
        bool rebuildOpen = sameSession && lc != language && main != null && main.active;
        bool rebuildSettings = rebuildOpen && settings != null && settings.active;
        if (!sameSession || lc != language)
        {
            Dispose();
            if (!sameSession) pinned = false;
            game = ui;
            session = data;
            language = lc;
        }
        if (planet == null || session == null) { Close(); return; }
        running = busy;
        if (toggle && main != null && main.active) { TryClose(); return; }
        var open = toggle || rebuildOpen || pinned;
        if (!open && (main == null || !main.active)) return;
        try
        {
            main ??= Window.Build(game, false, TryClose, ToggleSettings, start, cancel, TogglePin);
            if (shown != planet)
            {
                main.RebuildFilters(types, ToggleOre);
                shown = planet;
            }
            main.UpdateMain(planet.displayName, ready, busy, replace, progress, solids, oil, collectors, selected);
            main.RefreshPin(pinned);
            if (settings != null && settings.active) settings.UpdateSettings(!busy);
            if (open && !main.active)
            {
                main.Open();
                AutoMinerPlugin.Note($"panel opened: planet={planet.id}, ready={ready}, {main.Size}");
            }
            if (rebuildSettings) ToggleSettings();
            ApplyPinOrder();
        }
        catch (Exception ex)
        {
            Dispose();
            pinned = false; // Do not rebuild a broken pinned window every frame.
            AutoMinerPlugin.Warn("Could not draw the AutoMiner window: " + ex);
            AutoMinerPlugin.Notify("采矿面板加载失败，详情见 BepInEx 日志。", "Could not open the mining panel. See the BepInEx log.");
        }
    }

    private void ToggleOre(EVeinType type)
    {
        if (running || main == null || !main.active || UIMessageBox.activeCount != 0) return;
        if (type == EVeinType.None)
        {
            if (selected.Count == types.Count) selected.Clear();
            else selected.UnionWith(types);
        }
        else if (!selected.Remove(type)) selected.Add(type);
    }

    private void ToggleSettings()
    {
        if (main == null || !main.active) return;
        try
        {
            settings ??= Window.Build(game, true, () => settings._Close(), null, null, null);
            if (settings.active) settings._Close();
            else
            {
                settings.UpdateSettings(!running);
                settings.Open();
                AutoMinerPlugin.Note("settings opened: " + settings.Size);
            }
        }
        catch (Exception ex)
        {
            if (settings != null) settings._Destroy();
            settings = null;
            AutoMinerPlugin.Warn("Could not draw AutoMiner settings: " + ex);
            AutoMinerPlugin.Notify("配置面板加载失败，详情见 BepInEx 日志。", "Could not open AutoMiner settings. See the BepInEx log.");
        }
    }

    private void Close()
    {
        if (settings != null) settings._Close();
        if (main != null) main._Close();
    }

    public void Dispose()
    {
        if (main != null) main._Destroy();
        if (settings != null) settings._Destroy();
        main = settings = null;
        shown = null;
    }

    private static string L(string zh, string en) => AutoMinerPlugin.Local(zh, en);

    private sealed class Window : ManualBehaviour
    {
        private const float MainWidth = BatchPanelLayout.StandardWidth, SettingsWidth = BatchPanelLayout.SettingsWidth;
        private const float Left = BatchPanelLayout.Side, Top = BatchPanelLayout.Header;
        private const float IconSize = BatchPanelLayout.IconSize;
        private static readonly Color Ink = new(1f, 1f, 1f, 0.88f);
        private static readonly Color Hint = new(1f, 1f, 1f, 0.65f);
        private static readonly Color ListInk = new(0f, 0f, 0f, 0.56f);
        private static readonly Color RowInk = new(0.2f, 0.2f, 0.2f, 0.1f);
        private UIGame game;
        private Font font;
        private RectTransform root, frame, body, filters, operations;
        private Text planet, mode, selection, status;
        private ShortcutRecorder recorder;
        internal bool Recording => recorder?.Active == true;
        internal bool PollShortcut(bool allowed) => recorder.Poll(allowed);
        protected override void _OnClose() => recorder?.Cancel();
        private UIButton all, cancel, pin;
        private readonly List<(EVeinType Type, UIButton Button, Image Icon)> ore = new();
        private readonly List<(RectTransform Row, UIButton Button)> actions = new();
        private readonly List<Action<bool>> configSync = new();
        private int layoutKey = -1;
        private float width, inner;
        internal string Size => $"root={root.rect.size}, skin={frame.rect.size}, contentWidth={inner:0}";

        internal static Window Build(UIGame game, bool config, Action close, Action gear, Action<int> start, Action stop, Action togglePin = null)
        {
            var source = game.inserterWindow;
            if (source == null || !(source.transform.parent is RectTransform parent))
                throw new InvalidOperationException("Missing inserter window or native window layer.");
            var stage = new GameObject("AutoMiner inactive staging", typeof(RectTransform));
            stage.SetActive(false);
            stage.transform.SetParent(parent, false);
            GameObject clone = null;
            try
            {
                clone = Object.Instantiate(source.gameObject, stage.transform, false);
                clone.SetActive(false);
                clone.transform.SetParent(parent, false);
                clone.name = config ? "AutoMinerSettings" : "AutoMinerWindow";
                Object.DestroyImmediate(clone.GetComponent<UIInserterWindow>());
                // The inserter root has its own Localizer; OnEnable restores the 290-unit
                // vanilla width. Strip it from the owned clone, not just the title label.
                foreach (var localizer in clone.GetComponentsInChildren<Localizer>(true)) Object.DestroyImmediate(localizer);
                for (var i = clone.transform.childCount - 1; i >= 0; --i)
                {
                    var child = clone.transform.GetChild(i);
                    if (child.name != "panel-bg" && child.name != "shadow") Object.DestroyImmediate(child.gameObject);
                }
                var window = clone.AddComponent<Window>();
                window.game = game;
                window.BuildShell(parent, config, close, gear, togglePin);
                if (config) window.BuildSettings();
                else window.BuildMain(start, stop);
                window._Create();
                window._Init(game.gameData);
                return window;
            }
            catch
            {
                if (clone != null) Object.Destroy(clone);
                throw;
            }
            finally { Object.Destroy(stage); }
        }

        private void BuildShell(RectTransform parent, bool config, Action close, Action gear, Action togglePin)
        {
            root = (RectTransform)transform;
            frame = root.Find("panel-bg") as RectTransform ?? throw new InvalidOperationException("Missing native panel-bg.");
            var button = frame.Find("close-btn")?.GetComponentInChildren<Button>(true) ?? frame.GetComponentInChildren<Button>(true);
            if (button == null) throw new InvalidOperationException("Missing native close button.");
            var drag = GetComponent<UIWindowDrag>();
            if (drag == null || drag.dragTrigger == null || drag.screenRect == null ||
                !drag.dragTrigger.transform.IsChildOf(frame))
                throw new InvalidOperationException("The inserter window has no usable native drag zone.");
            drag.dragTrans = drag.refTrans = root;
            // Keep the original stretched panel-bg, drag-trigger and close button,
            // with the same native screenRect, threshold and damping as PlanetFinder.
            width = config ? SettingsWidth : MainWidth;
            inner = width - 2 * Left;
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(width, config ? BatchPanelLayout.SettingsHeight : 270);
            var spare = Mathf.Max(0, (parent.rect.width - width) * 0.5f - 28f);
            root.anchoredPosition = new Vector2(config ? 0f : Mathf.Min(278f, spare), 0f);
            root.gameObject.AddComponent<UIScrollZone>();

            var title = frame.Find("title-text")?.GetComponent<Text>() ?? throw new InvalidOperationException("Missing native title text.");
            font = L("zh", "en") == "zh" ? Resources.Load<Font>("UI/Fonts/FZCDXJW") ?? game.planetDetail?.typeText?.font ?? title.font : title.font;
            if (font == null) throw new InvalidOperationException("Missing native UI font.");
            title.font = font;
            title.text = config ? L("行星批量采矿设置", "AutoMiner Settings") : L("行星批量采矿", "AutoMiner");
            title.raycastTarget = false;
            title.alignment = TextAnchor.MiddleLeft;
            title.resizeTextForBestFit = false;
            title.horizontalOverflow = HorizontalWrapMode.Wrap;
            const float titleLeft = Left + 10f;
            var titleWidth = Mathf.Clamp(Mathf.Ceil(title.preferredWidth) + 4f, 100f,
                BatchPanelLayout.MaxTitleWidth(width, titleLeft, gear != null || togglePin != null));
            Place(title.rectTransform, titleLeft, 19f, titleWidth, 28f);
            float gearLeft = titleLeft + titleWidth + 8f;

            ResetClick(button, close);
            if (button.TryGetComponent<UIButton>(out var wrap)) wrap.eventReceiver = null;

            if (gear != null)
            {
                var templates = UIRoot.instance?.optionWindow?.buildingWarnButtons;
                var sprite = templates is { Length: > 3 } ? templates[3]?.transform.Find("image")?.GetComponent<Image>()?.sprite : null;
                var caption = L("设置", "Settings");
                if (sprite != null)
                {
                    var icon = BaseButton(frame, null, gearLeft, 17f, 32, 32, gear);
                    var image = icon.GetComponent<Image>();
                    image.sprite = sprite;
                    image.preserveAspect = true;
                    var transition = Transition(image, new Color(1f, 1f, 1f, 0.17f), Color.clear);
                    transition.mouseoverColor = new Color(1f, 1f, 1f, 0.67f);
                    transition.pressedColor = new Color(1f, 1f, 1f, 0.5f);
                    icon.transitions = new[] { transition };
                    icon.tips.tipTitle = caption;
                    icon.RefreshTransitionsImmediately();
                }
                else ButtonAt(frame, caption, gearLeft, 20f, 78, 25, gear);
                gearLeft += sprite != null ? 37f : 83f;
            }
            if (togglePin != null)
            {
                const float hit = BatchPanelLayout.PinHitSize, size = BatchPanelLayout.PinArtSize;
                const float inset = (hit - size) / 2f;
                pin = BaseButton(frame, null, gearLeft, 21f, hit, hit, togglePin);
                // Keep an invisible raycast target. Only the vector icon changes color.
                pin.GetComponent<Image>().color = Color.clear;
                var art = Box((RectTransform)pin.transform, "thumbtack", inset, inset, size, size).gameObject.AddComponent<PushpinGraphic>();
                art.raycastTarget = false;
                pin.transitions = new[] { Transition(art, new Color(1, 1, 1, 0.53f), new Color(1f, 0.78f, 0.38f, 1f)) };
                pin.RefreshTransitionsImmediately();
                pin.tips.corner = 3;
                pin.tips.delay = 0.35f;
                pin.tips.tipTitle = L("置顶", "Pin window");
                pin.tips.tipText = L("置顶后须先取消图钉才能关闭主窗。", "Unpin before closing the main window.");
            }
            body = Box(root, "content", Left, Top, inner, 0);
        }

        internal void RefreshPin(bool pinned) => State(pin, true, pinned);

        internal void Open()
        {
            var expected = root.sizeDelta;
            _Open();
            // Real rects after OnEnable, not the precomputed model: guard against
            // the prefab restoring its original size before buttons become usable.
            if ((root.rect.size - expected).sqrMagnitude > 1f || (frame.rect.size - expected).sqrMagnitude > 1f)
                throw new InvalidOperationException($"Native window size changed on open; expected {expected}, {Size}.");
            transform.SetAsLastSibling();
        }

        private void BuildMain(Action<int> start, Action stop)
        {
            planet = Label(body, "", 16, Ink, 0, 0, inner, 24);
            filters = Box(body, "resource-toolbar", 0, BatchPanelLayout.ToolbarTop, inner, 30);
            all = ButtonAt(filters, "ALL", 0, 0, BatchPanelLayout.AllWidth, IconSize, () => Toggle?.Invoke(EVeinType.None));
            selection = Label(body, "", 13, Hint, 0, 0, inner, 19);
            operations = Box(body, "operations-list", 0, 0, inner, 0);
            Paint(operations, ListInk, true);
            var labels = new[] { L("大型采矿机", "Advanced Mining Machine"), L("原油萃取站", "Oil Extractor"), L("轨道采集器", "Orbital Collector") };
            var equipment = new[] { LDB.items.Select(WorldOps.Large), LDB.items.Select(WorldOps.Oil), CollectorWork.Item };
            for (var i = 0; i < equipment.Length; ++i)
            {
                var index = i;
                var row = Box(operations, "operation-" + i, 4, 4, inner - 8, 31);
                Paint(row, RowInk);
                var icon = equipment[i]?.iconSprite;
                if (icon != null) { var image = Paint(Box(row, "building", 6, 3, 25, 25), Color.white); image.sprite = icon; image.preserveAspect = true; }
                Label(row, labels[i], 15, Ink, 38, 0, inner - 210, 31);
                var label = i == 2 ? L("铺满赤道", "Fill equator") : L("批量铺设", "Place batch");
                actions.Add((row, ButtonAt(row, label, inner - 130, 4, 116, 23, () => start(index))));
            }
            mode = Label(body, "", 13, Hint, 0, 0, inner, 22);
            status = Label(body, "", 13, Ink, 0, 0, inner - 120, 42, TextAnchor.UpperLeft);
            cancel = ButtonAt(body, L("停止批量", "Stop batch"), inner - 110, 0, 110, 24, stop);
        }

        private Action<EVeinType> Toggle;

        internal void RebuildFilters(IReadOnlyList<EVeinType> types, Action<EVeinType> toggle)
        {
            Toggle = toggle;
            foreach (var tile in ore) { tile.Button.gameObject.SetActive(false); Object.Destroy(tile.Button.gameObject); }
            ore.Clear();
            var grid = new BatchPanelLayout(width, types.Count, 0);
            foreach (var type in types)
            {
                var index = ore.Count;
                var proto = LDB.veins.Select((int)type);
                var item = proto != null ? LDB.items.Select(proto.MiningItem) : null;
                var name = PanelText.Mineral(type, PanelText.UsesChinese(Localization.CurrentLanguageLCID));
                var sprite = proto?.iconSprite ?? item?.iconSprite;
                var x = grid.IconX(index);
                var y = grid.IconY(index);
                Image image = null;
                var tile = sprite != null
                    ? Icon(filters, sprite, name, x, y, () => toggle(type), out image)
                    : ButtonAt(filters, name.Substring(0, Math.Min(2, name.Length)), x, y, IconSize, IconSize, () => toggle(type));
                tile.tips.tipTitle = name;
                ore.Add((type, tile, image));
            }
            layoutKey = -1;
        }

        internal void UpdateMain(string planetName, bool ready, bool busy, bool replace, string progress,
            bool solids, bool oil, bool collectors, HashSet<EVeinType> selected)
        {
            var available = (solids ? 1 : 0) | (oil ? 2 : 0) | (collectors ? 4 : 0);
            if (layoutKey != available)
            {
                layoutKey = available;
                var count = 0;
                for (var i = 0; i < actions.Count; ++i)
                {
                    var visible = (available & (1 << i)) != 0;
                    actions[i].Row.gameObject.SetActive(visible);
                    if (visible) Move(actions[i].Row, 4 + count++ * BatchPanelLayout.RowPitch);
                }
                var layout = new BatchPanelLayout(width, ore.Count, count);
                filters.gameObject.SetActive(layout.FilterHeight > 0);
                selection.gameObject.SetActive(layout.FilterHeight > 0);
                Move(selection, BatchPanelLayout.ToolbarTop + layout.FilterHeight - 20);
                operations.gameObject.SetActive(count > 0);
                Move(operations, layout.ListTop);
                operations.sizeDelta = new Vector2(layout.InnerWidth, layout.ListHeight);
                Move(mode, layout.SummaryTop);
                Move(status, layout.SummaryTop + 26);
                Move(cancel, layout.SummaryTop + 26);
                root.sizeDelta = new Vector2(width, layout.WindowHeight);
            }
            TextIs(planet, planetName ?? "");
            TextIs(mode, collectors ? L("沿本星球赤道补铺", "Fill gaps along the planet's equator") : replace
                ? L("重铺 · 须确认拆除符合条件的旧设备", "Replace · eligible equipment may be dismantled after confirmation")
                : L("补铺 · 保留已有设备", "Fill gaps · keep existing equipment"));
            TextIs(status, !string.IsNullOrEmpty(progress) ? progress : !ready
                ? (collectors ? L("请在气巨的行星视图铺设轨道采集器。", "Open the gas giant's globe view to place collectors.") :
                    L("当前暂不可批量铺设。", "Batch placement is unavailable right now.")) : available == 0
                ? L("本星球没有可批量铺设的资源。", "No resources available for this planet.")
                : L("就绪", "Ready"));
            TextIs(selection, L($"矿物种类已选择　{selected.Count}/{ore.Count}", $"Mineral types selected: {selected.Count}/{ore.Count}"));
            State(all, !busy && ore.Count > 0, ore.Count > 0 && selected.Count == ore.Count);
            bool solidSelected = false, oilSelected = false;
            foreach (var tile in ore)
            {
                var on = selected.Contains(tile.Type);
                if (on && tile.Type == EVeinType.Oil) oilSelected = true;
                else if (on) solidSelected = true;
                State(tile.Button, !busy, on);
                if (tile.Icon != null) InkIcon(tile.Icon, on);
            }
            State(actions[0].Button, ready && !busy && solidSelected);
            State(actions[1].Button, ready && !busy && oilSelected);
            State(actions[2].Button, ready && !busy && collectors);
            cancel.gameObject.SetActive(busy);
        }

        private void BuildSettings()
        {
            const float column = BatchPanelLayout.SettingsColumnWidth, gap = BatchPanelLayout.SettingsColumnGap;
            const float end = BatchPanelLayout.SettingsHeight - Top - BatchPanelLayout.SettingsBottomPadding;
            var options = Box(body, "placement-settings", column + gap, 0, column, end);
            var keys = Box(body, "shortcut-settings", 0, 0, column, end);
            Paint(Box(body, "column-divider", column + gap / 2f, 3, 1, end - 3), new Color(1, 1, 1, 0.13f));
            Label(keys, L("快捷键", "Shortcuts"), 17, Ink, 0, 0, column, 24);
            Label(options, L("铺设设置", "Placement settings"), 17, Ink, 0, 0, column, 24);
            var focus = Box(keys, "shortcut-focus", 0, 0, 0, 0).gameObject.AddComponent<InputField>();
            // The game uses EventSystem's selected InputField to gate its shortcuts.
            // This inert focus marker collects no text and never changes game settings.
            focus.enabled = false;
            recorder = new ShortcutRecorder(focus.gameObject, AutoMinerPlugin.PanelKeyEntry,
                AutoMinerPlugin.PlaceKeyEntry, AutoMinerPlugin.RotateKeyEntry);

            const float first = BatchPanelLayout.ShortcutTop, pitch = BatchPanelLayout.ShortcutRowPitch;
            AddKey(L("打开或关闭面板", "Toggle panel"), AutoMinerPlugin.PanelKeyEntry, ShortcutInput.PanelDefault, first);
            AddKey(L("自动铺设", "Automatic placement"), AutoMinerPlugin.PlaceKeyEntry, ShortcutInput.PlaceDefault, first + pitch);
            AddKey(L("旋转萃取站", "Rotate extractor"), AutoMinerPlugin.RotateKeyEntry, ShortcutInput.RotateDefault, first + 2 * pitch);
            var instructions = Label(keys, "", 13, Hint, 0, BatchPanelLayout.ShortcutHintTop, column,
                BatchPanelLayout.ShortcutHintHeight, TextAnchor.UpperLeft);
            configSync.Add(_ => TextIs(instructions, recorder.Message ?? L("点击「改键」后按新组合，Esc 取消。", "Click Rebind, then press a new shortcut. Esc cancels.")));

            AddCheck(L("自动铺地基", "Automatic foundation"), AutoMinerPlugin.FoundationEnabledEntry, 33);
            AddCheck(L("单点允许范围外铺设", "Allow distant single-site placement"), AutoMinerPlugin.AllowOutsideRangeEntry, 61);
            AddCheck(L("单点允许拆旧", "Allow single-site replacement"), AutoMinerPlugin.ReplaceExistingEntry, 89);
            AddCheck(L("批量允许拆旧", "Allow batch replacement"), AutoMinerPlugin.PlanetReplaceEntry, 117);
            AddCheck(L("诊断日志", "Diagnostic logging"), AutoMinerPlugin.SearchLogEntry, 145);
            AddSlider(L("小矿机最低矿脉数", "Minimum veins per small miner"), AutoMinerPlugin.SmallMinimumEntry,
                PlacementRules.MinSmallMinimum, PlacementRules.MaxSmallMinimum, 176, false);
            AddSlider(L("自动地基样式", "Automatic foundation style"), AutoMinerPlugin.FoundationTypeEntry, 1, 7, 231, true);
            root.sizeDelta = new Vector2(width, BatchPanelLayout.SettingsHeight);

            void AddKey(string name, ConfigEntry<KeyboardShortcut> setting, KeyboardShortcut baseline, float top)
            {
                Label(keys, name, 15, Ink, 0, top, column, 23);
                // Like PlanetFinder, keep the installed chord as text above a separate recording control.
                // The prompt changes during capture, not the button fill or the chord text.
                const float indent = 12f;
                var keyText = Label(keys, "", 14, Hint, indent, top + 23, column - indent, 20);
                var bind = ShortcutButton(L("改键", "Rebind"), indent, top + 47, 112, () => recorder.Begin(setting), out var bindLabel);
                var reset = ShortcutButton(L("设为默认", "Reset"), 132, top + 47, 78, () => recorder.Set(setting, baseline), out _);
                var clear = setting == AutoMinerPlugin.PanelKeyEntry ? null :
                    ShortcutButton(L("禁用", "Off"), 218, top + 47, column - 218, () => recorder.Set(setting, KeyboardShortcut.Empty), out _);
                configSync.Add(editable =>
                {
                    TextIs(keyText, AutoMinerPlugin.FormatKey(setting.Value));
                    TextIs(bindLabel, recorder.IsRecording(setting) ? recorder.Display : L("改键", "Rebind"));
                    State(bind, editable);
                    State(reset, editable);
                    State(clear, editable);
                });
            }

            UIButton ShortcutButton(string caption, float x, float y, float w, Action action, out Text text)
            {
                // Do not inherit a Dyson editor button's state or use a highlighted background.
                var control = BaseButton(keys, null, x, y, w, 26, action);
                text = Label((RectTransform)control.transform, caption, 14, Ink, 3, 0, w - 6, 26, TextAnchor.MiddleCenter);
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 10;
                text.resizeTextMaxSize = 14;
                var face = Transition(control.GetComponent<Image>(), new Color(0.36f, 0.46f, 0.51f, 0.74f), Color.clear);
                face.mouseoverColor = face.normalColor;
                face.pressedColor = face.normalColor;
                control.transitions = new[] { face };
                control.RefreshTransitionsImmediately();
                return control;
            }

            void AddCheck(string name, ConfigEntry<bool> setting, float top)
            {
                // Like PF, use the native build-menu check art, not an On/Off text button.
                var sample = game.buildMenu?.uxFacilityCheck;
                if (sample == null) throw new InvalidOperationException("Missing native checkbox prefab.");
                var check = BaseButton(options, sample, 0, top, 22, 22, () => setting.Value = !setting.Value);
                var checkedImage = check.transform.Find("checked")?.GetComponent<Image>();
                if (checkedImage == null) throw new InvalidOperationException("Missing native checkbox mark.");
                foreach (var localizer in check.GetComponentsInChildren<Localizer>(true)) Object.DestroyImmediate(localizer);
                check.transform.Find("text")?.gameObject.SetActive(false);
                check.transitions = new[] { Transition(check.GetComponent<Image>(), new Color(1, 1, 1, 0.64f), Color.clear) };
                checkedImage.gameObject.SetActive(true);
                Place(checkedImage.rectTransform, 0, 0, 22, 22);
                checkedImage.raycastTarget = false;
                Label(options, name, 14, Ink, 29, top - 1, column - 29, 24);
                configSync.Add(editable => { checkedImage.enabled = setting.Value; State(check, editable); });
            }

            void AddSlider(string name, ConfigEntry<int> setting, int min, int max, float top, bool foundation)
            {
                Label(options, name, 14, Ink, 0, top, column, 18);
                var sample = UIRoot.instance?.optionWindow?.audioVolumeComp;
                if (sample == null) throw new InvalidOperationException("Missing native slider prefab.");
                var slider = Object.Instantiate(sample, options, false);
                slider.onValueChanged = new Slider.SliderEvent();
                slider.navigation = new Navigation { mode = Navigation.Mode.None };
                slider.wholeNumbers = true;
                slider.minValue = min;
                slider.maxValue = max;
                Place((RectTransform)slider.transform, 0, top + 23, BatchPanelLayout.SettingsSliderWidth, 20);
                foreach (var localizer in slider.GetComponentsInChildren<Localizer>(true)) Object.DestroyImmediate(localizer);
                var bg = slider.transform.Find("Background")?.GetComponent<Image>();
                if (bg != null) bg.color = new Color(0.5f, 0.5f, 0.5f, 0.5f);
                var fill = slider.fillRect?.GetComponent<Image>();
                if (fill != null) fill.color = new Color(1, 1, 1, 0.28f);
                var valueLabel = slider.handleRect?.Find("Text")?.GetComponent<Text>();
                if (valueLabel == null && slider.handleRect != null)
                    valueLabel = Label(slider.handleRect, "", 13, Ink, 0, 0, 22, 20, TextAnchor.MiddleCenter);
                var explanation = foundation ? Label(options, "", 12, Hint, 0, top + 44, column, 22) : null;
                slider.SetValueWithoutNotify(setting.Value);
                slider.onValueChanged.AddListener(value => setting.Value = Mathf.RoundToInt(value));
                slider.gameObject.SetActive(true);
                configSync.Add(editable =>
                {
                    slider.interactable = editable;
                    slider.SetValueWithoutNotify(setting.Value);
                    if (valueLabel != null) TextIs(valueLabel, setting.Value.ToString());
                    if (explanation != null) TextIs(explanation, setting.Value == 7
                        ? L("7：无贴花，只平整地面", "7: no decal; still levels terrain")
                        : L("1–6：使用对应的原版地基贴花", "1–6: use the matching vanilla decal"));
                });
            }
        }

        internal void UpdateSettings(bool editable)
        {
            foreach (var sync in configSync) sync(editable);
        }

        private Text Label(RectTransform parent, string text, int size, Color color, float x, float y, float w, float h,
            TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            var label = Box(parent, "text", x, y, w, h).gameObject.AddComponent<Text>();
            label.font = font;
            label.text = text;
            label.fontSize = size;
            label.alignment = alignment;
            label.color = color;
            label.supportRichText = false;
            label.raycastTarget = false;
            return label;
        }

        private UIButton ButtonAt(RectTransform parent, string caption, float x, float y, float w, float h, Action action)
        {
            var buttons = game.dysonEditor?.controlPanel?.hierarchy?.swarmPanel?.orbitButtons;
            var sample = buttons is { Length: > 0 } ? buttons[0] : null;
            var button = BaseButton(parent, sample, x, y, w, h, action);
            button.transform.Find("frame")?.gameObject.SetActive(false);
            var label = button.transform.Find("Text")?.GetComponent<Text>();
            if (label == null) label = Label((RectTransform)button.transform, "", 14, Ink, 0, 0, w, h, TextAnchor.MiddleCenter);
            foreach (var localizer in label.GetComponents<Localizer>()) Object.DestroyImmediate(localizer);
            Place(label.rectTransform, 2, 0, w - 4, h);
            label.font = font;
            label.fontSize = 14;
            label.text = caption;
            label.raycastTarget = false;
            label.resizeTextForBestFit = false;
            label.alignment = TextAnchor.MiddleCenter;
            var background = button.GetComponent<Image>();
            Configure(button, background, label);
            return button;
        }

        private static UIButton Icon(RectTransform parent, Sprite sprite, string tip, float x, float y, Action action, out Image image)
        {
            var entries = UIRoot.instance?.optionWindow?.buildingWarnButtons;
            var button = BaseButton(parent, entries is { Length: > 0 } ? entries[0] : null, x, y, IconSize, IconSize, action);
            var root = (RectTransform)button.transform;
            image = root.Find("image")?.GetComponent<Image>();
            if (image == null) image = Paint(Box(root, "image", 1, 1, 26, 26), Color.white);
            for (var i = 0; i < root.childCount; ++i)
            {
                var child = root.GetChild(i);
                if (child != image.transform) child.gameObject.SetActive(false);
            }
            Place(image.rectTransform, 1, 1, 26, 26);
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
            Configure(button, button.GetComponent<Image>(), null);
            button.tips.tipTitle = tip;
            button.tips.delay = 0.35f;
            return button;
        }

        private static UIButton BaseButton(RectTransform parent, UIButton sample, float x, float y, float w, float h, Action action)
        {
            var button = sample != null ? Object.Instantiate(sample, parent, false) : Box(parent, "button", x, y, w, h).gameObject.AddComponent<UIButton>();
            var rect = (RectTransform)button.transform;
            Place(rect, x, y, w, h);
            var target = rect.GetComponent<Image>() ?? Paint(rect, ListInk, true);
            target.raycastTarget = true;
            var click = rect.GetComponent<Button>() ?? rect.gameObject.AddComponent<Button>();
            click.targetGraphic = target;
            click.transition = Selectable.Transition.None;
            click.navigation = new Navigation { mode = Navigation.Mode.None };
            click.interactable = true;
            button.button = click;
            button.eventReceiver = null;
            button.tips.tipTitle = button.tips.tipText = "";
            button.gameObject.SetActive(true);
            ResetClick(click, action);
            return button;
        }

        private static void Configure(UIButton button, Image background, Text text)
        {
            button.transitions = text == null
                ? new[] { Transition(background, new Color(0.1f, 0.1f, 0.1f, 0.68f), new Color(1f, 0.68f, 0.39f, 0.55f)) }
                : new[] { Transition(background, new Color(0.1f, 0.1f, 0.1f, 0.68f), new Color(0.9906f, 0.5897f, 0.3691f, 0.4f)),
                    Transition(text, new Color(1f, 1f, 1f, 0.6f), new Color(0.2f, 0.1f, 0.1f, 0.9f)) };
            button.RefreshTransitionsImmediately();
        }

        private static UIButton.Transition Transition(Graphic target, Color ordinary, Color highlighted) => new()
        {
            target = target, normalColor = ordinary, mouseoverColor = Color.Lerp(ordinary, Color.white, 0.18f),
            pressedColor = Color.Lerp(ordinary, Color.white, 0.28f), disabledColor = new Color(ordinary.r, ordinary.g, ordinary.b, ordinary.a * 0.46f),
            // Zero damp makes native pointer events overwrite the highlighted color
            // directly and the interpolator cannot recover. Use its state-aware path.
            damp = 0.45f, highlightColorOverride = highlighted, mouseoverSize = 1f, pressedSize = 1f, highlightSizeMultiplier = 1f
        };

        private static void InkIcon(Image image, bool selected)
        {
            var color = new Color(1f, 1f, 1f, selected ? 1f : 0.38f);
            if (image.color != color) image.color = color;
        }

        private static void ResetClick(Button button, Action action)
        {
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(() => { if (Application.isFocused && UIMessageBox.activeCount == 0) action(); });
        }

        private static void State(UIButton control, bool enable, bool highlight = false)
        {
            if (control == null || control.button == null) return; // Optional controls (e.g. panel shortcut has no Off button).
            if (control.button.interactable == enable && control.highlighted == highlight) return;
            control.button.interactable = enable;
            control.highlighted = highlight;
            control.RefreshTransitionsImmediately();
        }

        private static void TextIs(Text target, string value) { if (target.text != value) target.text = value; }

        private static void Move(Component c, float y)
        {
            var r = (RectTransform)c.transform;
            r.anchoredPosition = new Vector2(r.anchoredPosition.x, -y);
        }

        private static RectTransform Box(RectTransform parent, string name, float x, float y, float w, float h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer }.transform;
            rect.SetParent(parent, false);
            Place(rect, x, y, w, h);
            return rect;
        }

        private static void Place(RectTransform rect, float x, float y, float w, float h)
        {
            rect.localScale = Vector3.one;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
        }

        private static Image Paint(RectTransform rect, Color color, bool raycast = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }
    }
}
