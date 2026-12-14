using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AutoMiner;
using AutoMiner.Planning;
using BepInEx.Configuration;
using UnityEngine;

internal static partial class Program
{
    private static T Record<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static void CheckCursorAtDistance()
    {
        var planet = Record<PlanetData>();
        planet.radius = 200f;
        planet.scale = 1f;
        var physics = planet.physics = new PlanetPhysics(planet);
        physics.colChunks = Enumerable.Range(0, PlanetPhysics.kColBlockCount).Select(_ => new ColliderContainer()).ToArray();
        var near = physics.nearColliderLogic = new NearColliderLogic();
        near.Init(planet); // Pure collider data, no Unity GameObjects.
        var factory = Record<PlanetFactory>();
        factory.veinCursor = 9;
        factory.veinPool = new VeinData[9];
        var desc = new PrefabDesc { veinMiner = true, minerType = EMinerType.Vein };
        var item = Record<ItemProto>();
        item.ID = WorldOps.Small;
        var location = new Vector3(0f, 200.2f, 0f);
        for (var i = 1; i <= 7; ++i)
        {
            var at = new Vector3(((i - 1) % 3 - 1) * 0.9f, 210.3f, i <= 3 ? -8.6f : -8.9f);
            var shape = new ColliderData { pos = at, ext = new Vector3(0.25f, 0.25f, 0.25f), q = Quaternion.identity,
                idType = i | ((int)EColliderShape.Box << 24) | ((int)EObjectType.Vein << 26) };
            factory.veinPool[i] = new VeinData { id = i, amount = 10, groupIndex = (short)(i == 7 ? 2 : 1),
                productId = 1001, type = EVeinType.Iron, pos = at, colliderId = physics.AddColliderData(shape) };
            if (i <= 6)
                Expect(MinerComponent.IsTargetVeinInRange(at, new Pose(location, Quaternion.identity), desc), "Six raised points are in the vanilla mining fan");
        }
        var ids = new int[16];
        Expect(near.GetVeinsInAreaNonAlloc(location - Vector3.forward * 1.2f, 12f, ref ids) == 0,
            "Using the nominal placement height can lose all six points in the original broad query");
        var count = near.GetVeinsInAreaNonAlloc(new Vector3(0f, 209f, -1.2f), 12f, ref ids);
        Expect(count == 7, "The ground radial hint recovers the original broad-phase points, including a distinct neighboring group");
        var target = Enumerable.Range(1, 6).ToHashSet();
        var preview = new BuildPreview { item = item, desc = desc, lpos = location, lpos2 = location,
            lrot = Quaternion.identity, lrot2 = Quaternion.identity, condition = EBuildCondition.Ok, parameters = ids, paramCount = count };
        var exact = CursorSite.FromPreview(preview, item.ID, desc, location, 0f);
        Expect(exact != null && CursorSite.HasCandidate(0, exact) && !CursorSite.HasCandidate(0, null),
            "A native exact pose remains a candidate even when the search generates nothing");
        Expect(exact.Pose.Position.Equals(location) && exact.Pose.Rotation.Equals(Quaternion.identity) && exact.NativeNodes.Length == 7,
            "Capture keeps the native precise pose and snapshot IDs");
        Expect(exact.Matches(location, 0f) && !exact.Matches(location + Vector3.right, 0f) && !exact.Matches(location, 90f),
            "Moved cursor or changed yaw must not reuse a previous placement");
        Expect(exact.PreferredNode(factory, planet, location) is >= 1 and <= 6, "Native group selection favors the six covered points over the near neighboring group");
        var globe = CursorSite.FromPivot(location, Quaternion.identity, 0f);
        Expect(globe.NativeNodes.Length == 0 && globe.PreferredGeometricNode(factory.veinPool.Skip(1).Take(7).ToList(), desc, location, planet.realRadius) is >= 1 and <= 6,
            "A globe cursor without a native hand preview can still infer the group from its mining fan");
        Expect(NativeSurvey.ReadAcceptedNodes(factory, preview, true, 0, target, EVeinType.Iron, 1, 4, 0,
            out var accepted, out var product) == NativeSurvey.Rejection.None && accepted.Count == 6 && product == 1001,
            "Revalidated cursor keeps six actual nodes and excludes the adjoining group");
        preview.parameters[0] = 99;
        Expect(!exact.NativeNodes.Contains(99), "The next frame's native buffers cannot edit the cursor snapshot");
        preview.parameters = new[] { 1, 2, 2, 3, 7 };
        preview.paramCount = preview.parameters.Length;
        Expect(NativeSurvey.ReadAcceptedNodes(factory, preview, true, 0, target, EVeinType.Iron, 1, 4, 0,
            out _, out _) == NativeSurvey.Rejection.TooFewTargetNodes, "Duplicate IDs and other deposits cannot meet the four-node minimum");
        foreach (var rejected in new[] { EBuildCondition.Collide, EBuildCondition.OutOfReach, EBuildCondition.NeedGround })
        {
            preview.condition = rejected;
            Expect(NativeSurvey.ReadAcceptedNodes(factory, preview, false, 0, target, EVeinType.Iron, 1, 4, 0,
                out _, out _) == NativeSurvey.Rejection.NativeCondition, "An exact pose cannot overrule the native validator");
        }
        preview.coverObjId = 12;
        Expect(CursorSite.FromPreview(preview, item.ID, desc, location, 0f) == null, "An existing covered object is not an additive cursor candidate");

        // A ground-only failure becomes a provisional candidate; every other
        // failing condition stays rejected even when foundation is allowed.
        preview.coverObjId = 0;
        preview.parameters = new[] { 1, 2, 3, 4 };
        preview.paramCount = 4;
        preview.condition = EBuildCondition.NeedGround;
        Expect(NativeSurvey.ReadAcceptedNodes(factory, preview, false, 0, target, EVeinType.Iron, 1, 4, 0,
                out var grounded, out _, allowNeedGround: true) == NativeSurvey.Rejection.None && grounded.Count == 4 &&
            NativeSurvey.ReadAcceptedNodes(factory, preview, false, 0, target, EVeinType.Iron, 1, 4, 0,
                out _, out _) == NativeSurvey.Rejection.NativeCondition,
            "Only a missing-ground failure may become provisional when foundation will be laid");
        preview.condition = EBuildCondition.Collide;
        Expect(NativeSurvey.ReadAcceptedNodes(factory, preview, false, 0, target, EVeinType.Iron, 1, 4, 0,
            out _, out _, allowNeedGround: true) == NativeSurvey.Rejection.NativeCondition,
            "Collision, height and material failures are never repaired by foundation");

        item.ID = WorldOps.Oil;
        desc.oilMiner = true;
        preview.coverObjId = 0;
        preview.condition = EBuildCondition.Ok;
        preview.parameters = new[] { 8 };
        preview.paramCount = 1;
        factory.veinPool[8] = new VeinData { id = 8, type = EVeinType.Oil, productId = 1007, amount = 1000,
            colliderId = factory.veinPool[7].colliderId, pos = location };
        var oil = CursorSite.FromPreview(preview, item.ID, desc, location, 0f);
        Expect(oil != null && oil.NativeNodes.SequenceEqual(new[] { 8 }), "A valid oil preview freezes the game's exact target well");
        Expect(NativeSurvey.ReadAcceptedNodes(factory, preview, true, 0, null, EVeinType.Oil, 0, 1, 8,
                out var oilIds, out _) == NativeSurvey.Rejection.None && oilIds.SequenceEqual(new[] { 8 }) &&
            NativeSurvey.ReadAcceptedNodes(factory, preview, true, 0, null, EVeinType.Oil, 0, 1, 7,
                out _, out _) == NativeSurvey.Rejection.TooFewTargetNodes, "Oil placement can never carry a native approval to another well");
    }

