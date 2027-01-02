using System;
using System.Collections.Generic;
using AutoMiner.Planning;
using UnityEngine;

namespace AutoMiner;

public sealed partial class AutoMinerPlugin
{
    private bool QueueActive => minerQueue.Active;

    private static bool QueueWorldStillCurrent(GameData world, PlanetData planet, PlanetFactory factory, Player player) =>
        GameMain.isRunning && GameMain.data == world && GameMain.localPlanet == planet &&
        planet != null && planet.loaded && planet.factoryLoaded && planet.factory == factory && factory != null &&
        GameMain.mainPlayer == player && player != null && player.factory == factory && player.isAlive;

    private bool QueueWorldSame() =>
        queueWorld != null && queuePlanet != null && queueSession == NebulaPlacement.Session &&
        QueueWorldStillCurrent(queueWorld, queuePlanet, queueFactory, queuePlayer);

    private bool QueueCanRun()
    {
        var ui = UIRoot.instance?.uiGame;
        return GameMain.isRunning && !DSPGame.IsMenuDemo && Application.isFocused &&
            UIMessageBox.activeCount == 0 && !UIGridSplit.opened && !BatchOverlayOpen(ui);
    }

    private Func<bool> QueueCurrentPredicate(Player player, PlanetData planet)
    {
        var world = GameMain.data;
        var factory = planet.factory;
        var session = NebulaPlacement.Session;
        return () => session == NebulaPlacement.Session && QueueWorldStillCurrent(world, planet, factory, player);
    }

    private string QueueLabel(QueuedMiner miner)
    {
        var chinese = PanelText.UsesChinese(Localization.CurrentLanguageLCID);
        return miner == null ? (chinese ? "矿机" : "Miner") : miner.Label(chinese);
    }

    private bool TryQueueMinerPlacement(Player player, PlanetData planet, BuildTool_Click click)
    {
        var item = LDB.items.Select(player.inhandItemId);
        var desc = click != null && click.handItem?.ID == item?.ID ? click.handPrefabDesc ?? item?.prefabDesc : item?.prefabDesc;
        if (item == null || !item.IsEntity || !item.CanBuild || desc == null ||
            (item.ID == WorldOps.Oil ? !desc.oilMiner : !desc.veinMiner || desc.isVeinCollector != (item.ID == WorldOps.Large))) return false;
        if (!NativeReach.Available)
        {
            Notify("建造校验器未初始化，未铺设设备。请查看 BepInEx 日志。", "The build validator did not initialize. No equipment was queued. See the BepInEx log.");
            return true;
        }
        if (!NebulaPlacement.MayStart()) return true;
        if (item.ID == WorldOps.Oil && NebulaPlacement.Active && !NebulaCompat.Allowed(NebulaCompat.Oil))
        {
            NebulaCompat.ToggleAction(NebulaCompat.Oil, "油井放置与旋转", "Oil extractor placement and rotation",
                () => TryQueueMinerPlacement(player, planet, click));
            return true;
        }
        if (!TryReadPlacementRequest(player, planet, click, item, out var cursor, out var aim, out var yaw)) return false;
        var rules = new PlacementRules(smallMinimum.Value, AllowOutsideRangeEnabled, ReplacementEnabled,
            denseSmallMiners: denseSmall.Value, restoreBuried: RestoreBuriedEnabled, reuseLarge: ReuseLargeEnabled);
        FoundationWork.ResetWarn();
        if (item.ID == WorldOps.Oil)
        {
            // Oil placement is synchronous and remains immediate, as before.
            OilWork.Place(player, planet, click, item, desc, rules, aim, yaw, cursor);
            if (OilWork.LastPlacedWell != 0)
                RequestAutoCover(player, planet, new HashSet<int> { OilWork.LastPlacedWell });
            return true;
        }
        if (!QueueActive)
        {
            minerQueue.Reset();
            queueWorld = GameMain.data;
            queuePlanet = planet;
            queueFactory = planet.factory;
            queuePlayer = player;
            queueSession = NebulaPlacement.Session;
        }
        else if (!QueueWorldSame())
        {
            ClearMiningQueueOnWorldChange();
            return true;
        }
        OreWork created = null;
        try
        {
            created = OreWork.Start(player, planet, click, item, desc, rules, cursor, aim, QueueCurrentPredicate(player, planet));
        }
        catch (Exception ex)
        {
            Logger.LogError("miner queue target capture failed: " + ex);
            Notify("目标未能加入矿机队列，请查看 BepInEx 日志。", "Could not add the target to the miner queue. See the BepInEx log.");
            return true;
        }
        if (created == null) return true;
        var queued = new QueuedMiner(created, created.QueueLabel(true), created.QueueLabel(false));
        var result = minerQueue.Add(queued, created.TargetVeinIds);
        if (result == OrderedTargetQueue<QueuedMiner>.AddResult.Duplicate)
        {
            try { created.Dispose(); } catch { }
            Notify("该矿簇已在矿机队列中", "That deposit is already in the miner queue");
            return true;
        }
        if (result == OrderedTargetQueue<QueuedMiner>.AddResult.Full)
        {
            try { created.Dispose(); } catch { }
            Notify("矿机队列已满 · 最多 16 个目标", "Miner queue full · up to 16 targets");
            return true;
        }
        var first = result == OrderedTargetQueue<QueuedMiner>.AddResult.Added && ReferenceEquals(minerQueue.Current?.Item, queued);
        Note($"miner queue add: planet={planet.id}, item={item.ID}, targets={created.TargetVeinIds.Count}, outstanding={minerQueue.Outstanding}, total={minerQueue.Total}, pending={minerQueue.PendingCount}, first={first}");
        if (!first)
            Notify($"已加入矿机队列 · 共 {minerQueue.Outstanding} 个目标", $"Added to miner queue · {minerQueue.Outstanding} targets");
        if (first) StartCurrentMinerJob();
        return true;
    }

