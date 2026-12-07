using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using SorterReverser.Game;
using UnityEngine;
using UnityEngine.UI;

namespace SorterReverser.Tests;

// Only the isolated live-test runner may call this state machine. Reversal always uses the
// real button/confirmation and settled production tick; only the test introduces fixtures/faults.
internal sealed class LiveFixture : IDisposable
{
    private const int Seed = 62931853;
    private const int StarCount = 32;
    private const int BoxProto = 2101;
    private const int SorterProto = 2011;
    private const int TeslaProto = 2201;
    private const int WindProto = 2203;
    private const int Iron = 1001;
    private const int Copper = 1002;
    private const string ReverseButtonName = "SorterReverser Reverse Button";

    private enum Stage
    {
        Title, Load, Power, Baseline, Button, CancelDialog, AfterCancel,
        FirstDialog, Reversed, FirstBatch, SecondBatch, SecondDialog, Restored, FinalFlow,
        LoadedHand, DefaultWait, CancelWait, FaultRollback, DiscardCommit, DiscardFlow, BeltFlow,
        AssemblerInput, AssemblerClick, AssemblerConfirm, AssemblerAfter, AssemblerOutput,
        Reload, ReloadFlow, Done
    }

    private readonly Action<string> log;
    private readonly string request;
    private GameDesc? worldDescription;
    private PlanetFactory? worldFactory;
    private UIMessageBox? dialog;
    private Stage stage;
    private float deadline;
    private long cancelTick;
    private int boxA, boxB, slotA, slotB, sorter, inserter, consumer;
    private int[][]? originalRows;
    private EntityData originalEntity;
    private InserterPose originalPose;
    private InserterComponent originalInserter;
    private readonly bool saveRoundTrip;
    private ConfigEntry<bool>? discardConfig;
    private bool priorDiscard;
    private int oldBans;
    private LiveBeltFixture? belt;
    private int assembler = -1;
    private int asmSorter;
    private int asmInserter;
    private int asmIngredient;
    private int asmProduct;
    private int asmSlot;
    private int asmBox;
    private Harmony? faultHarmony;
    private static PlanetFactory? faultFactory;
    private static int faultSorter;
    private static bool faultUsed;
    private static bool discardedInsideFault;
    private string? fixtureSaveName;
    private string? fixtureSavePath;

    internal int Passed { get; private set; }

    internal LiveFixture(Action<string> log, string request, bool fixtureSave = false)
    {
        this.log = log ?? throw new ArgumentNullException(nameof(log));
        this.request = request ?? throw new ArgumentNullException(nameof(request));
        saveRoundTrip = fixtureSave || Environment.GetEnvironmentVariable("SORTER_REVERSER_TEST_FIXTURE_SAVE") == "1";
        Enter(Stage.Title, 90f);
    }

