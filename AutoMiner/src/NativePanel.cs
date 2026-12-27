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
    private readonly Action cancel, dense;
    private readonly Action<PlanetData, DepositRow> navigate;
    private readonly Func<PlanetData, EVeinType, int, bool> isNavigating;
    private UIGame game;
    private GameData session;
    private int language;
    private Window main, settings;
    private PanelIntent intent;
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
        Action<PlanetData, DepositRow> navigate, Func<PlanetData, EVeinType, int, bool> isNavigating)
    {
        this.availableTypes = availableTypes;
        this.selected = selected;
        this.start = start;
        this.cancel = cancel;
        this.dense = dense;
        this.navigate = navigate;
        this.isNavigating = isNavigating;
    }

    internal void Refresh(UIGame ui, PlanetData planet, bool toggleRequested, bool ready, bool busy, bool replace,
        string progress, bool solids, bool oil, bool collectors, DepositRow[] rows, CollectorCensus collection, int maxRows, bool singleBusy, bool denseBusy)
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
        running = busy;
        if (toggleRequested && (hasLocalPlanet || intent.Main))
        {
            var wasOpen = intent.Main;
            if (intent.ToggleMainShortcut() && wasOpen) CloseOwnedWindows("panel shortcut");
        }
        if (!intent.Main) return;
        try
        {
            if (main == null)
            {
                main = Window.Build(game, false, CloseAtCross, OpenSettings, start, cancel, TogglePin, dense);
                main.SetEquipmentHook(EquipmentChanged);
                main.RebuildFilters(MineralFilter.Catalog(LDB.veins?.dataArray, availableTypes), ToggleOre);
            }
            var isGas = planet?.type == EPlanetType.Gas;
            main.PrepareResources(planet, isGas, collection, maxRows);
            main.UpdateMain(planet?.displayName ?? L("无已加载的本地星球", "No loaded local planet"), hasLocalPlanet, ready, busy, replace,
                progress, hasLocalPlanet && solids, hasLocalPlanet && oil, isGas, collectors,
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
        private const float MainWidth = BatchPanelLayout.StandardWidth, SettingsWidth = BatchPanelLayout.SettingsWidth;
        private const float Left = BatchPanelLayout.Side, Top = BatchPanelLayout.Header;
        private const float IconSize = BatchPanelLayout.IconSize;
        private static readonly Color Ink = new(1f, 1f, 1f, 0.88f);
        private static readonly Color Hint = new(1f, 1f, 1f, 0.65f);
        private static readonly Color ListInk = new(0f, 0f, 0f, 0.56f);
        private static readonly Color SummaryEdgeInk = new(0f, 0f, 0f, 0.36f);
        private static readonly Color FullCoverageInk = new Color32(140, 225, 150, 255);
        private static readonly Color OverlapInk = new Color32(255, 177, 103, 255);
        private static readonly Color ReuseInk = new Color32(126, 196, 255, 255);
        private UIGame game;
        private Font font;
        private RectTransform root, frame, body, filters;
        private Text planet, mode, selection, status, batchCaption, denseCaption;
        private UIButton denseButton;
        private UIButton autoSupplyButton;
        private Text autoSupplyCaption;
        private Image denseIcon;
        private ShortcutRecorder recorder;
        internal bool Recording => recorder?.Active == true;
        internal bool PollShortcut(bool allowed) => recorder.Poll(allowed);
        protected override void _OnClose() => recorder?.Cancel();
        private UIButton all, cancel, pin, batchButton;
        private readonly List<(EVeinType Type, UIButton Button, Image Icon)> ore = new();
        private readonly List<(UIButton Button, Image Icon)> equipmentTiles = new();
        private readonly List<Action<bool>> configSync = new();
        private int equipmentMask, selectedEquipment = -1;
        private Action<int> onEquipment;
        private readonly HashSet<EVeinType> listSelection = new();
        private readonly DepositListView depositList = new();
        private readonly (UIButton button, Text caption)[] depositSorts = new (UIButton, Text)[3];
        private UIButton foldAll;
        private Text foldAllCaption;
        private bool depositListDirty;
        private int layoutRows;
        private readonly List<DepositTile> depositTiles = new();
        private DepositRow[] lastDeposits;
        private PlanetData listPlanet;
        private RectTransform depositSection, depositHeader, depositViewport, depositContent, depositTrack;
        private ScrollRect depositScroll;
        private Scrollbar depositBar;
        private Text depositEmpty;
        private int firstRow = -1;
        private float depositRowWidth;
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
            internal RectTransform SummaryEdges;
            internal Text Name, Ordinal, Total, Covered, Bindings, Reuse, FoldCaption, Rate;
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

        private float width, inner;
        internal string Size => $"root={root.rect.size}, skin={frame.rect.size}, contentWidth={inner:0}";

        internal static Window Build(UIGame game, bool config, Action close, Action gear, Action<int> start, Action stop, Action togglePin = null, Action dense = null)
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
                window.BuildShell(parent, config, gear, togglePin, close);
                if (config) window.BuildSettings();
                else window.BuildMain(start, stop, dense);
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

        private void BuildShell(RectTransform parent, bool config, Action gear, Action togglePin, Action close)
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
            width = config ? SettingsWidth : MainWidth;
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

        private void BuildMain(Action<int> start, Action stop, Action dense)
        {
            planet = Label(body, "", 16, Ink, 0, 0, inner, 24);
            var row = Box(body, "equipment-toolbar", 0, BatchPanelLayout.EquipmentTop, inner, BatchPanelLayout.EquipmentHeight);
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
            autoSupplyButton = ButtonAt(row, L("自动前往待建造矿机：关", "Go to unfinished miners: off"),
                inner - BatchPanelLayout.AutoSupplyWidth - BatchPanelLayout.AutoSupplyRightGap, tileTop,
                BatchPanelLayout.AutoSupplyWidth, IconSize,
                () => { if (!NebulaPlacement.Active) AutoMinerPlugin.AutoSupplyEntry.Value = !AutoMinerPlugin.AutoSupplyEnabled; }, pointerOnly: true);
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
            selection = Label(body, "", 13, Hint, 0, 0, inner, 19);
            BuildDepositList();
            mode = Label(body, "", 13, Hint, 0, 0, inner, 22);
            status = Label(body, "", 13, Ink, 0, 0, inner - 120, 42, TextAnchor.UpperLeft);
            cancel = ButtonAt(body, L("停止批量", "Stop batch"), inner - 110, 0, 110, 24, stop);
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
            var grid = new BatchPanelLayout(width, types.Count);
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
            filters.gameObject.SetActive(grid.FilterHeight > 0);
            filters.sizeDelta = new Vector2(grid.InnerWidth, grid.FilterHeight);
            selection.gameObject.SetActive(grid.FilterHeight > 0);
            Move(selection, BatchPanelLayout.ToolbarTop + grid.FilterHeight - 20);
            lastDeposits = null;
            layoutRows = 0; // A rebuilt filter grid may change the fixed area above the viewport.
        }

        internal void UpdateMain(string planetName, bool hasTarget, bool ready, bool busy, bool replace, string progress,
            bool solids, bool oil, bool isGas, bool collectors, HashSet<EVeinType> availableTypes, HashSet<EVeinType> selected, bool singleBusy, bool denseBusy)
        {
            equipmentMask = isGas ? (collectors ? 4 : 0) : (solids ? 1 : 0) | (oil ? 2 : 0);
            var online = NebulaPlacement.Active;
            if (online) equipmentMask &= 1; // Only advanced miners have a native batch path.
            selectedEquipment = BatchPanelLayout.KeepOrChooseEquipment(selectedEquipment, equipmentMask);
            for (var i = 0; i < equipmentTiles.Count; ++i)
            {
                var tile = equipmentTiles[i];
                var exists = BatchPanelLayout.EquipmentAvailable(equipmentMask, i);
                var on = i == selectedEquipment;
                State(tile.Button, exists && !busy, on);
                if (tile.Icon != null) InkIcon(tile.Icon, on ? 1f : exists ? 0.76f : 0.16f);
            }
            if (batchCaption != null) TextIs(batchCaption, selectedEquipment == 2
                ? L("铺满赤道", "Fill equator") : L("批量铺设", "Place batch"));
            TextIs(planet, planetName ?? "");
            State(autoSupplyButton, !online, AutoMinerPlugin.AutoSupplyEnabled);
            if (autoSupplyCaption != null)
                TextIs(autoSupplyCaption, AutoMinerPlugin.AutoSupplyEnabled ? L("自动前往待建造矿机：开", "Go to unfinished miners: on") : L("自动前往待建造矿机：关", "Go to unfinished miners: off"));
            if (online) TextIs(mode, L("联机补铺 · 只用手中和背包内的矿机", "Multiplayer · fill gaps from hand and inventory only"));
            else if (!isGas) TextIs(mode, selectedEquipment == 0 && AutoMinerPlugin.ReuseLargeEnabled
                ? L("双机寻优 · 可能重排孤立单台，须确认", "Pair search · isolated single miners may be replaced after confirmation")
                : replace
                    ? L("重铺 · 须确认拆除符合条件的旧设备", "Replace · eligible equipment may be dismantled after confirmation")
                    : L("补铺 · 保留已有设备", "Fill gaps · keep existing equipment"));
            TextIs(status, !hasTarget ? L("等待本地星球加载。", "Waiting for the local planet to load.") : !ready
                ? L("退出全屏界面后可批量铺设。", "Close the fullscreen interface to use batch placement.")
                : !string.IsNullOrEmpty(progress) ? progress : equipmentMask == 0
                ? L("本星球没有可批量铺设的资源。", "No resources available for this planet.")
                : L("就绪", "Ready"));
            bool solidSelected = false, oilSelected = false;
            if (isGas) UpdateGasFilters();
            else
            {
                TextIs(selection, L($"矿物种类已选择　{selected.Count}/{availableTypes.Count}", $"Mineral types selected: {selected.Count}/{availableTypes.Count}"));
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
            var canDense = !online && !isGas && (denseBusy || ready && !busy && !singleBusy && (solids || availableTypes.Count > (oil ? 1 : 0)));
            InkIcon(denseIcon, canDense ? 1f : 0.25f);
            State(denseButton, canDense, denseBusy);
            if (denseCaption != null) TextIs(denseCaption, denseBusy ? L("取消密铺", "Cancel dense placement") : L("密铺当前采矿机", "Dense-place miners"));
            if (denseBusy && ready) TextIs(status, L("正在搜索最近矿簇的密铺位置…", "Planning dense placement at the nearest deposit…"));
            if (NebulaPlacement.Waiting) TextIs(status, L("等待服务器确认本簇…", "Waiting for server confirmation…"));
            State(batchButton, ready && !busy && !singleBusy && !NebulaPlacement.Waiting && BatchPanelLayout.EquipmentAvailable(equipmentMask, selectedEquipment) &&
                BatchPanelLayout.EquipmentHasTargets(selectedEquipment, solidSelected, oilSelected));
            cancel.gameObject.SetActive(busy);
        }

        private void BuildDepositList()
        {
            const float header = BatchPanelLayout.DepositHeaderHeight;
            depositSection = Box(body, "deposit-list", 0, 0, inner, 0);
            Paint(depositSection, new Color(0f, 0f, 0f, 0.48f));
            depositRowWidth = inner - BatchPanelLayout.DepositScrollbarSpace;
            depositHeader = Box(depositSection, "ore-header", 0, 0, inner, header);
            Label(depositHeader, L("矿簇", "Deposit"), 13, Hint, 8, 0, 44, header);
            foldAll = NativeCompactButton(depositHeader, 60, 3, 80, BatchPanelLayout.DepositFoldHeight, L("全部折叠", "Collapse all"), () =>
            {
                depositList.ToggleAll();
                depositListDirty = true;
            }, out foldAllCaption);
            AddColumn(L("矿脉数量", "Nodes"), BatchPanelLayout.DepositTotalStart, BatchPanelLayout.DepositTotalSortX, DepositSort.Total);
            AddColumn(L("已覆盖矿脉数", "Covered veins"), BatchPanelLayout.DepositCoveredStart, BatchPanelLayout.DepositCoveredSortX, DepositSort.Covered);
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

            var scrollRoot = Box(depositSection, "scroll", 0, header, inner, 0);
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

            depositTrack = Box(scrollRoot, "scrollbar", inner - 11, 0, 9, 0);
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
            var grid = new BatchPanelLayout(width, ore.Count, maxRows, (root.parent as RectTransform)?.rect.height ?? 0);
            var layoutChanged = layoutRows != grid.DepositViewportRows || layoutTop != grid.DepositTop;
            if (layoutChanged) ApplyDepositLayout(grid);
            if (resetScroll || depositListDirty || !ReferenceEquals(rows, lastDeposits) || layoutChanged)
            {
                if (differentPlanet) depositList.ResetGroups();
                listPlanet = local;
                lastDeposits = rows;
                depositListDirty = false;
                listSelection.Clear();
                if (local != null) listSelection.UnionWith(types);
                depositList.Rebuild(rows, listSelection);
                var count = depositList.Entries.Count;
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
            BindDepositTiles();
        }

        private void ApplyDepositLayout(BatchPanelLayout grid)
        {
            // As in PF, only configured capacity (or available canvas height) resizes the window.
            layoutRows = grid.DepositViewportRows;
            layoutTop = grid.DepositTop;
            Move(depositSection, grid.DepositTop);
            depositSection.sizeDelta = new Vector2(inner, BatchPanelLayout.DepositHeaderHeight + grid.DepositViewportHeight);
            ((RectTransform)depositScroll.transform).sizeDelta = new Vector2(inner, grid.DepositViewportHeight);
            depositViewport.sizeDelta = new Vector2(depositRowWidth, grid.DepositViewportHeight);
            depositTrack.sizeDelta = new Vector2(9, grid.DepositViewportHeight);
            Move(mode, grid.SummaryTop);
            Move(status, grid.SummaryTop + 26);
            Move(cancel, grid.SummaryTop + 26);
            ResizeMain(grid.WindowHeight);
        }

        private void ResizeMain(float height)
        {
            if (root.sizeDelta.y == height) return;
            // Keep the top edge when the player resizes the viewport, unless it would go off-screen.
            if (active)
            {
                var y = root.anchoredPosition.y - (height - root.sizeDelta.y) * (1f - root.pivot.y);
                if (root.parent is RectTransform parent && parent.rect.height > height)
                    y = Mathf.Clamp(y, -parent.rect.height * 0.5f + height * root.pivot.y, parent.rect.height * 0.5f - height * (1f - root.pivot.y));
                root.anchoredPosition = new Vector2(root.anchoredPosition.x, y);
            }
            root.sizeDelta = new Vector2(width, height);
        }

        private DepositTile CreateDepositTile()
        {
            var tile = new DepositTile();
            const float h = BatchPanelLayout.DepositRowPitch;
            tile.Root = Box(depositRowsRoot, "deposit-row", 0, 0, depositRowWidth, h);
            tile.Background = Paint(tile.Root, new Color(1, 1, 1, 0.025f));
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
            tile.Bindings = NumericLabel(BatchPanelLayout.DepositEquivalentEnd);
            tile.Reuse = NumericLabel(BatchPanelLayout.DepositReuseStart + BatchPanelLayout.DepositReuseWidth);
            var rateSlot = Box(tile.Root, "mining-rate", BatchPanelLayout.DepositRateStart, 0, BatchPanelLayout.DepositRateWidth, h);
            rateSlot.gameObject.AddComponent<RectMask2D>();
            tile.Rate = Label(rateSlot, "", 13, Ink, 0, 0, BatchPanelLayout.DepositRateWidth, h, TextAnchor.MiddleRight);
            tile.Rate.horizontalOverflow = HorizontalWrapMode.Overflow;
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
                if (!active || !tile.Bound || !tile.Item.IsSummary) return;
                depositList.ToggleGroup(tile.Item.Type);
                depositListDirty = true;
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
            TextIs(tile.Rate, PanelText.Rate(mining.PerMinute, AutoMinerPlugin.FullRateEnabled));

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

        private void BindDepositTiles()
        {
            var entries = depositList.Entries;
            var offset = BatchPanelLayout.FirstDepositRow(depositContent.anchoredPosition.y, entries.Count, layoutRows);
            var rebind = firstRow != offset;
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
                    TextIs(tile.Name, !item.IsSummary ? name : L($"{name}（{item.GroupCount} 簇）", $"{name} ({item.GroupCount} deposits)"));
                    tile.Name.fontSize = (int)BatchPanelLayout.DepositNameFontSize;
                    while (tile.Name.fontSize > 8 && tile.Name.preferredWidth > nameWidth) --tile.Name.fontSize;
                    tile.SummaryHit.Type = item.Type;
                    tile.SummaryHit.enabled = item.IsSummary;
                    tile.Background.raycastTarget = item.IsSummary;
                    tile.Background.color = item.IsSummary ? new Color(1f, 1f, 1f, 0.09f) : new Color(0f, 0f, 0f, 0.2f);
                    tile.SummaryEdges.gameObject.SetActive(item.IsSummary);
                    tile.Fold.gameObject.SetActive(item.IsSummary);
                    if (item.IsSummary)
                    {
                        TextIs(tile.FoldCaption, item.Collapsed ? "▶" : "▼");
                        tile.Fold.tips.tipTitle = item.Collapsed ? L("展开矿簇", "Expand deposits") : L("收起矿簇", "Collapse deposits");
                    }
                    tile.Navigate.gameObject.SetActive(!item.IsSummary);
                    TextIs(tile.Ordinal, item.IsSummary ? "" : "#" + item.Ordinal.ToString("D2"));
                    tile.Total.color = tile.Covered.color = item.FullyCovered ? FullCoverageInk : Ink;
                    tile.Bindings.color = item.HasOverlappingCoverage ? OverlapInk : Ink;
                    var reused = item.Bindings - item.Covered;
                    tile.Reuse.color = reused > 0 ? ReuseInk : Ink;
                    TextIs(tile.Total, item.Total.ToString());
                    TextIs(tile.Covered, item.Covered.ToString());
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

            AddCheck(L("自动铺地基", "Automatic foundation"), AutoMinerPlugin.FoundationEnabledEntry,
                BatchPanelLayout.PlacementCheckTop,
                L("自动地基沿用原版地形改造工具当前的样式和颜色，不再读取旧的地基样式配置。",
                  "Automatic foundation follows the terrain tool's current style and color; the old foundation brush setting is no longer read."));
            AddCheck(L("允许恢复掩埋矿物", "Restore buried veins"), AutoMinerPlugin.RestoreBuriedEntry,
                BatchPanelLayout.PlacementCheckTop + BatchPanelLayout.PlacementCheckPitch,
                L("单点铺矿时恢复所选矿簇中符合条件的掩埋矿脉。跳过被建筑或黑雾基地占用的位置，不会主动掩埋矿脉。",
                  "Restores eligible buried veins in the deposit selected for single-site placement. Skips buildings and Dark Fog bases and never buries veins."));
            AddCheck(L("允许全球范围单点铺设", "Allow planet-wide single placement"), AutoMinerPlugin.AllowOutsideRangeEntry,
                BatchPanelLayout.PlacementCheckTop + 2 * BatchPanelLayout.PlacementCheckPitch);
            AddCheck(L("启用更密小矿机覆盖", "Denser small-miner coverage"), AutoMinerPlugin.DenseSmallEntry,
                BatchPanelLayout.PlacementCheckTop + 3 * BatchPanelLayout.PlacementCheckPitch,
                L("启用后将更加密铺小矿机以获取更高总产量，但计算耗时会增加。",
                  "Enables denser small-miner packing for a higher total yield; search time increases."));
            AddSlider(L("小矿机最低覆盖数", "Minimum coverage per small miner"), AutoMinerPlugin.SmallMinimumEntry,
                PlacementRules.MinSmallMinimum, PlacementRules.MaxSmallMinimum, BatchPanelLayout.SmallMinimumTop);
            AddCheck(L("大矿机自动调整至300%", "Boost new advanced miners to 300%"), AutoMinerPlugin.MinerSpeedEntry,
                BatchPanelLayout.MinerSpeedTop);
            AddCheck(L("启用大矿机矿点复用", "Enable advanced-miner vein reuse"), AutoMinerPlugin.ReuseLargeEntry,
                BatchPanelLayout.ReuseTop,
                L("启用后将优先考虑每个矿簇铺设两台大矿机，并尽可能实现更多矿脉复用。只铺通过原版检查的双机；搜索可取消，勾选本身不拆除。",
                  "Prefers two advanced miners per cluster and maximizes shared veins. Only pairs that pass vanilla checks are placed; the search can be canceled and toggling never dismantles."));
            AddCheck(L("允许单点铺设拆除已有矿机", "Allow single placement to remove existing miners"), AutoMinerPlugin.ReplaceExistingEntry,
                BatchPanelLayout.SingleReplaceTop);
            AddCheck(L("允许批量铺设拆除已有矿机", "Allow batch placement to remove existing miners"), AutoMinerPlugin.PlanetReplaceEntry,
                BatchPanelLayout.BatchReplaceTop);
            AddCheck(L("理论产量显示格式切换", "Switch the theoretical rate format"), AutoMinerPlugin.FullRateEntry,
                BatchPanelLayout.RateFormatTop,
                L("关闭时用 K/M/G 缩写并保留两位小数；打开后显示完整数字。矿簇列表和采集器列表同时生效。",
                  "When off, shows K/M/G with two decimals; when on, shows the complete number. Applies to both the deposit and collector lists."));
            AddSlider(L("列表行数", "List rows"), AutoMinerPlugin.MaxDepositRowsEntry,
                BatchPanelLayout.MinDepositRows, BatchPanelLayout.MaxDepositRows, BatchPanelLayout.DepositRowsSliderTop);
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

            void AddCheck(string name, ConfigEntry<bool> setting, float top, string help = null)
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
                if (naturalWidth > labelWidth)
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
                        setting.Value = !setting.Value;
                        mark.enabled = setting.Value;
                    }
                };
                check.gameObject.SetActive(true);
                check.MReset();
                configSync.Add(editable =>
                {
                    var supported = !NebulaPlacement.Active || setting == AutoMinerPlugin.DenseSmallEntry || setting == AutoMinerPlugin.FullRateEntry;
                    editable &= supported;
                    mark.enabled = supported && setting.Value;
                    outline.raycastTarget = text.raycastTarget = editable;
                    if (check.enabled == editable) return;
                    check.enabled = editable;
                    if (check.button != null) check.button.interactable = editable;
                    if (editable) check.MReset();
                    else check.RefreshTransitionsImmediately();
                });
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
