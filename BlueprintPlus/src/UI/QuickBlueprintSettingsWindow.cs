using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using static BlueprintPlus.UI.Loc;

namespace BlueprintPlus.UI;

/// <summary>Modeless layout controls; opening, syncing and closing never write shelf settings.</summary>
internal sealed class QuickBlueprintSettingsWindow : ManualBehaviour
{
    private const float Width = 460f, Height = 254f, Side = 29f, Margin = 10f, Gap = 12f;
    private const float FirstRow = 79f, RowPitch = 39f, SliderX = 159f, SliderWidth = 276f, SliderHeight = 20f;
    private const float OwnerHeader = 56f;
    private const int MinValue = 1, MaxValue = 10;
    private static readonly Color Ink = new Color32(230, 237, 243, 255), Divider = new Color32(100, 114, 130, 255);

    private readonly Slider[] _sliders = new Slider[3];
    private readonly Text[] _captions = new Text[3], _numbers = new Text[3];
    private readonly int[] _values = new int[3];
    private RectTransform _root, _layer;
    private Rect _canvas;
    private Vector2 _lastPosition;
    private Font _nativeFont;
    private Text _title, _scrollHint, _saveHint;
    private Action _closed;
    private Action<int, int, int> _change;
    private int _language = -1;

    internal static QuickBlueprintSettingsWindow Create(UIGame game, Action closed, Action<int, int, int> change)
    {
        Slider template = UIRoot.instance?.optionWindow?.audioVolumeComp;
        if (!template || !template.handleRect)
            throw new InvalidOperationException("Missing native audio slider template for Quick Blueprint settings.");

        QuickBlueprintSettingsWindow window = null;
        var root = BatchSettingsWindow.CloneFrame(game, "BlueprintPlus.QuickBlueprintSettingsWindow",
            () => { if (window) window._Close(); }, out Font font);
        try
        {
            window = root.gameObject.AddComponent<QuickBlueprintSettingsWindow>();
            window._root = root;
            window._layer = (RectTransform)root.parent;
            window._nativeFont = font;
            window._closed = closed;
            window._change = change;
            root.sizeDelta = new Vector2(Width, Height);
            root.GetComponent<UIWindowDrag>().hasPopupAudio = false;
            window.Build(template);
            window._Create();
            window._Init(game.gameData);
            if (!window.inited) throw new InvalidOperationException("Quick Blueprint settings initialization failed.");
            return window;
        }
        catch
        {
            if (window && window.created) window._Destroy();
            else Destroy(root.gameObject);
            throw;
        }
    }

    internal void Show(RectTransform owner, int rows, int columns, int displayRows)
    {
        Sync(rows, columns, displayRows);
        Place(owner);
        _Open();
        Raise();
    }

    internal void Sync(int rows, int columns, int displayRows)
    {
        RefreshLanguage();
        SetValue(0, rows);
        SetValue(1, columns);
        SetValue(2, displayRows);
    }

    internal bool Covers(Vector2 screenPoint) => active && gameObject.activeInHierarchy &&
        RectTransformUtility.RectangleContainsScreenPoint(_root, screenPoint, UIRoot.instance?.overlayCanvas?.worldCamera);

    internal void Raise()
    {
        if (active && _root.GetSiblingIndex() != _layer.childCount - 1) _root.SetAsLastSibling();
    }

    // GameLibs declares this virtual public. The original protected method uses the same slot.
    public override void _OnClose() => _closed?.Invoke();

    private void Build(Slider template)
    {
        _title = Label("QuickSettingsTitle", 36, 22, Width - 120, 28, 16, Ink);
        AddSlider(template, 0, "QuickRowsSlider", "QuickRowsLabel");
        AddSlider(template, 1, "QuickColumnsSlider", "QuickColumnsLabel");
        AddSlider(template, 2, "QuickDisplayRowsSlider", "QuickDisplayRowsLabel");
        var divider = UiKit.Rect("QuickSettingsDivider", _root, Side, -181, Width - 2 * Side, 1).gameObject.AddComponent<Image>();
        divider.color = Divider;
        divider.raycastTarget = false;
        _scrollHint = Label("QuickSettingsScrollHint", Side, 193, Width - 2 * Side, 20, 13, Ink);
        _saveHint = Label("QuickSettingsSaveHint", Side, 216, Width - 2 * Side, 20, 13, Ink);
    }

