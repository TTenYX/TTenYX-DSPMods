using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintTweaks.FactoryUndo;
using BlueprintPlus.UI;

namespace BlueprintPlus.BatchSettings;

internal sealed class BatchStep
{
    internal readonly BatchTarget Target;
    internal readonly BatchField Field;
    internal readonly object Value;
    internal readonly int Id;
    internal readonly BatchState State;
    internal object Before;
    internal string Impact, Evidence, Reason;
    internal Dictionary<string, object> RelatedBefore;

    internal BatchStep(BatchTarget target, BatchField field, object value)
    {
        Target = target; Field = field; Value = value; Id = target.Id;
        if (target.IsLive) State = target.State;
    }
}

internal sealed class BatchUnit
{
    internal readonly BatchTarget[] Members;
    internal readonly List<BatchStep> Steps = new();
    internal BatchUnit(BatchTarget[] members) => Members = members;
}

internal sealed class BatchPlan
{
    internal readonly List<BatchUnit> Units = new();
    internal readonly List<BatchStep> Unchanged = new();
    internal int LinkedExtra;
    internal IEnumerable<BatchStep> Steps => Units.SelectMany(u => u.Steps);
    internal int Ready => Steps.Count(s => s.Reason == null);
    internal int Skipped => Steps.Count(s => s.Reason != null);

    internal bool SameAs(BatchPlan other)
    {
        if (other == null || Units.Count != other.Units.Count || LinkedExtra != other.LinkedExtra || Unchanged.Count != other.Unchanged.Count) return false;
        for (int i = 0; i < Units.Count; i++)
        {
            BatchUnit a = Units[i], b = other.Units[i];
            if (!a.Members.SequenceEqual(b.Members) || !SameSteps(a.Steps, b.Steps)) return false;
        }
        return SameSteps(Unchanged, other.Unchanged);
    }

    private static bool SameSteps(List<BatchStep> a, List<BatchStep> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            BatchStep x = a[i], y = b[i];
            if (x.Target != y.Target || x.Id != y.Id || x.State != y.State || x.Field != y.Field ||
                !BatchField.Equal(x.Before, y.Before) || !BatchField.Equal(x.Value, y.Value) || x.Impact != y.Impact ||
                x.Evidence != y.Evidence || x.Reason != y.Reason) return false;
            if ((x.RelatedBefore == null) != (y.RelatedBefore == null)) return false;
            if (x.RelatedBefore != null && (x.RelatedBefore.Count != y.RelatedBefore.Count ||
                x.RelatedBefore.Any(p => !y.RelatedBefore.TryGetValue(p.Key, out object value) || !BatchField.Equal(p.Value, value)))) return false;
        }
        return true;
    }
}

internal sealed class BatchChange
{
    internal readonly BatchTarget Target;
    internal readonly BatchField Field;
    internal readonly BatchTarget[] Members;
    internal readonly object Old, New;
    internal Dictionary<string, object> GuardOld, GuardNew;
    internal BatchChange(BatchStep step, object value, BatchTarget[] members) =>
        (Target, Field, Members, Old, New) = (step.Target, step.Field, members, step.Before, value);

    internal BatchChange(BatchTarget target, BatchField field, BatchTarget[] members, object old, object next) =>
        (Target, Field, Members, Old, New) = (target, field, members, old, next);

    internal BatchChange Inverted() => new(Target, Field, Members, New, Old) { GuardOld = GuardNew, GuardNew = GuardOld };
}

internal sealed class BatchResult
{
    internal readonly List<BatchChange> Changes = new();
    internal readonly Dictionary<string, int> Reasons = new(StringComparer.Ordinal);
    internal int Matched, Skipped, Failed;
    internal void Note(string reason, bool failed)
    {
        if (failed) Failed++; else Skipped++;
        reason ??= Loc.L("未写入", "No write");
        Reasons.TryGetValue(reason, out int n);
        Reasons[reason] = n + 1;
    }

