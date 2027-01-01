using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ItemExchanger;

/// <summary>Moves native widgets into the approved exchange layout; never writes monitor settings.</summary>
internal sealed class MonitorExchangePresentation : IDisposable
{
    internal const float NativeWidth = 590f, NativeHeight = 472f, ExtraHeight = 132f + MonitorExchangeSkin.BodyShift;
    private const float Left = 26f, ContentWidth = NativeWidth - Left * 2;
    // The native bevel drops near y=31 over the right-hand header shelf.
    // Keep the entire control group below it, above the unchanged first card at y=64.
    private const float HeaderCenterY = 42f, HeaderDividerY = 56f;
    private const float HeaderCaptionHeight = 20f, HeaderHelpSize = 18f, HeaderSwitchHeight = 16f, HeaderSwitchWidth = 38f;
    // Both stock monitor alarm combos use these exact keys with ItemsData 0–6.
    private static readonly string[] AlarmKeys = { "无", "未满足条件", "满足条件", "有货物响", "无货物响", "未满足且有货物", "未满足且无货物" };

    private readonly UIMonitorWindow _window;
    private readonly RectTransform _windowRect, _root;
    private readonly UIToggle _topGate, _modeGate;
    private readonly Text _topLabel, _settingsTitle;
    private readonly RectTransform _stats, _settings, _periodRow, _amountRow, _operatorRow;
    private readonly RectTransform _alarms, _systemRow, _speakerRow, _powerRow, _alarmTitle, _signalRow;
    private readonly bool _stockSystemAlarm, _stockSpeakerAlarm;
    private readonly RectTransform[] _separators;
    private readonly MonitorExchangeSkin _skin;
    private readonly MonitorExchangeTips _tips;
    private readonly List<Placement> _moves = new();
    private readonly Dictionary<Transform, Transform[]> _childOrders = new();
    private readonly List<(GameObject Node, bool WasActive)> _hidden = new();
    private readonly List<(Graphic Graphic, Color Color)> _tints = new();
    private readonly RectTransform _topGroup;
    private RectTransform _thumb;
    private Image _track;
    private UISwitch _switchTemplate;
    private bool _expanded, _failed;
    private Localizer _switchPositionLocalizer;
    private bool _switchPositionWasEnabled;
    private bool? _lastTop, _columnsZh;
    private int _alarmLanguage = -1;
    private string _lastHelpCaption;
    private int _lastHelpFontSize;
    private float _nativeHeight, _appliedHeight;
    private string _nativeAmountUnit;
    private bool _hadAmountUnit;
    private Graphic _periodFill;
    private Color _periodUnlockedFill;
    private Material _periodUnlockedMaterial;
    private ColorBlock _periodColors;
    private bool _periodLocked, _periodWasInteractable;

    internal ExchangeHoverTip Help { get; private set; }

    private readonly struct Placement
    {
        public readonly RectTransform Rect;
        public readonly Transform Parent;
        private readonly Vector2 _amin, _amax, _pivot, _size;
        private readonly Vector3 _position, _scale;
        private readonly Quaternion _rotation;

        public Placement(RectTransform rect)
        {
            Rect = rect;
            Parent = rect.parent;
            _amin = rect.anchorMin; _amax = rect.anchorMax; _pivot = rect.pivot;
            _position = rect.anchoredPosition3D; _size = rect.sizeDelta;
            _scale = rect.localScale; _rotation = rect.localRotation;
        }

        public void Restore()
        {
            if (Rect == null || Parent == null) return;
            if (Rect.parent != Parent) Rect.SetParent(Parent, false);
            Rect.anchorMin = _amin; Rect.anchorMax = _amax; Rect.pivot = _pivot;
            Rect.sizeDelta = _size; Rect.anchoredPosition3D = _position;
            Rect.localScale = _scale; Rect.localRotation = _rotation;
        }
    }

