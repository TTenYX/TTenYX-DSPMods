using System;
using System.Collections.Generic;
using System.Reflection;
using AutoMiner.Planning;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace AutoMiner;

[BepInPlugin(Guid, "AutoMiner", Version)]
[BepInProcess("DSPGAME.exe")]
public sealed class AutoMinerPlugin : BaseUnityPlugin
{
    public const string Guid = "TTenYX.dsp.AutoMiner";
    public const string Version = "0.1.0";
    private static AutoMinerPlugin instance;
    private ConfigEntry<KeyboardShortcut> place, turn, openPanel;
    private ConfigEntry<bool> details, allowOutsideRange, replaceExisting, replacePlanet, layFoundation;
    private ConfigEntry<int> foundationType;
    private ConfigEntry<int> smallMinimum;
    private Harmony patches;
    private OreWork job;
    private NativePanel panel;
    private PlanetBatch planetBatch;
    private PlanetData panelPlanet, summaryPlanet, censusPlanet;
    private bool panelReplace, censusSolid, censusOil;
    private readonly List<EVeinType> censusTypes = new();
    private readonly HashSet<EVeinType> solidFilter = new();

    private PanelMessage batchSummary;
    private Action confirmedBatch;

    internal static ConfigEntry<KeyboardShortcut> PanelKeyEntry => instance?.openPanel;
    internal static ConfigEntry<KeyboardShortcut> PlaceKeyEntry => instance?.place;
    internal static ConfigEntry<KeyboardShortcut> RotateKeyEntry => instance?.turn;

    internal static bool ReplacementEnabled => instance?.replaceExisting?.Value == true;
    internal static ConfigEntry<bool> FoundationEnabledEntry => instance?.layFoundation;
    internal static ConfigEntry<bool> AllowOutsideRangeEntry => instance?.allowOutsideRange;
    internal static ConfigEntry<bool> ReplaceExistingEntry => instance?.replaceExisting;
    internal static ConfigEntry<bool> PlanetReplaceEntry => instance?.replacePlanet;
    internal static ConfigEntry<bool> SearchLogEntry => instance?.details;
    internal static ConfigEntry<int> SmallMinimumEntry => instance?.smallMinimum;
    internal static ConfigEntry<int> FoundationTypeEntry => instance?.foundationType;
    internal static string FormatKey(KeyboardShortcut value)
    {
        if (value.MainKey == KeyCode.None) return Local("未设置", "Not set");
        var parts = new List<string>();
        foreach (var modifier in value.Modifiers) parts.Add(modifier switch
        {
            KeyCode.LeftControl or KeyCode.RightControl => "Ctrl",
            KeyCode.LeftAlt or KeyCode.RightAlt => "Alt",
            KeyCode.LeftShift or KeyCode.RightShift => "Shift",
            _ => modifier.ToString()
        });
        parts.Add(value.MainKey == KeyCode.Mouse2 ? Local("鼠标中键", "Middle mouse") : value.MainKey.ToString());
        return string.Join("+", parts);
    }
    internal static bool FoundationEnabled => instance?.layFoundation?.Value == true;
    internal static int FoundationType => instance?.foundationType?.Value ?? 7;