    private void StartCurrentMinerJob()
    {
        var entry = minerQueue.Current;
        if (entry == null) return;
        job = entry.Item.Job;
        if (job == null)
        {
            minerQueue.CompleteCurrent(false);
            ContinueQueueAfterCurrent();
            return;
        }
        var ordinal = minerQueue.CurrentOrdinal;
        var total = minerQueue.Total;
        Note($"miner queue start: planet={queuePlanet?.id ?? 0}, item={job.QueueItemId}, targets={job.TargetVeinIds.Count}, ordinal={ordinal}/{total}, pending={minerQueue.PendingCount}, success={minerQueue.Success}, skipped={minerQueue.Skipped}");
        if (total > 1)
            Notify($"矿机队列 {ordinal}/{total} · 正在搜索 {QueueLabel(entry.Item)}",
                $"Miner queue {ordinal}/{total} · searching {QueueLabel(entry.Item)}");
        else
            Notify("正在搜索矿机位置 · 同矿簇重复按键不会重算 · 最长约 10 秒",
                "Searching for miner sites · Repeating the same deposit does not restart · up to about 10 seconds");
    }

    private void TickMiningQueue()
    {
        if (!minerQueue.Active) return;
        if (!QueueWorldSame())
        {
            ClearMiningQueueOnWorldChange();
            return;
        }
        if (!QueueCanRun()) return;
        if (minerQueue.WaitingCover)
        {
            if (powerWork != null) return;
            var covered = minerQueue.Current;
            minerQueue.CompleteCurrent(true);
            Note($"miner queue target done: planet={queuePlanet.id}, item={covered?.Item?.LabelEn}, processed={minerQueue.Processed}/{minerQueue.Total}, success={minerQueue.Success}, skipped={minerQueue.Skipped}");
            ContinueQueueAfterCurrent();
            return;
        }
        if (!minerQueue.HasCurrentJob)
        {
            // A pending queue without a captured job cannot progress; skip it safely.
            minerQueue.CompleteCurrent(false);
            ContinueQueueAfterCurrent();
            return;
        }
        var entry = minerQueue.Current;
        job = entry.Item.Job;
        // Once submitted, the target is a server transaction. Its 10 second
        // search budget no longer advances; only NebulaPlacement's 15 second
        // replay timeout applies, and failures halt the whole queue.
        if (job.Submission != null)
        {
            if (!job.Submission.Outcome.HasValue) return;
            FinishMinerJob(job, entry, job.Submission.Outcome.Value);
            return;
        }
        minerQueue.Advance(Time.unscaledDeltaTime);
        var completed = false;
        Exception failure = null;
        try { completed = job.Tick(); }
        catch (Exception ex) { failure = ex; Logger.LogError(ex); }
        if (completed)
        {
            if (job.Submission != null)
            {
                if (!job.Submission.Outcome.HasValue) return;
                FinishMinerJob(job, entry, job.Submission.Outcome.Value);
                return;
            }
            FinishMinerJob(job, entry, job.BatchOutcome);
            return;
        }
        if (failure != null || minerQueue.TimedOut)
        {
            var labelZh = entry.Item.LabelZh;
            var labelEn = entry.Item.LabelEn;
            var timedOut = minerQueue.TimedOut;
            StopQueuedCurrentJob();
            minerQueue.CompleteCurrent(false);
            if (timedOut)
            {
                Note($"miner queue timeout: planet={queuePlanet.id}, item={labelEn}, elapsed={OrderedTargetQueue<QueuedMiner>.TimeoutSeconds:0}s, processed={minerQueue.Processed}/{minerQueue.Total}, skipped={minerQueue.Skipped}, error={(failure == null ? "none" : failure.GetType().Name)}");
                Notify($"{labelZh}：10 秒内未找到方案，已跳过 · 队列进度 {minerQueue.Processed}/{minerQueue.Total}",
                    $"{labelEn}: no result within 10 seconds, skipped · queue progress {minerQueue.Processed}/{minerQueue.Total}");
            }
            else
            {
                Notify($"跳过当前目标 · 队列进度 {minerQueue.Processed}/{minerQueue.Total}",
                    $"Skipped current target · queue progress {minerQueue.Processed}/{minerQueue.Total}");
            }
            ContinueQueueAfterCurrent();
        }
    }

