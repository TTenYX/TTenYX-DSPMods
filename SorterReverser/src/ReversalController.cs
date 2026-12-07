using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using SorterReverser.Core;
using SorterReverser.Game;
using SorterReverser.UI;

namespace SorterReverser;

internal sealed class ReversalController : IDisposable
{
    private const string NebulaId = "dsp.nebula-multiplayer";
    private const string NebulaApiId = "dsp.nebula-multiplayer-api";
    private readonly int mainThread = Thread.CurrentThread.ManagedThreadId;
    private readonly ReversalSettings settings;
    private readonly ManualLogSource log;
    private readonly InserterPanel panel;
    private readonly CommitGate edits = new CommitGate();
    internal CommitGate EditGate => edits;
    private Request? pending;
    private int nextSerial;
    private bool disabled;
    private PropertyInfo? nebulaActive;
    private bool MainThread => Thread.CurrentThread.ManagedThreadId == mainThread;
    internal bool HasPending => pending is not null;
    internal bool WaitingForCargo => pending is { Confirmed: true };

    internal ReversalController(ReversalSettings settings, ManualLogSource log)
    {
        this.settings = settings;
        this.log = log;
        panel = new InserterPanel(OnClick);
    }

    internal void Refresh(UIInserterWindow window)
    {
        if (!MainThread) return;
        Request? r = pending;
        if (r != null && ReferenceEquals(window, r.Window) && !StillValid(r)) Cancel(r, "selection changed");
        if (disabled || DSPGame.IsMenuDemo || !GameMain.isRunning) { panel.Hide(window); return; }
        panel.Refresh(window, pending is { Confirmed: true } request && ReferenceEquals(window, request.Window));
    }

    internal void Close(UIInserterWindow window)
    {
        if (!MainThread) return;
        if (pending is { } r && ReferenceEquals(window, r.Window)) Cancel(r, "pane closed");
        panel.Hide(window);
    }

    internal void Switched(UIInserterWindow window, int next)
    {
        if (pending is { } r && ReferenceEquals(r.Window, window) && r.Selection.InserterId != next)
            r.Invalid = true;
    }

    internal void Invalidate(PlanetFactory factory, int entity)
    {
        Request? r = Volatile.Read(ref pending);
        if (r != null && ReferenceEquals(factory, r.Selection.Factory) && (entity == 0 || r.Selection.Owns(entity))) r.Invalid = true;
    }

    internal void InvalidateSorter(FactorySystem factory, int component)
    {
        Request? r = Volatile.Read(ref pending);
        if (r != null && ReferenceEquals(factory, r.Selection.System) && r.Selection.InserterId == component) r.Invalid = true;
    }

    internal void InvalidateWorld(GameData world)
    {
        Request? r = Volatile.Read(ref pending);
        if (r != null && ReferenceEquals(world, r.World)) r.Invalid = true;
    }

    internal void LateUpdate()
    {
        Request? r = pending;
        if (r == null || !MainThread) return;
        if (!StillValid(r)) { Cancel(r, "selection or configuration changed", notify: r.Confirmed); return; }
        if (!r.Confirmed && (r.Dialog == null || UIMessageBox.messageStack?.Contains(r.Dialog) != true))
            Cancel(r, "dialog dismissed");
        else if (r.Confirmed && Stopwatch.GetTimestamp() >= r.Deadline)
            Cancel(r, "deadline reached", notify: true);
    }

