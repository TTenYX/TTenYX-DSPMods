using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace AutoMiner.SelfTest
{
    public sealed partial class SelfTestPlugin
    {
        private enum ActionPhase { Setup, AwaitTool, CheckDisabled, PlainQ, CheckPlainQ, Place, CheckStart, AwaitCommit,
            PrepareOil, CheckPlainR, RotateWhite, CheckWhite, PrepareBuilt, RotateBuilt, CheckBuilt, QueueProbe, Done }
        private static SelfTestPlugin actionFixture;
        private ActionPhase actionPhase;
        private Harmony actionHarmony;
        private object actionPlugin, observedPlaceJob;
        private PlanetFactory actionFactory;
        private Player actionPlayer;
        private readonly List<Action> restoreActionValues = new();
        private ConfigEntry<KeyboardShortcut> actionPlaceKey;
        private int actionVeinId, actionPointerCalls, actionOilWell, actionOilHover, whiteFixtureId, originalOilEntity;
        private float actionDeadline;
        private Vector3 originalActionPosition;
        private VectorLF3 originalActionUPosition;
        private HashSet<int> actionDeposit;
        private PrebuildData actionOilOriginal, actionOilTurned;
        private bool movedActionPlayer;
        private string actionGate;

        // Synthetic key/focus and cursor samples drive the real LateUpdate,
        // native mining validators, queue and oil rotation in the private world.
        private bool RunHotkeyActions()
        {
            try
            {
                switch (actionPhase)
                {
                    case ActionPhase.Setup:
                        SetupHotkeyActions();
                        break;
                    case ActionPhase.AwaitTool:
                        var build = actionPlayer.controller.actionBuild;
                        if (build.activeTool != build.clickTool || !VFInput.readyToBuild)
                        {
                            if (Time.realtimeSinceStartup < actionDeadline) break;
                            throw new InvalidOperationException($"stock click tool not ready: hand={actionPlayer.inhandItemId}, view={UIGame.viewMode}, cmd={actionPlayer.controller.cmd.type}, ready={VFInput.readyToBuild}");
                        }
                        HotkeyChord(KeyCode.Q, true, KeyCode.LeftAlt);
                        actionPhase = ActionPhase.CheckDisabled;
                        break;
                    case ActionPhase.CheckDisabled:
                        var disabledObserved = HotkeyFrameObserved;
                        HotkeyClear();
                        Record("hotkey placement disabled", disabledObserved && LiveField(actionPlugin, "job") == null && actionPointerCalls == 0 && CountActionMiners() == 0,
                            $"Place=None; held={actionPlayer.inhandItemId}; group={actionFactory.veinPool[actionVeinId].groupIndex}; cursor_calls={actionPointerCalls}");
                        actionPlaceKey.Value = new KeyboardShortcut(KeyCode.Q, KeyCode.LeftAlt);
                        actionPhase = ActionPhase.PlainQ;
                        break;
                    case ActionPhase.PlainQ:
                        HotkeyChord(KeyCode.Q, true);
                        actionPhase = ActionPhase.CheckPlainQ;
                        break;
                    case ActionPhase.CheckPlainQ:
                        var qObserved = HotkeyFrameObserved;
                        HotkeyClear();
                        Record("hotkey plain Q ignored", qObserved && LiveField(actionPlugin, "job") == null && actionPointerCalls == 0 && CountActionMiners() == 0,
                            $"Place=Alt+Q; cursor_calls={actionPointerCalls}");
                        actionPhase = ActionPhase.Place;
                        break;
                    case ActionPhase.Place:
                        actionGate = ActionContext();
                        HotkeyChord(KeyCode.Q, true, KeyCode.LeftAlt);
                        actionPhase = ActionPhase.CheckStart;
                        break;
                    case ActionPhase.CheckStart:
                        var placeObserved = HotkeyFrameObserved;
                        HotkeyClear();
                        observedPlaceJob = LiveField(actionPlugin, "job");
                        var expectedGroup = actionFactory.veinPool[actionVeinId].groupIndex;
                        var actual = observedPlaceJob == null ? -1 : (int)LiveField(observedPlaceJob, "group");
                        Record("hotkey Alt+Q starts mining", placeObserved && actionPointerCalls == 1 && actual == expectedGroup,
                            $"native search; vein={actionVeinId}, group={actual}/{expectedGroup}, cursor_calls={actionPointerCalls}; {actionGate}");
                        actionDeadline = Time.realtimeSinceStartup + 18f;
                        actionPhase = ActionPhase.AwaitCommit;
                        break;
                    case ActionPhase.AwaitCommit:
                        var currentJob = LiveField(actionPlugin, "job");
                        if (currentJob != null && Time.realtimeSinceStartup < actionDeadline) break;
                        var miners = CountActionMiners();
                        var covered = observedPlaceJob == null ? 0 : (int)LiveProp(observedPlaceJob, "CoveredNodes");
                        Record("hotkey Alt+Q queues mining", currentJob == null && miners > 0 && covered > 0,
                            $"real small miner entities/prebuilds in selected group={miners}, covered={covered}, running={currentJob != null}");
                        StopActionJob();
                        actionPlayer.SetHandItems(0, 0);
                        actionPlayer.controller.cmd.SetNoneCommand();
                        actionVeinId = 0;
                        actionPhase = ActionPhase.PrepareOil;
                        break;
                    case ActionPhase.PrepareOil:
                        PrepareHotkeyOil();
                        HotkeyChord(KeyCode.R, true);
                        actionPhase = ActionPhase.CheckPlainR;
                        break;
                    case ActionPhase.CheckPlainR:
                        var rObserved = HotkeyFrameObserved;
                        HotkeyClear();
                        Record("hotkey plain R ignored", rObserved && ActionWhiteMatches(actionOilOriginal.rot),
                            $"real white prebuild={whiteFixtureId}, well={actionOilWell}, hand={actionPlayer.inhandItemId}");
                        actionPhase = ActionPhase.RotateWhite;
                        break;
                    case ActionPhase.RotateWhite:
                        actionGate = ActionContext();
                        HotkeyChord(KeyCode.R, true, KeyCode.LeftAlt);
                        actionPhase = ActionPhase.CheckWhite;
                        break;
                    case ActionPhase.CheckWhite:
                        var whiteObserved = HotkeyFrameObserved;
                        HotkeyClear();
                        Record("hotkey Alt+R rotates extractor prebuild", whiteObserved && ActionWhiteMatches(actionOilTurned.rot),
                            $"white prebuild={whiteFixtureId}, well={actionOilWell}, turn={Quaternion.Angle(actionOilOriginal.rot, actionFactory.prebuildPool[whiteFixtureId].rot):F1}°, same ID/well/funding/position required; {actionGate}");
                        actionPhase = ActionPhase.PrepareBuilt;
                        break;
                    case ActionPhase.PrepareBuilt:
                        PrepareBuiltHotkeyOil();
                        actionPhase = ActionPhase.RotateBuilt;
                        break;
                    case ActionPhase.RotateBuilt:
                        actionGate = ActionContext();
                        HotkeyChord(KeyCode.R, true, KeyCode.LeftAlt);
                        actionPhase = ActionPhase.CheckBuilt;
                        break;
                    case ActionPhase.CheckBuilt:
                        var builtObserved = HotkeyFrameObserved;
                        HotkeyClear();
                        var entity = FindActionOilEntity();
                        var valid = entity > 0 && (actionFactory.entityPool[entity].pos - actionOilOriginal.pos).sqrMagnitude < 1e-6f;
                        var turn = valid ? Quaternion.Angle(actionOilOriginal.rot, actionFactory.entityPool[entity].rot) : -1f;
                        Record("hotkey Alt+R rotates built extractor", builtObserved && valid && Mathf.Abs(turn - 90f) < 0.15f &&
                            Quaternion.Angle(actionOilTurned.rot, actionFactory.entityPool[entity].rot) < 0.15f && actionPlayer.inhandItemId == 0,
                            $"native entity={originalOilEntity}->{entity}, same oil well={actionOilWell}, turn={turn:F1}°, hand={actionPlayer.inhandItemId}; {actionGate}");
                        if (BeginQueueProbe()) actionPhase = ActionPhase.QueueProbe;
                        else { CleanupHotkeyActions(); actionPhase = ActionPhase.Done; }
                        break;
                    case ActionPhase.QueueProbe:
                        if (RunQueueProbe()) actionPhase = ActionPhase.Done;
                        break;
                }
            }
            catch (Exception error)
            {
                Record("hotkey action fixture", false, $"phase={actionPhase}: {error}");
                CleanupHotkeyActions();
                actionPhase = ActionPhase.Done;
            }
            return actionPhase == ActionPhase.Done;
        }

        private string ActionContext()
        {
            var mod = actionPlugin.GetType();
            var build = actionPlayer.controller.actionBuild;
            bool Gate(string method, params object[] args) => (bool)AccessTools.Method(mod, method).Invoke(null, args);
            return $"ground={Gate("LocalGround", null, null)}, pointer={Gate("get_PointerAvailable")}, ready={Gate("Ready", null, null)}, " +
                $"placeTool={Gate("ForPlacement", actionPlayer, null)}, turnContext={Gate("TurnContext", null, null)}, " +
                $"view={UIGame.viewMode}, cmd={actionPlayer.controller.cmd.type}/{actionPlayer.controller.cmd.stage}, " +
                $"blueprint={build.blueprintMode}, confirm={build.clickTool.waitForConfirm}, physicalUI={VFInput.onGUI}/{VFInput.onGUIOperate}, " +
                $"physicalFocus={Application.isFocused}/{VFInput.inScreen}, inputing={VFInput.inputing}, " +
                $"split={UIGridSplit.opened}, block={UIBlockZone.blocked}, modal={UIMessageBox.activeCount}, paused={GameMain.isPaused}";
        }

        private void SetupHotkeyActions()
        {
            actionPlugin = AutoMinerInstance() ?? throw new InvalidOperationException("AutoMiner is not present");
            actionPlayer = GameMain.mainPlayer;
            actionFactory = actionPlayer.factory;
            if (LiveField(actionPlugin, "job") != null || LiveField(actionPlugin, "planetBatch") != null || LiveField(actionPlugin, "powerWork") != null)
                throw new InvalidOperationException("previous fixture left AutoMiner busy");
            originalActionPosition = actionPlayer.position;
            originalActionUPosition = actionPlayer.uPosition;
            // StartHotkeyReplay has disabled private ConfigFile auto-save.
            actionPlaceKey = ActionSetting("place", KeyboardShortcut.Empty);
            ActionSetting("turn", new KeyboardShortcut(KeyCode.R, KeyCode.LeftAlt));
            ActionSetting("smallMinimum", 4);
            ActionSetting("allowOutsideRange", true);
            ActionSetting("replaceExisting", false);
            ActionSetting("denseSmall", false);
            ActionSetting("autoSupply", false);
            ActionSetting("autoCoverGrid", false);

            var occupied = new HashSet<int>();
            var system = actionFactory.factorySystem;
            for (var i = 1; i < system.minerCursor; ++i)
            {
                ref var miner = ref system.minerPool[i];
                if (miner.id == i) AddVeins(miner.veins, 0, miner.veinCount);
            }
            for (var i = 1; i < actionFactory.prebuildCursor; ++i)
            {
                ref var ghost = ref actionFactory.prebuildPool[i];
                if (ghost.id != i) continue;
                var desc = LDB.items.Select(ghost.protoId)?.prefabDesc;
                if (desc?.veinMiner == true) AddVeins(ghost.parameters, desc.isVeinCollector ? 2048 : 0, ghost.paramCount);
            }
            var planet = actionFactory.planet;
            var group = Enumerable.Range(1, actionFactory.veinCursor - 1).Select(i => actionFactory.veinPool[i])
                .Where(v => v.id > 0 && v.groupIndex > 0 && v.type != EVeinType.None && v.type != EVeinType.Oil && v.pos.magnitude >= planet.realRadius - 1f)
                .GroupBy(v => v.groupIndex).Where(g => g.Count() >= 4 && !g.Any(v => occupied.Contains(v.id)))
                .OrderBy(g => g.Min(v => (v.pos - actionPlayer.position).sqrMagnitude)).FirstOrDefault()
                ?? throw new InvalidOperationException("no unoccupied solid deposit with four surface veins");
            var target = group.OrderBy(v => (v.pos - actionPlayer.position).sqrMagnitude).First();
            actionDeposit = new HashSet<int>(group.Select(v => v.id));
            actionVeinId = target.id;
            MoveActionPlayerNear(target.pos);
            if (actionPlayer.package.AddItem(ItemProto.kVeinMinerId, 8, 0, out _) <= 0 && actionPlayer.package.GetItemCount(ItemProto.kVeinMinerId) <= 0)
                throw new InvalidOperationException("could not provide small miner stock");
            // Native PlayerAction_Build activates the actual click tool on a game tick.
            actionPlayer.SetHandItems(ItemProto.kVeinMinerId, 0);

            actionFixture = this;
            actionHarmony = new Harmony(Guid + ".HotkeyActions");
            PatchAction(actionPlugin.GetType(), "TryPlacementPointer", nameof(ActionPlacePointerPrefix));
            PatchAction(ResolveType("AutoMiner.OreWork"), "Start", nameof(ActionStartPrefix), nameof(ActionStartPostfix));
            PatchAction(actionPlugin.GetType(), "HoveredExtractor", nameof(ActionExtractorHoverPrefix));
            actionDeadline = Time.realtimeSinceStartup + 5f;
            actionPhase = ActionPhase.AwaitTool;

            void AddVeins(int[] ids, int start, int end)
            {
                if (ids == null) return;
                for (var i = start; i < end && i < ids.Length; ++i) occupied.Add(ids[i]);
            }
        }

        private ConfigEntry<T> ActionSetting<T>(string member, T value)
        {
            var entry = (ConfigEntry<T>)LiveField(actionPlugin, member);
            var before = entry.Value;
            restoreActionValues.Add(() => entry.Value = before);
            entry.Value = value;
            return entry;
        }

        private void PatchAction(Type type, string target, string prefix, string postfix = null)
        {
            var method = AccessTools.Method(type, target) ?? throw new MissingMethodException(type.FullName, target);
            var patch = new HarmonyMethod(AccessTools.Method(typeof(SelfTestPlugin), prefix));
            var after = postfix == null ? null : new HarmonyMethod(AccessTools.Method(typeof(SelfTestPlugin), postfix));
            actionHarmony.Patch(method, prefix: patch, postfix: after);
        }

        private static bool ActionPlacePointerPrefix(Player player, PlanetData planet, ref Vector3 aim, ref Vector3 pivot, ref bool __result)
        {
            var fixture = actionFixture;
            if (fixture == null || fixture.actionVeinId == 0 || fixture.actionPlayer != player || fixture.actionFactory != planet.factory) return true;
            ++fixture.actionPointerCalls;
            aim = fixture.actionFactory.veinPool[fixture.actionVeinId].pos;
            pivot = planet.aux.Snap(aim, true);
            __result = pivot.sqrMagnitude > 1f;
            return false;
        }

        private static void ActionStartPrefix(Player player, PlanetData planet, out VeinData __state)
        {
            __state = default;
            var fixture = actionFixture;
            var ray = player.controller.cmd.raycast;
            if (fixture == null || fixture.actionVeinId == 0 || ray == null || player != fixture.actionPlayer || planet.factory != fixture.actionFactory) return;
            __state = ray.castVein;
            ray.castVein = fixture.actionFactory.veinPool[fixture.actionVeinId];
        }

        private static void ActionStartPostfix(Player player, PlanetData planet, VeinData __state)
        {
            var fixture = actionFixture;
            var ray = player.controller.cmd.raycast;
            if (fixture == null || fixture.actionVeinId == 0 || ray == null || player != fixture.actionPlayer || planet.factory != fixture.actionFactory) return;
            ray.castVein = __state;
        }

        private static bool ActionExtractorHoverPrefix(Player player, PlanetData planet, ref int __result)
        {
            var fixture = actionFixture;
            if (fixture == null || fixture.actionOilHover == 0 || fixture.actionPlayer != player || fixture.actionFactory != planet.factory) return true;
            __result = fixture.actionOilHover;
            return false;
        }

        private int CountActionMiners()
        {
            var count = 0;
            var system = actionFactory.factorySystem;
            for (var i = 1; i < system.minerCursor; ++i)
            {
                ref var miner = ref system.minerPool[i];
                if (miner.id == i && miner.entityId > 0 && actionFactory.entityPool[miner.entityId].protoId == ItemProto.kVeinMinerId && Belongs(miner.veins, miner.veinCount)) ++count;
            }
            for (var i = 1; i < actionFactory.prebuildCursor; ++i)
            {
                ref var prebuild = ref actionFactory.prebuildPool[i];
                if (prebuild.id == i && prebuild.protoId == ItemProto.kVeinMinerId && Belongs(prebuild.parameters, prebuild.paramCount)) ++count;
            }
            return count;

            bool Belongs(int[] ids, int end)
            {
                if (ids == null) return false;
                for (var k = 0; k < end && k < ids.Length; ++k)
                    if (actionDeposit.Contains(ids[k])) return true;
                return false;
            }
        }

        private void MoveActionPlayerNear(Vector3 target)
        {
            if ((actionPlayer.position - target).magnitude < actionPlayer.mecha.buildArea * .6f) return;
            var up = target.normalized;
            var side = Vector3.Cross(up, Vector3.up);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(up, Vector3.forward);
            var direction = (target + side.normalized * 5f).normalized;
            var ground = actionFactory.planet.data.QueryModifiedHeight(direction);
            var position = direction * (Mathf.Max(ground, actionFactory.planet.realRadius) + 1f);
            actionPlayer.position = position;
            actionPlayer.uPosition = GameMain.data.relativePos + Maths.QRotateLF(GameMain.data.relativeRot, position);
            movedActionPlayer = true;
        }

        private void PrepareHotkeyOil()
        {
            var planet = actionFactory.planet;
            var item = LDB.items.Select(ItemProto.kOilMinerId);
            var surveyType = ResolveType("AutoMiner.NativeSurvey");
            var eval = surveyType.GetMethods(LiveF).Single(m => m.Name == "Evaluate" && m.GetParameters()[0].ParameterType == typeof(Vector3));
            var occupied = AccessTools.Method(ResolveType("AutoMiner.WorldOps"), "OilOccupied");
            var options = Enumerable.Range(1, actionFactory.veinCursor - 1).Select(i => actionFactory.veinPool[i])
                .Where(v => v.id > 0 && v.type == EVeinType.Oil && v.pos.magnitude >= planet.realRadius - 1f)
                .OrderBy(v => (v.pos - actionPlayer.position).sqrMagnitude).Take(12);
            foreach (var well in options)
            {
                if ((bool)occupied.Invoke(null, new object[] { actionFactory, well, 0 })) continue;
                var anchor = planet.aux.Snap(well.pos, true);
                MoveActionPlayerNear(anchor);
                using var survey = (IDisposable)Activator.CreateInstance(surveyType, LiveF, null,
                    new object[] { actionPlayer, planet, item, item.prefabDesc, null, new Bounds(anchor, Vector3.zero), false }, null);
                for (var quarter = 0; quarter < 4; ++quarter)
                {
                    if (!CheckTurnSite(quarter, out actionOilOriginal) || !CheckTurnSite(quarter + 1, out actionOilTurned)) continue;
                    actionOilWell = well.id;
                    var data = OilFixtureData(1);
                    whiteFixtureId = actionFactory.AddPrebuildDataWithComponents(data);
                    if (whiteFixtureId <= 0) throw new InvalidOperationException("real white oil prebuild could not be added");
                    actionOilHover = -whiteFixtureId;
                    return;
                }

                bool CheckTurnSite(int quarter, out PrebuildData data)
                {
                    var rotation = Maths.SphericalRotation(anchor, quarter * 90f);
                    var result = eval.Invoke(survey, new object[] { well.pos, rotation, well.id, new HashSet<int>(), null,
                        EVeinType.Oil, 0, EBuildCondition.Failure, 1, false });
                    data = result == null ? default : (PrebuildData)LiveField(result, "Data");
                    return data.protoId == ItemProto.kOilMinerId && data.paramCount == 1 && data.parameters?[0] == well.id &&
                        (data.pos - anchor).sqrMagnitude < 1e-6f && Quaternion.Angle(data.rot, rotation) < .15f;
                }
            }
            throw new InvalidOperationException("no empty oil well passed stock validation at two successive 90-degree orientations");
        }

        private bool ActionWhiteMatches(Quaternion expected)
        {
            if (whiteFixtureId <= 0 || whiteFixtureId >= actionFactory.prebuildCursor) return false;
            ref var ghost = ref actionFactory.prebuildPool[whiteFixtureId];
            return ghost.id == whiteFixtureId && ghost.protoId == ItemProto.kOilMinerId && ghost.itemRequired == 1 &&
                ghost.paramCount == 1 && ghost.parameters?[0] == actionOilWell && (ghost.pos - actionOilOriginal.pos).sqrMagnitude < 1e-6f &&
                Quaternion.Angle(ghost.rot, expected) < .15f && Quaternion.Angle(ghost.rot2, expected) < .15f;
        }

        private void PrepareBuiltHotkeyOil()
        {
            actionOilHover = 0;
            if (ActionWhiteMatches(actionOilOriginal.rot) || ActionWhiteMatches(actionOilTurned.rot))
                actionFactory.RemovePrebuildWithComponents(whiteFixtureId);
            if (actionFactory.prebuildPool[whiteFixtureId].id == whiteFixtureId)
                throw new InvalidOperationException("white oil fixture still occupies the well");
            var ghost = actionFactory.AddPrebuildDataWithComponents(OilFixtureData(0));
            if (ghost <= 0) throw new InvalidOperationException("funded oil prebuild could not be created");
            actionFactory.BuildFinally(actionPlayer, ghost, true, false);
            originalOilEntity = FindActionOilEntity();
            if (originalOilEntity == 0 || Quaternion.Angle(actionFactory.entityPool[originalOilEntity].rot, actionOilOriginal.rot) >= .15f)
                throw new InvalidOperationException("stock BuildFinally did not produce the isolated oil fixture");
            actionOilHover = originalOilEntity;
        }

        private PrebuildData OilFixtureData(short required)
        {
            // Removing a pooled prebuild clears its parameters array in place.
            var data = actionOilOriginal;
            data.parameters = new[] { actionOilWell };
            data.paramCount = 1;
            data.itemRequired = required;
            return data;
        }

        private int FindActionOilEntity()
        {
            var system = actionFactory.factorySystem;
            for (var i = 1; i < system.minerCursor; ++i)
            {
                ref var miner = ref system.minerPool[i];
                if (miner.id == i && miner.type == EMinerType.Oil && miner.entityId > 0 && miner.veinCount == 1 &&
                    miner.veins?[0] == actionOilWell && actionFactory.entityPool[miner.entityId].protoId == ItemProto.kOilMinerId) return miner.entityId;
            }
            return 0;
        }

        private void StopActionJob()
        {
            var queue = LiveField(actionPlugin, "minerQueue");
            if (LiveField(actionPlugin, "job") != null || (queue != null && (bool)LiveProp(queue, "Active")) ||
                LiveField(actionPlugin, "powerWork") != null)
                LiveCall(actionPlugin, "Stop");
        }

        private void CleanupHotkeyActions()
        {
            HotkeyClear();
            actionFixture = null;
            try
            {
                actionHarmony?.UnpatchSelf();
                StopActionJob();
                if (actionPlayer == null) return;
                actionPlayer.SetHandItems(0, 0);
                if (movedActionPlayer)
                {
                    actionPlayer.position = originalActionPosition;
                    actionPlayer.uPosition = originalActionUPosition;
                }
            }
            finally
            {
                foreach (var restore in restoreActionValues) restore();
                restoreActionValues.Clear();
            }
        }
    }
}
