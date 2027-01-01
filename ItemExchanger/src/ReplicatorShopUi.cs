using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ItemExchanger;

// Native replicator integration. Exchange mode reuses the native window chrome,
// tabs, queue, recipe-tree CanvasGroup (treeGroup), count bar (- / +) and round
// ok-btn. All quote visuals live inside treeGroup so the native treeTweener1/2
// curves drive both height (656<->856) and alpha without us touching treeGroup.alpha.
internal sealed class ReplicatorShopUi : MonoBehaviour
{
    private static readonly FieldInfo SelectedRecipeField = AccessTools.Field(typeof(UIReplicatorWindow), "selectedRecipe");
    private static readonly FieldInfo MechaForgeField = AccessTools.Field(typeof(UIReplicatorWindow), "mechaForge");
    private static readonly FieldInfo RecipeProtoArrayField = AccessTools.Field(typeof(UIReplicatorWindow), "recipeProtoArray");
    private static readonly FieldInfo RecipeStateArrayField = AccessTools.Field(typeof(UIReplicatorWindow), "recipeStateArray");
    private static readonly FieldInfo CurrentTypeField = AccessTools.Field(typeof(UIReplicatorWindow), "currentType");
    private static readonly FieldInfo TreeDownListField = AccessTools.Field(typeof(UIReplicatorWindow), "treeDownList");
    private static readonly FieldInfo TreeUpListField = AccessTools.Field(typeof(UIReplicatorWindow), "treeUpList");
    private static readonly MethodInfo RefreshRecipeIconsMethod = AccessTools.Method(typeof(UIReplicatorWindow), "RefreshRecipeIcons");
    private static readonly MethodInfo SetBufferDataMethod = AccessTools.Method(typeof(UIReplicatorWindow), "SetBufferData");
    private static readonly MethodInfo OnSelectedRecipeChangeMethod = AccessTools.Method(typeof(UIReplicatorWindow), "OnSelectedRecipeChange");

    private static ReplicatorShopUi _instance;

    private UIReplicatorWindow _window;
    private Font _font;

    private RectTransform _toggleRoot;
    private UISwitch _toggle;
    private Text _toggleLabel;
    private RectTransform _toggleSwitchRect;
    private float _toggleLabelWidth;
    private string _toggleLabelWidthKey;
    private float _timerOriginalWidth = -1f;
    private bool _timerWidthClamped;
    private UIButton _helpButton;
    private RectTransform _helpButtonRect;
    private bool? _helpTipZh;
    private static UIButton s_helpTemplate;

    private RectTransform _quoteRoot;
    private Image _quoteIcon;
    private Sprite _lastQuoteIconSprite;
    private Text _quoteName, _quotePriceLabel, _quotePrice, _quotePointsLabel, _quotePoints, _quoteNotice;
    private Text _quoteAffordableLabel, _quoteAffordable, _quoteCostLabel, _quoteCost, _quoteActualLabel, _quoteActual;
    private Image _quoteNoticeBar;
    private float _priceLabelMeasuredW = -1f;
    private bool _hasLastQuoteInputs;
    private QuoteInputs _lastQuoteInputs;

    private RectTransform _quantityRoot;
    private InputField _quantityField;
    private Text _quantityText;

    private Text _title;
    private Localizer _titleLocalizer;
    private Text _buttonLabel;
    private Localizer _buttonLocalizer;

    private readonly Dictionary<int, int> _quantities = new Dictionary<int, int>();
    private readonly Dictionary<int, int> _nativeSeen = new Dictionary<int, int>();
    private readonly List<KeyValuePair<Transform, bool>> _initialTreeChildren = new List<KeyValuePair<Transform, bool>>();
    private readonly HashSet<Transform> _nativeTreeListItems = new HashSet<Transform>();
    private int _quantity = 1;
    private bool _quantityValid = true;
    private int _lastItem;
    private bool _lastExchange;
    private int _lastModeKey = -1;
    private bool _toggleBuilt, _quoteBuilt, _quantityBuilt;
    private bool _treeContentHidden;
    private bool _warned;

    private float _openedAtRealtime = -10f;
    private int _lastCurrentType = -1;
    private int _tabChangedFrame = -1000;
    private Vector2 _selPos;
    private bool _selPosInit;
    private RecipeProto _selIndexRecipe;
    private int _selIndexGrid = -1;

    internal static bool QuantityInputFocused =>
        _instance != null && _instance._window != null && _instance._window.active &&
        _instance._quantityField != null && _instance._quantityField.isFocused;

    private static string L(string zh, string en) => Localization.isZHCN ? zh : en;
    private static bool Configured => ItemExchangerPlugin.ExchangeMode != null && ItemExchangerPlugin.ExchangeMode.Value;

    internal static bool ExchangeActive(UIReplicatorWindow window) =>
        window != null && window.active && Configured;

    internal static void Open(UIReplicatorWindow window)
    {
        var ui = Ensure(window);
        if (ui != null)
        {
            ui._openedAtRealtime = Time.realtimeSinceStartup;
            ui.TickInternal();
        }
    }

    internal static void Close(UIReplicatorWindow window)
    {
        var ui = window != null ? window.GetComponent<ReplicatorShopUi>() : null;
        if (ui != null) ui.CloseInternal();
    }

    internal static void Tick(UIReplicatorWindow window)
    {
        var ui = Ensure(window);
        if (ui != null) ui.TickInternal();
    }

    internal static void EnsureExists(UIReplicatorWindow window)
    {
        Ensure(window);
    }

    private static ReplicatorShopUi Ensure(UIReplicatorWindow window)
    {
        if (window == null) return null;
        var ui = window.GetComponent<ReplicatorShopUi>();
        if (ui == null)
        {
            ui = window.gameObject.AddComponent<ReplicatorShopUi>();
            ui._window = window;
        }
        _instance = ui;
        return ui;
    }

    private void Awake()
    {
        if (_window == null) _window = GetComponent<UIReplicatorWindow>();
        _instance = this;
    }

    private void OnDestroy()
    {
        if (_toggle != null) _toggle.onToggle -= OnToggle;
        if (_quantityField != null)
        {
            _quantityField.onValueChanged.RemoveListener(OnQuantityChanged);
            _quantityField.onEndEdit.RemoveListener(OnQuantityEndEdit);
        }
        if (ReferenceEquals(_instance, this)) _instance = null;
        _toggle = null;
        _toggleRoot = null;
        _quoteRoot = null;
        _quantityRoot = null;
        _window = null;
    }

    internal static void ApplyGridStates(UIReplicatorWindow window)
    {
        if (window == null || !Configured) return;
        var protos = RecipeProtoArrayField?.GetValue(window) as RecipeProto[];
        var states = RecipeStateArrayField?.GetValue(window) as uint[];
        var history = GameMain.history;
        if (protos == null || states == null || history == null) return;
        for (int i = 0; i < protos.Length && i < states.Length; i++)
        {
            var proto = protos[i];
            if (proto == null) continue;
            bool exchangeable = proto.Results != null && proto.Results.Length == 1 &&
                ShopRules.Listed(proto.Results[0]) && history.ItemUnlocked(proto.Results[0]);
            states[i] = (states[i] & 1u) | (exchangeable ? 0u : 8u);
        }
    }

    internal static void RefreshGrid(UIReplicatorWindow window)
    {
        if (window == null) return;
        try
        {
            RefreshRecipeIconsMethod?.Invoke(window, null);
            SetBufferDataMethod?.Invoke(window, null);
        }
        catch (Exception e)
        {
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: replicator grid refresh failed: " + e.Message);
        }
    }

    internal static void TryExchange(UIReplicatorWindow window)
    {
        var ui = Ensure(window);
        if (ui == null) return;
        var recipe = ui.SelectedRecipe;
        int itemId = ui.SelectedItemId(recipe);
        if (itemId <= 0 || !ui._quantityValid) return;
        var context = new ShopContext(GameMain.mainPlayer);
        if (!context.Active) return;
        int quantity = ui._quantity;
        var quote = context.Quote(itemId, quantity);
        if (quote.Status != ShopStatus.Ready) return;
        try
        {
            int got = context.Buy(itemId, quantity, quote.Count);
            if (got <= 0)
                UIRealtimeTip.Popup(L("未兑换，请检查当前状态", "No items exchanged. Check the current limits."));
            ui.TickInternal();
        }
        catch (Exception e)
        {
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: replicator exchange failed: " + e);
            UIRealtimeTip.Popup(L("兑换中断，请核对背包与余额", "Exchange interrupted. Check your inventory and points."));
        }
    }

