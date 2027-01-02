using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using AutoMiner;
using AutoMiner.Planning;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NQ = System.Numerics.Quaternion;
using NV = System.Numerics.Vector3;
using UV = UnityEngine.Vector3;
using UQ = UnityEngine.Quaternion;

internal static partial class Program
{
    private static int checks;

    private static int Main(string[] args)
    {
        // Small utility for deployment checks: print the MVID marker the mod
        // writes into its startup log, so we can prove which build the game loaded.
        if (args.Length == 2 && args[0] == "--mvid")
        {
            using var module = ModuleDefinition.ReadModule(args[1]);
            Console.WriteLine(module.Mvid.ToString("N")[..8]);
            return 0;
        }
        try
        {
            // Pure planner checks run first so an unrelated environment drift in
            // the installed game assembly cannot hide their result.
            CheckStrictPairSearch();
            CheckReuse();
            CheckGiausarCoalReplay();
            CheckNativeSignatures();
            CheckPlacementRulesAndIl();
            CheckWorldRecords();
            CheckMinerModes();
            CheckCursorAtDistance();
            CheckShortcuts();
            CheckPlanetPlanning();
            CheckDepositList();
            CheckDepositMap();
            CheckDepositRangeContours();
            CheckCollectorResources();
            CheckBatch();
            CheckOverlayPolicy();
            CheckHudNotices();
            CheckMiningQueue();
            CheckNebulaMultiplayer();
            CheckPowerPlanning();
            CheckBatchOptimization();
            CheckGridOptimization();
            CheckCoverage();
            CheckSearch();
            CheckLayout();
            CheckSmallPlacement();
            CheckFootprints();
            Console.WriteLine($"AutoMiner offline checks: {checks} passed (original Assembly-CSharp; no Unity scene loaded).");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"AutoMiner offline checks failed after {checks}: {ex}");
            return 1;
        }
    }

    private static void Expect(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
        ++checks;
    }

    private static void CheckNativeSignatures()
    {
        const BindingFlags hiddenInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        Expect(typeof(NearColliderLogic).GetField("colliderObjs", hiddenInstance)?.FieldType == typeof(Dictionary<int, ColliderObject>), "Nearby collider map changed");
        Expect(typeof(UICursor).GetField("cursorIndex", BindingFlags.Static | BindingFlags.NonPublic)?.FieldType == typeof(int), "Cursor state changed");
        Expect(typeof(BuildTool).GetField("tmpPackage", hiddenInstance)?.IsFamily == true, "Probe inventory is not protected");
        Expect(typeof(BuildTool).GetField("tmpInhandId", hiddenInstance)?.IsFamily == true, "Probe item is not protected");
        Expect(typeof(BuildTool).GetField("tmpInhandCount", hiddenInstance)?.IsFamily == true, "Probe quantity is not protected");
        Expect(typeof(BuildTool_Click).GetMethod(nameof(BuildTool_Click.CheckBuildConditions), Type.EmptyTypes)?.ReturnType == typeof(bool), "Native check contract changed");
        Expect(typeof(BuildTool_Dismantle).GetMethod(nameof(BuildTool_Dismantle.DetermineMorePreviews), Type.EmptyTypes)?.ReturnType == typeof(void), "Native dismantle expansion changed");
        Expect(typeof(PlanetFactory).GetEvent(nameof(PlanetFactory.onFactoryBuildEntity))?.EventHandlerType == typeof(Action<PlanetFactory, int, int>), "Rebuild event contract changed");
        Expect(typeof(PlayerAction_Build).GetMethod(nameof(PlayerAction_Build.DoDismantleObject), new[] { typeof(int) })?.ReturnType == typeof(bool), "Native removal changed");
        Expect(ItemProto.kVeinMinerId == 2301 && ItemProto.kAdvancedVeinMinerId == 2316 && ItemProto.kOilMinerId == 2307, "Item IDs changed");
        Expect(VFInput.simple_buttons[10] == UnityEngine.KeyCode.R && VFInput.simple_buttons[20] == UnityEngine.KeyCode.Q, "Native Q/R changed");
        CheckShortcutRowWiring();
        CheckTurnAndDeferredFinishWiring();
        CheckBatchGateWiring();
        CheckDensePanelWiring();
        var p = new PrebuildData();
        p.InitParametersArray(2051);
        Expect(p.paramCount == 2051 && p.parameters.Length >= 2051 && p.parameters[2047] == 0 && p.parameters[2048] == 0,
            "Advanced-miner prefix must fit in the real parameter array");
    }

    private static void CheckBatchGateWiring()
    {
        using var module = ModuleDefinition.ReadModule(typeof(AutoMinerPlugin).Assembly.Location);
        var methods = module.GetType("AutoMiner.AutoMinerPlugin").Methods;
        string[] Refs(string name, int parameters = -1) => methods.Single(m => m.Name == name &&
            (parameters < 0 || m.Parameters.Count == parameters)).Body.Instructions.Select(i => i.Operand)
            .OfType<MemberReference>().Select(r => r.Name).ToArray();
        var click = Refs("BatchContext");
        var overlay = Refs("BatchOverlayOpen");
        Expect(click.Contains("BatchWorld") && click.Contains("BatchCanOperate") &&
            !click.Any(n => n is "GlobeReady" or "LocalGround" or "viewMode" or "readyToBuild"),
            "Batch placement validates the live local factory, not the camera transition or the player's build command");
        Expect(overlay.Contains("OverlayBlocker") &&
            new[] { "escMenu", "screenshotTool", "starmap", "dysonEditor", "zScreen" }.All(overlay.Contains) &&
            !overlay.Any(n => n is "techTree" or "dashboard" or "mechaLab" or "globemap" or "viewMode" or "cmd" or "readyToBuild"),
            "Only true blockers reach OverlayBlocker; research windows and the globe cannot block placement");
        var refresh = Refs("UpdatePlanetBatch");
        Expect(refresh.Contains("Due") && refresh.Contains("Set") && !refresh.Contains("BatchContext") &&
            Refs("StartPlanetBatch", 2).Contains("BatchContext"), "Idle panel sampling never replaces live click-time authorization");
    }

    private static void CheckDensePanelWiring()
    {
        using var module = ModuleDefinition.ReadModule(typeof(AutoMinerPlugin).Assembly.Location);
        var plugin = module.GetType("AutoMiner.AutoMinerPlugin");
        MethodDefinition Method(string name) => plugin.Methods.Single(m => m.Name == name);
        string[] Refs(MethodDefinition method) => method.Body.Instructions.Select(i => i.Operand).OfType<MemberReference>().Select(m => m.Name).ToArray();
        var controls = Refs(Method("TickDensePanel"));
        Expect(controls.Contains("SameDenseWorld") && controls.Contains("get_Current") && controls.Contains("Tick") &&
            !controls.Any(n => n is "GetKeyDown" or "CancelSearch" or "_buildConfirm" or "Down"),
            "Panel dense placement waits on temporary restrictions and has no keyboard cancel path");
        var tick = Method("TickDensePanel").Body.Instructions;
        var current = tick.Single(i => i.Operand is MethodReference m && m.Name == "get_Current");
        var work = tick.Single(i => i.Operand is MethodReference m && m.Name == "Tick");
        Expect(current.Next is { } skip && skip.OpCode.FlowControl == FlowControl.Cond_Branch &&
            skip.Operand is Instruction after && after.Offset > work.Offset,
            "A false current-world readiness predicate skips the entire OreWork.Tick call instead of finishing the job");
        var frame = Method("LateUpdate").Body.Instructions;
        var panelTick = frame.Single(i => i.Operand is MethodReference m && m.Name == "TickDensePanel");
        var keyboard = frame.First(i => i.Operand is MethodReference m && m.Name == "Down");
        var denseExit = panelTick.Next;
        Expect(panelTick.Offset < keyboard.Offset && denseExit.OpCode.FlowControl == FlowControl.Branch &&
            denseExit.Operand is Instruction done && done.Offset > keyboard.Offset && done.OpCode == OpCodes.Ret,
            "Active panel dense placement returns before polling any single-site shortcuts");
        var escape = Refs(Method("HandlePanelEscape"));
        Expect(escape.Contains("TryEscape") && !escape.Any(n => n is "CancelSearch" or "densePanelPlanet"),
            "Escape still goes to the panel without changing the dense job");
        var cancel = Refs(Method("ToggleDensePanel"));
        Expect(cancel.Contains("CancelSearch") && cancel.Contains("StartNearestDense"), "Panel button remains an explicit manual cancel");

        var window = module.GetType("AutoMiner.NativePanel").NestedTypes.Single(t => t.Name == "Window");
        var buttons = window.Methods.Single(m => m.Name == "BaseButton");
        Expect(Refs(buttons).Contains("add_onClick") && Refs(buttons).Contains("set_onClick"),
            "Dense button can use native UIButton pointer events with an empty Unity Submit callback");
        var main = window.Methods.Single(m => m.Name == "BuildMain").Body.Instructions;
        var dense = main.Single(i => i.Operand is FieldReference f && f.Name == "denseButton" && i.OpCode == OpCodes.Stfld);
        Expect(dense.Previous.Operand is MethodReference make && make.Name == "ButtonAt" && dense.Previous.Previous.OpCode == OpCodes.Ldc_I4_1,
            "Dense toolbar uses the pointer-only button path");
        Expect(typeof(UIButton).GetInterfaces().Contains(typeof(UnityEngine.EventSystems.IPointerClickHandler)) &&
            !typeof(UnityEngine.EventSystems.ISubmitHandler).IsAssignableFrom(typeof(UIButton)),
            "Native UIButton handles pointer clicks, not keyboard/controller submit");
    }

    private static void CheckShortcutRowWiring()
    {
        using var plugin = ModuleDefinition.ReadModule(typeof(NativePanel).Assembly.Location);
        var nativePanel = plugin.GetType("AutoMiner.NativePanel");
        var window = nativePanel.NestedTypes.Single(t => t.Name == "Window");
        var ensureSettings = nativePanel.Methods.Single(m => m.Name == "EnsureSettings");
        Expect(ensureSettings.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldftn &&
            i.Operand is MethodReference m && m.Name == "CloseSettingsAtCross"), "Settings window wires its own native X callback");
        var addKey = window.NestedTypes.SelectMany(t => t.Methods).Single(m => m.Name.Contains("g__AddKey|"));
        var calls = addKey.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().ToArray();
        Expect(!calls.Any(m => m is GenericInstanceMethod generic && m.Name == "AddComponent" &&
            generic.GenericArguments.Any(t => t.FullName == "UnityEngine.UI.Button")),
            "The cloned native shortcut InputField must not add a second Selectable (Button)");
        Expect(calls.Count(m => m.DeclaringType.FullName == "UIButton" && m.Name == "add_onClick") == 2,
            "Both shortcut actions must use the same original UIButton click route as PlanetFinder");
        using var game = ModuleDefinition.ReadModule(typeof(UIButton).Assembly.Location);
        var click = game.GetType("UIButton").Methods.Single(m => m.Name == "OnPointerClick");
        var instructions = click.Body.Instructions;
        var loadButton = instructions.First(i => i.Operand is FieldReference f && f.Name == "button");
        Expect(loadButton.Next.Next.Operand is MethodReference op && op.Name == "op_Equality" &&
            loadButton.Next.Next.Next.OpCode.FlowControl == FlowControl.Cond_Branch &&
            instructions.Any(i => i.Operand is FieldReference f && f.Name == "onClick"),
            "Runtime UIButton must retain the null button branch and its own click event");
    }

    private static void CheckTurnAndDeferredFinishWiring()
    {
        using var plugin = ModuleDefinition.ReadModule(typeof(AutoMinerPlugin).Assembly.Location);
        var entry = plugin.GetType("AutoMiner.AutoMinerPlugin").Methods.Single(m => m.Name == "HoveredExtractor");
        Expect(entry.Body.Instructions.Any(i => i.Operand is FieldReference f && f.Name == nameof(RaycastLogic.castPrebuild)) &&
            !entry.Body.Instructions.Any(i => i.Operand is MemberReference m && m.Name.Contains("inhandItem")),
            "Oil rotation dispatch uses native prebuild picking without testing the held item");
        var commit = plugin.GetType("AutoMiner.OreWork").Methods.Single(m => m.Name == "Commit");
        var tick = plugin.GetType("AutoMiner.OreWork").Methods.Single(m => m.Name == "Tick");
        var revert = tick.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "EndFrame");
        Expect(tick.Body.ExceptionHandlers.Any(h => h.HandlerType == ExceptionHandlerType.Finally &&
            h.HandlerStart.Offset <= revert.Offset && h.HandlerEnd.Offset > revert.Offset),
            "In-progress unburial is unwound even when a validation frame throws or ends early");
        var publish = commit.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "Publish");
        Expect(commit.Body.Instructions.Where(i => i.Operand is MethodReference m && m.Name == "ApplyReplacement")
            .All(i => i.Offset > publish.Offset), "Never submit a miner while its restored veins are still temporary");
        var finish = commit.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "FinishDeferred");
        Expect(commit.Body.ExceptionHandlers.Any(h => h.HandlerType == ExceptionHandlerType.Finally &&
            h.HandlerStart.Offset <= finish.Offset && h.HandlerEnd.Offset > finish.Offset),
            "Instant build is finalized after sequential validation and queueing, even if the loop exits early");
        using var game = ModuleDefinition.ReadModule(typeof(PlanetFactory).Assembly.Location);
        var build = game.GetType("PlanetFactory").Methods.Single(m => m.Name == "BuildFinally");
        Expect(build.Body.Instructions.Any(i => i.Operand is MethodReference m && m.Name == "FlattenTerrain"),
            "Runtime BuildFinally may change terrain, so it must not be dispatched between vein snapshot checks");
    }

    private static void CheckPlacementRulesAndIl()
    {
        var defaults = new PlacementRules(PlacementRules.DefaultSmallMinimum, PlacementRules.DefaultAllowOutsideRange);
        Expect(defaults.MinimumFor(true) == 4 && defaults.MinimumFor(false) == 1, "Minimum four applies only to small miners");
        Expect(defaults.AllowOutsideRange, "Remote single-site placement must default to enabled");
        Expect(PlacementRules.PreservesReplacement(true, true, 12, 12), "Small-to-small accepts unchanged total coverage");
        Expect(!PlacementRules.PreservesReplacement(true, true, 12, 10), "Do not trade away shared bindings at unchanged distinct coverage");
        Expect(!PlacementRules.PreservesReplacement(true, false, 12, 16), "Higher total cannot justify losing a previously covered node");
        Expect(PlacementRules.PreservesReplacement(false, true, 12, 10), "Small-to-large preserves nodes, not ordinary-miner binding counts");
        Expect(new PlacementRules(0, true).SmallMinimum == 1 && new PlacementRules(257, false).SmallMinimum == 15, "Clamp edited config to the same 1–15 range as the slider");
        for (var i = 0; i < 8; ++i)
        {
            var inRange = (i & 1) != 0;
            var enabled = (i & 2) != 0;
            var validatorReady = (i & 4) != 0;
            Expect(PlacementRules.CanQueue(inRange, enabled, validatorReady) == (validatorReady && (inRange || enabled)),
                "Queueing requires the original checker; range is checked only when the request requires it");
        }

        var method = typeof(BuildTool_Click).GetMethod(nameof(BuildTool_Click.CheckBuildConditions), Type.EmptyTypes);
        // The TEST MonoMod build uses a direct MethodBody call that is not
        // portable to CoreCLR. Inspect the same original PE here; MonoSmoke
        // tests the actual generated delegate using the game's Mono runtime.
        using var native = ModuleDefinition.ReadModule(method.Module.FullyQualifiedName);
        var body = native.Types.Single(type => type.Name == nameof(BuildTool_Click)).Methods
            .Single(m => m.Name == method.Name && m.Parameters.Count == 0).Body;
        var original = body.Instructions.ToArray();
        var before = original.Select(i => (i.OpCode, i.Operand)).ToArray();
        Expect(original.Length > 1000 && NativeReach.PatchDistance(body), "The original DLL has a recognizable distance check");
        var inserted = body.Instructions.Except(original).ToArray();
        Expect(inserted.Length == 2 && inserted[0].OpCode == OpCodes.Ldarg_0 && inserted[0].Previous.OpCode == OpCodes.Mul &&
            inserted[0].Previous.Previous.Operand is FieldReference area && area.Name == nameof(Mecha.buildArea) &&
            inserted[1].OpCode == OpCodes.Call && ((MethodReference)inserted[1].Operand).Name == nameof(NativeReach.RangeForSurvey) &&
            body.Instructions.Where(i => !inserted.Contains(i)).Select(i => (i.OpCode, i.Operand)).SequenceEqual(before),
            "Only the squared distance limit is modified; height, soil and collision instructions remain");

        // Reproduce the old failure: a later mod can replace both live reads,
        // so a matcher on the composed wrapper cannot recognize that body.
        foreach (var instruction in original)
        {
            if (instruction.Operand is not FieldReference field || field.DeclaringType.Name != nameof(Mecha) || field.Name != nameof(Mecha.buildArea)) continue;
            instruction.OpCode = OpCodes.Pop;
            instruction.Operand = null;
            body.GetILProcessor().InsertAfter(instruction, Instruction.Create(OpCodes.Ldc_R4, 100000000f));
        }
        var foreign = body.Instructions.ToArray();
        Expect(!NativeReach.PatchDistance(body) && body.Instructions.SequenceEqual(foreign), "An edited live body is never treated as vanilla");
        using var after = ModuleDefinition.ReadModule(method.Module.FullyQualifiedName);
        Expect(NativeReach.PatchDistance(after.Types.Single(type => type.Name == nameof(BuildTool_Click)).Methods
            .Single(m => m.Name == method.Name && m.Parameters.Count == 0).Body),
            "The original method still matches after the simulated wrapper lost both distance fields");

        var tool = Record<BuildTool_Click>();
        var other = Record<BuildTool_Click>();
        Expect(NativeReach.RangeForSurvey(80f, tool) == 80f, "The override requires a live private scope");
        NativeReach.WithRadiusSquared(tool, 160000f, _ =>
        {
            Expect(NativeReach.RangeForSurvey(6400f, tool) == 160000f, "Far side of a normal planet can extend only the survey distance");
            Expect(NativeReach.RangeForSurvey(6400f, other) == 6400f, "Another tool retains the native distance");
            Expect(NativeReach.RangeForSurvey(164000f, tool) == 164000f, "The original limit is never reduced");
            var worker = System.Threading.Tasks.Task.Run(() => NativeReach.RangeForSurvey(6400f, tool)).GetAwaiter().GetResult();
            Expect(worker == 6400f, "The distance scope does not carry across threads");
            try { NativeReach.WithRadiusSquared<bool>(other, 180000f, _ => throw new ApplicationException("probe")); }
            catch (ApplicationException) { }
            Expect(NativeReach.RangeForSurvey(6400f, other) == 6400f && NativeReach.RangeForSurvey(6400f, tool) == 160000f,
                "An exceptional nested check restores the previous scope");
            return true;
        });
        Expect(NativeReach.RangeForSurvey(6400f, tool) == 6400f, "A following vanilla-range check cannot inherit a prior request");
    }

    private static void CheckWorldRecords()
    {
        var f = (PlanetFactory)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PlanetFactory));
        f.entityPool = new EntityData[4];
        f.prebuildPool = new PrebuildData[4];
        f.veinPool = new VeinData[4];
        f.entityConnPool = new int[f.entityPool.Length * 16];
        f.prebuildConnPool = new int[f.prebuildPool.Length * 16];
        f.entityCursor = f.prebuildCursor = f.veinCursor = 4;
        f.factorySystem = (FactorySystem)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(FactorySystem));
        f.factorySystem.minerPool = new MinerComponent[4];
        f.factorySystem.minerPool[2] = new MinerComponent { id = 2, entityId = 1, type = EMinerType.Oil, veins = new[] { 3 }, veinCount = 1 };
        f.entityPool[1] = new EntityData { id = 1, protoId = WorldOps.Oil, modelIndex = 100, pos = new UV(0, 200, 0), rot = UQ.identity, minerId = 2 };
        f.veinPool[3] = new VeinData { id = 3, amount = 150000, pos = new UV(0, 200, 0), colliderId = 11, type = EVeinType.Oil, productId = 1007 };
        Expect(WorldOps.TryObject(f, 1, out var stamp) && WorldOps.TryMiner(f, stamp, EMinerType.Oil, out var component) && component.veins[0] == 3,
            "A built extractor must resolve its owned miner slot and oil well");
        Expect(WorldOps.TryVein(f, 3, out var well) && !WorldOps.OilOccupied(f, well), "An empty well is eligible");
        Expect(!WorldOps.TryVein(f, 4, out _) && !WorldOps.TryObject(f, int.MinValue, out _), "Invalid pool indices must be rejected");
        Expect(!WorldOps.HasConnection(f, 1), "Empty connection pool means no attachment");
        f.WriteObjectConn(1, 10, true, -2, 1);
        Expect(WorldOps.HasConnection(f, 1), "A negative ghost ID in an upper slot must block rotation");
        f.ClearObjectConn(1);
        f.WriteObjectConn(1, 0, true, 2, 0);
        Expect(WorldOps.HasConnection(f, 1), "A completed belt must block rotation");
        f.ClearObjectConn(1);
        Expect(!WorldOps.HasConnection(f, 1), "Both kinds of connection can be removed by vanilla");

        var plan = new PrebuildData { id = 1, protoId = WorldOps.Oil, modelIndex = 100, pos = stamp.Position, pos2 = stamp.Position, rot = stamp.Rotation, rot2 = stamp.Rotation };
        plan.InitParametersArray(1);
        plan.parameters[0] = 3;
        f.prebuildPool[1] = plan;
        f.prebuildPool[1].parameters = (int[])plan.parameters.Clone();
        Expect(WorldOps.OilOccupied(f, well), "Pending extractor uniquely reserves the same oil well");
        Expect(WorldOps.MatchesPrebuild(f, 1, plan), "A paid prebuild matches its original pose and oil ID");
        f.prebuildPool[1].parameters[0] = 2;
        Expect(!WorldOps.MatchesPrebuild(f, 1, plan) && !WorldOps.OilOccupied(f, well), "Changing the binding invalidates the prebuild");
        f.prebuildPool[1].parameters[0] = 3;
        f.prebuildPool[1].itemRequired = 1;
        Expect(!WorldOps.MatchesPrebuild(f, 1, plan), "Do not report an unpaid object as a funded build");
        f.entityPool[1].modelId = 42;
        Expect(!WorldOps.Still(f, stamp), "A recycled entity slot must not authorize dismantle");
        f.factorySystem.minerPool[2].entityId = 3;
        Expect(!WorldOps.TryMiner(f, stamp, EMinerType.Oil, out _), "A mismatched miner slot must not authorize rotation");
        Expect(WorldOps.SameRemoval(new List<WorldOps.ObjectStamp> { stamp }, new List<WorldOps.ObjectStamp> { stamp }), "Unchanged demolition set is accepted");
        Expect(!WorldOps.SameRemoval(new List<WorldOps.ObjectStamp> { stamp }, new List<WorldOps.ObjectStamp>()), "Changed demolition set aborts");
    }

    private static void CheckMinerModes()
    {
        var f = (PlanetFactory)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PlanetFactory));
        f.entityCursor = f.prebuildCursor = f.veinCursor = 8;
        f.entityPool = new EntityData[f.entityCursor];
        f.prebuildPool = new PrebuildData[f.prebuildCursor];
        f.veinPool = new VeinData[f.veinCursor];
        f.factorySystem = (FactorySystem)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(FactorySystem));
        f.factorySystem.minerCursor = 8;
        f.factorySystem.minerPool = new MinerComponent[f.factorySystem.minerCursor];
        for (var i = 1; i < f.veinCursor; ++i)
            f.veinPool[i] = new VeinData { id = i, groupIndex = (short)(i == 7 ? 2 : 1), amount = 100,
                colliderId = i, pos = new UV(i, 200, 0), type = EVeinType.Iron };
        var target = new HashSet<int> { 1, 2, 3, 4, 5, 6 };
        AddMiner(1, WorldOps.Small, 1, 2, 2, 3, 4);
        AddMiner(2, WorldOps.Large, 3, 4, 5);
        AddMiner(3, WorldOps.Small, 7);
        AddMiner(4, WorldOps.Oil, 1);

        var defaults = new PlacementRules(4, true);
        var enabled = new PlacementRules(4, true, true);
        Expect(!defaults.ReplaceExistingMiners && defaults.AcceptsRemoval(0, 0), "Only additive behavior is allowed by default");
        foreach (var proto in new[] { WorldOps.Small, WorldOps.Large })
        {
            var append = DepositUse.Capture(f, target, defaults.ReplaceExistingMiners);
            Expect(append.Roots.Count == 0 && append.ReusableBodies(proto) == 0 && append.Required.Count == 0 &&
                append.Retained.SetEquals(new[] { 1, 2, 3, 4, 5 }), "Existing small and large miners stay in place for either held item");
            Expect(WorldOps.PreviewRemoval(null, f, append.Roots).Count == 0, "Additive mode cannot expand descendant belt removals");
            var replace = DepositUse.Capture(f, target, enabled.ReplaceExistingMiners);
            Expect(replace.Roots.Select(r => r.Id).SequenceEqual(new[] { 1, 2 }) && replace.IncludesLarge &&
                replace.ReusableBodies(proto) == 1 && replace.ReusableBodies(WorldOps.Oil) == 0 && replace.OldBindings == 7 &&
                replace.Required.SetEquals(append.Retained), "Replace the selected group's actual small/large miners; only a like body funds a new one");
            Expect(WorldOps.ApplyReplacement(null, null, replace.Roots, replace.Roots, null, proto, defaults) == 0,
                "Submit must reject an injected demolition plan before touching a player, a factory or native inventory");
            Expect(WorldOps.ApplyReplacement(null, null, new(), replace.Roots, null, proto, enabled) == 0,
                "Attachments cannot be removed without an authorized root");
        }
        var original = DepositUse.Capture(f, target, true);
        AddMiner(1, WorldOps.Small, 1, 2, 3, 4, 7);
        var shared = DepositUse.Capture(f, target, true);
        Expect(shared.Shared && !original.MatchesReplacement(shared), "Do not retire a miner also mining a different deposit");
        Expect(DepositUse.Capture(f, target, false).Retained.Contains(1), "Shared neighboring miners remain usable as retained coverage");
        AddMiner(1, WorldOps.Small, 1, 2, 3, 4);
        Expect(original.MatchesReplacement(DepositUse.Capture(f, target, true)), "An identical replacement snapshot still matches");
        AddGhost(1, WorldOps.Large, prefixId: 1, ore: 6);
        var withGhost = DepositUse.Capture(f, target, false);
        Expect(withGhost.Retained.Contains(6), "Built and pending advanced miners both count as retained sites");
        Expect(withGhost.Large.Count == 2 && withGhost.Large[1].Pending && withGhost.Large[1].Stamp.Id == -1 &&
            withGhost.Large[1].Nodes.SequenceEqual(new[] { 6 }), "A pending large miner uses the negative prebuild object ID even when the entity slot exists");
        f.prebuildPool[1].itemRequired = 1;
        Expect(withGhost.MatchesAdvanced(DepositUse.Capture(f, target, false)), "Funding a white ghost does not change the existing-pair cap or its ore snapshot");
        Expect(DepositUse.Capture(f, target, true).Pending && !original.MatchesReplacement(DepositUse.Capture(f, target, true)),
            "A real pending miner blocks destructive replan without authorizing its cancellation");
        AddGhost(1, WorldOps.Large, prefixId: 1, ore: 7);
        Expect(!DepositUse.Capture(f, target, true).Pending, "Advanced-miner settings before index 2048 are not ore IDs");
        var hovered = new HashSet<int>();
        WorldOps.ReadSolidMinerVeins(f, -1, hovered);
        Expect(hovered.SetEquals(new[] { 7 }), "Pointing at an advanced-miner ghost selects its ore, not its settings prefix");
        hovered.Clear();
        WorldOps.ReadSolidMinerVeins(f, 2, hovered);
        Expect(hovered.SetEquals(new[] { 3, 4, 5 }), "Pointing at a built advanced miner resolves its actual ore bindings");
        AddGhost(2, WorldOps.Small, prefixId: 0, ore: 6);
        Expect(DepositUse.Capture(f, target, false).Retained.Contains(6) && DepositUse.Capture(f, target, true).Pending,
            "Small miner prebuild parameters start at index zero");

        f.transport = (PlanetTransport)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PlanetTransport));
        f.transport.stationPool = new StationComponent[3];
        f.transport.stationCursor = 3;
        f.entityPool[2].stationId = 1;
        var station = f.transport.stationPool[1] = new StationComponent { id = 1, entityId = 2, minerId = 2,
            isVeinCollector = true, storage = new[] { new StationStore { count = 86 } } };
        Expect(WorldOps.CanRetireMiner(f, original.Roots[0]) && WorldOps.CanRetireMiner(f, original.Roots[1]),
            "Both types can retire and normal native salvage handles advanced-miner storage");
        station.storage[0].localOrder = -8;
        Expect(!WorldOps.CanRetireMiner(f, original.Roots[1]), "Pending logistics orders protect advanced miners");
        station.storage[0].localOrder = 0;
        station.workDroneCount = 1;
        Expect(!WorldOps.CanRetireMiner(f, original.Roots[1]), "An in-flight logistics drone protects its original station");
        station.workDroneCount = 0;
        station.minerId = 1;
        Expect(!WorldOps.CanRetireMiner(f, original.Roots[1]), "A mismatched station-to-miner link is not authorized for removal");

        void AddMiner(int id, int proto, params int[] ores)
        {
            f.entityPool[id] = new EntityData { id = id, protoId = (short)proto, minerId = id, rot = UQ.identity };
            f.factorySystem.minerPool[id] = new MinerComponent { id = id, entityId = id,
                type = proto == WorldOps.Oil ? EMinerType.Oil : EMinerType.Vein, veinCount = ores.Length, veins = ores };
        }
        void AddGhost(int id, int proto, int prefixId, int ore)
        {
            var offset = proto == WorldOps.Large ? 2048 : 0;
            var pending = new PrebuildData { id = id, protoId = (short)proto };
            pending.InitParametersArray(offset + 1);
            pending.parameters[0] = prefixId;
            pending.parameters[offset] = ore;
            f.prebuildPool[id] = pending;
        }
    }

    private static void CheckBatch()
    {
        var events = new List<string>();
        var credits = new List<int>();
        var taken = 0;
        int Submit(int amount, int recycle, int stock, bool current, bool demolition,
            Func<int, BuildBatch.Result> create, bool reusable = true)
        {
            events.Clear(); credits.Clear(); taken = 0;
            return BuildBatch.Submit(amount, recycle,
                () => { events.Add("debit"); return (++taken <= stock, taken + 10); },
                () => { events.Add("check"); return current; },
                i => { events.Add($"reuse:{i}"); return reusable; },
                () => { events.Add("dismantle"); return demolition; },
                i => { events.Add($"build:{i}"); return create(i); },
                i => { events.Add("refund"); credits.Add(i); });
        }
        var additiveEvents = new List<string>();
        int PlaceOnly(int reclaimed) => BuildBatch.Submit(1, reclaimed,
            () => { additiveEvents.Add("debit"); return (true, 0); },
            () => { additiveEvents.Add("check"); return true; },
            _ => throw new InvalidOperationException("Additive mode must not reclaim an old machine"), null,
            _ => { additiveEvents.Add("build"); return BuildBatch.Result.Created; },
            _ => throw new InvalidOperationException("Unexpected refund"));
        Expect(PlaceOnly(1) == 0 && additiveEvents.Count == 0, "A no-removal submission cannot fund a new machine from an old body");
        Expect(PlaceOnly(0) == 1 && additiveEvents.SequenceEqual(new[] { "debit", "check", "build" }),
            "Append-only submission never enters the demolition phase");
        var ok = Submit(3, 1, 2, true, true, _ => BuildBatch.Result.Created);
        Expect(ok == 3 && events.SequenceEqual(new[] { "debit", "debit", "check", "reuse:0", "dismantle", "build:0", "build:1", "build:2" }) && credits.Count == 0,
            "Reserve, revalidate, reclaim, dismantle and build in that order");
        Expect(Submit(2, 0, 1, true, true, _ => BuildBatch.Result.Created) == 0 && events.SequenceEqual(new[] { "debit", "debit", "refund" }) && credits.SequenceEqual(new[] { 11 }),
            "Stock shortfall must refund without dismantling");
        Expect(Submit(3, 1, 2, false, true, _ => BuildBatch.Result.Created) == 0 && !events.Contains("dismantle") && !events.Contains("reuse:0") && credits.Count == 2,
            "Stale layout must refund without modifying the factory");
        Expect(Submit(2, 1, 1, true, true, _ => BuildBatch.Result.Created, false) == 0 && !events.Contains("dismantle") && credits.SequenceEqual(new[] { 11 }),
            "A failed reclaim must not fund a new building or remove additional objects");
        Expect(Submit(3, 1, 2, true, false, _ => BuildBatch.Result.Created) == 0 && !events.Contains("build:0") && credits.SequenceEqual(new[] { 11, 12, 0 }),
            "Dismantle failure refunds each paid or reclaimed unit exactly once");
        Expect(Submit(3, 0, 3, true, true, i => i == 0 ? BuildBatch.Result.Created : BuildBatch.Result.Rejected) == 1 && credits.OrderBy(x => x).SequenceEqual(new[] { 12, 13 }),
            "Only confirmed rejects and undispatched units are refundable");
        Expect(Submit(3, 0, 3, true, true, _ => BuildBatch.Result.Uncertain) == 0 && !events.Contains("build:1") && credits.SequenceEqual(new[] { 12, 13 }),
            "Uncertain units cannot be refunded or retried");
        try { Submit(2, 0, 2, true, true, _ => throw new ApplicationException("native stand-in")); }
        catch (ApplicationException) { }
        Expect(!events.Contains("build:1") && credits.SequenceEqual(new[] { 12 }), "Native exceptions return only undispatched units");
    }

    private static void CheckCoverage()
    {
        var random = new Random(623);
        var small = new PrefabDesc { veinMiner = true, minerType = EMinerType.Vein };
        var large = new PrefabDesc { veinMiner = true, minerType = EMinerType.Vein, isVeinCollector = true };
        for (var i = 0; i < 8192; ++i)
        {
            var b = i % 4 == 0 ? NV.UnitX : i % 4 == 1 ? NV.UnitY : NV.Normalize(new NV(R(1), R(1), R(1)));
            var rotation = NQ.CreateFromAxisAngle(b, R(MathF.PI));
            // Pitch and roll vary too, so the pose is tested at multiple latitudes.
            rotation = NQ.Normalize(rotation * NQ.CreateFromYawPitchRoll(R(1), R(0.9f), R(0.8f)));
            var up = NV.Transform(NV.UnitY, rotation);
            var forward = NV.Transform(NV.UnitZ, rotation);
            var right = NV.Transform(NV.UnitX, rotation);
            var point = NV.Normalize(up * 200 + right * R(13) + forward * (R(14) - 7)) * 200;
            var gamePose = new UnityEngine.Pose(Convert(up * (i % 2 == 0 ? 199.51f : 207.35f)), new UQ(rotation.X, rotation.Y, rotation.Z, rotation.W));
            var approx = new SurfacePose(up, forward);
            var gamePoint = Convert(point * (i % 3 == 0 ? 0.75f : 1.07f));
            Expect(Prospecting.Contains(point, approx, false) == MinerComponent.IsTargetVeinInRange(gamePoint, gamePose, small), "Small miner differs from native coverage");
            Expect(Prospecting.Contains(point, approx, true) == MinerComponent.IsTargetVeinInRange(gamePoint, gamePose, large), "Large miner differs from native coverage");
        }
        var a = new SurfacePose(NV.UnitY, NV.UnitZ);
        Expect(!Prospecting.Contains(new NV(0, 200, -1.2f), a, false), "Small footprint apex is not a direction");
        Expect(Prospecting.Contains(new NV(6.25f, 200, -10f), a, true), "Large rectangle boundary is inclusive");
        Expect(!Prospecting.Contains(new NV(6.26f, 200, -10f), a, true), "Large rectangle width is bounded");
        Expect(!Prospecting.Contains(new NV(6.25f, 198, -17.75f), a, true), "Large rectangle alone does not imply 3D reach");
        var tilted = NQ.Normalize(NQ.CreateFromYawPitchRoll(0.41f, -0.24f, 0.37f));
        var u = new UQ(tilted.X, tilted.Y, tilted.Z, tilted.W);
        var angle = MathF.Sqrt(0.5f);
        var turn = u * new UQ(0, angle, 0, angle);
        Expect((turn * UV.forward - u * UV.right).sqrMagnitude < 1e-9f, "Native local +90 must turn local forward to local right");
        float R(float spread) => (float)(random.NextDouble() * 2 - 1) * spread;
    }

    private static UV Convert(NV p) => new(p.X, p.Y, p.Z);
    private static NV Sphere(float x, float z) => NV.Normalize(new NV(x, 200, z)) * 200;

    private static void CheckSearch()
    {
        var nodes = new List<OreSample>();
        for (var i = 0; i < 25; ++i)
            nodes.Add(new OreSample(100 + i, 1, Sphere((i % 5 - 2) * 1.8f, (i / 5 - 2) * 1.7f), true));
        nodes.Add(new OreSample(900, 1, Sphere(2.7f, 2), false));
        var clean = nodes.ToArray();
        nodes.Add(new OreSample(901, 2, Sphere(-0.5f, 1), false));
        foreach (var large in new[] { false, true })
        {
            var results = Prospecting.Generate(nodes.ToArray(), 1, large, NV.UnitY, NV.UnitZ, Array.Empty<SurfacePose>(), CancellationToken.None);
            var rerun = Prospecting.Generate(nodes.ToArray(), 1, large, NV.UnitY, NV.UnitZ, Array.Empty<SurfacePose>(), CancellationToken.None);
            var withoutForeign = Prospecting.Generate(clean, 1, large, NV.UnitY, NV.UnitZ, Array.Empty<SurfacePose>(), CancellationToken.None);
            Expect(results.Length is > 0 and <= 224, "A dense deposit must have bounded results");
            Expect(results.Select(PoseKey).SequenceEqual(rerun.Select(PoseKey)), "Identical snapshots produce the same proposal order");
            Expect(results.Select(PoseKey).ToHashSet().SetEquals(withoutForeign.Select(PoseKey)), "Foreign ore must not eliminate a proposal");
            Expect(results.Any(p => NV.Dot(p.Pose.Forward, NV.UnitZ) > 0.85f) && results.Any(p => NV.Dot(p.Pose.Forward, NV.UnitZ) < -0.85f), "Keep distinct approach directions");
            Expect(results.SelectMany(p => p.EstimatedIds).ToHashSet().IsSupersetOf(Enumerable.Range(100, 25)), "A compact target should be searchable on every side");
            foreach (var site in results)
            {
                Expect(MathF.Abs(site.Pose.Up.LengthSquared() - 1) < 1e-4f && MathF.Abs(NV.Dot(site.Pose.Up, site.Pose.Forward)) < 1e-4f,
                    "Positions must carry tangent headings");
                var expected = nodes.Where(n => n.Type == 1 && Prospecting.Contains(n.At200, site.Pose, large)).Select(n => n.Id).OrderBy(i => i).ToArray();
                Expect(site.EstimatedIds.SequenceEqual(expected), "Reported IDs must be exact geometric hits for the returned pose");
                Expect(site.TargetCount == expected.Count(i => i != 900), "Other deposits cannot count toward the target");
            }
        }
        var hint = new SurfacePose(NV.UnitY, NV.UnitZ);
        var old = new[] { new OreSample(1, 1, Sphere(0, -4), true) };
        var switched = Prospecting.Generate(old, 1, true, NV.UnitY, NV.UnitZ, new[] { hint }, CancellationToken.None);
        Expect(switched.Any(r => r.Pose.Up == hint.Up && r.Pose.Forward == hint.Forward), "Replacement must preserve the old pose as a hint");
        Expect(Prospecting.Generate(Array.Empty<OreSample>(), 1, false, NV.UnitY, NV.UnitZ, Array.Empty<SurfacePose>(), CancellationToken.None).Length == 0,
            "No deposit means no candidate");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var cancelled = false;
        try { _ = Prospecting.Generate(old, 1, false, NV.UnitY, NV.UnitZ, Array.Empty<SurfacePose>(), stop.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        Expect(cancelled, "Worker must respect a cancelled search");
    }

    private static (NV, NV) PoseKey(Prospect p) => (p.Pose.Up, p.Pose.Forward);

    // Research and other informational windows must not block a batch; only
    // paused/modal states and fullscreen modes that detach the world do.
    private static void CheckOverlayPolicy()
    {
        Expect(AutoMinerPlugin.OverlayBlocker(false, false, false, false, false, false, false, false) == null,
            "A running game with no overlay has no blocker");
        foreach (var (args, name) in new (bool[], string)[]
                 {
                     (new[] { true, false, false, false, false, false, false, false }, "paused"),
                     (new[] { false, true, false, false, false, false, false, false }, "fullscreen-paused"),
                     (new[] { false, false, true, false, false, false, false, false }, "esc-menu"),
                     (new[] { false, false, false, true, false, false, false, false }, "screenshot-tool"),
                     (new[] { false, false, false, false, true, false, false, false }, "milky-way"),
                     (new[] { false, false, false, false, false, true, false, false }, "star-map"),
                     (new[] { false, false, false, false, false, false, true, false }, "dyson-editor"),
                     (new[] { false, false, false, false, false, false, false, true }, "z-screen"),
                 })
            Expect(AutoMinerPlugin.OverlayBlocker(args[0], args[1], args[2], args[3], args[4], args[5], args[6], args[7]) == name,
                $"Overlay blocker names {name}");
        Expect(AutoMinerPlugin.OverlayBlocker(false, false, true, false, false, false, false, false) == "esc-menu",
            "Escape menu still blocks");
    }

    private static void CheckLayout()
    {
        var ore = Enumerable.Range(1, 10).ToArray();
        var proposals = new[] { ore.Take(6).ToArray(), ore.Skip(4).ToArray(), ore.Skip(6).ToArray() };
        var example = Layout.Select(proposals, ore, Array.Empty<int>(), 2, 4, (_, _) => false, i => i);
        Expect(example.SequenceEqual(new[] { 0, 1 }) && example.Sum(i => proposals[i].Length) == 12 &&
            example.SelectMany(i => proposals[i]).Distinct().Count() == 10, "Two shared nodes produce 12 bindings on a ten-node patch instead of 6+4");
        var collided = Layout.Select(proposals, ore, Array.Empty<int>(), 2, 4, (a, b) => a == 0 && b == 1, i => i);
        Expect(collided.SequenceEqual(new[] { 0, 2 }), "Shared ore is allowed, but intersecting machine bodies are not");
        Expect(Layout.Select(proposals, ore, Array.Empty<int>(), 1, 4, (_, _) => false, i => i).Length == 1, "Stock bounds overlapping layouts too");
        Expect(Layout.Select(proposals, ore, Array.Empty<int>(), 0, 4, (_, _) => false, i => i).Length == 0, "No material means no build");
        // Crowding the top score with mutually colliding poses must not cut off
        // a lower-ranked pair with a greater combined mining rate.
        var crowded = Enumerable.Range(0, 60).Select(_ => ore.Take(7).ToArray()).Concat(proposals.Take(2)).ToArray();
        Expect(Layout.Select(crowded, ore, Array.Empty<int>(), 2, 4, (a, b) => a < 60 || b < 60, i => i)
            .SequenceEqual(new[] { 60, 61 }), "An incompatible cluster of high-scoring poses must not hide a better pair");

        var equal = new[] { new[] { 1, 2, 3, 4 }, new[] { 3, 4, 5, 6 } };
        Expect(Layout.Select(equal, ore, Array.Empty<int>(), 1, 4, (_, _) => false, i => i, retained: equal[0])
            .SequenceEqual(new[] { 1 }), "At equal newly added bindings prefer more previously uncovered nodes");
        Expect(Layout.Select(proposals, ore, Array.Empty<int>(), 2, 4, (_, _) => false, i => i, retained: ore)
            .SequenceEqual(new[] { 0, 1 }), "A fully covered deposit still admits noncolliding miners with shared ore");
        var smallGroup = new[] { 1, 2, 3, 4 };
        var same = Enumerable.Range(0, 5).Select(_ => smallGroup).ToArray();
        Expect(Layout.Select(same, smallGroup, smallGroup, 5, 4, (_, _) => false, i => i).Length == 5,
            "The layout continues after full distinct coverage and does not cap repeats by deposit size or display slots");
        var minimum = new[] { new[] { 1, 2, 3, 3, 99 }, new[] { 1, 2, 3, 4 } };
        Expect(Layout.Select(minimum, smallGroup, Array.Empty<int>(), 2, 4, (_, _) => false, i => i).SequenceEqual(new[] { 1 }),
            "A three-point site cannot pass four by counting duplicates or neighboring IDs");
        Expect(Layout.Select(minimum, smallGroup, Array.Empty<int>(), 2, 3, (_, _) => false, i => i).Length == 2,
            "Reducing the configured minimum changes the eligible sites");
        Expect(Layout.Select(minimum, smallGroup, Array.Empty<int>(), 2, 5, (_, _) => false, i => i).Length == 0,
            "A threshold larger than the vein group cannot be met");
        Expect(Layout.Select(proposals, ore, new[] { 10 }, 1, 4, (_, _) => false, i => i).SequenceEqual(new[] { 1 }),
            "Replacement keeps old IDs even if they are not in the preferred candidate");
        Expect(Layout.Select(proposals, ore, new[] { 1, 10 }, 1, 4, (_, _) => false, i => i).Length == 0,
            "Do not accept a high-output layout that drops an old node");
        Expect(Layout.Select(proposals, ore, new[] { 99 }, 2, 4, (_, _) => false, i => i).Length == 0, "Missing old ID must stop replacement");
        var longOre = Enumerable.Range(101, 139).ToArray();
        var wide = new[] { longOre.Take(85).ToArray(), longOre.Skip(68).ToArray() };
        Expect(Layout.Select(wide, longOre, new[] { 101, 239 }, 2, 4, (_, _) => false, i => i).Length == 2, "Coverage masks extend past 64 and 128 IDs");
        var cap = new[] { new[] { 1, 2, 3, 4 }, new[] { 5, 6, 7, 8 }, new[] { 1, 2, 3, 4, 5, 6, 7, 8 } };
        Expect(Layout.Select(cap, ore, Array.Empty<int>(), 3, 4, (a, b) => a == 2 || b == 2, i => i).SequenceEqual(new[] { 2 }),
            "Prefer one machine over two at equal total and distinct coverage");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var cancelled = false;
        try { _ = Layout.Select(same, smallGroup, smallGroup, 5, 4, (_, _) => false, i => i, stop.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        Expect(cancelled, "Layout worker respects cancellation");
    }

    private static void CheckFootprints()
    {
        var a = new SolidBox(NV.Zero, NV.One, NQ.Identity);
        Expect(a.Touches(new SolidBox(new NV(1.5f, 0, 0), NV.One, NQ.Identity)), "Overlapping boxes are blocked");
        Expect(!a.Touches(new SolidBox(new NV(2.03f, 0, 0), NV.One, NQ.Identity)), "Separate boxes are not blocked");
        Expect(!a.Touches(new SolidBox(new NV(0, 2.1f, 0), NV.One, NQ.CreateFromAxisAngle(NV.UnitY, MathF.PI / 3))), "Altitude matters");
        var b = new SolidBox(new NV(1.21f, 0, 1.32f), new NV(1f, 0.4f, 2.1f), NQ.CreateFromAxisAngle(NV.UnitY, 0.57f));
        Expect(a.Touches(b) == b.Touches(a), "Box test must be symmetric");
        var part = new SolidBox(new NV(1.75f, 0, 2), new NV(0.2f, 0.5f, 0.2f), NQ.Identity);
        Expect(!a.Touches(part), "Do not block a separate protrusion with an enclosing rectangle");
    }
}
