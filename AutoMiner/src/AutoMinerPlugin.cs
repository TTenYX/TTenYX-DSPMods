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
[BepInDependency(NebulaPlacement.ModId, BepInDependency.DependencyFlags.SoftDependency)]
public sealed partial class AutoMinerPlugin : BaseUnityPlugin
{
    public const string Guid = "TTenYX.dsp.AutoMiner";
    public const string Version = "0.5.1";
    private static AutoMinerPlugin instance;
    private ConfigEntry<KeyboardShortcut> place, turn, openPanel;
    private ConfigEntry<bool> details, allowOutsideRange, replaceExisting, replacePlanet, layFoundation, denseSmall, restoreBuried, reuseLarge, minerSpeed, fullRate, autoSupply;
    private ConfigEntry<bool> autoCoverGrid;
    private ConfigEntry<int> gridMode;
    private ConfigEntry<int> smallMinimum, maxDepositRows;
    private Harmony patches;
    private OreWork job;
    private readonly OrderedTargetQueue<QueuedMiner> minerQueue = new();
    private GameData queueWorld;
    private PlanetData queuePlanet;
    private PlanetFactory queueFactory;
    private Player queuePlayer;
    private object queueSession;
    private PowerWork powerWork;
    private PlanetData densePanelPlanet;
    private PlanetFactory densePanelFactory;
    private GameData densePanelWorld;
    private Player densePanelPlayer;
    private NativePanel panel;

    // Set by the in-game selftest so the window opens through the normal Refresh
    // path (with rows and button state) instead of a bare Open().
    internal static bool RequestPanelOpen = false;
    private PlanetBatch planetBatch;
    private readonly DepositNavigation navigation = new();
    private DepositRow[] depositRows = Array.Empty<DepositRow>();
    private CollectorCensus collectorCensus = CollectorCensus.Empty;
    private PlanetFactory censusFactory;
    private PlanetData panelPlanet, summaryPlanet, censusPlanet;
    private UIGame sampledPanelUi;
    private BatchScreenSample batchScreen;
    private bool panelReplace, censusSolid, censusOil;
    private readonly HashSet<EVeinType> censusTypes = new();
    private readonly HashSet<EVeinType> scannedTypes = new();
    private int nextCensusFrame;
    private int panelEscapeFrame = -1;
    private readonly HashSet<EVeinType> solidFilter = new();

    private PanelTask batchSummary;
    private Action confirmedBatch;

    internal static ConfigEntry<KeyboardShortcut> PanelKeyEntry => instance?.openPanel;
    internal static ConfigEntry<KeyboardShortcut> PlaceKeyEntry => instance?.place;
    internal static ConfigEntry<KeyboardShortcut> RotateKeyEntry => instance?.turn;

