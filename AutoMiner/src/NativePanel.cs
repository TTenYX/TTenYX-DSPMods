using System;
using System.Collections.Generic;
using AutoMiner.Planning;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AutoMiner;

internal sealed partial class NativePanel : IDisposable
{
    private readonly HashSet<EVeinType> availableTypes;
    private readonly HashSet<EVeinType> selected;
    private readonly Action<int> start;
    private readonly Action cancel, dense, grid;
    private readonly Action<PlanetData, DepositRow> navigate;
    private readonly Func<PlanetData, EVeinType, int, bool> isNavigating;
    private UIGame game;
    private GameData session;
    private int language;
    private Window main, settings;
    private PanelIntent intent;
    private DepositDetailPreference detailPreference = new();
    private bool running, hasLocalPlanet;
    private static readonly HashSet<EVeinType> NoTypes = new();

    internal bool TryEscape()
    {
        if (main == null || !main.active || !main.gameObject.activeInHierarchy) return false;
        switch (intent.Escape())
        {
            case PanelIntent.Closed.Settings:
                CloseSettings("Escape");
                return true;
            case PanelIntent.Closed.Main:
                main._Close();
                AutoMinerPlugin.Trace("panel closed by Escape");
                return true;
            default:
                return false;
        }
    }

    private void TogglePin()
    {
        intent.TogglePin();
        ApplyPinOrder();
    }

    private void ApplyPinOrder()
    {
        // Same window layer as PlanetFinder; keep our own settings operable when open.
        if (!intent.Pinned || main == null || !main.active) return;
        var upper = settings != null && settings.active ? settings.transform : null;
        var layer = main.transform.parent;
        if (upper == null)
        {
            if (main.transform.GetSiblingIndex() != layer.childCount - 1) main.transform.SetAsLastSibling();
        }
        else if (upper.parent == layer && (main.transform.GetSiblingIndex() != layer.childCount - 2 ||
            upper.GetSiblingIndex() != layer.childCount - 1))
        {
            main.transform.SetAsLastSibling();
            upper.SetAsLastSibling();
        }
    }

    internal bool IsOpen => intent.Main;
    internal bool Pinned => intent.Pinned;
    internal bool CapturingShortcut => settings != null && settings.active && settings.Recording;

    // Called before any gameplay shortcut can see the same frame's key press.
    internal bool CaptureInput(bool allowed) => CapturingShortcut && settings.PollShortcut(allowed);

    internal NativePanel(HashSet<EVeinType> availableTypes, HashSet<EVeinType> selected, Action<int> start, Action cancel, Action dense,
        Action<PlanetData, DepositRow> navigate, Func<PlanetData, EVeinType, int, bool> isNavigating, Action grid = null)
    {
        this.availableTypes = availableTypes;
        this.selected = selected;
        this.start = start;
        this.cancel = cancel;
        this.dense = dense;
        this.grid = grid;
        this.navigate = navigate;
        this.isNavigating = isNavigating;
    }

    internal void Refresh(UIGame ui, PlanetData planet, bool toggleRequested, bool ready, PanelTask task, bool replace,
        bool solids, bool oil, bool collectors, DepositRow[] rows, CollectorCensus collection, int maxRows, bool singleBusy, bool denseBusy)
    {
        // Only a real save/session change resets user intent. Native views,
        // pauses, and an unloaded local planet aren't close requests.
        if (session != null && session != GameMain.data) Dispose();
        var data = ui != null && ui.inited ? ui.gameData : null;
        if (data == null || data != GameMain.data) return;
        var lc = Localization.CurrentLanguageLCID;
        if (ui != game || data != session || lc != language)
        {
            DestroyWindows();
            game = ui;
            session = data;
            language = lc;
        }
        hasLocalPlanet = planet != null;
        running = task.Active;
        if (toggleRequested && (hasLocalPlanet || intent.Main))
        {
            var wasOpen = intent.Main;
            if (intent.ToggleMainShortcut() && wasOpen) CloseOwnedWindows("panel shortcut");
        }
        if (!intent.Main) return;
        try
        {
            var isGas = planet?.type == EPlanetType.Gas;
            if (main == null)
            {
                main = Window.Build(game, false, CloseAtCross, OpenSettings, start, cancel, TogglePin, dense, grid, detailPreference, isGas);
                main.SetEquipmentHook(EquipmentChanged);
                main.RebuildFilters(MineralFilter.Catalog(LDB.veins?.dataArray, availableTypes), ToggleOre);
            }
            main.RefreshMainSize(isGas);
            main.PrepareResources(planet, isGas, collection, maxRows);
            main.UpdateMain(planet?.displayName ?? L("无已加载的本地星球", "No loaded local planet"), hasLocalPlanet, ready, task, replace,
                hasLocalPlanet && solids, hasLocalPlanet && oil, isGas, collectors,
                hasLocalPlanet ? availableTypes : NoTypes, hasLocalPlanet ? selected : NoTypes, singleBusy, denseBusy);
            if (!isGas) main.UpdateDeposits(planet, rows, selected, maxRows, navigate, isNavigating);
            main.RefreshPin(intent.Pinned);
            if (!main.active)
            {
                main.Open();
                AutoMinerPlugin.Note($"panel opened: planet={planet?.id ?? 0}, ready={ready}, {main.Size}");
            }
            if (intent.Settings) EnsureSettings();
            ApplyPinOrder();
        }
        catch (Exception ex)
        {
            DestroyWindows();
            intent = default; // Do not rebuild a broken window every frame.
            AutoMinerPlugin.Warn("Could not draw the AutoMiner window: " + ex);
            AutoMinerPlugin.Notify("采矿面板加载失败，详情见 BepInEx 日志。", "Could not open the mining panel. See the BepInEx log.");
        }
    }

    // Picking an extractor selects crude oil; picking an advanced miner makes sure
    // at least one solid ore is selected. Both rules stay overridable by the player.
    private void EquipmentChanged(int index)
    {
        if (index == 1)
        {
            if (availableTypes.Contains(EVeinType.Oil)) selected.Add(EVeinType.Oil);
            return;
        }
        if (index != 0) return;
        foreach (var type in selected)
            if (type != EVeinType.None && type != EVeinType.Oil) return;
        foreach (var type in availableTypes)
            if (type != EVeinType.None && type != EVeinType.Oil) selected.Add(type);
    }

    private void ToggleOre(EVeinType type)
    {
        if (running || !hasLocalPlanet || main == null || !main.active || UIMessageBox.activeCount != 0) return;
        var wasSelected = type != EVeinType.None && selected.Contains(type);
        MineralFilter.Toggle(availableTypes, selected, type);
        // Picking a mineral also picks the machine that mines it; picking the
        // machine selects its mineral. Only an explicit switch, both stay manual.
        if (type != EVeinType.None && !wasSelected && selected.Contains(type)) main.PreferEquipment(type);
    }

    private void OpenSettings()
    {
        if (main == null || !main.active) return;
        intent.OpenSettings();
        EnsureSettings();
        settings?.transform.SetAsLastSibling();
    }

    private void EnsureSettings()
    {
        try
        {
            settings ??= Window.Build(game, true, CloseSettingsAtCross, null, null, null);
            settings.UpdateSettings(!running);
            if (settings.active) return;
            settings.Open();
            AutoMinerPlugin.Note("settings opened: " + settings.Size);
        }
        catch (Exception ex)
        {
            if (settings != null) settings._Destroy();
            settings = null;
            intent.CloseSettings();
            AutoMinerPlugin.Warn("Could not draw AutoMiner settings: " + ex);
            AutoMinerPlugin.Notify("配置面板加载失败，详情见 BepInEx 日志。", "Could not open AutoMiner settings. See the BepInEx log.");
        }
    }

    private void CloseSettingsAtCross() => CloseSettings("close button");

    private void CloseSettings(string reason)
    {
        intent.CloseSettings();
        settings?._Close();
        AutoMinerPlugin.Trace("settings closed by " + reason);
    }

    private void CloseAtCross()
    {
        intent.CloseMain(); // The X is an explicit close, even when pinned.
        CloseOwnedWindows("close button");
    }

    private void CloseOwnedWindows(string reason)
    {
        settings?._Close();
        main?._Close();
        AutoMinerPlugin.Trace("panel closed by " + reason);
    }

    private void DestroyWindows()
    {
        if (main != null) main._Destroy();
        if (settings != null) settings._Destroy();
        main = settings = null;
    }

    public void Dispose()
    {
        DestroyWindows();
        intent = default;
        session = null;
        game = null;
    }

    private static string L(string zh, string en) => AutoMinerPlugin.Local(zh, en);

    private sealed partial class Window : ManualBehaviour
    {
        private const float SettingsWidth = BatchPanelLayout.SettingsWidth;
        private const float Left = BatchPanelLayout.Side, Top = BatchPanelLayout.Header;
        private const float IconSize = BatchPanelLayout.IconSize;
        private static readonly Color Ink = new(1f, 1f, 1f, 0.88f);
        private static readonly Color Hint = new(1f, 1f, 1f, 0.65f);
        private static readonly Color ListInk = new(0f, 0f, 0f, 0.56f);
        private static readonly Color SummaryEdgeInk = new(0f, 0f, 0f, 0.36f);
        private static readonly Color FullCoverageInk = new Color32(140, 225, 150, 255);
        private static readonly Color OverlapInk = new Color32(255, 177, 103, 255);
        private static readonly Color ReuseInk = new Color32(126, 196, 255, 255);
        private static readonly Color ProgressInk = new Color32(123, 217, 231, 255);
        private UIGame game;
        private Font font;
        private RectTransform root, frame, body, filters, equipmentBar;
        private Text planet, mode, selection, status, batchCaption, denseCaption;
        private Text coverage, stopCaption, detailToggleCaption;
        private UIButton detailToggle;
        private DetailChevron detailChevron;
        private DepositDetailPreference detailsPreference;
        private RectTransform progressTrack, progressFill;
        private int selectedCount = -1, availableCount = -1;
        private bool lastFullRate;
        private UIButton denseButton, gridButton;
        private UIButton autoSupplyButton;
        private Text autoSupplyCaption;
        private Image denseIcon;
        private ShortcutRecorder recorder;
        internal bool Recording => recorder?.Active == true;
        internal bool PollShortcut(bool allowed) => recorder.Poll(allowed);
        protected override void _OnClose()
        {
            recorder?.Cancel();
            if (detailToggle != null) detailToggle.CloseTip();
        }
        private UIButton all, cancel, pin, batchButton;
        private readonly List<(EVeinType Type, UIButton Button, Image Icon)> ore = new();
        private readonly List<(UIButton Button, Image Icon)> equipmentTiles = new();
        private readonly List<Action<bool>> configSync = new();
        private int equipmentMask, selectedEquipment = -1;
        private Action<int> onEquipment;
        private readonly HashSet<EVeinType> listSelection = new();
        private readonly DepositListView depositList = new();
        private readonly (UIButton button, Text caption)[] depositSorts = new (UIButton, Text)[(int)DepositSort.Equivalent];
        private UIButton foldAll;
        private Text foldAllCaption;
        private bool depositListDirty;
        private int layoutRows;
        private readonly List<DepositTile> depositTiles = new();
        private DepositRow[] lastDeposits;
        private PlanetData listPlanet;
        private (EVeinType Type, int Group) selectedDeposit;
        private bool hasSelectedDeposit, selectionDirty;
        private RectTransform depositSection, depositHeader, depositViewport, depositContent, depositTrack;
        private ScrollRect depositScroll;
        private Scrollbar depositBar;
        private Text depositEmpty;
        private int firstRow = -1;
        private float depositRowWidth, listWidth = BatchPanelLayout.FooterWidth, footerStatusWidth = BatchPanelLayout.FooterStatusWidth;
        private Action<PlanetData, DepositRow> rowNavigate;
        private Func<PlanetData, EVeinType, int, bool> rowActive;

        private sealed class SummaryRowButton : Button
        {
            internal EVeinType Type;
            private EVeinType pressedType;

            public override void OnPointerDown(UnityEngine.EventSystems.PointerEventData eventData)
            {
                pressedType = Type;
                base.OnPointerDown(eventData);
            }

            public override void OnPointerClick(UnityEngine.EventSystems.PointerEventData eventData)
            {
                if (pressedType == Type) base.OnPointerClick(eventData);
                pressedType = EVeinType.None;
            }
        }

