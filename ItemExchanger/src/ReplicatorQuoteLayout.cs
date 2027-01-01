using System;
using System.Globalization;

namespace ItemExchanger;

internal enum QuoteTone { LabelGray, White, Orange, Cyan, Warning, Green }

internal readonly struct Rgba32 : IEquatable<Rgba32>
{
    public readonly byte R, G, B, A;
    public Rgba32(byte r, byte g, byte b, byte a) { R = r; G = g; B = b; A = a; }
    public bool Equals(Rgba32 other) => R == other.R && G == other.G && B == other.B && A == other.A;
    public override bool Equals(object obj) => obj is Rgba32 other && Equals(other);
    public override int GetHashCode() => (R << 24) ^ (G << 16) ^ (B << 8) ^ A;
}

/// <summary>
/// Pure layout, native curve and quote formatting contract for the exchange
/// footer inside UIReplicatorWindow. No UnityEngine types so LogicChecks and the
/// static preview script share the exact same numbers and strings.
///
/// Coordinates below are window-local at expanded height 856 (x from window left,
/// y from window top downward). Inside recipe-tree (treeGroup) they convert by
/// subtracting TreeLeftInWindow (16) and TreeTopInWindowExpanded (626).
/// </summary>
internal static class ReplicatorQuoteLayout
{
    // Native window and recipe-tree geometry (from level0 Replicator Window prefab).
    public const float WindowWidth = 762f;
    public const float WindowEmptyHeight = 656f;
    public const float WindowExpandedHeight = 856f;
    public const float TreeLeftInWindow = 16f;
    public const float TreeBottomFromWindowBottom = 10f;
    public const float TreeHeight = 220f;
    public const float TreeTopInWindowExpanded = WindowExpandedHeight - TreeBottomFromWindowBottom - TreeHeight; // 626
    public const float TreeWidth = 574f;

    // Shared left/right edges for the card-based quote area. Right edge 566 leaves
    // 24 UI clear of the round ok-btn (left edge ~590); all left edges align at 40.
    public const float LeftX = 40f;
    public const float RightEdge = 566f;

    // Header band (y=630..684): icon slot + name/inline price on left, shared points card on right.
    public const float IconSlotX = 40f, IconSlotY = 630f, IconSlotSize = 54f;
    public const float IconInnerSize = 40f;
    public const float NameX = 104f, NameY = 628f, NameW = 208f, NameH = 26f;
    public const int NameFontSize = 17, NameBestFitMin = 12;
    public const float PriceLabelX = 104f, PriceLabelY = 656f, PriceLabelW = 100f, PriceLabelH = 24f;
    // PriceX is initial only; runtime places price right after label preferredWidth + PriceValueGap.
    public const float PriceX = 140f, PriceY = 656f, PriceW = 172f, PriceH = 24f;
    public const float PriceValueGap = 8f, PriceRightLimit = 312f;
    public const float PointsCardX = 322f, PointsCardY = 630f, PointsCardW = 244f, PointsCardH = 54f;
    public const float PointsLabelX = 334f, PointsLabelY = 634f, PointsLabelW = 220f, PointsLabelH = 20f;
    public const float PointsX = 334f, PointsY = 653f, PointsW = 220f, PointsH = 28f;

    // Status strip (y=696..724): 3px state accent pip + left-aligned hint text.
    public const float NoticeBgX = 40f, NoticeBgY = 696f, NoticeBgW = 526f, NoticeBgH = 28f;
    public const float NoticeBarX = 50f, NoticeBarY = 704f, NoticeBarW = 3f, NoticeBarH = 12f;
    public const float NoticeX = 62f, NoticeY = 696f, NoticeW = 494f, NoticeH = 28f;

    // Three metric cards (y=736..836): 168x100 each, 11 UI horizontal gaps.
    public const float CardY = 736f, CardW = 168f, CardH = 100f, CardGap = 11f, CardPadX = 12f;
    public const float Card1X = 40f, Card2X = Card1X + CardW + CardGap, Card3X = Card2X + CardW + CardGap;
    public const float CardInnerW = CardW - CardPadX * 2f;
    public const float CardLabelOffsetY = 10f, CardLabelH = 22f;
    public const float CardValueOffsetY = 40f, CardValueH = 40f;
    public const float AccentInsetX = 4f, AccentH = 2f;