    internal void Tick(GameLogic logic)
    {
        Request? r = pending;
        if (r == null || !r.Confirmed || !MainThread || !ReferenceEquals(GameMain.logic, logic)) return;
        if (!StillValid(r)) { Cancel(r, "selection or configuration changed", notify: true); return; }
        if (Stopwatch.GetTimestamp() >= r.Deadline) { Cancel(r, "deadline reached", notify: true); return; }
        if (!CanCommit(r, logic)) return;
        var c = r.Selection;
        if (!c.IsCurrent()) { Cancel(r, "an original endpoint changed", notify: true); return; }
        var s = c.System.inserterPool[c.InserterId];
        if ((!r.Discard && !LiveReversal.IsReady(s)) || !edits.BeginCommit()) return;
        GameData? failedWorld = null;
        try
        {
            if (!LiveReversal.TryPrepare(c, r.Discard, () => CanCommit(r, logic), out var plan, out string reason) || plan is null)
            { Cancel(r, reason, notify: true); return; }
            CommitResult result = plan.Commit();
            if (result.Status == CommitStatus.RollbackFailed)
            {
                disabled = true;
                failedWorld = r.World;
                GameSave.dontSaveToLastExit = true;
                GameMain.Pause();
                Finish(r, "ROLLBACK FAILED: " + result.Failure);
                panel.Hide(r.Window);
                InserterPanel.Toast("反转未能完全恢复。功能已停用，请勿覆盖当前存档。", "Reversal could not be fully restored. The feature is disabled; do not overwrite this save.");
                return;
            }
            if (result.Status != CommitStatus.Reversed)
            { Cancel(r, result.Status + ": " + result.Failure?.Message, notify: true); return; }
            Finish(r, $"reversed; discarded={(!r.Discard ? 0 : s.itemCount)} inc={(!r.Discard ? 0 : s.itemInc)} " +
                $"workers={logic.threadController.threadManager.enabledWorkerThreadCount}");
            InserterPanel.Toast("方向已反转", "Direction reversed");
        }
        catch (Exception ex)
        {
            log.LogError(ex);
            Cancel(r, "preflight exception", notify: true);
        }
        finally { edits.EndCommit(failedWorld); }
    }

    private void OnClick(UIInserterWindow w)
    {
        try
        {
            if (!MainThread || disabled) return;
            if (pending is { } existing)
            {
                if (existing.Confirmed) Cancel(existing, "player canceled", notify: true);
                return;
            }
            if (Multiplayer()) { InserterPanel.Toast("联机游戏不支持反转。", "Reversal is unavailable in multiplayer."); return; }
            if (w == null || !w.active || w.factory is not { } factory || GameMain.data is not { } world ||
                !IsLocal(factory, world) || w.factorySystem is not { } system || !Endpoint.Has(system.inserterPool, w.inserterId))
                return;
            int id = system.inserterPool[w.inserterId].entityId;
            if (!SorterSelection.TryRead(factory, id, ResolveModel, out var c, out string reason) || c is null ||
                c.InserterId != w.inserterId)
            {
                log.LogWarning($"Selection {id} refused: {reason}");
                InserterPanel.Toast("未反转：原取放端未连接、已改变或不支持换向。", "Not reversed: an original endpoint is missing, changed, or unsupported.");
                return;
            }
            var r = new Request(++nextSerial, w, world, c, settings.Revision, settings.DiscardHeldCargoOnReverse);
            Volatile.Write(ref pending, r);
            string a = Describe(c.Pick), b = Describe(c.Insert);
            r.Dialog = panel.ShowConfirmation(InserterPanel.T($"当前：{a} → {b}\n反转后：{b} → {a}",
                $"Current: {a} → {b}\nAfter reversal: {b} → {a}"), r.Discard,
                () => Cancel(r, "dialog canceled"), () => Confirm(r));
        }
        catch (Exception ex)
        {
            log.LogWarning(ex);
            if (pending is { } r) Cancel(r, "confirmation unavailable", notify: true);
        }
    }

    private void Confirm(Request r)
    {
        if (!MainThread || !ReferenceEquals(pending, r) || r.Confirmed) return;
        if (!StillValid(r) || !r.Selection.IsCurrent()) { Cancel(r, "confirmation expired", notify: true); return; }
        r.Deadline = Stopwatch.GetTimestamp() + 10 * Stopwatch.Frequency;
        r.Confirmed = true;
        if (!r.Discard && !LiveReversal.IsReady(r.Selection.System.inserterPool[r.Selection.InserterId]))
            InserterPanel.Toast("等待当前搬运完成。可点击「取消反转」。", "Waiting for the current transfer. Select Cancel reversal to stop.");
    }

