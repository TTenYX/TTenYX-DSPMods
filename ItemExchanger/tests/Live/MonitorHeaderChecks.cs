using System;
using UnityEngine;
using UnityEngine.EventSystems;

public sealed partial class ReplicatorProbe
{
    private Vector2 _headerSpeakerOldPosition;
    private int _headerSpeakerOldIndex;
    private bool _headerSpeakerPrepared;

    private void McCheckHeaderBand(string key, bool correctState)
    {
        Canvas.ForceUpdateCanvases();
        var frame = McWindow.monitorWindowRect;
        var toggle = McTop.transform;
        var help = McRect("iex-monitor-help");
        var label = McText("flow-trade-exchange-label");
        var divider = McRect("iex-monitor-title-divider");
        var menu = McWindow.menuButton;
        if (frame == null || help == null || label == null || menu == null)
        {
            Check(false, key, "Missing a header template");
            return;
        }
        Rect wb = ScreenBounds(frame), sw = ScreenBounds(toggle), q = ScreenBounds(help), text = ScreenBounds(label.rectTransform),
            menuBox = ScreenBounds(menu.transform);
        float sy = wb.height / frame.rect.height;
        float sx = wb.width / frame.rect.width;
        // At the switch x, the stock framed shelf is inset ~31 UI units.
        // The divider sits at y=56; use screen-space corners, not authored anchors.
        var band = new Rect(wb.xMin, wb.yMax - 55.5f * sy, wb.width, 24f * sy);
        bool toggleHit = McTryHit<IPointerClickHandler>(toggle, out _, out _, out var swInfo);
        bool helpHit = McTryHit<IPointerEnterHandler>(help, out _, out _, out var qInfo);
        bool row = Mathf.Abs(sw.center.y - q.center.y) <= 1.0f * sy && Mathf.Abs(sw.center.y - text.center.y) <= 1.0f * sy;
        bool dividerClear = !McLayoutActive || (divider != null && divider.gameObject.activeInHierarchy &&
            ScreenBounds(divider).yMax < Mathf.Min(text.yMin, Mathf.Min(q.yMin, sw.yMin)) &&
            McRect("iex-monitor-product-card") is RectTransform product &&
            ScreenBounds(divider).yMin > ScreenBounds(product).yMax);
        Check(correctState && row && dividerClear && label.isActiveAndEnabled &&
            McContains(band, text, .1f) && McContains(band, q, .1f) && McContains(band, sw, .1f) &&
            q.xMax < text.xMax && text.xMax < sw.xMin && sw.xMax + 6f * sx < menuBox.xMin && toggleHit && helpHit,
            key, $"height={frame.rect.height:F1}; speaker={McWindow.speakerPanel.active}; band={band}; toggle={sw}; label={text}; help={q}; menu={menuBox}; {swInfo}; {qInfo}");
    }

    private void AddMonitorHeaderSpeakerSteps()
    {
        Do("monitor-header-open-speaker-fixture", () =>
        {
            Localization.CurrentLanguageLCID = Localization.LCID_ZHCN;
            var window = McWindow;
            var combo = window.speakerWarningCombo;
            int active = combo.ItemsData.IndexOf(1);
            var m = GameMain.localPlanet.factory.cargoTraffic.monitorPool[_tierMonIdx];
            int speaker = GameMain.localPlanet.factory.entityPool[m.entityId].speakerId;
            if (active < 0 || speaker <= 0 || combo.itemIndex < 0)
                throw new InvalidOperationException("private monitor speaker fixture unavailable");
            _headerSpeakerOldIndex = combo.itemIndex;
            _headerSpeakerOldPosition = window.monitorWindowRect.anchoredPosition;
            // Frame the entire private fixture in 1600x900 for the screenshot only.
            window.monitorWindowRect.anchoredPosition += new Vector2(0f, 94f);
            combo.itemIndex = active; // Native event opens actual speaker controls.
            _headerSpeakerPrepared = true;
        });
        Wait(.25f, 20);
        Do("monitor-header-speaker-check", () =>
        {
            float h = McWindow.monitorWindowRect.rect.height;
            McCheckHeaderBand("monitor-header-speaker-band", _headerSpeakerPrepared && McLayoutActive &&
                McWindow.speakerPanel.active && McWindow.speakerPanel.gameObject.activeInHierarchy &&
                (Mathf.Abs(h - 739f) < .5f || Mathf.Abs(h - 765f) < .5f));
            Capture("monitor-header-speaker-shot");
        });
        Wait(0f, 20);
        Do("monitor-header-restore-speaker-fixture", () =>
        {
            if (!_headerSpeakerPrepared) return;
            McWindow.speakerWarningCombo.itemIndex = _headerSpeakerOldIndex;
            McWindow.monitorWindowRect.anchoredPosition = _headerSpeakerOldPosition;
            _headerSpeakerPrepared = false;
        });
    }
}
