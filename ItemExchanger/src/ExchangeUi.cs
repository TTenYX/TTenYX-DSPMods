using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace ItemExchanger;

/// <summary>
/// Owns the enable/mode controls and keeps their existing settlement semantics.
/// The expanded presentation reuses the same native monitor widgets.
/// </summary>
internal static class ExchangeUi
{
    // Spawn group's native position is the lower monitor-settings row. Move the
    // clone up to the empty top-row area, to the left of the point balance.
    private static readonly Vector2 ExchangeGroupOffset = new Vector2(-112f, 246f);

    private sealed class UiRefs
    {
        public UIMonitorWindow Window;
        public GameObject Group;
        public UIToggle Toggle;
        public Text Label;
        public Text Balance;
        public Text FilterPrice;
        public UIToggle ModeGate;
        public Color BalanceNormalColor;
        public Text Title;
        public string OriginalTitle;
        public Text SettingsTitle;
        public Text PeriodTitle;
        public Text FlowTitle;
        public Text FilterTitle;
        public string OriginalSettingsTitle;
        public string OriginalPeriodTitle;
        public string OriginalFlowTitle;
        public string OriginalFilterTitle;
        public ExchangeHoverTip Hover;
        public MonitorExchangePresentation Presentation;
        public int LastFilter;
        public int LastOperator = -1;
        public bool LastExchangeMode;
        public string ModeText;
        public Color ModeColor;
        public long LastBalance;
        public bool LastBalanceValid;
        public bool LastZh;
        public bool LastLanguageValid;
    }

    private static UiRefs _ui;
    private static MethodInfo _refreshMethod;
    private static bool _warned;

    private const string NativeTitleKey = "流速器";
    private static bool Zh => Localization.isZHCN;

    private static string ExchangeLabel => Zh ? "启用物品兑换器" : "Enable Item Exchanger";
    private static string ExchangerTitle => Zh ? "物品兑换器" : "Item Exchanger";
    private static string TipTitle => Zh ? "启用物品兑换器 · 物品兑换器 MOD" : "Enable Item Exchanger · Item Exchanger MOD";
    private static string TipBody => Zh
        ? "只开顶栏不交易，勾选自动兑换后默认回收。\n不选物品时回收全部货物，未定价的不计点。\n兑换前须选物品。供电超过 10% 才会交易。"
        : "The top switch alone does not trade. Automatic exchange starts in Recycle mode.\nWith no filter, all items are recycled. Unpriced items earn no points.\nSelect an item before exchanging. Trading requires more than 10% power.";

    private static string BalanceLabel(long balance)
    {
        return (Zh ? "共享点数 " : "Shared points ") + PointRules.FormatPoints(balance);
    }

    private static Text FindTitleText(UIMonitorWindow window)
    {
        if (window == null)
        {
            return null;
        }
        Text native = window.monitorWindowRect?.Find("panel-bg/title-text")?.GetComponent<Text>();
        if (native != null) return native;
        string nativeTitle = NativeTitleKey.Translate();
        Text candidate = null;
        foreach (Text text in window.GetComponentsInChildren<Text>(true))
        {
            if (text == null || string.IsNullOrEmpty(text.text))
            {
                continue;
            }
            if (text.text == nativeTitle || text.text == "流速监测器")
            {
                return text;
            }
            if (candidate == null && text.fontSize >= 16 && text.alignment != TextAnchor.MiddleCenter)
            {
                candidate = text;
            }
        }
        return candidate;
    }

    private static Text FindExactText(UIMonitorWindow window, string localizationKey)
    {
        if (window == null)
        {
            return null;
        }
        string localized = localizationKey.Translate();
        foreach (Text text in window.GetComponentsInChildren<Text>(true))
        {
            if (text != null && (text.text == localized || text.text == localizationKey))
            {
                return text;
            }
        }
        return null;
    }

    private static void SetExchangeCaption(Text label, string original, bool enabled, string zh, string en)
    {
        if (label == null)
        {
            return;
        }
        string wanted = enabled ? (Zh ? zh : en) : original;
        if (!string.IsNullOrEmpty(wanted) && label.text != wanted)
        {
            label.text = wanted;
        }
    }