    private void Awake()
    {
        instance = this;
        place = Config.Bind("Keys", "Place", ShortcutInput.PlaceDefault,
            "手持采矿设备时自动铺设，默认鼠标中键。 / Place the held mining equipment. Default: middle mouse button.");
        turn = Config.Bind("Keys", "RotateExtractor", ShortcutInput.RotateDefault,
            "旋转光标所指的已建且未连接的萃取站，无需手持；默认 Alt+R。 / Rotate the built, disconnected extractor under the cursor without holding one. Default: Alt+R.");
        openPanel = Config.Bind("Keys", "OpenPanel", ShortcutInput.PanelDefault,
            "打开或关闭批量采矿面板，默认 Ctrl+S；不会启动批量铺设。 / Toggle the batch mining window. Default: Ctrl+S. Does not start construction.");
        var migrate = Config.Bind("Keys", "ShortcutSchemaMigrated", false,
            "旧版默认热键已迁移，请保持原值。 / Tracks migration of old default shortcuts; leave unchanged.");
        if (!migrate.Value)
        {
            place.Value = ShortcutInput.MigrateDefault(place.Value, KeyCode.Q, ShortcutInput.PlaceDefault);
            turn.Value = ShortcutInput.MigrateDefault(turn.Value, KeyCode.R, ShortcutInput.RotateDefault);
            migrate.Value = true;
        }
        details = Config.Bind("Diagnostics", "SearchLog", false, "记录搜索耗时和原版校验结果。 / Log search timings and native build checks.");
        smallMinimum = Config.Bind("Placement", "SmallMinerMinimumVeins", PlacementRules.DefaultSmallMinimum,
            new ConfigDescription("自动铺设时每台小矿机至少要绑定的本群矿点数。 / Minimum target nodes required per automatically placed Mining Machine.",
                new AcceptableValueRange<int>(PlacementRules.MinSmallMinimum, PlacementRules.MaxSmallMinimum)));
        allowOutsideRange = Config.Bind("Placement", "AllowOutsideBuildRange", PlacementRules.DefaultAllowOutsideRange,
            "允许单点自动铺设在机甲范围外排已供料绿模；不改变无人机、拆除或旋转的范围。 / Let single-site placement queue funded prebuilds outside mecha range without changing drone, dismantle, or rotation range.");
        replaceExisting = Config.Bind("Placement", "ReplaceExistingMiners", PlacementRules.DefaultReplaceExistingMiners,
            "仅单点铺设大小矿机：关闭时只补铺；开启后可拆目标群的已建矿机，可能连带拆近端传送带。 / Single-site solid miners: append when off; rebuild the target deposit and allow vanilla removal of related belts when on.");
        layFoundation = Config.Bind("Placement", "LayFoundationForBuried", true,
            "矿点被水或地基掩埋、原版判定缺少地面支撑时，先自动铺透明地基再正常铺设；消耗真实地基物品和沙土，矿脉不会被掩埋。 / Lay transparent foundation over water-buried or foundation-covered deposits before placing. Consumes real foundation items and soil; veins stay minable.");
        foundationType = Config.Bind("Placement", "FoundationBrushType", 7,
            new ConfigDescription("自动铺设使用的地基样式（原版 1–7，7 为无贴花透明样式）。 / Foundation style used automatically (vanilla 1–7; 7 is the undecorated transparent style).",
                new AcceptableValueRange<int>(1, 7)));
        replacePlanet = Config.Bind("PlanetBatch", "ReplaceExisting", false,
            "全星铺设是否允许拆旧重铺，默认关闭。开启后每次重铺需确认，保留接线、在途物流和其他受保护设备。 / Allow confirmed demolition during planet-wide placement. Off by default; connected facilities and active logistics are protected.");
        panel = new NativePanel(censusTypes, solidFilter, StartPlanetBatch, CancelPlanetBatch);
        if (!FoundationWork.FlattenAvailable) Logger.LogWarning("Unrecognized terrain reform signature; automatic foundation is unavailable.");
        patches = new Harmony(Guid);
        try
        {
            NativeReach.Prepare();
        }
        catch (Exception ex) { Logger.LogWarning("Could not prepare the original mining validator: " + ex); }
        try
        {
            var hook = AccessTools.Method(typeof(AutoMinerPlugin), nameof(SuppressRoll));
            foreach (var key in new[] { "_rollLeft", "_rollRight", "_rotate" })
            {
                var getter = AccessTools.PropertyGetter(typeof(VFInput), key);
                if (getter != null) patches.Patch(getter, postfix: new HarmonyMethod(hook));
                else Logger.LogWarning("Missing camera input: " + key);
            }
        }
        catch (Exception ex) { Logger.LogWarning("Camera input filter unavailable: " + ex.Message); }
        try
        {
            var backward = AccessTools.PropertyGetter(typeof(VFInput), "_moveBackward");
            var hook = AccessTools.Method(typeof(AutoMinerPlugin), nameof(SuppressBackward));
            if (backward != null) patches.Patch(backward, postfix: new HarmonyMethod(hook));
        }
        catch (Exception ex) { Logger.LogWarning("Panel movement input filter unavailable: " + ex.Message); }
        try
        {
            var update = AccessTools.Method(typeof(UIGame), "_OnUpdate");
            if (update == null) Logger.LogWarning("Missing UI update; panel Escape handling is unavailable.");
            else patches.Patch(update, prefix: new HarmonyMethod(AccessTools.Method(typeof(AutoMinerPlugin), nameof(HandlePanelEscape))));
        }
        catch (Exception ex) { Logger.LogWarning("Panel Escape handling unavailable: " + ex.Message); }
        Logger.LogInfo($"AutoMiner {Version} ready; build={typeof(AutoMinerPlugin).Assembly.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 8)}; panel={openPanel.Value}, placement={place.Value}, extractor rotation={turn.Value}, small-miner minimum={smallMinimum.Value}, placement validator={(NativeReach.Available ? "private-original" : "unavailable")}, remote queue={allowOutsideRange.Value && NativeReach.Available}, planet-wide range={NativeReach.Available}, replace existing miners={replaceExisting.Value}.");
    }

