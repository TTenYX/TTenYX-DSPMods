using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BlueprintPlus.BatchSettings;
using BlueprintPlus.Config;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BlueprintPlus.UI;

/// <summary>Draft editor for a captured selection. The only output is an explicit preview request.</summary>
internal sealed class BatchSettingsWindow : IDisposable
{
    private const float Width = 960, Height = 620, Side = 32, TableWidth = BatchModelLayout.Width, Right = Width - Side - TableWidth;
    private const float RowHeight = 39;
    private const float NameX = 42, CurrentX = 247, ValueX = 409, ValueWidth = 240;
    private const int SandboxPage = 6;
    private static readonly Color Ink = new Color32(230, 237, 243, 255), Muted = new Color32(183, 198, 210, 255),
        Quiet = new Color32(148, 170, 189, 255), Accent = new Color32(167, 217, 243, 255),
        Warning = new Color32(255, 201, 135, 255), Green = new Color32(175, 224, 181, 255),
        Edge = new Color32(82, 105, 124, 255), Header = new Color32(51, 62, 74, 255),
        Inset = new Color32(33, 43, 53, 255), Stripe = new Color32(39, 51, 62, 255), Active = new Color32(53, 78, 97, 255);

    private readonly IReadOnlyList<BatchTarget> _targets;
    private readonly Action<IReadOnlyList<BatchDraft>> _preview;
    private readonly Action _close;
    private readonly Dictionary<(int item, string field), Edit> _edits = new();
    private readonly Dictionary<(int page, int item), (string zh, string en)> _groups = new();
    private readonly Dictionary<int, int> _modelsByPage = new();
    private readonly Dictionary<(int item, string field), FieldRow> _available = new();
    private readonly HashSet<string> _logged = new();
    private readonly int[] _states = new int[3];
    private Shell _window;
    private UIGame _game;
    private RectTransform _root, _body, _choices;
    private Text _title, _footer, _statusLine;
    private Button _previewButton;
    private Font _font, _nativeFont;
    private Image _buttonSkin, _fieldSkin, _scrollSkin;
    private Sprite _checkSprite;
    private PickerLease _picker;
    private Vector2 _canvasSize;
    private string _status;
    private bool _disposed, _sandbox, _safeReplacement;
    private int _language, _page, _total, _pickerDismissFrame = -1;
    private List<ModelPage>[] _pages;

    internal BatchSettingsWindow(IReadOnlyList<BatchTarget> targets, Action<IReadOnlyList<BatchDraft>> preview, Action close)
    {
        _targets = targets ?? throw new ArgumentNullException(nameof(targets));
        _preview = preview ?? throw new ArgumentNullException(nameof(preview));
        _close = close ?? throw new ArgumentNullException(nameof(close));
    }

    internal bool IsOpen => !_disposed && _window != null && _window.active && _window.gameObject.activeInHierarchy;

    internal void Show()
    {
        if (_disposed || IsOpen) return;
        try
        {
            if (_window == null) BuildShell();
            Refresh();
            _root.SetAsLastSibling();
            _window._Open();
            FitToCanvas();
            BlueprintPlusPlugin.Log?.LogDebug($"Batch settings opened: selected={_total}");
        }
        catch { Dispose(); throw; }
    }

    internal void Refresh()
    {
        if (_disposed || _root == null) return;
        DismissChoices();
        ReleasePicker(close: true);
        _language = Localization.CurrentLanguageLCID;
        _sandbox = GameMain.sandboxToolsEnabled;
        _safeReplacement = ModConfig.BatchSafeStationReplacement?.Value != false;
        _font = Loc.Chinese ? Resources.Load<Font>("UI/Fonts/FZCDXJW") ?? _nativeFont : _nativeFont;
        _title.font = _font;
        _title.text = Loc.L("蓝图选区批量设置", "Blueprint Selection Settings");
        BuildIndex();
        if ((_page == SandboxPage && !_sandbox) || _pages[_page].Count == 0)
        {
            int first = Array.FindIndex(_pages, p => p.Count != 0);
            if (first >= 0) _page = first;
            else if (_page == SandboxPage && !_sandbox) _page = 0;
        }
        Draw();
    }

    internal void SetStatus(string summary)
    {
        _status = summary;
        UpdateFooter();
    }

    internal bool TryDismissPopup()
    {
        if (DismissChoices() || ReleasePicker(close: true)) return true;
        return _pickerDismissFrame == Time.frameCount;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleasePicker(close: true);
        if (_root == null) return;
        DeselectUnder(_root);
        if (_window != null && _window.created) _window._Destroy();
        else { _root.gameObject.SetActive(false); Object.Destroy(_root.gameObject); }
        _root = _body = _choices = null;
        _window = null;
    }

    private void RequestClose()
    {
        if (_disposed) return;
        Dispose();
        _close();
    }

    private sealed class Shell : ManualBehaviour
    {
        internal BatchSettingsWindow Owner;
        private void Update() => Owner?.Maintain();
    }

    private void Maintain()
    {
        if (!IsOpen) return;
        try
        {
            if (_picker != null)
            {
                if (!_picker.Window || !_picker.Window.active || !_picker.Owns()) ReleasePicker(close: false);
                else if (((RectTransform)_root.parent).rect.size != _canvasSize) FitPicker(_picker);
            }
            FitToCanvas();
            if (Localization.CurrentLanguageLCID != _language || GameMain.sandboxToolsEnabled != _sandbox ||
                (ModConfig.BatchSafeStationReplacement?.Value != false) != _safeReplacement) Refresh();
        }
        catch (Exception ex) { LogOnce("refresh", ex); RequestClose(); }
    }