    private static void CheckShortcuts()
    {
        bool Matches(KeyboardShortcut shortcut, KeyCode pressed, params KeyCode[] held) =>
            ShortcutInput.Matches(shortcut, key => key == pressed, held.Contains);
        Expect(Matches(ShortcutInput.PlaceDefault, KeyCode.Q, KeyCode.LeftAlt) &&
            Matches(ShortcutInput.PlaceDefault, KeyCode.Q, KeyCode.RightAlt) &&
            !Matches(ShortcutInput.PlaceDefault, KeyCode.Mouse2) &&
            !Matches(ShortcutInput.PlaceDefault, KeyCode.Q, KeyCode.LeftAlt, KeyCode.LeftShift),
            "Placement defaults to either Alt+Q and excludes middle mouse and extra modifiers");
        Expect(Matches(ShortcutInput.PanelDefault, KeyCode.Q, KeyCode.LeftControl) && Matches(ShortcutInput.PanelDefault, KeyCode.Q, KeyCode.RightControl),
            "Ctrl+Q opens the mining panel with either control key");
        Expect(!Matches(ShortcutInput.PanelDefault, KeyCode.Q) && !Matches(ShortcutInput.PanelDefault, KeyCode.S, KeyCode.LeftControl) &&
            !Matches(ShortcutInput.PanelDefault, KeyCode.Q, KeyCode.LeftControl, KeyCode.LeftShift) &&
            !Matches(ShortcutInput.PanelDefault, KeyCode.Q, KeyCode.LeftAlt) &&
            !Matches(ShortcutInput.PlaceDefault, KeyCode.Q, KeyCode.RightControl), "Ctrl+Q and Alt+Q cannot trigger each other's action");
        var oldPanel = new KeyboardShortcut(KeyCode.S, KeyCode.RightControl);
        Expect(ShortcutInput.SameChord(ShortcutInput.MigratePanelDefault(oldPanel, ShortcutInput.PlaceDefault, ShortcutInput.RotateDefault), ShortcutInput.PanelDefault) &&
            ShortcutInput.SameChord(ShortcutInput.MigratePanelDefault(oldPanel, ShortcutInput.PanelDefault, ShortcutInput.RotateDefault), oldPanel) &&
            ShortcutInput.MigratePanelDefault(KeyboardShortcut.Empty, ShortcutInput.PlaceDefault, ShortcutInput.RotateDefault).MainKey == KeyCode.None,
            "Migration updates the old default but preserves a disabled panel or Ctrl+Q collision");
        Expect(!Matches(ShortcutInput.PlaceDefault, KeyCode.Q), "The old Q no longer invokes placement");
        Expect(!Matches(ShortcutInput.RotateDefault, KeyCode.R), "Plain R does not rotate an existing extractor");
        Expect(Matches(ShortcutInput.RotateDefault, KeyCode.R, KeyCode.LeftAlt) && Matches(ShortcutInput.RotateDefault, KeyCode.R, KeyCode.RightAlt),
            "Either Alt accepts the extractor binding");
        Expect(!Matches(ShortcutInput.RotateDefault, KeyCode.R, KeyCode.LeftAlt, KeyCode.LeftShift), "Additional modifiers cannot trigger Alt+R");
        var captured = ShortcutInput.FromPress(KeyCode.Mouse2, key => key is KeyCode.RightControl or KeyCode.RightShift);
        Expect(Matches(captured, KeyCode.Mouse2, KeyCode.LeftControl, KeyCode.LeftShift) &&
            ShortcutInput.SameChord(captured, new KeyboardShortcut(KeyCode.Mouse2, KeyCode.RightShift, KeyCode.RightControl)) &&
            !ShortcutInput.SameChord(captured, ShortcutInput.PanelDefault), "Capture modifiers at press and compare both sides and ordering as the same chord");
        Expect(ShortcutInput.IsRecordable(KeyCode.Mouse2) && ShortcutInput.IsRecordable(KeyCode.F8) &&
            !ShortcutInput.IsRecordable(KeyCode.Mouse0) && !ShortcutInput.IsRecordable(KeyCode.Mouse1) &&
            !ShortcutInput.IsRecordable(KeyCode.Escape) && !ShortcutInput.IsRecordable(KeyCode.RightControl) &&
            !ShortcutInput.IsRecordable(KeyCode.JoystickButton0), "Recording accepts keyboard and middle mouse but reserves clicks, escape and lone modifiers");
        for (var key = KeyCode.Mouse2; key <= KeyCode.Mouse6; ++key)
        {
            var chord = ShortcutInput.FromPress(key, k => k == KeyCode.RightAlt);
            Expect(ShortcutInput.IsBindableMouse(key) && ShortcutInput.CaptureKey(false, k => k == key) == key &&
                Matches(chord, key, KeyCode.LeftAlt) && !Matches(chord, key) &&
                ShortcutInput.SameChord(KeyboardShortcut.Deserialize(chord.Serialize()), chord),
                "Every supported mouse button records without the aggregate key flag, matches with modifiers, and round-trips through config");
        }
        Expect(ShortcutInput.CaptureKey(true, key => key is KeyCode.Mouse0 or KeyCode.Mouse1) == KeyCode.None &&
            ShortcutInput.CaptureKey(true, key => key == KeyCode.F8) == KeyCode.F8, "Capture reserves primary clicks and still records keyboard keys");
        var custom = KeyboardShortcut.Deserialize("K + LeftControl");
        Expect(Matches(custom, KeyCode.K, KeyCode.RightControl) && !Matches(custom, KeyCode.R, KeyCode.RightControl), "A custom control shortcut uses its configured primary key");
        Expect(ShortcutInput.SameChord(ShortcutInput.MigrateDefault(KeyboardShortcut.Deserialize("Q"), KeyCode.Q, ShortcutInput.PlaceDefault), ShortcutInput.PlaceDefault) &&
            ShortcutInput.SameChord(ShortcutInput.MigrateDefault(KeyboardShortcut.Deserialize("Mouse2"), KeyCode.Mouse2, ShortcutInput.PlaceDefault), ShortcutInput.PlaceDefault) &&
            ShortcutInput.MigrateDefault(KeyboardShortcut.Deserialize("R"), KeyCode.R, ShortcutInput.RotateDefault).Modifiers.Contains(KeyCode.LeftAlt),
            "The previous plain default values migrate");
        Expect(ShortcutInput.MigrateDefault(custom, KeyCode.Q, ShortcutInput.PlaceDefault).Serialize() == custom.Serialize() &&
            !Matches(KeyboardShortcut.Empty, KeyCode.None) &&
            ShortcutInput.MigrateDefault(KeyboardShortcut.Empty, KeyCode.Mouse2, ShortcutInput.PlaceDefault).MainKey == KeyCode.None,
            "Migration preserves custom keys and a disabled binding remains inert");
    }

