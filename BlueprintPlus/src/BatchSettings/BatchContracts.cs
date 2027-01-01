using System;
using System.Collections.Generic;
using System.Globalization;
using BlueprintPlus.Config;
using BlueprintPlus.UI;
using UnityEngine;

namespace BlueprintPlus.BatchSettings;

internal enum BatchCategory { Production, Logistics, Defense, Transport, Energy, Monitoring }
internal enum BatchKind { Toggle, Choice, Integer, Number, Text, Item, Recipe, Signal }
internal enum BatchState { Built, White, Green }

internal sealed class BatchChoice
{
    internal readonly object Value;
    internal readonly string Label;
    internal readonly Sprite Icon;
    internal BatchChoice(object value, string label, Sprite icon = null) => (Value, Label, Icon) = (value, label, icon);
}

internal sealed class BatchField
{
    internal readonly string Key, Zh, En;
    internal readonly BatchCategory Category;
    internal readonly BatchKind Kind;
    internal readonly Func<BatchTarget, object> Read;
    internal readonly Func<BatchTarget, object, BatchContext, string> Check, Write;
    internal Func<BatchTarget, IReadOnlyList<BatchChoice>> Choices;
    internal Func<BatchTarget, object, BatchContext, string> Impact;
    internal Func<BatchTarget, object, BatchContext, string> Evidence;
    internal Func<object, string> Format;
    internal string GroupZh, GroupEn, Unit;
    internal string[] Related { get; set; }
    internal int Order;
    internal bool Stack, Sandbox;

    internal BatchField(string key, BatchCategory category, string zh, string en, BatchKind kind,
        Func<BatchTarget, object> read, Func<BatchTarget, object, BatchContext, string> check,
        Func<BatchTarget, object, BatchContext, string> write)
    {
        Key = key; Category = category; Zh = zh; En = en; Kind = kind;
        Read = read; Check = check; Write = write;
    }

    internal string Label => Loc.L(Zh, En);

    internal bool ValidValue(object value) => Kind switch
    {
        BatchKind.Toggle => value is bool,
        BatchKind.Integer or BatchKind.Item or BatchKind.Recipe or BatchKind.Signal => value is int,
        BatchKind.Number => value is double d && !double.IsNaN(d) && !double.IsInfinity(d),
        BatchKind.Text => value is string,
        _ => value != null,
    };

    internal static bool Equal(object a, object b)
    {
        if (a is double x && b is double y) return Math.Abs(x - y) < 0.000001;
        return Equals(a, b);
    }
}

internal sealed class BatchDraft
{
    internal readonly int ItemId;
    internal readonly string FieldKey;
    internal readonly object Value;
    internal BatchDraft(int itemId, string fieldKey, object value) => (ItemId, FieldKey, Value) = (itemId, fieldKey, value);
}

internal static class BatchFields
{
    private static IReadOnlyList<BatchField> _all;
    internal static IReadOnlyList<BatchField> All => _all ??= Build();

    private static IReadOnlyList<BatchField> Build()
    {
        var fields = new List<BatchField>();
        ProductionDefenseFields.Register(fields);
        LogisticsFields.Register(fields);
        UtilityFields.Register(fields);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (BatchField f in fields)
            if (string.IsNullOrEmpty(f.Key) || !keys.Add(f.Key) || f.Read == null || f.Write == null)
                throw new InvalidOperationException("invalid/duplicate batch field: " + f.Key);
        return fields.AsReadOnly();
    }
}

internal sealed class BatchContext
{
    private readonly IReadOnlyDictionary<string, object> _changes;
    private readonly IDictionary<object, Action> _flush;
    internal readonly bool History;
    internal readonly BatchInventory Inventory;
    internal bool SafeStationReplacement => History || ModConfig.BatchSafeStationReplacement?.Value != false;

    internal BatchContext(IReadOnlyDictionary<string, object> changes, BatchInventory inventory, bool history, IDictionary<object, Action> flush = null)
    {
        _changes = changes;
        Inventory = inventory;
        History = history;
        _flush = flush;
    }

    internal object Next(string key) => _changes.TryGetValue(key, out object value) ? value : null;
    internal void OnCommit(object key, Action flush)
    {
        if (_flush == null) throw new InvalidOperationException("a preflight must not schedule world edits");
        _flush[key] = flush;
    }
}