        private sealed class DepositTile
        {
            internal RectTransform Root, NameSlot;
            internal SummaryRowButton SummaryHit;
            internal Image Icon;
            internal Image Background;
            internal RectTransform SummaryEdges, SelectedEdge;
            internal Text Name, Ordinal, Total, Covered, Missing, Bindings, Reuse, FoldCaption, Rate;
            internal MachineBadge Small, Large, Oil;
            internal UIButton Navigate, Fold;
            internal DepositListView.Entry Item;
            internal bool Bound;
        }
        private sealed class MachineBadge
        {
            internal RectTransform Root;
            internal Text Count;
        }

        private float width, inner, screenWidth, screenHeight, expandedWidth, layoutWidth = -1f;
        private bool wide, needsPositionClamp;
        internal bool Wide => wide;
        internal float ScreenWidth => screenWidth;
        internal string Size => $"root={root.rect.size}, skin={frame.rect.size}, contentWidth={inner:0}";

        internal static Window Build(UIGame game, bool config, Action close, Action gear, Action<int> start, Action stop,
            Action togglePin = null, Action dense = null, Action grid = null, DepositDetailPreference detailsPreference = null, bool isGas = false)
        {
            if (close == null) throw new ArgumentNullException(nameof(close));
            var source = game.inserterWindow;
            if (source == null || !(source.transform.parent is RectTransform parent))
                throw new InvalidOperationException("Missing inserter window or native window layer.");
            var stage = new GameObject("AutoMiner inactive staging", typeof(RectTransform));
            stage.SetActive(false);
            stage.transform.SetParent(parent, false);
            GameObject clone = null;
            try
            {
                clone = Object.Instantiate(source.gameObject, stage.transform, false);
                clone.SetActive(false);
                clone.transform.SetParent(parent, false);
                clone.name = config ? "AutoMinerSettings" : "AutoMinerWindow";
                Object.DestroyImmediate(clone.GetComponent<UIInserterWindow>());
                // The inserter root has its own Localizer; OnEnable restores the 290-unit
                // vanilla width. Strip it from the owned clone, not just the title label.
                foreach (var localizer in clone.GetComponentsInChildren<Localizer>(true)) Object.DestroyImmediate(localizer);
                for (var i = clone.transform.childCount - 1; i >= 0; --i)
                {
                    var child = clone.transform.GetChild(i);
                    if (child.name != "panel-bg" && child.name != "shadow") Object.DestroyImmediate(child.gameObject);
                }
                var window = clone.AddComponent<Window>();
                window.game = game;
                window.detailsPreference = detailsPreference;
                window.BuildShell(parent, config, gear, togglePin, close, isGas);
                if (config) window.BuildSettings();
                else window.BuildMain(start, stop, dense, grid, isGas);
                window._Create();
                window._Init(game.gameData);
                return window;
            }
            catch
            {
                if (clone != null) Object.Destroy(clone);
                throw;
            }
            finally { Object.Destroy(stage); }
        }

        private void BuildShell(RectTransform parent, bool config, Action gear, Action togglePin, Action close, bool isGas)
        {
            root = (RectTransform)transform;
            frame = root.Find("panel-bg") as RectTransform ?? throw new InvalidOperationException("Missing native panel-bg.");
            var button = frame.Find("close-btn")?.GetComponentInChildren<Button>(true) ?? frame.GetComponentInChildren<Button>(true);
            if (button == null) throw new InvalidOperationException("Missing native close button.");
            var drag = GetComponent<UIWindowDrag>();
            if (drag == null || drag.dragTrigger == null || drag.screenRect == null ||
                !drag.dragTrigger.transform.IsChildOf(frame))
                throw new InvalidOperationException("The inserter window has no usable native drag zone.");
            drag.dragTrans = drag.refTrans = root;
            // Keep the original frame and drag area with the same clamping
            // as PlanetFinder. Set the native close button explicitly for each window.
            screenWidth = parent.rect.width;
            screenHeight = parent.rect.height;
            expandedWidth = BatchPanelLayout.WidthForScreen(screenWidth, screenHeight);
            width = config ? SettingsWidth : MainWidth(isGas);
            wide = !config && !isGas && BatchPanelLayout.HasRightPane(width);
            inner = width - 2 * Left;
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(width, config ? BatchPanelLayout.SettingsHeight : 270);
            var spare = Mathf.Max(0, (parent.rect.width - width) * 0.5f - 28f);
            root.anchoredPosition = new Vector2(config ? 0f : Mathf.Min(278f, spare), 0f);
            root.gameObject.AddComponent<UIScrollZone>();

            var title = frame.Find("title-text")?.GetComponent<Text>() ?? throw new InvalidOperationException("Missing native title text.");
            font = L("zh", "en") == "zh" ? Resources.Load<Font>("UI/Fonts/FZCDXJW") ?? game.planetDetail?.typeText?.font ?? title.font : title.font;
            if (font == null) throw new InvalidOperationException("Missing native UI font.");
            title.font = font;
            title.text = config ? L("行星批量采矿设置", "AutoMiner Settings") : L("行星批量采矿", "AutoMiner");
            title.raycastTarget = false;
            title.alignment = TextAnchor.MiddleLeft;
            title.resizeTextForBestFit = false;
            title.horizontalOverflow = HorizontalWrapMode.Wrap;
            const float titleLeft = Left + 10f;
            var titleWidth = Mathf.Clamp(Mathf.Ceil(title.preferredWidth) + 4f, 100f,
                BatchPanelLayout.MaxTitleWidth(width, titleLeft, gear != null || togglePin != null));
            Place(title.rectTransform, titleLeft, 19f, titleWidth, 28f);
            float gearLeft = titleLeft + titleWidth + 8f;

            if (button.TryGetComponent<UIButton>(out var wrap)) wrap.eventReceiver = null;
            ResetClick(button, close);
            button.gameObject.SetActive(true);

            if (gear != null)
            {
                var templates = UIRoot.instance?.optionWindow?.buildingWarnButtons;
                var sprite = templates is { Length: > 3 } ? templates[3]?.transform.Find("image")?.GetComponent<Image>()?.sprite : null;
                var caption = L("设置", "Settings");
                if (sprite != null)
                {
                    const float size = BatchPanelLayout.GearSize;
                    var icon = BaseButton(frame, null, gearLeft, BatchPanelLayout.HeaderIconCenterY - size / 2f, size, size, gear);
                    var image = icon.GetComponent<Image>();
                    image.sprite = sprite;
                    image.preserveAspect = true;
                    var transition = Transition(image, new Color(1f, 1f, 1f, 0.17f), Color.clear);
                    transition.mouseoverColor = new Color(1f, 1f, 1f, 0.67f);
                    transition.pressedColor = new Color(1f, 1f, 1f, 0.5f);
                    icon.transitions = new[] { transition };
                    icon.tips.tipTitle = caption;
                    icon.RefreshTransitionsImmediately();
                }
                else ButtonAt(frame, caption, gearLeft, BatchPanelLayout.HeaderIconCenterY - 12.5f, 78, 25, gear);
                gearLeft += sprite != null ? BatchPanelLayout.GearToPin : BatchPanelLayout.TextGearToPin;
            }
            if (togglePin != null)
            {
                const float hit = BatchPanelLayout.PinHitSize, size = BatchPanelLayout.PinArtSize;
                const float inset = (hit - size) / 2f;
                pin = BaseButton(frame, null, gearLeft, BatchPanelLayout.HeaderIconCenterY - hit / 2f, hit, hit, togglePin);
                // Keep an invisible raycast target. Only the vector icon changes color.
                pin.GetComponent<Image>().color = Color.clear;
                var art = Box((RectTransform)pin.transform, "thumbtack", inset, inset, size, size).gameObject.AddComponent<PushpinGraphic>();
                art.raycastTarget = false;
                pin.transitions = new[] { Transition(art, new Color(1, 1, 1, 0.53f), new Color(1f, 0.78f, 0.38f, 1f)) };
                pin.RefreshTransitionsImmediately();
                pin.tips.corner = 3;
                pin.tips.delay = 0.35f;
                pin.tips.tipTitle = L("置顶", "Pin window");
                pin.tips.tipText = L("置顶时快捷键不关主窗，右上角的叉仍可关闭。", "While pinned, shortcuts keep the main window open. The X still closes it.");
            }
            body = Box(root, "content", Left, Top, inner, 0);
        }

        internal void RefreshPin(bool pinned) => State(pin, true, pinned);

        internal void Open()
        {
            var expected = root.sizeDelta;
            _Open();
            // Real rects after OnEnable, not the precomputed model: guard against
            // the prefab restoring its original size before buttons become usable.
            if ((root.rect.size - expected).sqrMagnitude > 1f || (frame.rect.size - expected).sqrMagnitude > 1f)
                throw new InvalidOperationException($"Native window size changed on open; expected {expected}, {Size}.");
            transform.SetAsLastSibling();
        }