    // Toggle help button (native question-mark clone) and native UIButtonTip settings.
    // Toggle row order: [?] [label] [switch]. Switch pill right edge aligns with
    // native sandbox switch right edge (resolved live from instantItemSwitch).
    public const float HelpIconSize = 20f, HelpGap = 8f, ToggleLabelSwitchGap = 8f, HelpTipDelay = 0.3f;
    public const float HelpTipWidth = 0f; // <= 0 selects native UIButtonTip auto-size to text
    public const float HelpTipOffsetX = 6f, HelpTipOffsetY = -8f;
    public const int HelpTipCorner = 1, HelpTipLevel = 0;

    public const int LabelFontSize = 12;
    public const int PriceLabelFontSize = 13, PriceFontSize = 15;
    public const int PointsLabelFontSize = 12, PointsFontSize = 20;
    public const int NoticeFontSize = 13, NoticeBestFitMin = 11;
    public const int StatLabelFontSize = 13, StatValueFontSize = 20, StatValueBestFitMin = 14;

    // Native palette (level0 serialized colors).
    public static readonly Rgba32 LabelColor = new Rgba32(0x96, 0x96, 0x96, 0xFF);   // queue-group/label #969696FF
    public static readonly Rgba32 WhiteColor = new Rgba32(0xFF, 0xFF, 0xFF, 0xFF);   // place-text white
    public static readonly Rgba32 ToggleLabelColor = new Rgba32(0xFF, 0xFF, 0xFF, 0xFF); // pure white toggle caption (material=null)
    public static readonly Rgba32 OrangeColor = new Rgba32(0xFD, 0x96, 0x5E, 0xC1);  // times-value / ok-btn #FD965EC1
    public static readonly Rgba32 CyanColor = new Rgba32(0x61, 0xD8, 0xFF, 0xD6);    // mainTaskTextColor #61D8FFD6
    public static readonly Rgba32 WarningColor = new Rgba32(0xFF, 0x72, 0x25, 0xD6); // warningTextColor #FF7225D6
    public static readonly Rgba32 IconBgColor = new Rgba32(0x00, 0x00, 0x00, 0x96);  // center-icon #00000096
    public static readonly Rgba32 CardBgColor = new Rgba32(0x00, 0x00, 0x00, 0x80);      // points & metric card panel-0 tint
    public static readonly Rgba32 NoticeBgColor = new Rgba32(0x00, 0x00, 0x00, 0x66);    // status strip panel-0 tint
    public static readonly Rgba32 AccentCyan = new Rgba32(0x61, 0xD8, 0xFF, 0xB4);       // card 1 top accent bar
    public static readonly Rgba32 AccentGreen = new Rgba32(0x63, 0xE8, 0x8B, 0xB4);      // card 3 (actual) top accent bar
    public static readonly Rgba32 AccentOrange = new Rgba32(0xFD, 0x96, 0x5E, 0xB4);     // card 2 (order total) top accent bar

    // Native Tweener parameters (tree-tweener-1 / tree-tweener-2 on level0).
    public const float TweenDuration = 0.3f;
    public const float SizeCurveEnd = 0.6f;         // height reaches 856 at t_norm = 0.6 (0.18 s)
    public const float AlphaCurveStart = 0.5f;      // alpha leaves 0 at t_norm = 0.5 (0.15 s)
    public const float SizeCurveStartSlope = 2.975679397583008f;
    public const float AlphaCurveEndSlope = 5.901762962341309f;

    public static Rgba32 ToneColor(QuoteTone tone) => tone switch
    {
        QuoteTone.White => WhiteColor,
        QuoteTone.Orange => OrangeColor,
        QuoteTone.Cyan => CyanColor,
        QuoteTone.Green => new Rgba32(0x63, 0xE8, 0x8B, 0xFF),
        QuoteTone.Warning => WarningColor,
        _ => LabelColor
    };