/// <summary>Use detached native storage as the capacity model. Never use drop-to-ground or the player's hand.</summary>
internal sealed class BatchInventory : IDisposable
{
    private readonly Player _player;
    private StorageComponent _model, _source;
    private StorageComponent.GRID[] _initial;
    private StorageComponent.GRID[] _before, _unit;
    private bool _unitOpen;
    private readonly bool _writing;
    internal bool Changed { get; private set; }

    internal BatchInventory(Player player, bool writing)
    {
        _player = player;
        _writing = writing;
    }

    internal void BeginUnit() { _unitOpen = true; _unit = null; }
    internal void EndUnit(bool accept)
    {
        if (!accept && _unit != null && _model != null)
            Array.Copy(_unit, _model.grids, _model.size);
        _unit = null;
        _unitOpen = false;
    }

    internal bool Reserve(int item, int count, int inc) => !_writing && Add(item, count, inc, false);
    internal bool Return(int item, int count, int inc) => _writing && Add(item, count, inc, true);

    // For a single recipe change with multiple returned components. The caller
    // reserves each component in a fresh scratch instance and clears its source
    // before notifying listeners. No inventory changes on a failed check.
    internal bool CommitReserved()
    {
        if (_writing) return false;
        if (_model == null) return true;
        var bag = _player?.package;
        if (bag != _source || bag.size != _initial.Length || bag.type != _model.type || bag.bans != _model.bans) return false;
        for (int i = 0; i < bag.size; i++) if (!SameGrid(bag.grids[i], _initial[i])) return false;
        CommitTo(bag);
        return true;
    }

    private static bool SameGrid(StorageComponent.GRID a, StorageComponent.GRID b) =>
        a.itemId == b.itemId && a.count == b.count && a.inc == b.inc && a.filter == b.filter && a.stackSize == b.stackSize;

    private void CommitTo(StorageComponent bag)
    {
        Array.Copy(_model.grids, bag.grids, bag.size);
        bag.ResetOptimizationFlags();
        Changed = true;
    }

    private bool Add(int item, int count, int inc, bool apply)
    {
        if (count == 0) return inc == 0;
        StorageComponent bag = _player?.package;
        if (bag == null || count < 0 || inc < 0 || item <= 0 || item == 1099 || LDB.items.Select(item) == null) return false;
        if (_model == null || _source != bag || _model.size != bag.size)
        {
            Dispose();
            _model = new StorageComponent(bag.size);
            _model.type = bag.type;
            _model.bans = bag.bans;
            Array.Copy(bag.grids, _model.grids, bag.size);
            _before = new StorageComponent.GRID[bag.size];
            _initial = (StorageComponent.GRID[])bag.grids.Clone();
            _source = bag;
        }
        if (apply) Array.Copy(bag.grids, _model.grids, bag.size);
        else if (_unitOpen && _unit == null) _unit = (StorageComponent.GRID[])_model.grids.Clone();
        Array.Copy(_model.grids, _before, _model.size);
        if (_model.AddItemStacked(item, count, inc, out int remainder) != count || remainder != 0 || !Verify(item, count, inc))
        {
            Array.Copy(_before, _model.grids, _model.size);
            return false;
        }
        if (apply)
        {
            // Copy the verified inventory state once. No game input or worker can interleave a main-thread batch commit.
            CommitTo(bag);
            // Do NOT notify listeners here: the adapter must first settle the source that owned these items.
        }
        return true;
    }

    private bool Verify(int item, int count, int inc)
    {
        long delta = 0, points = 0;
        for (int i = 0; i < _model.size; i++)
        {
            var a = _before[i];
            var b = _model.grids[i];
            if (a.itemId == b.itemId && a.count == b.count && a.inc == b.inc) continue;
            if ((a.itemId != 0 && a.itemId != item) || b.itemId != item || b.count < a.count || b.inc < a.inc) return false;
            delta += b.count - a.count;
            points += b.inc - a.inc;
        }
        return delta == count && points == inc;
    }

    public void Dispose()
    {
        _model = null;
        _source = null;
        _before = null;
        _initial = null;
    }
}