        private void BuildMain(Action<int> start, Action stop, Action dense, Action grid, bool isGas)
        {
            var toolbarListWidth = BatchPanelLayout.ListWidthFor(isGas);
            planet = Label(body, "", 16, Ink, 0, 0, inner, 24);
            planet.resizeTextForBestFit = true;
            planet.resizeTextMinSize = 12;
            planet.resizeTextMaxSize = 16;
            // A renamed planet can be much longer than the title row; do not let it spill onto the controls.
            planet.verticalOverflow = VerticalWrapMode.Truncate;
            planet.horizontalOverflow = HorizontalWrapMode.Wrap;
            detailToggle = ButtonAt(body, "", BatchPanelLayout.DetailsToggleX, 0,
                BatchPanelLayout.DetailsToggleWidth, BatchPanelLayout.DetailsToggleHeight, ToggleDetails);
            detailToggle.name = "deposit-details-toggle";
            detailToggleCaption = detailToggle.transform.Find("Text")?.GetComponent<Text>() ?? detailToggle.GetComponentInChildren<Text>(true);
            Place(detailToggleCaption.rectTransform, 3, 0, BatchPanelLayout.DetailsToggleWidth - 25f, BatchPanelLayout.DetailsToggleHeight);
            detailToggleCaption.fontSize = 13;
            detailToggleCaption.resizeTextForBestFit = true;
            detailToggleCaption.resizeTextMinSize = 10;
            detailToggleCaption.resizeTextMaxSize = 13;
            detailToggleCaption.verticalOverflow = VerticalWrapMode.Overflow;
            detailChevron = Box((RectTransform)detailToggle.transform, "chevron", BatchPanelLayout.DetailsToggleWidth - 21, 7, 10, 10)
                .gameObject.AddComponent<DetailChevron>();
            detailChevron.color = ProgressInk;
            detailChevron.raycastTarget = false;
            detailToggle.tips.delay = 0.35f;
            detailToggle.tips.corner = 3;
            var row = equipmentBar = Box(body, "equipment-toolbar", 0, BatchPanelLayout.EquipmentTop, inner, BatchPanelLayout.EquipmentHeight);
            Paint(row, ListInk, true);
            var names = new[] { L("大型采矿机", "Advanced Mining Machine"), L("原油萃取站", "Oil Extractor"), L("轨道采集器", "Orbital Collector") };
            var shortNames = new[] { L("矿机", "AM"), L("油站", "OE"), L("采集", "OC") };
            var equipment = new[] { LDB.items.Select(WorldOps.Large), LDB.items.Select(WorldOps.Oil), CollectorWork.Item };
            const float tileTop = (BatchPanelLayout.EquipmentHeight - IconSize) / 2;
            for (var i = 0; i < names.Length; ++i)
            {
                var index = i;
                var sprite = equipment[i]?.iconSprite;
                var x = BatchPanelLayout.EquipmentX(i);
                Image image = null;
                var tile = sprite != null
                    ? Icon(row, sprite, names[i], x, tileTop, () => SelectEquipment(index), out image)
                    : ButtonAt(row, shortNames[i], x, tileTop, IconSize, IconSize, () => SelectEquipment(index));
                tile.tips.tipTitle = names[i];
                equipmentTiles.Add((tile, image));
            }
            batchButton = ButtonAt(row, L("批量铺设", "Place batch"), BatchPanelLayout.BatchButtonLeft, tileTop,
                BatchPanelLayout.BatchButtonWidth, IconSize, () =>
                {
                    if (BatchPanelLayout.EquipmentAvailable(equipmentMask, selectedEquipment)) start(selectedEquipment);
                });
            batchCaption = batchButton.transform.Find("Text")?.GetComponent<Text>() ?? batchButton.transform.Find("text")?.GetComponent<Text>();
            denseIcon = Paint(Box(row, "dense-miner-icon", BatchPanelLayout.DenseIconLeft, tileTop, IconSize, IconSize), Color.white);
            denseIcon.sprite = LDB.items.Select(WorldOps.Small)?.iconSprite;
            denseIcon.preserveAspect = true;
            denseIcon.enabled = denseIcon.sprite != null;
            denseButton = ButtonAt(row, L("密铺当前采矿机", "Dense-place miners"), BatchPanelLayout.DenseButtonLeft, tileTop,
                BatchPanelLayout.DenseButtonWidth, IconSize, dense, pointerOnly: true);
            denseCaption = denseButton.transform.Find("Text")?.GetComponent<Text>() ?? denseButton.transform.Find("text")?.GetComponent<Text>();
            denseButton.tips.tipTitle = L("密铺当前采矿机", "Dense-place miners");
            denseButton.tips.tipText = L("在机甲最近的固体矿簇补铺小矿机，无需手持，不拆旧。运行中只能点击「取消密铺」取消。", "Fill gaps at the nearest solid deposit without holding or dismantling miners. To stop, click Cancel dense placement.");
            gridButton = ButtonAt(row, L("补齐电网", "Complete grid"), BatchPanelLayout.GridButtonLeft, tileTop,
                BatchPanelLayout.GridButtonWidth, IconSize, () => grid?.Invoke());
            gridButton.tips.tipTitle = L("补齐电网", "Complete grid");
            gridButton.tips.tipText = L("给全星旧矿簇与手动铺的矿机补电，并把当前星球所有现存独立电网并成一张。先只读预估、确认后施工。",
                "Cover old or hand-built miners across the planet and merge every existing grid on it. Runs a read-only estimate first and waits for confirmation.");
            autoSupplyButton = ButtonAt(row, L("自动前往待建造矿机：关", "Go to unfinished miners: off"),
                BatchPanelLayout.AutoSupplyX(toolbarListWidth), tileTop,
                BatchPanelLayout.AutoSupplyWidth, IconSize,
                () => AutoMinerPlugin.ToggleAutoSupply(), pointerOnly: true);
            autoSupplyCaption = autoSupplyButton.transform.Find("Text")?.GetComponent<Text>() ??
                autoSupplyButton.transform.Find("text")?.GetComponent<Text>();
            if (autoSupplyCaption != null)
            {
                // The caption is longer than the fixed button font fits, and the
                // English text is longer still: shrink to the rect instead of
                // clipping the tail.
                autoSupplyCaption.resizeTextForBestFit = true;
                autoSupplyCaption.resizeTextMinSize = 9;
                autoSupplyCaption.resizeTextMaxSize = 13;
                autoSupplyCaption.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
            autoSupplyButton.tips.tipTitle = L("自动前往待建造矿机", "Go to unfinished miners");
            autoSupplyButton.tips.tipText = L("开启后自动走向未建成的采矿虚影（白模与绿模），边走边把所需建筑物品从背包、储物箱、制造台产物、传送带和行星物流塔补进背包，让建设机原地完成建造。只补料不秒建；白模不计入已有矿机。",
                "Walks the mecha to unfinished mining prebuilds, white or green, topping the required item up from the mecha, storage, assembler products, belts and planet stations so construction drones can finish them. Never instant-builds; white ghosts do not count as placed miners.");
            filters = Box(body, "resource-toolbar", 0, BatchPanelLayout.ToolbarTop, inner, 30);
            all = ButtonAt(filters, "ALL", 0, 0, BatchPanelLayout.AllWidth, IconSize, () => Toggle?.Invoke(EVeinType.None));
            selection = Label(body, "", 13, Hint, 0, 0, BatchPanelLayout.FilterSelectionWidth, 19);
            coverage = Label(body, "", 13, ProgressInk, BatchPanelLayout.CoverageSummaryLeft, 0,
                BatchPanelLayout.CoverageSummaryWidth(toolbarListWidth), 19, TextAnchor.MiddleRight);
            coverage.resizeTextForBestFit = true;
            coverage.resizeTextMinSize = 10;
            coverage.resizeTextMaxSize = 13;
            coverage.verticalOverflow = VerticalWrapMode.Overflow;
            BuildDepositList();
            mode = Label(body, "", 13, Hint, 0, 0, BatchPanelLayout.FooterWidth, 20);
            mode.resizeTextForBestFit = true;
            mode.resizeTextMinSize = 10;
            mode.resizeTextMaxSize = 13;
            mode.verticalOverflow = VerticalWrapMode.Overflow;
            const float stopWidth = BatchPanelLayout.StopWidth;
            var statusWidth = BatchPanelLayout.FooterStatusWidth;
            status = Label(body, "", 13, Ink, 0, 0, statusWidth, BatchPanelLayout.StatusHeight, TextAnchor.UpperLeft);
            status.resizeTextForBestFit = true;
            status.resizeTextMinSize = 10;
            status.resizeTextMaxSize = 13;
            cancel = ButtonAt(body, L("停止批量", "Stop batch"), BatchPanelLayout.FooterStopX, 0, stopWidth, 24, stop);
            stopCaption = cancel.transform.Find("Text")?.GetComponent<Text>() ?? cancel.GetComponentInChildren<Text>(true);
            progressTrack = Box(body, "task-progress", 0, 0, statusWidth, BatchPanelLayout.ProgressHeight);
            Paint(progressTrack, new Color(0, 0, 0, 0.45f));
            progressFill = Box(progressTrack, "completed", 0, 0, 0, BatchPanelLayout.ProgressHeight);
            Paint(progressFill, ProgressInk);
        }

        private float MainWidth(bool isGas) => isGas ? BatchPanelLayout.GasWidth :
            detailsPreference?.Expanded == true ? expandedWidth : BatchPanelLayout.StandardWidth;

        internal void RefreshMainSize(bool isGas)
        {
            var parent = (RectTransform)root.parent;
            var sw = parent.rect.width;
            var sh = parent.rect.height;
            var pageChanged = showingGas != isGas;
            var canvasChanged = screenWidth != sw || screenHeight != sh;
            screenWidth = sw;
            screenHeight = sh;
            expandedWidth = BatchPanelLayout.WidthForScreen(sw, sh, ore.Count);
            var next = MainWidth(isGas);
            wide = !isGas && BatchPanelLayout.HasRightPane(next);
            if (width != next || pageChanged)
            {
                width = next;
                inner = width - 2f * Left;
                var filtersLayout = new BatchPanelLayout(width, ore.Count, screenHeight: sh);
                LayoutOreFilters(filtersLayout, !isGas);
                SetWidth(body, inner);
                SetWidth(equipmentBar, inner);
                if (pageChanged)
                {
                    var toolbarListWidth = BatchPanelLayout.ListWidthFor(isGas);
                    var supply = (RectTransform)autoSupplyButton.transform;
                    supply.anchoredPosition = new Vector2(BatchPanelLayout.AutoSupplyX(toolbarListWidth), supply.anchoredPosition.y);
                    SetWidth(coverage.rectTransform, BatchPanelLayout.CoverageSummaryWidth(toolbarListWidth));
                }
                layoutWidth = -1f;
            }
            needsPositionClamp |= canvasChanged;
            RefreshDetailsToggle(isGas);
        }

        private void ToggleDetails()
        {
            if (!active || showingGas || detailsPreference == null || !BatchPanelLayout.HasRightPane(expandedWidth)) return;
            detailsPreference.SetExpanded(!detailsPreference.Expanded);
            // The next Refresh moves only owned rectangles; no selection, scroll, or window teardown.
        }

        private void RefreshDetailsToggle(bool isGas)
        {
            var available = BatchPanelLayout.HasRightPane(expandedWidth);
            if (isGas && detailToggle.gameObject.activeSelf) detailToggle.CloseTip();
            SetVisible(detailToggle, !isGas);
            State(detailToggle, available);
            SetWidth(planet.rectTransform, isGas ? inner : BatchPanelLayout.DetailsToggleX - 12f);
            var caption = wide ? L("收起详情", "Hide details") : L("展开详情", "Show details");
            TextIs(detailToggleCaption, caption);
            detailChevron.SetDirection(wide);
            var help = available ? "" : L("界面空间不足。可降低界面缩放后再展开。", "Not enough UI space. Reduce the UI scale to show details.");
            if (detailToggle.tips.tipTitle != caption || detailToggle.tips.tipText != help)
            {
                detailToggle.tips.tipTitle = caption;
                detailToggle.tips.tipText = help;
                detailToggle.UpdateTip();
            }
        }

        private sealed class DetailChevron : MaskableGraphic
        {
            private bool left;
            internal void SetDirection(bool pointLeft)
            {
                if (left == pointLeft) return;
                left = pointLeft;
                SetVerticesDirty();
            }

            protected override void OnPopulateMesh(VertexHelper vertices)
            {
                vertices.Clear();
                var rect = rectTransform.rect;
                var tail = left ? rect.xMax : rect.xMin + 2f;
                var tip = left ? rect.xMin + 2f : rect.xMax;
                vertices.AddVert(new Vector3(tail, rect.yMin + 1f), color, Vector2.zero);
                vertices.AddVert(new Vector3(tail, rect.yMax - 1f), color, Vector2.zero);
                vertices.AddVert(new Vector3(tip, rect.center.y), color, Vector2.zero);
                if (left) vertices.AddTriangle(0, 2, 1);
                else vertices.AddTriangle(0, 1, 2);
            }
        }

        private static void SetWidth(RectTransform rect, float value)
        {
            if (rect.sizeDelta.x != value) rect.sizeDelta = new Vector2(value, rect.sizeDelta.y);
        }

        private void SelectEquipment(int index)
        {
            if (!BatchPanelLayout.EquipmentAvailable(equipmentMask, index)) return;
            selectedEquipment = index;
            if (onEquipment != null) onEquipment(index);
        }

        internal void PreferEquipment(EVeinType type) =>
            SelectEquipment(type == EVeinType.Oil ? 1 : type == EVeinType.None ? selectedEquipment : 0);

        internal void SetEquipmentHook(Action<int> hook) => onEquipment = hook;

        private Action<EVeinType> Toggle;

        internal void RebuildFilters(IReadOnlyList<EVeinType> types, Action<EVeinType> toggle)
        {
            Toggle = toggle;
            foreach (var tile in ore) { tile.Button.gameObject.SetActive(false); Object.Destroy(tile.Button.gameObject); }
            ore.Clear();
            var grid = new BatchPanelLayout(width, types.Count, screenHeight: screenHeight);
            foreach (var type in types)
            {
                var index = ore.Count;
                var proto = LDB.veins.Select((int)type);
                var item = proto != null ? LDB.items.Select(proto.MiningItem) : null;
                var name = PanelText.Mineral(type, PanelText.UsesChinese(Localization.CurrentLanguageLCID));
                var sprite = proto?.iconSprite ?? item?.iconSprite;
                var x = grid.IconX(index);
                var y = grid.IconY(index);
                Image image = null;
                var tile = sprite != null
                    ? Icon(filters, sprite, name, x, y, () => toggle(type), out image)
                    : ButtonAt(filters, name.Substring(0, Math.Min(2, name.Length)), x, y, IconSize, IconSize, () => toggle(type));
                tile.tips.tipTitle = name;
                ore.Add((type, tile, image));
            }
            LayoutOreFilters(grid, !showingGas);
            lastDeposits = null;
            layoutRows = 0; // A rebuilt filter grid may change the fixed area above the viewport.
        }

        private void LayoutOreFilters(BatchPanelLayout grid, bool visible)
        {
            for (var i = 0; i < ore.Count; ++i)
                ((RectTransform)ore[i].Button.transform).anchoredPosition = new Vector2(grid.IconX(i), -grid.IconY(i));
            SetVisible(filters, visible && grid.FilterHeight > 0);
            SetVisible(selection, visible && grid.FilterHeight > 0);
            SetVisible(coverage, visible && grid.FilterHeight > 0);
            filters.sizeDelta = new Vector2(grid.InnerWidth, grid.FilterHeight);
            Move(selection, BatchPanelLayout.ToolbarTop + grid.FilterHeight - 20);
            Move(coverage, BatchPanelLayout.ToolbarTop + grid.FilterHeight - 20);
        }

        internal void UpdateMain(string planetName, bool hasTarget, bool ready, PanelTask task, bool replace,
            bool solids, bool oil, bool isGas, bool collectors, HashSet<EVeinType> availableTypes, HashSet<EVeinType> selected, bool singleBusy, bool denseBusy)
        {
            var busy = task.Active;
            var progress = task.Status.At(Localization.CurrentLanguageLCID);
            equipmentMask = isGas ? (collectors ? 4 : 0) : (solids ? 1 : 0) | (oil ? 2 : 0);
            selectedEquipment = BatchPanelLayout.KeepOrChooseEquipment(selectedEquipment, equipmentMask);
            var online = NebulaPlacement.Active;
            for (var i = 0; i < equipmentTiles.Count; ++i)
            {
                var tile = equipmentTiles[i];
                var exists = BatchPanelLayout.EquipmentAvailable(equipmentMask, i);
                var on = i == selectedEquipment;
                State(tile.Button, exists && !busy, on);
                if (tile.Icon != null) InkIcon(tile.Icon, on ? 1f : exists ? 0.76f : 0.16f);
                if (online && i > 0)
                {
                    var title = i == 1 ? L("原油萃取站 * 联机未验证", "Oil Extractor * unverified in multiplayer")
                        : L("轨道采集器 * 联机未验证", "Orbital Collector * unverified in multiplayer");
                    if (tile.Button.tips.tipTitle != title)
                    {
                        tile.Button.tips.tipTitle = title;
                        tile.Button.UpdateTip();
                    }
                }
            }
            if (batchCaption != null) TextIs(batchCaption, selectedEquipment == 2
                ? L("铺满赤道", "Fill equator") : L("批量铺设", "Place batch"));
            TextIs(planet, planetName ?? "");
            State(autoSupplyButton, true, AutoMinerPlugin.AutoSupplyEnabled);
            if (autoSupplyCaption != null)
                TextIs(autoSupplyCaption, online
                    ? (AutoMinerPlugin.AutoSupplyEnabled
                        ? L("自动前往待建造矿机：开 *", "Go to unfinished miners: on *")
                        : L("自动前往待建造矿机：联机未启用 *", "Go to unfinished miners: off in multiplayer *"))
                    : (AutoMinerPlugin.AutoSupplyEnabled
                        ? L("自动前往待建造矿机：开", "Go to unfinished miners: on")
                        : L("自动前往待建造矿机：关", "Go to unfinished miners: off")));
            if (!isGas)
            {
                var pair = selectedEquipment == 0 && AutoMinerPlugin.ReuseLargeEnabled;
                var strategy = pair ? L("双机寻优 · 可能重排孤立单台，须确认", "Pair search · isolated single miners may be replaced after confirmation")
                    : replace ? L("重铺 · 须确认拆除符合条件的旧设备", "Replace · eligible equipment may be dismantled after confirmation")
                    : L("补铺 · 保留已有设备", "Fill gaps · keep existing equipment");
                var modeText = task.Grid || task.Queue ? task.Heading.At(Localization.CurrentLanguageLCID) : strategy;
                TextIs(mode, modeText + (online ? L(" · 联机 * 未验证", " · MP * unverified") : ""));
            }
            TextIs(status, !hasTarget ? L("等待本地星球加载。", "Waiting for the local planet to load.") : !ready
                ? L("退出全屏界面后可批量铺设。", "Close the fullscreen interface to use batch placement.")
                : !string.IsNullOrEmpty(progress) ? progress : equipmentMask == 0
                ? L("本星球没有可批量铺设的资源。", "No resources available for this planet.")
                : L("就绪", "Ready"));
            bool solidSelected = false, oilSelected = false;
            if (isGas) UpdateGasFilters();
            else
            {
                if (selectedCount != selected.Count || availableCount != availableTypes.Count)
                {
                    selectedCount = selected.Count;
                    availableCount = availableTypes.Count;
                    TextIs(selection, L($"矿物种类已选择　{selectedCount}/{availableCount}", $"Mineral types selected: {selectedCount}/{availableCount}"));
                }
                State(all, !busy && availableTypes.Count > 0, availableTypes.Count > 0 && selected.Count == availableTypes.Count);
                foreach (var tile in ore)
                {
                    var exists = availableTypes.Contains(tile.Type);
                    var on = exists && selected.Contains(tile.Type);
                    if (on && tile.Type == EVeinType.Oil) oilSelected = true;
                    else if (on) solidSelected = true;
                    State(tile.Button, exists && !busy, on);
                    if (tile.Icon != null) InkIcon(tile.Icon, on ? 1f : exists ? 0.42f : 0.16f);
                }
            }
            SetVisible(denseButton, !isGas);
            SetVisible(denseIcon, !isGas);
            var canDense = !isGas && (denseBusy || ready && !busy && !singleBusy && (solids || availableTypes.Count > (oil ? 1 : 0)));
            InkIcon(denseIcon, canDense ? 1f : 0.25f);
            State(denseButton, canDense, denseBusy);
            if (denseCaption != null) TextIs(denseCaption, denseBusy ? L("取消密铺", "Cancel dense placement") :
                online ? L("密铺当前采矿机 *", "Dense-place miners *") : L("密铺当前采矿机", "Dense-place miners"));
            if (denseBusy && ready) TextIs(status, L("正在搜索最近矿簇的密铺位置…", "Planning dense placement at the nearest deposit…"));
            SetVisible(gridButton, !isGas);
            State(gridButton, !isGas && ready && !busy && !singleBusy, false);
            State(batchButton, ready && !busy && !singleBusy && BatchPanelLayout.EquipmentAvailable(equipmentMask, selectedEquipment) &&
                BatchPanelLayout.EquipmentHasTargets(selectedEquipment, solidSelected, oilSelected));
            SetVisible(cancel, busy);
            SetWidth(status.rectTransform, busy ? footerStatusWidth : listWidth);
            if (busy && stopCaption != null) TextIs(stopCaption, task.Queue ? L("停止队列", "Stop queue") : task.Grid ? L("停止补电", "Stop grid") : L("停止批量", "Stop batch"));
            SetVisible(progressTrack, task.HasProgress);
            if (task.HasProgress)
            {
                var filled = new Vector2(progressTrack.sizeDelta.x * task.Fraction, BatchPanelLayout.ProgressHeight);
                if (progressFill.sizeDelta != filled) progressFill.sizeDelta = filled;
            }
        }

        private void BuildDepositList()
        {
            const float header = BatchPanelLayout.DepositHeaderHeight;
            const float tableWidth = BatchPanelLayout.TableWidth;
            depositSection = Box(body, "deposit-list", 0, 0, tableWidth, 0);
            Paint(depositSection, new Color(0f, 0f, 0f, 0.48f));
            depositRowWidth = tableWidth - BatchPanelLayout.DepositScrollbarSpace;
            depositHeader = Box(depositSection, "ore-header", 0, 0, tableWidth, header);
            Label(depositHeader, L("矿簇", "Deposit"), 13, Hint, 8, 0, 44, header);
            foldAll = NativeCompactButton(depositHeader, 60, 3, 80, BatchPanelLayout.DepositFoldHeight, L("全部折叠", "Collapse all"), () =>
            {
                depositList.ToggleAll();
                depositListDirty = true;
            }, out foldAllCaption);
            AddColumn(L("矿脉数量", "Nodes"), BatchPanelLayout.DepositTotalStart, BatchPanelLayout.DepositTotalSortX, DepositSort.Total);
            AddColumn(L("已覆盖矿脉数", "Covered veins"), BatchPanelLayout.DepositCoveredStart, BatchPanelLayout.DepositCoveredSortX, DepositSort.Covered);
            AddColumn(L("未覆盖", "Missing"), BatchPanelLayout.DepositMissingStart, BatchPanelLayout.DepositMissingSortX, DepositSort.Missing);
            AddColumn(L("等效开采矿脉数", "Effective mined veins"), BatchPanelLayout.DepositEquivalentStart, BatchPanelLayout.DepositEquivalentSortX, DepositSort.Equivalent);
            // Derived value (effective - covered), so it follows the effective sort instead of adding its own.
            SingleLineHeading(L("复用矿脉数", "Reused veins"), BatchPanelLayout.DepositReuseStart, BatchPanelLayout.DepositReuseWidth, TextAnchor.MiddleRight);
            SingleLineHeading(L("矿机数量", "Miners"), BatchPanelLayout.DepositMachinesStart, BatchPanelLayout.DepositMachinesWidth, TextAnchor.MiddleCenter);
            SingleLineHeading(L("理论产量 /min", "Theoretical /min"), BatchPanelLayout.DepositRateStart, BatchPanelLayout.DepositRateWidth, TextAnchor.MiddleRight);

            void SingleLineHeading(string title, float start, float textWidth, TextAnchor alignment)
            {
                const int size = (int)BatchPanelLayout.DepositHeaderFontSize;
                var slot = Box(depositHeader, "deposit-header-label", start, 0, textWidth, header);
                var heading = Label(slot, title, size, Hint, 0, 0, textWidth, header, alignment);
                heading.horizontalOverflow = HorizontalWrapMode.Overflow;
                heading.verticalOverflow = VerticalWrapMode.Overflow;
                while (heading.fontSize > 8 && heading.preferredWidth > textWidth) --heading.fontSize;
                if (heading.preferredWidth > textWidth)
                    slot.gameObject.AddComponent<RectMask2D>(); // Bound unusually wide replacement fonts without wrapping.
            }

            void AddColumn(string title, float start, float sortX, DepositSort key)
            {
                SingleLineHeading(title, start, sortX - start - BatchPanelLayout.DepositHeaderGap, TextAnchor.MiddleRight);
                var button = NativeCompactButton(depositHeader, sortX, 4, BatchPanelLayout.DepositSortWidth, 18, "↕", () =>
                {
                    depositList.ToggleSort(key);
                    depositListDirty = true;
                }, out var caption);
                button.tips.tipTitle = title;
                button.tips.tipText = L("只在同矿种内排序；再次点击切换升序和降序。", "Sort within each mineral type. Click again to reverse the order.");
                depositSorts[(int)key - 1] = (button, caption);
            }

            var scrollRoot = Box(depositSection, "scroll", 0, header, tableWidth, 0);
            depositScroll = scrollRoot.gameObject.AddComponent<ScrollRect>();
            depositScroll.horizontal = false;
            depositScroll.vertical = true;
            depositScroll.movementType = ScrollRect.MovementType.Clamped;
            depositScroll.inertia = false;
            depositScroll.scrollSensitivity = BatchPanelLayout.DepositRowPitch;
            depositViewport = Box(scrollRoot, "viewport", 0, 0, depositRowWidth, 0);
            Paint(depositViewport, Color.clear, true);
            depositViewport.gameObject.AddComponent<RectMask2D>();
            depositContent = Box(depositViewport, "content", 0, 0, depositRowWidth, 0);
            depositScroll.viewport = depositViewport;
            depositScroll.content = depositContent;
            depositRowsRoot = Box(depositContent, "ore-rows", 0, 0, depositRowWidth, 0);
            BuildGasList();

            depositTrack = Box(scrollRoot, "scrollbar", tableWidth - 11, 0, 9, 0);
            Paint(depositTrack, new Color(0, 0, 0, 0.55f), true);
            var sliding = Box(depositTrack, "sliding", 0, 0, 0, 0);
            sliding.anchorMin = Vector2.zero;
            sliding.anchorMax = Vector2.one;
            sliding.offsetMin = Vector2.zero;
            sliding.offsetMax = Vector2.zero;
            var handle = Box(sliding, "handle", 0, 0, 0, 0);
            handle.sizeDelta = Vector2.zero;
            var handleImage = Paint(handle, new Color(1, 1, 1, 0.72f), true);
            depositBar = depositTrack.gameObject.AddComponent<Scrollbar>();
            depositBar.direction = Scrollbar.Direction.BottomToTop;
            depositBar.handleRect = handle;
            depositBar.targetGraphic = handleImage;
            depositBar.navigation = new Navigation { mode = Navigation.Mode.None };
            depositScroll.verticalScrollbar = depositBar;
            depositEmpty = Label(depositViewport, "", 13, Hint, 8, 0, depositRowWidth - 16, BatchPanelLayout.DepositRowPitch);
        }

        internal void UpdateDeposits(PlanetData local, DepositRow[] rows, HashSet<EVeinType> types, int maxRows,
            Action<PlanetData, DepositRow> navigate, Func<PlanetData, EVeinType, int, bool> isNavigating)
        {
            rowNavigate = navigate;
            rowActive = isNavigating;
            var differentPlanet = listPlanet != local;
            var resetScroll = differentPlanet || !listSelection.SetEquals(types);
            var grid = new BatchPanelLayout(width, ore.Count, maxRows, screenHeight);
            var rowsChanged = layoutRows != grid.DepositViewportRows;
            if (NeedsDepositLayout(grid)) ApplyDepositLayout(grid);
            if (resetScroll || depositListDirty || !ReferenceEquals(rows, lastDeposits) || rowsChanged)
            {
                if (differentPlanet) depositList.ResetGroups();
                listPlanet = local;
                lastDeposits = rows;
                depositListDirty = false;
                listSelection.Clear();
                if (local != null) listSelection.UnionWith(types);
                depositList.Rebuild(rows, listSelection);
                EnsureDepositSelection(rows);
                var count = depositList.Entries.Count;
                TextIs(coverage, count == 0 ? "" : L(
                    $"已建覆盖 {depositList.Covered}/{depositList.Nodes}　·　未覆盖 {depositList.Nodes - depositList.Covered} 点，涉及 {depositList.IncompleteGroups} 簇",
                    $"Built coverage {depositList.Covered}/{depositList.Nodes} · Missing {depositList.Nodes - depositList.Covered} veins in {depositList.IncompleteGroups} deposits"));
                State(foldAll, count > 0);
                TextIs(foldAllCaption, depositList.AllCollapsed ? L("全部展开", "Expand all") : L("全部折叠", "Collapse all"));
                for (var i = 0; i < depositSorts.Length; ++i)
                {
                    var selectedSort = (int)depositList.Sort == i + 1;
                    State(depositSorts[i].button, count > 0, selectedSort);
                    TextIs(depositSorts[i].caption, selectedSort ? depositList.Descending ? "▼" : "▲" : "↕");
                }
                depositTrack.gameObject.SetActive(count > layoutRows);
                depositContent.sizeDelta = new Vector2(depositRowWidth, grid.DepositContentHeight(count));
                var oldY = resetScroll ? 0 : depositContent.anchoredPosition.y;
                depositScroll.StopMovement();
                depositContent.anchoredPosition = new Vector2(0, Mathf.Clamp(oldY, 0, depositContent.sizeDelta.y - grid.DepositViewportHeight));
                while (depositTiles.Count < Math.Min(count, layoutRows + 1)) depositTiles.Add(CreateDepositTile());
                firstRow = -1;
                depositEmpty.gameObject.SetActive(count == 0);
                TextIs(depositEmpty, local == null ? L("等待读取本地矿簇", "Waiting for local deposits") : types.Count == 0 && rows.Length > 0
                    ? L("在上方选择矿物种类", "Choose mineral types above") : L("没有匹配的矿簇", "No matching deposits"));
            }
            var fullRate = AutoMinerPlugin.FullRateEnabled;
            if (lastFullRate != fullRate) { lastFullRate = fullRate; firstRow = -1; mapSignature = 0; }
            BindDepositTiles();
            UpdateDepositMap();
        }

        private bool NeedsDepositLayout(BatchPanelLayout grid) =>
            needsPositionClamp || layoutWidth != width || layoutRows != grid.DepositViewportRows || layoutTop != grid.DepositTop;

        private void ApplyDepositLayout(BatchPanelLayout grid)
        {
            needsPositionClamp = false;
            layoutWidth = width;
            layoutRows = grid.DepositViewportRows;
            layoutTop = grid.DepositTop;
            listWidth = grid.ListWidth;
            footerStatusWidth = grid.StatusWidth;
            depositRowWidth = listWidth - BatchPanelLayout.DepositScrollbarSpace;
            Move(depositSection, grid.DepositTop);
            depositSection.sizeDelta = new Vector2(listWidth, grid.WorkAreaHeight);
            ((RectTransform)depositScroll.transform).sizeDelta = new Vector2(listWidth, grid.DepositViewportHeight);
            depositViewport.sizeDelta = new Vector2(depositRowWidth, grid.DepositViewportHeight);
            SetWidth(depositContent, depositRowWidth);
            SetWidth(depositEmpty.rectTransform, depositRowWidth - 16f);
            Place(depositTrack, listWidth - 11f, 0, 9, grid.DepositViewportHeight);
            ApplyDepositMapLayout(grid);
            Place(mode.rectTransform, 0, grid.SummaryTop, listWidth, 20);
            Place(status.rectTransform, 0, grid.SummaryTop + BatchPanelLayout.StatusTop,
                cancel.gameObject.activeSelf ? footerStatusWidth : listWidth, BatchPanelLayout.StatusHeight);
            Place((RectTransform)cancel.transform, grid.StopX, grid.SummaryTop + BatchPanelLayout.StatusTop, BatchPanelLayout.StopWidth, 24);
            var fraction = progressTrack.sizeDelta.x > 0f ? progressFill.sizeDelta.x / progressTrack.sizeDelta.x : 0f;
            Place(progressTrack, 0, grid.SummaryTop + BatchPanelLayout.ProgressTop, footerStatusWidth, BatchPanelLayout.ProgressHeight);
            SetWidth(progressFill, footerStatusWidth * fraction);
            ResizeMain(grid.WindowHeight);
        }

        private void ResizeMain(float height)
        {
            var old = root.sizeDelta;
            var next = new Vector2(width, height);
            var anchored = root.anchoredPosition;
            // Keep the upper-left edge through a fold, unless keeping it would clip the result.
            var x = anchored.x + (width - old.x) * root.pivot.x;
            var y = active ? anchored.y - (height - old.y) * (1f - root.pivot.y) : anchored.y;
            var spareX = Mathf.Max(0f, (screenWidth - width) * 0.5f - (wide ? 8f : 0f));
            var spareY = Mathf.Max(0f, (screenHeight - height) * 0.5f);
            var bounded = new Vector2(Mathf.Clamp(x, -spareX, spareX), Mathf.Clamp(y, -spareY, spareY));
            if (root.anchoredPosition != bounded) root.anchoredPosition = bounded;
            if (old != next) root.sizeDelta = next;
        }

        private DepositTile CreateDepositTile()
        {
            var tile = new DepositTile();
            const float h = BatchPanelLayout.DepositRowPitch;
            tile.Root = Box(depositRowsRoot, "deposit-row", 0, 0, depositRowWidth, h);
            tile.Background = Paint(tile.Root, new Color(1, 1, 1, 0.025f));
            tile.SelectedEdge = Box(tile.Root, "selected-edge", 0, 0, 3, h);
            Paint(tile.SelectedEdge, ProgressInk);
            tile.SelectedEdge.gameObject.SetActive(false);
            const float edge = BatchPanelLayout.DepositSummaryEdge;
            tile.SummaryEdges = Box(tile.Root, "summary-edges", 0, 0, depositRowWidth, h);
            Paint(Box(tile.SummaryEdges, "top-edge", 0, 0, depositRowWidth, edge), SummaryEdgeInk);
            Paint(Box(tile.SummaryEdges, "bottom-edge", 0, h - edge, depositRowWidth, edge), SummaryEdgeInk);
            tile.SummaryEdges.gameObject.SetActive(false);
            tile.SummaryHit = tile.Root.gameObject.AddComponent<SummaryRowButton>();
            tile.SummaryHit.targetGraphic = tile.Background;
            tile.SummaryHit.transition = Selectable.Transition.None;
            tile.SummaryHit.navigation = new Navigation { mode = Navigation.Mode.None };
            tile.SummaryHit.enabled = false;
            ResetClick(tile.SummaryHit, ToggleSummary);
            tile.Ordinal = Label(tile.Root, "", 11, Hint, BatchPanelLayout.DepositOrdinalStart, 0,
                BatchPanelLayout.DepositOrdinalEnd - BatchPanelLayout.DepositOrdinalStart, h, TextAnchor.MiddleRight);
            tile.Icon = Paint(Box(tile.Root, "resource", BatchPanelLayout.DepositLabelInset, 3, 18, 18), Color.white);
            tile.Icon.preserveAspect = true;
            const float summaryNameWidth = BatchPanelLayout.DepositNameEnd - BatchPanelLayout.DepositTextInset;
            tile.NameSlot = Box(tile.Root, "deposit-name", BatchPanelLayout.DepositTextInset, 0, summaryNameWidth, h);
            tile.NameSlot.gameObject.AddComponent<RectMask2D>();
            tile.Name = Label(tile.NameSlot, "", (int)BatchPanelLayout.DepositNameFontSize, Ink, 0, 0, summaryNameWidth, h);
            tile.Name.horizontalOverflow = HorizontalWrapMode.Overflow;
            tile.Name.verticalOverflow = VerticalWrapMode.Overflow;
            tile.Total = NumericLabel(BatchPanelLayout.DepositTotalEnd);
            tile.Covered = NumericLabel(BatchPanelLayout.DepositCoveredEnd);
            tile.Missing = NumericLabel(BatchPanelLayout.DepositMissingEnd);
            tile.Bindings = NumericLabel(BatchPanelLayout.DepositEquivalentEnd);
            tile.Reuse = NumericLabel(BatchPanelLayout.DepositReuseStart + BatchPanelLayout.DepositReuseWidth);
            var rateSlot = Box(tile.Root, "mining-rate", BatchPanelLayout.DepositRateStart, 0, BatchPanelLayout.DepositRateWidth, h);
            rateSlot.gameObject.AddComponent<RectMask2D>();
            tile.Rate = Label(rateSlot, "", 13, Ink, 0, 0, BatchPanelLayout.DepositRateWidth, h, TextAnchor.MiddleRight);
            tile.Rate.horizontalOverflow = HorizontalWrapMode.Overflow;
            tile.Rate.verticalOverflow = VerticalWrapMode.Overflow;
            const float machines = BatchPanelLayout.DepositMachinesStart;
            const float rightMachine = machines + BatchPanelLayout.DepositMachinesWidth - BatchPanelLayout.DepositMachineSlot;
            tile.Small = BuildBadge(tile.Root, rightMachine, WorldOps.Small);
            tile.Large = BuildBadge(tile.Root, rightMachine, WorldOps.Large);
            tile.Oil = BuildBadge(tile.Root, rightMachine, WorldOps.Oil);
            tile.Fold = NativeCompactButton(tile.Root, BatchPanelLayout.DepositFoldX, 2,
                BatchPanelLayout.DepositFoldWidth, BatchPanelLayout.DepositFoldHeight, "▼", ToggleSummary, out tile.FoldCaption);
            var locateX = depositRowWidth - BatchPanelLayout.DepositLocateRight - BatchPanelLayout.DepositLocateWidth;
            tile.Navigate = DepositNavigateButton(tile.Root, locateX, 1, () =>
            {
                if (active && tile.Bound && !tile.Item.IsSummary && listPlanet != null) rowNavigate?.Invoke(listPlanet, tile.Item.Row);
            });
            return tile;

            void ToggleSummary()
            {
                if (!active || !tile.Bound) return;
                if (tile.Item.IsSummary)
                {
                    depositList.ToggleGroup(tile.Item.Type);
                    depositListDirty = true;
                    return;
                }
                SelectDeposit(tile.Item.Row);
            }

            Text NumericLabel(float right) => Label(tile.Root, "", 14, Ink, right - BatchPanelLayout.DepositNumberWidth, 0,
                BatchPanelLayout.DepositNumberWidth, h, TextAnchor.MiddleRight);
        }

        private MachineBadge BuildBadge(RectTransform parent, float x, int proto)
        {
            const float size = BatchPanelLayout.DepositMachineIcon;
            var root = Box(parent, "miner-count", x, 0, BatchPanelLayout.DepositMachineSlot, BatchPanelLayout.DepositRowPitch);
            var icon = Paint(Box(root, "miner-icon", 0, 2, size, size), Color.white);
            icon.sprite = LDB.items.Select(proto)?.iconSprite;
            icon.preserveAspect = true;
            icon.enabled = icon.sprite != null;
            var number = Label(root, "", 10, Color.white, 0, 11, BatchPanelLayout.DepositMachineBadgeRight, 12, TextAnchor.MiddleRight);
            number.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.9f);
            return new MachineBadge { Root = root, Count = number };
        }

