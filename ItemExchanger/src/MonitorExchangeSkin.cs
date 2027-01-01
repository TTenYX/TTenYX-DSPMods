using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace ItemExchanger;

/// <summary>Presentation only; input and monitor behavior stay with the window.</summary>
internal sealed class MonitorExchangeSkin
{
    private const float Left = 26f, Width = 538f;
    internal const float ProductY = 64f, ProductH = 76f, ProductInfoX = 88f, ProductInfoW = 256f;
    internal const float BodyShift = ProductH - 60f;
    private const float ModeY = 136f + BodyShift, ModeH = 42f, StateY = 185f + BodyShift, StateH = 27f;
    private const float RatesY = 223f + BodyShift, RateW = 263f, RateH = 60f, RatesGap = 12f;
    private const float GraphY = 295f + BodyShift, GraphH = 79f;
    private static readonly Color Gray = AsColor(ReplicatorQuoteLayout.LabelColor);
    private static readonly Color White = AsColor(ReplicatorQuoteLayout.WhiteColor);
    private static readonly Color Muted = new Color32(155, 176, 198, 255);
    private static readonly Color Cyan = AsColor(ReplicatorQuoteLayout.HeroToneColor(QuoteTone.Cyan));
    private static readonly Color Warning = AsColor(ReplicatorQuoteLayout.HeroToneColor(QuoteTone.Warning));
    private static readonly Color InsufficientPoints = new Color32(255, 112, 105, 255);
    private static readonly Vector2 TopLeft = new(0f, 1f);

    private readonly RectTransform _host;
    private readonly Text _template, _regularSource, _boldSource;
    private readonly Sprite _panel;
    private readonly List<Text> _regular = new();
    private readonly List<Text> _bold = new();
    private readonly Text _productLabel, _productName, _priceLabel, _unitPrice;
    private readonly Text _autoLabel, _consume, _generate, _state, _graphLabel;
    private readonly Image _stateAccent;
    private readonly Metric _shared, _target, _flow;

    private bool _rendered, _lastZh, _insufficientPoints;
    private int _language, _filterId = -1, _price, _periodTicks, _targetCargoBytes, _cargoFlow;
    private long _balance;
    private byte _mode;

    internal MonitorExchangeSkin(RectTransform host, Text template)
    {
        _host = host;
        _template = template;
        var replicator = UIRoot.instance?.uiGame?.replicator;
        _regularSource = replicator?.multiValueText;
        _boldSource = replicator?.okButton?.transform.Find("label")?.GetComponent<Text>();
        _panel = FindPanel(replicator?.treeGroup?.transform.Find("center-icon")?.GetComponent<Image>());

        Card("item-slot", Left, ProductY, 56f, ProductH, ReplicatorQuoteLayout.IconBgColor);
        Card("product-card", ProductInfoX, ProductY, ProductInfoW, ProductH);
        _productLabel = Caption("product-label", 99f, 69f, 209f, 19f, 12, Gray);
        _productName = Caption("product-name", 99f, 85f, 209f, 22f, ReplicatorQuoteLayout.NameFontSize, White, bold: true);
        _priceLabel = Caption("unit-price-label", 99f, 109f, 94f, 18f, 12, Gray);
        _unitPrice = Caption("unit-price", 131f, 109f, 163f, 18f, 13, Gray, bold: true);
        Graphic("picker-caret", 321f, 94f + BodyShift / 2f, 5f, 1.5f, Muted).rectTransform.localRotation = Quaternion.Euler(0f, 0f, -43f);
        Graphic("picker-caret-right", 325f, 97f + BodyShift / 2f, 5f, 1.5f, Muted).rectTransform.localRotation = Quaternion.Euler(0f, 0f, 43f);

        _shared = MakeMetric("shared", 356f, ProductY, 208f, ProductH, ReplicatorQuoteLayout.AccentCyan);

        Card("mode-card", Left, ModeY, Width, ModeH);
        _autoLabel = Caption("auto-label", 62f, ModeY + 3f, 200f, 35f, 15, White);
        _consume = Caption("consume-label", 408f, ModeY + 3f, 61f, 35f, 13, Gray);
        _consume.alignment = TextAnchor.MiddleRight;
        _generate = Caption("generate-label", 521f, ModeY + 3f, 41f, 35f, 13, Gray);

        Card("state-card", Left, StateY, Width, StateH, ReplicatorQuoteLayout.NoticeBgColor);
        _stateAccent = Graphic("state-accent", 35f, StateY + 7f, 3f, 13f, Cyan);
        _state = Caption("state", 46f, StateY, 506f, StateH, ReplicatorQuoteLayout.NoticeFontSize, Cyan);

        _target = MakeMetric("target", Left, RatesY, RateW, RateH, ReplicatorQuoteLayout.AccentOrange);
        _flow = MakeMetric("flow", Left + RateW + RatesGap, RatesY, RateW, RateH, ReplicatorQuoteLayout.AccentCyan);

        Card("graph-card", Left, GraphY, Width, GraphH);
        _graphLabel = Caption("graph-label", 38f, GraphY + 4f, 370f, 20f, 12, Muted);
    }