    // Both tools use the same native frame. Keep construction inactive until all
    // gameplay behaviours and serialized event bindings have been removed.
    internal static RectTransform CloneFrame(UIGame game, string name, UnityEngine.Events.UnityAction onClose, out Font font)
    {
        var source = game?.inserterWindow;
        if (source == null || !(source.transform.parent is RectTransform layer))
            throw new InvalidOperationException("Missing native inserter window or window layer.");

        // The clone cannot execute native OnEnable or persistent inputs during construction.
        var staging = new GameObject("BlueprintPlus inactive window staging", typeof(RectTransform));
        staging.SetActive(false);
        staging.transform.SetParent(layer, false);
        try
        {
            var go = Object.Instantiate(source.gameObject, staging.transform, false);
            go.SetActive(false);
            go.name = name;
            var root = (RectTransform)go.transform;
            var frame = root.Find("panel-bg") as RectTransform;
            var shadow = root.Find("shadow");
            var drag = go.GetComponent<UIWindowDrag>();
            var close = frame?.Find("btn-box/close-wnd-btn")?.GetComponent<Button>();
            var title = frame?.Find("title-text")?.GetComponent<Text>();
            if (!frame || !close || !title || !drag || !drag.dragTrigger || !drag.screenRect ||
                !drag.dragTrigger.transform.IsChildOf(frame))
                throw new InvalidOperationException("Invalid native inserter window skin (panel, title, close or drag zone).");

            for (int i = root.childCount - 1; i >= 0; --i)
            {
                var child = root.GetChild(i);
                if (child != frame && child != shadow) Object.DestroyImmediate(child.gameObject);
            }
            // Keep only graphics, the native drag zone, and the native close control.
            var wrapper = close.GetComponent<UIButton>();
            foreach (var component in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (!component || component is Graphic || component is BaseMeshEffect || component == drag ||
                    component == drag.dragTrigger || component == close || component == wrapper) continue;
                Object.DestroyImmediate(component);
            }
            drag.dragTrigger.triggers.Clear();
            drag.dragTrans = drag.refTrans = root;
            close.onClick = new Button.ButtonClickedEvent(); // Also removes persistent listeners.
            close.onClick.AddListener(onClose);
            close.interactable = true;
            close.navigation = NoNavigation;
            if (wrapper != null)
            {
                wrapper.eventReceiver = null;
                wrapper.input = null;
                wrapper.data = 0;
                wrapper.tips = default;
                wrapper.highlighted = false;
                wrapper.transitions ??= Array.Empty<UIButton.Transition>();
            }
            frame.Find("deco")?.gameObject.SetActive(false);
            var frameImage = frame.GetComponent<Image>();
            if (frameImage != null) frameImage.raycastTarget = true;
            root.localRotation = Quaternion.identity;
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
            root.anchoredPosition = Vector2.zero;
            go.AddComponent<UIScrollZone>();

            font = title.font ?? throw new InvalidOperationException("Missing native window font.");
            title.gameObject.SetActive(false); // The original glow overexposes replacement text.
            root.SetParent(layer, false);
            return root;
        }
        finally { Object.Destroy(staging); }
    }

    private void BuildShell()
    {
        _game = UIRoot.instance?.uiGame;
        _root = CloneFrame(_game, "BlueprintPlus.BatchSettingsWindow", RequestClose, out _nativeFont);
        _root.sizeDelta = new Vector2(Width, Height);
        _font = _nativeFont;
        _title = Label(_root.Find("panel-bg"), "batch-window-title", "", Side, 33, 738, 26, 19, Ink, bold: true);
        var options = UIRoot.instance.optionWindow?.revertButtons;
        var template = options != null && options.Length > 0 ? options[0] : null;
        _buttonSkin = template?.button?.targetGraphic as Image ?? template?.GetComponent<Image>();
        _fieldSkin = _game.monitorWindow?.cargoFlowInputField?.targetGraphic as Image ?? _buttonSkin;
        _scrollSkin = _game.blueprintCopyInspector?.inspectorScroll?.verticalScrollbar?.targetGraphic as Image ?? _buttonSkin;
        _checkSprite = _game.buildMenu?.uxFacilityCheckSign?.sprite;
        _window = _root.gameObject.AddComponent<Shell>();
        _window.Owner = this;
        _window._Create();
        _window._Init(_game.gameData);
        if (!_window.inited) throw new InvalidOperationException("Could not initialize the batch settings window.");
        FitToCanvas();
    }

    private void FitToCanvas()
    {
        if (!(_root.parent is RectTransform parent)) return;
        var canvas = parent.rect.size;
        if (canvas == _canvasSize || canvas.x <= 24 || canvas.y <= 24) return;
        _canvasSize = canvas;
        float scale = Mathf.Min(1, Mathf.Min((canvas.x - 24) / Width, (canvas.y - 24) / _root.sizeDelta.y));
        _root.localScale = Vector3.one * scale;
        var max = (canvas - _root.sizeDelta * scale) * 0.5f;
        var pos = _root.anchoredPosition;
        _root.anchoredPosition = new Vector2(Mathf.Clamp(pos.x, -max.x, max.x), Mathf.Clamp(pos.y, -max.y, max.y));
    }

    private sealed class Model
    {
        internal readonly int Id;
        internal readonly List<BatchTarget> Targets = new();
        internal readonly int[] States = new int[3];
        internal Model(int id) => Id = id;
    }

    private sealed class ModelPage
    {
        internal readonly Model Model;
        internal readonly List<FieldRow> Rows = new();
        internal ModelPage(Model model) => Model = model;
    }

    private sealed class FieldRow
    {
        internal readonly BatchField Field;
        internal readonly Model Model;
        internal readonly BatchTarget Sample;
        internal (int, string) Key => (Model.Id, Field.Key);
        internal (string zh, string en) Group => (Field.GroupZh ?? "", Field.GroupEn ?? "");
        internal FieldRow(BatchField field, Model model, BatchTarget sample) => (Field, Model, Sample) = (field, model, sample);
    }

    private sealed class Edit
    {
        internal bool Checked;
        internal object Value;
        internal string Raw;
    }

    private void BuildIndex()
    {
        _available.Clear();
        _total = 0;
        Array.Clear(_states, 0, _states.Length);
        var models = new SortedDictionary<int, Model>();
        foreach (var target in _targets)
        {
            if (target == null || !target.IsLive) continue;
            if (!models.TryGetValue(target.ItemId, out Model model)) models.Add(target.ItemId, model = new Model(target.ItemId));
            model.Targets.Add(target);
            ++_total;
            int state = (int)target.State;
            ++_states[state];
            ++model.States[state];
        }
        _pages = Enumerable.Range(0, SandboxPage + 1).Select(_ => new List<ModelPage>()).ToArray();
        var ordered = BatchFields.All.OrderBy(f => f.Order).ThenBy(f => f.Key, StringComparer.Ordinal).ToArray();
        foreach (Model model in models.Values)
        {
            var perPage = new ModelPage[SandboxPage + 1];
            foreach (BatchField field in ordered)
            {
                if (field.Sandbox && !_sandbox) continue;
                var sample = model.Targets.FirstOrDefault(t => Read(field, t) != null);
                if (sample == null) continue;
                int page = field.Sandbox ? SandboxPage : (int)field.Category;
                var row = new FieldRow(field, model, sample);
                (perPage[page] ??= new ModelPage(model)).Rows.Add(row);
                _available.Add(row.Key, row);
            }
            for (int page = 0; page < perPage.Length; ++page)
                if (perPage[page] != null) _pages[page].Add(perPage[page]);
        }
    }

    private object Read(BatchField field, BatchTarget target)
    {
        try { return field.Read(target); }
        catch (Exception ex) { LogOnce("read " + field.Key, ex); return null; }
    }