    // Opaque high-contrast tones for hero numbers and status strip rendered with
    // default UI material (material=null), so glyphs never wash out into blobs.
    public static Rgba32 HeroToneColor(QuoteTone tone) => tone switch
    {
        QuoteTone.White => WhiteColor,
        QuoteTone.Orange => new Rgba32(0xFD, 0x96, 0x5E, 0xFF),
        QuoteTone.Cyan => new Rgba32(0x61, 0xD8, 0xFF, 0xFF),
        QuoteTone.Green => new Rgba32(0x63, 0xE8, 0x8B, 0xFF),
        QuoteTone.Warning => new Rgba32(0xFF, 0x72, 0x25, 0xFF),
        _ => LabelColor
    };

    private static float Hermite(float u, float v0, float v1, float m0, float m1, float dt)
    {
        float u2 = u * u, u3 = u2 * u;
        return (2f * u3 - 3f * u2 + 1f) * v0
             + (u3 - 2f * u2 + u) * dt * m0
             + (-2f * u3 + 3f * u2) * v1
             + (u3 - u2) * dt * m1;
    }

    /// <summary>treeTweener1 curve: 0→1 over normalizedTime 0..0.6 (0..0.18 s), clamped after.</summary>
    public static float SizeFactor(float normalizedTime)
    {
        if (normalizedTime <= 0f) return 0f;
        if (normalizedTime >= SizeCurveEnd) return 1f;
        return Hermite(normalizedTime / SizeCurveEnd, 0f, 1f, SizeCurveStartSlope, 0f, SizeCurveEnd);
    }

    /// <summary>treeTweener2 curve: 0 until normalizedTime 0.5, then S-curve 0→1 over 0.5..1.0 (0.15..0.30 s).</summary>
    public static float AlphaFactor(float normalizedTime)
    {
        if (normalizedTime <= AlphaCurveStart) return 0f;
        if (normalizedTime >= 1f) return 1f;
        float dt = 1f - AlphaCurveStart;
        float u = (normalizedTime - AlphaCurveStart) / dt;
        return Hermite(u, 0f, 1f, 0f, AlphaCurveEndSlope, dt);
    }

    public static float WindowHeightAt(float normalizedTime) =>
        WindowEmptyHeight + (WindowExpandedHeight - WindowEmptyHeight) * SizeFactor(normalizedTime);

    /// <summary>
    /// Native exchange-mode empty state never forces expansion: tweens stay under
    /// UIReplicatorWindow._OnOpen / OnSelectedRecipeChange control.
    /// </summary>
    public static bool ShouldForceExpanded(bool exchange, bool hasSelection) => exchange && hasSelection;

    /// <summary>Window-tree selection slide is allowed only for nearby in-grid moves.</summary>
    public static bool ShouldGlideSelection(bool exchange, bool windowJustOpened, bool tabChanged, float distanceUi) =>
        exchange && !windowJustOpened && !tabChanged && distanceUi > 0.6f && distanceUi < 160f;

    public static string WindowTitle(bool exchange, bool zh) => exchange
        ? (zh ? "建筑商店" : "Building shop")
        : (zh ? "合成器" : "Replicator");

    public static string ActionLabel(bool exchange, bool zh) => exchange
        ? (zh ? "兑换" : "Redeem")
        : (zh ? "制造" : "Manufacture");

    public static string ToggleLabel(bool zh) => zh ? "商店模式" : "Shop mode";

    public static string HelpTitle(bool zh) => ToggleLabel(zh);

    // Tooltip shows only which MOD this feature belongs to. Custom string
    // bypasses Localization.Translate unchanged (not a word-list key).
    public static string HelpBody(bool zh) => zh
        ? "来源 MOD：物品兑换器（Item Exchanger）"
        : "Source MOD: Item Exchanger";

    // Pure toggle-row geometry relative to toggle root top-left.
    // Order: [?] (gap HelpGap) [label] (gap ToggleLabelSwitchGap) [switch].
    public static void ComputeToggleRow(bool showLabel, float switchW, float labelW,
        out float totalW, out float helpX, out float labelX, out float switchX)
    {
        helpX = 0f;
        labelX = HelpIconSize + HelpGap;
        switchX = showLabel
            ? labelX + labelW + ToggleLabelSwitchGap
            : HelpIconSize + HelpGap;
        totalW = switchX + switchW;
    }
}