    internal static void AdjustQuantity(UIReplicatorWindow window, int direction)
    {
        var ui = Ensure(window);
        if (ui == null) return;
        var recipe = ui.SelectedRecipe;
        int itemId = ui.SelectedItemId(recipe);
        if (itemId <= 0) return;
        var context = new ShopContext(GameMain.mainPlayer);
        int max = ShopRules.MaxQuantity;
        if (context.Active && ShopRules.Listed(itemId))
        {
            var quote = context.Quote(itemId, ShopRules.MinQuantity);
            max = quote.MaxCount;
        }
        int current = ui._quantityValid ? ui._quantity : ShopRules.MinQuantity;
        int unit = ui.CurrentUnit(recipe, itemId);
        if (ShopRules.TryAdjustQuantity(current, direction, ReadModifiers(), max, unit, out int next) &&
            (next != ui._quantity || !ui._quantityValid))
        {
            ui.SetQuantity(itemId, next);
            ui.TickInternal();
        }
    }

    // Native mode: keep the original +1/-1 and Shift-to-10/1 behavior, but let
    // the multiplier exceed the original 10x ceiling up to 1000x.
    internal static void AdjustNativeQuantity(UIReplicatorWindow window, int direction)
    {
        var ui = Ensure(window);
        if (ui == null) return;
        var recipe = ui.SelectedRecipe;
        if (recipe == null || window?.multipliers == null) return;
        int current = ui.NativeMultiplier(recipe);
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        int next = shift ? (direction > 0 ? 10 : 1)
            : Math.Clamp(current + Math.Sign(direction), 1, ShopRules.MaxQuantity);
        window.multipliers[recipe.ID] = next;
    }

    // Mirrors the native UIReplicatorWindow.OnOkButtonClick path for normal
    // manufacturing, with only the 10x clamp widened to 1000x.
    internal static void NativeCraft(UIReplicatorWindow window)
    {
        var ui = Ensure(window);
        if (ui == null) return;
        var recipe = ui.SelectedRecipe;
        if (recipe == null || GameMain.isFullscreenPaused) return;
        int id = recipe.ID;
        int num = 1;
        if (window.multipliers != null && window.multipliers.TryGetValue(id, out int stored))
            num = stored;
        num = Math.Clamp(num, 1, ShopRules.MaxQuantity);
        var mechaForge = MechaForgeField?.GetValue(window) as MechaForge ?? GameMain.mainPlayer?.mecha?.forge;
        if (GameMain.sandboxToolsEnabled && window.isInstantItem)
        {
            var mainPlayer = GameMain.mainPlayer;
            var recipeProto = LDB.recipes.Select(id);
            if (mainPlayer == null || recipeProto == null) return;
            for (int i = 0; i < recipeProto.Results.Length; i++)
            {
                int itemId = recipeProto.Results[i];
                int stackSize = LDB.items.Select(itemId)?.StackSize ?? 1;
                int num3 = window.isBatch ? num * stackSize : num;
                int num4 = mainPlayer.TryAddItemToPackage(itemId, num3, 0, throwTrash: true);
                int num5 = num3 - num4;
                if (num5 > 0)
                {
                    ItemProto itemProto = LDB.items.Select(itemId);
                    if (itemProto != null)
                        UIRealtimeTip.Popup(string.Format("背包已满未添加".Translate(), num5, itemProto.name));
                }
                if (num4 > 0) UIItemup.Up(itemId, num4);
                mainPlayer.mecha.AddProductionStat(itemId, num3, mainPlayer.nearestFactory);
            }
        }
        else if (!recipe.Handcraft)
        {
            UIRealtimeTip.Popup("该配方".Translate() + recipe.madeFromString + "生产".Translate());
        }
        else if (!GameMain.history.RecipeUnlocked(id))
        {
            UIRealtimeTip.Popup("配方未解锁".Translate());
        }
        else if (mechaForge != null)
        {
            int num6 = mechaForge.PredictTaskCount(id);
            if (num > num6) num = num6;
            if (num == 0)
            {
                UIRealtimeTip.Popup("材料不足".Translate());
                GameMain.data.warningSystem.Broadcast(EBroadcastVocal.InsufficientMaterials);
            }
            else if (mechaForge.AddTask(id, num) == null)
            {
                UIRealtimeTip.Popup("材料不足".Translate());
                GameMain.data.warningSystem.Broadcast(EBroadcastVocal.InsufficientMaterials);
            }
            else
            {
                GameMain.history.RegFeatureKey(1000104);
            }
        }
    }