        private static void BindMining(DepositTile tile, DepositMining mining)
        {
            const float machines = BatchPanelLayout.DepositMachinesStart;
            const float rightMachine = machines + BatchPanelLayout.DepositMachinesWidth - BatchPanelLayout.DepositMachineSlot;
            tile.Small.Root.anchoredPosition = new Vector2(mining.Large > 0 ? machines : rightMachine, 0);
            Bind(tile.Small, mining.Small);
            Bind(tile.Large, mining.Large);
            Bind(tile.Oil, mining.Oil);
            Fit(tile.Rate, PanelText.Rate(mining.PerMinute, AutoMinerPlugin.FullRateEnabled));

            static void Bind(MachineBadge badge, int count)
            {
                badge.Root.gameObject.SetActive(count > 0);
                TextIs(badge.Count, count > 1 ? count.ToString() : "");
                badge.Count.fontSize = count >= 10000 ? 8 : count >= 1000 ? 9 : 10;
            }
        }

        private UIButton NativeCompactButton(RectTransform parent, float x, float y, float w, float h, string caption, Action action, out Text label)
        {
            var template = game.assemblerWindow?.copyButton;
            if (template == null)
            {
                var fallback = ButtonAt(parent, caption, x, y, w, h, action);
                label = fallback.GetComponentInChildren<Text>(true);
                return fallback;
            }
            var button = CloneStyledButton(parent, template, x, y, w, h, action);
            label = button.transform.Find("Text")?.GetComponent<Text>() ?? Label((RectTransform)button.transform, "", 13, Ink, 0, 0, w, h, TextAnchor.MiddleCenter);
            label.font = font;
            label.fontSize = w <= BatchPanelLayout.DepositSortWidth ? 11 : 13;
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            Place(label.rectTransform, 1, 0, w - 2, h);
            TextIs(label, caption);
            return button;
        }