    internal static void WarnOnce(string message, Exception e = null)
    {
        if (_warned)
        {
            return;
        }

        _warned = true;
        ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: exchange UI " + message +
                                               (e == null ? string.Empty : ": " + e.Message));
    }

    internal static void RestoreLayout(UIMonitorWindow window)
    {
        if (_ui?.Window == window) _ui.Presentation?.Restore();
    }

    internal static void Dispose()
    {
        var ui = _ui;
        _ui = null;
        if (ui == null) return;
        ui.Presentation?.Dispose();
        if (ui.Group != null) UnityEngine.Object.Destroy(ui.Group);
        if (ui.FilterPrice != null) UnityEngine.Object.Destroy(ui.FilterPrice.gameObject);
        if (ui.ModeGate != null) UnityEngine.Object.Destroy(ui.ModeGate.gameObject);
    }

    public static void Sync(UIMonitorWindow window)
    {
        if (window == null || window.factory == null || window.cargoTraffic?.monitorPool == null ||
            window.monitorId <= 0 || window.monitorId >= window.cargoTraffic.monitorPool.Length || !window.monitorAvailable)
        {
            return;
        }

        int id = window.monitorId;
        ref MonitorComponent monitor = ref window.cargoTraffic.monitorPool[id];
        if (monitor.id != id)
        {
            return;
        }
        if (!EnsureUi(window))
        {
            return;
        }

        try
        {
            bool enabled = ExchangeSaveData.IsEnabled(window.factory.planetId, monitor.entityId);
            bool sandbox = GameMain.sandboxToolsEnabled;
            bool languageChanged = !_ui.LastLanguageValid || _ui.LastZh != Zh;
            if (languageChanged)
            {
                _ui.Hover?.Configure(TipTitle, TipBody);
                if (_ui.LastLanguageValid)
                {
                    _ui.OriginalTitle = NativeTitleKey.Translate();
                    _ui.OriginalSettingsTitle = "监测设置".Translate();
                    _ui.OriginalPeriodTitle = "监测周期".Translate();
                    _ui.OriginalFlowTitle = "目标流量".Translate();
                    _ui.OriginalFilterTitle = "货物过滤".Translate();
                }
            }
            // In sandbox the untouched native row remains as vanilla. Once the
            // MOD exchange is enabled (either save type), show the MOD-owned
            // mode gate in place of the native square.
            bool showNativeModeRow = sandbox || enabled;
            if (window.spawnGroup.activeSelf != showNativeModeRow)
            {
                window.spawnGroup.SetActive(showNativeModeRow);
            }

            if (_ui.Toggle != null && _ui.Toggle.toggle != null)
            {
                if (_ui.Toggle.toggle.isOn != enabled)
                {
                    _ui.Toggle.toggle.SetIsOnWithoutNotify(enabled);
                }
            }

            if (_ui.Label != null)
            {
                string label = ExchangeLabel;
                if (_ui.Label.text != label)
                {
                    _ui.Label.text = label;
                }

                int fontSize = Zh ? 13 : 10;
                if (_ui.Label.fontSize != fontSize)
                {
                    _ui.Label.fontSize = fontSize;
                }
            }

            if (_ui.Title != null)
            {
                if (enabled)
                {
                    string wantedTitle = ExchangerTitle;
                    if (_ui.Title.text != wantedTitle)
                    {
                        _ui.Title.text = wantedTitle;
                    }
                }
                else if (languageChanged || _ui.Title.text == "物品兑换器" || _ui.Title.text == "Item Exchanger")
                {
                    string nativeTitle = string.IsNullOrEmpty(_ui.OriginalTitle)
                        ? NativeTitleKey.Translate()
                        : _ui.OriginalTitle;
                    _ui.Title.text = nativeTitle;
                }
                else if (!string.IsNullOrEmpty(_ui.Title.text))
                {
                    // The game refreshed the native title (for example after a
                    // language change), so keep the latest original for restore.
                    _ui.OriginalTitle = _ui.Title.text;
                }
            }

            long balance = enabled ? ExchangeSaveData.Balance : 0;
            bool redesigned = _ui.Presentation?.Sync(enabled, Zh, in monitor, balance) == true;
            SetExchangeCaption(_ui.SettingsTitle, _ui.OriginalSettingsTitle, enabled, "兑换设置", "Exchange Settings");
            SetExchangeCaption(_ui.PeriodTitle, _ui.OriginalPeriodTitle, enabled, "兑换周期", "Exchange Period");
            SetExchangeCaption(_ui.FlowTitle, _ui.OriginalFlowTitle, enabled,
                redesigned ? "目标件数" : "兑换流量", redesigned ? "Target amount" : "Exchange Flow");
            SetExchangeCaption(_ui.FilterTitle, _ui.OriginalFilterTitle, enabled, "兑换物品", "Exchange Item");

            if (_ui.Balance != null)
            {
                bool showBalance = enabled && !redesigned;
                if (_ui.Balance.gameObject.activeSelf != showBalance)
                {
                    _ui.Balance.gameObject.SetActive(showBalance);
                }

                if (showBalance)
                {
                    if (!_ui.LastBalanceValid || _ui.LastBalance != balance ||
                        !_ui.LastLanguageValid || _ui.LastZh != Zh)
                    {
                        _ui.Balance.text = BalanceLabel(balance);
                        _ui.LastBalance = balance;
                        _ui.LastBalanceValid = true;
                    }
                    if (_ui.Balance.color != _ui.BalanceNormalColor)
                    {
                        _ui.Balance.color = _ui.BalanceNormalColor;
                    }
                }
            }

            if (_ui.FilterPrice != null)
            {
                bool showPrice = enabled && !redesigned && monitor.cargoFilter != 0;
                if (_ui.FilterPrice.gameObject.activeSelf != showPrice)
                {
                    _ui.FilterPrice.gameObject.SetActive(showPrice);
                }
                if (showPrice && (languageChanged || _ui.LastFilter != monitor.cargoFilter))
                {
                    _ui.LastFilter = monitor.cargoFilter;
                    int unitPrice = PointRules.GetUnitPrice(monitor.cargoFilter);
                    string priceText = PriceTierRules.MonitorPriceText(monitor.cargoFilter, unitPrice, Zh);
                    if (_ui.FilterPrice.text != priceText)
                    {
                        _ui.FilterPrice.text = priceText;
                    }
                }
            }

            if (languageChanged && (!enabled || monitor.cargoFilter == 0)) _ui.LastFilter = 0;
            if (languageChanged) _ui.LastOperator = -1;
            _ui.LastZh = Zh;
            _ui.LastLanguageValid = true;

            SyncNativeSpawnControls(window, monitor, enabled);
        }
        catch (Exception e)
        {
            WarnOnce("sync failed", e);
        }
    }

    private static bool EnsureUi(UIMonitorWindow window)
    {
        if (_ui != null && _ui.Window == window && _ui.Group != null && _ui.Toggle != null &&
            _ui.Balance != null && _ui.FilterPrice != null && _ui.ModeGate != null)
        {
            return true;
        }

        try
        {
            if (window == null || window.spawnGroup == null || window.spawnToggle == null)
            {
                return false;
            }

            Dispose();
            Transform parent = window.spawnGroup.transform.parent;
            RectTransform sourceRect = window.spawnGroup.GetComponent<RectTransform>();
            if (parent == null || sourceRect == null)
            {
                return false;
            }

            GameObject group = new GameObject("flow-trade-exchange-group", typeof(RectTransform));
            group.transform.SetParent(parent, false);
            RectTransform groupRect = group.GetComponent<RectTransform>();
            groupRect.anchorMin = sourceRect.anchorMin;
            groupRect.anchorMax = sourceRect.anchorMax;
            groupRect.pivot = sourceRect.pivot;
            groupRect.sizeDelta = sourceRect.sizeDelta;
            groupRect.anchoredPosition = sourceRect.anchoredPosition + ExchangeGroupOffset;
            groupRect.localScale = sourceRect.localScale;
            groupRect.localRotation = sourceRect.localRotation;
            groupRect.SetAsLastSibling();

            GameObject toggleObject = UnityEngine.Object.Instantiate(window.spawnToggle.gameObject, group.transform, false);
            toggleObject.name = "flow-trade-exchange-toggle";
            toggleObject.SetActive(true);

            Transform nativeSwitch = toggleObject.transform.Find("spawn-item-switch");
            if (nativeSwitch != null)
            {
                UnityEngine.Object.Destroy(nativeSwitch.gameObject);
            }

            UIToggle toggle = toggleObject.GetComponent<UIToggle>();
            if (toggle == null || toggle.toggle == null)
            {
                UnityEngine.Object.Destroy(group);
                return false;
            }

            // The clone inherited persistent prefab events aimed at the native checkbox.
            // Replace them with our own listener and drop optional object toggles.
            toggle.toggle.onValueChanged = new Toggle.ToggleEvent();
            toggle.toggle.onValueChanged.AddListener(value => OnExchangeToggleChanged(window, value));
            toggle.onObjects = null;
            toggle.offObjects = null;

            Text label = toggleObject.GetComponentInChildren<Text>(true);
            if (label == null)
            {
                UnityEngine.Object.Destroy(group);
                return false;
            }

            label.name = "flow-trade-exchange-label";
            // Use the same plain text style as the native "货物过滤" label.
            // The native spawn text carries its own coloured/highlighted material
            // which made the new option look selected even when not hovered.
            Transform nativeLabelTransform = parent.Find("icon-tag-label");
            Text nativeLabel = nativeLabelTransform != null ? nativeLabelTransform.GetComponent<Text>() : null;
            Color normalTextColor = nativeLabel != null ? nativeLabel.color : new Color(0.92f, 0.96f, 1f, 1f);
            if (nativeLabel != null)
            {
                label.font = nativeLabel.font;
                label.fontStyle = nativeLabel.fontStyle;
                label.material = nativeLabel.material;
                label.lineSpacing = nativeLabel.lineSpacing;
                label.alignByGeometry = nativeLabel.alignByGeometry;
                label.supportRichText = nativeLabel.supportRichText;
            }
            label.rectTransform.sizeDelta = new Vector2(110f, 24f);
            label.alignment = TextAnchor.MiddleLeft;
            label.fontSize = 13;
            label.color = normalTextColor;
            label.resizeTextForBestFit = false;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.text = ExchangeLabel;

            GameObject balanceObject = UnityEngine.Object.Instantiate(label.gameObject, toggleObject.transform, false);
            balanceObject.name = "flow-trade-balance";
            Text balance = balanceObject.GetComponent<Text>();
            RectTransform balanceRect = balance.rectTransform;
            balanceRect.anchorMin = label.rectTransform.anchorMin;
            balanceRect.anchorMax = label.rectTransform.anchorMax;
            balanceRect.pivot = label.rectTransform.pivot;
            balanceRect.anchoredPosition = new Vector2(
                label.rectTransform.anchoredPosition.x + label.preferredWidth + 32f,
                label.rectTransform.anchoredPosition.y);
            balanceRect.sizeDelta = new Vector2(133f, 22f);
            balance.fontSize = 12;
            balance.alignment = TextAnchor.MiddleLeft;
            balance.color = normalTextColor;
            balance.horizontalOverflow = HorizontalWrapMode.Wrap;
            balance.resizeTextMinSize = 9;
            balance.resizeTextMaxSize = 12;
            balance.resizeTextForBestFit = true;
            balance.verticalOverflow = VerticalWrapMode.Overflow;
            balance.raycastTarget = false;
            balance.text = BalanceLabel(ExchangeSaveData.Balance);
            balance.gameObject.SetActive(false);

            // Show the selected filter item's point value directly after the
            // native filter icon, inside the row's otherwise empty gap.
            RectTransform filterRect = window.cargoFilterButton != null
                ? window.cargoFilterButton.transform as RectTransform
                : null;
            if (filterRect == null && window.cargoFilterImage != null)
            {
                filterRect = window.cargoFilterImage.rectTransform;
            }
            if (filterRect == null)
            {
                UnityEngine.Object.Destroy(group);
                return false;
            }
            GameObject priceObject = UnityEngine.Object.Instantiate(label.gameObject, filterRect.parent, false);
            priceObject.name = "flow-trade-filter-price";
            Text filterPrice = priceObject.GetComponent<Text>();
            RectTransform priceRect = filterPrice.rectTransform;
            priceRect.anchorMin = filterRect.anchorMin;
            priceRect.anchorMax = filterRect.anchorMax;
            priceRect.pivot = new Vector2(0f, 0.5f);
            float filterWidth = filterRect.rect.width > 0f ? filterRect.rect.width : filterRect.sizeDelta.x;
            priceRect.sizeDelta = new Vector2(68f, 36f);
            priceRect.localRotation = filterRect.localRotation;
            priceRect.localScale = filterRect.localScale;
            var filterCorners = new Vector3[4];
            filterRect.GetWorldCorners(filterCorners);
            float filterLeft = filterCorners[0].x, filterBottom = filterCorners[0].y;
            float filterRight = filterCorners[0].x, filterTop = filterCorners[0].y;
            for (int i = 1; i < 4; i++)
            {
                filterLeft = Mathf.Min(filterLeft, filterCorners[i].x);
                filterRight = Mathf.Max(filterRight, filterCorners[i].x);
                filterBottom = Mathf.Min(filterBottom, filterCorners[i].y);
                filterTop = Mathf.Max(filterTop, filterCorners[i].y);
            }
            float worldScale = (filterRight - filterLeft) / Mathf.Max(1f, filterWidth);
            priceRect.position = new Vector3(filterRight + 8f * worldScale,
                                              (filterBottom + filterTop) * 0.5f,
                                              priceRect.position.z);
            filterPrice.fontSize = 11;
            filterPrice.alignment = TextAnchor.MiddleLeft;
            filterPrice.color = normalTextColor;
            filterPrice.horizontalOverflow = HorizontalWrapMode.Overflow;
            filterPrice.verticalOverflow = VerticalWrapMode.Overflow;
            filterPrice.supportRichText = true;
            filterPrice.raycastTarget = false;
            filterPrice.text = string.Empty;
            filterPrice.gameObject.SetActive(false);
            priceObject.transform.SetAsLastSibling();

            Text title = FindTitleText(window);
            Text settingsTitle = FindExactText(window, "监测设置");
            Text periodTitle = FindExactText(window, "监测周期");
            Text flowTitle = FindExactText(window, "目标流量");
            Text filterTitle = FindExactText(window, "货物过滤");
            ExchangeHoverTip hover = toggleObject.AddComponent<ExchangeHoverTip>();
            hover.Configure(TipTitle, TipBody);

            // A MOD-owned copy of the checkbox artwork, positioned exactly over
            // the native square. In exchange mode it replaces that square so
            // ordinary saves never expose the sandbox checkbox, while sandbox
            // keeps its original controls until the MOD top switch is enabled.
            GameObject gateObject = UnityEngine.Object.Instantiate(window.spawnToggle.gameObject,
                                                                    window.spawnToggle.transform.parent, false);
            gateObject.name = "flow-trade-mode-gate";
            gateObject.SetActive(true);
            Transform gateSwitch = gateObject.transform.Find("spawn-item-switch");
            if (gateSwitch != null)
            {
                // Keep only the checkbox artwork in this MOD-owned gate; the
                // native switch is still used (single instance) for mode choice.
                UnityEngine.Object.Destroy(gateSwitch.gameObject);
            }
            foreach (Text inheritedText in gateObject.GetComponentsInChildren<Text>(true))
            {
                inheritedText.gameObject.SetActive(false);
            }
            UIToggle modeGate = gateObject.GetComponent<UIToggle>();
            if (modeGate == null || modeGate.toggle == null)
            {
                UnityEngine.Object.Destroy(gateObject);
                UnityEngine.Object.Destroy(group);
                return false;
            }
            modeGate.toggle.onValueChanged = new Toggle.ToggleEvent();
            modeGate.toggle.onValueChanged.AddListener(value => OnModeGateToggleChanged(window, value));
            modeGate.onObjects = null;
            modeGate.offObjects = null;
            modeGate.gameObject.SetActive(false);

            _ui = new UiRefs
            {
                Window = window,
                Group = group,
                Toggle = toggle,
                Label = label,
                Balance = balance,
                FilterPrice = filterPrice,
                ModeGate = modeGate,
                BalanceNormalColor = normalTextColor,
                Title = title,
                OriginalTitle = title != null ? title.text : string.Empty,
                SettingsTitle = settingsTitle,
                PeriodTitle = periodTitle,
                FlowTitle = flowTitle,
                FilterTitle = filterTitle,
                OriginalSettingsTitle = settingsTitle != null ? settingsTitle.text : string.Empty,
                OriginalPeriodTitle = periodTitle != null ? periodTitle.text : string.Empty,
                OriginalFlowTitle = flowTitle != null ? flowTitle.text : string.Empty,
                OriginalFilterTitle = filterTitle != null ? filterTitle.text : string.Empty,
                Hover = hover
            };
            try
            {
                _ui.Presentation = new MonitorExchangePresentation(window, groupRect, toggle, label, modeGate, settingsTitle);
                if (_ui.Presentation.Help != null)
                {
                    hover.enabled = false;
                    _ui.Hover = _ui.Presentation.Help;
                }
            }
            catch (Exception e)
            {
                WarnOnce("monitor layout template unavailable; using stock layout", e);
            }
            return true;
        }
        catch (Exception e)
        {
            WarnOnce("build failed", e);
            return false;
        }
    }

    private static void SyncNativeSpawnControls(UIMonitorWindow window, MonitorComponent monitor, bool exchangeEnabled)
    {
        if (window.spawnToggle != null && window.spawnToggle.toggle != null)
        {
            // While exchange is enabled the MOD-owned mode checkbox replaces
            // the native sandbox square. Disabling exchange restores the native.
            if (window.spawnToggle.image != null)
            {
                bool showNativeTick = !exchangeEnabled;
                if (window.spawnToggle.image.enabled != showNativeTick)
                {
                    window.spawnToggle.image.enabled = showNativeTick;
                }
            }
            bool spawnOn = monitor.spawnItemOperator > 0;
            if (window.spawnToggle.toggle.isOn != spawnOn)
            {
                window.spawnToggle.toggle.SetIsOnWithoutNotify(spawnOn);
            }
            if (_ui.ModeGate != null)
            {
                if (_ui.ModeGate.gameObject.activeSelf != exchangeEnabled)
                {
                    _ui.ModeGate.gameObject.SetActive(exchangeEnabled);
                }
                if (exchangeEnabled && _ui.ModeGate.toggle != null &&
                    _ui.ModeGate.toggle.isOn != spawnOn)
                {
                    _ui.ModeGate.toggle.SetIsOnWithoutNotify(spawnOn);
                }
            }
        }

        if (window.spawnSwitch != null)
        {
            bool showSwitch = monitor.spawnItemOperator > 0;
            if (showSwitch)
            {
                if (!window.spawnSwitch.gameObject.activeSelf)
                {
                    window.spawnSwitch.gameObject.SetActive(true);
                }

                bool generate = monitor.spawnItemOperator == 1;
                if (window.spawnSwitch.isOn != generate) window.spawnSwitch.SetToggleNoEvent(generate);
            }
            else if (window.spawnSwitch.gameObject.activeSelf)
            {
                window.spawnSwitch.gameObject.SetActive(false);
            }
        }

        if (window.spawnText != null)
        {
            if (_ui.LastOperator != monitor.spawnItemOperator || _ui.LastExchangeMode != exchangeEnabled)
            {
                int op = monitor.spawnItemOperator;
                if (exchangeEnabled)
                {
                    _ui.ModeText = op == 1 ? (Zh ? "兑换物品" : "Exchange items") :
                        op == 2 ? (Zh ? "回收物品" : "Recycle items") : (Zh ? "自动兑换" : "Automatic exchange");
                }
                else
                {
                    string key = op == 1 ? "流速器生成物品" : op == 0 ? "流速器生成物品标题" : "流速器移除物品";
                    _ui.ModeText = key.Translate().Replace("货物", "物品");
                }
                _ui.ModeColor = op == 1 ? window.GenTextColor : op == 0 ? new Color(.588f, .588f, .588f) : window.RemoveTextColor;
                _ui.LastOperator = op;
                _ui.LastExchangeMode = exchangeEnabled;
            }
            // Vanilla rewrites these every frame in sandbox; only correct differences.
            if (window.spawnText.text != _ui.ModeText) window.spawnText.text = _ui.ModeText;
            if (window.spawnText.color != _ui.ModeColor) window.spawnText.color = _ui.ModeColor;
        }
    }

    private static void OnExchangeToggleChanged(UIMonitorWindow window, bool enabled)
    {
        try
        {
            if (window == null || !window.monitorAvailable || window.factory == null || window.cargoTraffic == null)
            {
                return;
            }

            int id = window.monitorId;
            if (id <= 0 || id >= window.cargoTraffic.monitorPool.Length)
            {
                return;
            }

            ref MonitorComponent monitor = ref window.cargoTraffic.monitorPool[id];
            if (monitor.id != id)
            {
                return;
            }

            bool sandbox = GameMain.sandboxToolsEnabled;
            ExchangeSaveData.SetEnabled(window.factory.planetId, monitor.entityId, enabled);

            if (enabled)
            {
                // The top switch only enables the exchanger. Its MOD-owned mode
                // checkbox starts unchecked; checking that gate defaults to consume.
                monitor.SetSpawnOperator(0);
                monitor.ResetSpawnAccum();
            }
            else if (!sandbox)
            {
                monitor.SetSpawnOperator(0);
                monitor.ResetSpawnAccum();
            }

            ItemExchangerPlugin.Log?.LogInfo(
                $"ItemExchanger: exchange={(enabled ? "on" : "off")} monitor={id} sandbox={sandbox} " +
                $"operator={monitor.spawnItemOperator} periodTicks={monitor.curPeriodTickCount} " +
                $"targetCargoBytes={monitor.targetCargoBytes}");

            RefreshWindow(window);
        }
        catch (Exception e)
        {
            WarnOnce("toggle handler failed", e);
        }
    }

    private static void OnModeGateToggleChanged(UIMonitorWindow window, bool active)
    {
        try
        {
            if (window == null || !window.monitorAvailable || window.factory == null || window.cargoTraffic == null)
            {
                return;
            }
            int id = window.monitorId;
            if (id <= 0 || id >= window.cargoTraffic.monitorPool.Length)
            {
                return;
            }
            ref MonitorComponent monitor = ref window.cargoTraffic.monitorPool[id];
            if (monitor.id != id || !ExchangeSaveData.IsEnabled(window.factory.planetId, monitor.entityId))
            {
                return;
            }
            if (active)
            {
                // Checking the MOD mode checkbox defaults to consume. The native
                // blue switch can then change it to generate.
                monitor.SetSpawnOperator(2);
                ApplyPreset(ref monitor, 2);
            }
            else
            {
                monitor.SetSpawnOperator(0);
                monitor.ResetSpawnAccum();
            }
            ItemExchangerPlugin.Log?.LogInfo(
                $"ItemExchanger: modeGate={(active ? "on" : "off")} monitor={id} " +
                $"operator={monitor.spawnItemOperator} periodTicks={monitor.curPeriodTickCount} " +
                $"targetCargoBytes={monitor.targetCargoBytes}");
            RefreshWindow(window);
        }
        catch (Exception e)
        {
            WarnOnce("mode gate handler failed", e);
        }
    }

    public static void AfterSpawnModeButton(UIMonitorWindow window)
    {
        try
        {
            if (window == null || !window.monitorAvailable || window.factory == null || window.cargoTraffic == null)
            {
                return;
            }

            int id = window.monitorId;
            if (id <= 0 || id >= window.cargoTraffic.monitorPool.Length)
            {
                return;
            }

            ref MonitorComponent monitor = ref window.cargoTraffic.monitorPool[id];
            if (monitor.id != id || !ExchangeSaveData.IsEnabled(window.factory.planetId, monitor.entityId))
            {
                return;
            }

            if (MonitorExchangeCycle.IsActive(true, monitor.spawnItemOperator))
            {
                ApplyPreset(ref monitor, monitor.spawnItemOperator);
                ItemExchangerPlugin.Log?.LogInfo(
                    $"ItemExchanger: preset monitor={id} operator={monitor.spawnItemOperator} " +
                    $"periodTicks={monitor.curPeriodTickCount} targetCargoBytes={monitor.targetCargoBytes}");
            }
            else
            {
                monitor.ResetSpawnAccum();
            }

            RefreshWindow(window);
        }
        catch (Exception e)
        {
            WarnOnce("mode button handler failed", e);
        }
    }

    private static void ApplyPreset(ref MonitorComponent monitor, byte spawnOperator)
    {
        if (!MonitorExchangeCycle.IsActive(true, spawnOperator)) return;
        monitor.SetPeriodTickCount(MonitorExchangeCycle.FixedTicks);
        monitor.SetTargetCargoBytes(MonitorExchangeCycle.DefaultTargetBytes(spawnOperator));
        monitor.ResetSpawnAccum();
    }

    internal static void RefreshWindow(UIMonitorWindow window)
    {
        try
        {
            if (_refreshMethod == null)
            {
                _refreshMethod = AccessTools.DeclaredMethod(typeof(UIMonitorWindow), "RefreshMonitorWindow");
            }

            if (_refreshMethod != null)
            {
                _refreshMethod.Invoke(window, null);
            }
            else
            {
                Sync(window);
            }
        }
        catch (Exception e)
        {
            WarnOnce("refresh failed", e);
            Sync(window);
        }
    }
}