    private void FinishMinerJob(OreWork finished, OrderedTargetQueue<QueuedMiner>.Entry entry, BatchResult outcome)
    {
        job = null;
        entry.Item.Job = null;
        var submitted = finished.Submission != null;
        try { finished.Dispose(); } catch { }
        if (outcome == BatchResult.Placed)
        {
            entry.CoverPending = true;
            AfterMiningJob(finished, queuePlayer, queuePlanet);
            if (powerWork == null)
            {
                minerQueue.CompleteCurrent(true);
                Note($"miner queue target done: planet={queuePlanet.id}, item={finished.QueueLabel(false)}, processed={minerQueue.Processed}/{minerQueue.Total}, success={minerQueue.Success}, skipped={minerQueue.Skipped}");
                ContinueQueueAfterCurrent();
            }
            else
            {
                Note($"miner queue target placed; waiting for auto grid: planet={queuePlanet.id}, item={finished.QueueLabel(false)}, processed={minerQueue.Processed}/{minerQueue.Total}");
            }
            return;
        }
        // Only a request that actually reached Nebula can trigger the server
        // fail-closed rule. Pre-submission failures (search timeout, changed
        // world, existing coverage) keep the ordinary skip-and-continue rule.
        if (NebulaPlacement.HaltsOnOutcome(submitted, outcome))
        {
            HaltMiningQueue(finished);
            return;
        }
        minerQueue.CompleteCurrent(false);
        Note($"miner queue target skipped: planet={queuePlanet.id}, item={finished.QueueLabel(false)}, outcome={outcome}, processed={minerQueue.Processed}/{minerQueue.Total}, skipped={minerQueue.Skipped}, submitted={submitted}");
        if (submitted && outcome == BatchResult.Existing)
            Notify("已有矿机覆盖这些矿点，跳过当前目标。", "These nodes are already covered; skipping this target.");
        else
            NotifySkipProgress();
        ContinueQueueAfterCurrent();
    }