    private void Draw()
    {
        if (_body != null)
        {
            DeselectUnder(_body);
            _body.gameObject.SetActive(false);
            Object.Destroy(_body.gameObject);
        }
        _body = Box(_root, "batch-content", 0, 0, Width, Height);
        _body.gameObject.SetActive(false);
        Label(_body, "selection-total", F("现场已选 {0}", "Selected {0}", N(_total)), Side, 62, 152, 30, 18, Ink, bold: true);
        Tag(_body, 192, 65, 104, F("建筑 {0}", "Built {0}", N(_states[(int)BatchState.Built])), Ink);
        Tag(_body, 302, 65, 104, F("绿模 {0}", "Green {0}", N(_states[(int)BatchState.Green])), Green);
        Tag(_body, 412, 65, 104, F("白模 {0}", "White {0}", N(_states[(int)BatchState.White])), Accent);
        Label(_body, "scope", Loc.L("蓝图复制模式 · 仅设置现场建筑", "Blueprint copy · Selected sites only"),
            524, 64, Width - Side - 524, 26, 14, Muted, TextAnchor.MiddleRight);
        Fill(_body, "upper-divider", Side, 104, Width - 2 * Side, 1, Edge);

        DrawCategories();
        var layout = new BatchModelLayout();
        DrawPage(layout);
        float extra = layout.ExtraHeight;
        _body.sizeDelta = new Vector2(Width, Height + extra);
        if (_root.sizeDelta != _body.sizeDelta)
        {
            _root.sizeDelta = _body.sizeDelta;
            _canvasSize = Vector2.zero;
            FitToCanvas();
        }
        Fill(_body, "column-divider", 224, 116, 1, 412 + extra, Edge);
        Fill(_body, "footer-divider", Side, 538 + extra, Width - 2 * Side, 1, Edge);

        _statusLine = Label(_body, "status", "", Right, 480 + extra, TableWidth, 48, 14, Accent);
        _footer = Label(_body, "checked-count", "", Side, 547 + extra, 640, 24, 16, Accent, bold: true);
        Label(_body, "footer-hint", Loc.L("只改勾选项；预览与取消不写入。", "Only checked settings change. Preview and Cancel never apply them."),
            Side, 572 + extra, 640, 22, 13, Muted);
        ButtonAt(_body, "cancel", Loc.L("取消", "Cancel"), 687, 554 + extra, 93, 34, Stripe, RequestClose);
        _previewButton = ButtonAt(_body, "preview-apply", Loc.L("预览应用", "Preview changes"), 792, 554 + extra, 136, 34, Active, SendPreview);
        UpdateFooter();
        _body.gameObject.SetActive(true);
    }

    private void DrawCategories()
    {
        const float width = 178;
        Label(_body, "categories-title", Loc.L("设施分类", "Facility categories"), Side, 111, width, 28, 16, Accent, bold: true);
        for (int page = 0; page < _pages.Length; ++page)
        {
            if (page == SandboxPage && !_sandbox) break;
            int index = page;
            float y = page == SandboxPage ? 440 : 148 + page * 44;
            int count = _pages[page].Sum(m => m.Model.Targets.Count);
            var button = ButtonAt(_body, "category-" + (page == SandboxPage ? "Sandbox" : ((BatchCategory)page).ToString()),
                null, Side, y, width, 39, page == _page ? Active : Inset,
                () => { if (CanEdit && _page != index) { _page = index; Draw(); } });
            if (page == _page) Fill(button.transform, "selected", 0, 0, 3, 39, Accent);
            var (name, symbol) = CategoryCaption(page);
            Fill(button.transform, "category-badge", 9, 8, 23, 23, page == _page ? Edge : Stripe);
            Label(button.transform, "category-symbol", symbol, 9, 8, 23, 23, 12, Accent, TextAnchor.MiddleCenter);
            Label(button.transform, "category-name", name, 40, 1, 86, 37, 14, page == _page ? Ink : Muted, bold: page == _page);
            Label(button.transform, "category-count", count > 0 ? N(count) : "—", 128, 1, 42, 37, 13,
                page == _page ? Accent : Quiet, TextAnchor.MiddleRight);
            Tip(button.gameObject, name, null);
        }
        if (!_sandbox) return;
        Fill(_body, "sandbox-divider", Side, 424, width, 1, Edge);
        Label(_body, "sandbox-hint", Loc.L("仅在原版沙盒工具开启时可用", "Available only with native Sandbox Tools"),
            Side, 482, width, 34, 12, Quiet);
    }

    private void DrawPage(BatchModelLayout layout)
    {
        var models = _pages[_page];
        if (models.Count == 0)
        {
            Label(_body, "empty-page", Loc.L("当前选区没有此类可设置的建筑。", "No selected facilities in this category have editable settings."),
                Right, 161, TableWidth, 66, 16, Muted);
            return;
        }
        if (!_modelsByPage.TryGetValue(_page, out int id) || !models.Any(m => m.Model.Id == id))
            _modelsByPage[_page] = id = models[0].Model.Id;
        var active = models.First(m => m.Model.Id == id);
        DrawModels(models, active, layout);

        var groups = active.Rows.Select(r => r.Group).Distinct().ToList();
        var groupKey = (_page, id);
        if (!_groups.TryGetValue(groupKey, out var group) || !groups.Contains(group)) _groups[groupKey] = group = groups[0];
        if (groups.Count > 1 || group != ("", ""))
        {
            const float pitch = 144;
            var scroll = Scroll(_body, "parameter-groups", Right, layout.GroupsTop, TableWidth, 39, groups.Count * pitch, true);
            for (int i = 0; i < groups.Count; ++i)
            {
                var key = groups[i];
                string caption = Loc.L(key.zh, key.en);
                if (string.IsNullOrEmpty(caption)) caption = Loc.L("常规", "General");
                var button = ButtonAt(scroll.content, "parameter-group-" + i, caption, i * pitch, 0, 133, 29,
                    key == group ? Active : Stripe, () => { if (CanEdit && key != group) { _groups[groupKey] = key; Draw(); } });
                Tip(button.gameObject, caption, null);
            }
            RevealHorizontal(scroll, groups.IndexOf(group) * pitch, 133);
        }
        else Label(_body, "model-tip-hint", Loc.L("悬停图标可查看建筑全名", "Hover an icon for the full facility name"), Right, layout.GroupsTop, TableWidth, 32, 14, Quiet);

        var visible = active.Rows.Where(r => r.Group == group).OrderBy(DisplayOrder).ToArray();
        string scope = visible.Any(r => r.Field.Stack)
            ? Loc.L("联动参数会设置同一座研究站的整叠；范围以预览为准。", "Linked settings reach all layers of the same lab stack. See the preview for scope.")
            : _page == SandboxPage ? Loc.L("沙盒设置可能生成或消耗物资。", "Sandbox settings may create or consume items.")
            : _page == (int)BatchCategory.Logistics && active.Model.Targets.Any(t => t.Desc.isStation)
                ? (_safeReplacement ? Loc.L("安全退料换货：开启 · 在途订单会阻拦换货", "Safe replacement: On · In-flight orders block replacement")
                    : Loc.L("安全退料换货：关闭 · 仍会核验退料", "Safe replacement: Off · Returns are still checked"))
            : Loc.L("预览会说明不能设置的建筑和施工状态。", "The preview identifies unsupported facilities and build states.");
        Label(_body, "group-scope", scope, Right, layout.GroupsTop + 39, TableWidth, 23, 14, _page == SandboxPage ? Warning : Accent);

        var header = Fill(_body, "fields-header", Right, layout.TableTop, TableWidth, 27, Header).transform;
        Label(header, "check-column", Loc.L("改", "Set"), 5, 1, 31, 25, 13, Muted);
        Label(header, "setting-column", Loc.L("设置项", "Setting"), NameX, 1, 195, 25, 13, Muted);
        Label(header, "current-column", Loc.L("当前值", "Current"), CurrentX, 1, 154, 25, 13, Muted);
        Label(header, "draft-column", Loc.L("新值", "New value"), ValueX, 1, ValueWidth, 25, 13, Muted);
        var table = Scroll(_body, "fields-scroll", Right, layout.TableTop + 27, TableWidth, layout.FieldRows * RowHeight, visible.Length * RowHeight);
        for (int i = 0; i < visible.Length; ++i) DrawRow(table.content, visible[i], i);
    }