internal readonly struct QuoteInputs : IEquatable<QuoteInputs>
{
    public readonly bool Zh, Listed, ContextActive, QuantityValid, BatchActive;
    public readonly string ItemName;
    public readonly int ItemId, UnitPrice, Quantity, Stack, Unit;
    public readonly long Balance;
    public readonly ShopQuote Quote;

    public QuoteInputs(bool zh, string itemName, bool listed, bool contextActive, bool quantityValid,
        int unitPrice, int quantity, ShopQuote quote, bool batchActive, int stack, int unit, long balance,
        int itemId = 0)
    {
        Zh = zh;
        ItemName = itemName ?? string.Empty;
        ItemId = itemId != 0 ? itemId : quote.ItemId;
        Listed = listed;
        ContextActive = contextActive;
        QuantityValid = quantityValid;
        UnitPrice = unitPrice;
        Quantity = quantity;
        Quote = quote;
        BatchActive = batchActive;
        Stack = stack;
        Unit = unit;
        Balance = balance;
    }

    public bool Equals(QuoteInputs o) =>
        Zh == o.Zh && Listed == o.Listed && ContextActive == o.ContextActive &&
        QuantityValid == o.QuantityValid && BatchActive == o.BatchActive &&
        ItemId == o.ItemId &&
        string.Equals(ItemName, o.ItemName, StringComparison.Ordinal) &&
        UnitPrice == o.UnitPrice && Quantity == o.Quantity &&
        Quote.ItemId == o.Quote.ItemId && Quote.Price == o.Quote.Price &&
        Quote.Requested == o.Quote.Requested && Quote.Count == o.Quote.Count &&
        Quote.MaxCount == o.Quote.MaxCount && Quote.Affordable == o.Quote.Affordable &&
        Quote.Status == o.Quote.Status && Quote.Free == o.Quote.Free &&
        Stack == o.Stack && Unit == o.Unit && Balance == o.Balance;

    public override bool Equals(object obj) => obj is QuoteInputs other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(ItemName, Quantity, Quote.Status, Balance, Zh);
}

internal readonly struct QuoteView
{
    public readonly string Name, PriceLabel, Price, PointsLabel, Points, Notice;
    public readonly string AffordableLabel, Affordable, CostLabel, Cost, ActualLabel, Actual;
    public readonly Rgba32 PriceColor;
    public readonly QuoteTone NoticeTone, AffordableTone, CostTone, ActualTone;

    public QuoteView(string name, string priceLabel, string price, string pointsLabel, string points,
        string notice, string affordableLabel, string affordable, string costLabel, string cost,
        string actualLabel, string actual, Rgba32 priceColor, QuoteTone noticeTone,
        QuoteTone affordableTone, QuoteTone costTone, QuoteTone actualTone)
    {
        Name = name; PriceLabel = priceLabel; Price = price; PointsLabel = pointsLabel; Points = points;
        Notice = notice; AffordableLabel = affordableLabel; Affordable = affordable;
        CostLabel = costLabel; Cost = cost; ActualLabel = actualLabel; Actual = actual;
        PriceColor = priceColor; NoticeTone = noticeTone; AffordableTone = affordableTone;
        CostTone = costTone; ActualTone = actualTone;
    }
}