    internal string Summary => Loc.L($"已应用 {Matched} 项 · 跳过 {Skipped} 项 · 写入异常 {Failed} 项",
        $"Applied {Matched} · skipped {Skipped} · write errors {Failed}");
}

internal static class BatchEngine
{
    private static IReadOnlyDictionary<string, BatchField> _byKey;
    private static IReadOnlyDictionary<string, BatchField> FieldsByKey =>
        _byKey ??= BatchFields.All.ToDictionary(f => f.Key, StringComparer.Ordinal);
    private static string Missing => Loc.L("建筑已变化或失效", "Building changed or no longer exists");
    private static string Unsupported => Loc.L("该型号或施工状态不支持此设置", "Setting unavailable for this model or build state");
    private static string Conflict => Loc.L("同一对象收到不同的新值", "Conflicting values for the same building");
    private static string Changed => Loc.L("当前设置已被其它操作改变", "The setting was changed by another action");
    private static string StackChanged => Loc.L("研究站叠层连接已变化", "Research stack connections changed");

    internal static bool Enabled => ModConfig.BlueprintBatchSettings?.Value == true && RuntimeState.WorldEditsAllowed && BatchTarget.Installed;

    internal static BatchPlan Prepare(IReadOnlyList<BatchTarget> selected, IReadOnlyList<BatchDraft> drafts, Player player)
    {
        var plan = new BatchPlan();
        if (selected.Count == 0 || !Enabled) return plan;
        var selectedSet = new HashSet<BatchTarget>(selected);
        var additional = new HashSet<BatchTarget>();
        var fields = FieldsByKey;
        var stackCache = new Dictionary<BatchTarget, BatchTarget[]>();
        var seen = new Dictionary<(BatchTarget, BatchField), BatchStep>();
        var units = new Dictionary<(BatchTarget, string), BatchUnit>();
        var byModel = selected.GroupBy(t => t.ItemId).ToDictionary(g => g.Key, g => g.OrderBy(t => t.Id).ToArray());

        foreach (BatchDraft draft in drafts.OrderBy(d => d.ItemId).ThenBy(d => d.FieldKey, StringComparer.Ordinal))
        {
            if (!fields.TryGetValue(draft.FieldKey, out BatchField f) || !byModel.TryGetValue(draft.ItemId, out BatchTarget[] roots)) continue;
            foreach (BatchTarget root in roots)
            {
                BatchTarget[] members = new[] { root };
                string reason = null;
                if (f.Stack)
                {
                    if (!stackCache.TryGetValue(root, out members))
                    {
                        members = ReadStack(root);
                        if (members != null) foreach (BatchTarget target in members) stackCache[target] = members;
                    }
                    if (members == null) { members = new[] { root }; reason = StackChanged; }
                }
                foreach (BatchTarget t in members)
                {
                    if (!selectedSet.Contains(t)) additional.Add(t);
                    if (seen.TryGetValue((t, f), out BatchStep prior))
                    {
                        if (!BatchField.Equal(prior.Value, draft.Value)) prior.Reason = Conflict;
                        continue;
                    }
                    string key = f.Stack ? "stack" : f.Unit == null ? f.Key : "unit:" + f.Unit;
                    var unitKey = (members[0], key);
                    if (!units.TryGetValue(unitKey, out BatchUnit unit))
                    {
                        units[unitKey] = unit = new BatchUnit(members);
                        plan.Units.Add(unit);
                    }
                    var step = new BatchStep(t, f, draft.Value) { Reason = reason };
                    seen[(t, f)] = step;
                    unit.Steps.Add(step);
                }
            }
        }
        plan.LinkedExtra = additional.Count;
        Preflight(plan, player, history: false);
        return plan;
    }

