using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine.UI;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.LiveProbe
{
    public sealed partial class LiveProbePlugin
    {
        private BuildTool_BlueprintCopy _batchShotTool;
        private const BindingFlags BatchStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private const BindingFlags BatchInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private void RunBatchSettingsChecks()
        {
            Assembly mod = ModAssembly();
            Type config = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type feature = ModType(mod, "BlueprintPlus.Features.BlueprintBatchSettingsFeature");
            Type target = ModType(mod, "BlueprintPlus.BatchSettings.BatchTarget");
            Type draft = ModType(mod, "BlueprintPlus.BatchSettings.BatchDraft");
            Type engine = ModType(mod, "BlueprintPlus.BatchSettings.BatchEngine");
            Type undo = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type keys = ModType(mod, "BlueprintPlus.Core.DspCoreBridge");
            var factory = GameMain.localPlanet.factory;
            var player = GameMain.mainPlayer;
            var action = player.controller.actionBuild;
            var history = StaticCall(undo, "GetCurrentPlayerData");
            var catalog = new Dictionary<string, object>(StringComparer.Ordinal);
            var fields = (IEnumerable)GetStatic<object>(ModType(mod, "BlueprintPlus.BatchSettings.BatchFields"), "All");
            var categories = new HashSet<string>();
            bool hasSandbox = false;
            foreach (object f in fields)
            {
                catalog.Add(BatchMember<string>(f, "Key"), f);
                categories.Add(BatchMember<object>(f, "Category").ToString());
                hasSandbox |= BatchMember<bool>(f, "Sandbox");
            }
            Check("batch settings config defaults and Ctrl+H integration are registered",
                ConfigBoolValue(config, "BlueprintBatchSettings") && ConfigBoolValue(config, "BatchSafeStationReplacement") &&
                GetStatic<bool>(keys, "BatchSettingsKeyRegistered") && GetStatic<bool>(target, "Installed"));
            Check("batch settings registry exposes all six equipment groups and sandbox-specific fields",
                categories.Count == 6 && hasSandbox, "keys=" + catalog.Count + " categories=" + string.Join(",", categories));

            object Capture(int id) => StaticCall(target, "Capture", factory, player, id) ?? throw new InvalidOperationException("cannot capture " + id);
            object Read(object t, string key) => ((Delegate)BatchMember<object>(catalog[key], "Read")).DynamicInvoke(t);
            object MakeDraft(int item, string key, object value) => Activator.CreateInstance(draft, BatchInstance, null, new[] { (object)item, key, value }, null);
            object Prepare(object[] targets, params object[] changes) => StaticCall(engine, "Prepare", TypedArray(target, targets), TypedArray(draft, changes), player);
            object Apply(object plan) => StaticCall(engine, "Apply", plan, factory, player, false);

            SetCheatImmediate(false);
            const int assembler = 2303;
            int built = MakeBatchFixture(factory, assembler, -30, 0, 0, true);
            int outside = MakeBatchFixture(factory, assembler, -37, 0, 0, true);
            int white = MakeBatchFixture(factory, assembler, -44, 0, 1, false);
            int green = MakeBatchFixture(factory, assembler, -51, 0, 0, false);
            object tBuilt = Capture(built), tWhite = Capture(white), tGreen = Capture(green), tOutside = Capture(outside);
            Check("batch settings capture the entity, white prebuild, and green prebuild as different live states",
                BatchMember<object>(tBuilt, "State").ToString() == "Built" && BatchMember<object>(tWhite, "State").ToString() == "White" &&
                BatchMember<object>(tGreen, "State").ToString() == "Green", $"targets={built},{white},{green}");
            string recipeKey = catalog.ContainsKey("assembler.recipe") ? "assembler.recipe" : catalog.Keys.Single(k => k.Contains("assembler") && k.Contains("recipe"));
            int recipe = LDB.recipes.dataArray.First(r => r.Type == LDB.items.Select(assembler).prefabDesc.assemblerRecipeType && r.productive).ID;
            GameMain.history.UnlockRecipe(recipe);
            int original = (int)Read(tBuilt, recipeKey);
            int beforeUndo = StackCount(history, "undoStack");
            object plan = Prepare(new[] {tBuilt, tWhite, tGreen}, MakeDraft(assembler, recipeKey, recipe));
            Check("batch preview leaves all selected and neighbouring machines unchanged", BatchMember<int>(plan, "Ready") == 3 &&
                (int)Read(tBuilt, recipeKey) == original && (int)Read(tWhite, recipeKey) == 0 && (int)Read(tGreen, recipeKey) == 0 &&
                (int)Read(tOutside, recipeKey) == 0 && StackCount(history, "undoStack") == beforeUndo, "ready=" + BatchMember<int>(plan, "Ready"));
            object result = Apply(plan);
            StaticCall(engine, "Record", result);
            Check("batch settings write the selected recipe only without funding either prebuild", BatchMember<int>(result, "Matched") == 3 &&
                (int)Read(tBuilt, recipeKey) == recipe && (int)Read(tWhite, recipeKey) == recipe && (int)Read(tGreen, recipeKey) == recipe &&
                (int)Read(tOutside, recipeKey) == 0 && factory.prebuildPool[-white].itemRequired == 1 && factory.prebuildPool[-green].itemRequired == 0);
            factory.BuildFinally(player, -green, true, false);
            int completed = BatchMember<int>(tGreen, "Id");
            Check("natural completion identity follows the native notification and inherits the settings", completed > 0 &&
                BatchMember<bool>(tGreen, "IsLive") && (int)Read(tGreen, recipeKey) == recipe, $"prebuild={green} entity={completed}");
            StaticCall(undo, "TryUndo");
            Check("one batch undo restores selected entity, white prebuild, and newly completed building", StackCount(history, "undoStack") == beforeUndo &&
                StackCount(history, "redoStack") == 1 && (int)Read(tBuilt, recipeKey) == original && (int)Read(tWhite, recipeKey) == 0 &&
                (int)Read(tGreen, recipeKey) == 0 && (int)Read(tOutside, recipeKey) == 0);
            StaticCall(undo, "TryRedo");
            Check("one batch redo restores the applied values without touching the surrounding factory", StackCount(history, "undoStack") == beforeUndo + 1 &&
                (int)Read(tBuilt, recipeKey) == recipe && (int)Read(tWhite, recipeKey) == recipe && (int)Read(tGreen, recipeKey) == recipe && (int)Read(tOutside, recipeKey) == 0);

            // Remove and recreate the very same proto at the same coordinates, forcing reuse of the physical slot.
            var p = factory.prebuildPool[-white];
            factory.RemovePrebuildWithComponents(-white);
            int reused = -factory.AddPrebuildDataWithComponents(p);
            Check("batch identity refuses a recycled signed-id slot with identical pose and model", reused == white &&
                !BatchMember<bool>(tWhite, "IsLive") && Capture(reused) != tWhite, $"previous={white} new={reused}");

            int labA = MakeBatchFixture(factory, 2901, -29, 18, 0, true);
            int labB = MakeBatchFixture(factory, 2901, -29, 18, 1, false, 4f);
            factory.WriteObjectConn(labA, 15, true, labB, 14);
            factory.WriteObjectConn(labB, 14, false, labA, 15);
            object a = Capture(labA), b = Capture(labB);
            int matrix = LDB.recipes.dataArray.First(r => r.Type == ERecipeType.Research && r.Results != null && r.Results.Contains(6001)).ID;
            GameMain.history.UnlockRecipe(matrix);
            object labPlan = Prepare(new[] {a}, MakeDraft(2901, "lab.function", matrix));
            object labResult = Apply(labPlan);
            Check("a single selected research layer applies to its entire connected entity/prebuild stack",
                BatchMember<int>(labPlan, "LinkedExtra") == 1 && BatchMember<int>(labResult, "Matched") == 2 &&
                (int)Read(a, "lab.function") == matrix && (int)Read(b, "lab.function") == matrix, $"root={labA} linked={labB}");

            const int stationItem = 2104;
            const string stationKey = "station.slot.1.item";
            int stationId = MakeBatchFixture(factory, stationItem, -23, -28, 0, true);
            int stationPoolId = factory.entityPool[stationId].stationId;
            var station = factory.transport.stationPool[stationPoolId];
            object stationTarget = Capture(stationId);
            int balance = player.package.GetItemCount(1101);
            int points = player.package.grids.Where(g => g.itemId == 1101).Sum(g => g.inc);
            factory.transport.SetStationStorage(stationPoolId, 0, 1101, 1000, ELogisticStorage.Supply, ELogisticStorage.Supply, player);
            station.storage[0].count = 7;
            station.storage[0].inc = 14;
            station.storage[0].remoteOrder = 100;
            object proposed = MakeDraft(stationItem, stationKey, 1104);
            object blocked = Prepare(new[] {stationTarget}, proposed);
            Check("safe replacement refuses an in-flight station slot without returning or clearing any stock",
                BatchMember<int>(blocked, "Ready") == 0 && BatchMember<int>(blocked, "Skipped") > 0 &&
                station.storage[0].itemId == 1101 && station.storage[0].inc == 14 && station.storage[0].count == 7 &&
                player.package.GetItemCount(1101) == balance);
            SetConfigBoolValue(config, "BatchSafeStationReplacement", false);
            try
            {
                object forced = Prepare(new[] {stationTarget}, proposed);
                Check("force-off ignores a counter-only order without risking loaded cargo", BatchMember<int>(forced, "Ready") == 1);
            }
            finally { SetConfigBoolValue(config, "BatchSafeStationReplacement", true); }
            station.storage[0].remoteOrder = 0;
            object incompat = Prepare(new[] {stationTarget}, MakeDraft(stationItem, stationKey, 0),
                MakeDraft(stationItem, "station.slot.1.capacity", 1000));
            Check("clearing a slot cannot silently override an explicitly retained same-value capacity", BatchMember<int>(incompat, "Ready") == 0 &&
                station.storage[0].itemId == 1101 && station.storage[0].max == 1000);
            var bagStock = (StorageComponent.GRID[])player.package.grids.Clone();
            try
            {
                for (int i = 0; i < player.package.size; i++)
                {
                    ref var grid = ref player.package.grids[i];
                    grid.itemId = 1102;
                    grid.count = grid.stackSize = LDB.items.Select(1102).StackSize;
                    grid.inc = 0;
                }
                var full = Prepare(new[] {stationTarget}, proposed);
                Check("full backpack refusal leaves exact station cargo and proliferation in place", BatchMember<int>(full, "Ready") == 0 &&
                    station.storage[0].itemId == 1101 && station.storage[0].count == 7 && station.storage[0].inc == 14 && player.package.GetItemCount(1101) == 0);
            }
            finally { Array.Copy(bagStock, player.package.grids, bagStock.Length); player.package.ResetOptimizationFlags(); }
            plan = Prepare(new[] {stationTarget}, proposed);
            result = Apply(plan);
            Check("safe station switch moves each old item and its points once", BatchMember<int>(result, "Matched") == 1 &&
                station.storage[0].itemId == 1104 && station.storage[0].count == 0 && station.storage[0].inc == 0 &&
                player.package.GetItemCount(1101) == balance + 7 && player.package.grids.Where(g => g.itemId == 1101).Sum(g => g.inc) == points + 14,
                $"stock={station.storage[0].count} bag={balance}->{player.package.GetItemCount(1101)}");
            StaticCall(engine, "Record", result);
            int changedCapacity = station.storage[0].max - 10;
            station.storage[0].max = changedCapacity;
            StaticCall(undo, "TryUndo");
            Check("undo cannot overwrite a later change in a related station field", station.storage[0].itemId == 1104 &&
                station.storage[0].max == changedCapacity && StackCount(history, "redoStack") == 0);

            int turretId = MakeBatchFixture(factory, 3001, -23, 38, 0, true);
            object turret = Capture(turretId);
            string groupKey = catalog.Keys.Single(k => k.Contains("turret") && k.EndsWith("group", StringComparison.Ordinal));
            result = Apply(Prepare(new[] {turret}, MakeDraft(3001, groupKey, 3)));
            Check("defense turret configuration changes its group through the same field transaction", BatchMember<int>(result, "Matched") == 1 &&
                Convert.ToInt32(Read(turret, groupKey)) == 3);

            // Start at the real registered shortcut handler, not a fabricated UI snapshot.
            var copy = action.blueprintCopyTool;
            bool oldGui = VFInput.onGUI, oldTyping = VFInput.inputing;
            try
            {
                StaticCall(ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils"), "InitTool", copy);
                action.blueprintMode = EBlueprintMode.Copy;
                if (!copy.active) copy._Open();
                copy.selectedObjIds.Clear();
                copy.selectedObjIds.Add(stationId);
                copy.preSelectObjIds.Add(outside);
                VFInput.onGUI = VFInput.inputing = false;
                StaticCall(feature, "Trigger");
                object window = feature.GetField("_window", BatchStatic)?.GetValue(null);
                var uiTargets = (ICollection)feature.GetField("_targets", BatchStatic)?.GetValue(null);
                bool opened = window != null && BatchMember<bool>(window, "IsOpen") && uiTargets?.Count == 1;
                var root = opened ? BatchMember<RectTransform>(window, "_root") : null;
                var icon = root?.GetComponentsInChildren<Image>(true).FirstOrDefault(im => im.name == "icon" && im.transform.parent.name == "model-2104");
                bool matchesIcon = icon != null && icon.sprite == LDB.items.Select(2104).iconSprite;
                Check("Ctrl+H handler opens a real window with only the committed selection and native item icon", opened && matchesIcon,
                    "committed=" + uiTargets?.Count + " nativeIcon=" + matchesIcon);
                if (opened)
                {
                    UIRoot.instance.uiGame.advisorTip?._Close();
                    CheckProductionWindow(feature, copy, factory, built, labA);
                    _batchShotTool = copy;
                }
            }
            finally
            {
                VFInput.onGUI = oldGui;
                VFInput.inputing = oldTyping;
                if (_batchShotTool == null) CloseBatchProbeWindow(copy);
            }
        }

        private static RectTransform BatchRoot(Type feature)
            => BatchMember<RectTransform>(feature.GetField("_window", BatchStatic).GetValue(null), "_root");

        private static T BatchControl<T>(Transform root, string name) where T : Component
            => root.GetComponentsInChildren<T>().Single(t => t.name == name && t.gameObject.activeInHierarchy);

        private static void PressBatch(Transform root, string name)
        {
            var button = BatchControl<Button>(root, name);
            if (!button.IsInteractable()) throw new InvalidOperationException("Inactive batch control: " + name);
            button.onClick.Invoke();
        }

        private void CheckProductionWindow(Type feature, BuildTool_BlueprintCopy copy, PlanetFactory factory, int assembler, int lab)
        {
            // Real, distinct selected objects. Do not commit any UI drafts to the factory.
            StaticCall(feature, "Close");
            copy.selectedObjIds.Clear();
            copy.preSelectObjIds.Clear();
            copy.selectedObjIds.Add(assembler);
            copy.selectedObjIds.Add(lab);
            int[] others = {2301, 2302, 2304, 2305, 2306, 2307, 2308, 2309, 2310, 2315, 2317, 2318, 2319, 2902};
            for (int i = 0; i < others.Length; ++i)
                copy.selectedObjIds.Add(MakeBatchFixture(factory, others[i], 55 + (i % 7) * 10, 35 + (i / 7) * 10, others[i] == 2305 ? 0 : 1, false));
            StaticCall(feature, "Trigger");
            var root = BatchRoot(feature);
            var texts = root.GetComponentsInChildren<Text>();
            var tags = texts.Where(t => t.name == "tag-caption").OrderBy(t => t.transform.parent.localPosition.x).Select(t => t.text).ToArray();
            bool zh = Localization.CurrentLanguageLCID is 2052 or 1028;
            Check("batch header counts stay bound to built, green and white; no shortcut label",
                tags.SequenceEqual(zh ? new[] {"建筑 2", "绿模 1", "白模 13"} : new[] {"Built 2", "Green 1", "White 13"}) &&
                !texts.Any(t => t.text.Contains("Ctrl+H")) && BatchControl<Button>(root, "category-Production").transform.Find("category-name").GetComponent<Text>().text == (zh ? "生产" : "Production"),
                string.Join(" / ", tags));
            RectTransform[] Tiles() => root.GetComponentsInChildren<Button>().Where(b => b.name.StartsWith("model-"))
                .Select(b => (RectTransform)b.transform).ToArray();
            var tiles = Tiles();
            Check("sixteen one-digit production models fit at once with no slider", tiles.Length == 16 &&
                tiles.All(t => t.rect.width == 39 && t.rect.height == 32 && t.anchoredPosition.y == -144 &&
                    !t.GetComponentInParent<ScrollRect>() && t.Find("icon").GetComponent<Image>().sprite != null),
                string.Join(",", tiles.Select(t => t.name + ":" + t.rect.width)));
            PressBatch(root, "model-2902");
            var labField = BatchControl<RectTransform>(root, "field-lab.proliferation");
            PressBatch(labField, "change");
            PressBatch(labField, "new-value");
            var labs = UIRoot.instance.uiGame.labWindow;
            bool labOptions = BatchControl<Text>(BatchControl<Button>(root,"choice-0").transform, "choice-caption").color == labs.incTextColor1 &&
                BatchControl<Text>(BatchControl<Button>(root,"choice-1").transform, "choice-caption").color == labs.incTextColor2;
            PressBatch(root, "choice-1");
            Check("lab current value, choices and draft use native lab colors", labOptions &&
                BatchControl<Text>(labField, "current-value").color == labs.incTextColor1 && BatchControl<Text>(labField, "new-value-caption").color == labs.incTextColor2);

            StaticCall(feature, "Close");
            var extra = new List<int>();
            int[] repeated = {2303, 2304, 2305, 2308, 2309, 2310};
            for (int i = 0; i < 11 * repeated.Length; i++)
            {
                int item = repeated[i % repeated.Length];
                int id = MakeBatchFixture(factory, item, 55 + (i % 11) * 8, -80 + (i / 11) * 8, 1, false);
                copy.selectedObjIds.Add(id);
                if (item > 2304) extra.Add(id);
            }
            StaticCall(feature, "Trigger");
            root = BatchRoot(feature);
            tiles = Tiles();
            var groups = BatchControl<RectTransform>(root, "parameter-groups");
            var wide = tiles.Where(t => repeated.Any(id => t.name == "model-" + id)).ToArray();
            Check("wide model counts wrap without clipping or covering the parameter controls", tiles.Length == 16 && wide.Length == repeated.Length &&
                wide.All(t => t.rect.width > 39 && t.Find("model-count").GetComponent<Text>().text == "12") &&
                tiles.Select(t => t.anchoredPosition.y).Distinct().Count() == 2 && tiles.All(t => !t.GetComponentInParent<ScrollRect>() &&
                    t.anchoredPosition.x >= 240 && t.anchoredPosition.x + t.rect.width <= 928 && t.anchoredPosition.y - t.rect.height > groups.anchoredPosition.y),
                string.Join(",", tiles.Select(t => t.name + ":" + t.anchoredPosition + "/" + t.rect.width)));
            PressBatch(root, "model-2902");
            bool lastModel = BatchControl<Text>(root, "active-model-name").text == LDB.items.Select(2902).name;

            StaticCall(feature, "Close");
            foreach (int id in extra) copy.selectedObjIds.Remove(id);
            StaticCall(feature, "Trigger");
            root = BatchRoot(feature);
            tiles = Tiles();
            Check("two double-digit counts still fit with the rest of the sixteen models", tiles.Length == 16 &&
                tiles.Count(t => t.rect.width > 39) == 2 && tiles.All(t => t.anchoredPosition.y == -144 && t.anchoredPosition.x + t.rect.width <= 928),
                "lastRight=" + (tiles.Last().anchoredPosition.x + tiles.Last().rect.width));
            PressBatch(root, "model-2303");
            var field = BatchControl<RectTransform>(root, "field-assembler.proliferation");
            var native = UIRoot.instance.uiGame.assemblerWindow;
            var caption = BatchControl<Text>(field, "new-value-caption");
            Color neutral = caption.color;
            PressBatch(field, "change");
            PressBatch(field, "new-value");
            PressBatch(root, "choice-1");
            string states = BatchControl<Text>(root, "active-model-count").text;
            Check("assembler current and new values use native blue and orange; tooltip and model summary agree",
                BatchControl<Text>(field, "current-value").color == native.incTextColor1 && caption.color == native.incTextColor2 &&
                BatchControl<Button>(root, "model-2303").GetComponent<UIButton>().tips.tipText.EndsWith(states) &&
                states == (zh ? "已选 12 · 建筑 1 / 绿模 0 / 白模 11" : "12 selected · 1 built / 0 green / 11 white"), states);
            PressBatch(field, "change");
            bool neutralAgain = caption.color == neutral && caption.text == (zh ? "不修改" : "No change");
            PressBatch(field, "change");
            PressBatch(root, "model-2902");
            PressBatch(root, "model-2303");
            field = BatchControl<RectTransform>(root, "field-assembler.proliferation");
            Check("last row is selectable; unchecked value is neutral and switching back restores draft only", lastModel && neutralAgain &&
                BatchControl<Text>(field, "new-value-caption").color == native.incTextColor2 &&
                !factory.factorySystem.assemblerPool[factory.entityPool[assembler].assemblerId].forceAccMode);
        }

        private void CheckRenderedBatchWindow()
        {
            var root = BatchRoot(ModType(ModAssembly(), "BlueprintPlus.Features.BlueprintBatchSettingsFeature"));
            var labels = root.GetComponentsInChildren<Text>().Where(t => t.name is "batch-window-title" or "footer-hint" or "model-count" or "active-model-count" or "active-model-name").ToArray();
            // DSP's Text.OnDirectPopulateMesh bypasses the stock cachedTextGenerator.
            // Check the actual submitted glyph quads as well as the required space.
            int Vertices(Text t) => t.canvasRenderer.GetMesh()?.vertexCount ?? 0;
            var overflow = labels.Where(t => Vertices(t) < 4 * t.text.Count(ch => !char.IsWhiteSpace(ch)) ||
                t.preferredWidth > t.rectTransform.rect.width + 1 || t.preferredHeight > t.rectTransform.rect.height + 1).ToArray();
            var title = BatchControl<Text>(root, "batch-window-title").rectTransform;
            var hint = BatchControl<Text>(root, "footer-hint").rectTransform;
            Check("rendered title, counts and footer are complete and inside native glass", labels.Length == 20 && overflow.Length == 0 &&
                -title.anchoredPosition.y >= 30 && -hint.anchoredPosition.y + hint.rect.height <= root.rect.height - 20,
                "labels=" + labels.Length + " vertices=" + labels.Sum(Vertices) + " overflow=" + string.Join(",", overflow.Select(t => t.name + ":" + t.text + "/" + Vertices(t) + "/" + t.preferredWidth + "x" + t.preferredHeight)));
        }

        private void OpenBatchProbeChoices()
        {
            var root = BatchRoot(ModType(ModAssembly(), "BlueprintPlus.Features.BlueprintBatchSettingsFeature"));
            PressBatch(BatchControl<RectTransform>(root, "field-assembler.proliferation"), "new-value");
            var native = UIRoot.instance.uiGame.assemblerWindow;
            var options = root.GetComponentsInChildren<Text>().Where(t => t.name == "choice-caption").ToArray();
            Check("assembler popup labels match original switch text colors", options.Length == 2 && options[0].color == native.incTextColor1 &&
                options[1].color == native.incTextColor2 && options[0].color != options[1].color,
                string.Join(",", options.Select(t => t.text + "=" + ColorUtility.ToHtmlStringRGBA(t.color))));
        }

        private void CloseBatchProbeWindow(BuildTool_BlueprintCopy copy)
        {
            StaticCall(ModType(ModAssembly(), "BlueprintPlus.Features.BlueprintBatchSettingsFeature"), "Close");
            if (copy == null) return;
            copy.ClearSelection();
            if (copy.active) copy._Close();
            GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.None;
        }

        // Drive the pre-existing Shift+click regression without taking desktop focus.
        // Only the test's single Inspect tick sees the fixture; the product input is unchanged.
        private void RunHandCopyTickWithFocusFixture(PlayerAction_Inspect inspect)
        {
            if (Application.isFocused) { inspect.GameTick(GameMain.gameTick); return; }
            var patch = new Harmony("TTenYX.DSP.BlueprintPlus.LiveProbe.InspectFocus");
            var method = AccessTools.Method(typeof(PlayerAction_Inspect), nameof(PlayerAction_Inspect.GameTick));
            var replacement = new HarmonyMethod(AccessTools.Method(typeof(LiveProbePlugin), nameof(FixtureInspectFocus)));
            Log("Shift+click fixture supplies the native focus prerequisite only for this isolated tick");
            try { patch.Patch(method, transpiler: replacement); inspect.GameTick(GameMain.gameTick); }
            finally { patch.UnpatchSelf(); }
        }

        private static IEnumerable<CodeInstruction> FixtureInspectFocus(IEnumerable<CodeInstruction> code)
        {
            var list = code.ToList();
            var getter = AccessTools.PropertyGetter(typeof(Application), nameof(Application.isFocused));
            var match = list.Where(i => i.opcode == OpCodes.Call && Equals(i.operand, getter)).ToArray();
            // DSP 29659 checks focus first in its space-object branch and then
            // again in the on-planet branch. Only the latter handles hand copy.
            if (match.Length != 2) throw new InvalidOperationException("unexpected native Inspect focus-gate count: " + match.Length);
            match[1].operand = AccessTools.Method(typeof(LiveProbePlugin), nameof(OwnProbeFocus));
            return list;
        }

        public static bool OwnProbeFocus() => true;

        private static T BatchMember<T>(object obj, string key)
        {
            FieldInfo f = obj.GetType().GetField(key, BatchInstance);
            if (f != null) return (T)f.GetValue(obj);
            return (T)obj.GetType().GetProperty(key, BatchInstance).GetValue(obj);
        }

        private static Array TypedArray(Type type, object[] values)
        {
            Array items = Array.CreateInstance(type, values.Length);
            for (int i = 0; i < values.Length; i++) items.SetValue(values[i], i);
            return items;
        }

        private int MakeBatchFixture(PlanetFactory factory, int itemId, float east, float north, int needed, bool built, float height = 0f)
        {
            Vector3 up = _buildingAnchor.normalized;
            Vector3 right = Vector3.Cross(Vector3.up, up).normalized;
            Vector3 forward = Vector3.Cross(up, right);
            Vector3 pos = (_buildingAnchor + right * east + forward * north).normalized * (factory.planet.realRadius + 0.2f + height);
            ItemProto item = LDB.items.Select(itemId);
            Quaternion rotation = Maths.SphericalRotation(pos, 0f);
            var data = new PrebuildData { protoId = (short)itemId, modelIndex = (short)item.ModelIndex, pos = pos, pos2 = pos,
                rot = rotation, rot2 = rotation, itemRequired = needed };
            int pb = factory.AddPrebuildDataWithComponents(data);
            if (pb <= 0) throw new InvalidOperationException("could not create prebuild " + itemId);
            if (!built) return -pb;
            var before = ReplayObjectIds(factory, prebuild: false);
            factory.BuildFinally(GameMain.mainPlayer, pb, true, false);
            return ReplayObjectIds(factory, prebuild: false).Single(id => !before.Contains(id) && factory.entityPool[id].protoId == itemId);
        }
    }
}