    internal void Render(bool zh, byte mode, int filterId, long balance, int periodTicks, int targetCargoBytes, int cargoFlow)
    {
        int language = Localization.CurrentLanguageLCID;
        bool languageChanged = !_rendered || zh != _lastZh || language != _language;
        bool productChanged = languageChanged || filterId != _filterId;
        bool modeChanged = languageChanged || mode != _mode;

        if (languageChanged) RenderLabels(zh);
        if (productChanged)
            _price = filterId > 0 ? PointRules.GetUnitPrice(filterId) : 0;

        if (productChanged || modeChanged)
        {
            string name = filterId > 0 ? LDB.items.Select(filterId)?.name : null;
            if (string.IsNullOrEmpty(name))
                name = filterId > 0 ? Local(zh, "未知物品", "Unknown item") : mode == 2
                    ? Local(zh, "全部货物", "All cargo")
                    : Local(zh, "未选择物品", "No item selected");
            Set(_productName, name, 209f, ReplicatorQuoteLayout.NameFontSize);
            float priceX = 99f + Mathf.Ceil(_priceLabel.preferredWidth) + 8f;
            RectTransform priceRect = _unitPrice.rectTransform;
            priceRect.anchoredPosition = new Vector2(priceX, priceRect.anchoredPosition.y);
            priceRect.sizeDelta = new Vector2(307f - priceX, priceRect.sizeDelta.y);
            string price = _price > 0 ? PointRules.FormatPoints(_price) + Local(zh, " 点/件", " pts/item")
                : filterId > 0 ? Local(zh, "未定价", "Unpriced") : "—";
            Set(_unitPrice, price, priceRect.sizeDelta.x, 13);
            _unitPrice.color = _price > 0 ? AsColor(PriceTierRules.ColorForItem(filterId, _price)) : Gray;
            _consume.color = mode == 2 ? White : Gray;
            _generate.color = mode == 1 ? White : Gray;
        }

        // Balance can change without a mode/filter change. Warn only if even one item is unaffordable.
        bool insufficientPoints = mode == 1 && _price > 0 && balance < _price;
        if (productChanged || modeChanged || insufficientPoints != _insufficientPoints)
        {
            var (message, tone) = State(zh, mode, filterId, _price, insufficientPoints);
            Set(_state, message, 506f, ReplicatorQuoteLayout.NoticeFontSize);
            _state.color = tone;
            _stateAccent.color = tone;
        }

        if (languageChanged || balance != _balance)
            _shared.UpdateValue(PointRules.FormatPoints(balance), languageChanged);
        if (languageChanged || periodTicks != _periodTicks || targetCargoBytes != _targetCargoBytes)
            _target.UpdateValue(PerMinute(targetCargoBytes, periodTicks), languageChanged);
        if (languageChanged || periodTicks != _periodTicks || cargoFlow != _cargoFlow)
            _flow.UpdateValue(PerMinute(cargoFlow, periodTicks), languageChanged);

        _rendered = true;
        _lastZh = zh;
        _language = language;
        _mode = mode;
        _filterId = filterId;
        _balance = balance;
        _insufficientPoints = insufficientPoints;
        _periodTicks = periodTicks;
        _targetCargoBytes = targetCargoBytes;
        _cargoFlow = cargoFlow;
    }

    private void RenderLabels(bool zh)
    {
        Font regular = _regularSource != null && _regularSource.font != null ? _regularSource.font : _template.font;
        Font bold = _boldSource != null && _boldSource.font != null ? _boldSource.font : regular;
        foreach (Text text in _regular) if (text.font != regular) text.font = regular;
        foreach (Text text in _bold) if (text.font != bold) text.font = bold;

        Set(_productLabel, Local(zh, "兑换物品", "Exchange item"), 209f, 12);
        Set(_priceLabel, Local(zh, "单价", "Unit price"), 94f, 12);
        Set(_autoLabel, Local(zh, "自动兑换", "Automatic exchange"), 200f, 15);
        Set(_consume, Local(zh, "回收", "Recycle"), 61f, 13);
        Set(_generate, Local(zh, "兑换", "Exchange"), 41f, 13, 9);
        Set(_graphLabel, Local(zh, "流量曲线", "Monitored flow history"), 370f, 12);

        _shared.UpdateLabels(Local(zh, "共享点数", "Shared points"), Local(zh, "点", "pts"));
        string rateUnit = Local(zh, "件/分", "items/min");
        _target.UpdateLabels(Local(zh, "目标速率", "Target rate"), rateUnit);
        _flow.UpdateLabels(Local(zh, "监测流量", "Monitored flow"), rateUnit);
    }