    // Display a cargo slot as a block; the adapter retains its own write ordering.
    private static (int slot, int display, int order) DisplayOrder(FieldRow row)
    {
        const string prefix = "station.slot.";
        var unit = row.Field.Unit;
        if (unit != null && unit.StartsWith(prefix, StringComparison.Ordinal) &&
            int.TryParse(unit.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int slot))
        {
            var key = row.Field.Key;
            int display = key.EndsWith(".item", StringComparison.Ordinal) ? 0 :
                key.EndsWith(".capacity", StringComparison.Ordinal) ? 1 :
                key.EndsWith(".local", StringComparison.Ordinal) ? 2 :
                key.EndsWith(".remote", StringComparison.Ordinal) ? 3 : 4;
            return (slot, display, row.Field.Order);
        }
        return (int.MaxValue, 0, row.Field.Order);
    }

    private void DrawModels(List<ModelPage> models, ModelPage active, BatchModelLayout layout)
    {
        Label(_body, "models-title", Loc.L("建筑型号", "Facility model"), Right, 111, 90, 28, 16, Accent, bold: true);
        var item = LDB.items.Select(active.Model.Id);
        Label(_body, "active-model-name", ProtoName(item, active.Model.Id), Right + 94, 111, 220, 28, 16, Ink, bold: true);
        Label(_body, "active-model-count", ModelStates(active.Model), Right + 318, 111, TableWidth - 318, 28, 13, Muted, TextAnchor.MiddleRight);
        foreach (var page in models)
        {
            Model model = page.Model;
            var proto = LDB.items.Select(model.Id);
            var tile = ButtonAt(_body, "model-" + model.Id, null, Right, BatchModelLayout.Top, 0, BatchModelLayout.TileHeight,
                model == active.Model ? Active : Inset, () =>
                {
                    if (!CanEdit || _modelsByPage[_page] == model.Id) return;
                    _modelsByPage[_page] = model.Id;
                    Draw();
                });
            Icon(tile.transform, proto?.iconSprite, 2, 1, BatchModelLayout.Icon);
            var count = Label(tile.transform, "model-count", N(model.Targets.Count), BatchModelLayout.CountX, 15, 10, 15, 11, Ink, TextAnchor.MiddleRight, true);
            count.resizeTextForBestFit = false;
            var cell = layout.Place(count.preferredWidth);
            count.rectTransform.sizeDelta = new Vector2(cell.width - BatchModelLayout.CountX - 2, 15);
            UiKit.PlaceTopLeft((RectTransform)tile.transform, Right + cell.x, -cell.y, cell.width, BatchModelLayout.TileHeight);
            if (model == active.Model) Fill(tile.transform, "selected", 0, BatchModelLayout.TileHeight - 2, cell.width, 2, Accent);
            Tip(tile.gameObject, Loc.L("建筑型号", "Facility model"),
                ProtoName(proto, model.Id) + "\n" + ModelStates(model), 302);
        }
    }

    private Color ValueColor(BatchField field, object value, Color normal)
    {
        if (!(value is int mode) || (mode != 0 && mode != 1)) return normal;
        if (field.Key == ProductionDefenseFields.AssemblerProliferation && _game.assemblerWindow)
            return mode == 0 ? _game.assemblerWindow.incTextColor1 : _game.assemblerWindow.incTextColor2;
        if (field.Key == ProductionDefenseFields.LabProliferation && _game.labWindow)
            return mode == 0 ? _game.labWindow.incTextColor1 : _game.labWindow.incTextColor2;
        return normal;
    }