    private static void CheckPanelIntentAndRepeatPlacement()
    {
        var intent = new PanelIntent();
        intent.OpenSettings();
        Expect(!intent.Main && !intent.Settings && intent.Escape() == PanelIntent.Closed.None,
            "A closed main window cannot acquire settings or consume Escape");
        Expect(intent.ToggleMainShortcut() && intent.Main, "The panel shortcut opens the main window");
        intent.TogglePin();
        intent.OpenSettings();
        Expect(!intent.ToggleMainShortcut(), "The panel shortcut cannot close a pinned main window");
        intent.OpenSettings();
        Expect(intent.Main && intent.Settings && intent.Pinned && intent.Escape() == PanelIntent.Closed.Settings,
            "Repeated settings requests do not dismiss the window, and Escape closes settings first");
        Expect(intent.Main && intent.Pinned && !intent.Settings && intent.Escape() == PanelIntent.Closed.None,
            "Pinned main survives Escape without consuming Escape for another UI");
        intent.TogglePin();
        Expect(intent.Main && !intent.Pinned && intent.Escape() == PanelIntent.Closed.Main && !intent.Main,
            "Unpinning leaves the main open until Escape");
        intent.ToggleMainShortcut();
        intent.OpenSettings();
        Expect(intent.ToggleMainShortcut() && !intent.Main && !intent.Settings, "The unpinned shortcut closes the main window and its settings");
        intent.ToggleMainShortcut();
        intent.TogglePin();
        intent.OpenSettings();
        intent.CloseSettings();
        Expect(intent.Main && intent.Pinned && !intent.Settings, "The settings X keeps the main window and pin unchanged");
        intent.OpenSettings();
        Expect(intent.Settings, "The settings can reopen after clicking its X");
        intent.CloseMain();
        Expect(!intent.Main && !intent.Settings && !intent.Pinned, "The X can close a pinned main window and clears its pin on reopen");
        var targets = new HashSet<int> { 1, 2, 3 };
        var sameGroup = new VeinData { id = 2, groupIndex = 23, type = EVeinType.Coal };
        var adjoining = new VeinData { id = 3, groupIndex = 24, type = EVeinType.Coal };
        var distant = new VeinData { id = 4, groupIndex = 25, type = EVeinType.Coal };
        Expect(!OreWork.IsAnotherDeposit(false, EVeinType.Coal, 23, targets, sameGroup) &&
            !OreWork.IsAnotherDeposit(false, EVeinType.Coal, 23, targets, default) &&
            OreWork.IsAnotherDeposit(false, EVeinType.Coal, 23, targets, adjoining), "Small miners deduplicate by deposit and preserve a search on an unresolved ray");
        Expect(!OreWork.IsAnotherDeposit(true, EVeinType.Coal, -1, targets, adjoining) &&
            OreWork.IsAnotherDeposit(true, EVeinType.Coal, -1, targets, distant), "A captured large-miner cluster can include multiple vein groups");
    }