        private UIButton DepositNavigateButton(RectTransform parent, float x, float y, Action action)
        {
            var template = game.researchQueue?.pauseButton;
            var sprite = game.starmap?.cursorFunctionButton3?.transform.Find("icon")?.GetComponent<Image>()?.sprite;
            const float size = BatchPanelLayout.DepositLocateWidth;
            if (template == null || sprite == null) return ButtonAt(parent, "↗", x, y, size, size, action);
            // Same prefab, original icon rectangle, native transitions, and scale as PF.
            // Shrinking the RectTransform itself changes the prefab's child offsets and hit area.
            var original = ((RectTransform)template.transform).rect.size;
            if (original.x <= 0 || original.y <= 0) original = Vector2.one * BatchPanelLayout.DepositLocateTemplateSize;
            const float scale = size / BatchPanelLayout.DepositLocateTemplateSize;
            var holder = Box(parent, "deposit-locate-holder", x, y, original.x, original.y);
            holder.localScale = Vector3.one * scale;
            var button = CloneStyledButton(holder, template, 0, 0, original.x, original.y, action);
            button.name = "deposit-locate";
            var icon = button.transform.Find("icon")?.GetComponent<Image>();
            if (icon != null) icon.sprite = sprite;
            button.tips.delay = 0.7f;
            button.tips.corner = 3;
            button.tips.offset = new Vector2(18f, -20f);
            return button;
        }