    private void DrawRow(RectTransform content, FieldRow row, int index)
    {
        var field = row.Field;
        var root = Fill(content, "field-" + field.Key, 0, index * RowHeight, TableWidth - 10, RowHeight - 1,
            index % 2 == 0 ? Stripe : Inset).transform;
        object current = CurrentValue(row, out bool mixed);
        if (!_edits.TryGetValue(row.Key, out Edit edit)) _edits.Add(row.Key, edit = new Edit());
        string currentLabel = mixed ? Loc.L("混合值", "Mixed") : Format(row, current);
        LabeledTip(root, "field-label", field.Label, NameX, 195, 14, Ink);
        LabeledTip(root, "current-value", currentLabel, CurrentX, 153, 14, ValueColor(field, current, Muted));

        var check = ButtonAt(root, "change", null, 7, 8, 22, 22, Inset, null);
        var checkArt = _checkSprite != null ? Icon(check.transform, _checkSprite, 2, 2, 18).gameObject
            : Label(check.transform, "check-symbol", "✓", 0, 0, 22, 22, 17, Ink, TextAnchor.MiddleCenter).gameObject;
        Tip(check.gameObject, Loc.L("勾选此设置", "Include this setting"), field.Label);

        bool inputRow = field.Kind is BatchKind.Integer or BatchKind.Number or BatchKind.Text;
        bool clearable = field.Kind is BatchKind.Item or BatchKind.Recipe or BatchKind.Signal or BatchKind.Text;
        float width = clearable ? ValueWidth - 31 : ValueWidth;
        InputField input = null;
        Text caption = null, placeholder = null;
        Image sprite = null;
        Button select = null, clear = null;
        if (inputRow)
        {
            input = MakeInput(root, field, ValueX, 5, width, 28, out placeholder);
            input.onValueChanged.AddListener(text =>
            {
                if (!CanEdit || !edit.Checked) return;
                edit.Raw = text;
                edit.Value = Parse(field.Kind, text);
                EditChanged();
            });
        }
        else
        {
            select = ButtonAt(root, "new-value", null, ValueX, 5, width, 28, Inset, null);
            sprite = Icon(select.transform, null, 6, 3, 22);
            caption = Label(select.transform, "new-value-caption", "", 7, 0, width - 28, 28, 14, Muted, TextAnchor.MiddleCenter);
            Label(select.transform, "picker-indicator", "▾", width - 21, 0, 18, 28, 13, Quiet, TextAnchor.MiddleCenter);
            select.onClick.AddListener(() =>
            {
                if (!CanEdit || !edit.Checked) return;
                var options = ReadChoices(row);
                bool nativeRecipe = field.Kind == BatchKind.Recipe &&
                    (options == null || options.Any(c => c?.Value is int id && id > 0));
                if (nativeRecipe || (options == null && (field.Kind is BatchKind.Item or BatchKind.Signal)))
                    OpenNativePicker(row, options, ChangeValue);
                else
                    OpenChoices(row, options ?? Array.Empty<BatchChoice>(), edit.Value, ChangeValue);
            });
        }
        if (clearable)
        {
            clear = ButtonAt(root, "clear-value", "×", ValueX + width + 4, 5, 27, 28, Stripe, () =>
            {
                if (CanEdit) ChangeValue(field.Kind == BatchKind.Text ? (object)"" : 0);
            });
            Tip(clear.gameObject, Loc.L("清空新值", "Clear the new value"), field.Label);
        }
        check.onClick.AddListener(() =>
        {
            if (!CanEdit) return;
            edit.Checked = !edit.Checked;
            if (edit.Checked && edit.Value == null && edit.Raw == null && !mixed && field.ValidValue(current))
            {
                edit.Value = current;
                if (inputRow) edit.Raw = EditText(current);
            }
            Sync();
            EditChanged();
        });
        Sync();

        void ChangeValue(object value)
        {
            if (!IsOpen || !root || !root.gameObject.activeInHierarchy || !edit.Checked || !field.ValidValue(value)) return;
            edit.Value = value;
            edit.Raw = inputRow ? EditText(value) : null;
            Sync();
            EditChanged();
        }
        void Sync()
        {
            checkArt.SetActive(edit.Checked);
            check.targetGraphic.color = edit.Checked ? Active : Inset;
            if (clear != null) clear.interactable = edit.Checked;
            if (input != null)
            {
                input.interactable = edit.Checked;
                input.SetTextWithoutNotify(edit.Checked ? edit.Raw ?? "" : "");
                placeholder.text = edit.Checked ? Loc.L("输入新值", "Enter a value") : Loc.L("不修改", "No change");
            }
            else
            {
                select.interactable = edit.Checked;
                select.targetGraphic.color = edit.Checked ? Active : Inset;
                caption.text = !edit.Checked ? Loc.L("不修改", "No change") : edit.Value == null
                    ? Loc.L("选择新值", "Choose a value") : Format(row, edit.Value);
                caption.color = edit.Checked ? ValueColor(field, edit.Value, Ink) : Muted;
                sprite.sprite = edit.Checked ? ValueIcon(row, edit.Value) : null;
                sprite.enabled = sprite.sprite != null;
                UiKit.PlaceTopLeft(caption.rectTransform, sprite.enabled ? 34 : 7, 0, width - (sprite.enabled ? 56 : 28), 28);
                Tip(select.gameObject, caption.text, field.Label);
            }
        }
    }

    private object CurrentValue(FieldRow row, out bool mixed)
    {
        object value = null;
        foreach (var target in row.Model.Targets)
        {
            if (!target.IsLive) continue;
            object next = Read(row.Field, target);
            if (next == null) continue;
            if (value == null) value = next;
            else if (!BatchField.Equal(value, next)) { mixed = true; return null; }
        }
        mixed = false;
        return value;
    }

    private bool CanEdit => IsOpen && UIMessageBox.activeCount == 0 && !_choices &&
        _game?.itemPicker?.active != true && _game?.recipePicker?.active != true && _game?.signalPicker?.active != true;

    private void EditChanged()
    {
        _status = null;
        UpdateFooter();
    }

    private List<BatchDraft> CollectDrafts(out int pending)
    {
        pending = 0;
        var valid = new List<BatchDraft>();
        foreach (var pair in _edits)
        {
            if (!pair.Value.Checked || !_available.TryGetValue(pair.Key, out FieldRow row) ||
                (row.Field.Sandbox && !GameMain.sandboxToolsEnabled)) continue;
            if (row.Field.ValidValue(pair.Value.Value)) valid.Add(new BatchDraft(row.Model.Id, row.Field.Key, pair.Value.Value));
            else ++pending;
        }
        return valid;
    }

    private void UpdateFooter()
    {
        if (!_footer || !_previewButton) return;
        var valid = CollectDrafts(out int pending);
        _previewButton.interactable = pending == 0 && valid.Count > 0;
        _footer.text = F("已勾选 {0} 项 · 尚未应用", "{0} checked · Not applied", N(valid.Count + pending));
        _statusLine.color = pending > 0 ? Warning : Accent;
        _statusLine.text = _status ?? (pending > 0
            ? F("还有 {0} 项需填有效新值。填写或取消勾选后再预览。", "{0} checked settings need a valid value. Complete or uncheck them to preview.", N(pending))
            : Loc.L("预览后确认：先核对可改对象、退回货物和跳过原因。", "Review eligible targets, item returns and reasons for skips before applying."));
    }

    private void SendPreview()
    {
        if (!CanEdit) return;
        var drafts = CollectDrafts(out int pending);
        if (drafts.Count != 0 && pending == 0)
            _preview(drafts.OrderBy(d => d.ItemId).ThenBy(d => d.FieldKey, StringComparer.Ordinal).ToArray());
    }