    private Text Label(string name, float x, float y, float w, float h, int size, Color ink)
    {
        var text = UiKit.Rect(name, _root, x, -y, w, h).gameObject.AddComponent<Text>();
        text.font = _nativeFont;
        text.fontSize = size;
        text.color = ink;
        text.alignment = TextAnchor.MiddleLeft;
        text.supportRichText = false;
        text.raycastTarget = false;
        return text;
    }

    private void AddSlider(Slider template, int index, string name, string captionName)
    {
        float center = FirstRow + RowPitch * index;
        _captions[index] = Label(captionName, Side, center - 13, SliderX - Side - 4, 26, 15, Ink);

        // The frame is inactive. Strip copied behaviors before they can register or run.
        var slider = Instantiate(template, _root, false);
        slider.gameObject.name = name;
        slider.onValueChanged = new Slider.SliderEvent(); // Remove both persistent and runtime listeners.
        foreach (var behaviour in slider.GetComponentsInChildren<MonoBehaviour>(true))
            if (behaviour && behaviour != slider && !(behaviour is Graphic) && !(behaviour is BaseMeshEffect)) DestroyImmediate(behaviour);
        var rect = (RectTransform)slider.transform;
        UiKit.PlaceTopLeft(rect, SliderX, -(center - SliderHeight * 0.5f), SliderWidth, SliderHeight);
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        slider.navigation = new Navigation { mode = Navigation.Mode.None };
        slider.interactable = true;
        slider.wholeNumbers = true;
        slider.minValue = MinValue;
        slider.maxValue = MaxValue;

        var background = rect.Find("Background")?.GetComponent<Image>();
        if (background) background.color = new Color(0.5f, 0.5f, 0.5f, 0.5f);
        var fill = slider.fillRect?.GetComponent<Image>();
        if (fill) fill.color = new Color(1f, 1f, 1f, 0.28f);
        var handle = slider.handleRect;
        handle.sizeDelta = new Vector2(24f, handle.sizeDelta.y);
        var number = handle.Find("Text")?.GetComponent<Text>();
        if (!number)
        {
            var label = new GameObject("Text", typeof(RectTransform));
            var labelRect = (RectTransform)label.transform;
            labelRect.SetParent(handle, false);
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
            number = label.AddComponent<Text>();
            number.font = _nativeFont;
        }
        number.fontSize = 13;
        number.alignment = TextAnchor.MiddleCenter;
        number.resizeTextForBestFit = false;
        number.raycastTarget = false;
        number.gameObject.SetActive(true);
        _numbers[index] = number;
        _sliders[index] = slider;
        slider.onValueChanged.AddListener(value => SliderChanged(index, Mathf.RoundToInt(value)));
        slider.gameObject.SetActive(true);
    }

    private void SetValue(int index, int value)
    {
        value = Mathf.Clamp(value, MinValue, MaxValue);
        _sliders[index].SetValueWithoutNotify(value);
        if (_values[index] == value) return;
        _values[index] = value;
        _numbers[index].text = value.ToString(CultureInfo.InvariantCulture);
    }

    private void SliderChanged(int index, int value)
    {
        value = Mathf.Clamp(value, MinValue, MaxValue);
        if (!active || !gameObject.activeInHierarchy || _values[index] == value) return;
        SetValue(index, value);
        _change?.Invoke(_values[0], _values[1], _values[2]);
    }

