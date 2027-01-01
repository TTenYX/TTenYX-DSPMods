using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DarkFogWorkshop.Live;

// Never shipped. Drives only public game UI entry points and reads the real plugin via reflection.
[BepInPlugin("com.ttenyx.darkfogworkshop.live", "DarkFogWorkshop.Live", "0.1.0")]
[BepInDependency("TTenYX.DSP.DarkFogWorkshop", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class LiveProbe : BaseUnityPlugin
{
    private const int Seed = 20261227;
    private const int StationProto = 2103;
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private enum Stage
    {
        Menu = -1, World = 0, Empty = 1, HoverEmpty = 2, Storage = 3, Dialog = 4,
        CancelAction = 5, CancelWait = 6, DialogAgain = 7, StaleWait = 8,
        EnableDialog = 9, EnableWait = 10, EnabledTip = 11, Prices = 12,
        English = 13, LiveTick = 14, DisableAction = 15, DisabledWait = 16, Cleanup = 17, EnableClick = 18,
        PickerOpen = 19, PickerCheck = 20, PickerClose = 21, PickerClosed = 22,
        BatchSetup, BatchWait, CapacitySetup, CapacityWait, InboundSetup, InboundWait,
    }

    private string request, root, evidence, savePath, report, shotName;
    private int pid, passes, menuFrames, shotNext, startTick, beforeMatrix, beforeOutputs;
    private int startPropertyConsumption, startHistoryConsumption, afterPropertyConsumption;
    private int propertyAtLiveStart;
    private long simulatedSeed;
    private long sampleTick;
    private int layoutFrame = -1;
    private float deadline, phaseTime, shotTime;
    private bool owned, finished, waitingForPng, languageSwitched;
    private Stage stage = Stage.Menu;
    private int phaseFrame, shotFrame;
    private GameDesc world;
    private PlanetFactory factory;
    private Player player;
    private StationComponent station;
    private UIStationWindow window;
    private UIButton help, meta;
    private GameObject metaBar;
    private Text status;
    private Image metaCheck;
    private UIMessageBox dialog;
    private BaseUnityPlugin main;
    private static int blockedSaves;

    private static string Normal(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');
    private static bool Same(string a, string b) => string.Equals(Normal(a), Normal(b), StringComparison.OrdinalIgnoreCase);
    private static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
    }

    private void Awake()
    {
        request = Environment.GetEnvironmentVariable("DFW_LIVE_RUN");
        if (!Guid.TryParseExact(request, "N", out var id) || request != id.ToString("N")) return;
        root = Path.Combine(@"X:\DarkFogWorkshop-Isolated", request);
        string game = Path.Combine(root, "game");
        string plugins = Path.Combine(root, "TEST", "BepInEx", "plugins");
        using var self = Process.GetCurrentProcess();
        pid = self.Id;
        if (!Same(Application.dataPath, Path.Combine(game, "DSPGAME_Data")) || !Same(Directory.GetCurrentDirectory(), game) ||
            !Same(Paths.PluginPath, plugins) || !Same(Info.Location, Path.Combine(plugins, "DarkFogWorkshop.Live", "DarkFogWorkshop.Live.dll")) ||
            File.ReadAllText(Path.Combine(root, "RUN_TESTS")).Trim() != request + ":" + pid) return;
        evidence = Path.Combine(root, "evidence");
        report = Path.Combine(evidence, "selftest.log");
        savePath = Path.Combine(root, "documents", "Dyson Sphere Program", "Save");
        owned = true;
        deadline = Time.realtimeSinceStartup + 180f;
        try
        {
            File.WriteAllText(report, $"request={request}\npid={pid}\nmode=isolated-memory-world\n", Utf8);
            new Harmony(Info.Metadata.GUID).Patch(AccessTools.Method(typeof(GameSave), nameof(GameSave.SaveCurrentGame)),
                prefix: new HarmonyMethod(typeof(LiveProbe), nameof(RejectSave)));
            GameSave.dontSaveToLastExit = true;
            State("BOOT");
        }
        catch (Exception error) { Finish(error); }
    }

    private static bool RejectSave() { blockedSaves++; return false; }
    private void State(string value) => File.WriteAllText(Path.Combine(evidence, "state.txt"), $"request={request}\nstate={value}\n", Utf8);
    private void Log(string line) => File.AppendAllText(report, line + "\n", Utf8);
    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }
    private void Pass(string label, string detail)
    {
        Log($"PASS {label} :: {detail} screen={Screen.width}x{Screen.height}");
        passes++;
    }

    private void VerifyMenu()
    {
        string docs = Path.Combine(root, "documents");
        Require(Same(GameConfig.overrideDocumentFolder, docs) && Same(GameConfig.gameSaveFolder, savePath) &&
                Same(GameConfig.gameDocumentFolder, Path.GetDirectoryName(savePath)) && !HasSave(), "private documents/save root mismatch");
        Require(GameConfig.gameVersion.Build == 29659 && Localization.isZHCN, "unexpected game build or initial language");
        string assembly = Path.Combine(Paths.ManagedPath, "Assembly-CSharp.dll");
        Require(Same(assembly, Path.Combine(Application.dataPath, "Managed", "Assembly-CSharp.dll")), "wrong Managed path");
        Require(Chainloader.PluginInfos.TryGetValue("TTenYX.DSP.DarkFogWorkshop", out var info) && info.Instance != null &&
                info.Metadata.Version.ToString() == "1.1.8" &&
                Same(info.Location, Path.Combine(Paths.PluginPath, "TTenYX-DarkFogWorkshop", "DarkFogWorkshop.dll")),
                "DarkFogWorkshop plugin not loaded from the private profile");
        main = info.Instance;
        string mainHash = Hash(info.Location), probeHash = Hash(Info.Location), gameHash = Hash(assembly);
        string build = main.GetType().Assembly.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 8);
        Log($"build={GameConfig.gameVersion.ToFullString()}\nmain_build={build}\nmain_sha256={mainHash}\nself_sha256={probeHash}\nAssembly-CSharp SHA256={gameHash}\nsave_folder={Normal(GameConfig.gameSaveFolder)}");
        Require(mainHash == Environment.GetEnvironmentVariable("DFW_LIVE_MAIN") &&
                probeHash == Environment.GetEnvironmentVariable("DFW_LIVE_PROBE") &&
                gameHash == Environment.GetEnvironmentVariable("DFW_LIVE_GAME"), "DLL hash mismatch");
        Pass("isolation", $"private paths, empty save folder, DarkFogWorkshop build={build}");
    }

    private bool HasSave() => Directory.GetFiles(savePath, "*.dsv", SearchOption.AllDirectories).Length != 0 ||
                              Directory.GetFiles(savePath, "*.moddsv", SearchOption.AllDirectories).Length != 0;

    private object CallPlugin(string typeName, string methodName, params object[] args)
    {
        Type type = main.GetType().Assembly.GetType("DarkFogWorkshop." + typeName, true);
        MethodInfo method = type.GetMethod(methodName, F);
        Require(method != null, $"missing plugin method {typeName}.{methodName}");
        return method.Invoke(null, args);
    }

    private bool Enabled() => (bool)CallPlugin("DarkFogWorkshopPatch", "IsMetadataExchangeEnabled", station);
    private bool Unavailable() => (bool)CallPlugin("DarkFogWorkshopPatch", "MetadataUnavailable", station);
    private static PointerEventData Pointer() => new(EventSystem.current);

    private void Next(Stage next)
    {
        stage = next;
        phaseFrame = Time.frameCount;
        phaseTime = Time.realtimeSinceStartup;
        layoutFrame = -1;
    }

    private bool Wait(int frames, float seconds) =>
        Time.frameCount - phaseFrame >= frames && Time.realtimeSinceStartup - phaseTime >= seconds;

    private void Shot(string name, Stage next)
    {
        shotName = name;
        shotNext = (int)next;
        shotFrame = Time.frameCount;
        shotTime = Time.realtimeSinceStartup;
        waitingForPng = true;
        ScreenCapture.CaptureScreenshot(Path.Combine(evidence, name + ".png"));
    }

    private void Update()
    {
        if (!owned) return;
        GameSave.dontSaveToLastExit = true;
        if (finished) return;
        try
        {
            Require(Time.realtimeSinceStartup < deadline, $"timeout stage={stage}");
            Require(!GameMain.errored && blockedSaves == 0 && string.IsNullOrEmpty(DSPGame.LoadFile), "game error, save attempt or file load");
            if (waitingForPng)
            {
                // CaptureScreenshot runs at frame end; keep the same view until it is written.
                if (stage == Stage.Prices) VFInput.shift = true;
                string png = Path.Combine(evidence, shotName + ".png");
                var file = new FileInfo(png);
                if (Time.frameCount - shotFrame < 3 || !file.Exists || file.Length < 10240)
                {
                    Require(Time.realtimeSinceStartup - shotTime < 8f, $"screenshot not written: {shotName}");
                    return;
                }
                waitingForPng = false;
                Next((Stage)shotNext);
                return;
            }
            Tick();
        }
        catch (Exception error) { Finish(error); }
    }

    private void Tick()
    {
        switch (stage)
        {
            case Stage.Menu:
                if (!VFPreload.dbDone || UIRoot.instance?.uiMainMenu?.active != true || UIMessageBox.TopMessage() != null ||
                    (DSPGame.Game != null && !DSPGame.MenuDemoLoaded) || ++menuFrames < 20) return;
                VerifyMenu();
                world = new GameDesc();
                world.SetForNewGame(UniverseGen.algoVersion, Seed, 32, 1, 1f);
                world.isSandboxMode = false;
                world.isPeaceMode = true;
                world.achievementEnable = false;
                world.goalLevel = EGoalLevel.Off;
                State("NEW_WORLD");
                Next(Stage.World);
                DSPGame.StartGameSkipPrologue(world);
                return;

            case Stage.World:
                if (!GameMain.isRunning || DSPGame.IsMenuDemo || GameMain.data?.localLoadedPlanetFactory == null ||
                    GameMain.mainPlayer?.factory == null || GameMain.gameTick < 2 || UIRoot.instance?.uiGame?.active != true) return;
                Require(ReferenceEquals(GameMain.data.gameDesc, world) && !world.isSandboxMode && world.isPeaceMode &&
                        world.galaxySeed == Seed && Same(GameConfig.gameSaveFolder, savePath), "not the private in-memory world");
                if (GameMain.isPaused || GameMain.isFullscreenPaused || UIMessageBox.TopMessage() != null) return;
                Require(DSPGame.propertySystem.GetItemTotalProduction(6001) == 0 &&
                        DSPGame.propertySystem.GetItemTotalConsumption(6001) == 0, "private property system was not empty");
                simulatedSeed = GameMain.data.GetClusterSeedKey() ^ 0x5A5A5A5A5A5A5A5AL;
                DSPGame.propertySystem.SetItemProduction(simulatedSeed, 6001, 60000);
                Require(DSPGame.propertySystem.GetItemAvaliableProperty(GameMain.data.GetClusterSeedKey(), 6001) == 60000,
                        "could not install the isolated simulated metadata balance");
                BuildStation();
                startPropertyConsumption = DSPGame.propertySystem.GetItemConsumption(GameMain.data.GetClusterSeedKey(), 6001);
                startHistoryConsumption = GameMain.history.propertyData.GetItemConsumption(6001);
                Require(startPropertyConsumption == 0 && startHistoryConsumption == 0, "fixture began with nonzero metadata consumption");
                Pass("world", $"seed={Seed} private_memory=true simulated_metadata=60000 tick={GameMain.gameTick} station={station.id} entity={station.entityId}");
                Next(Stage.Empty);
                return;

            case Stage.Empty:
                if (!Wait(8, 0.25f)) return;
                Require(window != null && window.active && window.stationId == station.id, "station window did not open");
                Require(help != null && help.gameObject.activeInHierarchy, "help button not active on empty station");
                Require(metaBar != null && !metaBar.activeSelf && status != null && !status.gameObject.activeSelf,
                        "empty station should hide refill and status controls");
                help.OnPointerEnter(Pointer());
                Next(Stage.HoverEmpty);
                return;

            case Stage.HoverEmpty:
                {
                    var tip = ShownTip(help);
                    if (tip == null)
                    {
                        Require(Time.realtimeSinceStartup - phaseTime < 3f, "native empty-station tooltip did not appear");
                        return;
                    }
                    if (!Wait(5, 0.35f)) return;
                    string title = tip.titleComp.text, body = tip.subTextComp.text;
                    if (!title.Contains("设置方法") || !body.Contains("本地需求")) return;
                    Require(body.Contains("第 1 格选择科学矩阵") && body.Contains("本地仓储") && body.Contains("按住 Shift"),
                        "empty-station setup tooltip incomplete: " + body);
                    Require(tip.titleComp.isActiveAndEnabled && tip.subTextComp.isActiveAndEnabled,
                        "empty-station native labels are hidden");
                    CheckTipStyle(tip);
                    Require(Inside(tip, out string bounds), "empty-station tooltip outside screen: " + bounds);
                    Pass("empty-help", $"native=UISimpleGeneralTip width={tip.trans.rect.width:0} title=[{title}] {bounds}");
                    Pass("tooltip-style", $"title={tip.titleComp.color} body={tip.subTextComp.color} " +
                        $"font={tip.titleComp.fontStyle} material={tip.titleComp.material.name}");
                    CheckFrame(tip);
                    Pass("native-frame", "MessageBox VE body, border and shadow; private blur material; original template untouched");
                    Shot("empty-help", Stage.PickerOpen);
                    return;
                }

            case Stage.PickerOpen:
                help.OnPointerExit(Pointer());
                {
                    var storageUis = (UIStationStorage[])AccessTools.Field(typeof(UIStationWindow), "storageUIs")?.GetValue(window);
                    Require(storageUis != null && storageUis.Length > 0 && storageUis[0].selectItemButton != null,
                        "station storage item-picker button missing");
                    storageUis[0].selectItemButton.OnPointerClick(Pointer());
                }
                Next(Stage.PickerCheck);
                return;

            case Stage.PickerCheck:
                {
                    UIItemPicker picker = UIRoot.instance?.uiGame?.itemPicker;
                    if (picker == null || !picker.active)
                    {
                        Require(Time.realtimeSinceStartup - phaseTime < 3f, "station storage item picker did not open");
                        return;
                    }
                    var protoArray = (ItemProto[])AccessTools.Field(typeof(UIItemPicker), "protoArray")?.GetValue(picker);
                    var indexArray = (uint[])AccessTools.Field(typeof(UIItemPicker), "indexArray")?.GetValue(picker);
                    int currentType = (int)(AccessTools.Field(typeof(UIItemPicker), "currentType")?.GetValue(picker) ?? 0);
                    Require(protoArray != null && indexArray != null && currentType == 1,
                        "item picker arrays or item page unavailable");
                    Require(!UIItemPicker.showAll, "fixture expected showAll=false in this non-sandbox world");
                    int[] ids = { 5201, 5202, 5203, 5204, 5205, 5206 };
                    int[] expectedSlots = { 104, 106, 108, 107, 11, 105 };
                    var found = new int[ids.Length];
                    for (int k = 0; k < ids.Length; k++) found[k] = -1;
                    for (int i = 0; i < Math.Min(112, protoArray.Length); i++)
                    {
                        ItemProto proto = protoArray[i];
                        if (proto == null) continue;
                        for (int k = 0; k < ids.Length; k++)
                            if (proto.ID == ids[k]) found[k] = i;
                    }
                    var detail = new StringBuilder();
                    for (int k = 0; k < ids.Length; k++)
                    {
                        Require(found[k] >= 0, $"Dark Fog item {ids[k]} missing from station picker (showAll={UIItemPicker.showAll})");
                        Require(found[k] < indexArray.Length && indexArray[found[k]] != 0,
                            $"Dark Fog item {ids[k]} has no icon index");
                        Require(found[k] == expectedSlots[k],
                            $"Dark Fog item {ids[k]} at slot {found[k]}, expected {expectedSlots[k]}");
                        if (k > 0) detail.Append(',');
                        detail.Append(ids[k]).Append('@').Append(found[k]);
                    }
                    Pass("picker-darkfog", $"station picker showAll={UIItemPicker.showAll} page={currentType} items={detail}");
                    Shot("picker-darkfog", Stage.PickerClose);
                    return;
                }

            case Stage.PickerClose:
                UIItemPicker.Close();
                Next(Stage.PickerClosed);
                return;

            case Stage.PickerClosed:
                if (UIItemPicker.isOpened)
                {
                    Require(Time.realtimeSinceStartup - phaseTime < 3f, "station picker did not close");
                    return;
                }
                Next(Stage.Storage);
                return;

            case Stage.Storage:
                help.OnPointerExit(Pointer());
                ConfigureStorage();
                Next(Stage.Dialog);
                return;

            case Stage.Dialog:
                if (!Wait(5, 0.2f)) return;
                Require(metaBar.activeInHierarchy && meta != null && meta.gameObject.activeInHierarchy, "refill control not active for storage matrix");
                Require(!metaCheck.enabled && !status.gameObject.activeSelf, "refill should start off with no production status");
                meta.OnPointerClick(Pointer());
                dialog = UIMessageBox.TopMessage();
                Require(dialog != null, "native confirmation dialog did not open");
                Next(Stage.CancelAction);
                return;

            case Stage.CancelAction:
                if (!Wait(6, 0.35f)) return;
                Require(dialog != null && UIMessageBox.TopMessage() == dialog, "confirmation dialog lost");
                string message = dialog.m_MessageText.text;
                Require(dialog.m_TitleText.text.Contains("开启元数据补仓") && dialog.m_Button1.text == "取消" &&
                        dialog.m_Button2.text == "确认开启" && message.Contains("电磁矩阵") && message.Contains("600") &&
                        message.Contains("随全局设置") && message.Contains("在途") && message.Contains("未设材料") &&
                        message.Contains("材料已满") && message.Contains("产出倍率为零") && message.Contains("不可撤销") &&
                        message.Contains("<color=#FFAC72BF>"),
                        "confirmation copy or buttons differ from the approved warning: " + message);
                CheckAchievementWarning(message);
                Pass("confirm-zh", $"title=[{dialog.m_TitleText.text}] cancel=[{dialog.m_Button1.text}] confirm=[{dialog.m_Button2.text}] global_limit=600 inbound_reserved=true");
                Shot("confirm-zh", Stage.CancelWait);
                return;

            case Stage.CancelWait:
                dialog.OnButton1Click();
                Next(Stage.DialogAgain);
                return;

            case Stage.DialogAgain:
                if (!Wait(6, 0.25f)) return;
                Require(!Enabled() && !metaCheck.enabled && UIMessageBox.TopMessage() == null, "Cancel must not enable refill or leave a dialog");
                Pass("cancel", "button 1 cancelled: refill off, check off, dialog popped");
                meta.OnPointerClick(Pointer());
                dialog = UIMessageBox.TopMessage();
                Require(dialog != null, "second confirmation dialog did not open");
                Next(Stage.StaleWait);
                return;

            case Stage.StaleWait:
                if (!Wait(3, 0.05f)) return;
                factory.transport.SetStationStorage(station.id, 0, 6002, 5000, ELogisticStorage.None, ELogisticStorage.None, player);
                Require(station.storage[0].itemId == 6002 && dialog != null && UIMessageBox.TopMessage() == dialog,
                        "matrix change or pending dialog setup failed");
                dialog.OnButton2Click();
                Next(Stage.EnableDialog);
                return;

            case Stage.EnableDialog:
                if (!Wait(5, 0.15f)) return;
                Require(!Enabled() && !metaCheck.enabled && UIMessageBox.TopMessage() == null, "stale confirmation must not enable refill");
                factory.transport.SetStationStorage(station.id, 0, 6001, 5000, ELogisticStorage.None, ELogisticStorage.None, player);
                station.storage[0].count = station.storage[0].max / 2;
                Pass("stale-confirm", "matrix change invalidated the pending dialog; refill remained off; restored electromagnetic matrix");
                Next(Stage.EnableClick);
                return;

            case Stage.EnableClick:
                if (!Wait(4, 0.1f)) return;
                meta.OnPointerClick(Pointer());
                dialog = UIMessageBox.TopMessage();
                Require(dialog != null, "third confirmation dialog did not open");
                dialog.OnButton2Click();
                Next(Stage.EnableWait);
                return;

            case Stage.EnableWait:
                if (!Wait(8, 0.25f)) return;
                Require(Enabled() && metaCheck.enabled && UIMessageBox.TopMessage() == null, "explicit confirmation did not enable refill");
                Require(status.gameObject.activeSelf && status.text == "生产 2/3", $"unexpected enabled status [{status.text}]");
                Require(help.gameObject.activeInHierarchy, "help button disappeared after enabling");
                beforeMatrix = station.storage[0].count;
                beforeOutputs = station.storage[1].count + station.storage[2].count + station.storage[3].count;
                help.OnPointerEnter(Pointer());
                Next(Stage.EnabledTip);
                return;

            case Stage.EnabledTip:
                {
                    if (!LayoutReady("生产 2/3", out var tip, out var layout)) return;
                    string title = tip.titleComp.text, body = tip.subTextComp.text;
                    Require(body.Contains("预计产出") && body.Contains("已开启") && body.Contains("600/分钟") && body.Contains("电磁矩阵") &&
                            body.Contains("288/分钟") && body.Contains("144/分钟") && body.Contains("24/分钟") &&
                            body.Contains("已满") && body.Contains("不扣矩阵"),
                            "enabled-state production summary differs from approved values: " + body);
                    CheckSummary(layout, false);
                    Pass("enabled-zh", $"title=[{title}] active_rows=3 icons=4 {CheckLayout(tip, layout)}");
                    Shot("enabled-zh", Stage.Prices);
                    return;
                }

            case Stage.Prices:
                VFInput.shift = true;
                {
                    if (!LayoutReady("算力表", out var tip, out var layout)) return;
                    string body = tip.subTextComp.text;
                    Require(body.Contains("松开 Shift 返回") && body.Contains("科学矩阵") && body.Contains("提供") && body.Contains("黑雾材料") &&
                            body.Contains("所需") && body.Contains("3,000") && body.Contains("电磁矩阵"),
                            "Shift point-value table incomplete: " + body);
                    CheckPrices(layout);
                    Pass("prices-zh", $"title=[{tip.titleComp.text}] active_grid=2x6 checked_values=12 {CheckLayout(tip, layout)}");
                    Shot("prices-zh", Stage.English);
                    return;
                }

            case Stage.English:
                if (!languageSwitched)
                {
                    VFInput.shift = false;
                    help.OnPointerExit(Pointer());
                    Localization.CurrentLanguageLCID = 1033;
                    help.OnPointerEnter(Pointer());
                    languageSwitched = true;
                }
                if (!Wait(8, 0.3f)) return;
                Require(status.gameObject.activeSelf && status.text == "Active 2/3", $"English status [{status.text}]");
                {
                    if (!LayoutReady("Active 2/3", out var tip, out var layout)) return;
                    string body = tip.subTextComp.text;
                    Require(body.Contains("Estimated output") && body.Contains("On") && body.Contains("288/min") && body.Contains("144/min") &&
                            body.Contains("24/min") && body.Contains("Full") && body.Contains("no matrices used") && body.Contains("Hold Shift"),
                            "English production summary incomplete: " + body);
                    CheckSummary(layout, true);
                    Pass("enabled-en", $"title=[{tip.titleComp.text}] active_rows=3 icons=4 {CheckLayout(tip, layout)}");
                    Shot("enabled-en", Stage.LiveTick);
                    return;
                }

            case Stage.LiveTick:
                if (startTick == 0)
                {
                    help.OnPointerExit(Pointer());
                    Localization.CurrentLanguageLCID = 2052;
                    startTick = (int)GameMain.gameTick;
                    propertyAtLiveStart = DSPGame.propertySystem.GetItemConsumption(GameMain.data.GetClusterSeedKey(), 6001);
                    return;
                }
                if (GameMain.gameTick < startTick + 8) return;
                Require(Enabled() && !Unavailable(), "live refill hook should keep the simulated balance available");
                Require(station.storage[1].count + station.storage[2].count + station.storage[3].count > beforeOutputs,
                        "live production did not add output");
                int propertyConsumed = DSPGame.propertySystem.GetItemConsumption(GameMain.data.GetClusterSeedKey(), 6001);
                int historyConsumed = GameMain.history.propertyData.GetItemConsumption(6001);
                long available = DSPGame.propertySystem.GetItemAvaliableProperty(GameMain.data.GetClusterSeedKey(), 6001);
                Require(propertyConsumed > propertyAtLiveStart && propertyConsumed == historyConsumed &&
                        available == 60000 - (propertyConsumed - startPropertyConsumption),
                        $"live metadata ledger mismatch: start={startPropertyConsumption} property={propertyConsumed} history={historyConsumed} available={available} tick={startTick}->{GameMain.gameTick} enabled={Enabled()} unavailable={Unavailable()}");
                afterPropertyConsumption = propertyConsumed;
                Pass("live-refill", $"window_ticks={GameMain.gameTick - startTick} matrix {beforeMatrix}->{station.storage[0].count} outputs+{station.storage[1].count + station.storage[2].count + station.storage[3].count - beforeOutputs} simulated_metadata_consumed={propertyConsumed - propertyAtLiveStart} available={available}");
                // Synthetic inbound reservation, not an actual drone delivery. Reserve enough
                // for all remaining room even after production consumes some input.
                Require(station.storage[0].totalOrdered == 0, "unexpected existing order in isolated station");
                station.storage[0].localOrder = station.storage[0].max;
                beforeOutputs = station.storage[1].count;
                sampleTick = GameMain.gameTick;
                help.OnPointerEnter(Pointer());
                Next(Stage.DisableAction);
                return;

            case Stage.DisableAction:
                if (!Wait(6, 0.3f) || GameMain.gameTick < sampleTick + 26) return;
                if (!LayoutReady("生产 2/3", out _, out var reservedLayout)) return;
                Require(status.gameObject.activeSelf && status.text == "生产 2/3" && metaCheck.enabled,
                        $"paused refill must not hide production: [{status.text}] check={metaCheck.enabled}");
                Label(reservedLayout, "refill-state", "在途");
                Label(reservedLayout, "status", "生产 2/3");
                Require(station.storage[0].totalOrdered == station.storage[0].max && station.storage[1].count > beforeOutputs &&
                        DSPGame.propertySystem.GetItemConsumption(GameMain.data.GetClusterSeedKey(), 6001) == afterPropertyConsumption &&
                        GameMain.history.propertyData.GetItemConsumption(6001) == afterPropertyConsumption,
                        "synthetic inbound reservation must pause spending without stopping production");
                Log($"synthetic_inbound ticks={GameMain.gameTick - sampleTick} spent=0 fragments_added={station.storage[1].count - beforeOutputs} status=[{status.text}]");
                help.OnPointerExit(Pointer());
                station.storage[0].localOrder = 0;
                meta.OnPointerClick(Pointer());
                Next(Stage.DisabledWait);
                return;

            case Stage.DisabledWait:
                if (!Wait(6, 0.2f)) return;
                Require(!Enabled() && !metaCheck.enabled && UIMessageBox.TopMessage() == null,
                        "clicking enabled refill must disable it immediately without a new dialog");
                Require(!status.gameObject.activeSelf, $"disabled refill should hide status, got [{status.text}]");
                Require(afterPropertyConsumption == DSPGame.propertySystem.GetItemConsumption(GameMain.data.GetClusterSeedKey(), 6001) &&
                        afterPropertyConsumption == GameMain.history.propertyData.GetItemConsumption(6001),
                        "native metadata ledgers differ after disable");
                Pass("disabled-zh", "synthetic_inbound=no_charge_with_production; clicked enabled refill: off immediately, check off, no dialog, status hidden");
                Shot("disabled-zh", Stage.BatchSetup);
                return;

            // Only after the real callback and ledger tests. Synthetic inventory/order states
            // in the unsaved world are not evidence of an actual ship or drone dispatch.
            case Stage.BatchSetup:
                ConfigureBatch(4999, 5000, 0);
                help.OnPointerEnter(Pointer());
                Next(Stage.BatchWait);
                return;

            case Stage.BatchWait:
                CheckBatch("batch-zh", "待腾位", 4999, 5000, 0, Stage.CapacitySetup);
                return;

            case Stage.CapacitySetup:
                ConfigureBatch(0, 20, 0);
                Next(Stage.CapacityWait);
                return;

            case Stage.CapacityWait:
                CheckBatch("capacity-zh", "容量不足", 0, 20, 0, Stage.InboundSetup);
                return;

            case Stage.InboundSetup:
                ConfigureBatch(4900, 5000, 100);
                Next(Stage.InboundWait);
                return;

            case Stage.InboundWait:
                CheckBatch("inbound-zh", "在途已足", 4900, 5000, 100, Stage.Cleanup);
                return;

            case Stage.Cleanup:
                help.OnPointerExit(Pointer());
                VFInput.shift = false;
                Localization.CurrentLanguageLCID = 2052;
                if (window != null && window.active) UIRoot.instance.uiGame.ShutStationWindow();
                Require(window == null || !window.active, "station window did not close");
                Require(!HasSave() && blockedSaves == 0, "fixture save or attempted save detected");
                Require(DSPGame.propertySystem.GetItemConsumption(GameMain.data.GetClusterSeedKey(), 6001) == afterPropertyConsumption &&
                        GameMain.history.propertyData.GetItemConsumption(6001) == afterPropertyConsumption &&
                        DSPGame.propertySystem.GetItemAvaliableProperty(GameMain.data.GetClusterSeedKey(), 6001) == 60000 - (afterPropertyConsumption - startPropertyConsumption),
                        "metadata consumption changed after refill was disabled");
                Pass("unsaved", $"no save request or private save files; simulated metadata stopped at {afterPropertyConsumption - startPropertyConsumption} consumed item(s)");
                Finish(null);
                return;
        }
    }

    private void BuildStation()
    {
        factory = GameMain.localPlanet.factory;
        player = GameMain.mainPlayer;
        Require(factory != null && player != null, "missing local factory or player");
        ItemProto item = LDB.items.Select(StationProto);
        Require(item != null && item.prefabDesc.isStation && !item.prefabDesc.isStellarStation &&
                !item.prefabDesc.isCollectStation && !item.prefabDesc.isVeinCollector, "native local station prefab missing");
        Vector3 pos = player.position.normalized * (factory.planet.realRadius + 0.2f);
        Quaternion rot = Maths.SphericalRotation(pos, 0f);
        int pre = 0, built = 0;
        void OnBuilt(PlanetFactory owner, int newEntity, int oldPrebuild)
        {
            if (ReferenceEquals(owner, factory) && oldPrebuild == pre) built = newEntity;
        }
        PlanetFactory.onFactoryBuildEntity += OnBuilt;
        try
        {
            pre = factory.AddPrebuildDataWithComponents(new PrebuildData
            {
                protoId = (short)item.ID, modelIndex = (short)item.ModelIndex,
                pos = pos, rot = rot, pos2 = pos, rot2 = rot
            });
            Require(pre > 0, "could not create private station prebuild");
            factory.BuildFinally(player, pre, true, false);
        }
        finally { PlanetFactory.onFactoryBuildEntity -= OnBuilt; }
        Require(built > 0, "native station build produced no entity");
        EntityData entity = factory.entityPool[built];
        Require(entity.stationId > 0 && entity.protoId == StationProto, "built entity is not a station");
        station = factory.transport.stationPool[entity.stationId];
        Require(station != null && station.id == entity.stationId && station.entityId == built &&
                !station.isStellar && !station.isCollector && !station.isVeinCollector &&
                station.storage != null && station.storage.Length >= 4, "unexpected station fixture shape");
        window = UIRoot.instance.uiGame.stationWindow;
        window.stationId = station.id;
        UIRoot.instance.uiGame.OpenStationWindow();
        Require(window.active, "OpenStationWindow did not activate the native window");
        Transform root = window.windowTrans;
        GameObject helpGo = root.Find("dark-fog-workshop-help")?.gameObject;
        metaBar = root.Find("dark-fog-workshop-metadata-exchange")?.gameObject;
        GameObject statusGo = root.Find("dark-fog-workshop-status")?.gameObject;
        Require(helpGo != null && metaBar != null && statusGo != null, "DarkFogWorkshop widgets not attached to native window");
        help = helpGo.GetComponent<UIButton>();
        meta = metaBar.GetComponentInChildren<UIButton>(true);
        status = statusGo.GetComponent<Text>();
        Text label = metaBar.GetComponentInChildren<Text>(true);
        metaCheck = label.transform.parent.Find("checked")?.GetComponent<Image>();
        Require(help != null && meta != null && status != null && label != null && metaCheck != null, "DarkFogWorkshop widget components missing");
        Require(label.text == "元数据补仓", "metadata label not localized: " + label.text);
    }

    private void ConfigureStorage()
    {
        void Slot(int index, int itemId, int count, ELogisticStorage logic)
        {
            factory.transport.SetStationStorage(station.id, index, itemId, 5000, logic, ELogisticStorage.None, player);
            ref StationStore slot = ref station.storage[index];
            Require(slot.itemId == itemId && slot.max > 0, $"storage slot {index + 1} was not configured");
            slot.count = Math.Min(count, slot.max);
            slot.inc = 0;
        }
        Slot(0, 6001, 2400, ELogisticStorage.None);
        Slot(1, 5206, 1680, ELogisticStorage.Supply);
        Slot(2, 5201, int.MaxValue, ELogisticStorage.Supply);
        Slot(3, 5205, 324, ELogisticStorage.Supply);
        Require(station.storage[0].localLogic == ELogisticStorage.None && station.storage[0].itemId == 6001 &&
                station.storage[2].count == station.storage[2].max && station.storage[1].count < station.storage[1].max &&
                station.storage[3].count < station.storage[3].max, "approved three-slot fixture was not built");
    }

    private void ConfigureBatch(int count, int limit, int inbound)
    {
        Require(!Enabled() && window.active && window.stationId == station.id, "batch fixture must follow refill disable");
        var slots = station.storage;
        if (slots[0].itemId != 6006)
            factory.transport.SetStationStorage(station.id, 0, 6006, 5000, ELogisticStorage.Demand, ELogisticStorage.None, player);
        // RefreshValues sends max / 100 back via the native slider. Align it without firing
        // OnMaxSliderValueChange so the synthetic sub-100 limit isn't rounded down to zero.
        var rows = (UIStationStorage[])AccessTools.Field(typeof(UIStationWindow), "storageUIs")?.GetValue(window);
        Require(rows != null && rows.Length >= 4 && rows[1].maxSlider != null, "native station slider missing");
        rows[1].maxSlider.SetValueWithoutNotify(limit / 100);
        lock (slots)
        {
            Require(station.storage == slots && slots[0].itemId == 6006 && slots[0].localLogic == ELogisticStorage.Demand &&
                    slots[1].itemId == 5206, "wrong tower for batch fixture");
            slots[0].inc = 0;
            slots[0].count = 1;
            slots[1].max = limit;
            slots[1].count = count;
            slots[1].localLogic = inbound == 0 ? ELogisticStorage.Supply : ELogisticStorage.Demand;
            slots[1].localOrder = inbound;
            slots[2].count = slots[2].max;
            slots[3].count = slots[3].max;
        }
        sampleTick = GameMain.gameTick;
    }

    private void CheckBatch(string label, string state, int count, int limit, int inbound, Stage next)
    {
        if (!Wait(6, 0.25f) || GameMain.gameTick < sampleTick + 2) return;
        if (!LayoutReady(state, out var tip, out var layout)) return;
        var slots = station.storage;
        Require(!Enabled() && !metaBar.activeSelf && status.isActiveAndEnabled && status.text.Contains(state),
            $"wrong station header for {label}: [{status.text}]");
        Require(slots[0].itemId == 6006 && slots[0].count == 1 && slots[1].count == count &&
                slots[1].max == limit && slots[1].totalOrdered == inbound,
            $"{label}: synthetic state changed, input={slots[0].count}, stock={slots[1].count}/{slots[1].max}, incoming={slots[1].totalOrdered}");
        Label(layout, "status", state);
        Label(layout, "out-0-name", LDB.items.Select(5206).name);
        string result = Label(layout, "out-0-value", state).text;
        if (inbound > 0) Require(result.Contains("不扣矩阵"), "inbound row omits no-charge message: " + result);
        else Require(result.Contains("60") && result.Contains(limit < 60 ? "上限" : "余") && result.Contains(limit < 60 ? "20" : "1"),
            "batch row must distinguish insufficient capacity and remaining room: " + result);
        Pass(label, $"synthetic=true ticks={GameMain.gameTick - sampleTick} input=1 stock={count}/{limit} incoming={inbound} row=[{result}] {CheckLayout(tip, layout)}");
        Shot(label, next);
    }

    private bool LayoutReady(string titlePart, out UISimpleGeneralTip tip, out RectTransform layout)
    {
        tip = ShownTip(help);
        layout = tip == null ? null : tip.trans.Find("dfw-layout") as RectTransform;
        if (Time.realtimeSinceStartup - phaseTime >= 4f)
            throw new InvalidOperationException($"{stage}: missing stable [{titlePart}] table; header=[{status.text}] " +
                $"fallback=[{tip?.titleComp?.text}] layout={layout != null && layout.gameObject.activeInHierarchy}");
        if (layout == null || !layout.gameObject.activeInHierarchy || !tip.titleComp.text.Contains(titlePart))
        {
            layoutFrame = -1;
            return false;
        }
        // Never inspect inherited geometry from the previous hover on the swap frame.
        if (layoutFrame < 0) layoutFrame = Time.frameCount;
        return Time.frameCount >= layoutFrame + 2;
    }

    private static T Cell<T>(RectTransform root, string key) where T : Graphic
    {
        var node = root.Find("dfw-" + key);
        var cell = node == null ? null : node.GetComponent<T>();
        Require(cell != null && cell.isActiveAndEnabled && !cell.raycastTarget && cell.color.a > 0f &&
                cell.rectTransform.rect.width > 0f && cell.rectTransform.rect.height > 0f,
            "missing, inactive, transparent or raycast-blocking layout cell: " + key);
        return cell;
    }

    private static Text Label(RectTransform root, string key, string expected)
    {
        var label = Cell<Text>(root, key);
        Require(label.text.Contains(expected), $"{key} expected [{expected}], found [{label.text}]");
        return label;
    }

    private static void Icon(RectTransform root, string key, int id)
    {
        var icon = Cell<Image>(root, key);
        Require(icon.sprite != null && icon.sprite == LDB.items.Select(id).iconSprite, $"{key} is not item {id}");
    }

    private static void CheckSummary(RectTransform root, bool english)
    {
        Label(root, "title", english ? "Dark Fog Workshop" : "黑雾工坊");
        Label(root, "status", english ? "Active 2/3" : "生产 2/3");
        Icon(root, "matrix-icon", 6001);
        Label(root, "matrix-name", LDB.items.Select(6001).name);
        Label(root, "consume-value", "288");
        Label(root, "refill-state", english ? "On" : "已开启");
        Label(root, "refill-limit", "600");
        int[] ids = { 5206, 5201, 5205 };
        string[] values = { "144", english ? "Full" : "已满", "24" };
        for (int i = 0; i < ids.Length; i++)
        {
            string key = "out-" + i;
            Icon(root, key + "-icon", ids[i]);
            Label(root, key + "-name", LDB.items.Select(ids[i]).name);
            var value = Label(root, key + "-value", values[i]);
            Require(value.alignment == TextAnchor.MiddleRight, "output value is not right aligned: " + key);
        }
        var prior = root.Find("dfw-price-0-name");
        Require(prior == null || !prior.gameObject.activeInHierarchy, "Shift price grid visible over production table");
    }

    private static void CheckPrices(RectTransform root)
    {
        Label(root, "title", "算力表");
        int[] ids = { 6001, 6002, 6003, 6004, 6005, 6006, 5206, 5201, 5202, 5204, 5203, 5205 };
        string[] values = { "50", "100", "250", "750", "1500", "3000", "50", "150", "100", "100", "100", "300" };
        var positions = new Vector3[ids.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            string key = "price-" + i;
            var name = Label(root, key + "-name", LDB.items.Select(ids[i]).name);
            var value = Cell<Text>(root, key + "-value");
            Require(value.text.Trim().Replace(",", "") == values[i] && value.alignment == TextAnchor.MiddleRight,
                $"{key}: wrong or unaligned value [{value.text}]");
            Vector3 center = root.InverseTransformPoint(name.rectTransform.TransformPoint(name.rectTransform.rect.center));
            Vector3 number = root.InverseTransformPoint(value.rectTransform.TransformPoint(value.rectTransform.rect.center));
            positions[i] = center;
            Require(number.x > center.x && Math.Abs(center.y - number.y) <= 2f, "price name/value not paired: " + key);
            if (i % 6 != 0) Require(positions[i - 1].y - center.y > 12f, "price rows out of order: " + key);
            if (i >= 6) Require(center.x - positions[i - 6].x > 140f && Math.Abs(center.y - positions[i - 6].y) <= 2f,
                "price columns misaligned: " + key);
        }
        var prior = root.Find("dfw-out-0-name");
        Require(prior == null || !prior.gameObject.activeInHierarchy, "production cells visible under Shift price grid");
    }

    private string CheckLayout(UISimpleGeneralTip tip, RectTransform layout)
    {
        CheckTipStyle(tip);
        CheckFrame(tip);
        Require(!tip.titleComp.isActiveAndEnabled && !tip.subTextComp.isActiveAndEnabled,
            "native labels still drawn under custom layout");
        Require(Inside(tip, out string bounds), "tooltip outside screen: " + bounds);
        // Compare the station and popup in one canvas coordinate space, not in local anchors.
        RectTransform parent = (RectTransform)tip.trans.parent;
        Rect panel = BoundsIn(tip.trans, parent), stationRect = BoundsIn(window.windowTrans, parent);
        float gap = Mathf.Max(stationRect.xMin - panel.xMax, panel.xMin - stationRect.xMax);
        Require(gap >= -1f, $"tooltip overlaps station: gap={gap} station={stationRect} {bounds}");
        foreach (Graphic graphic in layout.GetComponentsInChildren<Graphic>())
        {
            if (!graphic.isActiveAndEnabled) continue;
            Require(!graphic.raycastTarget, "layout intercepts input: " + graphic.name);
            if (!(graphic is Text)) continue;
            Rect cell = BoundsIn(graphic.rectTransform, parent);
            Require(cell.xMin >= panel.xMin - 1f && cell.xMax <= panel.xMax + 1f &&
                    cell.yMin >= panel.yMin - 1f && cell.yMax <= panel.yMax + 1f,
                $"cell {graphic.name} outside panel: {cell} {bounds}");
            // Store the pixel boxes for a separate ink check against each full-screen PNG.
            // A populated Text.text is not proof that Unity rendered the glyphs.
            Rect viewport = parent.rect;
            Log($"cell_px {stage} {graphic.name} " +
                $"x={Mathf.RoundToInt((cell.xMin - viewport.xMin) * Screen.width / viewport.width)} " +
                $"y={Mathf.RoundToInt((viewport.yMax - cell.yMax) * Screen.height / viewport.height)} " +
                $"w={Mathf.RoundToInt(cell.width * Screen.width / viewport.width)} " +
                $"h={Mathf.RoundToInt(cell.height * Screen.height / viewport.height)}");
        }
        return $"gap={gap:0.0} {bounds}";
    }

    private static void CheckFrame(UISimpleGeneralTip tip)
    {
        RectTransform root = tip.trans;
        var source = Resources.Load<GameObject>("Prefabs/MessageBox VE").transform.Find("Window");
        var original = source.Find("Body").GetComponent<TranslucentImage>();
        var blur = root.Find("dfw-frame/Body")?.GetComponent<TranslucentImage>();
        Require(blur != null && blur.isActiveAndEnabled && blur.source != null && blur.source.BlurredScreen != null &&
            blur.material != original.material && blur.material.shader == original.material.shader &&
            blur.materialForRendering.GetTexture("_BlurTex") == blur.source.BlurredScreen &&
            Mathf.Approximately(blur.spriteBlending, original.spriteBlending), "native blur not bound or shared material mutated");
        foreach (var path in new[]{"Body", "Body/border", "shadow"})
        {
            var actual = root.Find("dfw-frame/"+path)?.GetComponent<Image>();
            var expected = source.Find(path).GetComponent<Image>();
            Require(actual != null && actual.isActiveAndEnabled && !actual.raycastTarget && actual.sprite == expected.sprite &&
                actual.color == expected.color && actual.type == Image.Type.Sliced &&
                actual.rectTransform.sizeDelta == expected.rectTransform.sizeDelta &&
                actual.rectTransform.anchoredPosition == expected.rectTransform.anchoredPosition,
                "incorrect native frame layer: " + path);
        }
        foreach (var name in new[]{"bg", "border", "shadow"})
            Require(!root.Find(name).gameObject.activeSelf, "old dashboard layer still active: " + name);
        Require(Configs.builtin.uiDashboardSimpleTipPrefab.trans.Find("dfw-frame") == null &&
            root.Find("dfw-frame").GetComponentsInChildren<Button>(true).Length == 0, "mutated shared template or inherited controls");
    }

    private void CheckAchievementWarning(string message)
    {
        var system = DSPGame.achievementSystem;
        int eligible = 0, locked = 0;
        foreach (var achievement in LDB.achievements.dataArray)
        {
            if (achievement.AllowUseProperty) continue;
            eligible++;
            bool expected = !system.IsLocalAchievementUnlocked(achievement.ID);
            if (expected) locked++;
            Require(message.Contains("·  " + achievement.name) == expected, "achievement visibility mismatch: " + achievement.ID);
        }
        Require(eligible == 7 && Regex.Matches(message, "\n·  ").Count == locked &&
            (locked == 0 ? message.Contains("没有尚未解锁") : message.Contains("实际扣费后") && message.Contains($"{locked} 项")),
            "dialog must list exactly the remaining metadata-restricted achievements");
        Require(InsideScreen(dialog.m_WindowTrans), "native confirmation outside viewport");
        // Copy only the state table for alternate outcomes. No real achievement is changed or unlocked.
        var copy = new System.Collections.Generic.Dictionary<int, AchievementState>(system.achievements);
        foreach (var proto in LDB.achievements.dataArray)
            if (!proto.AllowUseProperty) copy[proto.ID] = new AchievementState(proto.ID,1,0,proto.ID != 63 && proto.ID != 113);
        string sample = (string)CallPlugin("RefillAchievements", "Describe", LDB.achievements.dataArray, copy, true);
        Require(Regex.Matches(sample, "\n·  ").Count == 2 && sample.Contains("已受元数据限制") &&
            sample.Contains(LDB.achievements.Select(63).name) && sample.Contains(LDB.achievements.Select(113).name),
            "partial locked list includes a wrong name");
        Pass("achievement-filter", $"restricted={eligible} locked={locked} copied_partial=2 dialog={dialog.m_WindowTrans.rect.size}");
    }

    private static bool InsideScreen(RectTransform rect)
    {
        var canvas = rect.GetComponentInParent<Canvas>().rootCanvas.transform as RectTransform;
        var bounds = BoundsIn(rect,canvas);
        return bounds.xMin >= canvas.rect.xMin-1 && bounds.xMax <= canvas.rect.xMax+1 &&
               bounds.yMin >= canvas.rect.yMin-1 && bounds.yMax <= canvas.rect.yMax+1;
    }

    private static UISimpleGeneralTip ShownTip(UIButton button)
    {
        var tip = AccessTools.Field(typeof(UIButton), "tip")?.GetValue(button) as UISimpleGeneralTip;
        if (tip == null || !tip.gameObject.activeInHierarchy) return null;
        return tip.titleComp != null && tip.subTextComp != null ? tip : null;
    }

    // 原版提示材质会放大高亮文字；用低透明度颜色保持字形清楚，防止泛光把字糊在一起。
    private static void CheckTipStyle(UISimpleGeneralTip tip)
    {
        Require(tip.titleComp.fontStyle == FontStyle.Normal, "tooltip title must keep the native normal weight");
        Require(tip.titleComp.color.a >= 0.70f && tip.titleComp.color.a <= 0.78f,
            $"tooltip title alpha out of range: {tip.titleComp.color.a}");
        Require(tip.subTextComp.color.a >= 0.70f && tip.subTextComp.color.a <= 0.78f,
            $"tooltip body alpha out of range: {tip.subTextComp.color.a}");
        Require(tip.titleComp.material != null && tip.titleComp.material.name == "widget-text-alpha-5x" &&
                tip.subTextComp.material != null && tip.subTextComp.material.name == "widget-text-alpha-5x",
            "tooltip text material changed");
        foreach (Match match in Regex.Matches(tip.subTextComp.text, @"<color=#([0-9A-Fa-f]{6,8})>"))
        {
            string hex = match.Groups[1].Value;
            Require(hex.Length == 8, "tooltip color must carry explicit alpha: " + match.Value);
            int alpha = Convert.ToInt32(hex.Substring(6, 2), 16);
            Require(alpha >= 170 && alpha <= 200, $"tooltip color alpha out of range: {match.Value}");
        }
    }

    private static Rect BoundsIn(RectTransform rect, RectTransform parent)
    {
        var corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (Vector3 corner in corners)
        {
            Vector3 local = parent.InverseTransformPoint(corner);
            minX = Math.Min(minX, local.x); minY = Math.Min(minY, local.y);
            maxX = Math.Max(maxX, local.x); maxY = Math.Max(maxY, local.y);
        }
        return Rect.MinMaxRect(minX, minY, maxX, maxY);
    }

    private static bool Inside(UISimpleGeneralTip tip, out string bounds)
    {
        RectTransform rect = tip.trans;
        RectTransform parent = rect.parent as RectTransform;
        Require(parent != null, "native tooltip has no RectTransform parent");
        Rect area = parent.rect, box = BoundsIn(rect, parent);
        bounds = $"tip_local=[{box.xMin:0},{box.yMin:0},{box.xMax:0},{box.yMax:0}] parent=[{area.xMin:0},{area.yMin:0},{area.xMax:0},{area.yMax:0}] size={rect.rect.width:0}x{rect.rect.height:0}";
        return box.xMin >= area.xMin - 1f && box.yMin >= area.yMin - 1f &&
               box.xMax <= area.xMax + 1f && box.yMax <= area.yMax + 1f &&
               rect.rect.width >= 300f && rect.rect.height >= 40f;
    }

    private void Finish(Exception error)
    {
        if (finished || !owned) return;
        finished = true;
        GameSave.dontSaveToLastExit = true;
        try
        {
            string outcome = error == null ? "PASS" : "FAIL";
            if (error != null) Log("FAIL probe :: stage=" + stage + " " + error.ToString().Replace('\r', ' ').Replace('\n', ' '));
            Log($"outcome={outcome}\nlive_pass={passes}\nSUMMARY PASS={passes} FAIL={(error == null ? 0 : 1)}");
            State(outcome);
            Logger.LogInfo($"DarkFogWorkshop.Live request={request} pid={pid} outcome={outcome}");
        }
        finally { Application.Quit(); }
    }
}
