using System;
using System.Collections.Generic;
using BlueprintPlus.Features;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static BlueprintPlus.UI.Loc;
using static BlueprintPlus.UI.QuickBlueprintLayout;
using Quick = BlueprintPlus.Features.QuickBlueprintFeature;
using Shelf = BlueprintPlus.Features.QuickBlueprintShelf;

namespace BlueprintPlus.UI;

/// <summary>A modeless companion that handles unclaimed Esc separately from vanilla function windows.</summary>
internal sealed class QuickBlueprintWindow : ManualBehaviour
{
    internal static readonly Color Ink = new Color32(230, 237, 243, 255), Sky = new Color32(162, 222, 250, 255),
        Gold = new Color32(255, 201, 120, 255), Inset = new Color32(26, 39, 51, 244),
        ButtonBlue = new Color32(48, 69, 85, 245), Muted = new Color32(159, 183, 200, 255),
        InUseRim = new Color32(198, 247, 255, 255), InUseBadge = new Color32(18, 100, 148, 250);
    private readonly QuickBlueprintSlot[] _slots = new QuickBlueprintSlot[Shelf.MaxSlots];
    private readonly List<RaycastResult> _hits = new();
    private readonly List<Text> _labels = new();
    private RectTransform _root, _layer, _dragBounds, _menu, _pickBar;
    private RectTransform _cardsViewport, _cards, _cardTrack;
    private ScrollRect _cardScroll;
    private Scrollbar _cardScrollbar;
    private const int CardClipPad = 2;
    private int _width = DefaultWidth, _columns = Shelf.DefaultColumns;
    private int _desiredHeight = MinimumHeight, _contentHeight = SlotH;
    private int CardAreaWidth => _width - 2 * (Side - CardClipPad);
    private bool _showPickBar;
    private Vector2 _canvas, _last, _travel;
    private Font _native, _font;
    private UIGame _game;
    private Text _title, _pickText, _removeLabel, _rebindLabel, _cancelLabel;
    private Button _gear;
    private UIButton _pinTip, _gearTip;
    private QuickBlueprintSettingsWindow _settings;
    private bool _settingsFailed;
    private PointerEventData _pointer;
    private int _language, _revision, _menuIndex = -1, _dragIndex = -1;
    private string _activeBlueprint;

    internal static QuickBlueprintWindow Create(UIGame game)
    {
        var root = BatchSettingsWindow.CloneFrame(game, "BlueprintPlus.QuickBlueprintWindow", Quick.Close, out Font native);
        try
        {
            var wnd = root.gameObject.AddComponent<QuickBlueprintWindow>();
            wnd._root = root;
            wnd._game = game;
            wnd._layer = (RectTransform)root.parent;
            wnd._native = native;
            wnd._font = native;
            root.pivot = new Vector2(0.5f, 1f);
            var drag = root.GetComponent<UIWindowDrag>();
            // Clamp the draggable header against the guaranteed one-row frame,
            // not against the height of the section that can scroll.
            drag.refTrans = wnd._dragBounds = UiKit.Rect("QuickDragBounds", root, 0, 0, DefaultWidth, MinimumHeight);
            drag.hasPopupAudio = false;
            wnd.Build();
            wnd._Create();
            wnd._Init(game.gameData);
            if (!wnd.inited) throw new InvalidOperationException("Quick window initialization failed");
            return wnd;
        }
        catch { Destroy(root.gameObject); throw; }
    }