    private static BatchTarget[] ReadStack(BatchTarget root)
    {
        if (!root.IsLive || !root.Desc.isLab) return null;
        var targets = new Dictionary<int, BatchTarget> { [root.Id] = root };
        var pending = new Queue<BatchTarget>();
        pending.Enqueue(root);
        while (pending.Count != 0)
        {
            BatchTarget current = pending.Dequeue();
            for (int slot = 14; slot <= 15; slot++)
            {
                current.Factory.ReadObjectConn(current.Id, slot, out _, out int otherId, out int otherSlot);
                if (otherId == 0 || targets.ContainsKey(otherId)) continue;
                var other = BatchTarget.Capture(current.Factory, current.Player, otherId);
                if (other == null || !other.Desc.isLab || otherSlot != 29 - slot || targets.Count >= 64) return null;
                current.Factory.ReadObjectConn(otherId, otherSlot, out _, out int back, out int backSlot);
                if (back != current.Id || backSlot != slot) return null;
                targets.Add(otherId, other);
                pending.Enqueue(other);
            }
        }
        return targets.Values.OrderBy(t => t.Id).ToArray();
    }

    private static BatchPlan PrepareHistory(IReadOnlyList<BatchChange> changes, Player player, bool redo)
    {
        var plan = new BatchPlan();
        var units = new Dictionary<(BatchTarget, string), BatchUnit>();
        foreach (BatchChange change in changes)
        {
            BatchTarget target = change.Target;
            BatchField f = change.Field;
            string key = f.Stack ? "stack" : f.Unit == null ? f.Key : "unit:" + f.Unit;
            var unitKey = (change.Members[0], key);
            if (!units.TryGetValue(unitKey, out BatchUnit unit))
            {
                units[unitKey] = unit = new BatchUnit(change.Members);
                plan.Units.Add(unit);
            }
            object expected = redo ? change.Old : change.New;
            var step = new BatchStep(target, f, redo ? change.New : change.Old);
            if (!target.IsLive) step.Reason = Missing;
            else if (f.Stack)
            {
                BatchTarget[] liveStack = ReadStack(target);
                if (liveStack == null || !new HashSet<BatchTarget>(liveStack).SetEquals(change.Members)) step.Reason = StackChanged;
            }
            if (step.Reason == null)
            {
                try
                {
                    var guards = redo ? change.GuardOld : change.GuardNew;
                    if (!BatchField.Equal(f.Read(target), expected) || (guards != null &&
                        guards.Any(pair => !BatchField.Equal(FieldsByKey[pair.Key].Read(target), pair.Value)))) step.Reason = Changed;
                }
                catch (Exception e) { step.Reason = Unsupported; LogError(f, target, "history precheck", e); }
            }
            unit.Steps.Add(step);
        }
        Preflight(plan, player, history: true);
        return plan;
    }

