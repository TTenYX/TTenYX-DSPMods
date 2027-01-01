using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Bridge = ItemExchanger.IcarusIIBridge;

public sealed partial class ReplicatorProbe
{
    private const int MvMatrix = 6006, MvPrice = 2338;
    private static readonly Color32 MvCyan = new(0x61, 0xD8, 0xFF, 0xFF), MvPoor = new(0xFF, 0x70, 0x69, 0xFF);
    private static readonly FieldInfo MvButtonTipField = AccessTools.Field(typeof(UIButton), "tip");
    private static readonly Type MvHoverType = typeof(Bridge).Assembly.GetType("ItemExchanger.ExchangeHoverTip");
    private static readonly FieldInfo MvHoverTipField = MvHoverType?.GetField("_tip", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo MvScaleField = AccessTools.Field(typeof(UICanvasScalerHandler), "_uiLayoutHeight_config");

    private static readonly string[] MvTipIds = { "auto", "period", "amount" };
    private static readonly string[] MvZhTitles = { "物品兑换与回收", "兑换周期", "目标件数" };
    private static readonly string[] MvEnTitles = { "Exchange and recycling", "Exchange cycle", "Target amount" };
    private static readonly string[][] MvZhCopy =
    {
        new[] { "传送带", "回收", "入账", "兑换", "消耗点数", "过滤器" },
        new[] { "固定为 60 秒", "关闭自动兑换", "可调整", "不等满 60 秒" },
        new[] { "每个周期", "兑换或回收", "件数上限", "传送带", "供电", "可用点数" }
    };
    private static readonly string[][] MvEnCopy =
    {
        new[] { "on the belt", "Recycle items to earn points", "actually output", "using the filter" },
        new[] { "fixed at 60 seconds", "Turn off automatic exchange", "do not wait" },
        new[] { "exchange or recycle per cycle", "belt and power supply", "available points" }
    };
    private static readonly string[] MvNativeTitles = { "流速器沙盒模式提示标题", "监测周期提示", "目标流量提示" };
    private static readonly string[] MvNativeBodies = { "流速器沙盒模式提示描述", "监测周期提示描述", "目标流量提示描述" };

    private readonly UIButton.TipSettings[] _mvNativeTips = new UIButton.TipSettings[3];
    private RectTransform _mvFrame;
    private Vector2 _mvOriginalPosition, _mvCenteredPosition;
    private int _mvOriginalFilter, _mvOriginalTicks, _mvOriginalAmount, _mvOriginalLanguage, _mvRawScale;
    private double _mvOriginalAccumulator;
    private long _mvOriginalBalance;
    private bool _mvOriginalSandbox, _mvOriginalPeriodInteractable;
    private UIButton _mvTipOwner;
    private PointerEventData _mvSettingEvent, _mvHelpEvent;
    private UIButtonTip _mvOpenedHelp;
    private Rect _mvQuestionBefore, _mvHelpBefore;
    private string _mvSettingHit, _mvHelpHit;
    private bool _mvNativeRendered = true;
    private readonly string[] _mvNativeRenderedDetails = new string[3];

    private static bool MvShown(UIButtonTip tip) => tip != null && tip.isActiveAndEnabled && tip.gameObject.activeInHierarchy;
    private static string MvPixels(Rect rect) => $"{rect.xMin:F1},{Screen.height - rect.yMax:F1},{rect.width:F1},{rect.height:F1}";
    private static PointerEventData MvPointer(RaycastResult hit, Vector2 point) => new(EventSystem.current)
    {
        position = point, pressPosition = point, button = PointerEventData.InputButton.Left,
        pointerCurrentRaycast = hit, pointerPressRaycast = hit
    };

    private RectTransform MvQuestion => McRect("iex-monitor-help");
    private UIButtonTip MvHelp => MvQuestion != null && MvHoverType != null && MvHoverTipField != null &&
        MvQuestion.GetComponent(MvHoverType) is Component hover ? MvHoverTipField.GetValue(hover) as UIButtonTip : null;
    private static UIButtonTip MvNativeTip(UIButton owner) => owner != null ? MvButtonTipField?.GetValue(owner) as UIButtonTip : null;
    private Transform MvCloseButton => _mvFrame.Find("panel-bg/btn-box/close-wnd-btn");

    private UIButton MvSettingOwner(int i) => i switch
    {
        0 => McWindow.spawnGroup.GetComponent<UIButton>(),
        1 => McWindow.periodSlider.transform.parent.GetComponent<UIButton>(),
        2 => McWindow.cargoFlowSlider.transform.parent.GetComponent<UIButton>(),
        _ => throw new ArgumentOutOfRangeException(nameof(i))
    };

    private void MvMoveToScreenPoint(RectTransform anchor, Vector2 position)
    {
        Canvas.ForceUpdateCanvases();
        Rect frame = ScreenBounds(_mvFrame);
        Vector2 delta = position - ScreenBounds(anchor).center;
        _mvFrame.anchoredPosition += new Vector2(delta.x * _mvFrame.rect.width / frame.width,
            delta.y * _mvFrame.rect.height / frame.height);
        Canvas.ForceUpdateCanvases();
    }

    private void MvCheckTopSwitch(bool enabled)
    {
        UISwitch source = Ui.replicator.batchSwitch != null ? Ui.replicator.batchSwitch : Ui.replicator.instantItemSwitch;
        var track = McRect("iex-monitor-top-track")?.GetComponent<Image>();
        var thumb = McRect("iex-monitor-top-thumb")?.GetComponent<Image>();
        var expected = source == null ? default : enabled ? source.onBarColor : source.offBarColor;
        bool trackOk = track != null && track.isActiveAndEnabled && !track.raycastTarget && source?.barImg != null &&
            track.material == source.barImg.material && track.material != track.defaultMaterial &&
            track.sprite == source.barImg.sprite && track.type == source.barImg.type && ColorDist(track.color, expected) <= .003f;
        bool thumbOk = track != null && thumb != null && thumb.isActiveAndEnabled && !thumb.raycastTarget && source?.thumbImg != null &&
            thumb.sprite == source.thumbImg.sprite && thumb.material == source.thumbImg.material &&
            (thumb.rectTransform.rect.size - source.thumbImg.rectTransform.rect.size).sqrMagnitude < .04f &&
            (thumb.rectTransform.rect.size - new Vector2(16f, 16f)).sqrMagnitude < .04f &&
            (enabled ? ScreenBounds(thumb.rectTransform).center.x > ScreenBounds(track.rectTransform).center.x :
                       ScreenBounds(thumb.rectTransform).center.x < ScreenBounds(track.rectTransform).center.x);
        Check(McTop.isOn == enabled && trackOk && thumbOk, enabled ? "monitor-cycle-switch-on" : "monitor-cycle-switch-off",
            $"rail={track?.color}/{expected}; sprite={track?.sprite?.name}; mat={track?.material?.name}/{source?.barImg?.material?.name}; " +
            $"trackOk={trackOk}; thumbOk={thumbOk}; thumb={thumb?.rectTransform.rect.size}");
    }

    private void MvCheckPricePadding()
    {
        Canvas.ForceUpdateCanvases();
        var product = McRect("iex-monitor-product-card");
        var shared = McRect("iex-monitor-shared-card");
        var icon = McRect("iex-monitor-item-slot");
        var filter = McRect("iex-monitor-filter-hit");
        var price = McText("iex-monitor-unit-price");
        var label = McText("iex-monitor-unit-price-label");
        bool found = product != null && shared != null && icon != null && filter != null && price != null && label != null;
        Rect p = found ? ScreenBounds(product) : Rect.zero;
        Rect unit = found ? ScreenBounds(price.rectTransform) : Rect.zero;
        Rect caption = found ? ScreenBounds(label.rectTransform) : Rect.zero;
        float pad = found ? (Mathf.Min(unit.yMin, caption.yMin) - p.yMin) / (p.height / product.rect.height) : -1f;
        bool aligned = found && product.gameObject.activeInHierarchy && Math.Abs(product.rect.height - 76f) < .5f &&
            Math.Abs(filter.rect.height - 76f) < .5f && Array.TrueForAll(new[] { shared, icon, filter }, rect =>
                Mathf.Abs(ScreenBounds(rect).yMin - p.yMin) <= 1f && Mathf.Abs(ScreenBounds(rect).yMax - p.yMax) <= 1f);
        Check(McSizeIs(620f) && aligned && McTextFits(price) && McTextFits(label) && price.text == "2,338 点/件" &&
            McContains(p, unit, .5f) && McContains(p, caption, .5f) && pad >= 12f, "monitor-cycle-price-padding",
            $"card={MvPixels(p)}; price={MvPixels(unit)}; label={MvPixels(caption)}; padding={pad:F2}u; aligned={aligned}");
    }

    private void MvCheckActiveControls()
    {
        Canvas.ForceUpdateCanvases();
        bool gate = McTryHit<IPointerClickHandler>(McGate.transform, out _, out _, out var gateHit);
        bool mode = McTryHit<IPointerClickHandler>(McWindow.spawnSwitch.uiButton.transform, out _, out _, out var modeHit);
        bool period = McTryHit<IPointerEnterHandler>(McWindow.periodSlider.transform, out _, out _, out var periodHit);
        bool amount = McTryHit<IPointerDownHandler>(McWindow.cargoFlowSlider.transform, out _, out _, out var amountHit);
        bool input = McTryHit<IPointerClickHandler>(McWindow.cargoFlowInputField.transform, out _, out _, out var inputHit);
        bool system = McTryHit<IPointerClickHandler>(McWindow.systemWarningCombo.transform, out _, out _, out var systemHit);
        bool sound = McTryHit<IPointerClickHandler>(McWindow.speakerWarningCombo.transform, out _, out _, out var soundHit);
        var periodFill = McWindow.periodSlider.fillRect?.GetComponent<Graphic>();
        bool muted = periodFill != null && periodFill.material == periodFill.defaultMaterial &&
             ((Color32)periodFill.color).Equals(new Color32(123, 144, 166, 255));
        Check(McGate.isOn && gate && mode && period && amount && input && system && sound && muted &&
            !McWindow.periodSlider.interactable && McWindow.cargoFlowSlider.interactable && McWindow.cargoFlowInputField.interactable,
            "monitor-cycle-active-control-rays", $"period interactable={McWindow.periodSlider.interactable}; muted={muted}; " +
             $"periodFillTopDown={MvPixels(periodFill != null ? ScreenBounds(periodFill.rectTransform) : Rect.zero)}; " +
            $"{gateHit}; {modeHit}; {periodHit}; {amountHit}; {inputHit}; {systemHit}; {soundHit}");
    }

    private void MvCheckBalance(string key, long balance, bool zh = true)
    {
        var status = McText("iex-monitor-state");
        var points = McText("iex-monitor-shared-value");
        var accent = McRect("iex-monitor-state-accent")?.GetComponent<Image>();
        var mode = McText("iex-monitor-generate-label");
        bool poor = balance < MvPrice;
        string expected = zh ? "按实际输出消耗点数" + (poor ? "，当前点数不足" : "") :
            "Points are spent on actual output" + (poor ? "; not enough points" : "");
        var tone = poor ? MvPoor : MvCyan;
        Check(McLayoutActive && McWindow.monitorId == _mcId && McMonitor.spawnItemOperator == 1 &&
            McMonitor.cargoFilter == MvMatrix && McMonitor.curPeriodTickCount == 3600 && McMonitor.targetCargoBytes == 3600 &&
            Bridge.GetUnitPrice(MvMatrix) == MvPrice && Bridge.Balance() == balance && McStack(MonitorOutput, MvMatrix) == 4 &&
            McTextFits(status) && status.text == expected && ((Color32)status.color).Equals(tone) &&
            accent != null && ((Color32)accent.color).Equals(tone) && McTextFits(points) &&
            points.text == balance.ToString("N0", CultureInfo.InvariantCulture) && McTextFits(mode) &&
            mode.text == (zh ? "兑换" : "Exchange"), key,
            $"points={points?.text}; state={status?.text}; color={status?.color}; mode={mode?.text}; " +
            $"filter={McMonitor.cargoFilter}; period={McMonitor.curPeriodTickCount}; amount={McMonitor.targetCargoBytes}; " +
            $"statusTopDown={MvPixels(status != null ? ScreenBounds(status.rectTransform) : Rect.zero)}");
    }

    private void MvEnterSetting(int i)
    {
        Canvas.ForceUpdateCanvases();
        _mvTipOwner = MvSettingOwner(i);
        _mvSettingEvent = null;
        Transform ray = i == 1 ? McWindow.periodSlider.transform : i == 2 ? McWindow.cargoFlowSlider.transform : _mvTipOwner?.transform;
        if (!McTryHit<IPointerEnterHandler>(ray, out var hit, out var point, out _mvSettingHit) ||
            _mvTipOwner == null || !_mvTipOwner.isActiveAndEnabled) return;
        _mvSettingEvent = MvPointer(hit, point);
        // EventSystem hover notifies all ancestors. ExecuteHierarchy would stop
        // at the slider/checkbox's own handler, before reaching the native row.
        ExecuteEvents.Execute(_mvTipOwner.gameObject, _mvSettingEvent, ExecuteEvents.pointerEnterHandler);
    }

    private void MvExitSetting()
    {
        if (_mvTipOwner != null && _mvSettingEvent != null)
            ExecuteEvents.Execute(_mvTipOwner.gameObject, _mvSettingEvent, ExecuteEvents.pointerExitHandler);
        _mvTipOwner = null;
        _mvSettingEvent = null;
    }

    private bool MvReadSetting(string title, string[] bodyFragments, out string detail)
    {
        var tip = MvNativeTip(_mvTipOwner);
        string actualTitle = tip?.titleComp?.text;
        string body = tip?.subTextComp?.text ?? "";
        Rect bounds = MvShown(tip) ? ScreenBounds(tip.trans) : Rect.zero;
        bool copy = actualTitle == title && Array.TrueForAll(bodyFragments, part => body.IndexOf(part, StringComparison.Ordinal) >= 0);
        detail = $"hit={_mvSettingHit}; title={actualTitle}; body={body.Replace('\n', '/').Replace('\r', ' ')}; " +
            $"topDown={MvPixels(bounds)}; enter={_mvTipOwner?.pointerEnterTime:F2}";
        return _mvSettingEvent != null && MvShown(tip) && tip.titleComp != null && tip.titleComp.isActiveAndEnabled &&
            tip.subTextComp != null && tip.subTextComp.isActiveAndEnabled &&
            McContains(new Rect(0f, 0f, Screen.width, Screen.height), bounds) && copy;
    }

    private void MvAddSettingStep(int i, bool zh, bool native = false)
    {
        string suffix = $"{MvTipIds[i]}-{(native ? "native" : zh ? "zh" : "en")}";
        Do("cycle-enter-" + suffix, () => MvEnterSetting(i));
        WaitUntil("cycle-hover-" + suffix, .95f, 8, () => MvShown(MvNativeTip(_mvTipOwner)));
        Do("cycle-read-" + suffix, () =>
        {
            if (native)
            {
                _mvNativeRendered &= MvReadSetting(MvNativeTitles[i].Translate(),
                    new[] { MvNativeBodies[i].Translate() }, out _mvNativeRenderedDetails[i]);
                return;
            }
            string title = (zh ? MvZhTitles : MvEnTitles)[i];
            bool content = MvReadSetting(title, (zh ? MvZhCopy : MvEnCopy)[i], out var detail);
            Check(content, "monitor-cycle-tip-" + suffix, detail);
            if (zh) Capture("monitor-cycle-tip-" + MvTipIds[i]);
        });
        if (zh && !native) Wait(0f, 12);
        Do("cycle-exit-" + suffix, MvExitSetting);
    }

    private void MvEnterHelp()
    {
        Canvas.ForceUpdateCanvases();
        _mvHelpEvent = null;
        if (!McTryHit<IPointerEnterHandler>(MvQuestion, out var hit, out var point, out _mvHelpHit)) return;
        _mvHelpEvent = MvPointer(hit, point);
        ExecuteEvents.Execute(MvQuestion.gameObject, _mvHelpEvent, ExecuteEvents.pointerEnterHandler);
    }

    private void MvExitHelp()
    {
        if (MvQuestion != null && _mvHelpEvent != null)
            ExecuteEvents.Execute(MvQuestion.gameObject, _mvHelpEvent, ExecuteEvents.pointerExitHandler);
        _mvHelpEvent = null;
    }

    private bool MvHelpAtQuestion(bool unclamped, out Rect q, out Rect tipBox, out string detail)
    {
        Canvas.ForceUpdateCanvases();
        var tip = MvHelp;
        q = MvQuestion != null ? ScreenBounds(MvQuestion) : Rect.zero;
        tipBox = MvShown(tip) ? ScreenBounds(tip.trans) : Rect.zero;
        float scale = q.height / 18f;
        float below = (q.yMin - tipBox.yMax) / scale, above = (tipBox.yMin - q.yMax) / scale;
        bool gap = (below >= 1f && below <= 15f) || (!unclamped && above >= 1f && above <= 15f);
        bool horizontal = unclamped ? Math.Abs((tipBox.xMax - q.xMax) / scale - 2f) <= 3f :
            tipBox.xMin <= q.center.x + 16f * scale && tipBox.xMax >= q.center.x - 16f * scale;
        detail = $"hit={_mvHelpHit}; q={MvPixels(q)}; tip={MvPixels(tipBox)}; below={below:F1}u; above={above:F1}u; " +
            $"title={tip?.titleComp?.text}; scale={scale:F3}";
        return MvShown(tip) && scale > 0f && gap && horizontal && !tipBox.Overlaps(q) &&
            McContains(new Rect(0f, 0f, Screen.width, Screen.height), tipBox);
    }

    private void MvAddHelpSteps()
    {
        Do("cycle-help-enter", MvEnterHelp);
        Wait(0f, 5);
        Do("cycle-help-initial-position", () =>
        {
            _mvOpenedHelp = MvHelp;
            bool anchored = MvHelpAtQuestion(true, out _mvQuestionBefore, out _mvHelpBefore, out var detail);
            string body = _mvOpenedHelp?.subTextComp?.text ?? "";
            Check(_mvHelpEvent != null && anchored && body.Contains("自动兑换") && body.Contains("回收") &&
                !body.Contains("消耗全部货物") && !body.Contains("生成前"), "monitor-cycle-help-anchored", detail);
            _mvFrame.anchoredPosition += new Vector2(86f, 36f);
        });
        Wait(0f, 6);
        Do("cycle-help-visible-move", () =>
        {
            bool anchored = MvHelpAtQuestion(true, out var q, out var t, out var detail);
            Vector2 dq = q.center - _mvQuestionBefore.center, dt = t.center - _mvHelpBefore.center;
            bool menu = McTryHit<IPointerClickHandler>(McWindow.menuButton?.button?.transform, out _, out _, out var menuHit);
            bool close = McTryHit<IPointerClickHandler>(MvCloseButton, out _, out _, out var closeHit);
            Check(anchored && MvHelp == _mvOpenedHelp && dq.sqrMagnitude > 1600f && Vector2.Distance(dq, dt) <= 2f && menu && close,
                "monitor-cycle-help-follows-visible", $"delta owner={dq}; delta tip={dt}; {detail}; {menuHit}; {closeHit}");
            _mvQuestionBefore = q;
            _mvHelpBefore = t;
            Capture("monitor-cycle-help-moved");
        });
        Wait(0f, 12);
        Do("cycle-help-exit-and-move", () =>
        {
            MvExitHelp();
            _mvFrame.anchoredPosition = _mvCenteredPosition + new Vector2(-80f, -24f);
        });
        Wait(0f, 4);
        Do("cycle-help-reenter", MvEnterHelp);
        Wait(0f, 4);
        Do("cycle-help-reentered-position", () =>
        {
            bool anchored = MvHelpAtQuestion(true, out var q, out var t, out var detail);
            Check(_mvHelpEvent != null && anchored && Vector2.Distance(q.center, _mvQuestionBefore.center) > 60f &&
                Vector2.Distance(q.center - _mvQuestionBefore.center, t.center - _mvHelpBefore.center) <= 2f,
                "monitor-cycle-help-reenter", detail);
            _mvQuestionBefore = q;
            _mvOpenedHelp = MvHelp;
            int height = UICanvasScalerHandler.uiLayoutHeight;
            UICanvasScalerHandler.uiLayoutHeight = height < 1200 ? height + 180 : height - 180;
        });
        Wait(0f, 12);
        Do("cycle-help-visible-rescale", () =>
        {
            try
            {
                bool anchored = MvHelpAtQuestion(true, out var q, out _, out var detail);
                Check(anchored && MvHelp == _mvOpenedHelp && _mvQuestionBefore.width > 0f &&
                    Math.Abs(q.width / _mvQuestionBefore.width - 1f) >= .08f,
                    "monitor-cycle-help-scale", $"priorWidth={_mvQuestionBefore.width:F2}; {detail}");
            }
            finally { UICanvasScalerHandler.uiLayoutHeight = _mvRawScale; }
        });
        Wait(0f, 10);
        Do("cycle-help-edge-shift", () => MvMoveToScreenPoint(MvQuestion, new Vector2(20f, 32f)));
        Wait(0f, 6);
        Do("cycle-help-edge-check", () =>
        {
            bool anchored = MvHelpAtQuestion(false, out var q, out var t, out var detail);
            Check(anchored && MvHelp == _mvOpenedHelp && q.xMin >= 0f && q.xMax < 40f &&
                t.width > q.xMax * 2f && t.yMin > q.yMax, "monitor-cycle-help-screen-edge", detail);
            _mvFrame.anchoredPosition = _mvCenteredPosition;
        });
        Wait(0f, 7);
        Do("cycle-help-close-window", () =>
        {
            var tip = MvHelp;
            bool wasShowing = MvShown(tip);
            string click = "close not reachable";
            if (McTryHit<IPointerClickHandler>(MvCloseButton, out _, out _, out _)) click = McClick(MvCloseButton);
            Check(wasShowing && !McWindow.gameObject.activeInHierarchy && !MvShown(tip), "monitor-cycle-help-closed",
                $"wasShowing={wasShowing}; visibleAfterClose={MvShown(tip)}; {click}");
            MvExitHelp();
            if (McWindow.active) Ui.ShutMonitorWindow();
            McOpen(_mcId);
            if (McTop.isOn) McClick(McTop.transform);
            // Sandbox exposes the original native spawn row while the mod is off.
            GameMain.sandboxToolsEnabled = true;
        });
        Wait(.12f, 10);
    }

    private void AddMonitorCycleVisualSteps()
    {
        Do("cycle-visual-prepare", () =>
        {
            if (!McEnabled || !McLayoutActive || McMonitor.spawnItemOperator != 0 || McCargoCount() != 0)
                throw new InvalidOperationException("visual probe requires an opted-in idle monitor and empty parked path");
            _mvFrame = McWindow.monitorWindowRect;
            _mvOriginalPosition = _mvFrame.anchoredPosition;
            _mvOriginalFilter = McMonitor.cargoFilter;
            _mvOriginalTicks = McMonitor.curPeriodTickCount;
            _mvOriginalAmount = McMonitor.targetCargoBytes;
            _mvOriginalAccumulator = McMonitor.spawnItemAccumulator;
            _mvOriginalLanguage = Localization.CurrentLanguageLCID;
            _mvOriginalBalance = Bridge.Balance();
            _mvOriginalSandbox = GameMain.sandboxToolsEnabled;
            _mvOriginalPeriodInteractable = McWindow.periodSlider.interactable;
            _mvRawScale = (int)(MvScaleField?.GetValue(null) ?? UICanvasScalerHandler.uiLayoutHeight);
            Localization.CurrentLanguageLCID = Localization.LCID_ZHCN;
            MvMoveToScreenPoint(_mvFrame, new Vector2(Screen.width * .55f, Screen.height * .54f));
            _mvCenteredPosition = _mvFrame.anchoredPosition;
            McClick(McTop.transform);
        });
        Wait(0f, 6);
        Do("cycle-visual-off-style", () =>
        {
            MvCheckTopSwitch(false);
            for (int i = 0; i < _mvNativeTips.Length; i++)
                if (MvSettingOwner(i) is UIButton owner) _mvNativeTips[i] = owner.tips;
            McClick(McTop.transform);
        });
        Wait(0f, 7);
        Do("cycle-visual-on-style", () =>
        {
            MvCheckTopSwitch(true);
            // A full stack at the native output cell prevents transactions without
            // turning the fixture's power off or changing the 360 item preset.
            McSeed(MonitorOutput, MvMatrix, 4);
            McFilter(MvMatrix);
            McClick(McGate.transform);
        });
        // The previously inactive native UISwitch registers its click handler in
        // Start and joins the canvas hit stack after the gate activation frame.
        Wait(.10f, 8);
        Do("cycle-visual-mode-switch", () =>
        {
            McClick(McWindow.spawnSwitch.uiButton.transform);
            Points(642);
        });
        Wait(0f, 12);
        Do("cycle-visual-start-poor", () =>
        {
            MvCheckPricePadding();
            MvCheckActiveControls();
            MvCheckBalance("monitor-cycle-balance-initial-poor", 642);
            Capture("monitor-cycle-exchange-poor");
        });
        Wait(0f, 12);
        Do("cycle-visual-points-exact", () => Points(MvPrice));
        Wait(0f, 6);
        Do("cycle-visual-exact-check", () =>
        {
            MvCheckBalance("monitor-cycle-balance-exact-price", MvPrice);
            Points(5898);
        });
        Wait(0f, 8);
        Do("cycle-visual-can-afford", () =>
        {
            MvCheckBalance("monitor-cycle-balance-affordable", 5898);
            Capture("monitor-cycle-exchange-affordable");
        });
        Wait(0f, 12);
        Do("cycle-visual-points-back-below", () => Points(642));
        Wait(0f, 6);
        Do("cycle-visual-poor-again", () =>
        {
            MvCheckBalance("monitor-cycle-balance-crosses-back", 642);
            Points(5898);
        });
        for (int i = 0; i < MvTipIds.Length; i++) MvAddSettingStep(i, zh: true);
        Do("cycle-visual-switch-en", () =>
        {
            Points(642);
            Localization.CurrentLanguageLCID = Localization.LCID_ENUS;
        });
        Wait(.13f, 10);
        Do("cycle-visual-exchange-en", () => MvCheckBalance("monitor-cycle-exchange-en", 642, zh: false));
        for (int i = 0; i < MvTipIds.Length; i++) MvAddSettingStep(i, zh: false);
        Do("cycle-visual-switch-zh", () =>
        {
            Points(5898);
            Localization.CurrentLanguageLCID = Localization.LCID_ZHCN;
        });
        Wait(.13f, 10);
        MvAddHelpSteps();
        Do("cycle-visual-originals-check", () =>
        {
            bool restored = !McEnabled && !McLayoutActive && McWindow.periodSlider.interactable == _mvOriginalPeriodInteractable;
            for (int i = 0; i < _mvNativeTips.Length; i++)
            {
                var owner = MvSettingOwner(i);
                restored &= owner != null && owner.tips.Equals(_mvNativeTips[i]) &&
                    (owner.tips.tipTitle ?? "").Translate() == MvNativeTitles[i].Translate() &&
                    (owner.tips.tipText ?? "").Translate() == MvNativeBodies[i].Translate();
            }
            Check(restored, "monitor-cycle-tip-restore-originals", "all three original native settings restored after turning exchange off");
        });
        for (int i = 0; i < MvTipIds.Length; i++) MvAddSettingStep(i, zh: true, native: true);
        Do("cycle-visual-native-rendered-and-restore", () =>
        {
            Check(_mvNativeRendered, "monitor-cycle-tip-native-rendered", string.Join(" | ", _mvNativeRenderedDetails));
            McClearPath();
            McMonitor.SetSpawnOperator(0);
            McMonitor.SetPeriodTickCount(_mvOriginalTicks);
            McMonitor.SetTargetCargoBytes(_mvOriginalAmount);
            GameMain.sandboxToolsEnabled = _mvOriginalSandbox;
            Localization.CurrentLanguageLCID = _mvOriginalLanguage;
            UICanvasScalerHandler.uiLayoutHeight = _mvRawScale;
            Points(_mvOriginalBalance);
            McFilter(_mvOriginalFilter);
            if (!McTop.isOn) McClick(McTop.transform);
            McMonitor.spawnItemAccumulator = _mvOriginalAccumulator;
            _mvFrame.anchoredPosition = _mvOriginalPosition;
        });
        Wait(0f, 9);
        Do("cycle-visual-fixture-restored", () =>
        {
            Check(McEnabled && McLayoutActive && McWindow.monitorId == _mcId && McMonitor.spawnItemOperator == 0 &&
                !McGate.isOn && !MvShown(MvHelp) && McMonitor.cargoFilter == _mvOriginalFilter &&
                McMonitor.curPeriodTickCount == _mvOriginalTicks && McMonitor.targetCargoBytes == _mvOriginalAmount &&
                McMonitor.spawnItemAccumulator == _mvOriginalAccumulator && McCargoCount() == 0 &&
                Bridge.Balance() == _mvOriginalBalance && GameMain.sandboxToolsEnabled == _mvOriginalSandbox &&
                Localization.CurrentLanguageLCID == _mvOriginalLanguage && McWindow.periodSlider.interactable == _mvOriginalPeriodInteractable &&
                Vector2.Distance(_mvFrame.anchoredPosition, _mvOriginalPosition) < .1f,
                "monitor-cycle-visual-fixture-restored", $"balance={Bridge.Balance()}; op={McMonitor.spawnItemOperator}; " +
                $"period={McMonitor.curPeriodTickCount}; amount={McMonitor.targetCargoBytes}; filter={McMonitor.cargoFilter}; cargo={McCargoCount()}");
        });
    }
}
