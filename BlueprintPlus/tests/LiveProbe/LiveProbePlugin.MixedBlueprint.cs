using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.LiveProbe
{
    public sealed partial class LiveProbePlugin
    {
        private const int HolographicRailingProto = 1504;

        // Read an unmodified blueprint copied in by the runner, never a player save.
        private void RunRecordedMixedBlueprint(string path)
        {
            var mod = ModAssembly();
            var rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            var rec = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
            var undo = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            var bp = BlueprintData.CreateFromFile(path);
            var plants = new Dictionary<int, int>();
            var buildings = new List<int>();
            if (bp != null && bp.isValid)
            {
                for (int i = 0; i < bp.buildings.Length; i++)
                {
                    BlueprintBuilding b = bp.buildings[i];
                    if ((bool)StaticCall(rt, "IsPlaceholder", b)) plants.Add(i, b.parameters[0]);
                    else buildings.Add(b.itemId);
                }
            }
            int rails = plants.Values.Count(p => p == HolographicRailingProto);
            int foundations = bp?.reformData?.reformCount ?? 0;
            bool mixed = buildings.Count > 0 && rails > 0 && foundations > 0;
            Check("recorded blueprint contains facilities, holographic railings and foundations", mixed,
                $"facilities={buildings.Count} decorations={plants.Count} railings={rails} foundations={foundations}");
            if (!mixed) return;

            Player player = GameMain.mainPlayer;
            PlanetFactory factory = GameMain.localPlanet.factory;
            PlayerAction_Build action = player.controller.actionBuild;
            BuildTool_BlueprintPaste paste = action.blueprintPasteTool;
            var beforeBlueprint = paste.blueprint;
            string beforePath = paste.blueprintPath;
            bool quick = paste.quickPaste, useReforms = paste.useReforms, palette = paste.usePalette;
            bool fill = paste.reformFillOnly, save = paste.saveReform, partial = paste.reformPartialPaste;
            bool keep = action.reformTool.keepVeges;
            try
            {
                SetCheatImmediate(false); // require real prebuilds before finishing them explicitly
                foreach (var group in buildings.GroupBy(id => id))
                    player.package.AddItem(group.Key, group.Count(), 0, out _);
                player.package.AddItem(1131, foundations, 0, out _);
                player.SetSandCount(Math.Max(player.sandCount, 20_000_000), ESandSource.Reform);
                GameMain.history.blueprintLimit = Math.Max(GameMain.history.blueprintLimit, bp.buildings.Length);
                GameMain.history.bpReformLimit = Math.Max(GameMain.history.bpReformLimit, foundations);
                // The recorded layout includes stacks. Supply the normal maximum
                // tech capacities in this new sandbox, not a build-condition bypass.
                GameMain.history.storageLevel = Math.Max(GameMain.history.storageLevel, 8);
                GameMain.history.labLevel = Math.Max(GameMain.history.labLevel, 15);
                GameMain.history.beltVerticalConstruction = true;

                StaticCall(ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils"), "InitTool", paste);
                AccessTools.Method(typeof(BuildTool_BlueprintPaste), "_OnOpen").Invoke(paste, null);
                paste.blueprint = bp;
                paste.useReforms = true;
                paste.quickPaste = paste.usePalette = paste.reformFillOnly = paste.saveReform = paste.reformPartialPaste = false;
                paste.hasPastedReform = paste.skipAutoReform = false;
                action.reformTool.keepVeges = false;

                PlatformSystem platform = factory.platformSystem;
                platform.EnsureReformData();
                var plan = SelectReplaySite(paste, action, platform);
                if (plan.Count == 0)
                {
                    Check("recorded blueprint applies its foundations in the native first stage", false, "no usable native foundation preview");
                    return;
                }
                var beforePrebuilds = ReplayObjectIds(factory, prebuild: true);
                var beforeEntities = ReplayObjectIds(factory, prebuild: false);
                object history = StaticCall(undo, "GetCurrentPlayerData");
                int undoBefore = StackCount(history, "undoStack");
                int[] plantsBefore = ReadRecorderInts(rec, "CapturedIds");

                // Stock two-stage confirm: lay foundations first, then queue construction.
                player.controller.cmd.stage = 1;
                paste.MoveToNextStage();
                int reformed = plan.Count(cell => platform.reformData[cell.Key] == cell.Value);
                bool noEarlyPaste = beforePrebuilds.SetEquals(ReplayObjectIds(factory, prebuild: true)) &&
                    beforeEntities.SetEquals(ReplayObjectIds(factory, prebuild: false)) &&
                    StackCount(history, "undoStack") == undoBefore && plantsBefore.SequenceEqual(ReadRecorderInts(rec, "CapturedIds"));
                bool reformOk = paste.hasPastedReform && reformed == plan.Count && noEarlyPaste &&
                    (paste.result & (EBlueprintPasteResult.HasReform | EBlueprintPasteResult.BuildingNeedReform)) == 0;
                Check("recorded blueprint applies its foundations in the native first stage", reformOk,
                    $"changed={reformed}/{plan.Count} noEarlyPaste={noEarlyPaste} result={paste.result}");
                if (!reformOk) return;
                if ((paste.result & EBlueprintPasteResult.HasError) != 0) LogReplayConditions(paste);

                paste.MoveToNextStage();
                if ((paste.result & EBlueprintPasteResult.HasError) != 0) LogReplayConditions(paste);
                var prebuilds = ReplayObjectIds(factory, prebuild: true);
                prebuilds.ExceptWith(beforePrebuilds);
                int[] expectedBuildings = buildings.ToArray();
                bool prebuildOk = SameProtos(prebuilds.Select(id => (int)factory.prebuildPool[id].protoId).ToList(), expectedBuildings) &&
                    beforeEntities.SetEquals(ReplayObjectIds(factory, prebuild: false));
                Check("recorded blueprint places every facility as a prebuild before completion", prebuildOk,
                    $"newPrebuilds={prebuilds.Count}/{buildings.Count} result={paste.result}");

                int[] ids = ReadRecorderInts(rec, "CapturedIds");
                int[] entries = ReadRecorderInts(rec, "CapturedEntryIndices");
                int LinkedPlants()
                {
                    int linked = 0;
                    for (int i = 0; i < ids.Length && i < entries.Length; i++)
                    {
                        if (!LiveVege(factory, ids[i]) || !plants.TryGetValue(entries[i], out int proto)) continue;
                        VegeData v = factory.vegePool[ids[i]];
                        if (v.protoId == proto && !v.original && v.modelId > 0 && v.colliderId > 0) linked++;
                    }
                    return linked;
                }
                int linkedBefore = LinkedPlants();
                bool plantsOk = linkedBefore == plants.Count && ids.Length == plants.Count &&
                    new HashSet<int>(ids).Count == ids.Length && entries.Length == plants.Count &&
                    new HashSet<int>(entries).SetEquals(plants.Keys) && StackCount(history, "undoStack") == undoBefore + 1;
                Check("recorded blueprint plants and tracks all decorations with the prebuilds", plantsOk,
                    $"linked={linkedBefore}/{plants.Count} entryIds={entries.Length} undo={undoBefore}->{StackCount(history, "undoStack")}");
                if (!prebuildOk || !plantsOk) return;

                int exposed = ids.Count(id => factory.vegePool[id].protoId == HolographicRailingProto &&
                    prebuilds.Any(pb => InNativeRemovalBounds(factory, pb, id)));
                Check("pasted railings actually intersect native building-completion removal bounds", exposed > 0,
                    $"intersecting={exposed}/{rails}");

                var positions = ids.ToDictionary(id => id, id => factory.vegePool[id].pos);
                foreach (int id in prebuilds.OrderBy(n => n)) factory.BuildFinally(player, id);
                int shifted = ids.Count(id => LiveVege(factory, id) && (positions[id] - factory.vegePool[id].pos).sqrMagnitude > 0.000001f);
                var entities = ReplayObjectIds(factory, prebuild: false);
                entities.ExceptWith(beforeEntities);
                bool completed = prebuilds.All(id => factory.prebuildPool[id].id != id) &&
                    SameProtos(entities.Select(id => (int)factory.entityPool[id].protoId).ToList(), expectedBuildings);
                int linkedAfter = LinkedPlants();
                Check("all pasted decorations survive completion of every recorded facility", completed && linkedAfter == plants.Count && shifted > 0,
                    $"facilities={entities.Count}/{buildings.Count} linked={linkedAfter}/{plants.Count} shiftedOver1mm={shifted} completed={completed}");

                int redoBefore = StackCount(history, "redoStack");
                StaticCall(undo, "TryUndo");
                int left = CountAliveIds(factory, ids);
                bool undone = left == 0 && beforeEntities.SetEquals(ReplayObjectIds(factory, prebuild: false)) &&
                    beforePrebuilds.SetEquals(ReplayObjectIds(factory, prebuild: true)) && StackCount(history, "undoStack") == undoBefore &&
                    StackCount(history, "redoStack") == redoBefore + 1;
                Check("undo after building completion removes the recorded facilities and decorations", undone,
                    $"remainingPlants={left}/{plants.Count} remainingFacilities={entities.Count(id => factory.entityPool[id].id == id)} redo={redoBefore}->{StackCount(history, "redoStack")}");
            }
            finally
            {
                paste.ResetStatesOnClose();
                paste.ClearErrorMessage(true);
                paste.blueprint = beforeBlueprint;
                paste.blueprintPath = beforePath;
                paste.quickPaste = quick;
                paste.useReforms = useReforms;
                paste.usePalette = palette;
                paste.reformFillOnly = fill;
                paste.saveReform = save;
                paste.reformPartialPaste = partial;
                action.reformTool.keepVeges = keep;
            }
        }

        private Dictionary<int, byte> SelectReplaySite(BuildTool_BlueprintPaste paste, PlayerAction_Build action, PlatformSystem platform)
        {
            var calculate = AccessTools.Method(typeof(BuildTool_BlueprintPaste), "CalculateReformData");
            Vector3 normal = _buildingAnchor.normalized;
            Vector3 east = Vector3.Cross(Vector3.up, normal).normalized;
            Vector3 north = Vector3.Cross(normal, east);
            var wanted = new Dictionary<int, byte>();
            foreach (var (x, y) in new[] { (70, 0), (-70, 0), (0, 70), (0, -70), (110, 0), (-110, 0), (0, 110), (0, -110) })
            {
                paste.ClearErrorMessage(true);
                paste.result = EBlueprintPasteResult.None;
                paste.castGroundPosSnapped = action.planetAux.Snap(_buildingAnchor + east * x + north * y, true);
                paste.cursorValid = true;
                paste.dotsCursor = 1;
                paste.dotsSnapped[0] = BlueprintUtils.RecalculateCursorPos(paste.castGroundPosSnapped,
                    paste.yaw, paste.blueprint, paste.anchorType, paste.segment);
                paste.GenerateBlueprintGratBoxes();
                if (!paste.CheckBuildConditionsPrestage())
                {
                    Log($"recorded blueprint site ({x},{y}) rejected at prestage: {string.Join(",", paste._tmp_error_types)}");
                    continue;
                }
                paste.DeterminePreviewsPrestage(true);
                paste.ActiveColliders(action.model);
                try { paste.CheckBuildConditions(); }
                finally { paste.DeactiveColliders(action.model); }
                calculate.Invoke(paste, null);
                if ((paste.result & EBlueprintPasteResult.HasReform) == 0) continue;
                for (int cell = 0; cell < paste.previewReform.Length; cell++)
                {
                    byte value = paste.previewReform[cell];
                    if (value > 0 && value < 254 && platform.reformData[cell] != value) wanted[cell] = value;
                }
                Log($"recorded blueprint site ({x},{y}) proposed changes={wanted.Count}");
                if (wanted.Count > 0) break;
            }
            return wanted;
        }

        private void LogReplayConditions(BuildTool_BlueprintPaste paste)
        {
            var failures = Enumerable.Range(0, paste.bpCursor).Select(i => paste.bpPool[i])
                .Where(p => p.condition != EBuildCondition.Ok)
                .GroupBy(p => $"{p.item?.ID}:{p.condition}").Select(g => $"{g.Key}={g.Count()}");
            Log("recorded blueprint native conditions: " + string.Join(", ", failures));
        }

        private void RunReusedDecorationSlotCheck()
        {
            Assembly mod = ModAssembly();
            Type runtime = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type undoManager = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type undoBlueprint = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoBlueprint");
            Player player = GameMain.mainPlayer;
            PlanetFactory factory = GameMain.localPlanet.factory;
            Vector3 radial = _buildingAnchor.normalized;
            Vector3 tangent = Vector3.Cross(Vector3.up, radial).normalized;
            Vector3 anchor = (_buildingAnchor + tangent * 12f).normalized * (factory.planet.realRadius + 0.2f);
            object seed = _buildingVegSnaps[0];
            SetSnapshotPlace(seed, anchor.normalized * (anchor.magnitude + 0.5f), false);
            int first = (int)StaticCall(runtime, "RestoreVegetation", factory, seed);
            int replacement = 0;
            try
            {
                if (!LiveVege(factory, first)) throw new InvalidOperationException("slot reuse witness was not planted");
                Vector3 start = factory.vegePool[first].pos;
                object history = StaticCall(undoManager, "GetCurrentPlayerData");
                object undo = Activator.CreateInstance(undoBlueprint,
                    history, Array.Empty<int>(), BlueprintData.CreateNew(), Array.Empty<Vector3>(), 0f, new[] { first }, null);
                int prebuild = AddBeltPrebuild(factory, LDB.items.Select(2003), anchor);
                factory.BuildFinally(player, prebuild);
                if (!LiveVege(factory, first)) throw new InvalidOperationException("slot reuse witness did not survive completion");
                Vector3 adjusted = factory.vegePool[first].pos;
                object[] capture = { factory, first, null };
                bool gotAdjusted = (bool)StaticCall(runtime, "TryCaptureVegetation", capture);
                bool removed = (bool)StaticCall(runtime, "RemoveVegetation", factory, first);
                if (gotAdjusted && removed) replacement = (int)StaticCall(runtime, "RestoreVegetation", factory, capture[2]);
                bool reused = replacement == first && LiveVege(factory, replacement) &&
                    (factory.vegePool[replacement].pos - adjusted).sqrMagnitude < 0.000001f;
                bool undoAccepted = (bool)undoBlueprint.GetMethod("Undo").Invoke(undo,
                    new object[] { factory, player.controller.actionBuild });
                bool survived = LiveVege(factory, replacement);
                Check("height-aware paste undo leaves a replacement in the recycled slot untouched",
                    (adjusted - start).sqrMagnitude > 0.000001f && reused && !undoAccepted && survived,
                    $"first={first} replacement={replacement} shift={(adjusted - start).magnitude:F4}m undoAccepted={undoAccepted} alive={survived}");
            }
            finally
            {
                if (LiveVege(factory, replacement)) StaticCall(runtime, "RemoveVegetation", factory, replacement);
                if (LiveVege(factory, first)) StaticCall(runtime, "RemoveVegetation", factory, first);
            }
        }

        private static HashSet<int> ReplayObjectIds(PlanetFactory factory, bool prebuild)
        {
            var ids = new HashSet<int>();
            int cursor = prebuild ? factory.prebuildCursor : factory.entityCursor;
            for (int id = 1; id < cursor; id++)
                if ((prebuild ? factory.prebuildPool[id].id : factory.entityPool[id].id) == id) ids.Add(id);
            return ids;
        }

        private static bool InNativeRemovalBounds(PlanetFactory factory, int prebuildId, int vegeId)
        {
            PrebuildData p = factory.prebuildPool[prebuildId];
            ColliderData collider = LDB.items.Select(p.protoId).prefabDesc.buildCollider;
            var bounds = new Bounds(collider.pos, (collider.ext + new Vector3(1.5f, 2f, 1.5f)) * 2f);
            return bounds.Contains(Quaternion.Inverse(p.rot) * (factory.vegePool[vegeId].pos - p.pos));
        }
    }
}