    private IReadOnlyList<BatchChoice> ReadChoices(FieldRow row)
    {
        if (row.Field.Kind == BatchKind.Toggle)
            return new[] { new BatchChoice(false, Loc.L("关闭", "Off")), new BatchChoice(true, Loc.L("开启", "On")) };
        try { return row.Field.Choices?.Invoke(row.Sample); }
        catch (Exception ex) { LogOnce("choices " + row.Field.Key, ex); return Array.Empty<BatchChoice>(); }
    }

    private BatchChoice FindChoice(FieldRow row, object value) => row.Field.Choices == null ? null
        : ReadChoices(row)?.FirstOrDefault(c => c != null && BatchField.Equal(c.Value, value));

    private string Format(FieldRow row, object value)
    {
        if (value == null) return "—";
        if (row.Field.Format != null)
        {
            try { return row.Field.Format(value) ?? "—"; }
            catch (Exception ex) { LogOnce("format " + row.Field.Key, ex); }
        }
        var choice = FindChoice(row, value);
        if (choice != null) return choice.Label;
        if (value is bool toggle) return toggle ? Loc.L("开启", "On") : Loc.L("关闭", "Off");
        if (value is int id && (row.Field.Kind is BatchKind.Item or BatchKind.Recipe or BatchKind.Signal))
        {
            if (id == 0) return Loc.L("未设置", "None");
            Proto proto = row.Field.Kind switch
            {
                BatchKind.Item => LDB.items.Select(id),
                BatchKind.Recipe => LDB.recipes.Select(id),
                _ => SignalProtoFor(id),
            };
            return ProtoName(proto, id);
        }
        return value switch
        {
            int n => N(n),
            double n => n.ToString("#,0.######", CultureInfo.InvariantCulture),
            string s when s.Length == 0 => Loc.L("空白", "Blank"),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "—",
        };
    }

    private Sprite ValueIcon(FieldRow row, object value)
    {
        if (value == null) return null;
        if (row.Field.Kind == BatchKind.Recipe && value is int recipeId)
            return recipeId > 0 ? LDB.recipes.Select(recipeId)?.iconSprite : null;
        var choice = FindChoice(row, value);
        if (choice?.Icon != null) return choice.Icon;
        if (!(value is int id) || id <= 0) return null;
        return row.Field.Kind switch
        {
            BatchKind.Item => LDB.items.Select(id)?.iconSprite,
            BatchKind.Signal => LDB.signals.IconSprite(id),
            _ => null,
        };
    }

    private static Proto SignalProtoFor(int id) => id switch
    {
        < 1000 => LDB.signals.Select(id),
        < 12000 => LDB.items.Select(id),
        < 20000 => LDB.veins.Select(id - 12000),
        < 40000 => LDB.recipes.Select(id - 20000),
        < 60000 => LDB.techs.Select(id - 40000),
        _ => null,
    };

    private void OpenChoices(FieldRow row, IReadOnlyList<BatchChoice> options, object current, Action<object> choose)
    {
        DismissChoices();
        _choices = Box(_root, "choices-overlay", 0, 0, Width, _root.sizeDelta.y);
        ButtonAt(_choices, "dismiss-choices", null, 0, 0, Width, _root.sizeDelta.y, new Color(0, 0, 0, 0.25f), () => DismissChoices());
        const float width = 422, listTop = 48, pitch = 36;
        var usable = options.Where(c => c != null && row.Field.ValidValue(c.Value)).ToArray();
        float listHeight = Mathf.Clamp(usable.Length * pitch, 61, 276);
        var panel = Fill(_choices, "choices-panel", Width - Side - width, 115, width, listTop + listHeight + 13, Header, true).transform;
        Label(panel, "choices-title", row.Field.Label, 13, 6, width - 72, 34, 16, Ink, bold: true);
        ButtonAt(panel, "close-choices", "×", width - 43, 7, 32, 29, Inset, () => DismissChoices());
        if (usable.Length == 0)
        {
            Label(panel, "empty-choices", Loc.L("当前没有可选值。", "No values are available."), 13, listTop, width - 26, listHeight, 14, Muted);
            return;
        }
        var scroll = Scroll(panel, "choices-scroll", 12, listTop, width - 24, listHeight, usable.Length * pitch);
        for (int i = 0; i < usable.Length; ++i)
        {
            var option = usable[i];
            var button = ButtonAt(scroll.content, "choice-" + i, null, 0, i * pitch, width - 36, pitch - 3,
                BatchField.Equal(option.Value, current) ? Active : Inset, () =>
                {
                    DismissChoices();
                    if (CanEdit) choose(option.Value);
                });
            if (option.Icon != null) Icon(button.transform, option.Icon, 6, 3, 27);
            Label(button.transform, "choice-caption", option.Label, option.Icon != null ? 42 : 8, 0, width - 88, pitch - 3, 14,
                ValueColor(row.Field, option.Value, Ink));
            Tip(button.gameObject, row.Field.Label, option.Label, 294);
        }
    }

    private bool DismissChoices()
    {
        if (!_choices) return false;
        DeselectUnder(_choices);
        _choices.gameObject.SetActive(false);
        Object.Destroy(_choices.gameObject);
        _choices = null;
        return true;
    }

    private sealed class PickerLease
    {
        internal ManualBehaviour Window;
        internal RectTransform Rect;
        internal Func<bool> Owns;
        internal Vector3 OldScale, AppliedScale;
        internal Vector2 OldPosition, AppliedPosition;
        internal bool Item, OldShowAll, AppliedShowAll;
    }

    private void OpenNativePicker(FieldRow row, IReadOnlyList<BatchChoice> allowed, Action<object> choose)
    {
        if (!CanEdit || _game == null) return;
        switch (row.Field.Kind)
        {
            case BatchKind.Item:
            {
                var p = _game.itemPicker;
                if (!p) break;
                Action<ItemProto> receive = value => Returned(value?.ID ?? 0);
                BeginPicker(p, p.pickerTrans, () => p.onReturn == receive, pos => UIItemPicker.Popup(pos, receive), true);
                break;
            }
            case BatchKind.Recipe:
            {
                var p = _game.recipePicker;
                if (!p) break;
                Action<RecipeProto> receive = value => Returned(value?.ID ?? 0);
                var desc = LDB.items.Select(row.Model.Id)?.prefabDesc ?? row.Sample.Desc;
                BeginPicker(p, p.pickerTrans, () => p.onReturn == receive,
                    pos => UIRecipePicker.Popup(pos, receive, desc.assemblerRecipeType));
                break;
            }
            case BatchKind.Signal:
            {
                var p = _game.signalPicker;
                if (!p) break;
                Action<int> receive = Returned;
                BeginPicker(p, p.pickerTrans, () => p.onReturn == receive, pos => UISignalPicker.Popup(pos, receive));
                break;
            }
        }
        void Returned(int id)
        {
            if (_picker == null) return; // We canceled/closed it; ignore any callback during teardown.
            ReleasePicker(close: false);
            if (id <= 0 || !IsOpen || (row.Field.Sandbox && !GameMain.sandboxToolsEnabled)) return;
            try
            {
                if (allowed != null && !allowed.Any(c => c != null && BatchField.Equal(c.Value, id)))
                {
                    SetStatus(Loc.L("此型号不支持所选值；原草稿不变。", "This model does not support that selection. The draft is unchanged."));
                    return;
                }
                choose(id);
            }
            catch (Exception ex) { LogOnce("picker callback " + row.Field.Key, ex); }
        }
    }