internal static class ReplicatorQuoteFormatter
{
    private static string N(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
    private static string L(bool zh, string zhText, string enText) => zh ? zhText : enText;

    public static QuoteView Build(in QuoteInputs q)
    {
        string pts = L(q.Zh, " 点", " pts");
        string items = L(q.Zh, " 件", " items");
        string dash = "-";
        bool hasListedPrice = q.Listed && q.UnitPrice > 0;

        string priceLabel = L(q.Zh, "单价", "Unit price");
        string pointsLabel = L(q.Zh, "共享点数", "Shared points");
        string affordableLabel = L(q.Zh, "点数可兑", "Affordable");
        string costLabel = L(q.Zh, "本次合计", "Order total");
        string actualLabel = L(q.Zh, "实际可兑", "Actual");

        string price = hasListedPrice ? N(q.UnitPrice) + pts : dash;
        string points = PointRules.FormatPoints(q.Balance);
        string affordable = hasListedPrice ? PointRules.FormatPoints(q.Quote.Affordable) + items : dash;

        string cost;
        QuoteTone costTone;
        if (!hasListedPrice || !q.QuantityValid)
        {
            cost = dash;
            costTone = QuoteTone.LabelGray;
        }
        else
        {
            // E10: order total = unit price × requested pieces (0 only in sandbox direct-obtain free).
            long orderTotal = q.Quote.Free ? 0L : (long)q.UnitPrice * Math.Max(ShopRules.MinQuantity, q.Quantity);
            cost = N(orderTotal) + pts;
            costTone = QuoteTone.Orange;
        }

        string actual;
        QuoteTone actualTone;
        if (!hasListedPrice || !q.QuantityValid)
        {
            actual = dash;
            actualTone = QuoteTone.LabelGray;
        }
        else
        {
            bool canDeliver = q.ContextActive && (q.Quote.Status == ShopStatus.Ready || q.Quote.Status == ShopStatus.Poor);
            int count = canDeliver ? Math.Max(0, q.Quote.Count) : 0;
            long actualPoints = q.Quote.Free ? 0L : (long)q.UnitPrice * count;
            actual = N(count) + L(q.Zh, " 件 / ", " / ") + N(actualPoints) + pts;
            actualTone = q.Quote.Status == ShopStatus.Ready && q.ContextActive ? QuoteTone.Green
                : count > 0 ? QuoteTone.White : QuoteTone.LabelGray;
        }

        string notice;
        QuoteTone noticeTone;
        int unit = Math.Max(1, q.Unit);
        if (!q.QuantityValid)
        {
            notice = L(q.Zh, "请输入 1-1000", "Enter 1-1000");
            noticeTone = QuoteTone.Warning;
        }
        else if (!q.Listed || q.UnitPrice <= 0)
        {
            notice = L(q.Zh, "不可兑换", "Not exchangeable");
            noticeTone = QuoteTone.Warning;
        }
        else if (!q.ContextActive)
        {
            notice = L(q.Zh, "当前无法兑换", "Exchange unavailable");
            noticeTone = QuoteTone.Warning;
        }
        else if (q.Quote.Status == ShopStatus.Locked)
        {
            notice = L(q.Zh, "尚未解锁", "Not unlocked");
            noticeTone = QuoteTone.Warning;
        }
        else if (q.Quote.Status == ShopStatus.Paused)
        {
            notice = L(q.Zh, "游戏已暂停", "Game paused");
            noticeTone = QuoteTone.Warning;
        }
        else if (q.Quote.Status == ShopStatus.Poor)
        {
            notice = L(q.Zh, "点数不足", "Not enough points");
            noticeTone = QuoteTone.Warning;
        }
        else if (q.Quote.Status == ShopStatus.Unavailable)
        {
            notice = L(q.Zh, "当前无法兑换", "Exchange unavailable");
            noticeTone = QuoteTone.Warning;
        }
        else if (q.Quote.Free && q.BatchActive && q.Stack > 1)
        {
            notice = L(q.Zh, "沙盒免费（每组 " + q.Stack + " 件）", "Sandbox free: " + q.Stack + "/group");
            noticeTone = QuoteTone.Cyan;
        }
        else if (q.Quote.Free)
        {
            notice = L(q.Zh, "沙盒免费：不消耗点数", "Sandbox free: no points");
            noticeTone = QuoteTone.Cyan;
        }
        else
        {
            int nativeMult = ShopRules.NativeMultiplierFor(q.Quantity, unit);
            if (unit <= 1 || q.Quantity % unit == 0)
            {
                notice = L(q.Zh, "对应原生倍率 " + nativeMult + "x", "Native multiplier " + nativeMult + "x");
                noticeTone = QuoteTone.White;
            }
            else
            {
                notice = L(q.Zh, "原生 " + nativeMult + "x（向上取整）", "Native " + nativeMult + "x (rounded up)");
                noticeTone = QuoteTone.Orange;
            }
        }

        Rgba32 priceColor = hasListedPrice ? PriceTierRules.ColorForItem(q.ItemId, q.UnitPrice) : ReplicatorQuoteLayout.LabelColor;
        QuoteTone affordableTone = hasListedPrice ? QuoteTone.White : QuoteTone.LabelGray;
        return new QuoteView(q.ItemName, priceLabel, price, pointsLabel, points, notice,
            affordableLabel, affordable, costLabel, cost, actualLabel, actual,
            priceColor, noticeTone, affordableTone, costTone, actualTone);
    }
}