        private static UIButton CloneStyledButton(RectTransform parent, UIButton template, float x, float y, float w, float h, Action action)
        {
            // Set up against an inactive parent before the original prefab can receive input.
            var staging = Box(parent, "native-control-staging", 0, 0, 0, 0);
            staging.gameObject.SetActive(false);
            var button = Object.Instantiate(template, staging, false);
            var rect = (RectTransform)button.transform;
            button.gameObject.SetActive(false);
            rect.SetParent(parent, false);
            Object.Destroy(staging.gameObject);
            Place(rect, x, y, w, h);
            foreach (var localizer in button.GetComponentsInChildren<Localizer>(true)) Object.DestroyImmediate(localizer);
            button.eventReceiver = null;
            button.tips.tipTitle = button.tips.tipText = "";
            button.highlighted = false;
            if (button.button != null)
            {
                button.button.onClick = new Button.ButtonClickedEvent();
                button.button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.button.interactable = true;
            }
            button.onClick += _ => { if (Application.isFocused && UIMessageBox.activeCount == 0) action(); };
            button.gameObject.SetActive(true);
            return button;
        }

        private static void BindDepositName(DepositTile tile, DepositListView.Entry item, string fullName, float availableWidth)
        {
            // Keep the group count and avoid clipped tails on the two longest English mineral names.
            // The filter icon and the group's fold tip still carry the full mineral name.
            var compactName = L(fullName, item.Type switch
            {
                EVeinType.Bamboo => "Stalagmite Crystal",
                EVeinType.Grat => "Grating Crystal",
                _ => fullName,
            });
            TextIs(tile.Name, !item.IsSummary ? compactName : L($"{fullName}（{item.GroupCount} 簇）", $"{compactName} ({item.GroupCount})"));
            tile.Name.fontSize = (int)BatchPanelLayout.DepositNameFontSize;
            while (tile.Name.fontSize > 8 && tile.Name.preferredWidth > availableWidth) --tile.Name.fontSize;
        }

        private void BindDepositTiles()
        {
            var entries = depositList.Entries;
            var offset = BatchPanelLayout.FirstDepositRow(depositContent.anchoredPosition.y, entries.Count, layoutRows);
            var rebind = firstRow != offset || selectionDirty;
            firstRow = offset;
            for (var i = 0; i < depositTiles.Count; ++i)
            {
                var tile = depositTiles[i];
                var index = offset + i;
                var show = i <= layoutRows && index < entries.Count;
                if (tile.Root.gameObject.activeSelf != show) tile.Root.gameObject.SetActive(show);
                tile.Bound = show;
                if (!show) continue;
                if (rebind)
                {
                    var item = tile.Item = entries[index];
                    Move(tile.Root, index * BatchPanelLayout.DepositRowPitch);
                    var vein = LDB.veins.Select((int)item.Type);
                    tile.Icon.sprite = vein?.iconSprite ?? LDB.items.Select(vein?.MiningItem ?? 0)?.iconSprite;
                    tile.Icon.enabled = tile.Icon.sprite != null;
                    var indent = item.IsSummary ? 0 : BatchPanelLayout.DepositDetailIndent;
                    var iconRect = tile.Icon.rectTransform;
                    iconRect.anchoredPosition = new Vector2(BatchPanelLayout.DepositLabelInset + indent, iconRect.anchoredPosition.y);
                    var nameLeft = BatchPanelLayout.DepositTextInset + indent;
                    var nameWidth = BatchPanelLayout.DepositNameEnd - nameLeft;
                    tile.NameSlot.anchoredPosition = new Vector2(nameLeft, 0);
                    tile.NameSlot.sizeDelta = tile.Name.rectTransform.sizeDelta = new Vector2(nameWidth, BatchPanelLayout.DepositRowPitch);
                    var name = PanelText.Mineral(item.Type, PanelText.UsesChinese(Localization.CurrentLanguageLCID));
                    BindDepositName(tile, item, name, nameWidth);
                    tile.SummaryHit.Type = item.Type;
                    tile.SummaryHit.enabled = true;
                    tile.Background.raycastTarget = true;
                    var selected = !item.IsSummary && hasSelectedDeposit &&
                        item.Row.Type == selectedDeposit.Type && item.Row.Group == selectedDeposit.Group;
                    tile.Background.color = item.IsSummary ? new Color(1f, 1f, 1f, 0.09f) :
                        selected ? new Color(0.18f, 0.32f, 0.41f, 0.96f) : new Color(0f, 0f, 0f, 0.2f);
                    tile.SelectedEdge.gameObject.SetActive(selected);
                    tile.SummaryEdges.gameObject.SetActive(item.IsSummary);
                    tile.Fold.gameObject.SetActive(item.IsSummary);
                    if (item.IsSummary)
                    {
                        TextIs(tile.FoldCaption, item.Collapsed ? "▶" : "▼");
                        tile.Fold.tips.tipTitle = item.Collapsed ? L("展开矿簇", "Expand deposits") : L("收起矿簇", "Collapse deposits");
                        tile.Fold.tips.tipText = L($"{name}（{item.GroupCount} 簇）", $"{name} ({item.GroupCount} deposits)");
                    }
                    tile.Navigate.gameObject.SetActive(!item.IsSummary);
                    TextIs(tile.Ordinal, item.IsSummary ? "" : "#" + item.Ordinal.ToString("D2"));
                    tile.Total.color = tile.Covered.color = item.FullyCovered ? FullCoverageInk : Ink;
                    tile.Missing.color = item.Missing > 0 ? OverlapInk : Hint;
                    tile.Bindings.color = item.HasOverlappingCoverage ? OverlapInk : Ink;
                    var reused = item.Bindings - item.Covered;
                    tile.Reuse.color = reused > 0 ? ReuseInk : Ink;
                    TextIs(tile.Total, item.Total.ToString());
                    TextIs(tile.Covered, item.Covered.ToString());
                    TextIs(tile.Missing, item.Missing.ToString());
                    TextIs(tile.Bindings, item.Bindings.ToString());
                    TextIs(tile.Reuse, reused.ToString());
                    BindMining(tile, item.Mining);
                }
                if (tile.Item.IsSummary) continue;
                var current = tile.Item.Row;
                var activeRoute = rowActive?.Invoke(listPlanet, current.Type, current.Group) == true;
                var canNavigate = CursorSite.HasPoint(current.Position);
                State(tile.Navigate, canNavigate, activeRoute);
                var tip = activeRoute ? L("取消矿簇导航", "Stop navigation") : L("定位矿簇", "Locate Deposit");
                if (tile.Navigate.tips.tipTitle != tip)
                {
                    tile.Navigate.tips.tipTitle = tip;
                    tile.Navigate.tips.tipText = activeRoute ? L("取消定位和自动前往。", "Stop navigation to the deposit.") :
                        L("定位矿簇并自动前往。", "Locate and travel to the deposit.");
                    tile.Navigate.UpdateTip();
                }
            }
            selectionDirty = false;
        }