    private void BeginPicker(ManualBehaviour window, RectTransform rect, Func<bool> owns, Action<Vector2> open, bool item = false)
    {
        if (!window || !window.inited || window.active || !rect) return;
        var lease = new PickerLease
        {
            Window = window, Rect = rect, Owns = owns, OldScale = rect.localScale, AppliedScale = rect.localScale,
            OldPosition = rect.anchoredPosition, AppliedPosition = rect.anchoredPosition,
            Item = item, OldShowAll = UIItemPicker.showAll, AppliedShowAll = GameMain.sandboxToolsEnabled,
        };
        _picker = lease;
        try
        {
            if (item) UIItemPicker.showAll = lease.AppliedShowAll;
            open(FitPicker(lease));
            if (!window.active || !owns()) ReleasePicker(close: false);
        }
        catch (Exception ex)
        {
            ReleasePicker(close: true);
            LogOnce("open picker " + window.GetType().Name, ex);
            SetStatus(Loc.L("无法打开选择器；草稿未应用。", "Could not open the picker. The draft was not applied."));
        }
    }

    private static Vector2 FitPicker(PickerLease lease)
    {
        // The stock picker roots are top-left-pivoted on the center of the overlay canvas.
        if (!(lease.Rect.parent is RectTransform layer)) return lease.Rect.anchoredPosition;
        var bounds = layer.rect.size;
        var size = Vector2.Scale(lease.Rect.rect.size, new Vector2(lease.OldScale.x, lease.OldScale.y));
        float fit = size.x > 0 && size.y > 0 && bounds.x > 20 && bounds.y > 20
            ? Mathf.Min(1, Mathf.Min((bounds.x - 20) / size.x, (bounds.y - 20) / size.y)) : 1;
        lease.Rect.localScale = lease.AppliedScale = lease.OldScale * fit;
        lease.Rect.anchoredPosition = lease.AppliedPosition = new Vector2(-size.x, size.y) * (fit * 0.5f);
        return lease.AppliedPosition;
    }

    private bool ReleasePicker(bool close)
    {
        var lease = _picker;
        if (lease == null) return false;
        _picker = null;
        bool ours = lease.Window && lease.Owns();
        bool active = lease.Window && lease.Window.active;
        if (ours || !active)
        {
            if (lease.Rect && lease.Rect.localScale == lease.AppliedScale) lease.Rect.localScale = lease.OldScale;
            if (lease.Rect && lease.Rect.anchoredPosition == lease.AppliedPosition) lease.Rect.anchoredPosition = lease.OldPosition;
            if (lease.Item && UIItemPicker.showAll == lease.AppliedShowAll) UIItemPicker.showAll = lease.OldShowAll;
        }
        if (close && active && ours) lease.Window._Close();
        _pickerDismissFrame = Time.frameCount; // The stock UIGame can consume Escape first.
        return ours && active;
    }

    private (RectTransform content, RectTransform viewport) Scroll(Transform parent, string name, float x, float y,
        float width, float height, float span, bool horizontal = false)
    {
        const float bar = 9;
        bool overflow = span > (horizontal ? width : height);
        float viewW = width - (!horizontal && overflow ? bar : 0), viewH = height - (horizontal && overflow ? bar : 0);
        var root = Box(parent, name, x, y, width, height);
        var viewport = Fill(root, "viewport", 0, 0, viewW, viewH, Color.clear, true).rectTransform;
        viewport.gameObject.AddComponent<RectMask2D>();
        var content = Box(viewport, "content", 0, 0, horizontal ? Mathf.Max(viewW, span) : viewW,
            !horizontal ? Mathf.Max(viewH, span) : viewH);
        var scroll = root.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = horizontal;
        scroll.vertical = !horizontal;
        scroll.inertia = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = horizontal ? 64 : RowHeight;
        if (overflow)
        {
            var track = Fill(root, "scroll-track", horizontal ? 0 : width - bar, horizontal ? height - bar : 0,
                horizontal ? width : bar, horizontal ? bar : height, Inset, true);
            var area = Box(track.transform, "sliding-area", 0, 0, 0, 0);
            area.anchorMin = Vector2.zero;
            area.anchorMax = Vector2.one;
            area.offsetMin = Vector2.one;
            area.offsetMax = -Vector2.one;
            var handle = Fill(area, "handle", 0, 0, 0, 0, Edge, true, _scrollSkin);
            var scrollbar = track.gameObject.AddComponent<Scrollbar>();
            scrollbar.handleRect = handle.rectTransform;
            scrollbar.targetGraphic = handle;
            scrollbar.direction = horizontal ? Scrollbar.Direction.LeftToRight : Scrollbar.Direction.BottomToTop;
            scrollbar.navigation = NoNavigation;
            if (horizontal) scroll.horizontalScrollbar = scrollbar;
            else scroll.verticalScrollbar = scrollbar;
        }
        return (content, viewport);
    }

    private static void RevealHorizontal((RectTransform content, RectTransform viewport) area, float x, float width)
    {
        float outside = x + width - area.viewport.sizeDelta.x;
        if (outside > 0) area.content.anchoredPosition = new Vector2(-outside, 0);
    }

    private InputField MakeInput(Transform parent, BatchField field, float x, float y, float width, float height, out Text placeholder)
    {
        var background = Fill(parent, "new-value-input", x, y, width, height, Inset, true, _fieldSkin);
        background.gameObject.AddComponent<RectMask2D>(); // Keep long edits and the caret inside the field.
        var input = background.gameObject.AddComponent<InputField>();
        input.targetGraphic = background;
        input.navigation = NoNavigation;
        input.contentType = field.Kind == BatchKind.Integer ? InputField.ContentType.IntegerNumber : InputField.ContentType.Standard;
        input.lineType = field.Key == "marker.comment" ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
        input.textComponent = Label(background.transform, "text", "", 7, 0, width - 14, height, 14, Ink);
        input.textComponent.resizeTextForBestFit = false;
        input.textComponent.horizontalOverflow = HorizontalWrapMode.Overflow;
        placeholder = Label(background.transform, "placeholder", "", 7, 0, width - 14, height, 14, Quiet);
        input.placeholder = placeholder;
        input.characterLimit = field.Kind == BatchKind.Text ? 0 : 40;
        return input;
    }