    private static void Preflight(BatchPlan plan, Player player, bool history)
    {
        using var inventory = new BatchInventory(player, false);
        foreach (BatchUnit unit in plan.Units)
            unit.Steps.Sort((a, b) => a.Field.Order != b.Field.Order ? a.Field.Order.CompareTo(b.Field.Order) :
                a.Target.Id != b.Target.Id ? a.Target.Id.CompareTo(b.Target.Id) : string.CompareOrdinal(a.Field.Key, b.Field.Key));
        plan.Units.Sort((a, b) => a.Steps[0].Field.Order != b.Steps[0].Field.Order ? a.Steps[0].Field.Order.CompareTo(b.Steps[0].Field.Order) :
            a.Members[0].Id != b.Members[0].Id ? a.Members[0].Id.CompareTo(b.Members[0].Id) :
            string.CompareOrdinal(a.Steps[0].Field.Key, b.Steps[0].Field.Key));
        var byTarget = Contexts(plan, inventory, history);
        foreach (BatchUnit unit in plan.Units)
        {
            inventory.BeginUnit();
            foreach (BatchStep step in unit.Steps)
            {
                if (step.Reason != null) continue;
                BatchField f = step.Field;
                if (!step.Target.IsLive || !ReferenceEquals(step.Target.Player, player)) { step.Reason = Missing; continue; }
                if (!f.ValidValue(step.Value) || (f.Sandbox && !GameMain.sandboxToolsEnabled)) { step.Reason = Unsupported; continue; }
                try
                {
                    step.Before = f.Read(step.Target);
                    if (!f.ValidValue(step.Before)) { step.Reason = Unsupported; continue; }
                    bool same = BatchField.Equal(step.Before, step.Value);
                    if (same && unit.Steps.Count == 1) continue;
                    var context = byTarget[step.Target];
                    // An unchanged value can still conflict with the proposed terminal state
                    // (e.g. clearing a station slot while explicitly keeping nonzero supply).
                    step.Reason = f.Check?.Invoke(step.Target, step.Value, context);
                    if (step.Reason == null && !same)
                    {
                        step.Impact = f.Impact?.Invoke(step.Target, step.Value, context);
                        step.Evidence = f.Evidence?.Invoke(step.Target, step.Value, context);
                        if (f.Related != null)
                        {
                            step.RelatedBefore = new Dictionary<string, object>(StringComparer.Ordinal);
                            foreach (string key in f.Related)
                            {
                                if (!FieldsByKey.TryGetValue(key, out var related)) throw new InvalidOperationException("missing related field: " + key);
                                object value = related.Read(step.Target);
                                if (related.ValidValue(value)) step.RelatedBefore[key] = value;
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    step.Reason = Loc.L("无法读取或校验此设置", "Could not read or validate this setting");
                    LogError(f, step.Target, "preflight", e);
                }
            }
            string why = unit.Steps.FirstOrDefault(s => s.Reason != null)?.Reason;
            if (why != null)
            {
                inventory.EndUnit(accept: false);
                foreach (BatchStep step in unit.Steps) step.Reason ??= why;
            }
            else
            {
                inventory.EndUnit(accept: true);
                var noChange = unit.Steps.Where(s => BatchField.Equal(s.Before, s.Value)).ToArray();
                plan.Unchanged.AddRange(noChange);
                foreach (BatchStep step in noChange) unit.Steps.Remove(step);
            }
        }
        plan.Units.RemoveAll(u => u.Steps.Count == 0);
    }

    private static Dictionary<BatchTarget, BatchContext> Contexts(BatchPlan plan, BatchInventory inventory, bool history, IDictionary<object, Action> flush = null)
    {
        var result = new Dictionary<BatchTarget, BatchContext>();
        foreach (var g in plan.Steps.Concat(plan.Unchanged).Where(s => s.Reason == null).GroupBy(s => s.Target))
            result[g.Key] = new BatchContext(g.ToDictionary(s => s.Field.Key, s => s.Value, StringComparer.Ordinal), inventory, history, flush);
        return result;
    }

    internal static BatchResult Apply(BatchPlan plan, PlanetFactory factory, Player player, bool history = false)
    {
        var result = new BatchResult();
        if (!Enabled || factory == null || player == null || factory != GameMain.localPlanet?.factory || player != GameMain.mainPlayer)
            return result;
        using var inventory = new BatchInventory(player, true);
        var flush = new Dictionary<object, Action>();
        var contexts = Contexts(plan, inventory, history, flush);
        using (UndoManager.IgnoreAllEvents.On())
        {
            foreach (BatchUnit unit in plan.Units)
            {
                string deny = unit.Steps.FirstOrDefault(s => s.Reason != null)?.Reason;
                if (deny == null)
                {
                    foreach (BatchStep s in unit.Steps)
                    {
                        try
                        {
                            if (!s.Target.IsLive || s.Target.Factory != factory || s.Target.Id != s.Id) { deny = Missing; break; }
                            if (!BatchField.Equal(s.Field.Read(s.Target), s.Before)) { deny = Changed; break; }
                        }
                        catch (Exception e) { deny = Unsupported; LogError(s.Field, s.Target, "apply precheck", e); break; }
                    }
                }
                if (deny != null)
                {
                    foreach (BatchStep s in unit.Steps) result.Note(s.Reason ?? deny, false);
                    continue;
                }
                int firstChange = result.Changes.Count;
                var explicitFields = new HashSet<(BatchTarget, string)>(unit.Steps.Select(s => (s.Target, s.Field.Key)));
                var relatedDone = new HashSet<(BatchTarget, string)>();
                bool stagedStack = unit.Steps.Any(s => s.Field.Stack);
                string previousFailure = stagedStack ? CommitStack(unit, player, flush, history) : null;
                foreach (BatchStep step in unit.Steps)
                {
                    if (previousFailure != null) { result.Note(previousFailure, false); continue; }
                    BatchField f = step.Field;
                    string why = null;
                    if (!stagedStack)
                    {
                        try { why = f.Write(step.Target, step.Value, contexts[step.Target]); }
                        catch (Exception e) { why = Loc.L("原生写入失败", "Native write failed"); LogError(f, step.Target, "write", e); }
                    }
                    try
                    {
                        object after = step.Target.IsLive ? f.Read(step.Target) : null;
                        if (f.ValidValue(after) && !BatchField.Equal(after, step.Before))
                            result.Changes.Add(new BatchChange(step, after, unit.Members) { GuardOld = step.RelatedBefore });
                        if (why == null && !BatchField.Equal(after, step.Value)) why = Loc.L("回读与请求不一致", "Readback does not match the request");
                    }
                    catch (Exception e) { why ??= Loc.L("无法回读改动", "Could not read back the change"); LogError(f, step.Target, "readback", e); }
                    if (why == null) result.Matched++;
                    else
                    {
                        result.Note(why, true);
                        previousFailure = Loc.L("同一组先前的字段未能写入", "An earlier field in the same group failed to write");
                        BlueprintPlusPlugin.Log.LogWarning($"Batch settings {step.Id}/{f.Key}: {why}");
                    }
                }
                foreach (BatchStep step in unit.Steps)
                {
                    if (!step.Target.IsLive || step.RelatedBefore == null) continue;
                    foreach (var pair in step.RelatedBefore)
                    {
                        var key = (step.Target, pair.Key);
                        // An explicit field might have been skipped after an earlier write had a
                        // side effect. Count any observable difference exactly once for history.
                        if (!relatedDone.Add(key) || (explicitFields.Contains(key) && result.Changes.Skip(firstChange).Any(c => c.Target == key.Item1 && c.Field.Key == key.Item2))) continue;
                        BatchField related = FieldsByKey[pair.Key];
                        try
                        {
                            object after = related.Read(step.Target);
                            if (related.ValidValue(after) && !BatchField.Equal(pair.Value, after))
                                result.Changes.Add(new BatchChange(step.Target, related, unit.Members, pair.Value, after));
                        }
                        catch (Exception e) { result.Note(Unsupported, true); LogError(related, step.Target, "related readback", e); }
                    }
                }
                for (int i = firstChange; i < result.Changes.Count; i++)
                {
                    var change = result.Changes[i];
                    if (change.GuardOld == null) continue;
                    change.GuardNew = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (string key in change.GuardOld.Keys)
                    {
                        var related = FieldsByKey[key];
                        try { change.GuardNew[key] = related.Read(change.Target); }
                        catch (Exception e)
                        {
                            // Force this history unit to skip rather than override an unobserved dependency.
                            change.GuardNew[key] = new object();
                            LogError(related, change.Target, "history guard", e);
                        }
                    }
                }
            }
            foreach (Action refresh in flush.Values)
            {
                try { refresh(); }
                catch (Exception e)
                {
                    result.Note(Loc.L("设置写入后刷新失败", "Refresh after write failed"), true);
                    BlueprintPlusPlugin.Log.LogWarning("Batch settings refresh: " + e);
                }
            }
        }
        if (inventory.Changed)
        {
            try { player.package.NotifyStorageChange(); }
            catch (Exception e) { BlueprintPlusPlugin.Log.LogWarning("Batch settings inventory notification: " + e.Message); }
        }
        BlueprintPlusPlugin.Log.LogInfo($"Batch settings: written={result.Matched}, skipped={result.Skipped}, errors={result.Failed}, recorded={result.Changes.Count}, history={history}");
        return result;
    }

    private static string CommitStack(BatchUnit unit, Player player, IDictionary<object, Action> flush, bool history)
    {
        // Prepare all native recipe states and parameter arrays, and reserve all
        // their returns in a single detached bag before any layer is touched.
        using var scratch = new BatchInventory(player, false);
        var motions = new List<Action>();
        try
        {
            foreach (var group in unit.Steps.GroupBy(s => s.Target))
            {
                var changes = group.ToDictionary(s => s.Field.Key, s => s.Value, StringComparer.Ordinal);
                var context = new BatchContext(changes, scratch, history);
                string error = ProductionDefenseFields.StageLab(group.Key, changes, context, out Action action);
                if (error != null) return error;
                if (action == null) return Unsupported;
                motions.Add(action);
            }
            if (!scratch.CommitReserved()) return Loc.L("退料空间已变，整叠未修改", "Refund capacity changed; the stack was left unchanged");
        }
        catch (Exception e)
        {
            LogError(unit.Steps[0].Field, unit.Steps[0].Target, "prepare stack", e);
            return Loc.L("研究站整叠预备失败，未修改", "Preparing the whole research stack failed; it was not changed");
        }
        // Staged actions are assignments only; no setters, allocations, or callbacks.
        foreach (var assign in motions) assign();
        if (scratch.Changed) flush[player.package] = player.package.NotifyStorageChange;
        return null;
    }

    private static void LogError(BatchField field, BatchTarget target, string phase, Exception e) =>
        BlueprintPlusPlugin.Log.LogWarning($"Batch settings {phase} failed, id={target.Id} model={target.ItemId} key={field.Key}: {e}");

    internal static void Record(BatchResult result)
    {
        if (result.Changes.Count == 0 || ModConfig.FactoryUndo?.Value != true || UndoManager.IgnoreAllEvents.Value) return;
        var data = UndoManager.GetCurrentPlayerData();
        var action = new BatchSettingsUndo(data, result.Changes);
        data.AddUndoItem(action);
        action.DetachListeners(); // identity is maintained by the shared live registry, including natural completion
    }

    private sealed class BatchSettingsUndo : UndoAction
    {
        private List<BatchChange> _changes;
        internal BatchSettingsUndo(PlayerUndo owner, List<BatchChange> changes) : base(owner) => _changes = new List<BatchChange>(changes);
        internal void DetachListeners() => StopTrackingChanges();
        public override bool IsEmpty() => _changes.Count == 0;
        public override bool HasAnyPrebuilds() => false;
        public override void NotifyBuild(int preObjId, int postObjId) { }
        public override void NotifyDismantled(int objId) { }
        public override bool Undo(PlanetFactory factory, PlayerAction_Build actionBuild) => Replay(factory, false);
        public override bool Redo(PlanetFactory factory, PlayerAction_Build actionBuild) => Replay(factory, true);

        private bool Replay(PlanetFactory factory, bool redo)
        {
            if (!Enabled || factory != GameMain.localPlanet?.factory || GameMain.mainPlayer == null) return false;
            BatchPlan plan = PrepareHistory(_changes, GameMain.mainPlayer, redo);
            // History never deliberately bypasses an in-flight cargo or an occupied replacement;
            // an operation which already happened cannot imply authorization for a new side effect.
            BatchResult result = Apply(plan, factory, GameMain.mainPlayer, true);
            string details = string.Join(" / ", result.Reasons.OrderByDescending(p => p.Value).Take(3)
                .Select(p => p.Key + " ×" + p.Value.ToString(CultureInfo.InvariantCulture)));
            try { UIRealtimeTip.Popup(result.Summary + (details.Length == 0 ? "" : " · " + details), false); } catch { }
            _changes = redo ? result.Changes : result.Changes.Select(c => c.Inverted()).ToList();
            return _changes.Count != 0;
        }
    }
}
