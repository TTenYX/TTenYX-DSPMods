using System;
using ItemExchanger;

internal static partial class Program
{
    private static void ReplicatorQuoteChecks()
    {
        const float L = ReplicatorQuoteLayout.TreeLeftInWindow;
        const float T = ReplicatorQuoteLayout.TreeTopInWindowExpanded;

        // Window / tree geometry contract from level0 prefab.
        Equal(762f, ReplicatorQuoteLayout.WindowWidth, "window width 762");
        Equal(656f, ReplicatorQuoteLayout.WindowEmptyHeight, "native empty height 656");
        Equal(856f, ReplicatorQuoteLayout.WindowExpandedHeight, "native expanded height 856");
        Equal(626f, T, "recipe-tree top at expanded height 856");
        Equal(574f, ReplicatorQuoteLayout.TreeWidth, "recipe-tree width 574");
        Equal(10f, ReplicatorQuoteLayout.TreeBottomFromWindowBottom, "recipe-tree bottom offset 10");

        // Horizontal clearances: quote zone never touches ok-btn (x=590) or minus (-) button (x=602),
        // and never overlaps the tray outer frame bottom (y_top = 622).
        float quoteRight = Math.Max(Math.Max(ReplicatorQuoteLayout.PointsCardX + ReplicatorQuoteLayout.PointsCardW,
            ReplicatorQuoteLayout.NoticeBgX + ReplicatorQuoteLayout.NoticeBgW),
            ReplicatorQuoteLayout.Card3X + ReplicatorQuoteLayout.CardW);
        Equal(ReplicatorQuoteLayout.RightEdge, quoteRight, "points card/status strip/3rd card share right edge 566");
        Check(quoteRight < 590f, "quote right edge clears round button left edge (590)");
        Check(590f - quoteRight >= 20f, "at least 20 UI units clear air before round button");

        Equal(ReplicatorQuoteLayout.LeftX, ReplicatorQuoteLayout.IconSlotX, "left edge icon slot = 40");
        Equal(ReplicatorQuoteLayout.LeftX, ReplicatorQuoteLayout.NoticeBgX, "left edge status strip = 40");
        Equal(ReplicatorQuoteLayout.LeftX, ReplicatorQuoteLayout.Card1X, "left edge card 1 = 40");
        Check(ReplicatorQuoteLayout.PointsLabelX >= ReplicatorQuoteLayout.PointsCardX + 10f &&
              ReplicatorQuoteLayout.PointsX + ReplicatorQuoteLayout.PointsW <= ReplicatorQuoteLayout.PointsCardX + ReplicatorQuoteLayout.PointsCardW - 10f,
            "points label/value stay inside points card insets");
        Equal(ReplicatorQuoteLayout.PointsLabelX - ReplicatorQuoteLayout.PointsCardX,
            ReplicatorQuoteLayout.PointsCardX + ReplicatorQuoteLayout.PointsCardW - (ReplicatorQuoteLayout.PointsX + ReplicatorQuoteLayout.PointsW),
            "points card symmetric left/right text insets");

        // Vertical clearance below tray bottom and inside expanded footer.
        Check(ReplicatorQuoteLayout.IconSlotY - 622f >= 8f, "icon slot clears tray bottom by >=8 UI");
        Equal(ReplicatorQuoteLayout.IconSlotY, ReplicatorQuoteLayout.PointsCardY, "icon slot and points card share top y");
        Equal(ReplicatorQuoteLayout.IconSlotY + ReplicatorQuoteLayout.IconSlotSize,
            ReplicatorQuoteLayout.PointsCardY + ReplicatorQuoteLayout.PointsCardH, "header icon slot and points card share bottom y");
        Check(ReplicatorQuoteLayout.PriceLabelY + ReplicatorQuoteLayout.PriceLabelH <= ReplicatorQuoteLayout.IconSlotY + ReplicatorQuoteLayout.IconSlotSize,
            "price row sits inside header band");
        Check(ReplicatorQuoteLayout.PriceY + ReplicatorQuoteLayout.PriceH <= ReplicatorQuoteLayout.PointsCardY + ReplicatorQuoteLayout.PointsCardH,
            "price value row sits inside header band");
        Equal(12f, ReplicatorQuoteLayout.NoticeBgY - (ReplicatorQuoteLayout.IconSlotY + ReplicatorQuoteLayout.IconSlotSize),
            "12 UI vertical gap between header and status strip");
        Equal(12f, ReplicatorQuoteLayout.CardY - (ReplicatorQuoteLayout.NoticeBgY + ReplicatorQuoteLayout.NoticeBgH),
            "12 UI vertical gap between status strip and metric cards");

        // Status strip internals: centered accent bar left of notice text, all inside strip box.
        Equal(ReplicatorQuoteLayout.NoticeBgY + ReplicatorQuoteLayout.NoticeBgH * 0.5f,
            ReplicatorQuoteLayout.NoticeBarY + ReplicatorQuoteLayout.NoticeBarH * 0.5f, "status accent bar vertically centered");
        Check(ReplicatorQuoteLayout.NoticeBarX > ReplicatorQuoteLayout.NoticeBgX, "status accent bar inset from strip left");
        Check(ReplicatorQuoteLayout.NoticeBarX + ReplicatorQuoteLayout.NoticeBarW < ReplicatorQuoteLayout.NoticeX,
            "status accent bar never overlaps notice text");
        Check(ReplicatorQuoteLayout.NoticeX + ReplicatorQuoteLayout.NoticeW <= ReplicatorQuoteLayout.NoticeBgX + ReplicatorQuoteLayout.NoticeBgW,
            "notice box stays inside status strip");

        // Three metric cards: exact equal-width rhythm and bottom margin inside treeGroup.
        Equal(ReplicatorQuoteLayout.CardGap, ReplicatorQuoteLayout.Card2X - (ReplicatorQuoteLayout.Card1X + ReplicatorQuoteLayout.CardW), "gap card1->card2 = 11");
        Equal(ReplicatorQuoteLayout.CardGap, ReplicatorQuoteLayout.Card3X - (ReplicatorQuoteLayout.Card2X + ReplicatorQuoteLayout.CardW), "gap card2->card3 = 11");
        Check(ReplicatorQuoteLayout.Card1X + ReplicatorQuoteLayout.CardW < ReplicatorQuoteLayout.Card2X &&
              ReplicatorQuoteLayout.Card2X + ReplicatorQuoteLayout.CardW < ReplicatorQuoteLayout.Card3X,
            "three metric cards never overlap horizontally");
        Check(ReplicatorQuoteLayout.CardY + ReplicatorQuoteLayout.CardH <= 846f, "cards bottom inside recipe-tree bottom (846)");
        Check(ReplicatorQuoteLayout.WindowExpandedHeight - (ReplicatorQuoteLayout.CardY + ReplicatorQuoteLayout.CardH) >= 18f,
            "cards bottom margin >= 18 UI from window bottom");
        Equal(ReplicatorQuoteLayout.CardW, ReplicatorQuoteLayout.CardPadX * 2f + ReplicatorQuoteLayout.CardInnerW,
            "card inner width matches symmetric horizontal padding");
        Check(ReplicatorQuoteLayout.CardLabelOffsetY >= 8f &&
              ReplicatorQuoteLayout.CardLabelOffsetY + ReplicatorQuoteLayout.CardLabelH <= ReplicatorQuoteLayout.CardValueOffsetY &&
              ReplicatorQuoteLayout.CardValueOffsetY + ReplicatorQuoteLayout.CardValueH < ReplicatorQuoteLayout.CardH,
            "card label above hero value with bottom padding inside card");

        // Header column separation & compact inline price gap.
        Equal(10f, ReplicatorQuoteLayout.NameX - (ReplicatorQuoteLayout.IconSlotX + ReplicatorQuoteLayout.IconSlotSize),
            "10 UI gap between icon slot and text column");
        Equal(10f, ReplicatorQuoteLayout.PointsCardX - (ReplicatorQuoteLayout.NameX + ReplicatorQuoteLayout.NameW),
            "10 UI gap between text column and points card");
        Equal(ReplicatorQuoteLayout.NameX, ReplicatorQuoteLayout.PriceLabelX, "price label left aligned with item name");
        Equal(8f, ReplicatorQuoteLayout.PriceValueGap, "inline price gap after preferredWidth = 8 UI");
        Equal(ReplicatorQuoteLayout.PriceY, ReplicatorQuoteLayout.PriceLabelY, "price label and value share same line y");
        Check(ReplicatorQuoteLayout.NameY + ReplicatorQuoteLayout.NameH <= ReplicatorQuoteLayout.PriceY,
            "name box bottom above price box top");
        Check(ReplicatorQuoteLayout.PriceLabelX + ReplicatorQuoteLayout.PriceLabelW < ReplicatorQuoteLayout.PriceRightLimit,
            "price label box stays left of points card");
        Check(ReplicatorQuoteLayout.PriceRightLimit < ReplicatorQuoteLayout.PointsCardX, "price right limit clears points card");

        // Every child relative offset inside recipe-tree maps back to exact window coordinates at H=856.
        Equal(24f, ReplicatorQuoteLayout.IconSlotX - L, "icon x relative to recipe-tree left");
        Equal(4f, ReplicatorQuoteLayout.IconSlotY - T, "icon y_top relative to recipe-tree top");
        Equal(24f, ReplicatorQuoteLayout.Card1X - L, "card 1 x relative to recipe-tree left");

        // Toggle label, [?] [label] [switch] order, right-aligned switch and compact MOD-only tooltip.
        Equal(new Rgba32(0xFF, 0xFF, 0xFF, 0xFF), ReplicatorQuoteLayout.ToggleLabelColor, "toggle label pure white");
        Equal("商店模式", ReplicatorQuoteLayout.ToggleLabel(true), "zh toggle label renamed to 商店模式");
        Equal("Shop mode", ReplicatorQuoteLayout.ToggleLabel(false), "en toggle label renamed to Shop mode");
        Equal(20f, ReplicatorQuoteLayout.HelpIconSize, "help icon 20x20");
        Equal(8f, ReplicatorQuoteLayout.HelpGap, "8 UI gap between help icon and label");
        Equal(8f, ReplicatorQuoteLayout.ToggleLabelSwitchGap, "8 UI gap between label and switch");
        Equal(1, ReplicatorQuoteLayout.HelpTipCorner, "help tooltip corner=1 expands left-down from button bottom-left");
        Equal(0, ReplicatorQuoteLayout.HelpTipLevel, "help tooltip level=0 within UIRoot.tipLevel");
        Check(ReplicatorQuoteLayout.HelpTipDelay > 0.2f && ReplicatorQuoteLayout.HelpTipDelay <= 0.4f, "help tooltip delay ~0.3s native");
        Equal(0f, ReplicatorQuoteLayout.HelpTipWidth, "help tooltip uses native width=0 auto-size (compact box)");
        Check(ReplicatorQuoteLayout.HelpTipOffsetY < 0f, "help tooltip offset places box below the toggle row");

        ReplicatorQuoteLayout.ComputeToggleRow(true, 38f, 60f, out float tw, out float hx, out float lx, out float sx);
        Equal(0f, hx, "help icon is leftmost in toggle row");
        Equal(28f, lx, "label starts after 20px icon + 8px gap");
        Equal(96f, sx, "switch starts after label + 8px gap");
        Equal(134f, tw, "toggle row total width = switch right edge relative to root");
        Check(hx + ReplicatorQuoteLayout.HelpIconSize < lx && lx + 60f < sx && Math.Abs(sx + 38f - tw) < 0.001f,
            "row order [?] -> label -> switch with no overlap and switch flush right");
        float switchRightTarget = 715f;
        float rootLeftFor715 = switchRightTarget - tw;
        Check(Math.Abs((rootLeftFor715 + sx + 38f) - switchRightTarget) < 0.001f,
            "placing root at switchRightX - totalW puts switch right edge exactly on native switch right edge");
        ReplicatorQuoteLayout.ComputeToggleRow(false, 38f, 60f, out float twNoLbl, out _, out _, out float sxNoLbl);
        Equal(28f, sxNoLbl, "when label hidden switch sits right after help icon");
        Equal(66f, twNoLbl, "hidden-label row keeps switch right-aligned");

        Equal("商店模式", ReplicatorQuoteLayout.HelpTitle(true), "zh help title matches 商店模式");
        Equal("Shop mode", ReplicatorQuoteLayout.HelpTitle(false), "en help title matches Shop mode");
        Equal("来源 MOD：物品兑换器（Item Exchanger）", ReplicatorQuoteLayout.HelpBody(true), "zh help body is MOD source only");
        Equal("Source MOD: Item Exchanger", ReplicatorQuoteLayout.HelpBody(false), "en help body is MOD source only");
        foreach (bool langZh in new[] { true, false })
        {
            string body = ReplicatorQuoteLayout.HelpBody(langZh);
            Check(!body.Contains("\n") && body.Split('\n').Length == 1, (langZh ? "zh" : "en") + " help body is a single line");
            Check(body.Length < 40 && !body.Contains("1. ") && !body.Contains("1-1000"),
                (langZh ? "zh" : "en") + " help body omits numbered usage instructions");
            Check(body.Contains(langZh ? "物品兑换器" : "Item Exchanger") && body.Contains("MOD"),
                (langZh ? "zh" : "en") + " help body names source MOD");
            bool noMissingGlyphSymbols = true;
            foreach (char ch in body)
                if (ch == '•' || ch == '±' || ch == '「' || ch == '」' || ch == '—' || ch == '✓' || ch == '−') noMissingGlyphSymbols = false;
            Check(noMissingGlyphSymbols, (langZh ? "zh" : "en") + " help text avoids unsupported glyph symbols");
        }

        // Native Tweener curve checks (duration 0.3 s, size key at 0.6, alpha key at 0.5).
        Equal(0.3f, ReplicatorQuoteLayout.TweenDuration, "tweener duration 0.3 s");
        Equal(0f, ReplicatorQuoteLayout.SizeFactor(0f), "size curve f(0)=0");
        Equal(1f, ReplicatorQuoteLayout.SizeFactor(0.6f), "size curve reaches 1 at normalizedTime 0.6");
        Equal(1f, ReplicatorQuoteLayout.SizeFactor(1f), "size curve clamped at 1");
        Equal(656f, ReplicatorQuoteLayout.WindowHeightAt(0f), "height 656 at t=0");
        Equal(856f, ReplicatorQuoteLayout.WindowHeightAt(0.18f / 0.3f), "height 856 at t=0.18 s");
        float h09 = ReplicatorQuoteLayout.WindowHeightAt(0.09f / 0.3f);
        Check(Math.Abs(h09 - 800.6f) < 0.5f, "native curve H(0.09s) ~ 800.6 UI, got " + h09.ToString("F2"));

        Equal(0f, ReplicatorQuoteLayout.AlphaFactor(0f), "alpha curve 0 at start");
        Equal(0f, ReplicatorQuoteLayout.AlphaFactor(0.5f), "alpha curve still 0 at normalizedTime 0.5");
        Equal(1f, ReplicatorQuoteLayout.AlphaFactor(1f), "alpha curve 1 at end");
        float a225 = ReplicatorQuoteLayout.AlphaFactor(0.225f / 0.3f);
        Check(a225 > 0.10f && a225 < 0.16f, "alpha at 0.225 s ~0.131 (S-curve, not linear), got " + a225.ToString("F4"));
        // Monotonicity across full forward sweep.
        bool sizeMono = true, alphaMono = true;
        float prevS = -1f, prevA = -1f;
        for (int i = 0; i <= 100; i++)
        {
            float t = i / 100f;
            float s = ReplicatorQuoteLayout.SizeFactor(t), a = ReplicatorQuoteLayout.AlphaFactor(t);
            if (s < prevS - 1e-6f || a < prevA - 1e-6f) { sizeMono = false; alphaMono = false; }
            prevS = s; prevA = a;
        }
        Check(sizeMono && alphaMono, "native size and alpha curves monotonic on [0,1]");

        Check(!ReplicatorQuoteLayout.ShouldForceExpanded(true, false), "U1-A: exchange empty state never forces expanded tween");
        Check(ReplicatorQuoteLayout.ShouldForceExpanded(true, true), "exchange selected keeps native expansion");
        Check(!ReplicatorQuoteLayout.ShouldForceExpanded(false, true), "native mode never forced by exchange helper");

        // Selection slide predicate (only small nearby moves inside exchange mode).
        Check(ReplicatorQuoteLayout.ShouldGlideSelection(true, false, false, 46f), "adjacent cell glides");
        Check(ReplicatorQuoteLayout.ShouldGlideSelection(true, false, false, 65.05f), "diagonal cell glides");
        Check(!ReplicatorQuoteLayout.ShouldGlideSelection(true, true, false, 46f), "no glide right after window open");
        Check(!ReplicatorQuoteLayout.ShouldGlideSelection(true, false, true, 46f), "no glide right after tab switch");
        Check(!ReplicatorQuoteLayout.ShouldGlideSelection(false, false, false, 46f), "native mode never overridden on selection cursor");
        Check(!ReplicatorQuoteLayout.ShouldGlideSelection(true, false, false, 400f), "far jump snaps instead of flying across grid");
        Check(!ReplicatorQuoteLayout.ShouldGlideSelection(true, false, false, 0f), "zero distance does nothing");

        // View formatter: normal ready ZH + EN.
        var readyQ = new ShopQuote(2001, 12, 43800, true, false, false);
        var vZh = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, true, 4, 12, readyQ, false, 300, 3, 43800));
        Equal("传送带", vZh.Name, "zh item name");
        Equal("单价", vZh.PriceLabel, "zh price label separated from value");
        Equal("4 点", vZh.Price, "zh price value");
        Equal("共享点数", vZh.PointsLabel, "zh shared points label");
        Equal("43,800", vZh.Points, "points value only (formatted balance)");
        Equal("点数可兑", vZh.AffordableLabel, "zh affordable label");
        Equal("10,950 件", vZh.Affordable, "zh affordable value");
        Equal("本次合计", vZh.CostLabel, "zh cost label");
        Equal("48 点", vZh.Cost, "zh order total");
        Equal("实际可兑", vZh.ActualLabel, "zh actual label");
        Equal("12 件 / 48 点", vZh.Actual, "zh actual deliverable");
        Equal("对应原生倍率 4x", vZh.Notice, "zh native multiplier hint");
        Equal(QuoteTone.White, vZh.NoticeTone, "normal native multiplier notice uses white tone");
        Equal(QuoteTone.Green, vZh.ActualTone, "actual ready uses green theme tone");
        Equal(PriceTierRules.WhiteColor, vZh.PriceColor, "belt 4 pts price uses tier white");
        Equal(QuoteTone.Orange, vZh.CostTone, "cost uses native orange tone");
        Equal(QuoteTone.Warning, ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, true, 4, 9999, new ShopQuote(2001, 0, 10, true, false, false), false, 300, 3, 10)).NoticeTone, "invalid input warning tone");

        var vEn = ReplicatorQuoteFormatter.Build(new QuoteInputs(false, "Conveyor Belt MK.I", true, true, true, 4, 12, readyQ, false, 300, 3, 43800));
        Equal("Unit price", vEn.PriceLabel, "en price label");
        Equal("4 pts", vEn.Price, "en price");
        Equal("Shared points", vEn.PointsLabel, "en shared points label");
        Equal("43,800", vEn.Points, "en points value");
        Equal("Affordable", vEn.AffordableLabel, "en affordable label");
        Equal("10,950 items", vEn.Affordable, "en affordable value");
        Equal("Order total", vEn.CostLabel, "en cost label");
        Equal("48 pts", vEn.Cost, "en order total");
        Equal("12 / 48 pts", vEn.Actual, "en actual value");
        Equal("Native multiplier 4x", vEn.Notice, "en native multiplier hint");

        // Non-multiple input rounds native multiplier up and explains it.
        var nonMul = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, true, 4, 4, new ShopQuote(2001, 4, 43800, true, false, false), false, 300, 3, 43800));
        Equal("16 点", nonMul.Cost, "4 pieces cost 16");
        Equal("4 件 / 16 点", nonMul.Actual, "4 pieces actual");
        Equal("原生 2x（向上取整）", nonMul.Notice, "non-multiple hint explains ceiling");
        Equal(QuoteTone.Orange, nonMul.NoticeTone, "non-multiple rounded-up hint uses orange notice tone");

        // Poor: order total stays full requested total (E10), actual shows deliverable subset, warning notice.
        var poorQ = new ShopQuote(2001, 1000, 1200, true, false, false); // price 4 -> affordable 300
        var poor = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, true, 4, 1000, poorQ, false, 300, 3, 1200));
        Equal(ShopStatus.Poor, poorQ.Status, "fixture is Poor");
        Equal("4,000 点", poor.Cost, "Poor order total is full Price*Q (4,000 点)");
        Equal("300 件 / 1,200 点", poor.Actual, "Poor actual shows affordable deliverable count/points");
        Equal("点数不足", poor.Notice, "Poor notice");
        Equal(QuoteTone.Warning, poor.NoticeTone, "Poor notice warning color");
        Equal(QuoteTone.White, poor.ActualTone, "Poor partial actual neutral white");
        var poorZero = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, true, 4, 1000, new ShopQuote(2001, 1000, 0, true, false, false), false, 300, 3, 0));
        Equal("0 件 / 0 点", poorZero.Actual, "zero balance actual 0");
        Equal(QuoteTone.LabelGray, poorZero.ActualTone, "zero affordable actual gray");

        // Paused: cost still Price*Q reference, actual 0, notice game paused.
        var pausedQ = new ShopQuote(2001, 12, 43800, true, true, false);
        var paused = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, true, 4, 12, pausedQ, false, 300, 3, 43800));
        Equal("48 点", paused.Cost, "paused cost still shows full Price*Q (not ShopQuote.Cost=0)");
        Equal("0 件 / 0 点", paused.Actual, "paused actual is 0");
        Equal("游戏已暂停", paused.Notice, "paused notice");
        Equal(QuoteTone.Warning, paused.NoticeTone, "paused warning tone");

        // Locked: notice not unlocked.
        var lockedQ = new ShopQuote(2201, 12, 43800, false, false, false);
        var locked = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "...", true, true, true, 4, 12, lockedQ, false, 50, 1, 43800));
        Equal("尚未解锁", locked.Notice, "locked notice");
        Equal(QuoteTone.Warning, locked.NoticeTone, "locked warning tone");

        // Unlisted: all numeric cells dash in gray, notice Not exchangeable.
        var unlistedQ = new ShopQuote(0, 0, 0, false, false, false);
        var unlistedZh = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "铁矿", false, true, true, 1, 12, unlistedQ, false, 100, 1, 43800));
        Equal("-", unlistedZh.Price, "unlisted price dash");
        Equal("-", unlistedZh.Affordable, "unlisted affordable dash");
        Equal("-", unlistedZh.Cost, "unlisted cost dash");
        Equal("-", unlistedZh.Actual, "unlisted actual dash");
        Equal("不可兑换", unlistedZh.Notice, "unlisted notice zh");
        Equal(ReplicatorQuoteLayout.LabelColor, unlistedZh.PriceColor, "unlisted price gray");
        var unlistedEn = ReplicatorQuoteFormatter.Build(new QuoteInputs(false, "Iron Ore", false, true, true, 1, 12, unlistedQ, false, 100, 1, 43800));
        Equal("Not exchangeable", unlistedEn.Notice, "unlisted notice en");

        // Invalid typed quantity: cost/actual dash, input hint.
        var invalid = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, false, 4, 12, readyQ, false, 300, 3, 43800));
        Equal("-", invalid.Cost, "invalid qty cost dash");
        Equal("-", invalid.Actual, "invalid qty actual dash");
        Equal("请输入 1-1000", invalid.Notice, "invalid qty notice");
        Equal("Enter 1-1000", ReplicatorQuoteFormatter.Build(new QuoteInputs(false, "Belt", true, true, false, 4, 12, readyQ, false, 300, 3, 43800)).Notice, "en invalid input hint");

        // Context inactive.
        var inactive = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, false, true, 4, 12, unlistedQ, false, 300, 3, 43800));
        Equal("当前无法兑换", inactive.Notice, "context inactive notice");
        Equal("4 点", inactive.Price, "price still known when context temporarily inactive");

        // Sandbox free + batch: cost 0, actual Q items / 0 pts, notice contains exact 每组 N 件.
        var freeBatchQ = new ShopQuote(2001, 300, 43800, true, false, true);
        var freeBatch = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, true, 4, 300, freeBatchQ, true, 300, 300, 43800));
        Equal("0 点", freeBatch.Cost, "sandbox batch cost 0");
        Equal("300 件 / 0 点", freeBatch.Actual, "sandbox batch actual 300 / 0");
        Check(freeBatch.Notice.Contains("每组 300 件"), "sandbox batch notice contains exact 每组 300 件");
        Equal(QuoteTone.Cyan, freeBatch.NoticeTone, "sandbox free notice cyan tone");

        var free201 = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, true, 4, 201, new ShopQuote(2001, 201, 43800, true, false, true), true, 300, 300, 43800));
        Equal("201 件 / 0 点", free201.Actual, "sandbox non-multiple 201 actual");
        Check(free201.Notice.Contains("每组 300 件"), "sandbox batch mode notice keeps group definition");

        var freeDirect = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, true, 4, 5, new ShopQuote(2001, 5, 43800, true, false, true), false, 300, 1, 43800));
        Equal("沙盒免费：不消耗点数", freeDirect.Notice, "sandbox direct-obtain free notice");
        var freePaused = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, true, 4, 5, new ShopQuote(2001, 5, 43800, true, true, true), false, 300, 1, 43800));
        Equal("游戏已暂停", freePaused.Notice, "sandbox free does not bypass pause gate");
        Equal(QuoteTone.Warning, freePaused.NoticeTone, "sandbox paused warning tone");

        // Sandbox with Directly obtain OFF (SandboxFree(false)) -> normal point cost & green actual.
        Equal(QuoteTone.Green, vEn.ActualTone, "en actual ready uses green theme tone");
        var sbOffQ = new ShopQuote(2001, 12, 43800, true, false, ShopRules.SandboxFree(true, false));
        var sbOffView = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "传送带", true, true, true, 4, 12, sbOffQ, false, 300, 3, 43800));
        Equal(ShopStatus.Ready, sbOffQ.Status, "sandbox direct-obtain OFF with balance 43800 is Ready");
        Equal("48 点", sbOffView.Cost, "sandbox direct-obtain OFF order total charges normal 48 pts");
        Equal("12 件 / 48 点", sbOffView.Actual, "sandbox direct-obtain OFF actual shows normal points");
        Equal("对应原生倍率 4x", sbOffView.Notice, "sandbox direct-obtain OFF notice uses normal multiplier hint");
        Equal(QuoteTone.Green, sbOffView.ActualTone, "sandbox direct-obtain OFF ready actual is green");

        // Large balance / affordable formatted compactly with M suffix (never overflows).
        var big = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "轨道采集器", true, true, true, 101983, 1000, new ShopQuote(2105, 1000, 999999999999L, true, false, false), false, 50, 1, 999999999999L));
        Check(!big.Points.Contains(",") || big.Points.Length <= 8, "large points compact M/G format: " + big.Points);
        Check(big.Points.Length <= 8 && big.Affordable.Length <= 16, "large numbers fit fixed columns");

        // QuoteInputs value equality (for per-frame string-allocation suppression).
        var inA = new QuoteInputs(true, "传送带", true, true, true, 4, 12, readyQ, false, 300, 3, 43800);
        var inB = new QuoteInputs(true, "传送带", true, true, true, 4, 12, readyQ, false, 300, 3, 43800);
        var inC = new QuoteInputs(true, "传送带", true, true, true, 4, 13, new ShopQuote(2001, 13, 43800, true, false, false), false, 300, 3, 43800);
        Check(inA.Equals(inB), "identical QuoteInputs equal (skip rebuild)");
        Check(!inA.Equals(inC), "quantity change invalidates QuoteInputs cache");

        // Color palette matches native serialized hex values.
        Equal(new Rgba32(0xFF, 0x72, 0x25, 0xD6), ReplicatorQuoteLayout.WarningColor, "warning color = native warningTextColor");
        Equal(new Rgba32(0x61, 0xD8, 0xFF, 0xD6), ReplicatorQuoteLayout.CyanColor, "cyan = native mainTaskTextColor");
        Equal(new Rgba32(0xFD, 0x96, 0x5E, 0xC1), ReplicatorQuoteLayout.OrangeColor, "orange = native times-value color");
        Equal(new Rgba32(0x96, 0x96, 0x96, 0xFF), ReplicatorQuoteLayout.LabelColor, "label gray = queue label color");
        Equal(new Rgba32(0xFD, 0x96, 0x5E, 0xFF), ReplicatorQuoteLayout.HeroToneColor(QuoteTone.Orange), "hero orange opaque");
        Equal(new Rgba32(0x61, 0xD8, 0xFF, 0xFF), ReplicatorQuoteLayout.HeroToneColor(QuoteTone.Cyan), "hero cyan opaque");
        Equal(new Rgba32(0xFF, 0x72, 0x25, 0xFF), ReplicatorQuoteLayout.HeroToneColor(QuoteTone.Warning), "hero warning opaque");
        Equal(new Rgba32(0xFF, 0xFF, 0xFF, 0xFF), ReplicatorQuoteLayout.HeroToneColor(QuoteTone.White), "hero white opaque");
        Equal(new Rgba32(0x63, 0xE8, 0x8B, 0xFF), ReplicatorQuoteLayout.HeroToneColor(QuoteTone.Green), "hero green opaque");
        Equal(new Rgba32(0x63, 0xE8, 0x8B, 0xB4), ReplicatorQuoteLayout.AccentGreen, "card 3 accent green alpha 0xB4");

        // Window title / action labels helper.
        Equal("建筑商店", ReplicatorQuoteLayout.WindowTitle(true, true), "zh exchange title");
        Equal("Building shop", ReplicatorQuoteLayout.WindowTitle(true, false), "en exchange title");
        Equal("兑换", ReplicatorQuoteLayout.ActionLabel(true, true), "zh exchange action");
        Equal("Redeem", ReplicatorQuoteLayout.ActionLabel(true, false), "en exchange action");
        Equal("Shop mode", ReplicatorQuoteLayout.ToggleLabel(false), "en toggle label");
    }
}