    internal MonitorExchangePresentation(UIMonitorWindow window, RectTransform topGroup, UIToggle topGate,
        Text topLabel, UIToggle modeGate, Text settingsTitle)
    {
        _window = window;
        _windowRect = Need(window.monitorWindowRect, "monitorWindowRect");
        _topGroup = topGroup; _topGate = topGate; _topLabel = topLabel; _modeGate = modeGate;
        _settingsTitle = Need(settingsTitle, "monitor settings caption");
        _stats = Find(_windowRect, "flow-statistics");
        _settings = Find(_windowRect, "monitor-settings");
        _periodRow = Find(_settings, "period-tick-count");
        _amountRow = Find(_settings, "target-cargo-bytes");
        _tips = new MonitorExchangeTips(window.spawnGroup.GetComponent<UIButton>(),
            _periodRow.GetComponent<UIButton>(), _amountRow.GetComponent<UIButton>());
        _operatorRow = Find(_settings, "operator");
        _alarms = Find(_windowRect, "alarm-settings");
        _systemRow = Find(_alarms, "system-mode");
        _speakerRow = Find(_alarms, "speaker-mode");
        _powerRow = Find(_alarms, "state");
        _alarmTitle = Find(_alarms, "alarm-label");
        _signalRow = Find(_windowRect, "signal-id");
        _stockSystemAlarm = IsStockAlarm(window.systemWarningCombo);
        _stockSpeakerAlarm = IsStockAlarm(window.speakerWarningCombo);
        _separators = Enumerable.Range(0, _windowRect.childCount).Select(_windowRect.GetChild)
            .OfType<RectTransform>().Where(r => r.name == "sep-line").ToArray();
        _nativeHeight = _windowRect.sizeDelta.y;

        _root = NewRect(_windowRect, "iex-monitor-layout", 0, 0, NativeWidth, NativeHeight + ExtraHeight);
        _root.gameObject.SetActive(false);
        try
        {
            _skin = new MonitorExchangeSkin(_root, topLabel);
            var filter = NewRect(_root, "iex-monitor-filter-hit", MonitorExchangeSkin.ProductInfoX,
                MonitorExchangeSkin.ProductY, MonitorExchangeSkin.ProductInfoW, MonitorExchangeSkin.ProductH);
            var surface = filter.gameObject.AddComponent<Image>();
            surface.color = Color.clear;
            surface.raycastTarget = true;
            filter.gameObject.AddComponent<MonitorExchangeFilterHit>().Window = window;
            var separator = NewRect(_root, "iex-monitor-alarm-divider", Left, 514 + MonitorExchangeSkin.BodyShift, ContentWidth, 1);
            var stroke = separator.gameObject.AddComponent<Image>();
            stroke.color = new Color32(56, 75, 97, 216);
            stroke.raycastTarget = false;
            var titleRule = NewRect(_root, "iex-monitor-title-divider", Left, HeaderDividerY, ContentWidth, 1);
            var titleStroke = titleRule.gameObject.AddComponent<Image>();
            titleStroke.color = stroke.color;
            titleStroke.raycastTarget = false;
            BuildTopToggle();
        }
        catch
        {
            Object.Destroy(_root.gameObject);
            throw;
        }
    }

    private static T Need<T>(T item, string name) where T : Object => item != null ? item :
        throw new InvalidOperationException("monitor layout template missing: " + name);

    private static RectTransform Find(Transform root, string path) => Need(root.Find(path) as RectTransform, path);
    private static RectTransform Rect(Component component) => Need(component?.transform as RectTransform, "native control rect");

    private static void Place(RectTransform rect, Transform parent, float x, float y, float w, float h)
    {
        if (rect.parent != parent) rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.localScale = Vector3.one; rect.localRotation = Quaternion.identity;
        rect.sizeDelta = new Vector2(w, h);
        rect.anchoredPosition3D = new Vector3(x, -y, 0);
    }