    private void HaltMiningQueue(OreWork finished)
    {
        var q = minerQueue;
        var processed = q.Processed;
        var total = q.Total;
        var success = q.Success;
        var skipped = q.Skipped;
        var planet = queuePlanet;
        foreach (var entry in q.Entries)
        {
            var entryJob = entry.Item?.Job;
            if (entry.Item != null) entry.Item.Job = null;
            if (entryJob != null && !ReferenceEquals(entryJob, finished))
                try { entryJob.Dispose(); } catch { }
        }
        job = null;
        if (powerWork != null)
        {
            var work = powerWork;
            powerWork = null;
            try { work.Dispose(); } catch { }
        }
        q.Reset();
        if (planet != null)
        {
            summaryPlanet = planet;
            batchSummary = new PanelTask(new PanelMessage(
                    "联机回播未确认，队列已停止；已排建筑保留",
                    "Server confirmation failed; queue stopped; existing orders kept"),
                grid: false, heading: new PanelMessage("矿机队列 · 已停止", "Miner queue · Stopped"), queue: true);
        }
        Note($"miner queue halted by server confirmation: planet={planet?.id ?? 0}, processed={processed}/{total}, success={success}, skipped={skipped}");
        Notify("联机回播未确认，矿机队列已停止。已排建筑保留，请检查现场并重新连接。",
            "Server confirmation failed; miner queue stopped. Existing orders kept; check the site and reconnect.");
    }

    private void StopQueuedCurrentJob()
    {
        var current = minerQueue.Current;
        var currentJob = job;
        job = null;
        if (current?.Item != null) current.Item.Job = null;
        try { currentJob?.Dispose(); } catch { }
    }

    private void NotifySkipProgress()
    {
        if (minerQueue.Total <= 1) return;
        if (!minerQueue.Active) return;
        Notify($"矿机队列 · 已处理 {minerQueue.Processed}/{minerQueue.Total} · 跳过 {minerQueue.Skipped}，继续下一个",
            $"Miner queue · processed {minerQueue.Processed}/{minerQueue.Total} · skipped {minerQueue.Skipped}, continuing");
    }

    private void ContinueQueueAfterCurrent()
    {
        if (!minerQueue.Active)
        {
            FinishMiningQueue();
            return;
        }
        if (minerQueue.WaitingCover) return;
        StartCurrentMinerJob();
    }

    private void FinishMiningQueue()
    {
        job = null;
        if (minerQueue.Total <= 0)
        {
            minerQueue.Reset();
            return;
        }
        var zh = $"已处理 {minerQueue.Processed}/{minerQueue.Total}（成功 {minerQueue.Success} · 跳过 {minerQueue.Skipped}）";
        var en = $"Processed {minerQueue.Processed}/{minerQueue.Total} ({minerQueue.Success} succeeded, {minerQueue.Skipped} skipped)";
        batchSummary = new PanelTask(new PanelMessage(zh, en), grid: false,
            heading: new PanelMessage("矿机队列 · 本次结果", "Miner queue · Result"), queue: true);
        summaryPlanet = queuePlanet;
        if (minerQueue.Total > 1 || minerQueue.Skipped > 0)
            Notify($"矿机队列完成 · {zh}", $"Miner queue finished · {en}");
        Note($"miner queue finished: planet={queuePlanet?.id ?? 0}, processed={minerQueue.Processed}/{minerQueue.Total}, success={minerQueue.Success}, skipped={minerQueue.Skipped}, remaining=0");
    }

    private void StopMiningQueue(string reason)
    {
        if (!minerQueue.Active) return;
        var q = minerQueue;
        var cancelled = q.Outstanding;
        var processed = q.Processed;
        var total = q.Total;
        var success = q.Success;
        var skipped = q.Skipped;
        var planet = queuePlanet;
        foreach (var entry in q.Entries)
        {
            var entryJob = entry.Item?.Job;
            if (entry.Item != null) entry.Item.Job = null;
            try { entryJob?.Dispose(); } catch { }
        }
        job = null;
        if (powerWork != null)
        {
            var work = powerWork;
            powerWork = null;
            try { work.Dispose(); } catch { }
        }
        q.Reset();
        if (planet != null)
        {
            summaryPlanet = planet;
            batchSummary = new PanelTask(new PanelMessage("未完成目标已取消，已排建筑保留", "Unfinished targets cancelled; queued buildings kept"),
                grid: false, heading: new PanelMessage("矿机队列 · 已停止", "Miner queue · Stopped"), queue: true);
        }
        Note($"miner queue stopped: reason={reason}, cancelled={cancelled}, processed={processed}/{total}, success={success}, skipped={skipped}");
        if (!panel.IsOpen)
            Notify("矿机队列已停止 · 未完成目标已取消，已排建筑保留", "Miner queue stopped · Unfinished targets cancelled; queued buildings kept");
    }

