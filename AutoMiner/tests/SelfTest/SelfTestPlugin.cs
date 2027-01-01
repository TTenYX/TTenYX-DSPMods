using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Bootstrap;
using UnityEngine;
using UnityEngine.UI;
using NQ = System.Numerics.Quaternion;
using NV = System.Numerics.Vector3;

namespace AutoMiner.SelfTest
{
    // Runs a sandbox or a named save at the title screen, then checks the whole
    // feature set through the mod's own entry points. Triggered by RUN_TESTS.
    [BepInPlugin(Guid, "AutoMiner.SelfTest", "1.0")]
    [BepInDependency("TTenYX.dsp.AutoMiner", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed partial class SelfTestPlugin : BaseUnityPlugin
    {
        internal const string Guid = "TTenYX.dsp.AutoMiner.SelfTest";
        private const int Seed = 20261213, StarCount = 1, BoxProto = 2101, LargeProto = 2316;
        private static readonly string Dir = Path.Combine(Paths.PluginPath, "AutoMiner.SelfTest");
        private static readonly string Marker = Path.Combine(Dir, "RUN_TESTS");
        private static readonly string Report = Path.Combine(Dir, "selftest.log");

        private readonly List<string> lines = new();
        private int pass, fail;
        private Stage stage;
        private float deadline;
        private GameDesc description;
        private bool started;
        private string saveName;
        private int captureFrames;
        private bool captureShot;
        private int dialogGhost;
        private int liveStep, liveFrames;
        private string liveCoverage = "";
        private long liveNodes, liveCovered;
        private int liveIncomplete;
        private object livePanel, liveWindow, liveList, liveType;
        private const BindingFlags LiveF = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private enum Stage { Title, Load, LiveUi, Test, CapturePanel, CaptureSettings, CaptureDialog, Hotkeys, Done, CaptureTriState }

        private void Awake()
        {
            if (!File.Exists(Marker)) { enabled = false; return; }
            foreach (var line in File.ReadAllLines(Marker))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("save=", StringComparison.OrdinalIgnoreCase))
                    saveName = trimmed.Substring(5).Trim();
            }
            try { DSPGame.globalOption.autoSaveTime = 99999; } catch { }
            Application.quitting += Quit;
        }

        private void Quit()
        {
            if (stage == Stage.Done) return;
            CleanupDepositProbe();
            CleanupHotkeys();
            Record("quit", false, "game quit before the fixture finished");
            WriteReport();
        }

        private void Update()
        {
            if (stage == Stage.Done) return;
            try
            {
                if (stage == Stage.Title && !EnterTitle()) return;
                if (stage == Stage.Load && !EnterLoad()) return;
                if (stage == Stage.LiveUi) LiveUi();
                if (stage == Stage.Test) RunTests();
                if (stage == Stage.CaptureTriState) CaptureTriState();
                if (stage == Stage.CapturePanel) CapturePanel();
                if (stage == Stage.CaptureSettings) CaptureSettings();
                if (stage == Stage.CaptureDialog) CaptureDialog();
                if (stage == Stage.Hotkeys) RunHotkeys();
            }
            catch (Exception error)
            {
                Record("fatal", false, error.ToString());
                Finish(false);
            }
        }

        private bool EnterTitle()
        {
            if (started) return false;
            if (GameMain.isRunning && !DSPGame.IsMenuDemo) return false;
            var root = UIRoot.instance;
            if (!VFPreload.dbDone || root?.uiMainMenu == null || !root.uiMainMenu.active ||
                UIMessageBox.TopMessage() != null || (DSPGame.Game != null && !DSPGame.MenuDemoLoaded)) return false;
            started = true;
            stage = Stage.Load;
            deadline = Time.realtimeSinceStartup + 1200f;
            if (!string.IsNullOrEmpty(saveName))
            {
                Logger.LogInfo("[selftest] loading save " + saveName);
                DSPGame.StartGame(saveName);
                return false;
            }
            description = new GameDesc();
            description.SetForNewGame(UniverseGen.algoVersion, Seed, StarCount, 1, 1f);
            description.isSandboxMode = true;
            description.isPeaceMode = true;
            description.goalLevel = EGoalLevel.Off;
            Logger.LogInfo("[selftest] starting sandbox world");
            DSPGame.StartGameSkipPrologue(description);
            return false;
        }

        private bool EnterLoad()
        {
            if (Time.realtimeSinceStartup > deadline)
            {
                Record("load", false, "timed out waiting for the world");
                Finish(false);
                return false;
            }
            var data = GameMain.data;
            var player = GameMain.mainPlayer;
            if (!GameMain.isRunning || DSPGame.IsMenuDemo || data?.localLoadedPlanetFactory == null || player?.factory == null ||
                GameMain.gameTick < 2 || UIRoot.instance == null || !UIRoot.instance.uiGame.active) return false;
            GameSave.dontSaveToLastExit = true;
            stage = Stage.LiveUi;
            liveStep = liveFrames = 0;
            PrepareDepositPreference();
            OpenPanelViaIntent();
            return true;
        }

        private static object LiveField(object target, string name)
        {
            var field = target.GetType().GetField(name, LiveF)
                ?? throw new MissingFieldException(target.GetType().FullName + "." + name);
            return field.GetValue(target);
        }

        private static object LiveProp(object target, string name)
        {
            var property = target.GetType().GetProperty(name, LiveF)
                ?? throw new MissingMemberException(target.GetType().FullName + "." + name);
            return property.GetValue(target);
        }

        private static void SetLiveField(object target, string name, object value)
        {
            var field = target.GetType().GetField(name, LiveF)
                ?? throw new MissingFieldException(target.GetType().FullName + "." + name);
            field.SetValue(target, value);
        }

        private static object LiveCall(object target, string name, params object[] args)
        {
            var method = target.GetType().GetMethod(name, LiveF)
                ?? throw new MissingMethodException(target.GetType().FullName + "." + name);
            return method.Invoke(target, args);
        }

        private void OpenPanelViaIntent()
        {
            var plugin = AutoMinerInstance();
            var panel = LiveField(plugin, "panel");
            var intent = LiveField(panel, "intent");
            LiveCall(intent, "ToggleMainShortcut");
            SetLiveField(panel, "intent", intent);
        }

        private List<object> LiveEntries(object list)
        {
            var result = new List<object>();
            foreach (var entry in (System.Collections.IEnumerable)LiveField(list, "Entries")) result.Add(entry);
            return result;
        }

        private bool LiveCoverageMatches()
        {
            var text = ((Text)LiveField(liveWindow, "coverage")).text;
            var nodes = Convert.ToInt64(LiveProp(liveList, "Nodes"));
            var covered = Convert.ToInt64(LiveProp(liveList, "Covered"));
            var incomplete = Convert.ToInt32(LiveProp(liveList, "IncompleteGroups"));
            return text.Contains($"已建覆盖 {covered}/{nodes}") &&
                text.Contains($"未覆盖 {nodes - covered} 点，涉及 {incomplete} 簇");
        }

        private bool LiveMissingSorted(bool descending)
        {
            EVeinType type = EVeinType.None;
            long previous = 0, previousOrdinal = 0;
            var started = false;
            foreach (var entry in LiveEntries(liveList))
            {
                if ((bool)LiveProp(entry, "IsSummary"))
                {
                    type = (EVeinType)LiveField(entry, "Type");
                    started = false;
                    continue;
                }
                if ((EVeinType)LiveField(entry, "Type") != type) return false;
                var missing = Convert.ToInt64(LiveProp(entry, "Missing"));
                var ordinal = Convert.ToInt64(LiveField(entry, "Ordinal"));
                if (started && (descending ? missing > previous : missing < previous)) return false;
                if (started && missing == previous && ordinal <= previousOrdinal) return false;
                previous = missing;
                previousOrdinal = ordinal;
                started = true;
            }
            return true;
        }

        private void LiveUi()
        {
            try
            {
                if (++liveFrames < (liveStep == 0 ? 25 : liveStep >= 200 ? 20 : 4)) return;
                var plugin = AutoMinerInstance();
                switch (liveStep)
                {
                    case 0:
                    {
                        livePanel = LiveField(plugin, "panel");
                        liveWindow = LiveField(livePanel, "main");
                        if (liveWindow == null) throw new InvalidOperationException("main window not built");
                        liveList = LiveField(liveWindow, "depositList");
                        liveNodes = Convert.ToInt64(LiveProp(liveList, "Nodes"));
                        liveCovered = Convert.ToInt64(LiveProp(liveList, "Covered"));
                        liveIncomplete = Convert.ToInt32(LiveProp(liveList, "IncompleteGroups"));
                        liveCoverage = ((Text)LiveField(liveWindow, "coverage")).text;
                        var headings = ((RectTransform)LiveField(liveWindow, "depositHeader"))
                            .GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();
                        var sorts = (Array)LiveField(liveWindow, "depositSorts");
                        var active = ((Component)liveWindow).gameObject.activeInHierarchy;
                        Record("live ui summary", active && liveNodes > 0 && LiveCoverageMatches() && sorts.Length == 4 &&
                            headings.Contains("未覆盖") && liveCoverage.Contains("未覆盖"),
                            $"text={liveCoverage}; nodes={liveNodes} covered={liveCovered} incomplete={liveIncomplete}; headers={string.Join("/", headings)}");
                        ScreenShot("live-panel.png");
                        liveStep = depositProbeEnabled ? 200 : 1; liveFrames = 0;
                        return;
                    }
                    case >= 200 and <= 212:
                        ProbeDepositUiStep();
                        return;
                    case 1:
                        LiveCall(liveList, "ToggleSort", Enum.Parse(ResolveType("AutoMiner.DepositSort"), "Missing"));
                        SetLiveField(liveWindow, "depositListDirty", true);
                        liveStep = 2; liveFrames = 0;
                        return;
                    case 2:
                    {
                        var ok = LiveProp(liveList, "Sort").ToString() == "Missing" &&
                            (bool)LiveProp(liveList, "Descending") && LiveMissingSorted(true) &&
                            ((Text)LiveField(liveWindow, "coverage")).text == liveCoverage;
                        Record("live ui missing sort", ok,
                            $"sort={LiveProp(liveList, "Sort")} descending={LiveProp(liveList, "Descending")} stable={LiveMissingSorted(true)} entries={LiveEntries(liveList).Count}");
                        ScreenShot("live-missing-desc.png");
                        liveStep = 3; liveFrames = 0;
                        return;
                    }
                    case 3:
                        LiveCall(liveList, "ToggleSort", Enum.Parse(ResolveType("AutoMiner.DepositSort"), "Missing"));
                        SetLiveField(liveWindow, "depositListDirty", true);
                        liveStep = 4; liveFrames = 0;
                        return;
                    case 4:
                    {
                        var ok = LiveProp(liveList, "Sort").ToString() == "Missing" &&
                            !(bool)LiveProp(liveList, "Descending") && LiveMissingSorted(false) &&
                            ((Text)LiveField(liveWindow, "coverage")).text == liveCoverage;
                        Record("live ui missing reverse", ok,
                            $"sort={LiveProp(liveList, "Sort")} descending={LiveProp(liveList, "Descending")} stable={LiveMissingSorted(false)}");
                        LiveCall(liveList, "ToggleSort", Enum.Parse(ResolveType("AutoMiner.DepositSort"), "Native"));
                        SetLiveField(liveWindow, "depositListDirty", true);
                        liveStep = 5; liveFrames = 0;
                        return;
                    }
                    case 5:
                        LiveCall(liveList, "ToggleAll");
                        SetLiveField(liveWindow, "depositListDirty", true);
                        liveStep = 6; liveFrames = 0;
                        return;
                    case 6:
                    {
                        var ok = (bool)LiveProp(liveList, "AllCollapsed") &&
                            ((Text)LiveField(liveWindow, "coverage")).text == liveCoverage;
                        Record("live ui collapse", ok,
                            $"allCollapsed={LiveProp(liveList, "AllCollapsed")} coverageUnchanged={((Text)LiveField(liveWindow, "coverage")).text == liveCoverage}");
                        LiveCall(liveList, "ToggleAll");
                        SetLiveField(liveWindow, "depositListDirty", true);
                        liveStep = 7; liveFrames = 0;
                        return;
                    }
                    case 7:
                    {
                        var expanded = !(bool)LiveProp(liveList, "AllCollapsed") &&
                            ((Text)LiveField(liveWindow, "coverage")).text == liveCoverage;
                        var first = LiveEntries(liveList).First();
                        liveType = LiveField(first, "Type");
                        LiveCall(livePanel, "ToggleOre", liveType);
                        Record("live ui expand", expanded, $"allCollapsed={LiveProp(liveList, "AllCollapsed")}");
                        liveStep = 8; liveFrames = 0;
                        return;
                    }
                    case 8:
                    {
                        var nodes = Convert.ToInt64(LiveProp(liveList, "Nodes"));
                        var ok = LiveCoverageMatches() && nodes < liveNodes &&
                            ((Text)LiveField(liveWindow, "coverage")).text != liveCoverage;
                        Record("live ui filter", ok,
                            $"type={liveType}; nodes={liveNodes}->{nodes}; text={((Text)LiveField(liveWindow, "coverage")).text}");
                        LiveCall(livePanel, "ToggleOre", liveType);
                        liveStep = 9; liveFrames = 0;
                        return;
                    }
                    case 9:
                    {
                        var restored = LiveCoverageMatches() && Convert.ToInt64(LiveProp(liveList, "Nodes")) == liveNodes &&
                            ((Text)LiveField(liveWindow, "coverage")).text == liveCoverage;
                        Record("live ui filter restore", restored, $"text={((Text)LiveField(liveWindow, "coverage")).text}");
                        var pwType = ResolveType("AutoMiner.PowerWork");
                        var work = Activator.CreateInstance(pwType, LiveF, null,
                            new object[] { GameMain.mainPlayer, GameMain.localPlanet, 2201, false, new HashSet<int>(), (Func<bool>)(() => false) }, null);
                        SetLiveField(plugin, "powerWork", work);
                        liveStep = 10; liveFrames = 0;
                        return;
                    }
                    case 10:
                    {
                        var mode = ((Text)LiveField(liveWindow, "mode")).text;
                        var status = ((Text)LiveField(liveWindow, "status")).text;
                        var stop = ((Text)LiveField(liveWindow, "stopCaption")).text;
                        var cancel = (UIButton)LiveField(liveWindow, "cancel");
                        var bar = (RectTransform)LiveField(liveWindow, "progressTrack");
                        var ok = mode.Contains("自动补电") && mode.Contains("只读预估") && status.Contains("正在规划覆盖与桥接") &&
                            stop == "停止补电" && cancel.gameObject.activeInHierarchy && !bar.gameObject.activeInHierarchy;
                        Record("live grid progress", ok, $"mode={mode}; status={status}; stop={stop}; visible={cancel.gameObject.activeInHierarchy}; bar={bar.gameObject.activeInHierarchy}");
                        ScreenShot("live-grid-planning.png");
                        liveStep = 101; liveFrames = 0;
                        return;
                    }
                    case 101:
                        LiveCall(plugin, "StopPanelTask");
                        liveStep = 11; liveFrames = 0;
                        return;
                    case 11:
                    {
                        var mode = ((Text)LiveField(liveWindow, "mode")).text;
                        var status = ((Text)LiveField(liveWindow, "status")).text;
                        var cancel = (UIButton)LiveField(liveWindow, "cancel");
                        var bar = (RectTransform)LiveField(liveWindow, "progressTrack");
                        var ok = LiveField(plugin, "powerWork") == null && mode.Contains("本次结果") &&
                            status.Contains("已停止补电") && !cancel.gameObject.activeInHierarchy && !bar.gameObject.activeInHierarchy;
                        Record("live grid stop", ok, $"mode={mode}; status={status}; visible={cancel.gameObject.activeInHierarchy}");
                        ScreenShot("live-grid-stopped.png");
                        liveStep = 111; liveFrames = 0;
                        return;
                    }
                    case 111:
                    {
                        var batchType = ResolveType("AutoMiner.PlanetBatch");
                        var batch = Activator.CreateInstance(batchType, LiveF, null, new object[]
                        {
                            GameMain.mainPlayer, GameMain.localPlanet, LDB.items.Select(2201), false, false,
                            new HashSet<EVeinType>(), (Func<bool>)(() => false)
                        }, null);
                        var targets = LiveField(batch, "targets");
                        var wells = (System.Collections.IList)LiveField(targets, "Wells");
                        for (var i = 0; i < 8; ++i) wells.Add(900000 + i);
                        var touched = LiveField(batch, "TouchedVeins");
                        var add = touched.GetType().GetMethod("Add");
                        for (var i = 0; i < 3; ++i) add.Invoke(touched, new object[] { 900000 + i });
                        SetLiveField(batch, "index", 3);
                        SetLiveField(batch, "clustered", true);
                        LiveCall(batch, "UpdateProgress", false, false);
                        SetLiveField(plugin, "planetBatch", batch);
                        liveStep = 12; liveFrames = 0;
                        return;
                    }
                    case 12:
                    {
                        var mode = ((Text)LiveField(liveWindow, "mode")).text;
                        var status = ((Text)LiveField(liveWindow, "status")).text;
                        var stop = ((Text)LiveField(liveWindow, "stopCaption")).text;
                        var cancel = (UIButton)LiveField(liveWindow, "cancel");
                        var bar = (RectTransform)LiveField(liveWindow, "progressTrack");
                        var fill = (RectTransform)LiveField(liveWindow, "progressFill");
                        var ok = status.Contains("正在铺设油井 3/8") && (mode.Contains("双机寻优") || mode.Contains("补铺")) && stop == "停止批量" &&
                            cancel.gameObject.activeInHierarchy && bar.gameObject.activeInHierarchy &&
                            Math.Abs(fill.sizeDelta.x - bar.sizeDelta.x * 0.375f) < 0.02f;
                        Record("live batch progress", ok, $"mode={mode}; status={status}; stop={stop}; fill={fill.sizeDelta.x}/{bar.sizeDelta.x}");
                        if (depositProbeEnabled) ProbeFooter(liveWindow, cancel, bar);
                        ScreenShot("live-batch-progress.png");
                        liveStep = 13; liveFrames = 0;
                        return;
                    }
                    case 13:
                        LiveCall(plugin, "StopPanelTask");
                        liveStep = 14; liveFrames = 0;
                        return;
                    case 14:
                    {
                        var status = ((Text)LiveField(liveWindow, "status")).text;
                        var cancel = (UIButton)LiveField(liveWindow, "cancel");
                        var bar = (RectTransform)LiveField(liveWindow, "progressTrack");
                        var ok = LiveField(plugin, "planetBatch") == null && LiveField(plugin, "powerWork") == null &&
                            status.Contains("已停止 3/8") && !cancel.gameObject.activeInHierarchy && !bar.gameObject.activeInHierarchy;
                        Record("live batch stop", ok, $"status={status}; power={LiveField(plugin, "powerWork") != null}; cancel={cancel.gameObject.activeInHierarchy}");
                        ScreenShot("live-batch-stopped.png");
                        liveStep = 15; liveFrames = 0;
                        return;
                    }
                    case 15:
                        LiveCall(livePanel, "CloseAtCross");
                        liveStep = 16; liveFrames = 0;
                        return;
                    case 16:
                        Record("live ui close", !(bool)LiveProp(livePanel, "IsOpen"), $"open={LiveProp(livePanel, "IsOpen")}");
                        stage = Stage.Test;
                        liveStep = 0; liveFrames = 0;
                        return;
                }
            }
            catch (Exception error)
            {
                Record("live ui", false, error.ToString());
                Finish(false);
            }
        }

        private void RunTests()
        {
            stage = Stage.Done;
            var data = GameMain.data;
            var factory = data.localLoadedPlanetFactory;
            var player = GameMain.mainPlayer;
            Record("load", true, $"planet={factory.planetId} game={data.gameName} save={(string.IsNullOrEmpty(saveName) ? "sandbox" : saveName)} tick={GameMain.gameTick}");

            var plugin = Chainloader.PluginInfos.TryGetValue("TTenYX.dsp.AutoMiner", out var info) && info.Instance != null;
            Record("mod loaded", plugin, "AutoMiner plugin instance present");
            if (!plugin) { Finish(false); return; }
            var config = info.Instance.Config;
            var supplyEntry = config.TryGetEntry<bool>("Placement", "AutoSupplyPendingMiners", out var supply);
            var speedEntry = config.TryGetEntry<bool>("Placement", "LargeMinerSpeed300", out var speed);
            Record("config keys", supplyEntry && speedEntry, "AutoSupplyPendingMiners + LargeMinerSpeed300 exist");

            var stockType = ResolveType("AutoMiner.WorldOps");
            var box = BuildBox(factory, player, out var storageId);
            var component = box > 0 ? factory.factoryStorage.storagePool[storageId] : null;
            var seeded = component?.AddItem(LargeProto, 3, 0, out _) ?? 0;
            Record("storage box", box > 0 && seeded == 3, $"entity={box} seeded={seeded}");
            if (component == null) { Finish(false); return; }

            var stock = (int)Invoke(stockType, "PlanetStock", new object[] { factory, LargeProto });
            var before = (int)Invoke(stockType, "Stock", new object[] { player, LargeProto });
            var moved = (int)Invoke(stockType, "TopUp", new object[] { player, factory, LargeProto, 2 });
            var after = (int)Invoke(stockType, "Stock", new object[] { player, LargeProto });
            var left = (int)Invoke(stockType, "PlanetStock", new object[] { factory, LargeProto });
            // A full mecha must refuse the move and leave the box untouched
            // instead of silently dropping the items.
            var filled = after - before == 2 && left == 1;
            var refused = after == before && left == 3;
            Record("planet stock", stock == 3 && ((moved == 2 && filled) || (moved == 0 && refused)),
                $"stock={stock} moved={moved} package {before}->{after} left={left}{(refused ? " (mecha full)" : "")}");

            // Every check is independent: one exception must not hide the rest,
            // so a single launch always produces a complete report.
            if (IsIsolatedHotkeyRun()) Safe("pending grid reuse", () => CheckPendingGrid(factory, player));
            Safe("batch finish cover", () => CheckBatchFinishCover(factory, player));
            Safe("speed sweep", () => CheckSpeed(factory, player, speed, speedEntry));
            Safe("supply ghost", () => CheckSupply(factory, player, supply, supplyEntry));
            Safe("pair search", () => CheckPairSearch(factory));
            Safe("dialog", () => CheckDialog(factory, player, supply, supplyEntry));
            Safe("power auto", () => CheckPowerAuto(factory, player));
            Safe("power idempotent", () => CheckPowerGrid(factory, player));
            Safe("power merge", () => CheckPowerMerge(factory, player));

            captureFrames = 0;
            captureShot = false;
            stage = depositProbeEnabled ? Stage.CaptureTriState : Stage.CapturePanel;
        }

        private void CheckSpeed(PlanetFactory factory, Player player, BepInEx.Configuration.ConfigEntry<bool> speed, bool hasEntry)
        {
            var miners = factory.factorySystem.minerPool;
            var entities = factory.entityPool;
            var target = -1;
            for (var i = 1; i < factory.factorySystem.minerCursor && i < miners.Length; ++i)
                if (miners[i].id == i && miners[i].entityId > 0 && entities[miners[i].entityId].protoId == LargeProto) { target = i; break; }
            if (target < 0)
            {
                var built = BuildMinerPrebuild(factory, player, white: false, out _);
                if (built > 0) target = factory.entityPool[built].minerId;
            }
            if (target < 0) { Record("speed sweep", false, "no built advanced miner and none could be created"); return; }
            var prior = miners[target].speed;
            var priorFlag = speed.Value;
            try
            {
                speed.Value = true;
                var speedType = ResolveType("AutoMiner.MinerSpeed");
                speedType.GetField("nextSweep", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, 0f);
                var tick = speedType.GetMethod("Tick", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                tick?.Invoke(null, new object[] { factory });
                tick?.Invoke(null, new object[] { factory });
                Record("speed sweep", miners[target].speed == 30000, $"miner={target} speed {prior}->{miners[target].speed}");
            }
            finally
            {
                miners[target].speed = prior;
                speed.Value = priorFlag;
            }
        }

        private void CheckSupply(PlanetFactory factory, Player player, BepInEx.Configuration.ConfigEntry<bool> supply, bool hasEntry)
        {
            BuildMinerPrebuild(factory, player, white: true, out var ghost);
            if (ghost <= 0) { Record("supply ghost", false, "could not create a white prebuild"); return; }
            var priorFlag = supply.Value;
            try
            {
                supply.Value = true;
                var supplyType = ResolveType("AutoMiner.PrebuildSupply");
                var enabled = (bool)ResolveType("AutoMiner.AutoMinerPlugin")
                    .GetProperty("AutoSupplyEnabled", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null);
                supplyType.GetField("nextSupply", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, 0f);
                var tick = supplyType.GetMethod("Tick", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                Logger.LogInfo("[selftest] supply enabled=" + enabled);
                tick?.Invoke(null, new object[] { player, factory.planet, false });
                tick?.Invoke(null, new object[] { player, factory.planet, false });
                var funded = factory.prebuildPool[ghost].id == ghost && factory.prebuildPool[ghost].itemRequired == 0;
                Record("supply ghost", funded,
                    $"prebuild={ghost} cursor={factory.prebuildCursor} destroyed={factory.prebuildPool[ghost].isDestroyed} required={factory.prebuildPool[ghost].itemRequired}");
            }
            finally
            {
                supply.Value = priorFlag;
                try { factory.RemovePrebuildWithComponents(ghost); } catch { }
            }
        }

        // Real-game check for the new pending-tower rule. Builds one miner in the
        // private sandbox, drains tower stock, plans once to get white ghosts, then
        // plans again before finalizing: the pending tower must prevent duplicates.
        private void CheckPendingGrid(PlanetFactory factory, Player player)
        {
            if (!IsIsolatedHotkeyRun() || !GameMain.sandboxToolsEnabled || DSPGame.IsMenuDemo ||
                !string.IsNullOrEmpty(DSPGame.LoadFile))
                throw new InvalidOperationException("Pending-grid stock fixture requires a fresh isolated sandbox.");
            const int tower = 2201;
            var beforeNodes = new HashSet<int>();
            var ps = factory.powerSystem;
            for (var id = 1; id < ps.nodeCursor && id < ps.nodePool.Length; ++id)
                if (ps.nodePool[id].id == id && ps.nodePool[id].entityId > 0) beforeNodes.Add(ps.nodePool[id].entityId);
            var ghostsBefore = new HashSet<int>();
            for (var id = 1; id < factory.prebuildCursor && id < factory.prebuildPool.Length; ++id)
                if (factory.prebuildPool[id].id == id && !factory.prebuildPool[id].isDestroyed) ghostsBefore.Add(id);
            var miner = BuildMinerPrebuild(factory, player, false, out _);
            if (miner <= 0) { Record("pending grid reuse", false, "could not build a miner"); return; }
            var cleanup = new List<int> { miner };
            var newGhosts = new List<int>();
            var workType = ResolveType("AutoMiner.PowerWork");
            object first = null, second = null, third = null;
            try
            {
                var ent = factory.entityPool[miner];
                ref var m = ref factory.factorySystem.minerPool[ent.minerId];
                var seeds = new HashSet<int>();
                for (var k = 0; k < m.veinCount && k < m.veins.Length; ++k)
                    if (m.veins[k] > 0) seeds.Add(m.veins[k]);
                if (seeds.Count == 0) { Record("pending grid reuse", false, "built miner has no bound veins"); return; }
                // Only drain the probe's new-game mecha; never mutate storage or
                // require a test-only entry point in the distributed assembly.
                var stockType = ResolveType("AutoMiner.WorldOps");
                if ((int)Invoke(stockType, "PlanetStock", new object[] { factory, tower }) != 0)
                    throw new InvalidOperationException("Unexpected storage stock in pending-grid fixture.");
                var stock = player.package.GetItemCount(tower);
                if (stock > 0)
                {
                    var itemId = tower;
                    player.package.TakeTailItems(ref itemId, ref stock, out _);
                }
                if (player.inhandItemId == tower) player.SetHandItems(0, 0, 0);
                if ((int)Invoke(stockType, "Stock", new object[] { player, tower }) != 0)
                    throw new InvalidOperationException("Pending-grid fixture needs zero Tesla Tower stock.");
                object NewWork() => Activator.CreateInstance(workType, LiveF, null,
                    new object[] { player, factory.planet, tower, false, seeds, (Func<bool>)(() => true) }, null);
                bool Run(object work, out double seconds)
                {
                    var tick = workType.GetMethod("Tick", LiveF);
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    while (watch.Elapsed.TotalSeconds < 60)
                        if ((bool)tick.Invoke(work, null)) { seconds = watch.Elapsed.TotalSeconds; return true; }
                    seconds = watch.Elapsed.TotalSeconds;
                    return false;
                }
                int Read(object work, string name) => (int)LiveField(work, name);
                first = NewWork();
                var done1 = Run(first, out var seconds1);
                var sites1 = (int)LiveProp(first, "PlannedSites");
                var committed1 = (int)LiveProp(first, "CommittedSites");
                var white1 = Read(first, "whiteCount");
                var funded1 = Read(first, "fundedCount");
                var failed1 = Read(first, "failedCommit");
                for (var id = 1; id < factory.prebuildCursor && id < factory.prebuildPool.Length; ++id)
                {
                    ref var g = ref factory.prebuildPool[id];
                    if (g.id == id && !g.isDestroyed && g.protoId == tower && !ghostsBefore.Contains(id)) newGhosts.Add(id);
                }
                second = NewWork();
                var done2 = Run(second, out var seconds2);
                var sites2 = (int)LiveProp(second, "PlannedSites");
                var committed2 = (int)LiveProp(second, "CommittedSites");
                var white2 = Read(second, "whiteCount");
                var pendingWhite2 = Read(second, "pendingWhite");
                var task = LiveProp(second, "Progress");
                var message = LiveField(task, "Status");
                var text = (string)LiveField(message, "Chinese");
                var ok = done1 && done2 && sites1 > 0 && committed1 == sites1 && white1 == sites1 && funded1 == 0 &&
                    failed1 == 0 && newGhosts.Count == sites1 && sites2 == 0 && committed2 == 0 && white2 == 0 &&
                    pendingWhite2 == newGhosts.Count && text.Contains($"已有待建 {newGhosts.Count} 个");
                Record("pending grid reuse", ok,
                    $"first sites={sites1} committed={committed1} white={white1} funded={funded1} failed={failed1} ghosts={newGhosts.Count} {seconds1:F2}s; " +
                    $"second sites={sites2} committed={committed2} white={white2} pendingWhite={pendingWhite2} {seconds2:F2}s; status={text}");
                if (!ok) return;

                foreach (var id in newGhosts)
                {
                    if (id >= factory.prebuildCursor || id >= factory.prebuildPool.Length) continue;
                    ref var g = ref factory.prebuildPool[id];
                    if (g.id != id || g.isDestroyed) continue;
                    g.itemRequired = 0;
                    factory.BuildFinally(player, id);
                }
                for (var id = 1; id < ps.nodeCursor && id < ps.nodePool.Length; ++id)
                {
                    ref var node = ref ps.nodePool[id];
                    if (node.id == id && node.entityId > 0 && !beforeNodes.Contains(node.entityId)) cleanup.Add(node.entityId);
                }
                ref var builtEnt = ref factory.entityPool[miner];
                var powered = builtEnt.powerConId > 0 && builtEnt.powerConId < ps.consumerPool.Length &&
                    ps.consumerPool[builtEnt.powerConId].networkId > 0;
                third = NewWork();
                var done3 = Run(third, out var seconds3);
                var sites3 = (int)LiveProp(third, "PlannedSites");
                var builtNodes = cleanup.Count - 1;
                Record("pending grid built", done3 && sites3 == 0 && builtNodes > 0 && powered,
                    $"nodes={builtNodes} powered={powered} third sites={sites3} {seconds3:F2}s");
            }
            catch (Exception error)
            {
                Record("pending grid reuse", false, error.GetType().Name + ": " + error.Message);
            }
            finally
            {
                foreach (var work in new[] { first, second, third })
                    if (work != null) try { workType.GetMethod("Dispose", LiveF).Invoke(work, null); } catch { }
                foreach (var id in newGhosts)
                {
                    try
                    {
                        if (id > 0 && id < factory.prebuildCursor && id < factory.prebuildPool.Length &&
                            factory.prebuildPool[id].id == id && !factory.prebuildPool[id].isDestroyed)
                            factory.RemovePrebuildWithComponents(id);
                    }
                    catch { }
                }
                foreach (var id in cleanup)
                {
                    try
                    {
                        if (id > 0 && id < factory.entityCursor && id < factory.entityPool.Length && factory.entityPool[id].id == id)
                            factory.RemoveEntityWithComponents(id, true);
                    }
                    catch { }
                }
            }
        }

        // Positive control for the stop path: a normal batch finish with at
        // least one touched target must enter the automatic grid-coverage work.
        private void CheckBatchFinishCover(PlanetFactory factory, Player player)
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var plugin = AutoMinerInstance();
            var entry = plugin.GetType().GetProperty("AutoCoverGridEntry", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(null);
            if (entry == null) { Record("batch finish cover", false, "AutoCoverGridEntry missing"); return; }
            var value = entry.GetType().GetProperty("Value");
            var prior = (bool)value.GetValue(entry);
            var seed = 0;
            for (var i = 1; i < factory.veinCursor && i < factory.veinPool.Length; ++i)
                if (factory.veinPool[i].id == i) { seed = i; break; }
            try
            {
                value.SetValue(entry, true);
                var batchType = ResolveType("AutoMiner.PlanetBatch");
                var batch = Activator.CreateInstance(batchType, F, null, new object[]
                {
                    player, factory.planet, LDB.items.Select(2201), false, false,
                    new HashSet<EVeinType>(), (Func<bool>)(() => false)
                }, null);
                var targets = batchType.GetField("targets", F).GetValue(batch);
                var wells = (System.Collections.IList)targets.GetType().GetField("Wells", F).GetValue(targets);
                wells.Add(seed);
                var touched = batchType.GetField("TouchedVeins", F).GetValue(batch);
                touched.GetType().GetMethod("Add").Invoke(touched, new object[] { seed });
                batchType.GetField("index", F).SetValue(batch, 1);
                batchType.GetField("clustered", F).SetValue(batch, true);
                batchType.GetMethod("UpdateProgress", F).Invoke(batch, new object[] { false, false });
                var pluginType = plugin.GetType();
                var field = pluginType.GetField("planetBatch", F);
                field.SetValue(plugin, batch);
                pluginType.GetMethod("FinishPlanetBatch", F).Invoke(plugin, null);
                var work = pluginType.GetField("powerWork", F).GetValue(plugin);
                var ok = work != null && batchType.GetProperty("ShouldCover", F).GetValue(batch) is bool cover && cover;
                Record("batch finish cover", ok, $"seed={seed} autoCover={value.GetValue(entry)} workCreated={work != null}");
                if (work != null) pluginType.GetMethod("CancelPowerWork", F).Invoke(plugin, null);
            }
            catch (Exception error)
            {
                Record("batch finish cover", false, error.GetType().Name + ": " + error.Message);
            }
            finally
            {
                value.SetValue(entry, prior);
                plugin.GetType().GetField("planetBatch", F).SetValue(plugin, null);
            }
        }

        private void CheckPairSearch(PlanetFactory factory)
        {
            var veins = factory.veinPool;
            var groups = new Dictionary<int, List<VeinData>>();
            for (var i = 1; i < factory.veinCursor && i < veins.Length; ++i)
            {
                ref var vein = ref veins[i];
                if (vein.id != i || vein.type == EVeinType.None || vein.type == EVeinType.Oil || vein.groupIndex <= 0) continue;
                if (!groups.TryGetValue(vein.groupIndex, out var list)) groups[vein.groupIndex] = list = new List<VeinData>();
                list.Add(vein);
            }
            var group = groups.Values.Where(list => list.Count >= 6).OrderByDescending(list => list.Count).FirstOrDefault();
            if (group == null) { Record("pair search", false, "no deposit with six or more veins"); return; }

            var item = LDB.items.Select(LargeProto);
            var desc = item.prefabDesc;
            var oreType = ResolveType("AutoMiner.Planning.OreSample");
            var boxType = ResolveType("AutoMiner.Planning.LocalBox");
            var preview = Boxes(boxType, desc.buildColliders);
            var body = Boxes(boxType, desc.colliders);
            var ores = Array.CreateInstance(oreType, group.Count);
            for (var i = 0; i < group.Count; ++i)
            {
                var p = group[i].pos.normalized * 200f;
                var oreArgs = new object[] { group[i].id, (int)group[i].type, new NV(p.x, p.y, p.z), true };
                ores.SetValue(Activator.CreateInstance(oreType,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, oreArgs, null), i);
            }
            var aim = group[0].pos.normalized;
            var search = ResolveType("AutoMiner.Planning.StrictPairSearch");
            var build = search.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .First(m => m.Name == "Build" && m.GetParameters().Length == 8);
            var cursor = build.Invoke(null, new object[]
            {
                ores, new NV(aim.x, aim.y, aim.z), factory.planet.realRadius + 0.2f, preview, body,
                Array.Empty<int>(), null, CancellationToken.None
            });
            var pairType = search.GetNestedType("Pair", BindingFlags.Public | BindingFlags.NonPublic);
            var tryNext = cursor.GetType().GetMethod("TryNext",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new[] { pairType.MakeByRefType(), typeof(CancellationToken) }, null);
            var args = new object[] { null, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token };
            var ok = (bool)tryNext.Invoke(cursor, args);
            var bindings = ok ? (int)pairType.GetField("Bindings", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(args[0]) : 0;
            Record("pair search", ok && bindings > 0, $"veins={group.Count} found={ok} bindings={bindings}");
        }

        private static Array Boxes(Type boxType, ColliderData[] source)
        {
            var list = new List<object>();
            foreach (var mesh in source ?? Array.Empty<ColliderData>())
            {
                if (mesh.shape != EColliderShape.Box) continue;
                var boxArgs = new object[]
                {
                    new NV(mesh.pos.x, mesh.pos.y, mesh.pos.z),
                    new NV(mesh.ext.x, mesh.ext.y, mesh.ext.z),
                    new NQ(mesh.q.x, mesh.q.y, mesh.q.z, mesh.q.w)
                };
                list.Add(Activator.CreateInstance(boxType,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, boxArgs, null));
            }
            var array = Array.CreateInstance(boxType, list.Count);
            for (var i = 0; i < list.Count; ++i) array.SetValue(list[i], i);
            return array;
        }

        // A miner prebuild carries its vein ids in parameters; vein collectors
        // reserve the first 2048 slots. Building one without them overflows.
        private static int BuildMinerPrebuild(PlanetFactory factory, Player player, bool white, out int prebuildOut)
        {
            prebuildOut = 0;
            var item = LDB.items.Select(LargeProto);
            var desc = item.prefabDesc;
            var offset = desc.isVeinCollector ? 2048 : 0;
            var veins = factory.veinPool;
            for (var i = 1; i < factory.veinCursor && i < veins.Length; ++i)
            {
                ref var vein = ref veins[i];
                if (vein.id != i || vein.type == EVeinType.None || vein.type == EVeinType.Oil) continue;
                var pos = vein.pos.normalized * (factory.planet.realRadius + 0.2f);
                var rot = Maths.SphericalRotation(pos, 0f);
                var pose = new Pose(pos, rot);
                var ids = new List<int>();
                for (var j = 1; j < factory.veinCursor && j < veins.Length; ++j)
                    if (veins[j].id == j && veins[j].type == vein.type && MinerComponent.IsTargetVeinInRange(veins[j].pos, pose, desc))
                        ids.Add(veins[j].id);
                if (ids.Count == 0) continue;
                var parameters = new int[offset + ids.Count];
                for (var k = 0; k < ids.Count; ++k) parameters[offset + k] = ids[k];
                var prebuild = factory.AddPrebuildDataWithComponents(new PrebuildData
                {
                    protoId = LargeProto, modelIndex = (short)item.ModelIndex, pos = pos, rot = rot, pos2 = pos, rot2 = rot,
                    parameters = parameters, paramCount = parameters.Length, itemRequired = white ? (short)1 : (short)0
                });
                if (prebuild <= 0) continue;
                prebuildOut = prebuild;
                if (white) return 0;
                var entity = 0;
                void OnBuilt(PlanetFactory owner, int newEntity, int oldPrebuild)
                {
                    if (ReferenceEquals(owner, factory) && oldPrebuild == prebuild) entity = newEntity;
                }
                PlanetFactory.onFactoryBuildEntity += OnBuilt;
                try { factory.BuildFinally(player, prebuild, true, false); }
                finally { PlanetFactory.onFactoryBuildEntity -= OnBuilt; }
                if (entity > 0 && factory.entityPool[entity].minerId > 0) return entity;
            }
            return 0;
        }

        // A white ghost with nothing left to draw from must raise the shortfall
        // dialog, name the missing miner, and switch the option off on confirm.
        private void CheckDialog(PlanetFactory factory, Player player, BepInEx.Configuration.ConfigEntry<bool> supply, bool hasEntry)
        {
            BuildMinerPrebuild(factory, player, white: true, out var ghost);
            if (ghost <= 0) { Record("dialog", false, "could not create a white prebuild"); return; }
            var prior = supply.Value;
            try
            {
                supply.Value = true;
                var supplyType = ResolveType("AutoMiner.PrebuildSupply");
                supplyType.GetField("shortfallSince", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, Time.unscaledTime - 5f);
                // Call the shortfall report directly: with stock available Tick would
                // fund the ghost first and no dialog would be due.
                var shortfall = supplyType.GetMethod("Shortfall", BindingFlags.NonPublic | BindingFlags.Static);
                shortfall?.Invoke(null, new object[] { player, factory, Time.unscaledTime });
                var box = UIMessageBox.TopMessage();
                var body = box?.m_MessageText;
                var shown = body != null && body.text != null && body.text.Contains("缺少");
                Record("dialog", shown, shown ? body.text.Replace("\n", " | ") : "no shortfall dialog");
                UIMessageBox.CloseAllMessage();
            }
            finally
            {
                supply.Value = prior;
                try { factory.RemovePrebuildWithComponents(ghost); } catch { }
            }
        }

        // Exercise the automatic trigger entry point (RequestAutoCover) with a
        // real built miner's vein ids. The plugin creates the PowerWork; this
        // test drives its Tick just as LateUpdate would (no confirmation in auto).
        private void CheckPowerAuto(PlanetFactory factory, Player player)
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var seeds = new HashSet<int>();
            var es = factory.entityPool;
            for (var i = 1; i < factory.entityCursor && i < es.Length && seeds.Count == 0; ++i)
            {
                ref var e = ref es[i];
                if (e.id != i || e.minerId <= 0) continue;
                var d = LDB.items.Select(e.protoId)?.prefabDesc;
                if (d == null || (!d.veinMiner && !d.oilMiner)) continue;
                if (e.minerId >= factory.factorySystem.minerPool.Length) continue;
                ref var m = ref factory.factorySystem.minerPool[e.minerId];
                if (m.id != e.minerId || m.veins == null) continue;
                for (var k = 0; k < m.veinCount && k < m.veins.Length; ++k)
                    if (m.veins[k] > 0) seeds.Add(m.veins[k]);
            }
            if (seeds.Count == 0) { Record("power auto", false, "no built miner with vein seeds"); return; }
            var plugin = AutoMinerInstance();
            var request = plugin.GetType().GetMethod("RequestAutoCover", F);
            if (request == null) { Record("power auto", false, "RequestAutoCover missing"); return; }
            request.Invoke(plugin, new object[] { player, factory.planet, seeds });
            var workField = plugin.GetType().GetField("powerWork", F);
            var work = workField?.GetValue(plugin);
            if (work == null) { Record("power auto", false, "RequestAutoCover did not create PowerWork"); return; }
            var type = work.GetType();
            // The live entry's allowed() gate correctly waits for window focus.
            // The hidden sandbox may not own focus, so keep the entry check and
            // drive a fresh identical work with allowed=true for the geometry.
            var autoEntry = work != null;
            try { type.GetMethod("Dispose", F)?.Invoke(work, null); } catch { }
            work = Activator.CreateInstance(type, F, null, new object[]
            {
                player, factory.planet, 2201, false, seeds, (Func<bool>)(() => true)
            }, null);
            workField.SetValue(plugin, work);
            var tick = type.GetMethod("Tick", F);
            var awaiting = type.GetProperty("AwaitingConfirmation", F);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var done = false;
            var spins = 0;
            while (!done && watch.Elapsed.TotalSeconds < 40 && spins++ < 200000)
            {
                done = (bool)tick.Invoke(work, null);
                if (!done && awaiting != null && (bool)awaiting.GetValue(work))
                { Record("power auto", false, "unexpected confirmation in auto mode"); return; }
            }
            int Read(string name) => (int)type.GetField(name, F)!.GetValue(work);
            var field = type.GetField("sites", F);
            var sites = field?.GetValue(work);
            var count = sites == null ? 0 : (int)field.FieldType.GetProperty("Count")!.GetValue(sites);
            var failed = Read("failedCommit");
            var missing = Read("planMissing");
            var committed = Read("committed");
            var ghosts = new List<int>();
            for (var id = 1; id < factory.prebuildCursor && id < factory.prebuildPool.Length; ++id)
            {
                ref var ghost = ref factory.prebuildPool[id];
                if (ghost.id == id && !ghost.isDestroyed && ghost.protoId == 2201) ghosts.Add(id);
            }
            foreach (var id in ghosts)
            {
                if (id >= factory.prebuildCursor || factory.prebuildPool[id].id != id) continue;
                factory.prebuildPool[id].itemRequired = 0;
                try { factory.BuildFinally(player, id); } catch { }
            }
            var ps = factory.powerSystem;
            var nodes = 0;
            var networks = new HashSet<int>();
            for (var id = 1; id < ps.nodeCursor && id < ps.nodePool.Length; ++id)
            {
                ref var node = ref ps.nodePool[id];
                if (node.id != id) continue;
                ++nodes;
                if (node.networkId > 0) networks.Add(node.networkId);
            }
            var miners = 0;
            var powered = 0;
            for (var i = 1; i < factory.entityCursor && i < es.Length; ++i)
            {
                ref var e = ref es[i];
                if (e.id != i || e.minerId <= 0) continue;
                var p = LDB.items.Select(e.protoId)?.prefabDesc;
                if (p == null || (!p.veinMiner && !p.oilMiner)) continue;
                ++miners;
                if (e.powerConId > 0 && e.powerConId < ps.consumerPool.Length &&
                    ps.consumerPool[e.powerConId].networkId > 0) ++powered;
            }
            var ok = done && count > 0 && committed == count && failed == 0 && missing == 0 && miners > 0 &&
                powered == miners && networks.Count == 1;
            Record("power auto", ok && autoEntry,
                $"entry={autoEntry} seeds={seeds.Count} done={done} sites={count} committed={committed} failed={failed} missing={missing} nodes={nodes} networks={networks.Count} powered={powered}/{miners} seconds={watch.Elapsed.TotalSeconds:F1}");
            try { plugin.GetType().GetMethod("FinishPowerWork", F)?.Invoke(plugin, null); } catch { }
        }

        // Create a second, deliberately isolated grid node, then let Complete grid
        // merge it with the existing network through real validated bridge nodes.
        private void CheckPowerMerge(PlanetFactory factory, Player player)
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var ps = factory.powerSystem;
            var existing = new List<UnityEngine.Vector3>();
            var beforeNets = new HashSet<int>();
            for (var id = 1; id < ps.nodeCursor && id < ps.nodePool.Length; ++id)
            {
                ref var node = ref ps.nodePool[id];
                if (node.id != id) continue;
                var e = node.entityId;
                if (e <= 0 || e >= factory.entityCursor) continue;
                existing.Add(factory.entityPool[e].pos);
                if (node.networkId > 0) beforeNets.Add(node.networkId);
            }
            if (existing.Count == 0) { Record("power merge", false, "no existing power node"); return; }
            var chosen = UnityEngine.Vector3.zero;
            var dir = existing[0].normalized;
            var lateral = UnityEngine.Vector3.Cross(dir, UnityEngine.Vector3.up);
            if (lateral.sqrMagnitude < 1e-4f) lateral = UnityEngine.Vector3.right;
            lateral.Normalize();
            var radius = factory.planet.realRadius + 0.2f;
            for (var step = 0; step < 20 && chosen == UnityEngine.Vector3.zero; ++step)
            {
                var turn = (50f + step * 5f) / radius * Mathf.Rad2Deg;
                var d = UnityEngine.Quaternion.AngleAxis(turn, lateral) * dir;
                for (var side = 0; side < 4 && chosen == UnityEngine.Vector3.zero; ++side)
                {
                    var d2 = UnityEngine.Quaternion.AngleAxis(side * 90f, dir) * d;
                    var candidate = d2.normalized * radius;
                    var isolated = true;
                    foreach (var p in existing)
                        if ((p.normalized - d2.normalized).magnitude * radius < 50f) { isolated = false; break; }
                    if (isolated) chosen = candidate;
                }
            }
            if (chosen == UnityEngine.Vector3.zero) { Record("power merge", false, "no isolated candidate direction"); return; }
            var item = LDB.items.Select(2201);
            var rot = Maths.SphericalRotation(chosen.normalized, 0f);
            var pre = factory.AddPrebuildDataWithComponents(new PrebuildData
            {
                protoId = 2201, modelIndex = (short)item.ModelIndex, pos = chosen, rot = rot, pos2 = chosen, rot2 = rot
            });
            var towerEntity = 0;
            void OnBuilt(PlanetFactory owner, int newEntity, int oldPrebuild)
            {
                if (ReferenceEquals(owner, factory) && oldPrebuild == pre) towerEntity = newEntity;
            }
            PlanetFactory.onFactoryBuildEntity += OnBuilt;
            try { if (pre > 0) factory.BuildFinally(player, pre); }
            finally { PlanetFactory.onFactoryBuildEntity -= OnBuilt; }
            var newNet = towerEntity > 0 ? ps.nodePool[factory.entityPool[towerEntity].powerNodeId].networkId : 0;
            if (newNet <= 0 || beforeNets.Contains(newNet))
            { Record("power merge", false, $"isolated tower not a second network entity={towerEntity} net={newNet}"); return; }

            // Give the sandbox what an ordinary player would need for a long bridge.
            player.TryAddItemToPackage(2201, 200, 0, false);
            player.TryAddItemToPackage(ItemProto.kTerrainId, 2000, 0, false);
            if (player.sandCount < 10000) player.SetSandCount(10000, ESandSource.Other);
            var fentry = ResolveType("AutoMiner.AutoMinerPlugin")
                .GetProperty("FoundationEnabledEntry", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
            var fvalue = fentry?.GetType().GetProperty("Value");
            var foundationBefore = fvalue == null ? false : (bool)fvalue.GetValue(fentry);
            if (fvalue != null) fvalue.SetValue(fentry, true);

            var type = ResolveType("AutoMiner.PowerWork");
            var work = Activator.CreateInstance(type, F, null,
                new object[] { player, factory.planet, 2201, true, null, new Func<bool>(() => true) }, null);
            var tick = type.GetMethod("Tick", F);
            var awaiting = type.GetProperty("AwaitingConfirmation", F);
            var confirm = type.GetMethod("Confirm", F);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var done = false;
            var spins = 0;
            while (!done && watch.Elapsed.TotalSeconds < 60 && spins++ < 300000)
            {
                done = (bool)tick.Invoke(work, null);
                if (!done && awaiting != null && (bool)awaiting.GetValue(work)) confirm?.Invoke(work, null);
            }
            int Read(string name) => (int)type.GetField(name, F)!.GetValue(work);
            var field = type.GetField("sites", F);
            var sites = field?.GetValue(work);
            var count = sites == null ? 0 : (int)field.FieldType.GetProperty("Count")!.GetValue(sites);
            var failed = Read("failedCommit");
            var missing = Read("planMissing");
            var committed = Read("committed");
            var ghosts = new List<int>();
            for (var id = 1; id < factory.prebuildCursor && id < factory.prebuildPool.Length; ++id)
            {
                ref var ghost = ref factory.prebuildPool[id];
                if (ghost.id == id && !ghost.isDestroyed && ghost.protoId == 2201) ghosts.Add(id);
            }
            foreach (var id in ghosts)
            {
                if (id >= factory.prebuildCursor || factory.prebuildPool[id].id != id) continue;
                factory.prebuildPool[id].itemRequired = 0;
                try { factory.BuildFinally(player, id); } catch { }
            }
            var afterNets = new HashSet<int>();
            var nodeCount = 0;
            for (var id = 1; id < ps.nodeCursor && id < ps.nodePool.Length; ++id)
            {
                ref var node = ref ps.nodePool[id];
                if (node.id != id) continue;
                ++nodeCount;
                if (node.networkId > 0) afterNets.Add(node.networkId);
            }
            var ok = done && count > 0 && committed == count && failed == 0 && missing == 0 && afterNets.Count == 1;
            Record("power merge", ok,
                $"beforeNets={beforeNets.Count} afterNets={afterNets.Count} nodes={nodeCount} sites={count} committed={committed} failed={failed} missing={missing} seconds={watch.Elapsed.TotalSeconds:F1}");
            if (fvalue != null) fvalue.SetValue(fentry, foundationBefore);
            try { type.GetMethod("Dispose", F)?.Invoke(work, null); } catch { }
        }

        // Real-game probe for deposit-grid work: drive the actual PowerWork entry
        // in this sandbox, accept its read-only estimate, finalize the queued
        // ghosts with vanilla BuildFinally, then read the live PowerSystem to
        // prove the built miners joined one network.
        private void CheckPowerGrid(PlanetFactory factory, Player player)
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var type = ResolveType("AutoMiner.PowerWork");
            var work = Activator.CreateInstance(type, F, null,
                new object[] { player, factory.planet, 2201, true, null, new Func<bool>(() => true) }, null);
            var tick = type.GetMethod("Tick", F) ?? throw new MissingMethodException("PowerWork.Tick");
            var awaiting = type.GetProperty("AwaitingConfirmation", F);
            var confirm = type.GetMethod("Confirm", F);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var done = false;
            var spins = 0;
            while (!done && watch.Elapsed.TotalSeconds < 40 && spins++ < 200000)
            {
                done = (bool)tick.Invoke(work, null);
                if (!done && awaiting != null && (bool)awaiting.GetValue(work)) confirm?.Invoke(work, null);
            }
            var field = type.GetField("sites", F);
            var sites = field?.GetValue(work);
            var count = sites == null ? 0 : (int)field.FieldType.GetProperty("Count")!.GetValue(sites);
            int Read(string name) => (int)type.GetField(name, F)!.GetValue(work);
            var failed = Read("failedCommit");
            var missing = Read("planMissing");
            var committed = Read("committed");
            // Sandbox may have no Tesla items yet: fund the queued ghosts and call
            // the same BuildFinally a drone would, so PowerSystem really updates.
            var ghosts = new List<int>();
            for (var id = 1; id < factory.prebuildCursor && id < factory.prebuildPool.Length; ++id)
            {
                ref var ghost = ref factory.prebuildPool[id];
                if (ghost.id == id && !ghost.isDestroyed && ghost.protoId == 2201) ghosts.Add(id);
            }
            foreach (var id in ghosts)
            {
                if (id >= factory.prebuildCursor || factory.prebuildPool[id].id != id) continue;
                factory.prebuildPool[id].itemRequired = 0;
                try { factory.BuildFinally(player, id); } catch { }
            }
            var ps = factory.powerSystem;
            var nodes = 0;
            var networks = new HashSet<int>();
            for (var id = 1; id < ps.nodeCursor && id < ps.nodePool.Length; ++id)
            {
                ref var node = ref ps.nodePool[id];
                if (node.id != id) continue;
                ++nodes;
                if (node.networkId > 0) networks.Add(node.networkId);
            }
            var miners = 0;
            var powered = 0;
            var es = factory.entityPool;
            for (var i = 1; i < factory.entityCursor && i < es.Length; ++i)
            {
                ref var e = ref es[i];
                if (e.id != i || e.minerId <= 0) continue;
                var p = LDB.items.Select(e.protoId)?.prefabDesc;
                if (p == null || (!p.veinMiner && !p.oilMiner)) continue;
                ++miners;
                if (e.powerConId > 0 && e.powerConId < ps.consumerPool.Length &&
                    ps.consumerPool[e.powerConId].networkId > 0) ++powered;
            }
            var ok = done && committed == count && failed == 0 && missing == 0 && miners > 0 &&
                powered == miners && networks.Count == 1;
            Record("power idempotent", ok,
                $"done={done} sites={count} committed={committed} failed={failed} missing={missing} nodes={nodes} networks={networks.Count} powered={powered}/{miners} seconds={watch.Elapsed.TotalSeconds:F1}");
            try { type.GetMethod("Dispose", F)?.Invoke(work, null); } catch { }
        }

        private static object AutoMinerInstance() =>
            Chainloader.PluginInfos.TryGetValue("TTenYX.dsp.AutoMiner", out var info) ? info.Instance : null;

        // Captures the main window and the shortfall dialog so a UI change can be
        // reviewed without asking the player to reproduce it by hand.
        private void CapturePanel()
        {
            if (!captureShot)
            {
                SetPanelRequest(false);
                var panel = LiveField(AutoMinerInstance(), "panel");
                if (!(bool)LiveProp(panel, "IsOpen")) OpenPanelViaIntent();
                captureShot = true;
                captureFrames = 0;
                return;
            }
            if (++captureFrames < 20) return;
            if (captureFrames == 20) { ScreenShot("panel.png"); return; }
            if (captureFrames < 40) return;
            captureFrames = 0;
            captureShot = true;
            OpenSettingsWindow();
            stage = Stage.CaptureSettings;
        }

        private void CaptureSettings()
        {
            if (++captureFrames < 20) return;
            ScreenShot("settings.png");
            SetPanelRequest(false);
            captureShot = false;
            captureFrames = 0;
            stage = Stage.CaptureDialog;
        }

        private void OpenSettingsWindow()
        {
            try
            {
                var panel = ResolveType("AutoMiner.NativePanel");
                var plugin = AutoMinerInstance();
                var target = plugin == null ? null : plugin.GetType()
                    .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Select(f => f.GetValue(plugin)).FirstOrDefault(v => v != null && panel.IsInstanceOfType(v));
                panel.GetMethod("OpenSettings", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(target, null);
            }
            catch (Exception error) { Logger.LogWarning("[selftest] settings open failed: " + error.Message); }
        }

        private void CaptureDialog()
        {
            if (!captureShot)
            {
                BuildMinerPrebuild(GameMain.data.localLoadedPlanetFactory, GameMain.mainPlayer, white: true, out dialogGhost);
                var supply = ResolveType("AutoMiner.AutoMinerPlugin")
                    .GetProperty("AutoSupplyEnabled", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                var type = ResolveType("AutoMiner.PrebuildSupply");
                type.GetField("shortfallSince", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, Time.unscaledTime - 5f);
                type.GetMethod("Shortfall", BindingFlags.NonPublic | BindingFlags.Static)
                    ?.Invoke(null, new object[] { GameMain.mainPlayer, GameMain.data.localLoadedPlanetFactory, Time.unscaledTime });
                captureShot = true;
                captureFrames = 0;
                return;
            }
            if (++captureFrames < 4) return;
            if (captureFrames == 4) ScreenShot("dialog.png");
            if (captureFrames < 24) return;
            UIMessageBox.CloseAllMessage();
            try { GameMain.data.localLoadedPlanetFactory.RemovePrebuildWithComponents(dialogGhost); } catch { }
            captureShot = false;
            if (IsIsolatedHotkeyRun()) stage = Stage.Hotkeys;
            else Finish(fail == 0);
        }

        private void ScreenShot(string name)
        {
            try { UnityEngine.ScreenCapture.CaptureScreenshot(Path.Combine(Dir, name)); }
            catch (Exception error) { Logger.LogWarning("[selftest] screenshot failed: " + error.Message); }
        }

        private static void SetPanelRequest(bool value) =>
            ResolveType("AutoMiner.AutoMinerPlugin")
                .GetField("RequestPanelOpen", BindingFlags.Static | BindingFlags.NonPublic)
                ?.SetValue(null, value);

        private void Safe(string name, Action action)
        {
            try { action(); }
            catch (Exception error) { Record(name, false, error.GetType().Name + ": " + error.Message); }
        }

        private static int BuildBox(PlanetFactory factory, Player player, out int storageId)
        {
            storageId = 0;
            var item = LDB.items.Select(BoxProto);
            if (item == null) return 0;
            var pos = player.position.normalized * (factory.planet.realRadius + 0.2f);
            var data = new PrebuildData
            {
                protoId = BoxProto, modelIndex = (short)item.ModelIndex, pos = pos,
                rot = Maths.SphericalRotation(pos, 0f), pos2 = pos, rot2 = Maths.SphericalRotation(pos, 0f)
            };
            var prebuild = factory.AddPrebuildDataWithComponents(data);
            if (prebuild <= 0) return 0;
            var entity = 0;
            void OnBuilt(PlanetFactory owner, int newEntity, int oldPrebuild)
            {
                if (ReferenceEquals(owner, factory) && oldPrebuild == prebuild) entity = newEntity;
            }
            PlanetFactory.onFactoryBuildEntity += OnBuilt;
            try { factory.BuildFinally(player, prebuild, true, false); }
            finally { PlanetFactory.onFactoryBuildEntity -= OnBuilt; }
            if (entity <= 0) return 0;
            storageId = factory.entityPool[entity].storageId;
            return entity;
        }

        private static Type ResolveType(string name)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(name, false);
                if (type != null) return type;
            }
            throw new MissingMemberException(name);
        }

        private static object Invoke(Type type, string method, object[] args) =>
            type.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, args)
            ?? throw new MissingMethodException(type.FullName + "." + method);

        private void Record(string name, bool ok, string detail)
        {
            lines.Add($"{(ok ? "PASS" : "FAIL")} {name} :: {detail}");
            if (ok) pass++; else fail++;
            Logger.LogInfo($"[selftest] {(ok ? "PASS" : "FAIL")} {name} :: {detail}");
        }

        private void Finish(bool ok)
        {
            CleanupDepositProbe();
            CleanupHotkeys();
            stage = Stage.Done;
            WriteReport();
            Logger.LogInfo($"[selftest] finished ok={ok && fail == 0}");
            Application.Quit();
        }

        private void WriteReport()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                lines.Add($"SUMMARY PASS={pass} FAIL={fail}");
                File.WriteAllLines(Report, lines, new UTF8Encoding(false));
            }
            catch (Exception error) { Logger.LogError(error); }
        }
    }
}