        private void BuildSettings()
        {
            const float column = BatchPanelLayout.SettingsColumnWidth, gap = BatchPanelLayout.SettingsColumnGap;
            const float end = BatchPanelLayout.SettingsHeight - Top - BatchPanelLayout.SettingsBottomPadding;
            var options = Box(body, "placement-settings", column + gap, 0, column, end);
            var keys = Box(body, "shortcut-settings", 0, 0, column, end);
            Paint(Box(body, "column-divider", column + gap / 2f, 3, 1, end - 3), new Color(1, 1, 1, 0.13f));
            Label(keys, L("快捷键", "Shortcuts"), 17, Ink, 0, 0, column, 24);
            Label(options, L("铺设设置", "Placement settings"), 17, Ink, 0, 0, column, 24);
            var focus = Box(keys, "shortcut-focus", 0, 0, 0, 0).gameObject.AddComponent<InputField>();
            // The game uses EventSystem's selected InputField to gate its shortcuts.
            // This inert focus marker collects no text and never changes game settings.
            focus.enabled = false;
            recorder = new ShortcutRecorder(focus.gameObject, AutoMinerPlugin.PanelKeyEntry,
                AutoMinerPlugin.PlaceKeyEntry, AutoMinerPlugin.RotateKeyEntry);

            const float first = BatchPanelLayout.ShortcutTop, pitch = BatchPanelLayout.ShortcutRowPitch;
            AddKey(L("打开或关闭面板", "Toggle panel"), AutoMinerPlugin.PanelKeyEntry, ShortcutInput.PanelDefault, first);
            AddKey(L("自动铺设", "Automatic placement"), AutoMinerPlugin.PlaceKeyEntry, ShortcutInput.PlaceDefault, first + pitch);
            AddKey(L("旋转萃取站", "Rotate extractor"), AutoMinerPlugin.RotateKeyEntry, ShortcutInput.RotateDefault, first + 2 * pitch);
            var instructions = Label(keys, "", 13, Hint, 0, BatchPanelLayout.ShortcutHintTop, column,
                BatchPanelLayout.ShortcutHintHeight, TextAnchor.UpperLeft);
            configSync.Add(_ => TextIs(instructions, recorder.Message ?? L("点击录入框后按键盘键、鼠标中键或侧键；Esc 取消。", "Click to bind a key, middle mouse, or side button; Esc cancels.")));
            var nebulaLegend = Label(keys, "", 12, OverlapInk, 0,
                BatchPanelLayout.ShortcutHintTop + BatchPanelLayout.ShortcutHintHeight + 22, column, 84, TextAnchor.UpperLeft);
            configSync.Add(_ => TextIs(nebulaLegend, NebulaPlacement.Active
                ? L("联机模式\n带 * 的项兼容性未验证，默认不生效。\n点击/启用时会弹出确认，确认后仅本次联机生效。",
                    "Multiplayer mode\nThe * items are unverified and off by default.\nEnabling asks for confirmation and applies to this session only.")
                : ""));

            AddCheck(L("自动铺地基", "Automatic foundation"), AutoMinerPlugin.FoundationEnabledEntry,
                BatchPanelLayout.PlacementCheckTop,
                L("自动地基沿用原版地形改造工具当前的样式和颜色，不再读取旧的地基样式配置。",
                  "Automatic foundation follows the terrain tool's current style and color; the old foundation brush setting is no longer read."));
            AddCheck(L("允许恢复掩埋矿物", "Restore buried veins"), AutoMinerPlugin.RestoreBuriedEntry,
                BatchPanelLayout.PlacementCheckTop + BatchPanelLayout.PlacementCheckPitch,
                L("单点铺矿时恢复所选矿簇中符合条件的掩埋矿脉。跳过被建筑或黑雾基地占用的位置，不会主动掩埋矿脉。",
                  "Restores eligible buried veins in the deposit selected for single-site placement. Skips buildings and Dark Fog bases and never buries veins."),
                NebulaCompat.RestoreBuried, "恢复掩埋矿物", "Restore buried veins");
            AddCheck(L("允许全球范围单点铺设", "Allow planet-wide single placement"), AutoMinerPlugin.AllowOutsideRangeEntry,
                BatchPanelLayout.PlacementCheckTop + 2 * BatchPanelLayout.PlacementCheckPitch, null,
                NebulaCompat.AllowOutside, "允许全球范围单点铺设", "Allow planet-wide single placement");
            AddCheck(L("启用更密小矿机覆盖", "Denser small-miner coverage"), AutoMinerPlugin.DenseSmallEntry,
                BatchPanelLayout.PlacementCheckTop + 3 * BatchPanelLayout.PlacementCheckPitch,
                L("启用后将更加密铺小矿机以获取更高总产量，但计算耗时会增加。",
                  "Enables denser small-miner packing for a higher total yield; search time increases."));
            AddSlider(L("小矿机最低覆盖数", "Minimum coverage per small miner"), AutoMinerPlugin.SmallMinimumEntry,
                PlacementRules.MinSmallMinimum, PlacementRules.MaxSmallMinimum, BatchPanelLayout.SmallMinimumTop);
            AddCheck(L("大矿机自动调整至300%", "Boost new advanced miners to 300%"), AutoMinerPlugin.MinerSpeedEntry,
                BatchPanelLayout.MinerSpeedTop, null,
                NebulaCompat.MinerSpeed, "大矿机自动调整至300%", "Boost new advanced miners to 300%");
            AddCheck(L("启用大矿机矿点复用", "Enable advanced-miner vein reuse"), AutoMinerPlugin.ReuseLargeEntry,
                BatchPanelLayout.ReuseTop,
                L("启用后将优先考虑每个矿簇铺设两台大矿机，并尽可能实现更多矿脉复用。只铺通过原版检查的双机；搜索可取消，勾选本身不拆除。",
                  "Prefers two advanced miners per cluster and maximizes shared veins. Only pairs that pass vanilla checks are placed; the search can be canceled and toggling never dismantles."),
                NebulaCompat.ReuseLarge, "大矿机矿点复用", "Advanced-miner vein reuse");
            AddCheck(L("允许单点铺设拆除已有矿机", "Allow single placement to remove existing miners"), AutoMinerPlugin.ReplaceExistingEntry,
                BatchPanelLayout.SingleReplaceTop, null,
                NebulaCompat.ReplaceExisting, "单点拆旧替换", "Single placement replacement");
            AddCheck(L("允许批量铺设拆除已有矿机", "Allow batch placement to remove existing miners"), AutoMinerPlugin.PlanetReplaceEntry,
                BatchPanelLayout.BatchReplaceTop, null,
                NebulaCompat.PlanetReplace, "批量拆旧替换", "Batch placement replacement");
            AddCheck(L("理论产量显示格式切换", "Switch the theoretical rate format"), AutoMinerPlugin.FullRateEntry,
                BatchPanelLayout.RateFormatTop,
                L("关闭时用 K/M/G 缩写并保留两位小数；打开后显示完整数字。矿簇列表和采集器列表同时生效。",
                  "When off, shows K/M/G with two decimals; when on, shows the complete number. Applies to both the deposit and collector lists."));
            AddSlider(L("列表行数", "List rows"), AutoMinerPlugin.MaxDepositRowsEntry,
                BatchPanelLayout.MinDepositRows, BatchPanelLayout.MaxDepositRows, BatchPanelLayout.DepositRowsSliderTop);
            AddCheck(L("自动给矿簇补电", "Auto-cover deposit grid"), AutoMinerPlugin.AutoCoverGridEntry,
                BatchPanelLayout.PowerCheckTop,
                L("单点、批量或密铺提交后，给本轮矿簇的全部落地采矿建筑补电并接入最近的现有电网。全星并网请用「补齐电网」。",
                  "After single, batch or dense placement, covers the touched deposits and connects them to the nearest existing grid. Use Complete grid for the planet-wide merge."));
            Label(options, L("供电模式", "Supply mode"), 14, Ink, 0, BatchPanelLayout.PowerModeLabelTop, column, 18);
            var modeWidth = (column - 6f) / 2f;
            for (var i = 0; i < 2; ++i)
            {
                var mode = i;
                var button = ButtonAt(options,
                    mode == 0 ? L("A 电力感应塔", "A Tesla Tower") : L("B 卫星配电站", "B Satellite Substation"),
                    i * (modeWidth + 6f), BatchPanelLayout.PowerModeTop, modeWidth, BatchPanelLayout.PowerModeHeight,
                    () => AutoMinerPlugin.GridModeEntry.Value = mode, pointerOnly: true);
                button.tips.tipTitle = mode == 0 ? L("电力感应塔（电线杆）", "Tesla Tower") : L("卫星配电站", "Satellite Substation");
                button.tips.tipText = mode == 0
                    ? L("覆盖半径 10.5 m，节点间连接距离 22.5 m。", "Coverage radius 10.5 m; connection distance 22.5 m.")
                    : L("覆盖半径 26.5 m，节点间连接距离 53.5 m。", "Coverage radius 26.5 m; connection distance 53.5 m.");
                configSync.Add(editable => State(button, editable, AutoMinerPlugin.GridModeEntry?.Value == mode));
            }
            root.sizeDelta = new Vector2(width, BatchPanelLayout.SettingsHeight);

            void AddKey(string name, ConfigEntry<KeyboardShortcut> setting, KeyboardShortcut baseline, float top)
            {
                // PlanetFinder uses the game's key-entry prefab. Keep its input and
                // reset art, but remove the vanilla controller before activation so
                // editing AutoMiner settings never writes the game's controls.
                var template = UIRoot.instance?.optionWindow?.entryPrefab;
                if (template == null) throw new InvalidOperationException("Missing native shortcut prefab.");
                var entry = Object.Instantiate(template, keys, false);
                var row = (RectTransform)entry.transform;
                var heading = entry.functionText;
                var current = entry.keyText;
                var input = entry.setTheKeyInput;
                var bind = entry.inputUIButton;
                var reset = entry.setDefaultUIButton;
                var clear = entry.setNoneKeyUIButton;
                var toggle = entry.setTheKeyToggle;
                var waiting = entry.waitingText;
                if (heading == null || current == null || input == null || bind == null || reset == null || waiting == null ||
                    !(bind.transform.parent is RectTransform inputArea) || inputArea.parent != row || reset.transform.parent != row)
                    throw new InvalidOperationException("Unexpected native shortcut hierarchy.");
                var conflict = entry.conflictText;
                Object.DestroyImmediate(entry);
                foreach (var localizer in row.GetComponentsInChildren<Localizer>(true)) Object.DestroyImmediate(localizer);
                row.name = "shortcut-entry";
                Place(row, 0, top, column, BatchPanelLayout.ShortcutRowPitch);
                if (clear != null) clear.gameObject.SetActive(false);
                if (toggle != null) toggle.gameObject.SetActive(false);
                if (conflict != null) conflict.gameObject.SetActive(false);
                input.enabled = false;
                input.transform.Find("focus")?.gameObject.SetActive(false);
                if (input.textComponent != null) input.textComponent.gameObject.SetActive(false);

                const float x = BatchPanelLayout.ShortcutInputLeft, y = BatchPanelLayout.ShortcutButtonTop;
                const float h = BatchPanelLayout.ShortcutButtonHeight, w = BatchPanelLayout.ShortcutInputWidth;
                Place(inputArea, x, y, w, h);
                Place((RectTransform)reset.transform, BatchPanelLayout.ShortcutResetLeft, y, BatchPanelLayout.ShortcutResetWidth, h);
                current.gameObject.SetActive(false); // The binding is displayed in the native capture box below.
                if (heading.transform != row) Place(heading.rectTransform, 0, 0, column, BatchPanelLayout.ShortcutHeadingHeight);
                FormatLabel(heading, name, TextAnchor.UpperLeft, 17);
                var resetText = reset.GetComponentInChildren<Text>(true);
                if (resetText != null) FormatLabel(resetText, L("设为默认", "Reset"), TextAnchor.MiddleCenter, 14);
                // waiting-text is the native label layered above the capture box.
                Place(waiting.rectTransform, 4, 0, w - 8, h);
                FormatLabel(waiting, AutoMinerPlugin.FormatKey(setting.Value), TextAnchor.MiddleCenter, 14);
                waiting.resizeTextForBestFit = true;
                waiting.resizeTextMinSize = 10;
                waiting.resizeTextMaxSize = 14;
                waiting.gameObject.SetActive(true);

                // The native capture box is an InputField + UIButton, not a Unity Button.
                // UIButton raises onClick even without a Button; this is also how PF wires it.
                var hit = bind.GetComponent<Image>();
                if (hit == null) throw new InvalidOperationException("Missing native shortcut input image.");
                hit.raycastTarget = true;
                bind.input = null; // Our recorder owns focus; native input must not drive highlighting.
                bind.eventReceiver = null;
                reset.input = null;
                reset.eventReceiver = null;
                var resetClick = reset.button != null ? reset.button : reset.GetComponent<Button>();
                if (resetClick != null)
                {
                    reset.button = resetClick;
                    resetClick.onClick = new Button.ButtonClickedEvent();
                    resetClick.navigation = new Navigation { mode = Navigation.Mode.None };
                }
                bool canEdit = false;
                bind.onClick += _ =>
                {
                    if (!CanEdit()) return;
                    if (recorder.IsRecording(setting)) recorder.Cancel();
                    else recorder.Begin(setting);
                };
                reset.onClick += _ =>
                {
                    if (CanEdit()) recorder.Set(setting, baseline);
                };

                bool CanEdit() => canEdit && active && Application.isFocused && UIMessageBox.activeCount == 0;
                inputArea.gameObject.SetActive(true);
                bind.gameObject.SetActive(true);
                reset.gameObject.SetActive(true);
                row.gameObject.SetActive(true);
                configSync.Add(editable =>
                {
                    canEdit = editable;
                    hit.raycastTarget = editable;
                    var recording = recorder.IsRecording(setting);
                    TextIs(waiting, recording ? recorder.Display : AutoMinerPlugin.FormatKey(setting.Value));
                    State(bind, editable);
                    State(reset, editable);
                });

                void FormatLabel(Text text, string caption, TextAnchor alignment, int size)
                {
                    text.font = font;
                    text.fontSize = size;
                    text.text = caption;
                    text.alignment = alignment;
                    text.supportRichText = false;
                    text.raycastTarget = false;
                }
            }

            void AddCheck(string name, ConfigEntry<bool> setting, float top, string help = null,
                string featureKey = null, string featureZh = null, string featureEn = null)
            {
                // Reuse the same stock control as UXAssist; the stock UIButton
                // already transitions both its outline and its child text.
                var sample = game.buildMenu?.uxFacilityCheck;
                if (sample == null) throw new InvalidOperationException("Missing native checkbox prefab.");
                var check = Object.Instantiate(sample, options, false);
                var rect = (RectTransform)check.transform;
                var outline = check.GetComponent<Image>();
                var mark = rect.Find("checked")?.GetComponent<Image>();
                var text = rect.Find("text")?.GetComponent<Text>();
                if (outline == null || mark == null || text == null) throw new InvalidOperationException("Unexpected native checkbox hierarchy.");
                foreach (var localizer in check.GetComponentsInChildren<Localizer>(true)) Object.DestroyImmediate(localizer);
                var size = BatchPanelLayout.PlacementCheckSize;
                Place(rect, 0, top, size, size);
                Place(mark.rectTransform, 0, 0, size, size);
                mark.gameObject.SetActive(true);
                mark.raycastTarget = false;
                outline.enabled = true;
                text.gameObject.SetActive(true);
                text.text = name;
                text.fontSize = 15;
                text.fontStyle = FontStyle.Normal;
                text.alignment = TextAnchor.MiddleLeft;
                text.resizeTextForBestFit = false;
                text.SetLayoutDirty();
                var naturalWidth = Mathf.Ceil(text.preferredWidth) + 1;
                var labelWidth = Mathf.Min(column - size - (help == null ? 0 : BatchPanelLayout.CheckHelpGap + BatchPanelLayout.CheckHelpMaxWidth), naturalWidth);
                var needsFit = naturalWidth > labelWidth;
                if (needsFit)
                {
                    text.resizeTextForBestFit = true;
                    text.resizeTextMinSize = 11;
                    text.resizeTextMaxSize = 15;
                }
                Place(text.rectTransform, size, (size - 26) / 2, labelWidth, 26);
                if (help != null) AddHelp(name, help, size + labelWidth + BatchPanelLayout.CheckHelpGap, top);
                check.eventReceiver = null;
                check.tips = default;
                check.highlighted = false;
                check.Init();
                if (check.button != null)
                {
                    check.button.onClick = new Button.ButtonClickedEvent();
                    check.button.navigation = new Navigation { mode = Navigation.Mode.None };
                }
                check.onClick += _ =>
                {
                    if (check.enabled && active && Application.isFocused && UIMessageBox.activeCount == 0)
                    {
                        if (featureKey != null && NebulaPlacement.Active)
                        {
                            if (NebulaCompat.Enabled(featureKey, null))
                            {
                                NebulaCompat.Disable(featureKey);
                                RefreshFeature();
                            }
                            else
                            {
                                AutoMinerPlugin.ConfirmNebulaFeature(featureKey, featureZh, featureEn, RefreshFeature);
                            }
                        }
                        else
                        {
                            setting.Value = !setting.Value;
                            mark.enabled = setting.Value;
                        }
                    }
                };
                check.gameObject.SetActive(true);
                check.MReset();
                configSync.Add(editable =>
                {
                    var on = featureKey != null ? NebulaCompat.Enabled(featureKey, setting) : setting.Value;
                    mark.enabled = on;
                    if (featureKey != null)
                    {
                        var online = NebulaPlacement.Active;
                        TextIs(text, online ? name + " *" : name);
                        text.resizeTextForBestFit = needsFit || online;
                        if (online)
                        {
                            text.resizeTextMinSize = 11;
                            text.resizeTextMaxSize = 15;
                        }
                    }
                    outline.raycastTarget = text.raycastTarget = editable;
                    if (check.enabled == editable) return;
                    check.enabled = editable;
                    if (check.button != null) check.button.interactable = editable;
                    if (editable) check.MReset();
                    else check.RefreshTransitionsImmediately();
                });

                void RefreshFeature()
                {
                    if (featureKey == null) return;
                    var on = NebulaCompat.Enabled(featureKey, setting);
                    mark.enabled = on;
                    var online = NebulaPlacement.Active;
                    TextIs(text, online ? name + " *" : name);
                }
            }

            void AddHelp(string title, string content, float x, float top)
            {
                var template = UIRoot.instance?.galaxySelect?.sandboxToggle?.transform.parent?.Find("tip-button");
                var source = template != null ? template.GetComponent<UIButton>() : null;
                if (source == null)
                {
                    AutoMinerPlugin.Warn("Missing native sandbox help icon; buried-vein settings remain available.");
                    return;
                }
                var help = Object.Instantiate(source, options, false);
                help.name = "restore-buried-help";
                var rect = (RectTransform)help.transform;
                var size = rect.sizeDelta;
                Place(rect, x, top + (BatchPanelLayout.PlacementCheckSize - size.y) / 2f, size.x, size.y);
                help.eventReceiver = null;
                help.highlighted = false;
                help.tips.topLevel = true;
                help.tips.tipTitle = title;
                help.tips.tipText = content;
                foreach (var localizer in help.GetComponentsInChildren<Localizer>(true)) Object.DestroyImmediate(localizer);
                help.Init();
                if (help.button != null)
                {
                    help.button.onClick = new Button.ButtonClickedEvent();
                    help.button.navigation = new Navigation { mode = Navigation.Mode.None };
                }
                help.gameObject.SetActive(true);
                help.UpdateTip();
            }

            void AddSlider(string name, ConfigEntry<int> setting, int min, int max, float top)
            {
                Label(options, name, 14, Ink, 0, top, column, 18);
                var sample = UIRoot.instance?.optionWindow?.audioVolumeComp;
                if (sample == null) throw new InvalidOperationException("Missing native slider prefab.");
                var slider = Object.Instantiate(sample, options, false);
                slider.onValueChanged = new Slider.SliderEvent();
                slider.navigation = new Navigation { mode = Navigation.Mode.None };
                slider.wholeNumbers = true;
                slider.minValue = min;
                slider.maxValue = max;
                Place((RectTransform)slider.transform, 0, top + 23, BatchPanelLayout.SettingsSliderWidth, 20);
                foreach (var localizer in slider.GetComponentsInChildren<Localizer>(true)) Object.DestroyImmediate(localizer);
                var bg = slider.transform.Find("Background")?.GetComponent<Image>();
                if (bg != null) bg.color = new Color(0.5f, 0.5f, 0.5f, 0.5f);
                var fill = slider.fillRect?.GetComponent<Image>();
                if (fill != null) fill.color = new Color(1, 1, 1, 0.28f);
                var valueLabel = slider.handleRect?.Find("Text")?.GetComponent<Text>();
                if (valueLabel == null && slider.handleRect != null)
                    valueLabel = Label(slider.handleRect, "", 13, Ink, 0, 0, 22, 20, TextAnchor.MiddleCenter);
                slider.SetValueWithoutNotify(setting.Value);
                slider.onValueChanged.AddListener(value => setting.Value = Mathf.RoundToInt(value));
                slider.gameObject.SetActive(true);
                configSync.Add(editable =>
                {
                    slider.interactable = editable;
                    slider.SetValueWithoutNotify(setting.Value);
                    if (valueLabel != null) TextIs(valueLabel, setting.Value.ToString());
                });
            }
        }