    private static void CheckPlanetPlanning()
    {
        var screen = new BatchScreenSample();
        Expect(screen.Due(10f, false), "The first open samples the current fullscreen overlay");
        screen.Set(10f, true);
        Expect(screen.Blocked && !screen.Due(10.05f, false) && screen.Due(10.05f, true),
            "Keep the last fullscreen state between samples; opening or switching planets can invalidate it");
        Expect(screen.Due(10.21f, false), "An idle window cannot hold a stale overlay state indefinitely");
        screen.Set(10.21f, false);
        Expect(!screen.Blocked && !screen.Due(10.22f, false), "Closing a fullscreen overlay restores the next sampled button state");
        var status = new PanelMessage("已完成", "Finished");
        Expect(status.At(2052) == "已完成" && status.At(1028) == "已完成" && status.At(1033) == "Finished" &&
            status.At(1041) == "Finished" && status.At(1036) == "Finished" && status.At(0) == "Finished",
            "Stored progress follows Chinese or English fallback when rendered");
        Expect(PanelText.Mineral(EVeinType.Oil, true) == "原油涌泉" && PanelText.Mineral(EVeinType.Oil, false) == "Crude Oil Seep" &&
            PanelText.Mineral((EVeinType)99, false) == "Mineral 99", "Mineral tooltip labels do not inherit unrelated game languages");
        Expect(MathF.Abs(BatchPanelLayout.AllWidth - 44.8f) < 0.001f && BatchPanelLayout.IconStart > BatchPanelLayout.AllWidth,
            "ALL is 20 percent narrower and still separated from the first icon");
        Expect(MathF.Abs(BatchPanelLayout.SettingsSliderWidth / BatchPanelLayout.SettingsColumnWidth - 0.8f) < 0.0001f,
            "The native minimum-coverage slider retains 80 percent of the original width");
        var gapAfterHeading = BatchPanelLayout.ShortcutButtonTop - BatchPanelLayout.ShortcutHeadingHeight;
        var gapAfterButton = BatchPanelLayout.ShortcutRowPitch - BatchPanelLayout.ShortcutButtonTop - BatchPanelLayout.ShortcutButtonHeight;
        Expect(BatchPanelLayout.Header + BatchPanelLayout.ShortcutHintTop + BatchPanelLayout.ShortcutHintHeight +
            BatchPanelLayout.SettingsBottomPadding <= BatchPanelLayout.SettingsHeight &&
            BatchPanelLayout.Header + BatchPanelLayout.DepositRowsSliderTop + 50 +
            BatchPanelLayout.SettingsBottomPadding <= BatchPanelLayout.SettingsHeight &&
            gapAfterHeading is >= 2 and <= 6 && gapAfterButton is >= 4 and <= 10 &&
            BatchPanelLayout.ShortcutInputLeft + BatchPanelLayout.ShortcutInputWidth < BatchPanelLayout.ShortcutResetLeft &&
            BatchPanelLayout.ShortcutResetLeft + BatchPanelLayout.ShortcutResetWidth <= BatchPanelLayout.SettingsColumnWidth,
            "Native capture and reset stay in the shortcut column without overlapping or clipping the hint");
        const float titleLeft = BatchPanelLayout.Side + 10f;
        var titleLimit = BatchPanelLayout.MaxTitleWidth(BatchPanelLayout.StandardWidth, titleLeft, true);
        Expect(BatchPanelLayout.PinArtSize < BatchPanelLayout.PinHitSize && BatchPanelLayout.PinArtSize > 16 &&
            BatchPanelLayout.GearToPin - BatchPanelLayout.GearSize == 1 &&
            titleLeft + titleLimit + 8 + BatchPanelLayout.TextGearToPin + BatchPanelLayout.PinHitSize <=
                BatchPanelLayout.StandardWidth - BatchPanelLayout.CloseReserve,
            "The larger pin sits beside the gear and still clears the native close button");
        Expect(BatchPanelLayout.PlacementCheckPitch >= BatchPanelLayout.PlacementCheckSize &&
            BatchPanelLayout.MinerSpeedTop >= BatchPanelLayout.SmallMinimumTop + 44 &&
            BatchPanelLayout.DepositRowsSliderTop >= BatchPanelLayout.RateFormatTop + BatchPanelLayout.PlacementCheckPitch &&
            BatchPanelLayout.SingleReplaceTop > BatchPanelLayout.ReuseTop &&
            BatchPanelLayout.RateFormatTop > BatchPanelLayout.BatchReplaceTop,
            "Full-size native checkbox hit regions do not overlap other options or the slider");
        CheckPanelIntentAndRepeatPlacement();
        var ordinary = new PlacementRules(3, true);
        Expect(!ordinary.DenseSmallMiners && ordinary.RestoreBuried && !PlacementRules.ForPlanet(false).RestoreBuried,
            "Dense search is opt-in, restoration defaults on only for explicitly targeted solid deposits");
        Expect(BuriedVeins.IsBuried(EVeinType.Coal, 200, 150) && BuriedVeins.IsBuried(EVeinType.Iron, 200, 140) &&
            !BuriedVeins.IsBuried(EVeinType.Coal, 200, 200) && !BuriedVeins.IsBuried(EVeinType.Oil, 200, 150) &&
            !BuriedVeins.IsBuried(EVeinType.Coal, 200, float.NaN), "Only real buried solid veins are eligible for a restore plan");
        var helpLeft = BatchPanelLayout.PlacementCheckSize + BatchPanelLayout.CheckHelpGap;
        Expect(helpLeft + BatchPanelLayout.CheckHelpMaxWidth < BatchPanelLayout.SettingsColumnWidth,
            "Native help and the checkbox have space inside the settings column");
        var external = true;
        var removalReads = 0;
        bool RemovalMatches() { ++removalReads; return external; }
        Expect(OreWork.CommitAuthorized(true, true, RemovalMatches), "The planned small-miner cluster begins with a verified removal snapshot");
        external = false;
        for (var placed = 1; placed < 9; ++placed)
            Expect(OreWork.CommitAuthorized(true, false, RemovalMatches), "Fresh small-miner submissions do not authorize demolition of their own additions");
        Expect(removalReads == 1 && !OreWork.CommitAuthorized(false, false, RemovalMatches) &&
            !OreWork.CommitAuthorized(true, true, RemovalMatches), "Invalid veins still stop a sequence and a real removal plan must be checked");
        var brush = Record<BuildTool_Reform>();
        brush.brushType = 4;
        brush.brushColor = 19;
        brush.buryVeins = true;
        Expect(FoundationStyle.ReadTool(brush) == (4, 19) && brush.buryVeins,
            "Read the current vanilla style and color without modifying terrain-tool state");
        brush.brushType = 7;
        brush.brushColor = 31;
        Expect(FoundationStyle.ReadTool(brush) == (7, 31), "The vanilla no-decal style is retained");
        brush.brushType = 0;
        brush.brushColor = 99;
        Expect(FoundationStyle.ReadTool(brush) == (7, 0) && FoundationStyle.Read(null) == (7, 0),
            "Missing or invalid input cannot select the unpaved type or wrap the palette index");
        var available = new HashSet<EVeinType>();
        var chosen = new HashSet<EVeinType>();
        var living = new HashSet<EVeinType> { EVeinType.Iron, EVeinType.Oil };
        var extra = Record<VeinProto>();
        extra.ID = 99;
        var catalog = MineralFilter.Catalog(new[] { extra }, living);
        Expect(catalog.Contains(EVeinType.Copper) && catalog.Contains((EVeinType)99) && !catalog.Contains(EVeinType.Max) &&
            !catalog.Contains(EVeinType.None), "Show unavailable vanilla minerals and additional registered types, not sentinels");
        MineralFilter.Reconcile(available, chosen, living, true);
        MineralFilter.Toggle(available, chosen, EVeinType.Copper);
        Expect(chosen.SetEquals(living), "An absent mineral cannot be selected");
        MineralFilter.Toggle(available, chosen, EVeinType.None);
        MineralFilter.Reconcile(available, chosen, living, false);
        Expect(chosen.Count == 0, "An unchanged census does not undo manual deselection");
        MineralFilter.Toggle(available, chosen, EVeinType.None);
        Expect(chosen.SetEquals(living), "ALL selects only minerals on the planet");
        living.Remove(EVeinType.Oil);
        MineralFilter.Reconcile(available, chosen, living, false);
        Expect(!chosen.Contains(EVeinType.Oil) && chosen.SetEquals(living), "Depleted minerals are removed from the selection");
        living.Clear();
        living.Add(EVeinType.Copper);
        MineralFilter.Reconcile(available, chosen, living, true);
        Expect(chosen.SetEquals(living), "The switched planet starts with its own selection");
        if (!FoundationWork.FlattenAvailable)
            foreach (var method in typeof(PlanetFactory).GetMethods(
                         System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance))
                if (method.Name.Contains("Flatten")) Console.WriteLine("flatten candidate: " + method);
        Expect(FoundationWork.FlattenAvailable, "The installed game's flatten method must bind without changing vein burial");
        var empty = new HashSet<EVeinType>();
        var filtered = new BatchTargets();
        var iron = new VeinData { id = 1, type = EVeinType.Iron };
        var seep = new VeinData { id = 2, type = EVeinType.Oil };
        filtered.Add(iron, empty);
        filtered.Add(seep, empty);
        Expect(filtered.Solid.Count == 0 && filtered.Wells.Count == 0 && !BatchTargets.HasSelection(empty, true) &&
            !BatchTargets.HasSelection(empty, false), "An explicitly empty filter does not queue any deposit or oil task");
        var onlyOil = new HashSet<EVeinType> { EVeinType.Oil };
        filtered.Add(iron, onlyOil);
        filtered.Add(seep, onlyOil);
        Expect(filtered.Solid.Count == 0 && filtered.Wells.SequenceEqual(new[] { 2 }) &&
            !BatchTargets.HasSelection(onlyOil, true) && BatchTargets.HasSelection(onlyOil, false), "Oil-only selection never starts solid tasks");
        var onlyIron = new HashSet<EVeinType> { EVeinType.Iron };
        filtered.Add(iron, onlyIron);
        filtered.Add(seep, onlyIron);
        Expect(filtered.Solid.Count == 1 && filtered.Wells.Count == 1 && BatchTargets.HasSelection(onlyIron, true) &&
            !BatchTargets.HasSelection(onlyIron, false), "Solid-only selection does not add oil wells");
        for (var typeCount = 0; typeCount <= 40; ++typeCount)
        {
            var layout = new BatchPanelLayout(BatchPanelLayout.StandardWidth, typeCount);
            var fits = true;
            for (var i = 0; i < typeCount; ++i)
                fits &= layout.IconX(i) >= BatchPanelLayout.IconStart && layout.IconX(i) + BatchPanelLayout.IconSize <= layout.InnerWidth &&
                    layout.IconY(i) + BatchPanelLayout.IconSize <= layout.FilterHeight - 20;
            Expect(fits && BatchPanelLayout.EquipmentTop >= 24 &&
                BatchPanelLayout.ToolbarTop > BatchPanelLayout.EquipmentTop + BatchPanelLayout.EquipmentHeight &&
                BatchPanelLayout.EquipmentX(2) + BatchPanelLayout.IconSize < BatchPanelLayout.BatchButtonLeft &&
                BatchPanelLayout.BatchButtonLeft + BatchPanelLayout.BatchButtonWidth <= layout.InnerWidth &&
                layout.SummaryTop >= BatchPanelLayout.ToolbarTop + layout.FilterHeight &&
                layout.WindowHeight >= BatchPanelLayout.Header + layout.SummaryTop + 68,
                "Planet header, single equipment row, wrapping minerals and footer occupy separate space");
        }
        Expect(BatchPanelLayout.KeepOrChooseEquipment(-1, 3) == 0 &&
            BatchPanelLayout.KeepOrChooseEquipment(1, 3) == 1 && BatchPanelLayout.KeepOrChooseEquipment(1, 4) == 2 &&
            BatchPanelLayout.KeepOrChooseEquipment(2, 0) == -1 && !BatchPanelLayout.EquipmentAvailable(3, 2),
            "Choose a usable default, retain a valid user choice, and never target a disabled equipment tile");
        Expect(BatchPanelLayout.EquipmentHasTargets(0, true, false) && !BatchPanelLayout.EquipmentHasTargets(0, false, true) &&
            BatchPanelLayout.EquipmentHasTargets(1, false, true) && !BatchPanelLayout.EquipmentHasTargets(1, true, false) &&
            BatchPanelLayout.EquipmentHasTargets(2, false, false), "The shared action button respects ore filters except for orbital collectors");
        var plan = new BatchTargets();
        plan.Add(new VeinData { id = 1, type = EVeinType.Iron, groupIndex = 3, pos = new Vector3(0, 200, 0) });
        plan.Add(new VeinData { id = 2, type = EVeinType.Iron, groupIndex = 3, pos = new Vector3(1, 200, 0) });
        plan.Add(new VeinData { id = 3, type = EVeinType.Copper, groupIndex = 3, pos = new Vector3(2, 200, 0) });
        plan.Add(new VeinData { id = 4, type = EVeinType.Oil, groupIndex = 4 });
        plan.Add(new VeinData { id = 5, type = EVeinType.Oil, groupIndex = 4 });
        plan.Add(new VeinData { id = 0, type = EVeinType.Iron, groupIndex = 3 });
        plan.BuildClusters();
        Expect(plan.Deposits.Count == 2 && plan.Deposits[0].Seeds.SequenceEqual(new[] { 1, 2 }) &&
            plan.Deposits[1].Type == EVeinType.Copper && plan.Wells.SequenceEqual(new[] { 4, 5 }),
            "All ore types get separate group work; each oil well gets a separate exact task");
        var append = PlacementRules.ForPlanet(false);
        var replace = PlacementRules.ForPlanet(true);
        Expect(append.AllowOutsideRange && !append.AllowDistantRemoval && !append.AcceptsRemoval(1, 1),
            "A new planet batch is additive by default, even outside reach");
        Expect(replace.AllowDistantRemoval && replace.AcceptsRemoval(1, 1) && !new PlacementRules(4, true, true).AllowDistantRemoval,
            "Only explicitly enabled planet replacement can authorize a distant removal");
        var f = Record<PlanetFactory>();
        f.entityCursor = f.prebuildCursor = 4;
        f.entityPool = new EntityData[4];
        f.entityConnPool = new int[4 * 16];
        f.prebuildPool = new PrebuildData[4];
        f.prebuildConnPool = new int[4 * 16];
        f.factorySystem = Record<FactorySystem>();
        f.factorySystem.minerCursor = 4;
        f.factorySystem.minerPool = new MinerComponent[4];
        f.factorySystem.inserterCursor = 4;
        f.factorySystem.inserterPool = new InserterComponent[4];
        var anchor = new Vector3(0, 200.2f, 0);
        var well = new VeinData { id = 9, type = EVeinType.Oil, minerCount = 1 };
        Expect(!WorldOps.OilOccupied(f, well) && BulkOil.ReadOccupancy(f, 9, anchor, out _) == BulkOil.Occupancy.Empty,
            "A stale display count cannot reserve an empty oil well");
        f.entityPool[1] = new EntityData { id = 1, protoId = WorldOps.Oil, minerId = 1, pos = anchor };
        f.factorySystem.minerPool[1] = new MinerComponent { id = 1, entityId = 1, type = EMinerType.Oil, veinCount = 1, veins = new[] { 9 } };
        well.minerCount = 0;
        var occupied = BulkOil.ReadOccupancy(f, 9, anchor, out var original);
        Expect(WorldOps.OilOccupied(f, well) && !WorldOps.OilOccupied(f, well, 1) &&
            occupied == BulkOil.Occupancy.Built && original.Id == 1,
            "A live extractor occupies the exact oil well even without a display registration");
        Expect(WorldOps.PreviewRemoval(null, f, new() { original }, true)?.Count == 1, "Confirmed batch demolition can plan one isolated oil root without a range probe");
        Expect(WorldOps.ApplyReplacement(null, null, new() { original }, new() { original }, null, WorldOps.Oil, replace) == 0,
            "Dismantle submission without live preflight and post-dismantle validation must stop before touching the world");
        Expect(WorldOps.ApplyReplacement(null, null, new() { original }, new() { original }, null, WorldOps.Oil, append) == 0,
            "The default batch policy cannot dispatch a nonempty demolition plan");
        f.WriteObjectConn(1, 0, true, -2, 1);
        Expect(WorldOps.PreviewRemoval(null, f, new() { original }, true) == null, "Batch demolition never expands into a connected prebuild");
        f.ClearObjectConn(1);
        f.factorySystem.inserterPool[1] = new InserterComponent { id = 1, pickTarget = 1 };
        Expect(WorldOps.PreviewRemoval(null, f, new() { original }, true) == null, "A live sorter target protects a root even without an object-connection row");
        f.factorySystem.inserterPool[1] = default;
        f.factorySystem.minerPool[1].insertTarget = 2;
        Expect(WorldOps.PreviewRemoval(null, f, new() { original }, true) == null, "Miner output targets are never dismantled by the bulk job");
        f.factorySystem.minerPool[1].insertTarget = 0;
        Expect(AutoMinerPlugin.TurnViewAllowed(EViewMode.Normal, EBlueprintMode.None) &&
            !AutoMinerPlugin.TurnViewAllowed(EViewMode.Starmap, EBlueprintMode.None), "Oil rotation accepts ordinary inspection, not the remote map");
        Expect(OilWork.HoveredObject(1, WorldOps.Oil, 0, 0) == 1 && OilWork.HoveredObject(0, 0, 2, WorldOps.Oil) == -2 &&
            OilWork.HoveredObject(1, WorldOps.Small, 2, WorldOps.Oil) == 0, "Oil rotation selects only the hovered native object and preserves signed prebuild IDs");
        var ghost = new PrebuildData { id = 2, protoId = WorldOps.Oil, paramCount = 1, parameters = new[] { 9 }, pos = anchor };
        var turned = new Quaternion(0, 0.70710678f, 0, 0.70710678f);
        for (var required = 0; required <= 1; ++required)
        {
            var rotated = ghost;
            rotated.itemRequired = (short)required;
            OilWork.SetPendingRotation(ref rotated, turned, 42);
            Expect(rotated.id == ghost.id && rotated.protoId == ghost.protoId && rotated.pos.Equals(anchor) &&
                rotated.itemRequired == required && OilWork.PendingWell(rotated) == 9 && rotated.rot.Equals(turned) &&
                rotated.rot2.Equals(turned) && rotated.colliderId == 42,
                "Turning either green or white extractor keeps its original ID, site, funding and well");
        }
        Expect(OilWork.PendingWell(default) == 0, "Malformed prebuild parameters do not select a well");
        f.prebuildPool[2] = ghost;
        Expect(BulkOil.ReadOccupancy(f, 9, anchor, out _) == BulkOil.Occupancy.Pending && WorldOps.OilOccupied(f, well, 1),
            "A pending oil prebuild is preserved even if the only live extractor could otherwise be replaced");
        f.prebuildPool[2].isDestroyed = true;
        Expect(BulkOil.ReadOccupancy(f, 9, anchor, out _) == BulkOil.Occupancy.Unsafe, "A reconstructable oil site cannot enter the batch removal plan");

        var smallBrush = FoundationWork.BrushFor(new PrefabDesc
        {
            buildColliders = new[] { new ColliderData { pos = UnityEngine.Vector3.zero, ext = new UnityEngine.Vector3(1.5f, 1.5f, 1.5f) } }
        });
        var largeBrush = FoundationWork.BrushFor(new PrefabDesc
        {
            buildColliders = new[] { new ColliderData { pos = UnityEngine.Vector3.zero, ext = new UnityEngine.Vector3(5f, 1f, 5f) } }
        });
        Expect(smallBrush is >= 3 and <= 10 && largeBrush > smallBrush, "Foundation brush grows with the machine footprint");
        Expect(!FoundationWork.CanLay(null, null, UnityEngine.Vector3.zero, 4, out _, out _),
            "Foundation preflight refuses a missing world instead of writing terrain");
        Expect(!CheatEnablerCompat.InstantBuild && !CheatEnablerCompat.ArchitectMode,
            "CheatEnabler compatibility stays inert when CheatEnabler is not loaded");

        {
            // Advanced miners we place run at 300%; every other building stays alone.
            var shop = Record<PlanetFactory>();
            shop.entityPool = new EntityData[3];
            shop.prebuildPool = new PrebuildData[3];
            shop.entityPool[1] = new EntityData { id = 1, protoId = WorldOps.Large, minerId = 1 };
            shop.entityPool[2] = new EntityData { id = 2, protoId = WorldOps.Small, minerId = 2 };
            var system = Record<FactorySystem>();
            system.minerPool = new MinerComponent[3];
            system.minerPool[1] = new MinerComponent { id = 1, entityId = 1, speed = 10000, speedDamper = 1f };
            system.minerPool[2] = new MinerComponent { id = 2, entityId = 2, speed = 10000, speedDamper = 1f };
            typeof(PlanetFactory).GetField(nameof(PlanetFactory.factorySystem))!.SetValue(shop, system);
            Expect(MinerSpeed.Boost == 30000, "300% speed is the vanilla 10000 unit times three");
            Expect(MinerSpeed.Apply(shop, 1) && system.minerPool[1].speed == MinerSpeed.Boost,
                "A placed advanced miner is switched to the boosted speed");
            Expect(!MinerSpeed.Apply(shop, 2) && system.minerPool[2].speed == 10000,
                "Ordinary miners keep the vanilla speed");
            Expect(!MinerSpeed.Apply(shop, 3) && !MinerSpeed.Apply(shop, 0) && !MinerSpeed.Apply(null, 1),
                "Missing slots and a missing factory are ignored instead of throwing");
            // Vanilla allocates entity ids from their own pool, so the speed must
            // follow the native build event rather than the prebuild id.
            var ghostShop = Record<PlanetFactory>();
            ghostShop.entityPool = new EntityData[8];
            ghostShop.prebuildPool = new PrebuildData[8];
            var trackedPlanet = Record<PlanetData>();
            trackedPlanet.id = 1203;
            typeof(PlanetFactory).GetProperty(nameof(PlanetFactory.planet))!.GetSetMethod(true)!
                .Invoke(ghostShop, new object[] { trackedPlanet });
            ghostShop.prebuildPool[5] = new PrebuildData { id = 5, protoId = WorldOps.Large };
            typeof(PlanetFactory).GetField(nameof(PlanetFactory.factorySystem))!.SetValue(ghostShop, system);
            ghostShop.entityPool[7] = new EntityData { id = 7, protoId = WorldOps.Large, minerId = 1 };
            system.minerPool[1].entityId = 7;
            system.minerPool[1].speed = 10000;
            MinerSpeed.Track(ghostShop, 5);
            typeof(MinerSpeed).GetMethod("OnBuilt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .Invoke(null, new object[] { ghostShop, 7, 5 });
            Expect(system.minerPool[1].speed == MinerSpeed.Boost,
                "The built event applies 300% to the real entity id, not the prebuild id");
        }
        var pending = Record<PlanetFactory>();
        pending.prebuildCursor = 2;
        pending.prebuildPool = new PrebuildData[2];
        var white = new PrebuildData
        {
            protoId = WorldOps.Large, modelIndex = 5, itemRequired = 1,
            pos = new UnityEngine.Vector3(0f, 200f, 0f), pos2 = new UnityEngine.Vector3(0f, 200f, 0f),
            rot = UnityEngine.Quaternion.identity, rot2 = UnityEngine.Quaternion.identity
        };
        white.InitParametersArray(2);
        white.parameters[0] = 1;
        white.parameters[1] = 2;
        pending.prebuildPool[1] = white;
        pending.prebuildPool[1].id = 1;
        Expect(WorldOps.MatchesPrebuild(pending, 1, white, allowUnfunded: true) &&
            !WorldOps.MatchesPrebuild(pending, 1, white), "An unfunded white ghost is accepted only when the caller expects one");
        var bare = Record<PlanetFactory>();
        bare.prebuildCursor = 2;
        bare.prebuildPool = new PrebuildData[2];
        var station = new PrebuildData
        {
            protoId = 2105, modelIndex = 117, itemRequired = 0, paramCount = 0,
            pos = UnityEngine.Vector3.zero, pos2 = UnityEngine.Vector3.zero,
            rot = UnityEngine.Quaternion.identity, rot2 = UnityEngine.Quaternion.identity
        };
        bare.prebuildPool[1] = station;
        bare.prebuildPool[1].id = 1;
        Expect(WorldOps.MatchesPrebuild(bare, 1, station),
            "A parameterless prebuild verifies without a parameter array (orbital collector)");
        var captured = new Dictionary<int, UnityEngine.Vector3> { [11] = new(1f, 2f, 3f), [12] = new(4f, 5f, 6f) };
        (bool, UnityEngine.Vector3, EVeinType, bool) ReadOnlyCaptured(int id) => id switch
        {
            11 => (true, new UnityEngine.Vector3(1f, 2f, 3f), EVeinType.Iron, true),
            12 => (true, new UnityEngine.Vector3(4f, 5f, 6f), EVeinType.Iron, true),
            _ => (true, new UnityEngine.Vector3(9f, 9f, 9f), EVeinType.Iron, true)
        };
        Expect(OreWork.SnapshotSame(captured, EVeinType.Iron, ReadOnlyCaptured),
            "A cluster snapshot ignores same-type veins outside the captured nodes");
        (bool, UnityEngine.Vector3, EVeinType, bool) Moved(int id) =>
            id == 12 ? (true, new UnityEngine.Vector3(4f, 5f, 7f), EVeinType.Iron, true) : ReadOnlyCaptured(id);
        Expect(!OreWork.SnapshotSame(captured, EVeinType.Iron, Moved),
            "A moved captured node still invalidates the snapshot");

        var gas = Record<PlanetData>();
        gas.type = EPlanetType.Gas;
        gas.radius = 200f;
        gas.scale = 1f;
        gas.gasItems = new[] { 1120 };
        gas.loaded = gas.factoryLoaded = true;
        gas.factory = Record<PlanetFactory>();
        var ring = new List<UnityEngine.Vector3>(CollectorWork.Target);
        for (var k = 0; k < CollectorWork.Target; ++k)
        {
            var angle = k * (UnityEngine.Mathf.PI * 2f / CollectorWork.Target);
            ring.Add(new UnityEngine.Vector3(UnityEngine.Mathf.Cos(angle), 0f, UnityEngine.Mathf.Sin(angle)) * 800f);
        }
        Expect(CollectorWork.Spaced(ring), "The 40 equator targets respect the native stellar spacing");
        var claimed = new bool[ring.Count];
        Expect(CollectorWork.Match(ring, claimed, ring[7]) == 7 && CollectorWork.Match(ring, claimed, ring[7]) == 7,
            "A collector sitting on a grid target is kept");
        ring[1] = ring[0];
        Expect(!CollectorWork.Spaced(ring), "Coincident targets are rejected instead of queued");
        Expect(CollectorWork.CanCollect(gas), "A loaded gas giant with gas items accepts orbital collectors");
        gas.type = EPlanetType.Desert;
        Expect(!CollectorWork.CanCollect(gas) && !CollectorWork.CanCollect(null), "Only gas giants may receive orbital collectors");
    }
}