    private void RefreshLanguage()
    {
        int language = Localization.CurrentLanguageLCID;
        if (_language == language) return;
        _language = language;
        Font font = Chinese ? Resources.Load<Font>("UI/Fonts/FZCDXJW") ?? _nativeFont : _nativeFont;
        _title.font = _scrollHint.font = _saveHint.font = font;
        foreach (var caption in _captions) caption.font = font;
        _title.text = L("快速蓝图库设置", "Quick Blueprint Library Settings");
        _captions[0].text = L("行数", "Rows");
        _captions[1].text = L("列数", "Columns");
        _captions[2].text = L("窗口显示行数", "Visible rows");
        _scrollHint.text = L("行数超出窗口显示行数时，滚动查看其余卡片。", "Scroll to see any rows that don't fit in the window.");
        bool saveBacked = BlueprintPlus.Core.DspCoreBridge.QuickSaveRegistered;
        _saveHint.text = saveBacked
            ? L("三个滑块均为 1～10，调整即时生效，随存档保存。", "All sliders: 1–10. Changes apply immediately and save with the game.")
            : L("滑块 1～10 即时生效；未接入 DSPCore，仅本局有效。", "Sliders 1–10 apply now; session only (no DSPCore).");
    }

    private void LateUpdate()
    {
        if (!active) return;
        RefreshLanguage();
        // Canvas changes and manual title dragging may re-clamp the position. Neither
        // a slider callback nor a layout Sync can reattach the window to its changing owner.
        if (_layer.rect != _canvas || _root.anchoredPosition != _lastPosition) Place(null);
    }

    private void Place(RectTransform owner)
    {
        var canvas = _layer.rect;
        if (canvas.width <= 0 || canvas.height <= 0) return;
        _canvas = canvas;
        float margin = Mathf.Min(Margin, Mathf.Min(canvas.width, canvas.height) * 0.05f);
        float scale = Mathf.Min(1, Mathf.Min((canvas.width - 2 * margin) / Width, (canvas.height - 2 * margin) / Height));
        _root.localScale = Vector3.one * scale;
        float width = Width * scale, height = Height * scale;
        float leftLimit = canvas.xMin + margin, rightLimit = canvas.xMax - margin;
        float minTop = canvas.yMin + margin + height, maxTop = canvas.yMax - margin;
        float maxLeft = Mathf.Max(leftLimit, rightLimit - width);
        minTop = Mathf.Min(minTop, maxTop);
        Vector2 center = _root.anchoredPosition + canvas.center;
        float left = center.x - width * 0.5f, top = center.y + height * 0.5f;
        if (owner)
        {
            // Both windows are axis-aligned in the same canvas layer; project the owner's actual
            // rect, not its scroll content or unscaled sizeDelta.
            Vector3 lower = _layer.InverseTransformPoint(owner.TransformPoint(owner.rect.min));
            Vector3 upper = _layer.InverseTransformPoint(owner.TransformPoint(owner.rect.max));
            float rightSide = upper.x + Gap;
            float leftSide = lower.x - Gap - width;
            top = Mathf.Clamp(upper.y, minTop, maxTop);
            if (rightSide <= maxLeft) left = rightSide;
            else if (leftSide >= leftLimit) left = leftSide;
            else
            {
                left = rightLimit - upper.x >= lower.x - leftLimit ? maxLeft : leftLimit;
                if (left < upper.x && left + width > lower.x)
                {
                    // Avoid covering the owner's title controls when there is vertical room.
                    float header = Mathf.Clamp01(OwnerHeader / Mathf.Max(1f, owner.rect.height)) * (upper.y - lower.y);
                    float belowTitle = upper.y - header - Gap, aboveTitle = upper.y + Gap + height;
                    if (top > belowTitle && belowTitle >= minTop) top = belowTitle;
                    else if (top > belowTitle && aboveTitle <= maxTop) top = aboveTitle;
                }
            }
        }
        left = Mathf.Clamp(left, leftLimit, maxLeft);
        top = Mathf.Clamp(top, minTop, maxTop);
        _lastPosition = _root.anchoredPosition = new Vector2(left + width * 0.5f, top - height * 0.5f) - canvas.center;
    }
}
