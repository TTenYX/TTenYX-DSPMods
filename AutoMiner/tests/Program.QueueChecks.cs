using System;
using System.Linq;
using AutoMiner;
using Mono.Cecil;

internal static partial class Program
{
    private static void CheckMiningQueue()
    {
        const OrderedTargetQueue<string>.AddResult Added = OrderedTargetQueue<string>.AddResult.Added;
        var queue = new OrderedTargetQueue<string>();
        Expect(OrderedTargetQueue<string>.Capacity == 16 && OrderedTargetQueue<string>.TimeoutSeconds == 10f,
            "Queue supports 16 outstanding targets with a 10 second per-target limit");
        Expect(queue.Add("A", new[] { 1, 2 }) == Added && queue.Current.Item == "A" &&
            queue.Outstanding == 1 && queue.Total == 1 && queue.CurrentOrdinal == 1,
            "First target becomes current immediately");
        Expect(queue.Add("B", new[] { 3 }) == Added && queue.Add("C", new[] { 4 }) == Added &&
            queue.Current.Item == "A" && queue.PendingCount == 2 && queue.Outstanding == 3 && queue.Total == 3,
            "Later Alt+Q targets append in FIFO order without replacing the current search");
        Expect(queue.Add("A-copy", new[] { 2, 9 }) == OrderedTargetQueue<string>.AddResult.Duplicate &&
            queue.Add("B-copy", new[] { 3 }) == OrderedTargetQueue<string>.AddResult.Duplicate &&
            queue.Outstanding == 3,
            "Repeated or overlapping target clusters do not add duplicates");
        Expect(queue.CompleteCurrent(true) == "B" && queue.Success == 1 && queue.Skipped == 0 &&
            queue.Processed == 1 && queue.CurrentOrdinal == 2 && queue.Total == 3 && queue.Outstanding == 2,
            "Completing a target advances to the next one and updates progress");
        Expect(queue.CompleteCurrent(false) == "C" && queue.Processed == 2 && queue.Skipped == 1 &&
            queue.CurrentOrdinal == 3 && queue.Total == 3,
            "Skipped targets count as processed and the following target is current");
        Expect(queue.Current != null && queue.Current.Item == "C",
            "A skipped target does not stop the remaining queue");
        queue.MarkCoverPending();
        Expect(queue.WaitingCover && !queue.HasCurrentJob && !queue.TimedOut,
            "Waiting for automatic grid coverage does not time out the mining target");
        queue.Advance(50f);
        Expect(!queue.TimedOut, "Cover wait does not accumulate the 10 second mining timer");
        Expect(queue.CompleteCurrent(true) == null && queue.Processed == 3 && queue.Success == 2 &&
            queue.Skipped == 1 && queue.Total == 3 && !queue.Active && queue.Outstanding == 0,
            "Completed and skipped counts summarize the whole queue");

        queue = new OrderedTargetQueue<string>();
        queue.Add("first", new[] { 10 });
        queue.Add("second", new[] { 11 });
        queue.Advance(9.99f);
        Expect(!queue.TimedOut, "A target is not timed out before ten seconds of active search");
        queue.Advance(0.01f);
        Expect(queue.TimedOut, "Ten seconds of active search reaches the timeout");
        queue.CompleteCurrent(false);
        Expect(queue.Current?.Item == "second" && queue.Processed == 1 && queue.Skipped == 1 && queue.CurrentOrdinal == 2,
            "After a timeout skip the queue shows progress and continues with the next target");

        queue = new OrderedTargetQueue<string>();
        for (var i = 0; i < 16; ++i)
            Expect(queue.Add("T" + i, new[] { 100 + i }) == Added, "Each target up to the 16 target cap is accepted");
        Expect(queue.Outstanding == 16 && queue.Add("overflow", new[] { 999 }) == OrderedTargetQueue<string>.AddResult.Full,
            "The seventeenth outstanding target is refused");
        var snapshot = queue.Entries.Select(entry => entry.Item).ToArray();
        Expect(snapshot.Length == 16 && snapshot[0] == "T0" && snapshot[15] == "T15",
            "Queue snapshot preserves current plus pending order for cleanup");
        queue.Reset();
        Expect(!queue.Active && queue.Outstanding == 0 && queue.Total == 0 && queue.Success == 0 && queue.Skipped == 0,
            "Resetting clears pending work and summary counters");

        var task = new PanelTask(new PanelMessage("第 2/4 个：正在搜索 铁矿 · 大矿机", "Target 2/4: searching Iron Ore · Advanced miner"),
            active: true, processed: 1, total: 4,
            heading: new PanelMessage("矿机队列 · 已处理 1/4", "Miner queue · processed 1/4"), queue: true);
        Expect(task.Queue && !task.Grid && task.Active && task.HasProgress && Math.Abs(task.Fraction - 0.25f) < 0.0001f,
            "Queue panel task carries its own heading, stop flow and processed/total progress");
        var stopped = new PanelTask(new PanelMessage("未完成目标已取消，已排建筑保留", "Unfinished targets cancelled; queued buildings kept"),
            heading: new PanelMessage("矿机队列 · 已停止", "Miner queue · Stopped"), queue: true);
        Expect(stopped.Queue && !stopped.Active && !stopped.HasProgress && stopped.Heading.Chinese.Contains("已停止"),
            "Stopped queue summary hides the progress bar and keeps the queue heading");

        using var module = ModuleDefinition.ReadModule(typeof(AutoMinerPlugin).Assembly.Location);
        var plugin = module.GetType("AutoMiner.AutoMinerPlugin");
        string[] Calls(string method) => plugin.Methods.Single(m => m.Name == method).Body.Instructions
            .Select(i => i.Operand).OfType<MethodReference>().Select(m => m.Name).ToArray();
        Expect(Calls("LateUpdate").Contains("TickMiningQueue") && Calls("StopPanelTask").Contains("StopMiningQueue"),
            "LateUpdate advances the background queue and the panel stop button clears it");
        Expect(!Calls("LateUpdate").Contains("get_Escape") && !Calls("LateUpdate").Contains("PointsToAnotherDeposit"),
            "Escape no longer interrupts Alt+Q and a different deposit no longer cancels the current target");
        Expect(Calls("LateUpdate").Contains("TryQueueMinerPlacement") &&
            Calls("UpdatePlanetBatch").Contains("QueuePanelTask"),
            "Alt+Q targets use the queue and the panel reads its live task");
    }
}