    private void Build()
    {
        // Keep the PF title baseline but not the inserter title's emissive material.
        // Removing BaseMeshEffect alone still left the whole caption glowing white.
        _title = Label(_root, "QuickTitle", 36, 22, 348, 28, 16, Ink, false, TextAnchor.MiddleLeft);
        _title.resizeTextForBestFit = false;

        var pin = Control(_root, "QuickPin", 121, PinTop, PinSize, PinSize, Color.clear, Quick.TogglePin);
        pin.transition = Selectable.Transition.None;
        var tack = UiKit.Rect("tack", pin.transform, 1, -1, 20, 20).gameObject.AddComponent<PinArt>();
        tack.raycastTarget = false;
        tack.rectTransform.anchorMin = tack.rectTransform.anchorMax = tack.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        tack.rectTransform.anchoredPosition = Vector2.zero;
        _pinTip = Hint(pin.gameObject);
        _pinTip.button = pin;
        Color ordinary = new Color(1f, 1f, 1f, 0.53f);
        _pinTip.transitions = new[] { new UIButton.Transition
        {
            target = tack,
            normalColor = ordinary,
            mouseoverColor = Color.Lerp(ordinary, Color.white, 0.18f),
            pressedColor = Color.Lerp(ordinary, Color.white, 0.28f),
            disabledColor = new Color(1f, 1f, 1f, ordinary.a * 0.46f),
            highlightColorOverride = new Color(1f, 0.78f, 0.38f, 1f),
            damp = 0.45f,
            mouseoverSize = 1f,
            pressedSize = 1f,
            highlightSizeMultiplier = 1f,
        } };
        BuildGear();
        BuildCardViewport();
        _pickBar = UiKit.Rect("QuickPickBar", _root, 0, 0, 0, PickBar);
        _pickText = Label(_pickBar, "Selection", Side, 0, 100, 27, 13, Sky, false, TextAnchor.MiddleLeft);
        // BestFit, not Shorten: narrow shelves keep full words instead of pre-truncating them.
        _pickText.resizeTextMinSize = 10;
        var cancel = Control(_pickBar, "QuickCancel", 0, 0, 60, 27, ButtonBlue, Quick.CancelPick);
        _cancelLabel = Label(cancel.transform, "label", 2, 0, 56, 27, 14, Ink);
        _menu = Fill(_root, "QuickMenu", 0, 0, 142, 70, new Color32(12, 22, 31, 255), true).rectTransform;
        var rebind = Control(_menu, "QuickRebind", 3, 3, 136, 31, ButtonBlue, () => Quick.BeginPick(_menuIndex));
        _rebindLabel = Label(rebind.transform, "label", 10, 0, 121, 31, 14, Ink, false, TextAnchor.MiddleLeft);
        var remove = Control(_menu, "QuickRemove", 3, 36, 136, 31, Inset, Remove);
        _removeLabel = Label(remove.transform, "label", 10, 0, 121, 31, 14, Gold, false, TextAnchor.MiddleLeft);
        _menu.gameObject.SetActive(false);
    }

    private void BuildGear()
    {
        _gear = Control(_root, "QuickSettingsGear", 153, GearTop, GearSize, GearSize, Color.clear, ToggleSettings);
        _gear.transition = Selectable.Transition.None;
        var warnings = UIRoot.instance.optionWindow?.buildingWarnButtons;
        var sprite = warnings is { Length: >= 4 } && warnings[3]
            ? warnings[3].transform.Find("image")?.GetComponent<Image>()?.sprite : null;
        var icon = UiKit.Rect("gear", _gear.transform, 0, 0, GearSize, GearSize);
        Graphic art;
        if (sprite)
        {
            var image = icon.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
            art = image;
        }
        else art = icon.gameObject.AddComponent<GearArt>();
        art.raycastTarget = false;
        art.color = new Color(1, 1, 1, .17f);
        _gearTip = Hint(_gear.gameObject);
        _gearTip.button = _gear;
        _gearTip.transitions = new[] { new UIButton.Transition
        {
            target = art, normalColor = art.color, mouseoverColor = new Color(1, 1, 1, .67f),
            pressedColor = new Color(1, 1, 1, .5f), disabledColor = new Color(1, 1, 1, .12f),
            highlightColorOverride = new Color(1, 1, 1, .55f), damp = .45f,
            mouseoverSize = 1, pressedSize = 1, highlightSizeMultiplier = 1
        } };
    }

    private bool SettingsOpen => _settings != null && _settings.active;

    private void ToggleSettings()
    {
        if (CloseSettings() || Quick.Picking >= 0 || _settingsFailed) return;
        try
        {
            DismissMenu();
            EndDrag();
            _settings ??= QuickBlueprintSettingsWindow.Create(_game, SettingsClosed, Quick.ConfigureLayout);
            var (rows, columns, displayRows) = Shelf.Layout;
            _settings.Show(_root, rows, columns, displayRows);
            _gearTip.highlighted = SettingsOpen;
            _gearTip.RefreshTransitionsImmediately();
            Raise();
        }
        catch (Exception e)
        {
            _settingsFailed = true;
            CloseSettings();
            _gear.interactable = false;
            BlueprintPlusPlugin.Log?.LogWarning("Quick blueprint layout settings unavailable: " + e.Message);
        }
    }