    internal bool Step()
    {
        if (stage == Stage.Done) return true;
        if (Time.realtimeSinceStartup > deadline)
            throw Error($"timed out at tick {GameMain.gameTick}; {DescribeState()}");
        if (GameMain.errored) throw Error("the game reported an error");

        switch (stage)
        {
            case Stage.Title:
            {
                if (GameMain.isRunning && !DSPGame.IsMenuDemo)
                    throw Error("refusing to replace a running non-menu game");
                var root = UIRoot.instance;
                if (!VFPreload.dbDone || root == null || root.uiMainMenu == null || !root.uiMainMenu.active ||
                    UIMessageBox.TopMessage() != null || (DSPGame.Game != null && !DSPGame.MenuDemoLoaded))
                    return false;
                var description = new GameDesc();
                description.SetForNewGame(UniverseGen.algoVersion, Seed, StarCount, 1, 1f);
                description.isPeaceMode = true;
                description.isSandboxMode = true;
                description.goalLevel = EGoalLevel.Off;
                worldDescription = description;
                log($"LIVE START request={request} new sandbox seed={Seed} stars={StarCount}; no save loaded or requested");
                Enter(Stage.Load, 120f);
                DSPGame.StartGameSkipPrologue(description);
                return false;
            }
            case Stage.Load:
            {
                var data = GameMain.data;
                var player = GameMain.mainPlayer;
                if (!GameMain.isRunning || DSPGame.IsMenuDemo || data == null || player == null ||
                    data.localLoadedPlanetFactory is not { } f || player.factory == null || GameMain.gameTick < 2)
                    return false;
                Require(ReferenceEquals(data.gameDesc, worldDescription) && data.gameDesc.galaxySeed == Seed &&
                        data.gameDesc.starCount == StarCount && data.gameDesc.isSandboxMode && data.gameDesc.isPeaceMode &&
                        string.IsNullOrEmpty(DSPGame.LoadFile), "loaded world is not the new fixture sandbox");
                if (!ReferenceEquals(player.factory, f) || GameMain.gpuiManager == null ||
                    !ReferenceEquals(GameMain.gpuiManager.activeFactory, f) || UIRoot.instance == null ||
                    !UIRoot.instance.uiGame.active || GameMain.isPaused || GameMain.isFullscreenPaused ||
                    UIMessageBox.TopMessage() != null)
                    return false;
                worldFactory = f;
                GameSave.dontSaveToLastExit = true;
                log($"LIVE WORKERS enabled={GameMain.logic.threadController.threadManager.enabledWorkerThreadCount}");
                var plugin = Chainloader.PluginInfos[Plugin.Guid].Instance as Plugin ?? throw Error("main plugin not loaded");
                discardConfig = (ConfigEntry<bool>)plugin.Config[ReversalSettings.Section, ReversalSettings.DiscardKey];
                priorDiscard = discardConfig.Value;
                Require(!priorDiscard, "the isolated profile did not start with discard disabled");
                Construct(f, player);
                Enter(Stage.Power);
                return false;
            }
        }

        if (stage == Stage.Reload)
        {
            var data = GameMain.data;
            if (!GameMain.isRunning || DSPGame.IsMenuDemo || data?.localLoadedPlanetFactory is not { } reloaded ||
                ReferenceEquals(reloaded, worldFactory)) return false;
            Require(data.gameDesc.galaxySeed == Seed && data.gameDesc.isSandboxMode && data.gameName == fixtureSaveName,
                "the loaded world is not the named isolated fixture");
            worldDescription = data.gameDesc;
            worldFactory = reloaded;
            GameSave.dontSaveToLastExit = true;
            AssertDirection(reloaded, reversed: true);
            AssertReversedPose(reloaded);
            Require(StorageIs(reloaded, boxB, Iron, 0, 0) && StorageIs(reloaded, boxA, Iron, 2, 6), "saved cargo or direction changed");
            Supply(reloaded, boxB, Iron, 2, 6);
            Enter(Stage.ReloadFlow);
            return false;
        }
        PlanetFactory factory = RequireCurrentWorld();
        switch (stage)
        {
            case Stage.Power:
                AssertDirection(factory, reversed: false);
                if (PowerRatio(factory) < 0.99f) return false;
                Pass("NATIVE_BUILD", $"A={boxA}:{slotA} sorter={sorter}/{inserter} B={boxB}:{slotB} power={PowerRatio(factory):F3}");
                Supply(factory, boxA, Iron, 2, 4);
                Enter(Stage.Baseline);
                return false;
            case Stage.Baseline:
                AssertDirection(factory, reversed: false);
                if (!StorageIs(factory, boxB, Iron, 2, 4) || !HandEmpty(factory)) return false;
                Require(StorageIs(factory, boxA, Iron, 0, 0), "baseline left matching items at A");
                Pass("NATIVE_FORWARD_FLOW", $"A→B count=2 inc=4 tick={GameMain.gameTick}");
                TakeFixtureStock(factory, boxB, Iron, 2, 4);
                Supply(factory, boxB, Copper, 1, 0);
                GameMain.mainPlayer.controller.actionInspect.SetInspectee(EObjectType.None, sorter);
                Require(GameMain.mainPlayer.controller.actionInspect.inspectId == sorter,
                    "native inspection did not select the sorter; placement may be out of reach");
                Enter(Stage.Button);
                return false;
            case Stage.Button:
                if (FindButton(factory) is not { } cancelButton || UIMessageBox.TopMessage() != null) return false;
                CapturePanel();
                OpenConfirmation(cancelButton);
                Enter(Stage.CancelDialog);
                return false;
            case Stage.CancelDialog:
                Answer(confirm: false);
                cancelTick = GameMain.gameTick;
                Enter(Stage.AfterCancel);
                return false;
            case Stage.AfterCancel:
                AssertDirection(factory, reversed: false);
                AssertOriginalPose(factory);
                Require(StorageIs(factory, boxA, Copper, 0, 0) && StorageIs(factory, boxB, Copper, 1, 0),
                    "cancelling changed the endpoints' cargo");
                if (GameMain.gameTick - cancelTick < 12 || FindButton(factory) is not { } firstButton ||
                    UIMessageBox.TopMessage() != null) return false;
                Pass("UI_CANCEL_UNCHANGED", $"original ports and poses held for {GameMain.gameTick - cancelTick} ticks");
                OpenConfirmation(firstButton);
                Enter(Stage.FirstDialog);
                return false;
            case Stage.FirstDialog:
                AssertDirection(factory, reversed: false); // Opening a confirmation must not write.
                Answer(confirm: true);
                Enter(Stage.Reversed);
                return false;
            case Stage.Reversed:
                if (ReadSorter(factory).pickTarget != boxB) return false;
                AssertDirection(factory, reversed: true);
                AssertReversedPose(factory);
                Require(StorageIs(factory, boxA, Copper, 0, 0) && StorageIs(factory, boxB, Copper, 1, 0),
                    "filtered copper moved during reversal");
                Pass("UI_REVERSED", $"B:{slotB}→A:{slotA} same sorter/filter; tick={GameMain.gameTick}");
                Supply(factory, boxB, Iron, 2, 4);
                Enter(Stage.FirstBatch);
                return false;
            case Stage.FirstBatch:
                AssertDirection(factory, reversed: true);
                if (!StorageIs(factory, boxA, Iron, 2, 4) || !HandEmpty(factory)) return false;
                AssertReverseStock(factory);
                Pass("REVERSE_BATCH_1", $"B→A count=2 inc=4 tick={GameMain.gameTick}");
                Supply(factory, boxB, Iron, 3, 9);
                Enter(Stage.SecondBatch);
                return false;
            case Stage.SecondBatch:
                AssertDirection(factory, reversed: true);
                if (!StorageIs(factory, boxA, Iron, 5, 13) || !HandEmpty(factory)) return false;
                AssertReverseStock(factory);
                if (FindButton(factory) is not { } secondButton || UIMessageBox.TopMessage() != null ||
                    Plugin.HasPendingReversal || Plugin.WaitingForCargo) return false;
                Pass("REVERSE_BATCH_2_FILTER", $"B→A additional count=3 inc=9; copper 1 remains at B; tick={GameMain.gameTick}");
                OpenConfirmation(secondButton);
                Enter(Stage.SecondDialog);
                return false;
            case Stage.SecondDialog:
                AssertDirection(factory, reversed: true);
                if (dialog == null || UIMessageBox.messageStack?.Contains(dialog) != true) return false;
                Answer(confirm: true);
                Enter(Stage.Restored);
                return false;
            case Stage.Restored:
                if (ReadSorter(factory).pickTarget != boxA) return false;
                AssertDirection(factory, reversed: false);
                AssertOriginalPose(factory);
                Pass("UI_TWO_REVERSALS_RESTORE", $"all three connection rows/poses return to A:{slotA}→B:{slotB}; tick={GameMain.gameTick}");
                Enter(Stage.FinalFlow);
                return false;
            case Stage.FinalFlow:
                AssertDirection(factory, reversed: false);
                if (!StorageIs(factory, boxB, Iron, 5, 13) || !HandEmpty(factory)) return false;
                Require(StorageIs(factory, boxA, Iron, 0, 0) && StorageIs(factory, boxA, Copper, 0, 0) &&
                        StorageIs(factory, boxB, Copper, 1, 0), "restored route did not conserve cargo and filter");
                Pass("RESTORED_FORWARD_FLOW", $"A→B count=5 inc=13; tick={GameMain.gameTick}");
                TakeFixtureStock(factory, boxB, Iron, 5, 13);
                var blocked = Storage(factory, boxB);
                oldBans = blocked.bans;
                blocked.SetBans(blocked.size);
                Supply(factory, boxA, Iron, 1, 3);
                Enter(Stage.LoadedHand);
                return false;
            case Stage.LoadedHand:
                if (!HasBlockedHand(factory) || FindButton(factory) is not { } waitingButton || UIMessageBox.TopMessage() != null) return false;
                OpenConfirmation(waitingButton);
                Answer(confirm: true);
                cancelTick = GameMain.gameTick;
                Enter(Stage.DefaultWait);
                return false;
            case Stage.DefaultWait:
                AssertDirection(factory, reversed: false);
                Require(HasBlockedHand(factory), "default confirmation lost blocked cargo");
                if (GameMain.gameTick - cancelTick < 10 || FindButton(factory) is not { } stopButton) return false;
                Require(SorterReverser.Plugin.WaitingForCargo, "confirmed wait did not expose cancel");
                stopButton.onClick.Invoke();
                cancelTick = GameMain.gameTick;
                Enter(Stage.CancelWait);
                return false;
            case Stage.CancelWait:
                AssertDirection(factory, reversed: false);
                Require(HasBlockedHand(factory), "canceling the wait lost blocked cargo");
                if (GameMain.gameTick - cancelTick < 10 || FindButton(factory) is not { } faultButton || UIMessageBox.TopMessage() != null) return false;
                Pass("DEFAULT_WAIT_CANCEL", "blocked held item and proliferation retained above and after cancellation");
                discardConfig!.Value = true;
                InstallFault(factory);
                OpenConfirmation(faultButton);
                AssertDiscardWarning();
                Answer(confirm: true);
                Enter(Stage.FaultRollback);
                return false;
            case Stage.FaultRollback:
                if (!faultUsed) return false;
                RemoveFault();
                Require(discardedInsideFault && HasBlockedHand(factory), "post-discard failure did not restore the exact held item and proliferation");
                AssertDirection(factory, reversed: false);
                AssertOriginalPose(factory);
                VerifyPowerPlug(factory, originalEntity.pos);
                Pass("LIVE_ROLLBACK_AFTER_DISCARD", "injected after production cargo/render writes; cargo, connections, pose and power restored");
                if (FindButton(factory) is not { } discardButton || UIMessageBox.TopMessage() != null) return false;
                OpenConfirmation(discardButton);
                AssertDiscardWarning();
                Answer(confirm: true);
                Enter(Stage.DiscardCommit);
                return false;
            case Stage.DiscardCommit:
                if (ReadSorter(factory).pickTarget != boxB) return false;
                AssertDirection(factory, reversed: true);
                AssertReversedPose(factory);
                VerifyPowerPlug(factory, originalPose.pos2);
                Require(HandEmpty(factory) && StorageIs(factory, boxA, Iron, 0, 0) &&
                    StorageIs(factory, boxB, Iron, 0, 0) && StorageIs(factory, boxB, Copper, 1, 0),
                    "discard affected cargo beyond the single held stack or did not clear it");
                Pass("LIVE_DISCARD_COMMIT", "blocked one-item hand (inc=3) cleared with filter and endpoints intact");
                discardConfig!.Value = priorDiscard;
                Storage(factory, boxB).SetBans(oldBans);
                Supply(factory, boxB, Iron, 2, 6);
                Enter(Stage.DiscardFlow);
                return false;
            case Stage.DiscardFlow:
                AssertDirection(factory, reversed: true);
                if (!StorageIs(factory, boxA, Iron, 2, 6) || !HandEmpty(factory)) return false;
                Pass("LIVE_DISCARD_REVERSED_FLOW", "new cargo followed reversed direction after discard");
                belt = new LiveBeltFixture(factory, GameMain.mainPlayer, log, request);
                Enter(Stage.BeltFlow, 80f);
                return false;
            case Stage.BeltFlow:
                if (!belt!.Step()) return false;
                Require(belt.Passed > 0, "belt test reported no results");
                Passed += belt.Passed;
                belt = null;
                ref AssemblerComponent first = ref factory.factorySystem.assemblerPool[factory.entityPool[assembler].assemblerId];
                if (first.produced.Length > 0 && first.produced[0] == 0) first.produced[0] = 1;
                Enter(Stage.AssemblerOutput, 120f);
                return false;
            case Stage.AssemblerOutput:
                AssertAssemblerDirection(factory, reversed: false);
                if (Storage(factory, asmBox).GetItemCount(asmProduct, out _) < 1) return false;
                Pass("ASSEMBLER_OUTPUT_FLOW", $"assembler→box product={asmProduct}");
                Enter(Stage.AssemblerClick, 60f);
                return false;
            case Stage.AssemblerClick:
                if (UIMessageBox.TopMessage() != null || Plugin.HasPendingReversal || Plugin.WaitingForCargo) return false;
                if (!EnsureAssemblerPanel(factory, out var asmWindow)) return false;
                if (FindAssemblerButton(asmWindow, factory) is not { } asmButton) return false;
                asmButton.onClick.Invoke();
                Enter(Stage.AssemblerConfirm, 30f);
                return false;
            case Stage.AssemblerConfirm:
            {
                var box = UIMessageBox.TopMessage();
                if (box == null) return false;
                box.OnButton2Click();
                Enter(Stage.AssemblerAfter, 60f);
                return false;
            }
            case Stage.AssemblerAfter:
                if (Plugin.HasPendingReversal || Plugin.WaitingForCargo) return false;
                AssertAssemblerDirection(factory, reversed: true);
                Pass("ASSEMBLER_REVERSED", "assembler endpoint swapped, slot and pose preserved");
                Supply(factory, asmBox, asmIngredient, 2, 0);
                Enter(Stage.AssemblerInput, 120f);
                return false;
            case Stage.AssemblerInput:
            {
                AssertAssemblerDirection(factory, reversed: true);
                ref AssemblerComponent asm = ref factory.factorySystem.assemblerPool[factory.entityPool[assembler].assemblerId];
                int served = 0;
                for (int i = 0; i < asm.served.Length; i++) served += asm.served[i];
                if (served < 1 || !HandEmpty(factory)) return false;
                Pass("ASSEMBLER_INPUT_FLOW", $"box→assembler served={served} recipe={asm.recipeId}");
                if (saveRoundTrip) { SaveAndReload(); return false; }
                log("NOT RUN named save/reload; explicit fixture-save mode was not requested");
                Enter(Stage.Done);
                return true;
            }
            case Stage.ReloadFlow:
                AssertDirection(factory, reversed: true);
                if (!StorageIs(factory, boxA, Iron, 4, 12) || !HandEmpty(factory)) return false;
                AssertReverseStock(factory);
                Pass("PRIVATE_SAVE_RELOAD_FLOW", "named isolated save restored native edges, poses, filter and new-direction cargo flow");
                DeleteFixtureSave();
                Enter(Stage.Done);
                return true;
            default:
                throw Error("unexpected state");
        }
    }