    internal static bool ReplacementEnabled => NebulaCompat.Enabled(NebulaCompat.ReplaceExisting, instance?.replaceExisting);
    internal static bool PlanetBatchReplaceEnabled => NebulaCompat.Enabled(NebulaCompat.PlanetReplace, instance?.replacePlanet);
    internal static bool AllowOutsideRangeEnabled => NebulaCompat.Enabled(NebulaCompat.AllowOutside, instance?.allowOutsideRange);
    internal static bool RestoreBuriedEnabled => NebulaCompat.Enabled(NebulaCompat.RestoreBuried, instance?.restoreBuried);
    internal static ConfigEntry<bool> FoundationEnabledEntry => instance?.layFoundation;
    internal static ConfigEntry<bool> AllowOutsideRangeEntry => instance?.allowOutsideRange;
    internal static ConfigEntry<bool> ReplaceExistingEntry => instance?.replaceExisting;
    internal static ConfigEntry<bool> PlanetReplaceEntry => instance?.replacePlanet;
    internal static ConfigEntry<bool> SearchLogEntry => instance?.details;
    internal static ConfigEntry<int> SmallMinimumEntry => instance?.smallMinimum;
    internal static ConfigEntry<int> MaxDepositRowsEntry => instance?.maxDepositRows;
    internal static ConfigEntry<bool> DenseSmallEntry => instance?.denseSmall;
    internal static ConfigEntry<bool> RestoreBuriedEntry => instance?.restoreBuried;
    internal static ConfigEntry<bool> ReuseLargeEntry => instance?.reuseLarge;
    internal static ConfigEntry<bool> MinerSpeedEntry => instance?.minerSpeed;
    internal static ConfigEntry<bool> AutoSupplyEntry => instance?.autoSupply;
    internal static bool AutoSupplyEnabled => NebulaCompat.Enabled(NebulaCompat.AutoSupply, instance?.autoSupply);
    internal static ConfigEntry<bool> FullRateEntry => instance?.fullRate;
    internal static bool FullRateEnabled => instance?.fullRate?.Value == true;
    internal static bool MinerSpeedEnabled => NebulaPlacement.Active
        ? NebulaCompat.Enabled(NebulaCompat.MinerSpeed, null)
        : (instance?.minerSpeed?.Value ?? true);
    internal static bool ReuseLargeEnabled => NebulaCompat.Enabled(NebulaCompat.ReuseLarge, instance?.reuseLarge);
    internal static ConfigEntry<bool> AutoCoverGridEntry => instance?.autoCoverGrid;
    internal static ConfigEntry<int> GridModeEntry => instance?.gridMode;
    internal static bool AutoCoverGridEnabled => instance?.autoCoverGrid?.Value == true;
    internal static int GridMode => instance?.gridMode?.Value == 1 ? PowerWork.Substation : PowerWork.Tesla;
    internal static bool PowerWorkActive => instance?.powerWork != null;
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
        parts.Add(value.MainKey switch
        {
            KeyCode.Mouse2 => Local("鼠标中键", "Middle mouse"),
            KeyCode.Mouse3 or KeyCode.Mouse4 or KeyCode.Mouse5 or KeyCode.Mouse6 =>
                Local($"鼠标键 {(int)value.MainKey - (int)KeyCode.Mouse0 + 1}", $"Mouse {(int)value.MainKey - (int)KeyCode.Mouse0 + 1}"),
            _ => value.MainKey.ToString()
        });
        return string.Join("+", parts);
    }
    internal static bool FoundationEnabled => instance?.layFoundation?.Value == true && FoundationWork.Available;

    // Every incompatible entry point funnels through this one dialog: exact
    // wording requested by the user, native UIMessageBox style, session-only.
    internal static void ConfirmNebulaFeature(string key, string featureZh, string featureEn, Action onEnabled)
    {
        if (!NebulaPlacement.Active || NebulaCompat.Enabled(key, null)) { onEnabled(); return; }
        var feature = Local(featureZh, featureEn);
        UIMessageBox.Show(Local("联机兼容性提示", "Multiplayer compatibility notice"),
            Local($"当前{feature}功能可能与联机功能兼容性未验证，请谨慎使用",
                $"The \"{featureEn}\" feature may not be verified for multiplayer compatibility. Use it with caution."),
            Local("取消", "Cancel"), Local("仍然启用", "Enable anyway"), UIMessageBox.WARNING, null,
            () =>
            {
                if (instance == null) return;
                instance.confirmedBatch = () =>
                {
                    if (!NebulaPlacement.Active) return;
                    NebulaCompat.Enable(key);
                    onEnabled();
                };
            });
        Note($"multiplayer compatibility prompt: {key}");
    }

    internal static void ToggleAutoSupply()
    {
        if (instance == null) return;
        if (!NebulaPlacement.Active)
        {
            instance.autoSupply.Value = !instance.autoSupply.Value;
            return;
        }
        if (NebulaCompat.Enabled(NebulaCompat.AutoSupply, null))
        {
            NebulaCompat.Disable(NebulaCompat.AutoSupply);
            return;
        }
        ConfirmNebulaFeature(NebulaCompat.AutoSupply, "自动前往待建造矿机", "Go to unfinished miners", () => { });
    }

    private void Awake()
    {
        instance = this;
        place = Config.Bind("Keys", "Place", ShortcutInput.PlaceDefault,
            "手持采矿设备时自动铺设，默认 Alt+Q。 / Place the held mining equipment. Default: Alt+Q.");
        turn = Config.Bind("Keys", "RotateExtractor", ShortcutInput.RotateDefault,
            "旋转光标所指未接线的萃取站（实体、绿模、白模），无需手持；默认 Alt+R。 / Rotate the disconnected extractor under the cursor, built or planned, without holding one. Default: Alt+R.");
        openPanel = Config.Bind("Keys", "OpenPanel", ShortcutInput.PanelDefault,
            "开关批量采矿面板，默认 Ctrl+Q。置顶时此键不关闭。 / Toggle the batch mining window (default Ctrl+Q). Does not close it when pinned.");
        var panelMigrated = Config.Bind("Keys", "CtrlQDefaultMigrated", false,
            "记录旧版 Ctrl+S 默认值是否已迁移。 / Tracks migration from the old Ctrl+S panel default.");
        if (!panelMigrated.Value)
        {
            openPanel.Value = ShortcutInput.MigratePanelDefault(openPanel.Value, place.Value, turn.Value);
            panelMigrated.Value = true;
        }
        var migrate = Config.Bind("Keys", "ShortcutSchemaMigrated", false,
            "旧版默认热键已迁移，请保持原值。 / Tracks migration of old default shortcuts; leave unchanged.");
        if (!migrate.Value)
        {
            place.Value = ShortcutInput.MigrateDefault(place.Value, KeyCode.Q, ShortcutInput.PlaceDefault);
            turn.Value = ShortcutInput.MigrateDefault(turn.Value, KeyCode.R, ShortcutInput.RotateDefault);
            migrate.Value = true;
        }
        var placementMigrated = Config.Bind("Keys", "AltQDefaultMigrated", false,
            "记录旧版鼠标中键默认值是否已迁移。 / Tracks the migration from the old middle-mouse placement default.");
        if (!placementMigrated.Value)
        {
            // If a different action already owns Alt+Q, preserve the player's current binding.
            if (!ShortcutInput.SameChord(turn.Value, ShortcutInput.PlaceDefault) &&
                !ShortcutInput.SameChord(openPanel.Value, ShortcutInput.PlaceDefault))
                place.Value = ShortcutInput.MigrateDefault(place.Value, KeyCode.Mouse2, ShortcutInput.PlaceDefault);
            placementMigrated.Value = true;
        }
        details = Config.Bind("Diagnostics", "Log", true, "记录搜索耗时和原版校验结果。默认开启；面板不再显示这一行，需要时在 cfg 里改为 false。 / Log search timings and native build checks. On by default; adjust this value in the cfg file, it has no panel row.");
        smallMinimum = Config.Bind("Placement", "SmallMinerMinimumVeins", PlacementRules.DefaultSmallMinimum,
            new ConfigDescription("自动铺设时每台小矿机至少要绑定的本群矿点数。 / Minimum target nodes required per automatically placed Mining Machine.",
                new AcceptableValueRange<int>(PlacementRules.MinSmallMinimum, PlacementRules.MaxSmallMinimum)));
        maxDepositRows = Config.Bind("Panel", "MaxDepositRows", BatchPanelLayout.DefaultDepositRows,
            new ConfigDescription("设置批量面板矿簇列表的固定行数容量；不足留空，超出时滚动。 / Fixed row capacity of the deposit list; unused space stays blank and extra rows scroll.",
                new AcceptableValueRange<int>(BatchPanelLayout.MinDepositRows, BatchPanelLayout.MaxDepositRows)));
        denseSmall = Config.Bind("Placement", "DenseSmallMiners", PlacementRules.DefaultDenseSmallMiners,
            "为单点小矿机搜索更多位置并尝试局部重排；会花更久。 / Search more poses and repack ordinary miners when targeting one deposit; takes longer.");
        restoreBuried = Config.Bind("Placement", "RestoreBuriedVeins", PlacementRules.DefaultRestoreBuried,
            "单点铺矿时恢复目标矿簇中符合条件的掩埋固体矿脉，不主动掩埋矿点。 / Restore eligible buried solid veins in the selected deposit without burying any veins.");
        allowOutsideRange = Config.Bind("Placement", "AllowOutsideBuildRange", PlacementRules.DefaultAllowOutsideRange,
            "允许单点自动铺设在机甲范围外排已供料绿模；不改变无人机、拆除或旋转的范围。 / Let single-site placement queue funded prebuilds outside mecha range without changing drone, dismantle, or rotation range.");
        replaceExisting = Config.Bind("Placement", "ReplaceExistingMiners", PlacementRules.DefaultReplaceExistingMiners,
            "仅单点铺设大小矿机：关闭时只补铺；开启后可拆目标群的已建矿机，可能连带拆近端传送带。 / Single-site solid miners: append when off; rebuild the target deposit and allow vanilla removal of related belts when on.");
        layFoundation = Config.Bind("Placement", "LayFoundationForBuried", true,
            "缺少地面支撑时，沿用原版地形改造工具的样式和颜色先铺地基。消耗地基和沙土，不掩埋矿脉。 / Lay foundation using the vanilla terrain tool's style and color when ground support is missing. Consumes foundation and soil without burying veins.");
        replacePlanet = Config.Bind("PlanetBatch", "ReplaceExisting", false,
            "全星铺设是否允许拆旧重铺，默认关闭。开启后每次重铺需确认，保留接线、在途物流和其他受保护设备。 / Allow confirmed demolition during planet-wide placement. Off by default; connected facilities and active logistics are protected.");
        reuseLarge = Config.Bind("Placement", "LargeMinerReuse", PlacementRules.DefaultReuseLarge,
            "仅在找到通过原版检查的双机方案时铺设。先比总绑定点次，同分比共享矿点。目标簇的孤立单台可能重排，勾选本身不拆除。 / Place only buildable pairs, maximizing total bindings, then shared veins. Eligible isolated single miners may be replaced when placing, not when toggling.");
        autoSupply = Config.Bind("Placement", "AutoSupplyPendingMiners", false,
            "自动搜索当前星球的未供料采矿虚影，从机甲背包、储物箱、制造台、传送带与物流塔补料，并自动飞向已供料的虚影。只补料不秒建；白模不计入铺设算法。 / "
            + "Supplies unfunded mining prebuilds from the mecha, storage, assemblers, belts and stations, then flies to funded ones. Never instant-builds; white ghosts stay out of the placement algorithm.");
        fullRate = Config.Bind("Display", "FullTheoreticalRate", false,
            "矿簇列表和采集器列表的理论产量显示完整数字，不使用 K/M/G 缩写。 / Show the complete theoretical output instead of K/M/G abbreviations.");
        minerSpeed = Config.Bind("Placement", "LargeMinerSpeed300", true,
            "星球范围内的大矿机按 300% 速度运行（耗电按原版公式变为 9 倍）；关闭后本模组调整过的大矿机恢复原版 100%。手摆的与以前版本排的同样生效。 / Run every advanced miner on the planet at 300% speed (nine times the vanilla energy). Turning the option off restores the miners this mod raised to 100%, including hand-built and previously placed ones.");
        autoCoverGrid = Config.Bind("Placement", "AutoCoverGrid", true,
            "单点、批量或密铺提交后，给本轮矿簇的全部落地采矿建筑补电并接入最近的现有电网；全星并网由面板的「补齐电网」按钮单独触发。 / After single, batch or dense placement, cover the touched deposits and connect them to the nearest existing grid. Planet-wide merging is the separate Complete grid button.");
        gridMode = Config.Bind("Placement", "GridSupplyMode", 0,
            new ConfigDescription("矿簇补电的电力节点：0 = A 电力感应塔（默认），1 = B 卫星配电站；覆盖与桥接都用同一种。 / Power node used for deposit coverage: 0 = A Tesla Tower (default), 1 = B Satellite Substation; also used for bridging.",
                new AcceptableValueList<int>(0, 1)));
        panel = new NativePanel(censusTypes, solidFilter, StartPlanetBatch, StopPanelTask, ToggleDensePanel, ToggleDepositNavigation, navigation.IsActive, StartPowerCoverage);
        if (!FoundationWork.FlattenAvailable) Logger.LogWarning("Unrecognized terrain reform signature; automatic foundation is unavailable.");
        patches = new Harmony(Guid);
        NebulaPlacement.Initialize(patches);
        NebulaCompat.Reset();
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
        HudNotice.Clear();
        planetBatch?.Dispose();
        planetBatch = null;
        powerWork?.Dispose();
        powerWork = null;
        panel?.Dispose();
        navigation.Dispose();
        NebulaCompat.Reset();
        NebulaPlacement.Reset();
        patches?.UnpatchSelf();
        if (instance == this) instance = null;
    }

    private void LateUpdate()
    {
        try
        {
            HudNotice.Tick();
            if (NebulaPlacement.Tick()) HandleNebulaSessionChange();
            try
            {
                if (!NebulaPlacement.Active || MinerSpeedEnabled) MinerSpeed.Tick(GameMain.localPlanet?.factory);
            }
            catch (Exception ex) { Logger.LogWarning("Miner speed follow-up skipped: " + ex.Message); }
            navigation.Tick();
            try { PrebuildSupply.Tick(GameMain.mainPlayer, GameMain.localPlanet, job != null || QueueActive || planetBatch != null || powerWork != null || densePanelPlanet != null); }
            catch (Exception ex) { Logger.LogWarning("prebuild supply skipped: " + ex.Message); }
            var capturing = panel.CapturingShortcut && panel.CaptureInput(PanelControlsAvailable(UIRoot.instance?.uiGame));
            var panelToggled = UpdatePlanetBatch(capturing);
            if (densePanelPlanet != null)
            {
                TickDensePanel(capturing);
                return;
            }
            // Mining queue work is detached from the panel, camera and held tool.
            // It pauses inside TickMiningQueue for pause/overlay/unfocused states.
            TickMiningQueue();
            if (panelToggled || capturing || planetBatch != null) return;
            if (powerWork != null && !QueueActive) return;
            var placeDown = ShortcutInput.Down(place.Value);
            var turnDown = ShortcutInput.Down(turn.Value);
            var mouseDown = Input.GetMouseButton(0) || Input.GetMouseButtonUp(0) || Input.GetMouseButton(1);
            if (placeDown && !mouseDown && Ready(out var player, out var planet) && ForPlacement(player, out var click))
            {
                if (TryQueueMinerPlacement(player, planet, click)) return;
            }
            if (!mouseDown && turnDown) TryTurn();
        }
        catch (Exception ex)
        {
            Stop();
            CancelPlanetBatch();
            powerWork?.Dispose();
            powerWork = null;
            Logger.LogError(ex);
            Notify("AutoMiner 操作中止，请查看 BepInEx 日志并确认现场。", "AutoMiner stopped. Check the site and BepInEx log.");
        }
    }

    private void CancelSearch(string reason)
    {
        Trace("miner search cancelled: " + reason);
        Stop();
        Notify("已取消矿机搜索，未改动现场。", "Search cancelled. Nothing was changed.");
    }

    private void Stop()
    {
        var previous = job;
        job = null;
        var hadQueue = minerQueue.Active;
        densePanelPlanet = null;
        densePanelFactory = null;
        densePanelWorld = null;
        densePanelPlayer = null;
        var handled = DisposeMinerQueueJobs(previous);
        if (previous != null && !handled)
            try { previous.Dispose(); } catch { }
        if (hadQueue && powerWork != null)
        {
            var work = powerWork;
            powerWork = null;
            try { work.Dispose(); } catch { }
        }
    }

    // A Nebula session change owns the old request queue; never resume its
    // targets after reconnect or fall back into single-player logic mid-task.
    private void HandleNebulaSessionChange()
    {
        NebulaCompat.Reset();
        var hadTask = minerQueue.Active || planetBatch != null || powerWork != null || job != null || densePanelPlanet != null;
        if (minerQueue.Active) ClearMiningQueueOnWorldChange();
        if (densePanelPlanet != null || job != null) Stop();
        if (planetBatch != null) CancelPlanetBatch();
        if (powerWork != null) CancelPowerWork();
        confirmedBatch = null;
        if (hadTask)
            Notify("联机会话已变化，当前任务已停止。请检查现场后重新开始。",
                "Multiplayer session changed. Current tasks stopped; check the site before restarting.");
    }

    private bool SameDenseWorld() => GameMain.data == densePanelWorld && GameMain.localPlanet == densePanelPlanet &&
        densePanelPlanet != null && densePanelPlanet.factory == densePanelFactory && GameMain.mainPlayer == densePanelPlayer;

    private void TickDensePanel(bool capturing)
    {
        if (!SameDenseWorld())
        {
            Trace("dense panel search ended: save, planet, factory or player changed");
            Stop();
            return;
        }
        // A temporary input/tool restriction is a wait, never a call to OreWork.Tick
        // with a false Current predicate (which would finish the task).
        if (!capturing && !VFInput.inputing && job.Current && job.Tick())
        {
            var finished = job;
            var densePlanet = densePanelPlanet;
            var densePlayer = densePanelPlayer;
            Stop();
            AfterMiningJob(finished, densePlayer, densePlanet);
        }
    }

    private void ToggleDensePanel()
    {
        if (densePanelPlanet != null) { CancelSearch("dense panel button"); return; }
        if (NebulaPlacement.Active && !NebulaCompat.Allowed(NebulaCompat.DensePanel))
        {
            NebulaCompat.ToggleAction(NebulaCompat.DensePanel, "密铺当前采矿机", "Dense-place miners", ToggleDensePanel);
            return;
        }
        if (!NebulaPlacement.MayStart()) return;
        if (job != null || QueueActive || planetBatch != null || powerWork != null) return;
        if (!BatchContext(UIRoot.instance?.uiGame, false, out var player, out var planet) || planet != panelPlanet ||
            !DensePlayerReady(player, planet) || !CursorSite.HasPoint(player.position))
        {
            Notify("请在本地固体星球地表使用密铺。", "Use dense placement on the surface of a local solid planet.");
            return;
        }
        var item = LDB.items.Select(WorldOps.Small);
        if (item?.prefabDesc == null || !item.IsEntity || !item.CanBuild || !item.prefabDesc.veinMiner || !NativeReach.Available)
        {
            Notify("当前无法铺设小矿机。", "Mining Machines cannot be placed right now.");
            return;
        }
        var factory = planet.factory;
        var world = GameMain.data;
        var rules = new PlacementRules(smallMinimum.Value, AllowOutsideRangeEnabled, replaceExistingMiners: false,
            denseSmallMiners: true, restoreBuried: RestoreBuriedEnabled);
        FoundationWork.ResetWarn();
        job = OreWork.StartNearestDense(player, planet, item, rules, () => GameMain.data == world && planet.factory == factory &&
            DensePlayerReady(player, planet) && BatchWorld(player, planet) &&
            BatchCanOperate(UIRoot.instance?.uiGame), unverified: true);
        if (job == null) return;
        densePanelPlanet = planet;
        densePanelFactory = factory;
        densePanelWorld = world;
        densePanelPlayer = player;
        Note($"dense panel search started: planet={planet.id}, nearest to mecha");
        Notify("正在密铺最近的矿簇。只能点击「取消密铺」取消。", "Planning dense placement at the nearest deposit. Click Cancel dense placement to stop.");
    }

    private static bool DensePlayerReady(Player player, PlanetData planet) => player.planetData == planet && !player.sailing &&
        !player.combatState && player.controller != null && !player.controller.inPickMode && player.controller.cmd.type != ECommand.Creative &&
        player.controller.actionBuild?.blueprintMode == EBlueprintMode.None;

    private static bool Ready(out Player player, out PlanetData planet) => LocalGround(out player, out planet) &&
        (VFInput.readyToBuild || UIGame.viewMode == EViewMode.Globe) && PointerAvailable;

    private static bool PointerAvailable => !VFInput.onGUI && !VFInput.onGUIOperate && !VFInput.inputing &&
        VFInput.inScreen && Application.isFocused && !UIGridSplit.opened && !UIBlockZone.blocked && UIMessageBox.activeCount == 0;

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

    private static bool BatchWorld(Player player, PlanetData planet) =>
        GameMain.isRunning && !GameMain.isPaused && !GameMain.isFullscreenPaused && !DSPGame.IsMenuDemo &&
        planet != null && GameMain.localPlanet == planet && planet.loaded && planet.factoryLoaded && planet.factory != null &&
        GameMain.mainPlayer == player && player != null && player.isAlive && player.factory == planet.factory &&
        GameMain.data != null && !GameMain.data.guideRunning;

    // Single-site rotation can use the current globe pointer. Planet-wide
    // placement reads the factory and has no camera-animation dependency.
    private static bool GlobeReady(UIGame game, PlanetData planet) => UIGame.viewMode == EViewMode.Globe &&
        game != null && game.globemap != null && game.globemap.active && game.globemap.modeReady &&
        game.planetDetail != null && game.planetDetail.planet == planet;

    // Only overlays that really stop the world or detach the camera block a batch.
    // Informational windows (tech tree, dashboard, mecha lab) leave the factory
    // running, so research no longer refuses placement.
    internal static string OverlayBlocker(bool paused, bool fullscreenPaused, bool escMenu, bool screenshot,
        bool milkyWay, bool starMap, bool dysonEditor, bool zScreen)
    {
        if (paused) return "paused";
        if (fullscreenPaused) return "fullscreen-paused";
        if (escMenu) return "esc-menu";
        if (screenshot) return "screenshot-tool";
        if (milkyWay) return "milky-way";
        if (starMap) return "star-map";
        if (dysonEditor) return "dyson-editor";
        if (zScreen) return "z-screen";
        return null;
    }

    private static bool BatchOverlayOpen(UIGame game) => game == null || !game.active || !game.inited || game.gameData != GameMain.data ||
        OverlayBlocker(GameMain.isPaused, GameMain.isFullscreenPaused, game.escMenu?.active == true,
            game.screenshotTool?.active == true, DSPGame.milkyWayLogic?.running == true, game.starmap?.active == true,
            game.dysonEditor?.active == true, game.inZScreen || game.zScreen?.active == true) != null;

    private static bool BatchCanOperate(UIGame game) => Application.isFocused && UIMessageBox.activeCount == 0 &&
        !UIGridSplit.opened && !BatchOverlayOpen(game);

    private static bool BatchContext(UIGame game, bool collector, out Player player, out PlanetData planet)
    {
        player = GameMain.mainPlayer;
        planet = GameMain.localPlanet;
        var build = player?.controller?.actionBuild;
        return BatchCanOperate(game) && BatchWorld(player, planet) && (planet.type == EPlanetType.Gas) == collector &&
            build != null && (collector || build.model != null && planet.physics?.nearColliderLogic != null);
    }

    private static PlanetData PanelDisplayPlanet()
    {
        var planet = GameMain.localPlanet;
        return planet != null && planet.loaded && planet.factoryLoaded && planet.factory != null ? planet : null;
    }

    // Browsing or building changes what the panel may do, not whether the windows are open.
    // Native fullscreen/modal screens keep first use of Escape.
    private static bool PanelControlsAvailable(UIGame game) => GameMain.isRunning && !DSPGame.IsMenuDemo &&
        game != null && game.inited && game.active && game.gameData == GameMain.data && !game.inZScreen &&
        !game.hideAllUI0 && !game.hideAllUI1 && game.starmap?.active != true && !VFInput.inFullscreenGUI &&
        !VFInput.inCombatScreenGUI && !VFInput.inScreenshotMode && !UIGridSplit.opened &&
        Application.isFocused && UIMessageBox.activeCount == 0;

    private static bool PanelInputAllowed => Application.isFocused && !VFInput.inputing && !UIGridSplit.opened &&
        UIMessageBox.activeCount == 0 && instance?.panel?.CapturingShortcut != true;

    private bool UpdatePlanetBatch(bool capturing)
    {
        var game = UIRoot.instance?.uiGame;
        var displayed = PanelDisplayPlanet();
        if (planetBatch != null && !planetBatch.SameWorld()) CancelPlanetBatch();
        if (confirmedBatch != null && UIMessageBox.activeCount == 0)
        {
            var confirm = confirmedBatch;
            confirmedBatch = null;
            confirm();
        }
        if (powerWork != null)
        {
            if (powerWork.IsCurrent && !capturing && !VFInput.inputing && UIMessageBox.activeCount == 0 &&
                panelEscapeFrame != Time.frameCount && Input.GetKeyDown(KeyCode.Escape) && !panel.IsOpen && !powerWork.AwaitingConfirmation)
            {
                if (QueueActive) StopMiningQueue("escape cancel power");
                else CancelPowerWork();
            }
            else if (powerWork.IsCurrent && powerWork.AwaitingConfirmation)
            {
                if (BatchCanOperate(game) && powerWork.TakeConfirmationPrompt()) ShowPowerConfirm(powerWork);
            }
            else if (powerWork.Tick())
            {
                FinishPowerWork();
            }
        }
        // Validate live input/overlays only while a batch is actually doing work.
        if (planetBatch != null && BatchCanOperate(game) && planetBatch.Tick()) FinishPlanetBatch();
        var panelKey = openPanel.Value;
        var toggle = RequestPanelOpen || ((displayed != null || panel.IsOpen) && !panel.Pinned && !capturing && PanelInputAllowed &&
            (!ShortcutInput.IsMouse(panelKey.MainKey) || !VFInput.onGUI && !VFInput.onGUIOperate) &&
            ShortcutInput.Down(panelKey) && PanelControlsAvailable(game));
        if (panel.IsOpen || toggle)
        {
            var now = Time.unscaledTime;
            if (batchScreen.Due(now, toggle || sampledPanelUi != game || panelPlanet != displayed))
            {
                sampledPanelUi = game;
                batchScreen.Set(now, BatchOverlayOpen(game));
            }
            if (displayed != null) Census(displayed, toggle && !panel.IsOpen);
        }
        panelPlanet = displayed;
        panelReplace = PlanetBatchReplaceEnabled;
        var currentCensus = displayed != null && displayed == censusPlanet && displayed.factory == censusFactory;
        var task = QueueActive ? QueuePanelTask() :
            powerWork != null ? powerWork.Progress : planetBatch != null ?
            new PanelTask(planetBatch.WaitingServer
                ? new PanelMessage("等待服务器确认本簇…", "Waiting for server confirmation…")
                : planetBatch.Progress, true, planetBatch.Processed, planetBatch.TargetCount) :
            displayed == summaryPlanet && job == null ? batchSummary : default;
        panel.Refresh(game, displayed, toggle, displayed != null && !batchScreen.Blocked, task, panelReplace,
            censusSolid, censusOil,
            CollectorWork.CanCollect(displayed), currentCensus ? depositRows : Array.Empty<DepositRow>(),
            currentCensus ? collectorCensus : CollectorCensus.Empty, maxDepositRows.Value,
            job != null || QueueActive || powerWork != null, densePanelPlanet != null);
        return toggle;
    }

    // Panel options follow the planet: no oil means no extractor button, and a
    // planet with no solid veins does not offer the large-miner batch.
    private void Census(PlanetData planet, bool force = false)
    {
        if (planet == null) return;
        var changed = planet != censusPlanet || planet.factory != censusFactory;
        if (!changed && !force && Time.frameCount < nextCensusFrame) return;
        nextCensusFrame = Time.frameCount + 180;
        censusPlanet = planet;
        scannedTypes.Clear();
        var factory = censusFactory = planet.factory;
        var isGas = planet.type == EPlanetType.Gas;
        var miningSpeed = GameMain.history?.miningSpeedScale ?? 1f;
        collectorCensus = isGas ? CollectorCensus.Read(planet, miningSpeed, CollectorWork.IsCollector) : CollectorCensus.Empty;
        depositRows = !isGas && factory != null ? DepositCensus.Read(factory, miningSpeed, scannedTypes) : Array.Empty<DepositRow>();
        // Physically buried clusters still belong in the list, but do not turn
        // a stock batch into a recovery operation.
        censusOil = scannedTypes.Contains(EVeinType.Oil);
        censusSolid = scannedTypes.Count > (censusOil ? 1 : 0);
        foreach (var row in depositRows) scannedTypes.Add(row.Type);
        MineralFilter.Reconcile(censusTypes, solidFilter, scannedTypes, changed);
    }

    private void ToggleDepositNavigation(PlanetData planet, DepositRow row)
    {
        if (planet == null || planet != GameMain.localPlanet || planet != panelPlanet || planet.factory != censusFactory) return;
        if (navigation.IsActive(planet, row.Type, row.Group))
        {
            navigation.Toggle(planet, row.Type, row.Group, row.Position);
            return;
        }
        // Never start a route from a recycled or depleted list entry.
        Census(planet, true);
        foreach (var current in depositRows)
        {
            if (current.Type != row.Type || current.Group != row.Group) continue;
            if (navigation.Toggle(planet, current.Type, current.Group, current.Position)) Note($"deposit navigation started: planet={planet.id}, type={current.Type}, group={current.Group}");
            return;
        }
        Notify("这处矿簇已不可用。", "This deposit is no longer available.");
    }

    private void StartPlanetBatch(int mode) => StartPlanetBatch(mode, false);

    private void StartPlanetBatch(int mode, bool approvedReplacement)
    {
        Note($"batch click: mode={mode}, view={UIGame.viewMode}, batch={planetBatch != null}, job={job != null}, box={UIMessageBox.activeCount}, focused={Application.isFocused}, panel={panelPlanet?.id ?? 0}");
        void Refuse(string zh, string en)
        {
            AutoMinerPlugin.Note($"batch refused: {en}");
            Notify(zh, en);
        }

        if (!NebulaPlacement.MayStart()) return;
        if (NebulaPlacement.Active && mode != 0)
        {
            var key = mode == 2 ? NebulaCompat.Collectors : NebulaCompat.Oil;
            if (!NebulaCompat.Allowed(key))
            {
                var zh = mode == 2 ? "轨道采集器" : "油井放置与旋转";
                var en = mode == 2 ? "Orbital collectors" : "Oil extractor placement and rotation";
                var copy = mode;
                NebulaCompat.ToggleAction(key, zh, en, () => StartPlanetBatch(copy, approvedReplacement));
                return;
            }
        }
        if (planetBatch != null || job != null || QueueActive || powerWork != null)
        { Refuse("已有铺设任务，请等当前任务结束。", "Another placement task is already running."); return; }
        var game = UIRoot.instance?.uiGame;
        if (BatchOverlayOpen(game))
        {
            var blocker = game == null ? "no-ui" : OverlayBlocker(GameMain.isPaused, GameMain.isFullscreenPaused,
                game.escMenu?.active == true, game.screenshotTool?.active == true, DSPGame.milkyWayLogic?.running == true,
                game.starmap?.active == true, game.dysonEditor?.active == true,
                game.inZScreen || game.zScreen?.active == true) ?? "ui-inactive";
            Note($"batch refused: overlay={blocker}");
            Refuse("请退出全屏界面后再批量铺设。", "Close the fullscreen interface before batch placement.");
            return;
        }
        if (UIMessageBox.activeCount != 0 || UIGridSplit.opened) return;
        if (!Application.isFocused) { Refuse("请先让游戏窗口获得焦点。", "Focus the game window first."); return; }
        FoundationWork.ResetWarn();
        if (mode == 2)
        {
            if (!BatchContext(game, true, out var gasPlayer, out var gas))
            { Refuse("请靠近本地气态巨星，等待星球加载后再试。", "Approach the local gas giant and let it load before trying again."); return; }
            if (gas != panelPlanet)
            { Refuse("面板目标已变化，请重新打开批量面板。", "The panel target changed; reopen the batch window."); return; }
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
        if (!BatchContext(game, false, out var player, out var planet))
        { Refuse("本地行星或工厂尚未就绪。", "The local planet or its factory is not ready."); return; }
        if (planet != panelPlanet || panelReplace != PlanetBatchReplaceEnabled)
        { Refuse("面板状态已变化，请重新打开批量面板。", "The panel state changed; reopen the batch panel."); return; }
        var item = LDB.items.Select(large ? WorldOps.Large : WorldOps.Oil);
        Census(planet, true);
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
        var pair = large && ReuseLargeEnabled;
        if ((pair || replace) && !approvedReplacement)
        {
            var selection = new HashSet<EVeinType>(solidFilter);
            var target = large ? Local("已选固体矿脉", "selected solid deposits") : Local("原油井", "oil seeps");
            var title = pair ? Local("确认双机铺设", "Confirm pair placement") : Local("确认批量拆旧", "Confirm batch replacement");
            var prompt = pair
                ? Local($"将在「{planet.displayName}」为已选矿簇搜索双机。\n只有合法双机通过预验后，才会替换符合条件的孤立大矿机。\n已完成的拆除不可撤销。",
                    $"Search for two miners at each selected deposit on {planet.displayName}? An isolated advanced miner will be replaced only after a buildable pair passes preflight. Completed removals cannot be undone.")
                : Local($"将在「{planet.displayName}」重铺{target}，可能拆除符合条件的现有设备。已完成的操作不可撤销。",
                    $"Replace equipment at {target} on {planet.displayName}? Eligible equipment may be dismantled. Completed changes cannot be undone.");
            UIMessageBox.Show(title, prompt, Local("取消", "Cancel"),
                pair ? Local("确认铺设", "Place pairs") : Local("确认重铺", "Replace"), UIMessageBox.WARNING, null,
                () => confirmedBatch = () =>
                {
                    if (PlanetBatchReplaceEnabled == replace && (!large || ReuseLargeEnabled == pair) && GameMain.mainPlayer == player &&
                        panelPlanet == planet && selection.SetEquals(solidFilter)) StartPlanetBatch(mode, true);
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
            () => confirmedBatch = () => ConfirmReplan(player, planet));
    }

    private void ConfirmReplan(Player player, PlanetData planet)
    {
        if (!BatchContext(UIRoot.instance?.uiGame, true, out var currentPlayer, out var currentPlanet) ||
            currentPlayer != player || currentPlanet != planet)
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
        Census(planet, true);
        Note($"collectors: planet={planet.id}, view={UIGame.viewMode}, existing={plan.Existing}, kept={plan.Kept}, built={built}, dismantled={dismantled}, unfunded={unfunded}, missing={plan.Missing.Count}, aligned={plan.Aligned}");
        var total = plan.Kept + built + unfunded;
        var whiteZh = unfunded > 0 ? $" 其中 {unfunded} 台为白模（待补料）。" : "";
        var whiteEn = unfunded > 0 ? $" {unfunded} unfunded prebuild(s)." : "";
        Notify($"已铺设轨道采集器：新建 {built} 台，拆除 {dismantled} 台，当前 {total}/{(plan.Aligned ? CollectorWork.Target : plan.Kept + plan.Missing.Count)} 台。{whiteZh}",
            $"Orbital collectors: {built} built, {dismantled} dismantled, {total} on the equator.{whiteEn}");
    }

    private void StopPanelTask()
    {
        if (QueueActive)
        {
            StopMiningQueue("panel button");
            return;
        }
        if (powerWork != null) CancelPowerWork();
        else CancelPlanetBatch();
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
        batchSummary = new PanelTask(previous.Progress);
        summaryPlanet = previous.Planet;
        var touched = previous.ShouldCover ? previous.TouchedVeins : null;
        previous.Dispose();
        nextCensusFrame = 0;
        Note($"planet batch ended: planet={previous.Planet.id}, {previous.Progress.At(Localization.CurrentLanguageLCID)}");
        if (touched != null) RequestAutoCover(GameMain.mainPlayer, previous.Planet, touched);
    }

    // Called after a single-site or dense OreWork finishes. Only a round that
    // really queued a miner asks for coverage; cancelled/blocked search did not
    // change the deposit and must not spend power-node stock.
    private void AfterMiningJob(OreWork finished, Player player, PlanetData planet)
    {
        if (finished == null || finished.FinalOutcome != BatchResult.Placed) return;
        var seeds = new HashSet<int>(finished.TargetVeinIds);
        if (seeds.Count > 0) RequestAutoCover(player, planet, seeds);
    }

    private void RequestAutoCover(Player player, PlanetData planet, HashSet<int> seeds)
    {
        if (!AutoCoverGridEnabled || seeds == null || seeds.Count == 0) return;
        if (NebulaPlacement.Active && (NebulaPlacement.Halted || NebulaPlacement.Waiting))
        {
            Note("auto grid coverage skipped: Nebula is waiting or halted");
            return;
        }
        if (player == null || planet?.factory == null || GameMain.mainPlayer != player || GameMain.localPlanet != planet) return;
        if (powerWork != null || job != null || planetBatch != null || densePanelPlanet != null)
        {
            Note("auto grid coverage skipped: another job is active");
            return;
        }
        try
        {
            powerWork = new PowerWork(player, planet, GridMode, false, seeds,
                () => BatchWorld(player, planet) && BatchCanOperate(UIRoot.instance?.uiGame));
            Note($"auto grid coverage started: planet={planet.id}, seeds={seeds.Count}, node={GridMode}");
        }
        catch (Exception ex)
        {
            Logger.LogWarning("auto grid coverage not started: " + ex);
        }
    }

    private void StartPowerCoverage()
    {
        if (!NebulaPlacement.MayStart()) return;
        if (powerWork != null || planetBatch != null || job != null || QueueActive || densePanelPlanet != null)
        {
            Notify("已有任务在运行，稍后再补齐电网。", "Another job is running; try Complete grid again later.");
            return;
        }
        var game = UIRoot.instance?.uiGame;
        if (game == null || game.escMenu?.active == true || game.starmap?.active == true || game.dysonEditor?.active == true ||
            UIMessageBox.activeCount != 0 || GameMain.isPaused || GameMain.isFullscreenPaused || !Application.isFocused ||
            !BatchContext(game, false, out var player, out var planet))
        {
            Note("complete grid refused: context unavailable");
            Notify("请在本地固体星球地表使用「补齐电网」。", "Use Complete grid on the surface of the local solid planet.");
            return;
        }
        try
        {
            powerWork = new PowerWork(player, planet, GridMode, true, null,
                () => BatchWorld(player, planet) && BatchCanOperate(UIRoot.instance?.uiGame));
            Note($"complete grid started: planet={planet.id}, node={GridMode}");
        }
        catch (Exception ex)
        {
            Logger.LogWarning("complete grid not started: " + ex);
            Notify("无法开始补齐电网，详情见 BepInEx 日志。", "Could not start Complete grid. See the BepInEx log.");
        }
    }

    private void ShowPowerConfirm(PowerWork work)
    {
        var title = Local("确认补齐电网", "Confirm Complete grid");
        var prompt = PanelText.UsesChinese(Localization.CurrentLanguageLCID) ? work.ConfirmationZh() : work.ConfirmationEn();
        UIMessageBox.Show(title, prompt, Local("取消", "Cancel"), Local("确认补齐", "Confirm"), UIMessageBox.WARNING,
            () => { if (powerWork == work) CancelPowerWork(); },
            () => { if (powerWork == work) work.Confirm(); });
        Note("complete grid: estimate confirmation shown");
    }

    private void FinishPowerWork()
    {
        var previous = powerWork;
        powerWork = null;
        if (previous == null) return;
        var halted = previous.ServerHalted;
        if (!string.IsNullOrEmpty(previous.SummaryZh))
        {
            batchSummary = new PanelTask(new PanelMessage(previous.SummaryZh, previous.SummaryEn), grid: true, heading: previous.ResultHeading);
            summaryPlanet = previous.Planet;
            if (!panel.IsOpen) Notify(previous.SummaryZh, previous.SummaryEn);
        }
        previous.Dispose();
        if (halted)
        {
            if (QueueActive) HaltMiningQueue(null);
            else Notify("联机补电回播未确认，已停止补电。请检查现场并重新连接。",
                "Server confirmation failed; grid work stopped. Check the site and reconnect.");
        }
    }

    private void CancelPowerWork()
    {
        var previous = powerWork;
        powerWork = null;
        if (previous == null) return;
        var count = previous.CommittedSites;
        previous.Dispose();
        var status = new PanelMessage($"已停止补电 · 本轮已排 {count} 个节点，保留已排建筑。",
            $"Grid work stopped · {count} node(s) queued this round. Existing orders kept.");
        batchSummary = new PanelTask(status, grid: true, heading: previous.ResultHeading);
        summaryPlanet = previous.Planet;
        Note($"grid work cancelled by player: committed={count}");
        if (!panel.IsOpen) Notify(status.Chinese, status.English);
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

    private static bool TurnContext(out Player player, out PlanetData planet)
    {
        if (!LocalGround(out player, out planet) || !PointerAvailable) return false;
        var build = player.controller.actionBuild;
        if (!TurnViewAllowed(UIGame.viewMode, build.blueprintMode) ||
            UIGame.viewMode == EViewMode.Globe && !GlobeReady(UIRoot.instance.uiGame, planet)) return false;
        // Ordinary walking/inspecting does not need a build command or tool.
        return UIGame.viewMode != EViewMode.Build || player.controller.cmd.stage == 0 &&
            !(build.activeTool is BuildTool_Click click && click.waitForConfirm);
    }

    internal static bool TurnViewAllowed(EViewMode view, EBlueprintMode blueprint) =>
        blueprint == EBlueprintMode.None && view is EViewMode.Normal or EViewMode.Build or EViewMode.Globe;

    private static void TryTurn()
    {
        if (NebulaPlacement.Active && !NebulaCompat.Allowed(NebulaCompat.Oil))
        {
            NebulaCompat.ToggleAction(NebulaCompat.Oil, "油井放置与旋转", "Oil extractor placement and rotation", TryTurn);
            return;
        }
        if (Input.GetMouseButton(0) || Input.GetMouseButton(1) || !TurnContext(out var player, out var planet))
        { Trace($"oil rotation ignored: input or view={UIGame.viewMode} unavailable"); return; }
        var id = HoveredExtractor(player, planet, refresh: true);
        if (id == 0) { Trace($"oil rotation: no extractor under cursor, view={UIGame.viewMode}"); return; }
        OilWork.Turn(player, planet, id);
    }

    private static bool TryReadPlacementRequest(Player player, PlanetData planet, BuildTool_Click click, ItemProto item,
        out CursorSite cursor, out Vector3 aim, out float yaw)
    {
        cursor = null;
        aim = default;
        yaw = 0f;
        if (item == null) return false;
        var desc = click != null && click.handItem?.ID == item.ID ? click.handPrefabDesc ?? item.prefabDesc : item.prefabDesc;
        if (desc == null) return false;
        cursor = click != null ? CursorSite.Capture(click, planet, item, desc) : null;
        if (!TryPlacementPointer(player, planet, click, out aim, out var pivot)) return false;
        yaw = click?.yaw ?? BuildingParameters.template.yaw;
        if (cursor != null && !cursor.Matches(pivot, yaw)) cursor = null;
        if (cursor == null && WorldOps.IsSolidMiner(item.ID))
            cursor = CursorSite.FromPivot(pivot, Maths.SphericalRotation(pivot, yaw), yaw);
        return true;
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

    private static int HoveredExtractor(Player player, PlanetData planet, bool refresh = false)
    {
        var ray = player.controller.cmd.raycast ?? planet.physics?.raycastLogic;
        if (ray == null || ray.planet != planet) return 0;
        if (refresh)
        {
            if (Camera.main == null) return 0;
            ray.GameTick();
        }
        return OilWork.HoveredObject(ray.castEntity.id, ray.castEntity.protoId, ray.castPrebuild.id, ray.castPrebuild.protoId);
    }

    private static void SuppressRoll(MethodBase __originalMethod, ref VFInput.InputValue __result)
    {
        var mod = instance;
        if (mod == null) return;
        // Only swallow a vanilla action when its actual key belongs to the mod's
        // active shortcut. Plain R still rotates a building preview by default.
        var placing = __originalMethod.Name == "get__rollLeft";
        var panelKey = mod.openPanel.Value;
        if (placing && panelKey.MainKey == KeyCode.Q && ShortcutInput.Held(panelKey) &&
            ShortcutInput.SameChord(panelKey, ShortcutInput.PanelDefault) &&
            VFInput.override_keys is { Length: > 16 } && VFInput.override_keys[16].IsNull() &&
            PanelInputAllowed && PanelDisplayPlanet() != null && PanelControlsAvailable(UIRoot.instance?.uiGame))
        {
            __result = default;
            return;
        }
        var key = placing ? KeyCode.Q : KeyCode.R;
        var shortcut = placing ? mod.place.Value : mod.turn.Value;
        if (shortcut.MainKey != key || !ShortcutInput.Held(shortcut)) return;
        if (placing)
        {
            if (Ready(out var player, out _) && ForPlacement(player, out _)) __result = default;
        }
        else if (TurnContext(out var player, out var planet) && HoveredExtractor(player, planet) != 0) __result = default;
    }

    private static void SuppressBackward(ref VFInput.InputValue __result)
    {
        var mod = instance;
        if (mod == null || mod.openPanel.Value.MainKey != KeyCode.S || !PanelInputAllowed ||
            !(VFInput.override_keys is { Length: > 2 }) || !VFInput.override_keys[2].IsNull() ||
            !ShortcutInput.Held(mod.openPanel.Value) || PanelDisplayPlanet() == null || !PanelControlsAvailable(UIRoot.instance?.uiGame)) return;
        // Preserve plain S, remapped backward controls and other contexts.
        if (ShortcutInput.Held(ShortcutInput.FormerPanelDefault)) __result = default;
    }

    private static void HandlePanelEscape(UIGame __instance)
    {
        var panel = instance?.panel;
        if (panel == null || panel.CapturingShortcut || !VFInput.escape || VFInput.inputing || !PanelControlsAvailable(__instance)) return;
        if (panel.TryEscape())
        {
            instance.panelEscapeFrame = Time.frameCount;
            VFInput.UseEscape();
        }
    }

    internal static string Local(string chinese, string english) =>
        PanelText.UsesChinese(Localization.CurrentLanguageLCID) ? chinese : english;

    internal static void Notify(string chinese, string english) => HudNotice.Enqueue(Local(chinese, english));
    internal static void Note(string message) => instance?.Logger.LogInfo(message);

    internal static void Trace(string message)
    {
        if (instance?.details?.Value == true) instance.Logger.LogInfo(message);
    }

    internal static void Warn(string message) => instance?.Logger.LogWarning(message);
}