    private void SettingsClosed()
    {
        if (!_gearTip) return;
        _gearTip.highlighted = false;
        _gearTip.RefreshTransitionsImmediately();
    }

    internal bool CloseSettings()
    {
        if (!SettingsOpen) return false;
        _settings._Close();
        return true;
    }

    internal bool SettingsCovers(Vector2 point) => SettingsOpen && _settings.Covers(point);

    private void BuildCardViewport()
    {
        _cardsViewport = Fill(_root, "QuickCardViewport", Side - CardClipPad, Top - CardClipPad,
            CardAreaWidth, SlotH + 2 * CardClipPad, Color.white, true).rectTransform;
        // The native card background and text use game materials that honor the
        // browser's stencil mask, but do not clip partially visible cards with
        // RectMask2D alone. Keep the native materials and use both: the invisible
        // stencil clips pixels, while RectMask2D culls off-screen cards.
        _cardsViewport.gameObject.AddComponent<Mask>().showMaskGraphic = false;
        _cardsViewport.gameObject.AddComponent<RectMask2D>();
        _cards = UiKit.Rect("QuickCardContent", _cardsViewport, 0, 0, CardAreaWidth, SlotH + 2 * CardClipPad);
        _cardScroll = _cardsViewport.gameObject.AddComponent<ScrollRect>();
        _cardScroll.viewport = _cardsViewport;
        _cardScroll.content = _cards;
        _cardScroll.horizontal = _cardScroll.vertical = _cardScroll.inertia = false;
        _cardScroll.movementType = ScrollRect.MovementType.Clamped;
        _cardScroll.scrollSensitivity = PitchY / 3f;
        _cardScroll.onValueChanged.AddListener(_ => DismissMenu());

        var track = Fill(_root, "QuickCardScrollbar", _width - 25, Top, 5, SlotH, Inset, true);
        _cardTrack = track.rectTransform;
        var area = UiKit.Rect("sliding-area", _cardTrack, 0, 0, 0, 0);
        area.anchorMin = Vector2.zero;
        area.anchorMax = Vector2.one;
        area.offsetMin = new Vector2(0.5f, 1f);
        area.offsetMax = -area.offsetMin;
        var handle = Fill(area, "handle", 0, 0, 0, 0, Muted, true);
        _cardScrollbar = track.gameObject.AddComponent<Scrollbar>();
        _cardScrollbar.handleRect = handle.rectTransform;
        _cardScrollbar.targetGraphic = handle;
        _cardScrollbar.direction = Scrollbar.Direction.BottomToTop;
        _cardScrollbar.navigation = new Navigation { mode = Navigation.Mode.None };
        _cardTrack.gameObject.SetActive(false);
    }

    internal void UpdatePin()
    {
        // Preserve the pin shape and keep the gold state even while hovering.
        _pinTip.highlighted = Quick.Pinned;
        _pinTip.RefreshTransitionsImmediately();
        _pinTip.tips.tipTitle = Quick.Pinned ? L("取消置顶", "Unpin") : L("置顶", "Pin window");
        _pinTip.tips.tipText = Quick.Pinned
            ? L("置顶时，Esc 不关闭快速蓝图库。", "Esc leaves the Quick Blueprint Library open while pinned.")
            : L("未置顶时，Esc 可关闭快速蓝图库。", "Esc can close the Quick Blueprint Library while unpinned.");
        _pinTip.tips.corner = Quick.Position.y < 0.5f ? 8 : 2;
    }