    private Button ButtonAt(Transform parent, string name, string label, float x, float y, float width, float height, Color color, Action click)
    {
        var image = Fill(parent, name, x, y, width, height, color, true, _buttonSkin);
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.navigation = NoNavigation;
        var colors = button.colors;
        // Native direction: lighter on hover and darker on press.
        colors.colorMultiplier = 1.12f;
        colors.normalColor = colors.selectedColor = new Color(0.893f, 0.893f, 0.893f);
        colors.highlightedColor = Color.white;
        colors.pressedColor = new Color(0.82f, 0.82f, 0.82f);
        colors.disabledColor = new Color(0.74f, 0.74f, 0.74f, 0.84f);
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        if (click != null) button.onClick.AddListener(() => click());
        if (label != null) Label(image.transform, "button-text", label, 5, 0, width - 10, height, 14, Ink, TextAnchor.MiddleCenter);
        return button;
    }

    private Text Label(Transform parent, string name, string value, float x, float y, float width, float height, int size,
        Color color, TextAnchor align = TextAnchor.MiddleLeft, bool bold = false)
    {
        var text = Box(parent, name, x, y, width, height).gameObject.AddComponent<Text>();
        text.font = _font;
        text.text = value ?? "";
        text.raycastTarget = false;
        StyleText(text, size, align, color, bold);
        return text;
    }

    private static void StyleText(Text text, int size, TextAnchor align, Color color, bool bold)
    {
        text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        text.fontSize = size;
        text.color = color;
        text.alignment = align;
        text.supportRichText = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextMinSize = Mathf.Min(size, 11);
        text.resizeTextMaxSize = size;
        text.resizeTextForBestFit = true;
    }

    private void Tag(Transform parent, float x, float y, float width, string value, Color ink)
    {
        var tag = Fill(parent, "tag", x, y, width, 26, Inset, false, _buttonSkin).transform;
        Label(tag, "tag-caption", value, 4, 0, width - 8, 26, 13, ink, TextAnchor.MiddleCenter);
    }

    private void LabeledTip(Transform parent, string name, string title, float x, float width, int size, Color color)
    {
        var text = Label(parent, name, title, x, 1, width, 36, size, color);
        // Most labels fit; add a local raycastable hover only when text may actually be clipped.
        if (title == null || title.Length < 16 || title.IndexOf('<') >= 0 || title.Length > 128) return;
        text.raycastTarget = true;
        Tip(text.gameObject, Loc.L("设置值", "Setting value"), title, 280);
    }

    private static void Tip(GameObject go, string title, string body, int width = 0)
    {
        var tip = go.GetComponent<UIButton>();
        if (tip == null)
        {
            tip = go.AddComponent<UIButton>();
            tip.button = go.GetComponent<Button>();
            tip.transitions = Array.Empty<UIButton.Transition>();
        }
        tip.tips = new UIButton.TipSettings
        {
            topLevel = true, type = UIButton.ItemTipType.None, tipTitle = title, tipText = body,
            delay = 0.28f, corner = 2, offset = new Vector2(0, -6), width = width,
        };
    }

    private static RectTransform Box(Transform parent, string name, float x, float y, float width, float height)
        => UiKit.Rect(name, parent, x, -y, width, height);

    private static Image Fill(Transform parent, string name, float x, float y, float width, float height, Color color,
        bool raycast = false, Image skin = null)
    {
        var image = Box(parent, name, x, y, width, height).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = raycast;
        if (skin && skin.sprite != null)
        {
            image.sprite = skin.sprite;
            image.type = skin.type == Image.Type.Sliced ? Image.Type.Sliced : Image.Type.Simple;
        }
        return image;
    }

    private static Image Icon(Transform parent, Sprite sprite, float x, float y, float size)
    {
        var icon = Fill(parent, "icon", x, y, size, size, Color.white);
        icon.sprite = sprite;
        icon.preserveAspect = true;
        icon.enabled = sprite != null;
        return icon;
    }

    private static Navigation NoNavigation => new() { mode = Navigation.Mode.None };

    private static void DeselectUnder(Transform root)
    {
        var events = EventSystem.current;
        var selected = events?.currentSelectedGameObject;
        if (selected != null && selected.transform.IsChildOf(root)) events.SetSelectedGameObject(null);
    }

    private void LogOnce(string operation, Exception ex)
    {
        if (_logged.Add(operation)) BlueprintPlusPlugin.Log?.LogWarning("Batch settings UI " + operation + ": " + ex);
    }

    private static string ProtoName(Proto proto, int id) => !string.IsNullOrEmpty(proto?.name) ? proto.name : "#" + id;
    private static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
    private static string F(string zh, string en, params object[] args) => string.Format(CultureInfo.InvariantCulture, Loc.L(zh, en), args);
    private static string ModelStates(Model model) => F("已选 {0} · 建筑 {1} / 绿模 {2} / 白模 {3}", "{0} selected · {1} built / {2} green / {3} white",
        N(model.Targets.Count), N(model.States[(int)BatchState.Built]), N(model.States[(int)BatchState.Green]), N(model.States[(int)BatchState.White]));

    private static (string name, string symbol) CategoryCaption(int page) => page switch
    {
        (int)BatchCategory.Production => (Loc.L("生产", "Production"), Loc.L("产", "P")),
        (int)BatchCategory.Logistics => (Loc.L("物流与配送", "Logistics & Delivery"), Loc.L("运", "L")),
        (int)BatchCategory.Defense => (Loc.L("防御设施", "Defense"), Loc.L("防", "D")),
        (int)BatchCategory.Transport => (Loc.L("容器与传送", "Storage & Conveying"), Loc.L("仓", "S")),
        (int)BatchCategory.Energy => (Loc.L("能源与戴森", "Power & Dyson Sphere"), Loc.L("能", "P")),
        (int)BatchCategory.Monitoring => (Loc.L("监测与标记", "Monitoring & Markers"), Loc.L("标", "M")),
        _ => (Loc.L("沙盒专用", "Sandbox only"), Loc.L("沙", "X")),
    };

    private static string EditText(object value) => value is double number
        ? number.ToString("R", CultureInfo.InvariantCulture) : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";

    private static object Parse(BatchKind kind, string text)
    {
        if (kind == BatchKind.Text) return text;
        if (kind == BatchKind.Integer)
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? (object)n : null;
        if ((double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ||
            double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out d)) && !double.IsNaN(d) && !double.IsInfinity(d)) return d;
        return null;
    }
}