    private static (string, Color) State(bool zh, byte mode, int itemId, int price, bool insufficientPoints)
    {
        if (mode != 1 && mode != 2)
            return (Local(zh, "自动兑换未启动", "Automatic exchange is off"), Gray);
        if (mode == 1)
        {
            if (itemId <= 0) return (Local(zh, "请选择兑换物品", "Select an item to exchange"), Warning);
            if (price <= 0) return (Local(zh, "物品未定价，无法兑换", "Unpriced items cannot be exchanged"), Warning);
            if (insufficientPoints) return (Local(zh, "按实际输出消耗点数，当前点数不足",
                "Points are spent on actual output; not enough points"), InsufficientPoints);
            return (Local(zh, "按实际输出消耗点数", "Points are spent on actual output"), Cyan);
        }
        if (itemId <= 0) return (Local(zh, "回收全部货物，仅已定价物品计点", "Recycle all cargo; only priced items earn points"), Cyan);
        if (price <= 0) return (Local(zh, "物品未定价，回收不计点", "Recycling this unpriced item earns no points"), Warning);
        return (Local(zh, "按实际回收件数入账", "Points are credited only for items recycled"), Cyan);
    }

    // Native counters are tenths of an item over a cycle measured in 60 Hz ticks.
    // cargoFlow is what the monitor measured, not what the mod exchanged.
    private static string PerMinute(int tenths, int ticks) => (ticks > 0 ? Math.Max(0, tenths) * 360d / ticks : 0d)
        .ToString("#,0.#", CultureInfo.InvariantCulture);

    private Metric MakeMetric(string key, float x, float y, float width, float height, Rgba32 color)
    {
        Card(key + "-card", x, y, width, height);
        Graphic(key + "-accent", x + ReplicatorQuoteLayout.AccentInsetX, y, width - 2f * ReplicatorQuoteLayout.AccentInsetX,
            ReplicatorQuoteLayout.AccentH, AsColor(color));
        float innerX = x + 13f, innerWidth = width - 26f;
        Text label = Caption(key + "-label", innerX, y + 8f, innerWidth, 19f, 13, Gray);
        Text value = Caption(key + "-value", innerX, y + 25f, innerWidth, 31f, 23, White, bold: true);
        Text unit = Caption(key + "-unit", innerX, y + 30f, innerWidth, 25f, 12, Muted);
        return new Metric(innerX, innerWidth, label, value, unit);
    }

    private sealed class Metric
    {
        private const float UnitGap = 8f;
        private readonly float _left, _width;
        private readonly Text _label, _value, _unit;

        internal Metric(float left, float width, Text label, Text value, Text unit)
        {
            _left = left;
            _width = width;
            _label = label;
            _value = value;
            _unit = unit;
        }

        internal void UpdateLabels(string label, string unit)
        {
            Set(_label, label, _width, 13);
            Set(_unit, unit, 88f, 12);
        }

        internal void UpdateValue(string value, bool refit)
        {
            if (!refit && _value.text == value) return;
            float unitWidth = Mathf.Ceil(_unit.preferredWidth);
            Set(_value, value, _width - UnitGap - unitWidth, 23, 13);
            float unitX = Mathf.Min(_left + Mathf.Ceil(_value.preferredWidth) + UnitGap, _left + _width - unitWidth);
            RectTransform rect = _unit.rectTransform;
            rect.anchoredPosition = new Vector2(unitX, rect.anchoredPosition.y);
            rect.sizeDelta = new Vector2(unitWidth, rect.sizeDelta.y);
        }
    }

    private void Card(string name, float x, float y, float w, float h, Rgba32? tint = null)
    {
        var image = Graphic(name, x, y, w, h, AsColor(tint ?? ReplicatorQuoteLayout.CardBgColor));
        if (_panel == null) return; // Untextured, non-interactive rectangle if native art is unavailable.
        image.sprite = _panel;
        image.type = _panel.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
    }

    private static Sprite FindPanel(Image template)
    {
        if (template != null && template.sprite != null && template.sprite.name == "panel-0")
            return template.sprite;
        foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>())
            if (sprite != null && sprite.name == "panel-0") return sprite;
        return null;
    }

    private Image Graphic(string name, float x, float y, float w, float h, Color color)
    {
        var image = Rect(name, x, y, w, h).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        image.material = null;
        return image;
    }

    private Text Caption(string name, float x, float y, float w, float h, int size, Color color, bool bold = false)
    {
        var label = Rect(name, x, y, w, h).gameObject.AddComponent<Text>();
        label.font = _template.font;
        label.material = null;
        label.color = color;
        label.fontSize = size;
        label.alignment = TextAnchor.MiddleLeft;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.supportRichText = false;
        label.raycastTarget = false;
        (bold ? _bold : _regular).Add(label);
        return label;
    }

    private RectTransform Rect(string name, float x, float y, float w, float h)
    {
        var rect = (RectTransform)new GameObject("iex-monitor-" + name, typeof(RectTransform)).transform;
        rect.gameObject.layer = _host.gameObject.layer;
        rect.SetParent(_host, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = TopLeft;
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(w, h);
        return rect;
    }

    private static void Set(Text text, string value, float width, int maxSize, int minSize = 11)
    {
        if (text.text != value) text.text = value;
        if (text.fontSize != maxSize) text.fontSize = maxSize;
        while (text.preferredWidth > width && text.fontSize > minSize) text.fontSize--;
    }

    private static Color AsColor(Rgba32 value) => new Color32(value.R, value.G, value.B, value.A);
    private static string Local(bool zh, string chinese, string english) => zh ? chinese : english;
}