    internal void Refresh(int layoutBaseRevision = -1)
    {
        DismissMenu();
        EndDrag();
        _activeBlueprint = Quick.ActiveRelative();
        int language = Localization.CurrentLanguageLCID;
        // Slider changes only reposition existing slots. Don't reread up to a
        // hundred blueprint headers unless the bindings or language changed.
        bool layoutOnly = layoutBaseRevision >= 0 && layoutBaseRevision == _revision && _language == language;
        _language = language;
        _revision = Shelf.Revision;
        _font = Chinese ? Resources.Load<Font>("UI/Fonts/FZCDXJW") ?? _native : _native;
        // Only our own labels use this font. The cloned blueprint card and its
        // thumbnail text must carry the browser prefab's exact styling.
        foreach (var label in _labels) label.font = _font;
        var (rows, columns, displayRows) = Shelf.Layout;
        int count = rows * columns;
        bool picking = Quick.Picking >= 0;
        (_width, _desiredHeight) = QuickBlueprintLayout.Size(columns, displayRows, picking);
        if (_columns != columns) _cards.anchoredPosition = Vector2.zero;
        _columns = columns;
        _contentHeight = CardHeight(rows);
        _showPickBar = picking;
        _title.font = _game.blueprintBrowser.fileItemPrefab.shortText.font ?? _font;
        PlaceHeader();
        _dragBounds.sizeDelta = new Vector2(_width, MinimumHeight);
        _gear.interactable = !picking && !_settingsFailed;
        _cancelLabel.text = L("取消", "Cancel");
        _rebindLabel.text = L("重新绑定", "Rebind");
        _removeLabel.text = L("移除快捷项", "Remove shortcut");
        UpdatePin();
        _pickBar.gameObject.SetActive(picking);
        if (picking)
        {
            int slot = Quick.Picking + 1;
            _pickText.rectTransform.sizeDelta = new Vector2(Mathf.Max(80, _width - 2 * Side - 70), 27);
            At(_cancelLabel.transform.parent, _width - Side - 60, 0);
            string hint = _width >= 420
                ? L($"第 {slot} 格 · 点击蓝图库中的蓝图，或拖到格位",
                    $"Slot {slot} · Click a library blueprint, or drag one onto a slot")
                : L($"第 {slot} 格 · 点蓝图或拖到格位", $"Slot {slot} · Click or drag a blueprint");
            _pickText.text = hint;
        }
        float left = (_width - CardWidth(columns)) * .5f - (Side - CardClipPad);
        for (int i = 0; i < _slots.Length; i++)
        {
            if (i >= count)
            {
                if (_slots[i] != null) _slots[i].gameObject.SetActive(false);
                continue;
            }
            float x = left + i % columns * PitchX, y = CardClipPad + i / columns * PitchY;
            bool shown = _slots[i] && _slots[i].gameObject.activeSelf;
            if (_slots[i] == null)
            {
                var bg = Fill(_cards, "QuickSlot-" + i, x, y, SlotW, SlotH, Inset, true);
                _slots[i] = bg.gameObject.AddComponent<QuickBlueprintSlot>();
                _slots[i].Init(this, i, _game.blueprintBrowser.fileItemPrefab);
            }
            else At(_slots[i], x, y);
            _slots[i].gameObject.SetActive(true);
            if (!layoutOnly || !shown) _slots[i].Display(Shelf.Get(i), false);
        }
        Place();
        ApplyActiveHighlight();
        if (SettingsOpen) _settings.Sync(rows, columns, displayRows);
    }

    private void PlaceHeader()
    {
        const int titleLeft = 36, titlePinGap = 5;
        float pinLimit = _width - HeaderRight - GearSize - GearGap - PinSize;
        string title = L("快速蓝图库", "Quick Blueprint Library");
        _title.rectTransform.sizeDelta = new Vector2(pinLimit - titleLeft - titlePinGap, 28);
        _title.fontSize = 16;
        _title.text = title;
        if (_title.preferredWidth > _title.rectTransform.rect.width)
        {
            _title.fontSize = Mathf.Clamp(Mathf.FloorToInt(16 * _title.rectTransform.rect.width / _title.preferredWidth), 11, 16);
            Shorten(_title, title);
        }
        float pinLeft = Mathf.Clamp(titleLeft + Mathf.Ceil(_title.preferredWidth) + titlePinGap, 121, pinLimit);
        At(_pinTip, pinLeft, PinTop);
        At(_gear, pinLeft + PinSize + GearGap, GearTop);
        _gearTip.tips.tipTitle = L("布局设置", "Layout settings");
        _gearTip.tips.tipText = L("调整行数、列数和窗口显示行数。", "Set rows, columns, and how many rows the window shows.");
    }