    private static QuantityModifiers ReadModifiers()
    {
        if (Input.GetKey(KeyCode.AltGr)) return QuantityModifiers.AltGr;
        var modifiers = QuantityModifiers.None;
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) modifiers |= QuantityModifiers.Control;
        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) modifiers |= QuantityModifiers.Shift;
        if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) modifiers |= QuantityModifiers.Alt;
        return modifiers;
    }

    private RecipeProto SelectedRecipe => SelectedRecipeField?.GetValue(_window) as RecipeProto;

    private int SelectedItemId(RecipeProto recipe)
    {
        if (recipe == null || recipe.Results == null || recipe.Results.Length != 1) return 0;
        return recipe.Results[0];
    }

    private bool BatchActive => _window != null && GameMain.sandboxToolsEnabled &&
        _window.isInstantItem && _window.isBatch;

    private int CurrentUnit(RecipeProto recipe, int itemId)
    {
        if (recipe == null) return 1;
        if (GameMain.sandboxToolsEnabled && _window.isInstantItem)
        {
            if (_window.isBatch)
                return Math.Max(1, itemId > 0 ? (LDB.items.Select(itemId)?.StackSize ?? 1) : 1);
            return 1;
        }
        int count = recipe.ResultCounts != null && recipe.ResultCounts.Length > 0 ? recipe.ResultCounts[0] : 1;
        return Math.Max(1, count);
    }

    private int NativeMultiplier(RecipeProto recipe)
    {
        if (recipe == null || _window?.multipliers == null) return 1;
        return _window.multipliers.TryGetValue(recipe.ID, out int value) ? Math.Clamp(value, 1, ShopRules.MaxQuantity) : 1;
    }

    private void SetNativeMultiplier(RecipeProto recipe, int value)
    {
        if (recipe == null || _window?.multipliers == null) return;
        value = Math.Clamp(value, 1, ShopRules.MaxQuantity);
        if (!_window.multipliers.TryGetValue(recipe.ID, out int existing) || existing != value)
            _window.multipliers[recipe.ID] = value;
        _nativeSeen[recipe.ID] = value;
    }

    private int DefaultQuantity(RecipeProto recipe, int itemId) =>
        ShopRules.DefaultQuantity(NativeMultiplier(recipe), CurrentUnit(recipe, itemId));

    private void SyncNativeFromQuantity(RecipeProto recipe, int itemId)
    {
        if (recipe == null || itemId <= 0 || !_quantityValid) return;
        SetNativeMultiplier(recipe, ShopRules.NativeMultiplierFor(_quantity, CurrentUnit(recipe, itemId)));
    }

    private void SyncQuantityFromNative(RecipeProto recipe, int itemId)
    {
        if (recipe == null || itemId <= 0) return;
        int native = NativeMultiplier(recipe);
        if (_nativeSeen.TryGetValue(recipe.ID, out int seen) && seen == native) return;
        int quantity = DefaultQuantity(recipe, itemId);
        _quantity = quantity;
        _quantityValid = true;
        _quantities[itemId] = quantity;
        _nativeSeen[recipe.ID] = native;
        if (_quantityField != null)
            _quantityField.SetTextWithoutNotify(quantity.ToString(CultureInfo.InvariantCulture));
    }

    private void CloseInternal()
    {
        if (_quantityField != null && _quantityField.isFocused) _quantityField.DeactivateInputField();
        if (_helpButton != null) _helpButton.CloseTip();
        if (_quoteRoot != null && _quoteRoot.gameObject.activeSelf) _quoteRoot.gameObject.SetActive(false);
        if (_quantityRoot != null && _quantityRoot.gameObject.activeSelf) _quantityRoot.gameObject.SetActive(false);
        if (_window != null && _window.multiValueText != null && !_window.multiValueText.enabled)
            _window.multiValueText.enabled = true;
        SyncTitle(false, Localization.isZHCN, forceFallback: true);
        SyncButtonLabel(false, Localization.isZHCN, forceFallback: true);
        SetTreeContentHidden(false);
        _lastExchange = false;
        _lastItem = 0;
        _quantityValid = true;
        _hasLastQuoteInputs = false;
        _priceLabelMeasuredW = -1f;
        _selIndexRecipe = null;
        _selIndexGrid = -1;
    }

    private void OnToggle(bool on)
    {
        if (ItemExchangerPlugin.ExchangeMode != null && ItemExchangerPlugin.ExchangeMode.Value != on)
            ItemExchangerPlugin.ExchangeMode.Value = on;
        RefreshGrid(_window);
        TickInternal();
    }

    private void TickInternal()
    {
        if (_window == null || !_window.active) return;
        try
        {
            if (!_toggleBuilt) _toggleBuilt = BuildToggle();
            if (!_quoteBuilt) _quoteBuilt = BuildQuote();
            if (!_quantityBuilt) _quantityBuilt = BuildQuantity();

            bool exchange = Configured;
            bool zh = Localization.isZHCN;
            var recipe = SelectedRecipe;
            int itemId = SelectedItemId(recipe);

            // External cfg changes snap the switch; user clicks flip isOn first and
            // glide the thumb/bar color through UISwitch.Update (never snapped here).
            if (_toggle != null && _toggle.isOn != exchange) _toggle.SetToggleNoEvent(exchange);

            bool exchangeChanged = exchange != _lastExchange;
            if (exchangeChanged)
            {
                _lastExchange = exchange;
                RefreshGrid(_window);
                if (!exchange && _quantityField != null && _quantityField.isFocused)
                    _quantityField.DeactivateInputField();
                if (recipe != null && _window.treeTweener2 != null)
                {
                    // Same fade-in used by native recipe switching (OnSelectedRecipeChange).
                    if (_window.treeTweener2.normalizedTime > ReplicatorQuoteLayout.AlphaCurveStart)
                        _window.treeTweener2.normalizedTime = ReplicatorQuoteLayout.AlphaCurveStart;
                    _window.treeTweener2.Play0To1Continuing();
                    _window.treeTweener1?.Play0To1Continuing();
                }
            }

            SyncTitle(exchange, zh);
            SyncButtonLabel(exchange, zh);
            UpdateToggleLabel(zh);
            UpdateHelpTip(zh);
            LayoutToggle();

            int currentType = CurrentTypeField != null ? (int)CurrentTypeField.GetValue(_window) : 0;
            if (currentType != _lastCurrentType)
            {
                _lastCurrentType = currentType;
                _tabChangedFrame = Time.frameCount;
            }

            int modeKey = (GameMain.sandboxToolsEnabled ? 1 : 0) |
                          (_window.isInstantItem ? 2 : 0) | (_window.isBatch ? 4 : 0);
            bool modeChanged = _lastModeKey != -1 && modeKey != _lastModeKey;
            _lastModeKey = modeKey;

            if (exchange)
            {
                if (recipe == null)
                {
                    _lastItem = 0;
                    _quantityValid = true;
                }
                else
                {
                    if (itemId != _lastItem || exchangeChanged)
                    {
                        _lastItem = itemId;
                        LoadQuantity(recipe, itemId);
                    }
                    else if (modeChanged)
                    {
                        _quantity = DefaultQuantity(recipe, itemId);
                        _quantityValid = true;
                        _quantities[itemId] = _quantity;
                        if (_quantityField != null)
                            _quantityField.SetTextWithoutNotify(_quantity.ToString(CultureInfo.InvariantCulture));
                    }
                    SyncNativeFromQuantity(recipe, itemId);
                }

                SetTreeContentHidden(true);
                UpdateQuantity(true, recipe);
                UpdateQuote(true, recipe, itemId, zh);
                UpdateExchangeButton(recipe, itemId);
                GlideSelection(true);
            }
            else
            {
                SetTreeContentHidden(false);
                UpdateQuantity(false, recipe);
                UpdateQuote(false, recipe, itemId, zh);
                // currPredictGroup, okButton.interactable and treeGroup.alpha are
                // owned by native _OnUpdate in non-exchange mode.
                GlideSelection(false);
            }
        }
        catch (Exception e)
        {
            if (_warned) return;
            _warned = true;
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: replicator exchange UI failed: " + e);
        }
    }

    private void SyncTitle(bool exchange, bool zh, bool forceFallback = false)
    {
        if (_title == null)
        {
            if (_window.windowRect != null)
            {
                var found = _window.windowRect.Find("panel-bg/title-text");
                if (found != null) _title = found.GetComponent<Text>();
            }
            if (_title == null)
            {
                string native = "合成器标题".Translate();
                foreach (var text in _window.GetComponentsInChildren<Text>(true))
                {
                    if (text == null) continue;
                    if (text.text == native || text.text == "合成器" || text.text == "Replicator" || text.text == "合成機")
                    {
                        _title = text;
                        break;
                    }
                }
            }
            if (_title != null) _titleLocalizer = _title.GetComponent<Localizer>();
        }
        if (_title == null) return;
        if (exchange)
        {
            if (_titleLocalizer != null && _titleLocalizer.enabled) _titleLocalizer.enabled = false;
            SetText(_title, ReplicatorQuoteLayout.WindowTitle(true, zh));
        }
        else
        {
            if (_titleLocalizer != null)
            {
                if (!_titleLocalizer.enabled) _titleLocalizer.enabled = true;
                if (forceFallback || string.IsNullOrEmpty(_title.text))
                    SetText(_title, "合成器标题".Translate());
            }
            else
            {
                SetText(_title, "合成器标题".Translate());
            }
        }
    }

    private void SyncButtonLabel(bool exchange, bool zh, bool forceFallback = false)
    {
        if (_buttonLabel == null && _window.okButton != null)
        {
            _buttonLabel = _window.okButton.transform.Find("label")?.GetComponent<Text>();
            if (_buttonLabel != null) _buttonLocalizer = _buttonLabel.GetComponent<Localizer>();
        }
        if (_buttonLabel == null) return;
        if (exchange)
        {
            if (_buttonLocalizer != null && _buttonLocalizer.enabled) _buttonLocalizer.enabled = false;
            SetText(_buttonLabel, ReplicatorQuoteLayout.ActionLabel(true, zh));
        }
        else
        {
            if (_buttonLocalizer != null)
            {
                if (!_buttonLocalizer.enabled) _buttonLocalizer.enabled = true;
                if (forceFallback || string.IsNullOrEmpty(_buttonLabel.text))
                    SetText(_buttonLabel, "制造".Translate());
            }
            else
            {
                SetText(_buttonLabel, "制造".Translate());
            }
        }
    }

    private void UpdateExchangeButton(RecipeProto recipe, int itemId)
    {
        if (_window.okButton == null || _window.okButton.button == null) return;
        bool ready = false;
        if (recipe != null && itemId > 0 && _quantityValid)
        {
            var context = new ShopContext(GameMain.mainPlayer);
            if (context.Active)
                ready = context.Quote(itemId, _quantity).Status == ShopStatus.Ready;
        }
        if (_window.okButton.button.interactable != ready)
            _window.okButton.button.interactable = ready;
    }

    private void UpdateQuantity(bool exchange, RecipeProto recipe)
    {
        if (_window.multiValueText == null) return;
        if (_window.plusButton != null && !_window.plusButton.gameObject.activeSelf)
            _window.plusButton.gameObject.SetActive(true);
        if (_window.minusButton != null && !_window.minusButton.gameObject.activeSelf)
            _window.minusButton.gameObject.SetActive(true);

        if (!exchange)
        {
            if (!_window.multiValueText.enabled) _window.multiValueText.enabled = true;
            if (_quantityRoot != null && _quantityRoot.gameObject.activeSelf) _quantityRoot.gameObject.SetActive(false);
            return;
        }

        if (_window.multiValueText.enabled) _window.multiValueText.enabled = false;
        if (_quantityRoot == null || _quantityField == null) return;
        if (!_quantityRoot.gameObject.activeSelf) _quantityRoot.gameObject.SetActive(true);
        if (!_quantityField.isFocused)
        {
            if (recipe == null)
            {
                if (_quantityField.text.Length != 0) _quantityField.SetTextWithoutNotify(string.Empty);
            }
            else
            {
                string wanted = _quantityValid ? _quantity.ToString(CultureInfo.InvariantCulture) : _quantityField.text;
                if (_quantityField.text != wanted) _quantityField.SetTextWithoutNotify(wanted);
            }
        }
    }

    private void UpdateQuote(bool exchange, RecipeProto recipe, int itemId, bool zh)
    {
        if (_quoteRoot == null) return;
        if (!exchange)
        {
            if (_quoteRoot.gameObject.activeSelf) _quoteRoot.gameObject.SetActive(false);
            _hasLastQuoteInputs = false;
            return;
        }
        if (!_quoteRoot.gameObject.activeSelf) _quoteRoot.gameObject.SetActive(true);

        bool listed = itemId > 0 && ShopRules.Listed(itemId);
        int unitPrice = itemId > 0 ? PointRules.GetUnitPrice(itemId) : 0;
        int stack = itemId > 0 ? (LDB.items.Select(itemId)?.StackSize ?? 1) : 1;
        int qty = _quantityValid ? _quantity : 0;
        var context = new ShopContext(GameMain.mainPlayer);
        ShopQuote quote = context.Active
            ? context.Quote(itemId, qty)
            : new ShopQuote(itemId, qty, ExchangeSaveData.Balance, true, false,
                ShopRules.SandboxFree(GameMain.sandboxToolsEnabled, _window != null && _window.isInstantItem));
        string name = itemId > 0 ? (LDB.items.Select(itemId)?.name ?? (recipe != null ? recipe.name : string.Empty))
            : string.Empty;

        var inputs = new QuoteInputs(zh, name, listed, context.Active, _quantityValid, unitPrice, qty, quote,
            BatchActive, stack, CurrentUnit(recipe, itemId), ExchangeSaveData.Balance, itemId);
        if (_hasLastQuoteInputs && _lastQuoteInputs.Equals(inputs)) return;
        _lastQuoteInputs = inputs;
        _hasLastQuoteInputs = true;

        QuoteView v = ReplicatorQuoteFormatter.Build(in inputs);
        SetText(_quoteName, v.Name);
        SetText(_quotePriceLabel, v.PriceLabel);
        SetText(_quotePrice, v.Price);
        SyncPriceValuePosition();
        SetText(_quotePointsLabel, v.PointsLabel);
        SetText(_quotePoints, v.Points);
        SetText(_quoteNotice, v.Notice);
        SetText(_quoteAffordableLabel, v.AffordableLabel);
        SetText(_quoteAffordable, v.Affordable);
        SetText(_quoteCostLabel, v.CostLabel);
        SetText(_quoteCost, v.Cost);
        SetText(_quoteActualLabel, v.ActualLabel);
        SetText(_quoteActual, v.Actual);

        SetColor(_quotePrice, v.PriceColor);
        SetTone(_quoteNotice, v.NoticeTone);
        SetTone(_quoteAffordable, v.AffordableTone);
        SetTone(_quoteCost, v.CostTone);
        SetTone(_quoteActual, v.ActualTone);
        if (_quoteNoticeBar != null)
        {
            Color barColor = ToColor(ReplicatorQuoteLayout.HeroToneColor(v.NoticeTone));
            if (_quoteNoticeBar.color != barColor) _quoteNoticeBar.color = barColor;
        }

        var sprite = itemId > 0 ? LDB.items.Select(itemId)?.iconSprite : null;
        if (_quoteIcon != null)
        {
            if (_lastQuoteIconSprite != sprite)
            {
                _quoteIcon.sprite = sprite;
                _lastQuoteIconSprite = sprite;
            }
            bool enabled = sprite != null;
            if (_quoteIcon.enabled != enabled) _quoteIcon.enabled = enabled;
        }
    }

    private void GlideSelection(bool exchange)
    {
        var selImg = _window.recipeSelImage;
        if (selImg == null) return;
        if (!exchange || SelectedRecipe == null || !selImg.gameObject.activeSelf)
        {
            if (selImg.gameObject.activeSelf) _selPos = selImg.rectTransform.anchoredPosition;
            _selPosInit = selImg.gameObject.activeSelf;
            return;
        }
        var recipe = SelectedRecipe;
        if (recipe != _selIndexRecipe || _selIndexGrid < 0)
        {
            _selIndexRecipe = recipe;
            _selIndexGrid = FindGridIndexOfRecipe(recipe);
        }
        if (_selIndexGrid < 0) return;
        Vector2 target = new Vector2((_selIndexGrid % 14) * 46 - 1, -(_selIndexGrid / 14) * 46 + 1);
        if (!_selPosInit || Time.realtimeSinceStartup - _openedAtRealtime < 0.35f ||
            Time.frameCount - _tabChangedFrame <= 2)
        {
            _selPos = target;
        }
        else
        {
            float dist = Vector2.Distance(_selPos, target);
            if (ReplicatorQuoteLayout.ShouldGlideSelection(true, false, false, dist))
            {
                float t = 1f - Mathf.Exp(-32f * Time.deltaTime);
                Vector2 next = Vector2.Lerp(_selPos, target, t);
                _selPos = Vector2.Distance(next, target) <= 0.6f ? target : next;
            }
            else
            {
                _selPos = target;
            }
        }
        _selPosInit = true;
        if (selImg.rectTransform.anchoredPosition != _selPos)
            selImg.rectTransform.anchoredPosition = _selPos;
    }

    private int FindGridIndexOfRecipe(RecipeProto recipe)
    {
        if (recipe == null || RecipeProtoArrayField == null) return -1;
        if (!(RecipeProtoArrayField.GetValue(_window) is RecipeProto[] protos)) return -1;
        for (int i = 0; i < protos.Length; i++)
            if (ReferenceEquals(protos[i], recipe)) return i;
        return -1;
    }

    private void LoadQuantity(RecipeProto recipe, int itemId)
    {
        if (itemId > 0 && _quantities.TryGetValue(itemId, out int saved))
            _quantity = ShopRules.ClampQuantity(saved);
        else
            _quantity = DefaultQuantity(recipe, itemId);
        _quantityValid = true;
        if (_quantityField != null)
            _quantityField.SetTextWithoutNotify(_quantity.ToString(CultureInfo.InvariantCulture));
    }

    private void SetQuantity(int itemId, int value)
    {
        _quantity = ShopRules.ClampQuantity(value);
        _quantityValid = true;
        if (itemId > 0) _quantities[itemId] = _quantity;
        if (_quantityField != null)
            _quantityField.SetTextWithoutNotify(_quantity.ToString(CultureInfo.InvariantCulture));
    }

    private void OnQuantityChanged(string text)
    {
        _quantityValid = ShopRules.TryQuantity(text, out int parsed);
        if (_quantityValid)
        {
            _quantity = parsed;
            int itemId = SelectedItemId(SelectedRecipe);
            if (itemId > 0) _quantities[itemId] = parsed;
        }
        TickInternal();
    }

    private void OnQuantityEndEdit(string text)
    {
        if (!_quantityValid)
        {
            // Invalid entry never commits a trade; restore the last valid count.
            _quantityValid = true;
            int itemId = SelectedItemId(SelectedRecipe);
            if (itemId > 0) _quantities[itemId] = _quantity;
        }
        if (_quantityField != null)
            _quantityField.SetTextWithoutNotify(_quantity.ToString(CultureInfo.InvariantCulture));
        TickInternal();
    }

    private bool BuildToggle()
    {
        if (_window == null || _window.queueTotalTimeText == null || _window.queueBg == null) return false;
        // Prefer batchSwitch: the prefab's instantItemSwitch has a persistent
        // Button listener to OnInstantSwitchClick, which must not be cloned.
        var source = _window.batchSwitch != null ? _window.batchSwitch : _window.instantItemSwitch;
        if (source == null) return false;
        var parent = _window.queueTotalTimeText.rectTransform.parent as RectTransform;
        if (parent == null) parent = _window.windowRect;
        if (parent == null) return false;
        _font = _window.queueTotalTimeText.font ?? Resources.Load<Font>("UI/Fonts/FZCDXJW");
        _toggleRoot = MakeRect(parent, "iex-exchange-toggle", 0, 0, 10, 10);
        var clone = Object.Instantiate(source.gameObject, _toggleRoot, false);
        clone.name = "iex-exchange-switch";
        clone.SetActive(false);
        var oldLabel = clone.transform.Find("label");
        if (oldLabel != null) Object.DestroyImmediate(oldLabel.gameObject);
        foreach (var receiver in clone.GetComponentsInChildren<UIEventReceiver>(true))
            Object.DestroyImmediate(receiver);
        var persistent = clone.GetComponent<Button>();
        if (persistent != null) persistent.onClick = new Button.ButtonClickedEvent();
        var button = clone.GetComponent<UIButton>();
        if (button != null)
        {
            button.eventReceiver = null;
            button.input = null;
            button.tips = default;
            button.highlighted = false;
        }
        _toggle = clone.GetComponent<UISwitch>();
        if (_toggle == null)
        {
            Object.Destroy(clone);
            return false;
        }
        _toggle.onToggle += OnToggle;
        _toggle.SetToggleNoEvent(Configured);
        _toggleSwitchRect = (RectTransform)_toggle.transform;
        clone.SetActive(true);

        _toggleLabel = MakeText(_toggleRoot, "label", 0, 0, 80, 24, 14, ToColor(ReplicatorQuoteLayout.ToggleLabelColor),
            TextAnchor.MiddleRight, _font);
        _toggleLabel.material = null;
        _toggleLabel.text = ReplicatorQuoteLayout.ToggleLabel(Localization.isZHCN);
        _toggleLabelWidthKey = _toggleLabel.text;
        _toggleLabelWidth = Mathf.Ceil(_toggleLabel.preferredWidth) + 4f;
        BuildHelpButton();
        return true;
    }

    private void UpdateToggleLabel(bool zh)
    {
        if (_toggleLabel == null) return;
        SetText(_toggleLabel, ReplicatorQuoteLayout.ToggleLabel(zh));
        if (_toggleLabel.material != null) _toggleLabel.material = null;
        Color white = ToColor(ReplicatorQuoteLayout.ToggleLabelColor);
        if (_toggleLabel.color != white) _toggleLabel.color = white;
    }

    private static UIButton FindHelpTemplate()
    {
        if (s_helpTemplate != null && s_helpTemplate.gameObject != null &&
            s_helpTemplate.gameObject.scene.IsValid() && s_helpTemplate.gameObject.name == "question-mark")
            return s_helpTemplate;
        foreach (var b in Resources.FindObjectsOfTypeAll<UIButton>())
        {
            if (b == null || !b.gameObject.scene.IsValid() || b.gameObject.name != "question-mark") continue;
            var img = b.GetComponent<Image>();
            if (img != null && img.sprite != null && img.sprite.name == "test-question-mark-32px" &&
                b.transform.Find("col") != null)
            {
                s_helpTemplate = b;
                return b;
            }
        }
        return null;
    }

    private bool BuildHelpButton()
    {
        if (_toggleRoot == null) return false;
        var template = FindHelpTemplate();
        if (template == null)
        {
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: native question-mark template missing; help icon skipped.");
            return false;
        }
        var clone = Object.Instantiate(template.gameObject, _toggleRoot, false);
        clone.name = "iex-exchange-help";
        clone.SetActive(false);
        foreach (var receiver in clone.GetComponentsInChildren<UIEventReceiver>(true))
            Object.DestroyImmediate(receiver);
        foreach (var btn in clone.GetComponents<Button>())
        {
            btn.onClick = new Button.ButtonClickedEvent();
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
        }

        var rt = (RectTransform)clone.transform;
        float sz = ReplicatorQuoteLayout.HelpIconSize;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = new Vector2(sz, sz);
        rt.localScale = Vector3.one;

        var img = clone.GetComponent<Image>();
        var ub = clone.GetComponent<UIButton>();
        if (img == null || ub == null)
        {
            Object.Destroy(clone);
            return false;
        }
        img.raycastTarget = false; // native child 'col' is the transparent raycast catcher

        var col = clone.transform.Find("col") as RectTransform;
        if (col != null)
        {
            col.anchorMin = new Vector2(0f, 0f);
            col.anchorMax = new Vector2(1f, 1f);
            col.pivot = new Vector2(0.5f, 0.5f);
            col.offsetMin = Vector2.zero;
            col.offsetMax = Vector2.zero;
            var colImg = col.GetComponent<Image>();
            if (colImg != null)
            {
                colImg.color = new Color(1f, 1f, 1f, 0f);
                colImg.raycastTarget = true;
            }
        }

        ub.button = null;
        ub.eventReceiver = null;
        ub.input = null;
        ub.highlighted = false;
        if (ub.transitions == null || ub.transitions.Length == 0)
        {
            ub.transitions = new[]
            {
                new UIButton.Transition
                {
                    target = img,
                    damp = 0.3f,
                    mouseoverSize = 1f,
                    pressedSize = 1f,
                    normalColor = new Color32(0xFF, 0xFF, 0xFF, 0x4E),
                    mouseoverColor = new Color32(0xFF, 0xFF, 0xFF, 0xBF),
                    pressedColor = new Color32(0xFF, 0xFF, 0xFF, 0xBF),
                    disabledColor = new Color32(0, 0, 0, 0)
                }
            };
        }
        foreach (var tr in ub.transitions)
            if (tr != null) tr.target = img;
        img.color = new Color32(0xFF, 0xFF, 0xFF, 0x4E);

        bool zh = Localization.isZHCN;
        ub.tips = new UIButton.TipSettings
        {
            topLevel = false,
            simpleGeneralTipPrefab = null,
            level = ReplicatorQuoteLayout.HelpTipLevel,
            delay = ReplicatorQuoteLayout.HelpTipDelay,
            itemId = 0,
            itemCount = 0,
            itemInc = 0,
            tipSprite = null,
            tipTitle = ReplicatorQuoteLayout.HelpTitle(zh),
            tipText = ReplicatorQuoteLayout.HelpBody(zh),
            corner = ReplicatorQuoteLayout.HelpTipCorner,
            offset = new Vector2(ReplicatorQuoteLayout.HelpTipOffsetX, ReplicatorQuoteLayout.HelpTipOffsetY),
            width = (int)ReplicatorQuoteLayout.HelpTipWidth,
            type = UIButton.ItemTipType.None
        };
        _helpButton = ub;
        _helpButtonRect = rt;
        _helpTipZh = zh;
        clone.SetActive(true);
        return true;
    }

    private void UpdateHelpTip(bool zh)
    {
        if (_helpButton == null) return;
        if (_helpTipZh.HasValue && _helpTipZh.Value == zh) return;
        _helpTipZh = zh;
        _helpButton.tips.tipTitle = ReplicatorQuoteLayout.HelpTitle(zh);
        _helpButton.tips.tipText = ReplicatorQuoteLayout.HelpBody(zh);
        if (_helpButton.tipShowing) _helpButton.UpdateTip();
    }

    private void LayoutToggle()
    {
        if (_toggleRoot == null || _toggle == null || _toggleSwitchRect == null || _window.queueTotalTimeText == null ||
            _window.queueBg == null) return;
        var parent = _toggleRoot.parent as RectTransform;
        var timer = _window.queueTotalTimeText.rectTransform;
        var queue = _window.queueBg.rectTransform;
        if (parent == null || timer == null || queue == null) return;
        Vector2 timerCenter = TopLeft(parent, timer.TransformPoint(timer.rect.center));
        Vector2 timerLeft = TopLeft(parent, timer.TransformPoint(new Vector3(timer.rect.xMin, timer.rect.center.y, 0)));
        Vector2 queueRight = TopLeft(parent, queue.TransformPoint(new Vector3(queue.rect.xMax, queue.rect.center.y, 0)));
        // Right-align our switch pill with the native sandbox switch pill (直接获得).
        var nativeSwComp = _window.instantItemSwitch != null ? _window.instantItemSwitch : _window.batchSwitch;
        var nativeSwRect = nativeSwComp != null ? nativeSwComp.transform as RectTransform : null;
        float switchRightX = nativeSwRect != null
            ? TopLeft(parent, nativeSwRect.TransformPoint(
                new Vector3(nativeSwRect.rect.xMax, nativeSwRect.rect.center.y, 0))).x
            : queueRight.x - 8f;
        float swW = _toggleSwitchRect.rect.width > 1f ? _toggleSwitchRect.rect.width : 38f;
        float swH = _toggleSwitchRect.rect.height > 1f ? _toggleSwitchRect.rect.height : 16f;
        float labelW = 0f;
        if (_toggleLabel != null)
        {
            if (_toggleLabelWidthKey != _toggleLabel.text || _toggleLabelWidth <= 0f)
            {
                _toggleLabelWidthKey = _toggleLabel.text;
                _toggleLabelWidth = Mathf.Ceil(_toggleLabel.preferredWidth) + 4f;
            }
            labelW = _toggleLabelWidth;
        }
        float timerW = Mathf.Max(timer.rect.width, _window.queueTotalTimeText.preferredWidth);
        float available = switchRightX - timerLeft.x;
        ReplicatorQuoteLayout.ComputeToggleRow(true, swW, labelW, out float fullW, out _, out _, out _);
        bool showLabel = labelW > 0f && timerW + ReplicatorQuoteLayout.ToggleLabelSwitchGap + fullW <= available;
        if (_toggleLabel != null && _toggleLabel.gameObject.activeSelf != showLabel)
            _toggleLabel.gameObject.SetActive(showLabel);
        ReplicatorQuoteLayout.ComputeToggleRow(showLabel, swW, labelW, out float totalW, out float helpLocalX,
            out float labelLocalX, out float switchLocalX);
        float x = switchRightX - totalW;
        float rowH = Mathf.Max(swH, _helpButtonRect != null ? ReplicatorQuoteLayout.HelpIconSize : 0f);
        float y = timerCenter.y - rowH * 0.5f;
        _toggleRoot.anchorMin = _toggleRoot.anchorMax = _toggleRoot.pivot = new Vector2(0f, 1f);
        _toggleRoot.sizeDelta = new Vector2(totalW, rowH);
        _toggleRoot.anchoredPosition = new Vector2(x, -y);
        if (_toggleLabel != null)
        {
            var lr = _toggleLabel.rectTransform;
            lr.anchorMin = lr.anchorMax = lr.pivot = new Vector2(0f, 1f);
            lr.sizeDelta = new Vector2(labelW, swH);
            lr.anchoredPosition = new Vector2(labelLocalX, -(rowH - swH) * 0.5f);
        }
        _toggleSwitchRect.anchorMin = _toggleSwitchRect.anchorMax = _toggleSwitchRect.pivot = new Vector2(0f, 1f);
        _toggleSwitchRect.sizeDelta = new Vector2(swW, swH);
        _toggleSwitchRect.anchoredPosition = new Vector2(switchLocalX, -(rowH - swH) * 0.5f);
        if (_helpButtonRect != null)
        {
            float helpW = ReplicatorQuoteLayout.HelpIconSize;
            _helpButtonRect.anchorMin = _helpButtonRect.anchorMax = _helpButtonRect.pivot = new Vector2(0f, 1f);
            _helpButtonRect.sizeDelta = new Vector2(helpW, helpW);
            _helpButtonRect.anchoredPosition = new Vector2(helpLocalX, -(rowH - helpW) * 0.5f);
        }

        if (timerW + ReplicatorQuoteLayout.ToggleLabelSwitchGap + totalW > available)
        {
            if (!_timerWidthClamped)
            {
                _timerOriginalWidth = timer.sizeDelta.x;
                _timerWidthClamped = true;
            }
            float limited = Mathf.Max(0f, available - totalW - ReplicatorQuoteLayout.ToggleLabelSwitchGap);
            timer.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, limited);
        }
        else if (_timerWidthClamped)
        {
            timer.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, _timerOriginalWidth);
            _timerWidthClamped = false;
        }
    }

    private bool BuildQuote()
    {
        if (_window == null || _window.treeGroup == null) return false;
        var tree = _window.treeGroup.transform as RectTransform;
        if (tree == null) return false;
        Text regular = _window.multiValueText;
        Text bold = _window.okButton != null ? _window.okButton.transform.Find("label")?.GetComponent<Text>() : null;
        if (regular == null) return false;
        if (bold == null) bold = regular;

        // Parent to recipe-tree so position (10 from window bottom), alpha and
        // activeInHierarchy follow native treeTweener2 and native _OnUpdate.
        // Build inactive so cloned Localizer/Text components never run OnEnable.
        _quoteRoot = new GameObject("iex-replicator-quote", typeof(RectTransform)).GetComponent<RectTransform>();
        _quoteRoot.SetParent(tree, false);
        _quoteRoot.gameObject.SetActive(false);
        _quoteRoot.gameObject.layer = tree.gameObject.layer;
        _quoteRoot.anchorMin = _quoteRoot.anchorMax = _quoteRoot.pivot = new Vector2(0f, 1f);
        _quoteRoot.sizeDelta = new Vector2(ReplicatorQuoteLayout.TreeWidth, ReplicatorQuoteLayout.TreeHeight);
        _quoteRoot.anchoredPosition = Vector2.zero;
        _quoteRoot.localScale = Vector3.one;
        _quoteRoot.localRotation = Quaternion.identity;
        _quoteRoot.SetSiblingIndex(0);

        var centerIconImage = tree.Find("center-icon")?.GetComponent<Image>();
        var iconSlotImg = MakePanelImage(_quoteRoot, "icon-slot", centerIconImage, ReplicatorQuoteLayout.IconSlotX,
            ReplicatorQuoteLayout.IconSlotY, ReplicatorQuoteLayout.IconSlotSize, ReplicatorQuoteLayout.IconSlotSize,
            ReplicatorQuoteLayout.IconBgColor);
        var iconSlot = iconSlotImg.rectTransform;

        var innerIcon = new GameObject("icon", typeof(RectTransform)).GetComponent<RectTransform>();
        innerIcon.SetParent(iconSlot, false);
        innerIcon.gameObject.layer = iconSlotImg.gameObject.layer;
        innerIcon.anchorMin = innerIcon.anchorMax = innerIcon.pivot = new Vector2(0.5f, 0.5f);
        innerIcon.sizeDelta = new Vector2(ReplicatorQuoteLayout.IconInnerSize, ReplicatorQuoteLayout.IconInnerSize);
        innerIcon.anchoredPosition = Vector2.zero;
        _quoteIcon = innerIcon.gameObject.AddComponent<Image>();
        _quoteIcon.preserveAspect = true;
        _quoteIcon.raycastTarget = false;
        _quoteIcon.enabled = false;

        _quoteName = MakeQuoteText(_quoteRoot, "name", bold, TextAnchor.MiddleLeft,
            ReplicatorQuoteLayout.NameFontSize, ReplicatorQuoteLayout.NameX, ReplicatorQuoteLayout.NameY,
            ReplicatorQuoteLayout.NameW, ReplicatorQuoteLayout.NameH, true,
            ReplicatorQuoteLayout.NameBestFitMin, ReplicatorQuoteLayout.NameFontSize);
        _quoteName.color = ToColor(ReplicatorQuoteLayout.WhiteColor);

        _quotePriceLabel = MakeQuoteText(_quoteRoot, "price-label", regular, TextAnchor.MiddleLeft,
            ReplicatorQuoteLayout.PriceLabelFontSize, ReplicatorQuoteLayout.PriceLabelX, ReplicatorQuoteLayout.PriceLabelY,
            ReplicatorQuoteLayout.PriceLabelW, ReplicatorQuoteLayout.PriceLabelH, false, 0, 0);
        _quotePriceLabel.color = ToColor(ReplicatorQuoteLayout.LabelColor);

        _quotePrice = MakeQuoteText(_quoteRoot, "price", bold, TextAnchor.MiddleLeft,
            ReplicatorQuoteLayout.PriceFontSize, ReplicatorQuoteLayout.PriceX, ReplicatorQuoteLayout.PriceY,
            ReplicatorQuoteLayout.PriceW, ReplicatorQuoteLayout.PriceH, false, 0, 0);

        MakePanelImage(_quoteRoot, "points-card", centerIconImage, ReplicatorQuoteLayout.PointsCardX,
            ReplicatorQuoteLayout.PointsCardY, ReplicatorQuoteLayout.PointsCardW, ReplicatorQuoteLayout.PointsCardH,
            ReplicatorQuoteLayout.CardBgColor);
        _quotePointsLabel = MakeQuoteText(_quoteRoot, "points-label", regular, TextAnchor.MiddleLeft,
            ReplicatorQuoteLayout.PointsLabelFontSize, ReplicatorQuoteLayout.PointsLabelX, ReplicatorQuoteLayout.PointsLabelY,
            ReplicatorQuoteLayout.PointsLabelW, ReplicatorQuoteLayout.PointsLabelH, false, 0, 0);
        _quotePointsLabel.color = ToColor(ReplicatorQuoteLayout.LabelColor);

        _quotePoints = MakeQuoteText(_quoteRoot, "points", bold, TextAnchor.MiddleLeft,
            ReplicatorQuoteLayout.PointsFontSize, ReplicatorQuoteLayout.PointsX, ReplicatorQuoteLayout.PointsY,
            ReplicatorQuoteLayout.PointsW, ReplicatorQuoteLayout.PointsH, false, 0, 0);
        _quotePoints.color = ToColor(ReplicatorQuoteLayout.WhiteColor);

        MakePanelImage(_quoteRoot, "status-strip", centerIconImage, ReplicatorQuoteLayout.NoticeBgX,
            ReplicatorQuoteLayout.NoticeBgY, ReplicatorQuoteLayout.NoticeBgW, ReplicatorQuoteLayout.NoticeBgH,
            ReplicatorQuoteLayout.NoticeBgColor);
        _quoteNoticeBar = MakeAccentBar(_quoteRoot, "notice-bar", ReplicatorQuoteLayout.NoticeBarX,
            ReplicatorQuoteLayout.NoticeBarY, ReplicatorQuoteLayout.NoticeBarW, ReplicatorQuoteLayout.NoticeBarH,
            ReplicatorQuoteLayout.WhiteColor);
        _quoteNotice = MakeQuoteText(_quoteRoot, "notice", regular, TextAnchor.MiddleLeft,
            ReplicatorQuoteLayout.NoticeFontSize, ReplicatorQuoteLayout.NoticeX, ReplicatorQuoteLayout.NoticeY,
            ReplicatorQuoteLayout.NoticeW, ReplicatorQuoteLayout.NoticeH, true,
            ReplicatorQuoteLayout.NoticeBestFitMin, ReplicatorQuoteLayout.NoticeFontSize);

        BuildMetricCard(centerIconImage, regular, bold, "affordable-card", "affordable-accent",
            ReplicatorQuoteLayout.Card1X, ReplicatorQuoteLayout.AccentCyan, "affordable-label", "affordable",
            out var affLbl, out var affVal);
        _quoteAffordableLabel = affLbl;
        _quoteAffordable = affVal;

        BuildMetricCard(centerIconImage, regular, bold, "cost-card", "cost-accent",
            ReplicatorQuoteLayout.Card2X, ReplicatorQuoteLayout.AccentOrange, "cost-label", "cost",
            out var costLbl, out var costVal);
        _quoteCostLabel = costLbl;
        _quoteCost = costVal;

        BuildMetricCard(centerIconImage, regular, bold, "actual-card", "actual-accent",
            ReplicatorQuoteLayout.Card3X, ReplicatorQuoteLayout.AccentGreen, "actual-label", "actual",
            out var actLbl, out var actVal);
        _quoteActualLabel = actLbl;
        _quoteActual = actVal;

        _quoteRoot.gameObject.SetActive(false);
        return true;
    }

    private void BuildMetricCard(Image panelTemplate, Text regular, Text bold, string cardName, string accentName,
        float cardX, Rgba32 accentColor, string labelName, string valueName, out Text label, out Text value)
    {
        MakePanelImage(_quoteRoot, cardName, panelTemplate, cardX, ReplicatorQuoteLayout.CardY,
            ReplicatorQuoteLayout.CardW, ReplicatorQuoteLayout.CardH, ReplicatorQuoteLayout.CardBgColor);
        MakeAccentBar(_quoteRoot, accentName, cardX + ReplicatorQuoteLayout.AccentInsetX, ReplicatorQuoteLayout.CardY,
            ReplicatorQuoteLayout.CardW - ReplicatorQuoteLayout.AccentInsetX * 2f, ReplicatorQuoteLayout.AccentH, accentColor);

        float innerX = cardX + ReplicatorQuoteLayout.CardPadX;
        label = MakeQuoteText(_quoteRoot, labelName, regular, TextAnchor.MiddleLeft,
            ReplicatorQuoteLayout.StatLabelFontSize, innerX,
            ReplicatorQuoteLayout.CardY + ReplicatorQuoteLayout.CardLabelOffsetY,
            ReplicatorQuoteLayout.CardInnerW, ReplicatorQuoteLayout.CardLabelH, false, 0, 0);
        label.color = ToColor(ReplicatorQuoteLayout.LabelColor);
        value = MakeQuoteText(_quoteRoot, valueName, bold, TextAnchor.MiddleLeft,
            ReplicatorQuoteLayout.StatValueFontSize, innerX,
            ReplicatorQuoteLayout.CardY + ReplicatorQuoteLayout.CardValueOffsetY,
            ReplicatorQuoteLayout.CardInnerW, ReplicatorQuoteLayout.CardValueH, true,
            ReplicatorQuoteLayout.StatValueBestFitMin, ReplicatorQuoteLayout.StatValueFontSize);
    }

    private static Image MakePanelImage(RectTransform parent, string name, Image templateImg,
        float winX, float winY, float w, float h, Rgba32 color)
    {
        var r = MakeTreeRect(parent, name, winX, winY, w, h);
        var img = r.gameObject.AddComponent<Image>();
        if (templateImg != null)
        {
            img.sprite = templateImg.sprite;
            img.type = templateImg.type;
            img.pixelsPerUnitMultiplier = templateImg.pixelsPerUnitMultiplier;
        }
        img.material = null;
        img.color = ToColor(color);
        img.raycastTarget = false;
        return img;
    }

    private static Image MakeAccentBar(RectTransform parent, string name, float winX, float winY,
        float w, float h, Rgba32 color)
    {
        var r = MakeTreeRect(parent, name, winX, winY, w, h);
        var img = r.gameObject.AddComponent<Image>();
        img.sprite = null;
        img.type = Image.Type.Simple;
        img.material = null;
        img.color = ToColor(color);
        img.raycastTarget = false;
        return img;
    }

    private void SyncPriceValuePosition()
    {
        if (_quotePrice == null || _quotePriceLabel == null) return;
        float lw = Mathf.Ceil(_quotePriceLabel.preferredWidth);
        if (_priceLabelMeasuredW > 0f && Mathf.Abs(lw - _priceLabelMeasuredW) < 0.5f) return;
        _priceLabelMeasuredW = lw;
        float winX = ReplicatorQuoteLayout.PriceLabelX + lw + ReplicatorQuoteLayout.PriceValueGap;
        float width = Mathf.Max(40f, ReplicatorQuoteLayout.PriceRightLimit - winX);
        var rt = _quotePrice.rectTransform;
        rt.anchoredPosition = new Vector2(winX - ReplicatorQuoteLayout.TreeLeftInWindow, rt.anchoredPosition.y);
        rt.sizeDelta = new Vector2(width, rt.sizeDelta.y);
    }

    private bool BuildQuantity()
    {
        if (_window == null || _window.multiValueText == null) return false;
        var native = _window.multiValueText;
        var parent = native.rectTransform.parent as RectTransform;
        if (parent == null) return false;

        _quantityRoot = new GameObject("iex-replicator-quantity", typeof(RectTransform)).GetComponent<RectTransform>();
        _quantityRoot.SetParent(parent, false);
        _quantityRoot.gameObject.SetActive(false);
        _quantityRoot.gameObject.layer = parent.gameObject.layer;
        var nrt = native.rectTransform;
        _quantityRoot.anchorMin = nrt.anchorMin;
        _quantityRoot.anchorMax = nrt.anchorMax;
        _quantityRoot.pivot = nrt.pivot;
        _quantityRoot.sizeDelta = nrt.sizeDelta;
        _quantityRoot.anchoredPosition = nrt.anchoredPosition;
        _quantityRoot.localScale = Vector3.one;
        _quantityRoot.localRotation = Quaternion.identity;

        var clone = Object.Instantiate(native.gameObject, _quantityRoot, false);
        clone.name = "text";
        StripNonTextComponents(clone, out _quantityText);
        var trt = _quantityText.rectTransform;
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.pivot = new Vector2(0.5f, 0.5f);
        trt.sizeDelta = Vector2.zero;
        trt.anchoredPosition = Vector2.zero;
        _quantityText.fontSize = native.fontSize;
        _quantityText.color = ToColor(ReplicatorQuoteLayout.OrangeColor);
        _quantityText.alignment = TextAnchor.MiddleCenter;
        _quantityText.resizeTextForBestFit = false;
        _quantityText.horizontalOverflow = HorizontalWrapMode.Overflow;
        _quantityText.verticalOverflow = VerticalWrapMode.Overflow;
        _quantityText.raycastTarget = true;

        _quantityField = _quantityRoot.gameObject.AddComponent<InputField>();
        _quantityField.targetGraphic = _quantityText;
        _quantityField.textComponent = _quantityText;
        _quantityField.transition = Selectable.Transition.None;
        _quantityField.contentType = InputField.ContentType.IntegerNumber;
        _quantityField.characterLimit = 4;
        _quantityField.navigation = new Navigation { mode = Navigation.Mode.None };
        _quantityField.lineType = InputField.LineType.SingleLine;
        _quantityField.selectionColor = new Color(0.38f, 0.85f, 1f, 0.28f);
        _quantityField.SetTextWithoutNotify("1");
        _quantityField.onValueChanged.AddListener(OnQuantityChanged);
        _quantityField.onEndEdit.AddListener(OnQuantityEndEdit);
        _quantityRoot.gameObject.SetActive(false);
        return true;
    }

    private void SetTreeContentHidden(bool hidden)
    {
        if (_window == null || _window.treeGroup == null) return;
        var tree = _window.treeGroup.transform;
        if (hidden)
        {
            if (!_treeContentHidden)
            {
                _initialTreeChildren.Clear();
                for (int i = 0; i < tree.childCount; i++)
                {
                    var child = tree.GetChild(i);
                    if (IsPreservedTreeChild(child)) continue;
                    _initialTreeChildren.Add(new KeyValuePair<Transform, bool>(child, child.gameObject.activeSelf));
                }
            }
            _treeContentHidden = true;
            for (int i = 0; i < tree.childCount; i++)
            {
                var child = tree.GetChild(i);
                if (IsPreservedTreeChild(child)) continue;
                if (child.gameObject.activeSelf) child.gameObject.SetActive(false);
            }
            return;
        }

        if (!_treeContentHidden) return;
        _treeContentHidden = false;
        _nativeTreeListItems.Clear();
        CollectListItems(TreeDownListField?.GetValue(_window) as System.Collections.IEnumerable, _nativeTreeListItems);
        CollectListItems(TreeUpListField?.GetValue(_window) as System.Collections.IEnumerable, _nativeTreeListItems);

        foreach (var pair in _initialTreeChildren)
        {
            var t = pair.Key;
            if (t == null || _nativeTreeListItems.Contains(t)) continue;
            if (t.gameObject.activeSelf != pair.Value) t.gameObject.SetActive(pair.Value);
        }
        // Native never deactivates treeMainBox (center-icon) or treeMainHLine (hline).
        tree.Find("center-icon")?.gameObject.SetActive(true);
        tree.Find("hline")?.gameObject.SetActive(true);

        // Re-run native selection layout so treeDownList/treeUpList item visibility,
        // icons, counts and positions match vanilla exactly (no blanket SetActive).
        if (SelectedRecipe != null && OnSelectedRecipeChangeMethod != null)
            OnSelectedRecipeChangeMethod.Invoke(_window, new object[] { false });
        _initialTreeChildren.Clear();
    }

    private static bool IsPreservedTreeChild(Transform child) =>
        child.name == "count" || child.name == "ok-btn" || child.name.StartsWith("iex-", StringComparison.Ordinal);

    private static void CollectListItems(System.Collections.IEnumerable list, HashSet<Transform> into)
    {
        if (list == null) return;
        foreach (var item in list)
            if (item is UIButton b && b != null) into.Add(b.transform);
    }

    private static Text MakeQuoteText(RectTransform parent, string name, Text template, TextAnchor align,
        int fontSize, float winX, float winY, float w, float h, bool bestFit, int bestFitMin, int bestFitMax)
    {
        var go = Object.Instantiate(template.gameObject, parent, false);
        go.name = name;
        StripNonTextComponents(go, out var label);
        var rt = label.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = new Vector2(winX - ReplicatorQuoteLayout.TreeLeftInWindow,
            -(winY - ReplicatorQuoteLayout.TreeTopInWindowExpanded));
        label.font = template.font;
        // Dynamic font atlases must render with the default UI material; native
        // widget-text-alpha-5x on pure white / bright tints washes glyphs into blobs.
        label.material = null;
        label.fontSize = fontSize;
        label.fontStyle = FontStyle.Normal;
        label.alignment = align;
        label.alignByGeometry = false;
        label.supportRichText = false;
        label.resizeTextForBestFit = bestFit;
        if (bestFit)
        {
            label.resizeTextMinSize = bestFitMin;
            label.resizeTextMaxSize = bestFitMax;
        }
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.lineSpacing = 1f;
        label.raycastTarget = false;
        label.text = string.Empty;
        return label;
    }

    private static void StripNonTextComponents(GameObject go, out Text label)
    {
        foreach (var comp in go.GetComponents<Component>())
        {
            if (comp is RectTransform || comp is Text) continue;
            if (comp is Behaviour behaviour) behaviour.enabled = false;
            Object.Destroy(comp);
        }
        label = go.GetComponent<Text>();
    }

    private static RectTransform MakeTreeRect(RectTransform parent, string name, float winX, float winY, float w, float h)
    {
        var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        r.SetParent(parent, false);
        r.gameObject.layer = parent.gameObject.layer;
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
        r.sizeDelta = new Vector2(w, h);
        r.anchoredPosition = new Vector2(winX - ReplicatorQuoteLayout.TreeLeftInWindow,
            -(winY - ReplicatorQuoteLayout.TreeTopInWindowExpanded));
        return r;
    }

    private static void SetText(Text target, string value)
    {
        if (target != null && target.text != value) target.text = value;
    }

    private static void SetColor(Text target, Rgba32 rgba)
    {
        if (target == null) return;
        Color c = ToColor(rgba);
        if (target.color != c) target.color = c;
    }

    private static void SetTone(Text target, QuoteTone tone)
    {
        if (target == null) return;
        Color c = ToColor(ReplicatorQuoteLayout.HeroToneColor(tone));
        if (target.color != c) target.color = c;
    }

    private static Color ToColor(Rgba32 c) => new Color32(c.R, c.G, c.B, c.A);

    private static Vector2 TopLeft(RectTransform parent, Vector3 world)
    {
        Vector3 local = parent.InverseTransformPoint(world);
        return new Vector2(local.x - parent.rect.xMin, parent.rect.yMax - local.y);
    }

    private static RectTransform MakeRect(Transform parent, string name, int x, int y, int w, int h)
    {
        var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        r.SetParent(parent, false);
        r.gameObject.layer = parent.gameObject.layer;
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
        r.sizeDelta = new Vector2(w, h);
        r.anchoredPosition = new Vector2(x, -y);
        return r;
    }

    private static Text MakeText(Transform parent, string name, int x, int y, int w, int h, int size,
                                 Color color, TextAnchor align, Font font)
    {
        var label = MakeRect(parent, name, x, y, w, h).gameObject.AddComponent<Text>();
        label.font = font;
        label.fontSize = size;
        label.color = color;
        label.alignment = align;
        label.raycastTarget = false;
        label.resizeTextForBestFit = false;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        return label;
    }
}