    private bool StillValid(Request r) => !disabled && !r.Invalid && r.SettingsRevision == settings.Revision &&
        r.Discard == settings.DiscardHeldCargoOnReverse && !Multiplayer() &&
        r.Window != null && r.Window.active && ReferenceEquals(r.Window.factory, r.Selection.Factory) &&
        r.Window.inserterId == r.Selection.InserterId && IsLocal(r.Selection.Factory, r.World);

    private static bool IsLocal(PlanetFactory f, GameData world) => GameMain.isRunning && !DSPGame.IsMenuDemo &&
        ReferenceEquals(GameMain.data, world) && ReferenceEquals(world.localLoadedPlanetFactory, f) &&
        ReferenceEquals(f.gameData, world);

    private bool CanCommit(Request r, GameLogic logic) => ReferenceEquals(pending, r) && MainThread && StillValid(r) &&
        !GameMain.errored && !GameMain.isPaused && !GameMain.isFullscreenPaused &&
        ReferenceEquals(GameMain.logic, logic) && ReferenceEquals(logic.data, r.World) &&
        logic.threadController?.threadManager is { frameErrorCountAllThreads: 0 } manager &&
        manager.frameCounter == GameMain.gameTick &&
        Stopwatch.GetTimestamp() < r.Deadline;

    private bool Multiplayer()
    {
        var plugins = Chainloader.PluginInfos;
        if (!plugins.ContainsKey(NebulaId)) return false; // Dependency alone is not an active session.
        try
        {
            if (nebulaActive is null && plugins.TryGetValue(NebulaApiId, out var api) && api.Instance != null)
                nebulaActive = api.Instance.GetType().GetProperty("IsMultiplayerActive", BindingFlags.Public | BindingFlags.Static);
            return nebulaActive?.GetValue(null) is not false; // Unknown APIs must not permit writes.
        }
        catch { return true; }
    }

    private static PrefabDesc? ResolveModel(int id) => LDB.models.Select(id)?.prefabDesc;
    private static string Describe(Endpoint e)
    {
        string name = LDB.items.Select(e.ProtoId)?.name ?? InserterPanel.T("设备", "Building");
        return InserterPanel.T($"{name}（#{e.Port.Entity}，槽 {e.Port.Slot}）", $"{name} (#{e.Port.Entity}, slot {e.Port.Slot})");
    }

    private void Finish(Request r, string result)
    {
        Volatile.Write(ref pending, null);
        log.LogInfo($"request={r.Serial} build={Plugin.VerifiedGameBuild} planet={r.Selection.Factory.planetId} sorter={r.Selection.EntityId} " +
            $"pick=[{r.Selection.Pick}] insert=[{r.Selection.Insert}] result={result}");
    }

    private void Cancel(Request r, string reason, bool notify = false)
    {
        if (!ReferenceEquals(pending, r)) return;
        Finish(r, reason);
        panel.CloseConfirmation();
        if (!notify) return;
        if (reason == "deadline reached") InserterPanel.Toast("未反转：等待超时。请检查供电或腾空原输出端后重试。",
            "Not reversed: timed out. Check power or free space at the original output, then retry.");
        else if (reason == "player canceled") InserterPanel.Toast("已取消反转", "Reversal canceled");
        else InserterPanel.Toast("未反转：分拣器或连接状态已变。请重新打开分拣器面板再试。",
            "Not reversed: the sorter or its connection was no longer valid. Reopen the sorter panel and try again.");
    }

    public void Dispose()
    {
        disabled = true;
        Volatile.Write(ref pending, null);
        panel.Dispose();
    }

    private sealed class Request
    {
        internal readonly int Serial;
        internal readonly UIInserterWindow Window;
        internal readonly GameData World;
        internal readonly SorterSelection Selection;
        internal readonly int SettingsRevision;
        internal readonly bool Discard;
        internal volatile bool Invalid;
        internal bool Confirmed;
        internal long Deadline;
        internal UIMessageBox? Dialog;

        internal Request(int serial, UIInserterWindow window, GameData world, SorterSelection selection, int revision, bool discard)
            => (Serial, Window, World, Selection, SettingsRevision, Discard) = (serial, window, world, selection, revision, discard);
    }
}