    private void ClearMiningQueueOnWorldChange()
    {
        if (!minerQueue.Active) return;
        var cancelled = minerQueue.Outstanding;
        foreach (var entry in minerQueue.Entries)
        {
            var entryJob = entry.Item?.Job;
            if (entry.Item != null) entry.Item.Job = null;
            try { entryJob?.Dispose(); } catch { }
        }
        job = null;
        if (powerWork != null)
        {
            var work = powerWork;
            powerWork = null;
            try { work.Dispose(); } catch { }
        }
        minerQueue.Reset();
        Note($"miner queue cleared: reason=planet or save changed, cancelled={cancelled}");
        Notify("矿机队列已取消：星球或存档已切换", "Miner queue cancelled: planet or save changed");
    }

    // Used by Stop()/OnDestroy for immediate silent cleanup.
    private bool DisposeMinerQueueJobs(OreWork previous)
    {
        var previousHandled = false;
        if (minerQueue.Active)
        {
            foreach (var entry in minerQueue.Entries)
            {
                var entryJob = entry.Item?.Job;
                if (entry.Item != null) entry.Item.Job = null;
                if (entryJob != null && ReferenceEquals(entryJob, previous)) previousHandled = true;
                try { entryJob?.Dispose(); } catch { }
            }
            minerQueue.Reset();
        }
        return previousHandled || job == null && previous == null;
    }

    private PanelTask QueuePanelTask()
    {
        var q = minerQueue;
        var zh = PanelText.UsesChinese(Localization.CurrentLanguageLCID);
        var headingZh = $"矿机队列 · 已处理 {q.Processed}/{q.Total}" + (q.Skipped > 0 ? $" · 跳过 {q.Skipped}" : "");
        var headingEn = $"Miner queue · processed {q.Processed}/{q.Total}" + (q.Skipped > 0 ? $", skipped {q.Skipped}" : "");
        var entry = q.Current;
        string statusZh, statusEn;
        if (job?.Submission != null && !job.Submission.Outcome.HasValue)
        {
            statusZh = $"第 {q.CurrentOrdinal}/{q.Total} 个：等待服务器确认本簇…";
            statusEn = $"Target {q.CurrentOrdinal}/{q.Total}: waiting for server confirmation…";
        }
        else if (q.WaitingCover)
        {
            if (powerWork != null && powerWork.WaitingServer)
            {
                statusZh = $"第 {q.CurrentOrdinal}/{q.Total} 个：已排矿机，等待服务器确认补电节点…";
                statusEn = $"Target {q.CurrentOrdinal}/{q.Total}: miners queued, waiting for power-node confirmation…";
            }
            else
            {
                statusZh = $"第 {q.CurrentOrdinal}/{q.Total} 个：已排矿机，正在自动补电";
                statusEn = $"Target {q.CurrentOrdinal}/{q.Total}: miners queued, automatic grid work running";
            }
        }
        else
        {
            var labelZh = entry == null ? "矿机" : entry.Item.LabelZh;
            var labelEn = entry == null ? "miner" : entry.Item.LabelEn;
            var restZh = q.PendingCount > 0 ? $"（剩余 {q.PendingCount} 个）" : "";
            var restEn = q.PendingCount > 0 ? $" ({q.PendingCount} remaining)" : "";
            statusZh = $"第 {q.CurrentOrdinal}/{q.Total} 个：正在搜索 {labelZh}{restZh}";
            statusEn = $"Target {q.CurrentOrdinal}/{q.Total}: searching {labelEn}{restEn}";
        }
        return new PanelTask(new PanelMessage(statusZh, statusEn), active: true, processed: q.Processed,
            total: q.Total, heading: new PanelMessage(headingZh, headingEn), queue: true);
    }
}