    private static RectTransform NewRect(Transform parent, string name, float x, float y, float w, float h)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        Place(rect, parent, x, y, w, h);
        return rect;
    }

    private void BuildTopToggle()
    {
        // Same source and alpha-boosting track material as the replicator shop.
        // Borrow only artwork/colors; the monitor's Toggle still owns hit testing and state.
        var replicator = UIRoot.instance?.uiGame?.replicator;
        var s = replicator != null ? (replicator.batchSwitch != null ? replicator.batchSwitch : replicator.instantItemSwitch) : null;
        if (!HasSwitchArtwork(s)) s = _window.spawnSwitch;
        if (!HasSwitchArtwork(s)) return;
        var hit = _topGate.toggle.targetGraphic as Image;
        if (hit == null) return;
        _switchTemplate = s;
        Place(_topGroup, _windowRect, 0, 0, NativeWidth, HeaderDividerY);
        _topGroup.SetAsLastSibling();
        float right = NativeWidth - 74f;
        if (_window.menuButton != null && _window.menuButton.transform is RectTransform menu)
        {
            var corners = new Vector3[4];
            menu.GetWorldCorners(corners);
            float left = _windowRect.InverseTransformPoint(corners[0]).x - _windowRect.rect.xMin;
            if (left > NativeWidth - 160 && left < NativeWidth) right = Mathf.Min(right, left - 9f);
        }
        var toggleRect = Rect(_topGate);
        Place(toggleRect, _topGroup, right - HeaderSwitchWidth, HeaderCenterY - HeaderSwitchHeight / 2,
            HeaderSwitchWidth, HeaderSwitchHeight);
        if (hit.rectTransform != toggleRect) Place(hit.rectTransform, toggleRect, 0, 0, HeaderSwitchWidth, HeaderSwitchHeight);
        _topGate.toggle.transition = Selectable.Transition.None;
        foreach (var graphic in toggleRect.GetComponentsInChildren<Image>(true))
            if (graphic != hit) graphic.enabled = false;
        hit.color = Color.clear;
        // Keep the prefab threshold; changing it requires a readable source texture.
        hit.raycastTarget = true;
        _track = NewRect(toggleRect, "iex-monitor-top-track", 0, 0, HeaderSwitchWidth, HeaderSwitchHeight).gameObject.AddComponent<Image>();
        CopySwitchArt(_track, s.barImg);
        var thumb = NewRect(toggleRect, "iex-monitor-top-thumb", 0, 0, HeaderSwitchHeight, HeaderSwitchHeight).gameObject.AddComponent<Image>();
        CopySwitchArt(thumb, s.thumbImg);
        _thumb = thumb.rectTransform;
        Place(_topLabel.rectTransform, _topGroup, right - 220, HeaderCenterY - HeaderCaptionHeight / 2, 174, HeaderCaptionHeight);
        _topLabel.alignment = TextAnchor.MiddleRight;
        _topLabel.material = null;
        _topLabel.color = Color.white;
        var icon = Resources.FindObjectsOfTypeAll<Image>().FirstOrDefault(img => img != null &&
            img.sprite != null && img.sprite.name == "test-question-mark-32px")?.sprite;
        if (icon != null)
        {
            var question = NewRect(_topGroup, "iex-monitor-help", right - 151,
                HeaderCenterY - HeaderHelpSize / 2, HeaderHelpSize, HeaderHelpSize);
            var image = question.gameObject.AddComponent<Image>();
            image.sprite = icon;
            image.raycastTarget = true;
            Help = question.gameObject.AddComponent<ExchangeHoverTip>();
        }
    }

    private static bool HasSwitchArtwork(UISwitch source) => source != null &&
        source.barImg != null && source.barImg.sprite != null && source.thumbImg != null && source.thumbImg.sprite != null;

    private static void CopySwitchArt(Image target, Image source)
    {
        target.sprite = source.sprite;
        target.type = source.type;
        target.material = source.material;
        target.color = source.color;
        target.fillCenter = source.fillCenter;
        target.preserveAspect = source.preserveAspect;
        target.raycastTarget = false;
    }

    private void Move(RectTransform rect, Transform parent, float x, float y, float w, float h)
    {
        if (rect.parent != null && !_childOrders.ContainsKey(rect.parent))
            _childOrders.Add(rect.parent, Enumerable.Range(0, rect.parent.childCount).Select(rect.parent.GetChild).ToArray());
        _moves.Add(new Placement(rect));
        Place(rect, parent, x, y, w, h);
    }

    private void MoveBody(RectTransform rect, float x, float y, float w, float h) =>
        Move(rect, _root, x, y + MonitorExchangeSkin.BodyShift, w, h);

    private void Hide(GameObject node)
    {
        if (node == null) return;
        _hidden.Add((node, node.activeSelf));
        node.SetActive(false);
    }

    private Graphic Tint(Slider slider)
    {
        var graphic = slider.fillRect != null ? slider.fillRect.GetComponent<Graphic>() : null;
        if (graphic == null) return null;
        _tints.Add((graphic, graphic.color));
        graphic.color = new Color32(120, 186, 207, 255);
        return graphic;
    }

    private void SyncPeriodControl(bool locked)
    {
        if (_periodLocked == locked) return;
        var slider = _window.periodSlider;
        if (slider == null) return;
        if (locked)
        {
            _periodColors = slider.colors;
            _periodWasInteractable = slider.interactable;
            if (_periodFill != null)
            {
                _periodUnlockedFill = _periodFill.color;
                _periodUnlockedMaterial = _periodFill.material;
                // The glowing stock material saturates a muted RGB tint into white.
                // Swap just this fill while locked; the stock shared material is unchanged.
                _periodFill.material = null;
                _periodFill.color = new Color32(123, 144, 166, 255);
                // Use the muted fill once, without multiplying in a second disabled tint.
                if (slider.targetGraphic == _periodFill)
                {
                    var colors = _periodColors;
                    colors.disabledColor = Color.white;
                    slider.colors = colors;
                }
            }
            slider.interactable = false;
        }
        else
        {
            slider.colors = _periodColors;
            slider.interactable = _periodWasInteractable;
            if (_periodFill != null)
            {
                _periodFill.color = _periodUnlockedFill;
                _periodFill.material = _periodUnlockedMaterial;
            }
            _periodUnlockedMaterial = null;
        }
        _periodLocked = locked;
    }

    private void Show()
    {
        _nativeHeight = _windowRect.sizeDelta.y;
        _expanded = true; // rollback is available even if a prefab member is missing
        MoveBody(Rect(_window.cargoFlowImage), 38, 319, 514, 45);
        MoveBody(Rect(_window.cargoFlowImageMaxText), 485, 298, 62, 21);
        Hide(_stats.gameObject);

        Move(Rect(_window.cargoFilterButton), _root, 34, 73 + MonitorExchangeSkin.BodyShift / 2f, 40, 40);
        MoveBody((RectTransform)_window.spawnGroup.transform, Left, 136, ContentWidth, 42);
        Move(Rect(_modeGate), _window.spawnGroup.transform, 10, 10, 22, 22);
        // OnEnable/OnLanguageChange of this native Localizer otherwise overwrites
        // the right-hand slot with a position relative to the old checkbox.
        _switchPositionLocalizer = _window.spawnSwitch.GetComponent<Localizer>();
        if (_switchPositionLocalizer != null)
        {
            _switchPositionWasEnabled = _switchPositionLocalizer.enabled;
            _switchPositionLocalizer.enabled = false;
        }
        MoveBody(Rect(_window.spawnSwitch), 478, 149, 38, 16);
        Hide(_window.spawnToggle.gameObject);

        MoveBody(_settingsTitle.rectTransform, Left, 387, 180, 25);
        MoveBody(_periodRow, Left, 416, ContentWidth, 24);
        Move(Rect(_window.periodSlider), _periodRow, 67, 0, 350, 22);
        MoveBody(_amountRow, Left, 446, ContentWidth, 24);
        Move(Rect(_window.cargoFlowSlider), _amountRow, 67, 0, 350, 22);
        _periodFill = Tint(_window.periodSlider);
        Tint(_window.cargoFlowSlider);
        MoveBody(_operatorRow, Left, 476, ContentWidth, 24);
        // Move the full native row: its IP label is a sibling of the input group.
        MoveBody(_signalRow, 497, 478, 66, 22);
        if (_signalRow.Find("Text (Legacy)") is RectTransform ipLabel)
            Move(ipLabel, _signalRow, 0, 0, 28, 22);
        Hide(_settings.gameObject);

        MoveBody(_alarmTitle, Left, 522, 120, 25);
        MoveBody(_systemRow, Left, 553, 254, 24);
        Move(Rect(_window.systemWarningCombo), _systemRow, 67, 0, 182, 24);
        MoveBody(_speakerRow, 302, 553, 260, 24);
        Move(Rect(_window.speakerWarningCombo), _speakerRow, 67, 0, 190, 24);
        if (_window.iconTagGo?.transform is RectTransform tag) MoveBody(tag, 237, 515, 170, 35);
        MoveBody(_powerRow, 439, 523, 124, 24);
        Move(Rect(_window.powerIconImage), _powerRow, 0, 2, 20, 20);
        Move(Rect(_window.powerText), _powerRow, 25, 1, 97, 22);
        Hide(_alarms.gameObject);
        foreach (var sep in _separators) Hide(sep.gameObject);
        _root.gameObject.SetActive(true);
        _topGroup.SetAsLastSibling();
        ApplyHeight();
    }

    private void ApplyHeight()
    {
        float height = _windowRect.sizeDelta.y;
        // AdaptSpeaker can replace the native value at any time (472/591/617).
        if (Math.Abs(height - _appliedHeight) > .01f) _nativeHeight = height;
        _appliedHeight = _nativeHeight + ExtraHeight;
        if (Math.Abs(height - _appliedHeight) > .01f)
            _windowRect.sizeDelta = new Vector2(_windowRect.sizeDelta.x, _appliedHeight);
    }

    private void SyncColumns(bool zh)
    {
        if (_columnsZh == zh) return;
        _columnsZh = zh;
        // English captions are wider, so shorten the tracks rather than cover the labels.
        float sliderX = zh ? 67f : 116f;
        Place(Rect(_window.periodSlider), _periodRow, sliderX, 0, 417f - sliderX, 22);
        Place(Rect(_window.cargoFlowSlider), _amountRow, sliderX, 0, 417f - sliderX, 22);
        float alarmX = zh ? 67f : 110f;
        Place(Rect(_window.systemWarningCombo), _systemRow, alarmX, 0, 249f - alarmX, 24);
        Place(Rect(_window.speakerWarningCombo), _speakerRow, alarmX, 0, 257f - alarmX, 24);
    }

    private static bool IsStockAlarm(UIComboBox box) => box != null && box.Items != null && box.ItemsData != null &&
        box.Items.Count == AlarmKeys.Length && box.ItemsData.SequenceEqual(Enumerable.Range(0, AlarmKeys.Length)) &&
        box.Items.SequenceEqual(AlarmKeys.Select(key => key.Translate()));

    private static void RefreshAlarmLabels(UIComboBox box)
    {
        if (box == null || box.Items == null || box.Items.Count != AlarmKeys.Length || box.m_Input == null) return;
        for (int i = 0; i < AlarmKeys.Length; ++i) box.Items[i] = AlarmKeys[i].Translate();
        int selected = box.itemIndex;
        if (selected < 0 || selected >= box.Items.Count) return;
        // Do not assign itemIndex: that calls the game alarm callback.
        box.m_Input.SetTextWithoutNotify(box.Items[selected]);
        if (box.m_Text != null) box.m_Text.text = box.Items[selected];
    }

    private void SyncAmountUnit(bool zh)
    {
        var unit = _window.inputCargoBytesUnitText;
        if (unit == null || _window.inputCargoBytesRect == null) return;
        string wanted = zh ? " 件/周期" : " / cycle";
        if (unit.text == wanted) return;
        _nativeAmountUnit = unit.text;
        _hadAmountUnit = true;
        unit.text = wanted;
        _window.inputCargoBytesRect.anchoredPosition = new Vector2(-Mathf.Round(unit.preferredWidth), 0);
    }

    internal bool Sync(bool enabled, bool zh, in MonitorComponent monitor, long balance)
    {
        if (_track != null && _lastTop != enabled)
        {
            _lastTop = enabled;
            _track.color = enabled ? _switchTemplate.onBarColor : _switchTemplate.offBarColor;
            _thumb.anchoredPosition = new Vector2(enabled ? HeaderSwitchWidth - HeaderSwitchHeight : 0f, 0f);
        }
        if (Help != null && (_lastHelpCaption != _topLabel.text || _lastHelpFontSize != _topLabel.fontSize))
        {
            _lastHelpCaption = _topLabel.text;
            _lastHelpFontSize = _topLabel.fontSize;
            float wanted = _topLabel.rectTransform.anchoredPosition.x + _topLabel.rectTransform.rect.width -
                Mathf.Ceil(_topLabel.preferredWidth) - 26f;
            if (Help.transform is RectTransform q && Math.Abs(q.anchoredPosition.x - wanted) > .01f)
                q.anchoredPosition = new Vector2(wanted, q.anchoredPosition.y);
        }
        int lcid = Localization.CurrentLanguageLCID;
        if (_alarmLanguage != lcid)
        {
            _alarmLanguage = lcid;
            // Stock combos translate once on Awake. Refresh only the two
            // unmodified stock lists when the monitor window changes language.
            if (_stockSystemAlarm) RefreshAlarmLabels(_window.systemWarningCombo);
            if (_stockSpeakerAlarm) RefreshAlarmLabels(_window.speakerWarningCombo);
        }
        if (!enabled || _failed)
        {
            Restore();
            return false;
        }
        try
        {
            if (!_expanded) Show();
            ApplyHeight();
            SyncColumns(zh);
            SyncAmountUnit(zh);
            SyncPeriodControl(MonitorExchangeCycle.IsActive(enabled, monitor.spawnItemOperator));
            _tips.Sync(zh, ContentWidth);
            _skin.Render(zh, monitor.spawnItemOperator, monitor.cargoFilter, balance,
                monitor.curPeriodTickCount, monitor.targetCargoBytes, monitor.cargoFlow);
            return true;
        }
        catch (Exception e)
        {
            _failed = true;
            Restore();
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: monitor layout fallback: " + e.Message);
            return false;
        }
    }

    internal void Restore()
    {
        if (!_expanded) return;
        _expanded = false;
        _tips.Restore();
        SyncPeriodControl(false);
        _periodFill = null;
        for (int i = _moves.Count - 1; i >= 0; --i) _moves[i].Restore();
        foreach (var order in _childOrders)
        {
            if (order.Key == null) continue;
            for (int i = 0; i < order.Value.Length; ++i)
                if (order.Value[i] != null && order.Value[i].parent == order.Key) order.Value[i].SetSiblingIndex(i);
        }
        _moves.Clear();
        _childOrders.Clear();
        if (_switchPositionLocalizer != null) _switchPositionLocalizer.enabled = _switchPositionWasEnabled;
        _switchPositionLocalizer = null;
        _columnsZh = null;
        foreach (var (node, active) in _hidden) if (node != null) node.SetActive(active);
        _hidden.Clear();
        foreach (var (graphic, color) in _tints) if (graphic != null) graphic.color = color;
        _tints.Clear();
        if (_hadAmountUnit && _window.inputCargoBytesUnitText != null && _window.inputCargoBytesRect != null)
        {
            _window.inputCargoBytesUnitText.text = _nativeAmountUnit;
            _window.inputCargoBytesRect.anchoredPosition = new Vector2(-Mathf.Round(_window.inputCargoBytesUnitText.preferredWidth), 0);
        }
        _hadAmountUnit = false;
        if (_windowRect != null && Math.Abs(_windowRect.sizeDelta.y - _appliedHeight) <= .01f)
            _windowRect.sizeDelta = new Vector2(_windowRect.sizeDelta.x, _nativeHeight);
        _appliedHeight = 0;
        if (_root != null) _root.gameObject.SetActive(false);
    }

    public void Dispose()
    {
        Restore();
        if (_root != null) Object.Destroy(_root.gameObject);
    }
}

/// <summary>The selectable name/price card opens or clears the same native filter as the icon.</summary>
internal sealed class MonitorExchangeFilterHit : MonoBehaviour, IPointerClickHandler
{
    internal UIMonitorWindow Window;
    public void OnPointerClick(PointerEventData data)
    {
        if (Window == null || !Window.monitorAvailable) return;
        if (data.button == PointerEventData.InputButton.Left) Window.OnCargoFilterSelectButtonClick(0);
        else if (data.button == PointerEventData.InputButton.Right) Window.OnCargoFilterSelectButtonRightClick(0);
    }
}
