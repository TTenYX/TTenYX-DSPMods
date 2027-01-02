using System;
using System.Linq;
using AutoMiner;
using Mono.Cecil;

internal static partial class Program
{
    private static void CheckHudNotices()
    {
        Expect(HudNoticeQueue.IntervalSeconds == 1f, "HUD notices use the confirmed one-second cadence");
        Expect(HudNoticeQueue.CleanLine(" 正在搜索矿机位置。 ") == "正在搜索矿机位置",
            "HUD lines trim closing Chinese full stops");
        Expect(HudNoticeQueue.CleanLine("以建成后为准。") == "以建成后为准" &&
            HudNoticeQueue.CleanLine("Check after construction.") == "Check after construction",
            "HUD lines trim closing punctuation in both languages");
        Expect(HudNoticeQueue.CleanLine("句子中间。保留标点；尾部无句号。") == "句子中间。保留标点；尾部无句号" &&
            HudNoticeQueue.CleanLine("v0.5.0") == "v0.5.0" && HudNoticeQueue.CleanLine("继续...").EndsWith("..."),
            "HUD cleanup keeps internal punctuation, version dots and ellipses");

        var queue = new HudNoticeQueue();
        queue.Enqueue("第一行。\r\n第二行。\r\n\r\n第三行");
        Expect(queue.Count == 3, "Multi-line result becomes three queued single lines");
        Expect(queue.TryDequeue(10f, out var first) && first.Text == "第一行" && first.Sound,
            "First line appears immediately and keeps the notification sound");
        Expect(!queue.TryDequeue(10.99f, out _), "Next HUD line waits for the full one-second interval");
        Expect(queue.TryDequeue(11f, out var second) && second.Text == "第二行" && !second.Sound,
            "Second line follows at one second without an extra sound");
        Expect(queue.TryDequeue(12f, out var third) && third.Text == "第三行" && !third.Sound && queue.Count == 0,
            "Last line follows at the same cadence and the queue drains");
        Expect(!queue.TryDequeue(20f, out _), "Empty queue never invents a notice");

        queue = new HudNoticeQueue();
        queue.Enqueue("已安排 10 台采矿机，累计覆盖 63 点次，不同矿点 22/22。");
        queue.Enqueue("已排 3/3 · 绿模 3 · 白模 0 · 失败 0 · 预计未覆盖 0 台\n预计未接入现有电网 1 簇，以建成后为准。");
        Expect(queue.Count == 3 && queue.TryDequeue(100f, out var placed) && placed.Sound &&
            placed.Text == "已安排 10 台采矿机，累计覆盖 63 点次，不同矿点 22/22",
            "Arrangement summary is queued without a closing period");
        Expect(!queue.TryDequeue(100.5f, out _), "A later frame cannot bypass the one-second queue");
        Expect(queue.TryDequeue(101f, out var gridFirst) && gridFirst.Sound &&
            gridFirst.Text == "已排 3/3 · 绿模 3 · 白模 0 · 失败 0 · 预计未覆盖 0 台",
            "Grid summary first line starts on the next one-second slot");
        Expect(queue.TryDequeue(102f, out var gridSecond) && !gridSecond.Sound &&
            gridSecond.Text == "预计未接入现有电网 1 簇，以建成后为准",
            "Grid summary second line is separated into its own slot");

        queue = new HudNoticeQueue();
        for (var i = 0; i < 12; ++i) queue.Enqueue($"提示 {i}。");
        var kept = default(HudNoticeQueue.Item);
        Expect(queue.Count == HudNoticeQueue.MaxPending && queue.TryDequeue(30f, out kept) &&
            kept.Text == "提示 4", "Pending queue keeps the newest eight lines without a stale backlog");
        for (var i = 1; i < HudNoticeQueue.MaxPending; ++i)
            Expect(queue.TryDequeue(30f + i, out kept) && kept.Text == $"提示 {4 + i}",
                "Each retained HUD line drains at its slot");
        Expect(kept.Text == "提示 11" && queue.Count == 0, "Bounded HUD queue drains cleanly");
        queue.Reset();
        queue.Enqueue("重置后的提示。");
        Expect(queue.TryDequeue(1f, out var fresh) && fresh.Text == "重置后的提示" && queue.Count == 0,
            "Queue reset clears timing and pending text");

        using var module = ModuleDefinition.ReadModule(typeof(AutoMinerPlugin).Assembly.Location);
        var plugin = module.GetType("AutoMiner.AutoMinerPlugin");
        string[] HudCalls(string method) => plugin.Methods.Single(m => m.Name == method).Body.Instructions
            .Select(i => i.Operand).OfType<MethodReference>()
            .Where(m => m.DeclaringType.FullName == "AutoMiner.HudNotice")
            .Select(m => m.Name).ToArray();
        Expect(HudCalls("Notify").SequenceEqual(new[] { "Enqueue" }),
            "All AutoMiner notifications pass through the HUD queue");
        Expect(HudCalls("LateUpdate").Contains("Tick"), "LateUpdate advances queued HUD notices");
        Expect(HudCalls("OnDestroy").Contains("Clear"), "Plugin shutdown clears the queued HUD notices");
    }
}