        internal void UpdateSettings(bool editable)
        {
            foreach (var sync in configSync) sync(editable);
        }

        private Text Label(RectTransform parent, string text, int size, Color color, float x, float y, float w, float h,
            TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            var label = Box(parent, "text", x, y, w, h).gameObject.AddComponent<Text>();
            label.font = font;
            label.text = text;
            label.fontSize = size;
            label.alignment = alignment;
            label.color = color;
            label.supportRichText = false;
            label.raycastTarget = false;
            return label;
        }

        private UIButton ButtonAt(RectTransform parent, string caption, float x, float y, float w, float h, Action action, bool pointerOnly = false)
        {
            var buttons = game.dysonEditor?.controlPanel?.hierarchy?.swarmPanel?.orbitButtons;
            var sample = buttons is { Length: > 0 } ? buttons[0] : null;
            var button = BaseButton(parent, sample, x, y, w, h, action, pointerOnly);
            button.transform.Find("frame")?.gameObject.SetActive(false);
            var label = button.transform.Find("Text")?.GetComponent<Text>();
            if (label == null) label = Label((RectTransform)button.transform, "", 14, Ink, 0, 0, w, h, TextAnchor.MiddleCenter);
            foreach (var localizer in label.GetComponents<Localizer>()) Object.DestroyImmediate(localizer);
            Place(label.rectTransform, 2, 0, w - 4, h);
            label.font = font;
            label.fontSize = 14;
            label.text = caption;
            label.raycastTarget = false;
            label.resizeTextForBestFit = false;
            label.alignment = TextAnchor.MiddleCenter;
            var background = button.GetComponent<Image>();
            Configure(button, background, label);
            return button;
        }

        private static UIButton Icon(RectTransform parent, Sprite sprite, string tip, float x, float y, Action action, out Image image)
        {
            var entries = UIRoot.instance?.optionWindow?.buildingWarnButtons;
            var button = BaseButton(parent, entries is { Length: > 0 } ? entries[0] : null, x, y, IconSize, IconSize, action);
            var root = (RectTransform)button.transform;
            image = root.Find("image")?.GetComponent<Image>();
            if (image == null) image = Paint(Box(root, "image", 1, 1, 26, 26), Color.white);
            for (var i = 0; i < root.childCount; ++i)
            {
                var child = root.GetChild(i);
                if (child != image.transform) child.gameObject.SetActive(false);
            }
            Place(image.rectTransform, 1, 1, 26, 26);
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
            Configure(button, button.GetComponent<Image>(), null);
            button.tips.tipTitle = tip;
            button.tips.delay = 0.35f;
            return button;
        }

        private static UIButton BaseButton(RectTransform parent, UIButton sample, float x, float y, float w, float h, Action action, bool pointerOnly = false)
        {
            var button = sample != null ? Object.Instantiate(sample, parent, false) : Box(parent, "button", x, y, w, h).gameObject.AddComponent<UIButton>();
            var rect = (RectTransform)button.transform;
            Place(rect, x, y, w, h);
            var target = rect.GetComponent<Image>() ?? Paint(rect, ListInk, true);
            target.raycastTarget = true;
            var click = rect.GetComponent<Button>() ?? rect.gameObject.AddComponent<Button>();
            click.targetGraphic = target;
            click.transition = Selectable.Transition.None;
            click.navigation = new Navigation { mode = Navigation.Mode.None };
            click.interactable = true;
            button.button = click;
            button.eventReceiver = null;
            button.tips.tipTitle = button.tips.tipText = "";
            button.gameObject.SetActive(true);
            if (pointerOnly)
            {
                // The native UIButton invokes onClick only for a left pointer click.
                // Leave the Unity Button's Submit/click event empty for this action.
                click.onClick = new Button.ButtonClickedEvent();
                button.onClick += _ => { if (Application.isFocused && UIMessageBox.activeCount == 0) action(); };
            }
            else ResetClick(click, action);
            return button;
        }

        private static void Configure(UIButton button, Image background, Text text)
        {
            button.transitions = text == null
                ? new[] { Transition(background, new Color(0.1f, 0.1f, 0.1f, 0.68f), new Color(1f, 0.68f, 0.39f, 0.55f)) }
                : new[] { Transition(background, new Color(0.1f, 0.1f, 0.1f, 0.68f), new Color(0.9906f, 0.5897f, 0.3691f, 0.4f)),
                    Transition(text, new Color(1f, 1f, 1f, 0.6f), new Color(0.2f, 0.1f, 0.1f, 0.9f)) };
            button.RefreshTransitionsImmediately();
        }

        private static UIButton.Transition Transition(Graphic target, Color ordinary, Color highlighted) => new()
        {
            target = target, normalColor = ordinary, mouseoverColor = Color.Lerp(ordinary, Color.white, 0.18f),
            pressedColor = Color.Lerp(ordinary, Color.white, 0.28f), disabledColor = new Color(ordinary.r, ordinary.g, ordinary.b, ordinary.a * 0.46f),
            // Zero damp makes native pointer events overwrite the highlighted color
            // directly and the interpolator cannot recover. Use its state-aware path.
            damp = 0.45f, highlightColorOverride = highlighted, mouseoverSize = 1f, pressedSize = 1f, highlightSizeMultiplier = 1f
        };

        private static void InkIcon(Image image, float alpha)
        {
            var color = new Color(1f, 1f, 1f, alpha);
            if (image.color != color) image.color = color;
        }

        private static void ResetClick(Button button, Action action)
        {
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(() => { if (Application.isFocused && UIMessageBox.activeCount == 0) action(); });
        }

        private static void State(UIButton control, bool enable, bool highlight = false)
        {
            if (control == null || control.button == null) return; // Optional controls (e.g. panel shortcut has no Off button).
            if (control.button.interactable == enable && control.highlighted == highlight) return;
            control.button.interactable = enable;
            control.highlighted = highlight;
            control.RefreshTransitionsImmediately();
        }

        private static void TextIs(Text target, string value) { if (target.text != value) target.text = value; }

        private static void Move(Component c, float y)
        {
            var r = (RectTransform)c.transform;
            r.anchoredPosition = new Vector2(r.anchoredPosition.x, -y);
        }

        private static RectTransform Box(RectTransform parent, string name, float x, float y, float w, float h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer }.transform;
            rect.SetParent(parent, false);
            Place(rect, x, y, w, h);
            return rect;
        }

        private static void Place(RectTransform rect, float x, float y, float w, float h)
        {
            rect.localScale = Vector3.one;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
        }

        private static Image Paint(RectTransform rect, Color color, bool raycast = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }
    }
}