    private bool HasBlockedHand(PlanetFactory f)
    {
        InserterComponent s = ReadSorter(f);
        return s.stage == EInserterStage.Inserting && s.itemId == Iron && s.itemCount == 1 && s.itemInc == 3 && s.stackCount == 1;
    }

    private void AssertDiscardWarning()
    {
        string? text = dialog?.m_MessageText?.text;
        Require(text != null && (text.Contains("永久丢弃") || text.Contains("permanently discarded")), "discard confirmation has no warning");
    }

    private void VerifyPowerPlug(PlanetFactory f, Vector3 expected)
    {
        PowerConsumerComponent pc = f.powerSystem.consumerPool[consumer];
        Require(pc.id == consumer && pc.plugPos.Equals(expected) && PowerRatio(f) > 0.99f, "consumer plug or supply did not follow the port role");
    }

    private void InstallFault(PlanetFactory factory)
    {
        faultFactory = factory;
        faultSorter = sorter;
        faultUsed = discardedInsideFault = false;
        faultHarmony = new Harmony("com.ttenyx.sorterreverser.selftest.fault");
        faultHarmony.Patch(AccessTools.DeclaredMethod(typeof(LiveDerivedState), "Refresh"),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(LiveFixture), nameof(InterruptOnce))));
    }

    private static void InterruptOnce()
    {
        if (faultUsed || faultFactory is not { } f || !ReferenceEquals(GameMain.data?.localLoadedPlanetFactory, f)) return;
        faultUsed = true;
        InserterComponent s = f.factorySystem.inserterPool[f.entityPool[faultSorter].inserterId];
        discardedInsideFault = s.itemCount == 0 && s.itemId == 0 && s.itemInc == 0 && s.stackCount == 0;
        throw new InvalidOperationException("SorterReverser isolated post-refresh fault");
    }

    private void RemoveFault()
    {
        faultFactory = null;
        faultHarmony?.UnpatchSelf();
        faultHarmony = null;
    }

    public void Dispose()
    {
        RemoveFault();
        DeleteFixtureSave();
        if (discardConfig is not null && discardConfig.Value != priorDiscard) discardConfig.Value = priorDiscard;
    }

    private void SaveAndReload()
    {
        string? root = Environment.GetEnvironmentVariable("SORTER_REVERSER_TEST_ROOT");
        string saves = Path.GetFullPath(GameConfig.gameSaveFolder);
        string expected = root is null
            ? saves
            : Path.GetFullPath(Path.Combine(root, GameConfig.gameName, "Save"));
        var flags = StringComparison.OrdinalIgnoreCase;
        Require(string.Equals(saves.TrimEnd('\\', '/'), expected.TrimEnd('\\', '/'), flags),
            "actual save directory changed before persistence test");
        fixtureSaveName = "sorter-reverser-" + request;
        string target = Path.GetFullPath(GameSave.SavePath(fixtureSaveName));
        Require(string.Equals(Path.GetDirectoryName(target)?.TrimEnd('\\', '/'), saves.TrimEnd('\\', '/'), flags) &&
                !File.Exists(target) && !File.Exists(target + ".moddsv"),
            "fixture save would overwrite a file or escape the save folder");
        GameMain.gameName = fixtureSaveName;
        Require(GameSave.SaveCurrentGame(fixtureSaveName) && new FileInfo(target).Length > 32, "the named native fixture save failed");
        fixtureSavePath = target;
        GameSave.dontSaveToLastExit = true;
        Enter(Stage.Reload, 120f);
        DSPGame.StartGame(fixtureSaveName);
    }

    private void DeleteFixtureSave()
    {
        string? path = fixtureSavePath;
        if (path is null) return;
        fixtureSavePath = null;
        try
        {
            foreach (string file in new[] { path, path + ".moddsv" })
                if (File.Exists(file)) File.Delete(file);
            log("CLEANUP removed the named fixture save after the reload assertion");
        }
        catch (Exception error) { log("CLEANUP WARNING could not remove the fixture save: " + error.Message); }
    }

    private void Construct(PlanetFactory f, Player player)
    {
        var planet = f.planet;
        ItemProto storage = RequireItem(BoxProto);
        ItemProto sorterItem = RequireItem(SorterProto);
        ItemProto pole = RequireItem(TeslaProto);
        ItemProto wind = RequireItem(WindProto);
        Require(storage.prefabDesc.isStorage && sorterItem.prefabDesc.isInserter && pole.prefabDesc.isPowerNode &&
                wind.prefabDesc.isPowerGen && wind.prefabDesc.isPowerNode && planet.windStrength > 0f,
                "fixture prototypes or starting world's wind are unavailable");

        Pose[] slots = storage.prefabDesc.slotPoses;
        if (slots == null || slots.Length == 0 || slots.Length > 14)
            throw Error("unexpected storage prefab slots");
        Layout layout = FindLayout(f, player, slots, sorterItem.prefabDesc.selectDistance, pole.prefabDesc, wind.prefabDesc);
        slotA = layout.SlotA;
        slotB = layout.SlotB;
        int generator = Build(f, player, Prebuild(wind, layout.Wind));
        int node = Build(f, player, Prebuild(pole, layout.Pole));
        boxA = Build(f, player, Prebuild(storage, layout.A));
        boxB = Build(f, player, Prebuild(storage, layout.B));
        Require(f.entityPool[generator].powerGenId > 0 && f.entityPool[node].powerNodeId > 0 &&
                f.entityPool[boxA].storageId > 0 && f.entityPool[boxB].storageId > 0, "a native building component was not created");

        var prebuild = Prebuild(sorterItem, layout.Pick);
        prebuild.pos2 = layout.Insert.position;
        prebuild.rot2 = layout.Insert.rotation * Quaternion.Euler(0f, 180f, 0f);
        prebuild.filterId = Iron;
        prebuild.InitParametersArray(1);
        prebuild.parameters[0] = Mathf.RoundToInt(Mathf.Clamp(layout.GridSpan - 0.3f, 1f, 3f));
        sorter = Build(f, player, prebuild, prebuildId =>
        {
            f.WriteObjectConn(-prebuildId, 0, true, boxB, slotB);
            f.WriteObjectConn(-prebuildId, 1, false, boxA, slotA);
        });
        originalEntity = f.entityPool[sorter];
        inserter = originalEntity.inserterId;
        Require(inserter > 0, "native construction produced no sorter component");
        originalInserter = ReadSorter(f);
        originalPose = f.factorySystem.inserterPosePool[inserter];
        consumer = originalInserter.pcId;
        Require(originalInserter.id == inserter && originalInserter.entityId == sorter && originalInserter.filter == Iron &&
                !originalInserter.bidirectional && consumer > 0 && originalEntity.powerConId == consumer &&
                originalEntity.modelId > 0 && originalEntity.colliderId > 0, "invalid native sorter/model/consumer/filter");
        originalRows = new[] { CopyRow(f, sorter), CopyRow(f, boxA), CopyRow(f, boxB) };
        AssertDirection(f, reversed: false);
        BuildAssembler(f, player, layout, storage, sorterItem);
        log(FormattableString.Invariant($"LIVE BUILT planet={f.planetId} tick={GameMain.gameTick} wind={generator} pole={node} A={boxA}:{slotA} S={sorter}:{inserter} B={boxB}:{slotB} gridSpan={layout.GridSpan:F3} arm={Vector3.Distance(layout.Pick.position, layout.Insert.position):F3} windRatio={planet.windStrength:F3}"));
    }

    private Layout FindLayout(PlanetFactory f, Player player, Pose[] slots, float selectDistance, PrefabDesc pole, PrefabDesc wind)
    {
        var planet = f.planet;
        var aux = planet.aux;
        Vector3 origin = aux.Snap(player.position, true);
        Quaternion orientation = Maths.SphericalRotation(origin, 0f);
        Vector3 east = orientation * Vector3.right, north = orientation * Vector3.forward;
        Layout best = default;
        float bestScore = float.PositiveInfinity;
        for (int heading = 0; heading < 4; heading++)
        {
            Vector3 across = heading % 2 == 0 ? east : north;
            Vector3 forward = heading % 2 == 0 ? north : east;
            if (heading >= 2) forward = -forward;
            for (int reach = 6; reach <= 16; reach += 2)
            for (int lateral = -8; lateral <= 8; lateral += 4)
            for (int separation = 5; separation <= 8; separation++)
            {
                Vector3 center = origin + forward * reach + across * lateral;
                Vector3 a = aux.Snap(center - across * (separation / 2f), true);
                Vector3 b = aux.Snap(center + across * (separation / 2f), true);
                if (Vector3.Distance(a, b) < 4f || !OnDryGround(planet, a) || !OnDryGround(planet, b)) continue;
                var pa = new Pose(a, Maths.SphericalRotation(a, 0f));
                var pb = new Pose(b, Maths.SphericalRotation(b, 0f));
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 pn = aux.Snap(center + forward * (side * 3f), true);
                    Vector3 wn = aux.Snap(center + forward * (side * 9f), true);
                    if (Vector3.Distance(pn, wn) > Mathf.Max(pole.powerConnectDistance, wind.powerConnectDistance) - 0.5f ||
                        !OnDryGround(planet, pn) || !OnDryGround(planet, wn)) continue;
                    for (int ia = 0; ia < slots.Length; ia++)
                    for (int ib = 0; ib < slots.Length; ib++)
                    {
                        Pose pick = slots[ia].GetTransformedBy(pa), insert = slots[ib].GetTransformedBy(pb);
                        Vector3 arm = insert.position - pick.position;
                        if (arm.magnitude < 0.9f || arm.sqrMagnitude > 50f ||
                            Vector3.Distance(player.position, pick.position) > selectDistance - 0.5f ||
                            Vector3.Distance(player.position, insert.position) > selectDistance - 0.5f ||
                            Vector3.Distance(pn, pick.position) > pole.powerCoverRadius - 0.5f ||
                            Vector3.Distance(pn, insert.position) > pole.powerCoverRadius - 0.5f) continue;
                        float span = aux.mainGrid.CalcSegmentsAcross((a + b) * 0.5f, pick.position, insert.position);
                        float skew = Mathf.Max(Vector3.Angle(arm, pick.forward), Vector3.Angle(-arm, insert.forward));
                        skew = Mathf.Max(skew, 180f - Vector3.Angle(pick.forward, insert.forward));
                        if (span < 1.451f || span > 3.799f || skew >= 11f) continue;
                        float score = reach + Mathf.Abs(lateral) * 0.2f + skew + Mathf.Abs(span - 2f);
                        if (score >= bestScore) continue;
                        best = new Layout(pa, pb, pick, insert, new Pose(pn, Maths.SphericalRotation(pn, 0f)),
                            new Pose(wn, Maths.SphericalRotation(wn, 0f)), ia, ib, span);
                        bestScore = score;
                    }
                }
            }
        }
        Require(!float.IsInfinity(bestScore), "could not find an on-land, in-grid pair of facing storage slots with power coverage");
        return best;
    }


    private void BuildAssembler(PlanetFactory f, Player player, Layout layout, ItemProto storage, ItemProto sorterItem)
    {
        ItemProto asmItem = RequireItem(2303);
        Require(asmItem.prefabDesc.isAssembler && asmItem.prefabDesc.slotPoses is { Length: > 0 },
            "assembler prototype or slot poses are unavailable");
        RecipeProto? recipe = null;
        foreach (RecipeProto candidate in LDB.recipes.dataArray)
        {
            if (candidate.Type == ERecipeType.Assemble && candidate.Items.Length == 1 && candidate.Results.Length == 1)
            {
                recipe = candidate;
                break;
            }
        }
        Require(recipe != null, "no single-input assembly recipe is available");
        asmIngredient = recipe!.Items[0];
        asmProduct = recipe.Results[0];

        Vector3 direction = (layout.Pole.position - layout.A.position).normalized;
        Pose pose = default;
        bool placed = false;
        foreach (float distance in new[] { 2.4f, 2.0f, 2.8f })
        {
            Vector3 point = f.planet.aux.Snap(layout.A.position + direction * distance, true);
            if (!OnDryGround(f.planet, point)) continue;
            pose = new Pose(point, Maths.SphericalRotation(point, 0f));
            placed = true;
            break;
        }
        Require(placed, "no dry ground next to the fixture box for the assembler");
        assembler = Build(f, player, Prebuild(asmItem, pose));
        int assemblerId = f.entityPool[assembler].assemblerId;
        Require(assemblerId > 0, "assembler component was not created");
        ref AssemblerComponent component = ref f.factorySystem.assemblerPool[assemblerId];
        component.SetRecipe(recipe.ID, f.entitySignPool);
        Require(f.factorySystem.assemblerPool[assemblerId].recipeId == recipe.ID, "assembler recipe was rejected");

        Vector3 towardPole = (layout.Pole.position - pose.position).normalized;
        Vector3 boxPoint = f.planet.aux.Snap(pose.position + towardPole * 2.6f, true);
        Require(OnDryGround(f.planet, boxPoint), "no dry ground for the assembler's own box");
        Pose boxPose = new Pose(boxPoint, Maths.SphericalRotation(boxPoint, 0f));
        asmBox = Build(f, player, Prebuild(storage, boxPose));
        Require(f.entityPool[asmBox].storageId > 0, "assembler-side storage was not created");
        asmSlot = 0;
        Require(asmSlot < storage.prefabDesc.slotPoses.Length, "storage has too few slots");
        Pose slot = asmItem.prefabDesc.slotPoses[0].GetTransformedBy(pose);
        Pose pick = storage.prefabDesc.slotPoses[asmSlot].GetTransformedBy(boxPose);
        Require(Vector3.Distance(pick.position, slot.position) < sorterItem.prefabDesc.selectDistance - 0.5f,
            "assembler is out of sorter reach");
        var prebuild = Prebuild(sorterItem, pick);
        prebuild.pos2 = slot.position;
        prebuild.rot2 = slot.rotation;
        prebuild.filterId = 0;
        prebuild.InitParametersArray(1);
        prebuild.parameters[0] = Mathf.RoundToInt(Mathf.Clamp(
            f.planet.aux.mainGrid.CalcSegmentsAcross(pick.position, pick.position, slot.position), 1f, 3f));
        asmSorter = Build(f, player, prebuild, id =>
        {
            f.WriteObjectConn(-id, 0, true, asmBox, asmSlot);
            f.WriteObjectConn(-id, 1, false, assembler, 0);
        });
        asmInserter = f.entityPool[asmSorter].inserterId;
        Require(asmInserter > 0, "assembler sorter component was not created");
        log(FormattableString.Invariant(
            $"LIVE ASSEMBLER recipe={recipe.ID} in={asmIngredient} out={asmProduct} entity={assembler} sorter={asmSorter}/{asmInserter} dist={Vector3.Distance(pick.position, slot.position):F2}"));
    }

    private void AssertAssemblerDirection(PlanetFactory f, bool reversed)
    {
        InserterComponent s = f.factorySystem.inserterPool[asmInserter];
        int expectedPick = reversed ? asmBox : assembler;
        int expectedInsert = reversed ? assembler : asmBox;
        Require(s.id == asmInserter && s.entityId == asmSorter && s.pickTarget == expectedPick && s.insertTarget == expectedInsert,
            $"assembler sorter direction wrong: pick={s.pickTarget} insert={s.insertTarget}");
    }

    private static bool OnDryGround(PlanetData planet, Vector3 pos)
    {
        float height = planet.data.QueryModifiedHeight(pos);
        return height >= planet.radius + planet.waterHeight + 0.1f && height <= pos.magnitude + 0.9f;
    }

    private readonly struct Layout
    {
        internal readonly Pose A, B, Pick, Insert, Pole, Wind;
        internal readonly int SlotA, SlotB;
        internal readonly float GridSpan;
        internal Layout(Pose a, Pose b, Pose pick, Pose insert, Pose pole, Pose wind, int slotA, int slotB, float gridSpan)
            => (A, B, Pick, Insert, Pole, Wind, SlotA, SlotB, GridSpan) = (a, b, pick, insert, pole, wind, slotA, slotB, gridSpan);
    }

    private ItemProto RequireItem(int protoId)
    {
        ItemProto item = LDB.items.Select(protoId);
        if (item == null || !item.IsEntity || item.prefabDesc == null)
            throw Error($"missing native placeable prototype {protoId}");
        return item;
    }

    private static PrebuildData Prebuild(ItemProto item, Pose pose) => new PrebuildData
    {
        protoId = checked((short)item.ID), modelIndex = checked((short)item.prefabDesc.modelIndex),
        pos = pose.position, rot = pose.rotation, pos2 = pose.position, rot2 = pose.rotation
    };

    private int Build(PlanetFactory f, Player player, PrebuildData data, Action<int>? wire = null)
    {
        int prebuild = f.AddPrebuildDataWithComponents(data);
        Require(prebuild > 0, $"native prebuild rejected prototype {data.protoId}");
        int entity = 0;
        void OnBuilt(PlanetFactory owner, int newEntity, int oldPrebuild)
        {
            if (ReferenceEquals(owner, f) && oldPrebuild == prebuild) entity = newEntity;
        }
        PlanetFactory.onFactoryBuildEntity += OnBuilt;
        try
        {
            wire?.Invoke(prebuild);
            f.BuildFinally(player, prebuild, true, false);
        }
        finally { PlanetFactory.onFactoryBuildEntity -= OnBuilt; }
        Require(entity > 0 && entity < f.entityCursor && f.entityPool[entity].id == entity &&
                f.entityPool[entity].protoId == data.protoId, $"no matching native build event for proto={data.protoId} prebuild={prebuild}");
        return entity;
    }

    private bool captured;

    private void CapturePanel()
    {
        if (captured || Environment.GetEnvironmentVariable("SORTER_REVERSER_CAPTURE_ICON") != "1") return;
        var window = UIRoot.instance?.uiGame?.inserterWindow;
        if (window?.windowTrans == null) return;
        captured = true;
        var corners = new Vector3[4];
        window.windowTrans.GetWorldCorners(corners);
        Vector2 min = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
        Vector2 max = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
        string dir = Path.GetDirectoryName(typeof(SelfTestPlugin).Assembly.Location) ?? ".";
        string shot = Path.Combine(dir, $"panel-{request}.png");
        string rect = Path.Combine(dir, $"panel-{request}.json");
        File.WriteAllText(rect, string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "{{\"x\":{0:F1},\"y\":{1:F1},\"width\":{2:F1},\"height\":{3:F1},\"screen\":[{4},{5}],\"shot\":\"{6}\"}}",
            min.x, min.y, max.x - min.x, max.y - min.y, Screen.width, Screen.height, shot.Replace("\\", "/")));
        ScreenCapture.CaptureScreenshot(shot);
        log("CAPTURE " + shot);
    }

    private bool EnsureAssemblerPanel(PlanetFactory f, out UIInserterWindow window)
    {
        var ui = UIRoot.instance.uiGame;
        window = ui.inserterWindow;
        if (!window.active)
        {
            AccessTools.Field(typeof(UIGame), "inspectInserterId")?.SetValue(ui, asmInserter);
            window.inserterId = asmInserter;
            ui.OpenInserterWindow();
            return false;
        }
        return window.inserterId == asmInserter && ReferenceEquals(window.factory, f);
    }

    private Button? FindAssemblerButton(UIInserterWindow window, PlanetFactory f)
    {
        if (!window.active || !ReferenceEquals(window.factory, f) || window.inserterId != asmInserter ||
            window.windowTrans == null) return null;
        foreach (Transform child in window.windowTrans)
        {
            if (child.name != ReverseButtonName || !child.gameObject.activeInHierarchy) continue;
            return child.GetComponent<Button>();
        }
        return null;
    }

    private Button? FindButton(PlanetFactory f)
    {
        var window = UIRoot.instance?.uiGame?.inserterWindow;
        if (window == null || !window.active || !ReferenceEquals(window.factory, f) || window.inserterId != inserter || window.windowTrans == null)
            return null;
        Button? button = null;
        for (int i = 0; i < window.windowTrans.childCount; i++)
        {
            Transform child = window.windowTrans.GetChild(i);
            if (child.name != ReverseButtonName || !child.gameObject.activeInHierarchy) continue;
            Require(button == null, "more than one active MOD button in the native window");
            button = child.GetComponent<Button>();
            Require(button != null, "the exact MOD panel child is not a Unity Button");
        }
        return button != null && button.IsInteractable() ? button : null;
    }

    private void OpenConfirmation(Button button)
    {
        Require(UIMessageBox.TopMessage() == null, "refusing to interact with an existing dialog");
        button.onClick.Invoke();
        var box = UIMessageBox.TopMessage();
        if (box == null || box.m_TitleText == null ||
            (box.m_TitleText.text != "反转这台分拣器的方向？" && box.m_TitleText.text != "Reverse this sorter's direction?"))
            throw Error("the real MOD button did not open its expected two-button confirmation");
        Require(box.m_Button1 != null && box.m_Button2 != null && box.m_Button2.gameObject.activeInHierarchy,
            "the native confirmation is missing its action buttons");
        dialog = box;
    }

    private void Answer(bool confirm)
    {
        var box = dialog;
        if (box == null || !ReferenceEquals(UIMessageBox.TopMessage(), box))
            throw Error("the fixture's confirmation is no longer the top dialog");
        if (confirm) box.OnButton2Click();
        else box.OnButton1Click();
        dialog = null;
        Require(!ReferenceEquals(UIMessageBox.TopMessage(), box), "the original dialog handler did not close its box");
    }

    private PlanetFactory RequireCurrentWorld()
    {
        var f = worldFactory;
        if (f is null || !GameMain.isRunning || DSPGame.IsMenuDemo || GameMain.data == null ||
            !ReferenceEquals(GameMain.data.gameDesc, worldDescription) || !ReferenceEquals(GameMain.data.localLoadedPlanetFactory, f) ||
            GameMain.mainPlayer == null || !ReferenceEquals(GameMain.mainPlayer.factory, f))
            throw Error("fixture world changed or is no longer the active loaded factory");
        return f;
    }

    private InserterComponent ReadSorter(PlanetFactory f)
    {
        Require(sorter > 0 && sorter < f.entityCursor && f.entityPool[sorter].id == sorter &&
                f.entityPool[sorter].inserterId == inserter && inserter > 0 && inserter < f.factorySystem.inserterCursor,
            "fixture sorter identity changed");
        InserterComponent value = f.factorySystem.inserterPool[inserter];
        Require(value.id == inserter && value.entityId == sorter, "fixture inserter component identity changed");
        return value;
    }

    private bool HandEmpty(PlanetFactory f)
    {
        InserterComponent s = ReadSorter(f);
        return s.itemId == 0 && s.itemCount == 0 && s.itemInc == 0 && s.stackCount == 0;
    }

    private float PowerRatio(PlanetFactory f)
    {
        var power = f.powerSystem;
        Require(consumer > 0 && consumer < power.consumerPool.Length && power.consumerPool[consumer].entityId == sorter,
            "sorter lost its native power consumer");
        int network = power.consumerPool[consumer].networkId;
        return network > 0 && network < power.networkServes.Length ? power.networkServes[network] : 0f;
    }

    private void AssertDirection(PlanetFactory f, bool reversed)
    {
        int take = reversed ? boxB : boxA, takeSlot = reversed ? slotB : slotA;
        int put = reversed ? boxA : boxB, putSlot = reversed ? slotA : slotB;
        InserterComponent s = ReadSorter(f);
        Require(s.pickTarget == take && s.insertTarget == put &&
                s.pickTargetTypedId == ((uint)EFactoryIOTargetType.Storage | (uint)f.entityPool[take].storageId) &&
                s.insertTargetTypedId == ((uint)EFactoryIOTargetType.Storage | (uint)f.entityPool[put].storageId) &&
                !s.careNeeds && s.pickOffset == 0 && s.insertOffset == 0,
            $"wrong runtime targets for {take}:{takeSlot}→{put}:{putSlot}");
        Require(s.filter == Iron && s.grade == originalInserter.grade && s.pcId == consumer && s.stt == originalInserter.stt &&
                s.stackInput == originalInserter.stackInput && s.stackOutput == originalInserter.stackOutput &&
                s.bidirectional == originalInserter.bidirectional && f.entityPool[sorter].modelId == originalEntity.modelId,
            "sorter identity, filter or native capability changed");
        AssertEdge(f, sorter, 1, false, take, takeSlot);
        AssertEdge(f, sorter, 0, true, put, putSlot);
        AssertEdge(f, take, takeSlot, true, sorter, 1);
        AssertEdge(f, put, putSlot, false, sorter, 0);
        var rows = originalRows ?? throw Error("missing pre-reversal connection snapshot");
        AssertRow(f, sorter, rows[0], reversed ? 0 : -1, reversed ? 1 : -1);
        AssertRow(f, boxA, rows[1], reversed ? slotA : -1, -1);
        AssertRow(f, boxB, rows[2], reversed ? slotB : -1, -1);
    }

    private void AssertEdge(PlanetFactory f, int owner, int slot, bool output, int other, int otherSlot)
    {
        f.ReadObjectConn(owner, slot, out bool observedOutput, out int observedOther, out int observedSlot);
        Require(observedOutput == output && observedOther == other && observedSlot == otherSlot,
            $"connection {owner}:{slot} expected {(output ? "out" : "in")} {other}:{otherSlot}; actual {(observedOutput ? "out" : "in")} {observedOther}:{observedSlot}");
    }

    private static int[] CopyRow(PlanetFactory f, int id)
    {
        var row = new int[16];
        Array.Copy(f.entityConnPool, id * 16, row, 0, row.Length);
        return row;
    }

    private void AssertRow(PlanetFactory f, int id, int[] old, int skip1, int skip2)
    {
        for (int slot = 0; slot < old.Length; slot++)
            if (slot != skip1 && slot != skip2)
                Require(f.entityConnPool[id * 16 + slot] == old[slot], $"unaffected connection changed: {id}:{slot}");
    }

    private void AssertOriginalPose(PlanetFactory f)
    {
        EntityData entity = f.entityPool[sorter];
        InserterPose pose = f.factorySystem.inserterPosePool[inserter];
        Require((entity.pos - originalEntity.pos).sqrMagnitude < 0.000001f && (pose.pos2 - originalPose.pos2).sqrMagnitude < 0.000001f &&
                Quaternion.Angle(entity.rot, originalEntity.rot) < 0.05f && Quaternion.Angle(pose.rot2, originalPose.rot2) < 0.05f &&
                pose.t1 == originalPose.t1 && pose.t2 == originalPose.t2, "original sorter pose did not return");
    }

    private void AssertReversedPose(PlanetFactory f)
    {
        EntityData entity = f.entityPool[sorter];
        InserterPose pose = f.factorySystem.inserterPosePool[inserter];
        Require((entity.pos - originalPose.pos2).sqrMagnitude < 0.000001f && (pose.pos2 - originalEntity.pos).sqrMagnitude < 0.000001f &&
                Quaternion.Angle(entity.rot, originalPose.rot2 * Quaternion.Euler(0f, -180f, 0f)) < 0.05f &&
                Quaternion.Angle(pose.rot2, originalEntity.rot * Quaternion.Euler(0f, 180f, 0f)) < 0.05f &&
                pose.t1 == originalPose.t2 && pose.t2 == originalPose.t1, "physical endpoint poses did not exchange roles");
    }

    private StorageComponent Storage(PlanetFactory f, int entity)
    {
        int index = f.entityPool[entity].storageId;
        StorageComponent[] pool = f.factoryStorage.storagePool;
        if (index <= 0 || index >= pool.Length || pool[index] is not { } storage || storage.entityId != entity)
            throw Error($"fixture storage identity changed at entity {entity}");
        return storage;
    }

    private bool StorageIs(PlanetFactory f, int entity, int item, int count, int inc)
        => Storage(f, entity).GetItemCount(item, out int actualInc) == count && actualInc == inc;

    private void Supply(PlanetFactory f, int entity, int item, int count, int inc)
    {
        var inventory = Storage(f, entity);
        int before = inventory.GetItemCount(item, out int beforeInc);
        Require(inventory.AddItem(item, count, inc, out int remainInc, useBan: true) == count && remainInc == 0 &&
                StorageIs(f, entity, item, before + count, beforeInc + inc), $"native supply did not add exact count/inc at {entity}");
    }

    private void TakeFixtureStock(PlanetFactory f, int entity, int item, int count, int inc)
    {
        int wanted = item, received = count;
        Storage(f, entity).TakeTailItems(ref wanted, ref received, out int receivedInc, useBan: true);
        Require(wanted == item && received == count && receivedInc == inc && StorageIs(f, entity, item, 0, 0),
            "native fixture drain did not clear the forward-control cargo");
    }

    private void AssertReverseStock(PlanetFactory f)
    {
        Require(StorageIs(f, boxB, Iron, 0, 0) && StorageIs(f, boxB, Copper, 1, 0) && StorageIs(f, boxA, Copper, 0, 0),
            "reverse batch failed cargo conservation or moved filtered copper");
    }

    private string DescribeState()
    {
        var f = worldFactory;
        if (f is null || !ReferenceEquals(GameMain.data?.localLoadedPlanetFactory, f) || inserter <= 0 ||
            inserter >= f.factorySystem.inserterCursor || consumer <= 0)
            return $"running={GameMain.isRunning} demo={DSPGame.IsMenuDemo} paused={GameMain.isPaused}/{GameMain.isFullscreenPaused} dialog={UIMessageBox.TopMessage()?.m_TitleText?.text ?? "none"}";
        try
        {
            InserterComponent s = ReadSorter(f);
            int a = Storage(f, boxA).GetItemCount(Iron, out int incA), b = Storage(f, boxB).GetItemCount(Iron, out int incB);
            return $"pick={s.pickTarget} put={s.insertTarget} filter={s.filter} nativeStage={s.stage}:{s.time} hand={s.itemId}/{s.itemCount}/{s.itemInc}/{s.stackCount} A={a}/{incA} B={b}/{incB} network={f.powerSystem.consumerPool[consumer].networkId} power={PowerRatio(f):F3}";
        }
        catch (InvalidOperationException ex) { return ex.Message; }
    }

    private void Enter(Stage next, float seconds = 25f)
    {
        stage = next;
        deadline = Time.realtimeSinceStartup + seconds;
    }

    private void Pass(string name, string detail)
    {
        Passed++;
        log($"PASS {name} :: {detail}");
    }

    private void Require(bool condition, string detail)
    {
        if (!condition) throw Error(detail);
    }

    private InvalidOperationException Error(string detail) => new InvalidOperationException($"LIVE {stage} [{request}]: {detail}");
}