    internal void Sync()
    {
        if (_revision != Shelf.Revision || _language != Localization.CurrentLanguageLCID) Quick.Refresh();
        string active = Quick.ActiveRelative();
        if (!string.Equals(_activeBlueprint, active, StringComparison.OrdinalIgnoreCase))
        {
            _activeBlueprint = active;
            ApplyActiveHighlight();
        }
        if (_menuIndex >= 0 && (VFInput.escape || UIMessageBox.TopMessage() != null ||
            ((Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) && !Inside(_menu, Input.mousePosition)))) DismissMenu();
        if (_dragIndex >= 0 && UIMessageBox.TopMessage() != null) EndDrag();
    }

    private void ApplyActiveHighlight()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] == null) continue;
            string relative = Shelf.Get(i);
            _slots[i].SetInUse(!string.IsNullOrEmpty(_activeBlueprint) && !string.IsNullOrEmpty(relative) &&
                string.Equals(relative, _activeBlueprint, StringComparison.OrdinalIgnoreCase));
        }
    }

    // The pivot is the top edge. A row change can only change the part below it.
    internal void Place()
    {
        _canvas = _layer.rect.size;
        if (_canvas.x < 1 || _canvas.y < 1) return;
        var (scale, tx, ty) = AnchorRange(_canvas.x, _canvas.y, _width);
        Vector2 position = Quick.Position;
        if (Quick.HasLegacyPosition)
        {
            var (_, oldTx, oldTy) = Fit(_canvas.x, _canvas.y, DefaultWidth,
                Top + CardHeight(Shelf.Layout.rows) + Side + (_showPickBar ? PickBar : 0));
            position = new Vector2(tx > 0 ? Mathf.Clamp01(0.5f + (position.x - 0.5f) * oldTx / tx) : position.x,
                NormalizeTop((1f - position.y) * oldTy, ty, position.y));
            Quick.Remember(position);
        }
        _root.localScale = Vector3.one * scale;
        _travel = new Vector2(tx, ty);
        float topGap = (1f - position.y) * ty;
        _last = _root.anchoredPosition = new Vector2((position.x - 0.5f) * tx, _canvas.y * 0.5f - topGap);
        LayoutBelow(topGap);
    }

    private void LayoutBelow(float topGap)
    {
        var (height, cardHeight) = ExtendBelow(_canvas.y, _root.localScale.y, topGap, _desiredHeight, _showPickBar);
        float overflow = Mathf.Max(0, _contentHeight - cardHeight);
        _root.sizeDelta = new Vector2(_width, height);
        _cardsViewport.sizeDelta = new Vector2(CardAreaWidth, cardHeight + 2 * CardClipPad);
        _cards.sizeDelta = new Vector2(CardAreaWidth, _contentHeight + 2 * CardClipPad);
        _cards.anchoredPosition = new Vector2(0, Mathf.Clamp(_cards.anchoredPosition.y, 0, overflow));
        _cardTrack.sizeDelta = new Vector2(5, cardHeight);
        At(_cardTrack, _width - 25, Top);
        bool scrollable = overflow > 0.001f;
        _cardScroll.vertical = scrollable;
        // DSP's ScrollRect subscribes to the bar only if vertical is already
        // true when it receives the reference. Flipping vertical alone is not enough.
        var bar = scrollable ? _cardScrollbar : null;
        if (_cardScroll.verticalScrollbar != bar) _cardScroll.verticalScrollbar = bar;
        _cardTrack.gameObject.SetActive(scrollable);
        if (_showPickBar) UiKit.PlaceTopLeft(_pickBar, 0, -(height - 59), _width, PickBar);
    }

    internal void Reveal(int index)
    {
        if (!_cardScroll.vertical || index < 0 || index >= Shelf.Capacity) return;
        _cardScroll.StopMovement();
        float view = _cardsViewport.rect.height - 2 * CardClipPad;
        _cards.anchoredPosition = new Vector2(0, RevealRow(index / _columns, _cards.anchoredPosition.y, view, _contentHeight));
    }

    private void LateUpdate()
    {
        if (!active || !_layer) return;
        if (_layer.rect.size != _canvas) Place();
        else if (_root.anchoredPosition != _last)
        {
            float top = _canvas.y * 0.5f, halfW = _travel.x * 0.5f;
            Vector2 dragged = _root.anchoredPosition;
            _last = _root.anchoredPosition = new Vector2(Mathf.Clamp(dragged.x, -halfW, halfW),
                Mathf.Clamp(dragged.y, top - _travel.y, top));
            float topGap = top - _last.y;
            Quick.Remember(new Vector2(_travel.x > 0 ? _last.x / _travel.x + 0.5f : Quick.Position.x,
                NormalizeTop(topGap, _travel.y, Quick.Position.y)));
            LayoutBelow(topGap);
        }
        if ((Quick.Pinned || Quick.Picking >= 0 || SettingsOpen) && UIMessageBox.TopMessage() == null &&
            !_game.itemPicker.active && !_game.recipePicker.active && !_game.signalPicker.active && !_game.signalTagPicker.active) Raise();
    }

    internal void Raise()
    {
        if (SettingsOpen)
        {
            _settings.Raise();
            if (_root.GetSiblingIndex() != _layer.childCount - 2) _root.SetSiblingIndex(_layer.childCount - 2);
        }
        else if (_root.GetSiblingIndex() != _layer.childCount - 1) _root.SetAsLastSibling();
    }

    private static bool Inside(RectTransform rt, Vector2 point) =>
        RectTransformUtility.RectangleContainsScreenPoint(rt, point, UIRoot.instance.overlayCanvas.worldCamera);

    internal bool Hit(Vector2 point, out int slot)
    {
        slot = -1;
        if (!Inside(_root, point) || EventSystem.current == null) return false;
        // Raycast only while receiving a browser drag/press; a covered cell must never win.
        _pointer ??= new PointerEventData(EventSystem.current);
        _pointer.Reset();
        _pointer.position = point;
        EventSystem.current.RaycastAll(_pointer, _hits);
        var first = _hits.Count > 0 ? _hits[0].gameObject : null;
        _hits.Clear();
        if (!first || !first.transform.IsChildOf(_root)) return false;
        var target = first.GetComponent<QuickBlueprintSlot>();
        if (target) slot = target.Index;
        return true;
    }

    internal void MarkInvalid(int index)
    {
        if ((uint)index < Shelf.Capacity && _slots[index]) _slots[index].Display(Shelf.Get(index), true);
    }

    internal void ShowMenu(int index)
    {
        _menuIndex = index;
        var slot = (RectTransform)_slots[index].transform;
        Vector3 corner = _root.InverseTransformPoint(slot.TransformPoint(Vector3.zero));
        float left = corner.x - _root.rect.xMin;
        float x = left + PitchX;
        if (x + _menu.sizeDelta.x > _root.sizeDelta.x - Side) x = left - _menu.sizeDelta.x - 6;
        float y = Mathf.Clamp(_root.rect.yMax - corner.y + 47, Top, _root.sizeDelta.y - Side - _menu.sizeDelta.y);
        _menu.anchoredPosition = new Vector2(Mathf.Max(16,x), -y);
        _menu.SetAsLastSibling();
        _menu.gameObject.SetActive(true);
    }

    internal bool DismissMenu()
    {
        if (_menuIndex < 0) return false;
        _menuIndex = -1;
        _menu.gameObject.SetActive(false);
        return true;
    }

    private void Remove()
    {
        if (Quick.Interactive && _revision == Shelf.Revision && _menuIndex >= 0 && Shelf.Set(_menuIndex, null)) Quick.Refresh();
        else DismissMenu();
    }

    internal void BeginDrag(int index)
    {
        Quick.ResetClicks();
        if (!Quick.Interactive || Quick.Picking >= 0 || Shelf.Get(index) == null || _menuIndex >= 0) return;
        _dragIndex = index;
        _slots[index].Fade(true);
    }

    internal void Drop(int index, GameObject origin)
    {
        if (_dragIndex >= 0 && origin == _slots[_dragIndex].gameObject && Quick.Interactive && _revision == Shelf.Revision &&
            Shelf.Swap(_dragIndex, index)) Quick.Refresh();
        EndDrag();
    }

    internal void EndDrag()
    {
        if (_dragIndex >= 0 && _slots[_dragIndex]) _slots[_dragIndex].Fade(false);
        _dragIndex = -1;
    }

    private void OnDisable() { CloseSettings(); EndDrag(); DismissMenu(); Quick.ResetClicks(); }

    private void OnDestroy()
    {
        if (_settings != null) _settings._Destroy();
        _settings = null;
    }

    private static void At(Component c, float x, float y) => ((RectTransform)c.transform).anchoredPosition = new Vector2(x, -y);

    internal static Image Fill(Transform parent, string name, float x, float y, float w, float h, Color color, bool target = false)
    {
        var image = UiKit.Rect(name, parent, x, -y, w, h).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = target;
        return image;
    }

    internal Text Label(Transform parent, string name, float x, float y, float w, float h, int size, Color color,
        bool bold = false, TextAnchor anchor = TextAnchor.MiddleCenter)
    {
        var text = UiKit.Rect(name, parent, x, -y, w, h).gameObject.AddComponent<Text>();
        text.raycastTarget = text.supportRichText = false;
        text.font = _font;
        text.fontSize = size;
        text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        text.color = color;
        text.alignment = anchor;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextMinSize = Math.Min(11,size);
        text.resizeTextMaxSize = size;
        text.resizeTextForBestFit = true;
        _labels.Add(text);
        return text;
    }

    internal static void Shorten(Text text, string value)
    {
        value = value.Replace('\r', ' ').Replace('\n', ' ');
        float width = text.rectTransform.sizeDelta.x - 2;
        int length = Math.Min(48, value.Length);
        do
        {
            if (length > 0 && char.IsHighSurrogate(value[length-1])) length--;
            text.text = length == value.Length ? value : value.Substring(0,length) + "…";
        } while (length-- > 0 && text.preferredWidth > width);
    }

    private static Button Control(Transform parent, string name, float x, float y, float w, float h, Color color, Action click)
    {
        var image = Fill(parent, name, x, y, w, h, color, true);
        var button = image.gameObject.AddComponent<Button>();
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.targetGraphic = image;
        var colors = button.colors;
        colors.colorMultiplier = 1.12f;
        colors.normalColor = colors.selectedColor = new Color(.893f,.893f,.893f);
        colors.highlightedColor = Color.white;
        colors.pressedColor = new Color(.82f,.82f,.82f);
        colors.fadeDuration = .08f;
        button.colors = colors;
        button.onClick.AddListener(() => { if (Quick.Interactive) { Quick.ResetClicks(); click(); } });
        return button;
    }

    internal static UIButton Hint(GameObject obj)
    {
        var tip = obj.AddComponent<UIButton>();
        tip.transitions = Array.Empty<UIButton.Transition>();
        tip.tips = new UIButton.TipSettings { topLevel = true, type = UIButton.ItemTipType.None, delay = .3f, corner = 2 };
        return tip;
    }

    // Only used when a game update has moved or removed the native gear sprite.
    private sealed class GearArt : MaskableGraphic
    {
        public override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            const int steps = 48;
            for (int i = 0; i < steps; i++)
            {
                float angle = (i / (float)steps - .25f) * 2 * Mathf.PI;
                Vector2 radial = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float outer = i % 6 is 1 or 2 or 3 or 4 ? 9 : 7;
                vh.AddVert(radial * outer, color, Vector2.zero);
                vh.AddVert(radial * (outer - 1.35f), color, Vector2.zero);
                vh.AddVert(radial * 3.5f, color, Vector2.zero);
                vh.AddVert(radial * 2.25f, color, Vector2.zero);
                int k = i * 4, n = ((i + 1) % steps) * 4;
                vh.AddTriangle(k, n, k+1); vh.AddTriangle(k+1, n, n+1);
                vh.AddTriangle(k+2, n+2, k+3); vh.AddTriangle(k+3, n+2, n+3);
            }
        }
    }

    private sealed class PinArt : MaskableGraphic
    {
        public override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            void Add(float x, float y) => vh.AddVert(new Vector3(x,y,0),color,Vector2.zero);
            void Bar(float width, float bottom, float top)
            {
                int k = vh.currentVertCount;
                Add(-width,bottom); Add(-width,top); Add(width,top); Add(width,bottom);
                vh.AddTriangle(k,k+1,k+2); vh.AddTriangle(k,k+2,k+3);
            }
            Bar(6,4.6f,7.2f); Bar(3,-.2f,5); Bar(5,-2.6f,.2f);
            int i = vh.currentVertCount;
            Add(-1.1f,-2.4f); Add(1.1f,-2.4f); Add(0,-8.4f);
            vh.AddTriangle(i,i+1,i+2);
        }
    }
}
