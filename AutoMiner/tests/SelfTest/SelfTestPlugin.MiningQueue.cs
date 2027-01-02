using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace AutoMiner.SelfTest
{
    public sealed partial class SelfTestPlugin
    {
        private int queueProbeStep, queueProbeFrames;
        private float queueProbeDeadline;
        private int[] queueProbeSeeds = Array.Empty<int>();
        private HashSet<int>[] queueProbeVeins = Array.Empty<HashSet<int>>();

        private object QueueModel => LiveField(actionPlugin, "minerQueue");
        private int QueueInt(string name) => Convert.ToInt32(LiveProp(QueueModel, name));
        private bool QueueActiveNow => QueueInt("Active") != 0;

        private int CountMinersFor(HashSet<int> veins)
        {
            var count = 0;
            var system = actionFactory.factorySystem;
            for (var i = 1; i < system.minerCursor; ++i)
            {
                ref var miner = ref system.minerPool[i];
                if (miner.id == i && miner.entityId > 0 && Belongs(miner.veins, miner.veinCount)) ++count;
            }
            for (var i = 1; i < actionFactory.prebuildCursor; ++i)
            {
                ref var ghost = ref actionFactory.prebuildPool[i];
                var desc = LDB.items.Select(ghost.protoId)?.prefabDesc;
                if (ghost.id != i || ghost.isDestroyed || desc == null || (!desc.veinMiner && !desc.oilMiner)) continue;
                if (Belongs(ghost.parameters, ghost.paramCount)) ++count;
            }
            return count;
            bool Belongs(int[] ids, int end)
            {
                if (ids == null) return false;
                for (var k = 0; k < end && k < ids.Length; ++k)
                    if (veins.Contains(ids[k])) return true;
                return false;
            }
        }

        private bool BeginQueueProbe()
        {
            var occupied = new HashSet<int>();
            try
            {
                var plugin = actionPlugin.GetType();
                var panel = LiveField(actionPlugin, "panel");
                LiveCall(panel, "CloseAtCross");
                SetPanelRequest(false);
                HotkeyClear();
                if (LiveField(actionPlugin, "job") != null || QueueActiveNow ||
                    LiveField(actionPlugin, "planetBatch") != null || LiveField(actionPlugin, "powerWork") != null)
                    throw new InvalidOperationException("previous fixture left AutoMiner busy before queue probe");
                ActionSetting("reuseLarge", true);
                ActionSetting("allowOutsideRange", true);
                ActionSetting("autoCoverGrid", false);
                ActionSetting("denseSmall", false);
                ActionSetting("smallMinimum", 4);
                actionPlayer.package.AddItem(LargeProto, 4, 0, out _);
                if (actionPlayer.package.GetItemCount(LargeProto) < 2)
                    throw new InvalidOperationException("could not provide large miner stock");
                actionPlayer.package.AddItem(ItemProto.kVeinMinerId, 20, 0, out _);
                if (actionPlayer.package.GetItemCount(ItemProto.kVeinMinerId) < 10)
                    throw new InvalidOperationException("could not provide small miner stock");
                var planet = actionFactory.planet;
                var system = actionFactory.factorySystem;
                for (var i = 1; i < system.minerCursor; ++i)
                {
                    ref var miner = ref system.minerPool[i];
                    if (miner.id == i) AddAll(miner.veins, 0, miner.veinCount);
                }
                for (var i = 1; i < actionFactory.prebuildCursor; ++i)
                {
                    ref var ghost = ref actionFactory.prebuildPool[i];
                    if (ghost.id != i) continue;
                    var desc = LDB.items.Select(ghost.protoId)?.prefabDesc;
                    if (desc?.veinMiner == true) AddAll(ghost.parameters, desc.isVeinCollector ? 2048 : 0, ghost.paramCount);
                }
                var groups = Enumerable.Range(1, actionFactory.veinCursor - 1).Select(i => actionFactory.veinPool[i])
                    .Where(v => v.id > 0 && v.groupIndex > 0 && v.type != EVeinType.None && v.type != EVeinType.Oil &&
                        v.pos.magnitude >= planet.realRadius - 1f)
                    .GroupBy(v => new { v.type, v.groupIndex })
                    .Select(g => g.Where(v => !occupied.Contains(v.id)).ToArray())
                    .Where(g => g.Length >= 4)
                    .OrderByDescending(g => g.Length)
                    .ToList();
                var chosen = new List<(EVeinType Type, int Group, VeinData[] Veins)>();
                foreach (var g in groups)
                {
                    var far = true;
                    foreach (var other in chosen)
                    {
                        if (g[0].type != other.Type || g.Any(a => other.Veins.Any(b =>
                            (a.pos.normalized * 200f - b.pos.normalized * 200f).sqrMagnitude < 35f * 35f)))
                        { far = false; break; }
                    }
                    if (far) chosen.Add((g[0].type, (int)g[0].groupIndex, g));
                    if (chosen.Count == 4) break;
                }
                if (chosen.Count < 4)
                    throw new InvalidOperationException($"queue probe needs four separated deposit groups, found {chosen.Count}");
                // Large targets first (the two densest groups make the first
                // strict search long enough to inspect timeout/panel state).
                queueProbeSeeds = chosen.Select(g => g.Veins.OrderBy(v => (v.pos - actionPlayer.position).sqrMagnitude).First().id).ToArray();
                queueProbeVeins = chosen.Select(g => new HashSet<int>(g.Veins.Select(v => v.id))).ToArray();
                actionVeinId = queueProbeSeeds[0];
                MoveActionPlayerNear(actionFactory.veinPool[actionVeinId].pos);
                actionPlayer.SetHandItems(LargeProto, 0);
                actionPlayer.controller.cmd.SetNoneCommand();
                queueProbeStep = 1;
                queueProbeFrames = 0;
                queueProbeDeadline = Time.realtimeSinceStartup + 8f;
                return true;
            }
            catch (Exception error)
            {
                Record("queue live fixture setup", false, error.GetType().Name + ": " + error.Message);
                return false;
            }

            void AddAll(int[] ids, int start, int end)
            {
                if (ids == null) return;
                for (var i = start; i < end && i < ids.Length; ++i) occupied.Add(ids[i]);
            }
        }

        private bool RunQueueProbe()
        {
            try
            {
                switch (queueProbeStep)
                {
                    case 1:
                    {
                        var build = actionPlayer.controller.actionBuild;
                        if (build.activeTool != build.clickTool || !VFInput.readyToBuild)
                        {
                            if (Time.realtimeSinceStartup < queueProbeDeadline) return false;
                            Record("queue large target captured", false, "large-miner click tool not ready");
                            CleanupHotkeyActions();
                            return true;
                        }
                        HotkeyClear();
                        HotkeyChord(KeyCode.Q, true, KeyCode.LeftAlt);
                        queueProbeStep = 2;
                        queueProbeFrames = 0;
                        return false;
                    }
                    case 2:
                    {
                        HotkeyClear();
                        ++queueProbeFrames;
                        var firstJob = LiveField(actionPlugin, "job");
                        var firstOk = firstJob != null && QueueActiveNow && QueueInt("Outstanding") == 1 &&
                            QueueInt("PendingCount") == 0 && QueueInt("Total") == 1;
                        if (!firstOk)
                        {
                            Record("queue large target captured", false,
                                $"job={(firstJob != null)} active={QueueActiveNow} outstanding={QueueInt("Outstanding")} pending={QueueInt("PendingCount")}");
                            CleanupHotkeyActions();
                            return true;
                        }
                        HotkeyChord(KeyCode.Q, true, KeyCode.LeftAlt);
                        queueProbeStep = 21;
                        return false;
                    }
                    case 21:
                    {
                        HotkeyClear();
                        var duplicateOk = QueueActiveNow && QueueInt("Outstanding") == 1 &&
                            QueueInt("PendingCount") == 0 && LiveField(actionPlugin, "job") != null;
                        Record("queue duplicate target ignored", duplicateOk,
                            $"outstanding={QueueInt("Outstanding")} pending={QueueInt("PendingCount")} job={(LiveField(actionPlugin, "job") != null)}");
                        actionVeinId = queueProbeSeeds[1];
                        HotkeyChord(KeyCode.Q, true, KeyCode.LeftAlt);
                        queueProbeStep = 3;
                        return false;
                    }
                    case 3:
                    {
                        HotkeyClear();
                        var second = QueueActiveNow && QueueInt("Outstanding") == 2 && QueueInt("PendingCount") == 1 &&
                            QueueInt("Total") == 2 && LiveField(actionPlugin, "job") != null;
                        Record("queue accepts second Alt+Q target", second,
                            $"active={QueueActiveNow} outstanding={QueueInt("Outstanding")} pending={QueueInt("PendingCount")} job={(LiveField(actionPlugin, "job") != null)}");
                        if (!second) { CleanupHotkeyActions(); return true; }
                        // Background independence: replace held tool/command and open the panel.
                        actionPlayer.SetHandItems(0, 0);
                        actionPlayer.controller.cmd.SetNoneCommand();
                        OpenPanelViaIntent();
                        queueProbeStep = 4;
                        queueProbeFrames = 0;
                        queueProbeDeadline = Time.realtimeSinceStartup + 6f;
                        return false;
                    }
                    case 4:
                    {
                        if (++queueProbeFrames < 4) return false;
                        var panel = LiveField(actionPlugin, "panel");
                        var open = (bool)LiveProp(panel, "IsOpen");
                        var window = LiveField(panel, "main");
                        var mode = ((Text)LiveField(window, "mode"))?.text ?? "";
                        var status = ((Text)LiveField(window, "status"))?.text ?? "";
                        var stopCaption = ((Text)LiveField(window, "stopCaption"))?.text ?? "";
                        var cancel = (UIButton)LiveField(window, "cancel");
                        var batch = (UIButton)LiveField(window, "batchButton");
                        var dense = (UIButton)LiveField(window, "denseButton");
                        var grid = (UIButton)LiveField(window, "gridButton");
                        var stillActive = QueueActiveNow && QueueInt("Outstanding") == 2 && LiveField(actionPlugin, "job") != null;
                        var panelOk = open && stillActive && mode.Contains("矿机队列") && status.Contains("正在搜索") &&
                            stopCaption == "停止队列" && cancel.gameObject.activeInHierarchy &&
                            cancel.button != null && cancel.button.interactable &&
                            batch.button != null && !batch.button.interactable &&
                            dense.button != null && !dense.button.interactable &&
                            grid.button != null && !grid.button.interactable;
                        Record("queue panel running state", panelOk,
                            $"open={open} active={QueueActiveNow} outstanding={QueueInt("Outstanding")} mode={mode} | status={status} | stop={stopCaption}; batch={batch.button?.interactable} dense={dense.button?.interactable} grid={grid.button?.interactable}");
                        if (!stillActive)
                        {
                            CleanupHotkeyActions();
                            return true;
                        }
                        queueProbeStep = 41;
                        queueProbeFrames = 0;
                        return false;
                    }
                    case 41:
                    {
                        if (++queueProbeFrames == 1) ScreenShot("live-queue-panel.png");
                        if (queueProbeFrames < 3) return false;
                        LiveCall(QueueModel, "Advance", 10f);
                        queueProbeStep = 5;
                        queueProbeFrames = 0;
                        return false;
                    }
                    case 5:
                    {
                        if (++queueProbeFrames < 3) return false;
                        var panel = LiveField(actionPlugin, "panel");
                        var window = LiveField(panel, "main");
                        var mode = ((Text)LiveField(window, "mode"))?.text ?? "";
                        var status = ((Text)LiveField(window, "status"))?.text ?? "";
                        var skippedOk = QueueActiveNow && QueueInt("Processed") == 1 && QueueInt("Skipped") == 1 &&
                            QueueInt("Outstanding") == 1 && QueueInt("Total") == 2 && LiveField(actionPlugin, "job") != null &&
                            CountMinersFor(queueProbeVeins[0]) == 0;
                        Record("queue timeout skips and advances", skippedOk,
                            $"processed={QueueInt("Processed")}/{QueueInt("Total")} skipped={QueueInt("Skipped")} outstanding={QueueInt("Outstanding")} job={(LiveField(actionPlugin, "job") != null)} firstGroupMiners={CountMinersFor(queueProbeVeins[0])}");
                        var progressOk = mode.Contains("已处理 1/2") && mode.Contains("跳过 1") &&
                            status.Contains("第 2/2 个") && status.Contains("正在搜索");
                        Record("queue skip shows current progress", progressOk, $"mode={mode} | status={status}");
                        // The panel's stop button calls StopPanelTask. Use the same
                        // method because synthetic private windows are unfocused.
                        LiveCall(actionPlugin, "StopPanelTask");
                        queueProbeStep = 6;
                        queueProbeFrames = 0;
                        return false;
                    }
                    case 6:
                    {
                        if (++queueProbeFrames < 3) return false;
                        var panel = LiveField(actionPlugin, "panel");
                        var window = LiveField(panel, "main");
                        var mode = ((Text)LiveField(window, "mode"))?.text ?? "";
                        var status = ((Text)LiveField(window, "status"))?.text ?? "";
                        var cancel = (UIButton)LiveField(window, "cancel");
                        var progress = (RectTransform)LiveField(window, "progressTrack");
                        var batch = (UIButton)LiveField(window, "batchButton");
                        var stoppedOk = !QueueActiveNow && LiveField(actionPlugin, "job") == null &&
                            mode.Contains("矿机队列 · 已停止") && status.Contains("未完成目标已取消") &&
                            !cancel.gameObject.activeInHierarchy && !progress.gameObject.activeInHierarchy &&
                            batch.button != null && batch.button.interactable &&
                            CountMinersFor(queueProbeVeins[0]) == 0 && CountMinersFor(queueProbeVeins[1]) == 0;
                        Record("queue panel stop clears queue", stoppedOk,
                            $"active={QueueActiveNow} job={(LiveField(actionPlugin, "job") != null)} mode={mode} | status={status}; stopVisible={cancel.gameObject.activeInHierarchy} progressVisible={progress.gameObject.activeInHierarchy} batchEnabled={batch.button?.interactable}");
                        // Close the panel and run two small-miner targets to completion
                        // with the held tool dropped after they are queued.
                        SetPanelRequest(false);
                        LiveCall(panel, "CloseAtCross");
                        HotkeyClear();
                        ActionSetting("autoCoverGrid", true);
                        actionPlayer.SetHandItems(ItemProto.kVeinMinerId, 0);
                        actionPlayer.controller.cmd.SetNoneCommand();
                        actionVeinId = queueProbeSeeds[2];
                        queueProbeStep = 7;
                        queueProbeFrames = 0;
                        queueProbeDeadline = Time.realtimeSinceStartup + 8f;
                        return false;
                    }
                    case 7:
                    {
                        var build = actionPlayer.controller.actionBuild;
                        if (build.activeTool != build.clickTool || !VFInput.readyToBuild)
                        {
                            if (Time.realtimeSinceStartup < queueProbeDeadline) return false;
                            Record("queue multi-target FIFO success", false, "small-miner click tool not ready");
                            CleanupHotkeyActions();
                            return true;
                        }
                        HotkeyChord(KeyCode.Q, true, KeyCode.LeftAlt);
                        queueProbeStep = 8;
                        return false;
                    }
                    case 8:
                    {
                        HotkeyClear();
                        if (LiveField(actionPlugin, "job") == null || !QueueActiveNow)
                        {
                            Record("queue multi-target FIFO success", false, "first small-miner target did not start");
                            CleanupHotkeyActions();
                            return true;
                        }
                        actionVeinId = queueProbeSeeds[3];
                        HotkeyChord(KeyCode.Q, true, KeyCode.LeftAlt);
                        queueProbeStep = 9;
                        return false;
                    }
                    case 9:
                    {
                        HotkeyClear();
                        var queuedBoth = QueueActiveNow && QueueInt("Outstanding") == 2 && QueueInt("PendingCount") == 1;
                        if (!queuedBoth)
                        {
                            Record("queue multi-target FIFO success", false,
                                $"second small target not queued: outstanding={QueueInt("Outstanding")} pending={QueueInt("PendingCount")}");
                            CleanupHotkeyActions();
                            return true;
                        }
                        actionPlayer.SetHandItems(0, 0);
                        actionPlayer.controller.cmd.SetNoneCommand();
                        queueProbeStep = 10;
                        queueProbeFrames = 0;
                        queueProbeDeadline = Time.realtimeSinceStartup + 30f;
                        return false;
                    }
                    case 10:
                    {
                        if (++queueProbeFrames < 2) return false;
                        if (QueueActiveNow || LiveField(actionPlugin, "job") != null)
                        {
                            if (Time.realtimeSinceStartup < queueProbeDeadline) return false;
                            Record("queue multi-target FIFO success", false,
                                $"timed out waiting for queue: active={QueueActiveNow} outstanding={QueueInt("Outstanding")} processed={QueueInt("Processed")}/{QueueInt("Total")}");
                            CleanupHotkeyActions();
                            return true;
                        }
                        var success = QueueInt("Success") == 2 && QueueInt("Skipped") == 0 && QueueInt("Total") == 2;
                        var placed = CountMinersFor(queueProbeVeins[2]) > 0 && CountMinersFor(queueProbeVeins[3]) > 0;
                        Record("queue multi-target FIFO success", success && placed,
                            $"success={QueueInt("Success")}/{QueueInt("Total")} skipped={QueueInt("Skipped")} firstGroup={CountMinersFor(queueProbeVeins[2])} secondGroup={CountMinersFor(queueProbeVeins[3])}");
                        CleanupHotkeyActions();
                        return true;
                    }
                }
                return false;
            }
            catch (Exception error)
            {
                Record("queue live fixture", false, $"step={queueProbeStep}: {error}");
                CleanupHotkeyActions();
                return true;
            }
        }
    }
}