    private void OnDestroy()
    {
        Stop();
        planetBatch?.Dispose();
        planetBatch = null;
        panel?.Dispose();
        patches?.UnpatchSelf();
        if (instance == this) instance = null;
    }

    private void LateUpdate()
    {
        try
        {
            var capturing = panel.CapturingShortcut && panel.CaptureInput(Application.isFocused && UIMessageBox.activeCount == 0 &&
                PanelContext(UIRoot.instance?.uiGame, out _, out _));
            if (UpdatePlanetBatch(capturing) || capturing || planetBatch != null) return;
            var placeDown = ShortcutInput.Down(place.Value);
            var turnDown = ShortcutInput.Down(turn.Value);
            if (job == null && !placeDown && !turnDown) return;
            if (!Ready(out var player, out var planet))
            {
                Stop();
                return;
            }
            if (job != null)
            {
                if (placeDown || Input.GetKeyDown(KeyCode.Escape) || VFInput._buildConfirm.pressing || VFInput._buildConfirm.onUp)
                {
                    Stop();
                    Notify("已取消矿机搜索，未改动现场。", "Search cancelled. Nothing was changed.");
                }
                else if (job.Tick()) Stop();
                return;
            }
            if (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0) || Input.GetMouseButton(1)) return;
            if (placeDown && ForPlacement(player, out var click))
            {
                var item = LDB.items.Select(player.inhandItemId);
                var desc = click != null && click.handItem?.ID == item?.ID ? click.handPrefabDesc ?? item?.prefabDesc : item?.prefabDesc;
                if (item == null || !item.IsEntity || !item.CanBuild || desc == null || (item.ID == WorldOps.Oil ? !desc.oilMiner :
                    !desc.veinMiner || desc.isVeinCollector != (item.ID == WorldOps.Large))) return;
                if (!NativeReach.Available)
                {
                    Notify("建造校验器未初始化，未铺设设备。请查看 BepInEx 日志。", "The build validator did not initialize. No equipment was queued. See the BepInEx log.");
                    return;
                }
                var cursor = click != null ? CursorSite.Capture(click, planet, item, desc) : null;
                if (!TryPlacementPointer(player, planet, click, out var aim, out var pivot)) return;
                var yaw = click?.yaw ?? BuildingParameters.template.yaw;
                if (cursor != null && !cursor.Matches(pivot, yaw)) cursor = null;
                if (cursor == null && WorldOps.IsSolidMiner(item.ID))
                    cursor = CursorSite.FromPivot(pivot, Maths.SphericalRotation(pivot, yaw), yaw);
                var rules = new PlacementRules(smallMinimum.Value, allowOutsideRange.Value, replaceExisting.Value);
                FoundationWork.ResetWarn();
                if (item.ID == WorldOps.Oil) OilWork.Place(player, planet, click, item, desc, rules, aim, yaw, cursor);
                else
                {
                    job = OreWork.Start(player, planet, click, item, desc, rules, cursor, aim);
                    if (job != null) Notify("正在搜索矿机位置，再按铺设键可取消。", "Searching for miner sites. Press the placement key again to cancel.");
                }
                return;
            }
            if (!turnDown || !CanTurn(player) || !RefreshPointer(player, planet, null, out _)) return;
            var extractor = HoveredExtractor(player, planet);
            if (extractor > 0) OilWork.Turn(player, planet, extractor);
        }
        catch (Exception ex)
        {
            Stop();
            CancelPlanetBatch();
            Logger.LogError(ex);
            Notify("AutoMiner 操作中止，请查看 BepInEx 日志并确认现场。", "AutoMiner stopped. Check the site and BepInEx log.");
        }
    }

    private void Stop()
    {
        var previous = job;
        job = null;
        previous?.Dispose();
    }

    private static bool Ready(out Player player, out PlanetData planet) => LocalGround(out player, out planet) &&
        (VFInput.readyToBuild || UIGame.viewMode == EViewMode.Globe) && !VFInput.onGUI && !VFInput.onGUIOperate &&
        !VFInput.inputing && VFInput.inScreen && Application.isFocused && !UIGridSplit.opened && !UIBlockZone.blocked &&
        UIMessageBox.activeCount == 0;

    private static bool LocalGround(out Player player, out PlanetData planet)
    {
        player = GameMain.mainPlayer;
        planet = GameMain.localPlanet;
        return GameMain.isRunning && !GameMain.isPaused && !GameMain.isFullscreenPaused && !DSPGame.IsMenuDemo &&
            !VFInput.inFullscreenGUI && !VFInput.inCombatScreenGUI && !VFInput.inScreenshotMode &&
            player?.controller?.actionBuild?.model != null && player.controller.cmd.onPlanet && !player.controller.inPickMode &&
            player.controller.cmd.type != ECommand.Creative && player.isAlive && !player.sailing && !player.combatState &&
            planet != null && planet == player.planetData && planet.type != EPlanetType.Gas && planet.loaded && planet.factoryLoaded &&
            planet.factory != null && player.factory == planet.factory && planet.physics?.nearColliderLogic != null &&
            GameMain.data != null && !GameMain.data.guideRunning;
    }

    // Gas giants have no ground; collectors are placed in their orbital space.
    private static bool SpaceContext(out Player player, out PlanetData planet)
    {
        player = GameMain.mainPlayer;
        planet = GameMain.localPlanet;
        return GameMain.isRunning && !GameMain.isPaused && !GameMain.isFullscreenPaused && !DSPGame.IsMenuDemo &&
            !VFInput.inFullscreenGUI && !VFInput.inScreenshotMode &&
            player != null && player.isAlive && planet != null && planet.type == EPlanetType.Gas &&
            planet.loaded && planet.factoryLoaded && planet.factory != null && player.factory == planet.factory &&
            GameMain.data != null && !GameMain.data.guideRunning;
    }

    private static bool BatchWorld(Player player, PlanetData planet) =>
        GameMain.isRunning && !GameMain.isPaused && !GameMain.isFullscreenPaused && !DSPGame.IsMenuDemo &&
        GameMain.localPlanet == planet && planet.loaded && planet.factoryLoaded && planet.factory != null &&
        GameMain.mainPlayer == player && player != null && player.factory == planet.factory &&
        GameMain.data != null && !GameMain.data.guideRunning;

    private static bool GlobeReady(UIGame game, PlanetData planet) => UIGame.viewMode == EViewMode.Globe &&
        game.globemap != null && game.globemap.active && game.globemap.modeReady &&
        game.planetDetail != null && game.planetDetail.planet == planet;

    internal static bool BatchViewReady(EViewMode view, bool globeReady, bool collector) =>
        view == EViewMode.Globe ? globeReady : !collector && view == EViewMode.Normal;

    private static bool PanelContext(UIGame game, out Player player, out PlanetData planet)
    {
        if (!LocalGround(out player, out planet) && !SpaceContext(out player, out planet)) return false;
        return game != null && game.active && game.inited && game.gameData == GameMain.data && !game.inZScreen &&
            !game.hideAllUI0 && !game.hideAllUI1 && !VFInput.inCombatScreenGUI &&
            player.controller?.actionBuild?.blueprintMode == EBlueprintMode.None &&
            (UIGame.viewMode == EViewMode.Normal || UIGame.viewMode == EViewMode.Globe && game.globemap != null && game.globemap.active);
    }

    private static bool BatchContext(UIGame game, bool collector, out Player player, out PlanetData planet) =>
        PanelContext(game, out player, out planet) && (planet.type == EPlanetType.Gas) == collector &&
        !VFInput.inputing && !UIGridSplit.opened &&
        BatchViewReady(UIGame.viewMode, GlobeReady(game, planet), collector);

    private static bool PanelInputAllowed => Application.isFocused && !VFInput.inputing && !UIGridSplit.opened &&
        UIMessageBox.activeCount == 0 && instance?.panel?.CapturingShortcut != true;

    private bool UpdatePlanetBatch(bool capturing)
    {
        var game = UIRoot.instance?.uiGame;
        var visible = PanelContext(game, out _, out var planet);
        var displayed = visible ? planet : null;
        bool collector = displayed?.type == EPlanetType.Gas;
        var eligible = visible && job == null && !capturing && !VFInput.inputing && !UIGridSplit.opened &&
            BatchViewReady(UIGame.viewMode, GlobeReady(game, planet), collector);
        panelPlanet = eligible ? planet : null;
        panelReplace = replacePlanet.Value;
        if (planetBatch != null && !planetBatch.SameWorld()) CancelPlanetBatch();
        if (UIMessageBox.activeCount == 0)
        {
            var confirm = confirmedBatch;
            confirmedBatch = null;
            confirm?.Invoke();
            if (planetBatch != null && eligible && !collector && Application.isFocused && planetBatch.Tick()) FinishPlanetBatch();
        }
        var toggle = visible && !capturing && PanelInputAllowed && ShortcutInput.Down(openPanel.Value);
        Census(displayed);
        panel.Refresh(game, displayed, toggle, eligible, planetBatch != null, panelReplace,
            (planetBatch?.Progress ?? (displayed == summaryPlanet ? batchSummary : default)).At(Localization.CurrentLanguageLCID), censusSolid, censusOil,
            CollectorWork.CanCollect(displayed));
        return toggle;
    }

    // Panel options follow the planet: no oil means no extractor button, and a
    // planet with no solid veins does not offer the large-miner batch.
    private void Census(PlanetData planet)
    {
        if (planet == null || planet == censusPlanet) return;
        censusPlanet = planet;
        censusSolid = censusOil = false;
        censusTypes.Clear();
        solidFilter.Clear();
        var factory = planet.factory;
        if (factory?.veinPool == null) return;
        var end = Math.Min(factory.veinCursor, factory.veinPool.Length);
        for (var id = 1; id < end; ++id)
        {
            var vein = factory.veinPool[id];
            if (vein.id != id || vein.amount <= 0 || vein.type == EVeinType.None || !WorldOps.Visible(planet, vein)) continue;
            if (vein.type == EVeinType.Oil)
            {
                censusOil = true;
                if (!censusTypes.Contains(EVeinType.Oil)) censusTypes.Add(EVeinType.Oil);
            }
            else
            {
                censusSolid = true;
                if (!censusTypes.Contains(vein.type)) censusTypes.Add(vein.type);
            }
            solidFilter.Add(vein.type);
        }
        censusTypes.Sort();
    }

    private void StartPlanetBatch(int mode) => StartPlanetBatch(mode, false);

    private void StartPlanetBatch(int mode, bool approvedReplacement)
    {
        FoundationWork.ResetWarn();
        Note($"batch click: mode={mode}, batch={planetBatch != null}, job={job != null}, box={UIMessageBox.activeCount}, focused={Application.isFocused}, panel={panelPlanet?.id ?? 0}");
        void Refuse(string zh, string en)
        {
            AutoMinerPlugin.Note($"batch refused: {en}");
            Notify(zh, en);
        }

        if (mode == 2)
        {
            var space = UIRoot.instance?.uiGame;
            if (planetBatch != null || job != null) return;
            if (UIMessageBox.activeCount != 0) return;
            if (!Application.isFocused) { Refuse("请先让游戏窗口获得焦点。", "Focus the game window first."); return; }
            if (!BatchContext(space, true, out var gasPlayer, out var gas))
            { Refuse("当前界面不满足批量条件（需要本地气巨的行星视图）。", "Open the globe view of the gas giant first."); return; }
            var plan = CollectorWork.Analyze(gas);
            switch (plan.Status)
            {
                case CollectorWork.Status.NotGas:
                    Refuse("当前星球不是可采集的气态巨星。", "This planet is not a harvestable gas giant.");
                    return;
                case CollectorWork.Status.NoPower:
                    Notify("气巨能量不足，采集器无法工作。", "The gas giant cannot power a collector.");
                    return;
                case CollectorWork.Status.TooMany:
                    Notify($"已有 {plan.Existing} 台轨道采集器，超过 {CollectorWork.Target} 台，未改动。",
                        $"This gas giant already has {plan.Existing} collectors (more than {CollectorWork.Target}); nothing changed.");
                    return;
                case CollectorWork.Status.TooSmall:
                    Notify($"星球太小，赤道上放不下 {CollectorWork.Target} 台轨道采集器。",
                        $"The planet is too small for {CollectorWork.Target} collectors on the equator.");
                    return;
                case CollectorWork.Status.Done:
                    Notify($"该气巨已按格点铺满 {CollectorWork.Target} 台轨道采集器。",
                        $"All {CollectorWork.Target} orbital collectors are already on the grid.");
                    return;
            }
            if (plan.Dismantle.Count == 0)
            {
                RunCollectors(gasPlayer, gas, plan);
                return;
            }
            ShowReplan(gasPlayer, gas, plan);
            return;
        }
        var large = mode == 0;
        var game = UIRoot.instance?.uiGame;
        if (planetBatch != null || job != null) return;
        if (UIMessageBox.activeCount != 0) return;
        if (!Application.isFocused) { Refuse("请先让游戏窗口获得焦点。", "Focus the game window first."); return; }
        if (!BatchContext(game, false, out var player, out var planet))
        { Refuse("请回到当前行星的地面或行星视图，再开始批量铺设。", "Return to the local planet's ground or globe view to start a batch."); return; }
        if (planet != panelPlanet || panelReplace != replacePlanet.Value)
        { Refuse("面板状态已变化，请重新打开批量面板。", "The panel state changed; reopen the batch panel."); return; }
        var item = LDB.items.Select(large ? WorldOps.Large : WorldOps.Oil);
        if (planet != censusPlanet) Census(planet);
        if (large ? !censusSolid : !censusOil)
        {
            Notify(large ? "本星球没有可铺设的固体矿脉。" : "本星球没有可铺设的原油井。",
                large ? "This planet has no solid deposits to mine." : "This planet has no oil seeps.");
            return;
        }
        if (!BatchTargets.HasSelection(solidFilter, large))
        {
            if (large) Refuse("请先选择一种固体矿脉。", "Select at least one solid deposit type first.");
            else Refuse("筛选里没有勾选原油，未开始油井批量。", "Oil is not selected in the vein filter.");
            return;
        }
        if (item?.prefabDesc == null || !item.CanBuild || !item.IsEntity || (large ? !item.prefabDesc.isVeinCollector || !item.prefabDesc.veinMiner : !item.prefabDesc.oilMiner))
        {
            Notify("当前无法建造对应采矿设备。", "The selected mining equipment cannot be built.");
            return;
        }
        if (!NativeReach.Available)
        {
            Notify("建造校验器未初始化，未开始全星铺设。请查看 BepInEx 日志。", "The build validator did not initialize. Planet-wide placement did not start. See the BepInEx log.");
            return;
        }
        var replace = panelReplace;
        if (replace && !approvedReplacement)
        {
            var selection = new HashSet<EVeinType>(solidFilter);
            var target = large ? Local("已选固体矿脉", "selected solid deposits") : Local("原油井", "oil seeps");
            UIMessageBox.Show(Local("确认批量拆旧", "Confirm batch replacement"),
                Local($"将在「{planet.displayName}」重铺{target}，可能拆除符合条件的现有设备。已完成的操作不可撤销。",
                      $"Replace equipment at {target} on {planet.displayName}? Eligible equipment may be dismantled. Completed changes cannot be undone."),
                Local("取消", "Cancel"), Local("确认重铺", "Replace"), UIMessageBox.WARNING, null,
                () => confirmedBatch = () =>
                {
                    if (replacePlanet.Value && GameMain.mainPlayer == player && panelPlanet == planet && selection.SetEquals(solidFilter))
                        StartPlanetBatch(mode, true);
                    else Refuse("批量目标或设置已变化，未执行重铺。", "The target or settings changed; nothing was replaced.");
                });
            return;
        }
        batchSummary = default;
        Note($"planet batch started: planet={planet.id}, view={UIGame.viewMode}, mode={mode}, replace={replace}");
        // Temporary view and input changes pause ticking; changing the actual
        // player, planet or factory cancels the batch rather than retargeting it.
        planetBatch = new PlanetBatch(player, planet, item, large, replace, new List<EVeinType>(solidFilter),
            () => BatchWorld(player, planet));
    }

    // Off-grid collectors cannot be repaired individually; rebuild the ring.
    private void ShowReplan(Player player, PlanetData planet, CollectorWork.Plan plan)
    {
        UIMessageBox.Show(
            Local("重新对齐轨道采集器", "Realign orbital collectors"),
            Local($"该气巨现有 {plan.Existing} 台轨道采集器，其中 {plan.Dismantle.Count} 台不在格点上。\n是否拆掉这些不在格点的采集器，并补铺到 {CollectorWork.Target} 台？\n拆除的设备会退回背包，库存不足的部分会排白模。",
                $"This gas giant has {plan.Existing} collector(s); {plan.Dismantle.Count} are off-grid.\nDismantle the off-grid ones and rebuild to {CollectorWork.Target}?\nRefunds return to the mech; missing stock becomes unfunded prebuilds."),
            Local("返回", "Go back"),
            Local("确认重铺", "Rebuild"),
            UIMessageBox.WARNING,
            null,
            () => ConfirmReplan(player, planet));
    }

    private void ConfirmReplan(Player player, PlanetData planet)
    {
        if (!BatchWorld(player, planet))
        {
            Notify("星球或玩家状态已变化，未执行重铺。", "The planet or player changed; nothing was rebuilt.");
            return;
        }
        RunCollectors(player, planet, CollectorWork.Analyze(planet));
    }

    private void RunCollectors(Player player, PlanetData planet, CollectorWork.Plan plan)
    {
        if (!BatchWorld(player, planet) || plan.IsDone || plan.Missing.Count == 0)
        {
            Notify("没有需要补铺的轨道采集器。", "No orbital collector needs to be queued.");
            return;
        }
        var (built, dismantled, unfunded) = CollectorWork.Execute(player, planet, plan);
        Note($"collectors: planet={planet.id}, existing={plan.Existing}, kept={plan.Kept}, built={built}, dismantled={dismantled}, unfunded={unfunded}, missing={plan.Missing.Count}, aligned={plan.Aligned}");
        var total = plan.Kept + built + unfunded;
        var whiteZh = unfunded > 0 ? $" 其中 {unfunded} 台为白模（待补料）。" : "";
        var whiteEn = unfunded > 0 ? $" {unfunded} unfunded prebuild(s)." : "";
        Notify($"已铺设轨道采集器：新建 {built} 台，拆除 {dismantled} 台，当前 {total}/{(plan.Aligned ? CollectorWork.Target : plan.Kept + plan.Missing.Count)} 台。{whiteZh}",
            $"Orbital collectors: {built} built, {dismantled} dismantled, {total} on the equator.{whiteEn}");
    }

    private void CancelPlanetBatch()
    {
        if (planetBatch == null) return;
        planetBatch.Stop();
        FinishPlanetBatch();
    }

    private void FinishPlanetBatch()
    {
        var previous = planetBatch;
        planetBatch = null;
        batchSummary = previous.Progress;
        summaryPlanet = previous.Planet;
        previous.Dispose();
        Note($"planet batch ended: planet={previous.Planet.id}, {batchSummary.At(Localization.CurrentLanguageLCID)}");
    }

    private static bool ForPlacement(Player player, out BuildTool_Click click)
    {
        var build = player.controller.actionBuild;
        click = build.activeTool as BuildTool_Click;
        if (!WorldOps.IsTool(player.inhandItemId) || build.blueprintMode != EBlueprintMode.None || player.controller.cmd.stage != 0 ||
            (build.templatePreviews != null && build.templatePreviews.Count > 1)) return false;
        if (click != null) return click == build.clickTool && !click.waitForConfirm;
        // The stock globe deliberately closes the ordinary click tool. Our local
        // globe probe reads ground only; it never changes the player's build mode.
        return build.activeTool == null && UIGame.viewMode == EViewMode.Globe &&
            BatchContext(UIRoot.instance?.uiGame, false, out _, out _);
    }

    private static bool CanTurn(Player player)
    {
        var controller = player.controller;
        var build = controller.actionBuild;
        var command = controller.cmd;
        if (build.blueprintMode != EBlueprintMode.None || command.stage != 0 || command.mode < 0) return false;
        var tool = build.activeTool;
        if (tool == build.clickTool && build.clickTool != null) return !build.clickTool.waitForConfirm;
        return (tool == null || tool == build.pathTool || tool == build.inserterTool) &&
            (command.type == ECommand.None || command.type == ECommand.Build || command.type == ECommand.Move || command.type == ECommand.Hand);
    }

    private static bool TryPlacementPointer(Player player, PlanetData planet, BuildTool_Click click,
        out Vector3 aim, out Vector3 pivot)
    {
        aim = pivot = default;
        if (!RefreshPointer(player, planet, click, out var mouseRay)) return false;
        if (click != null && click.cursorValid && CursorSite.HasPoint(click.cursorTarget))
        {
            pivot = click.cursorTarget;
            aim = CursorSite.HasPoint(click.castGroundPos) ? click.castGroundPos : pivot;
            return true;
        }
        const int mask = (1 << (int)Layer.Terrain) | (1 << (int)Layer.Platform) | (1 << (int)Layer.Water);
        if (!Physics.Raycast(mouseRay, out var ground, 800f, mask, QueryTriggerInteraction.Collide) || !CursorSite.HasPoint(ground.point)) return false;
        aim = ground.point;
        pivot = planet.aux.Snap(aim, ground.collider.gameObject.layer != (int)Layer.Platform);
        return CursorSite.HasPoint(pivot);
    }

    private static bool RefreshPointer(Player player, PlanetData planet, BuildTool_Click click, out Ray mouseRay)
    {
        mouseRay = default;
        var camera = GameCamera.main;
        var raycast = player.controller.cmd.raycast;
        if (camera == null || raycast == null || raycast.planet != planet || planet.aux == null) return false;
        raycast.GameTick(); // The key can fall in a rendered frame with no factory tick.
        mouseRay = camera.ScreenPointToRay(Input.mousePosition);
        if (click != null)
        {
            click.mouseRay = mouseRay;
            click.UpdateRaycast();
        }
        else
        {
            var idle = player.controller.actionBuild.noneTool;
            if (idle.active)
            {
                idle.mouseRay = mouseRay;
                idle.UpdateRaycast();
            }
        }
        return true;
    }

    private static int HoveredExtractor(Player player, PlanetData planet)
    {
        if (!CanTurn(player)) return 0;
        var idle = player.controller.actionBuild.noneTool;
        var ray = player.controller.cmd.raycast;
        var id = idle.active && idle.castObjectId != 0 ? idle.castObjectId : ray?.castEntity.id ?? 0;
        return id > 0 && WorldOps.TryObject(planet.factory, id, out var found) && found.Proto == WorldOps.Oil ? id : 0;
    }

    private static void SuppressRoll(MethodBase __originalMethod, ref VFInput.InputValue __result)
    {
        var mod = instance;
        if (mod == null) return;
        // Only swallow a vanilla action when its actual key belongs to the mod's
        // active shortcut. Plain R still rotates a building preview by default.
        var placing = __originalMethod.Name == "get__rollLeft";
        var key = placing ? KeyCode.Q : KeyCode.R;
        var shortcut = placing ? mod.place.Value : mod.turn.Value;
        if (shortcut.MainKey != key || !ShortcutInput.Held(shortcut) || !Ready(out var player, out var planet)) return;
        if (placing ? ForPlacement(player, out _) : HoveredExtractor(player, planet) > 0) __result = default;
    }

    private static void SuppressBackward(ref VFInput.InputValue __result)
    {
        var mod = instance;
        if (mod == null || mod.openPanel.Value.MainKey != KeyCode.S || !PanelInputAllowed ||
            !(VFInput.override_keys is { Length: > 2 }) || !VFInput.override_keys[2].IsNull() ||
            !ShortcutInput.Held(mod.openPanel.Value) || !PanelContext(UIRoot.instance?.uiGame, out _, out _)) return;
        // Preserve plain S, remapped backward controls and other contexts.
        if (ShortcutInput.Held(ShortcutInput.PanelDefault)) __result = default;
    }

    private static void HandlePanelEscape(UIGame __instance)
    {
        var panel = instance?.panel;
        if (panel == null || panel.CapturingShortcut || !VFInput.escape || VFInput.inputing || !Application.isFocused ||
            UIMessageBox.activeCount != 0 || !PanelContext(__instance, out _, out _)) return;
        if (panel.TryEscape()) VFInput.UseEscape();
    }

    internal static string Local(string chinese, string english) =>
        PanelText.UsesChinese(Localization.CurrentLanguageLCID) ? chinese : english;

    internal static void Notify(string chinese, string english) => UIRealtimeTip.Popup(Local(chinese, english));
    internal static void Note(string message) => instance?.Logger.LogInfo(message);

    internal static void Trace(string message)
    {
        if (instance?.details?.Value == true) instance.Logger.LogInfo(message);
    }

    internal static void Warn(string message) => instance?.Logger.LogWarning(message);
}
