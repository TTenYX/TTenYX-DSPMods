using System;

namespace SorterReverser.Core;

internal interface IConnectionTable
{
    int Length { get; }
    int Read(int index);
    void Write(int index, int value);
}

internal sealed class ArrayConnections : IConnectionTable
{
    private readonly int[] cells;

    internal ArrayConnections(int[] cells) => this.cells = cells;
    public int Length => cells.Length;
    public int Read(int index) => cells[index];
    public void Write(int index, int value) => cells[index] = value;
}

internal readonly struct Port
{
    internal readonly int Entity;
    internal readonly int Slot;

    internal Port(int entity, int slot) => (Entity, Slot) = (entity, slot);
    internal int Index => Entity * ConnectionPlan.SlotsPerEntity + Slot;
    public override string ToString() => $"{Entity}:{Slot}";
}

internal enum GraphError
{
    None, InvalidSorter, InvalidPick, InvalidInsert, SameEndpoint, PickBacklink, InsertBacklink
}

internal sealed class ConnectionPlan
{
    internal const int SlotsPerEntity = 16;
    internal const int PickSlot = 1;
    internal const int InsertSlot = 0;
    private const int IdMask = 0xFFFFFF;
    private const int InputBit = 1 << 29;
    private const int ValidBits = InputBit | (15 << 24) | IdMask;

    private readonly IConnectionTable table;
    private readonly int[] rows;
    private readonly int[] before;
    private readonly int[] writes;
    private readonly int[] after;

    internal int Sorter => rows[0];
    internal Port Pick { get; }
    internal Port Insert { get; }

    private ConnectionPlan(IConnectionTable table, int sorter, Port pick, Port insert)
    {
        this.table = table;
        Pick = pick;
        Insert = insert;
        rows = new[] { sorter, pick.Entity, insert.Entity };
        before = new int[3 * SlotsPerEntity];
        for (int r = 0; r < rows.Length; ++r)
            for (int s = 0; s < SlotsPerEntity; ++s)
                before[r * SlotsPerEntity + s] = table.Read(rows[r] * SlotsPerEntity + s);

        // S:1 ← B:b, S:0 → A:a, plus the reciprocal records.
        writes = new[] { PickSlot, SlotsPerEntity + Pick.Slot, InsertSlot, 2 * SlotsPerEntity + Insert.Slot };
        after = (int[])before.Clone();
        after[writes[0]] = Encode(Insert, output: false);
        after[writes[1]] = Encode(new Port(sorter, InsertSlot), output: false);
        after[writes[2]] = Encode(Pick, output: true);
        after[writes[3]] = Encode(new Port(sorter, PickSlot), output: true);
    }

    internal static bool TryCreate(IConnectionTable table, int sorter, out ConnectionPlan? plan, out GraphError error)
    {
        plan = null;
        if (!HasRow(table, sorter)) { error = GraphError.InvalidSorter; return false; }
        if (!TryDecode(table.Read(new Port(sorter, PickSlot).Index), output: false, out Port pick) ||
            pick.Entity == sorter || !HasRow(table, pick.Entity))
        { error = GraphError.InvalidPick; return false; }
        if (!TryDecode(table.Read(new Port(sorter, InsertSlot).Index), output: true, out Port insert) ||
            insert.Entity == sorter || !HasRow(table, insert.Entity))
        { error = GraphError.InvalidInsert; return false; }
        if (pick.Entity == insert.Entity) { error = GraphError.SameEndpoint; return false; }
        if (table.Read(pick.Index) != Encode(new Port(sorter, PickSlot), output: true))
        { error = GraphError.PickBacklink; return false; }
        if (table.Read(insert.Index) != Encode(new Port(sorter, InsertSlot), output: false))
        { error = GraphError.InsertBacklink; return false; }

        plan = new ConnectionPlan(table, sorter, pick, insert);
        error = GraphError.None;
        return true;
    }

    private static bool HasRow(IConnectionTable table, int entity)
        => entity > 0 && entity <= IdMask && (entity + 1) * SlotsPerEntity <= table.Length;

    internal static int Encode(Port other, bool output)
    {
        if (other.Entity <= 0 || other.Entity > IdMask || (uint)other.Slot >= SlotsPerEntity)
            throw new ArgumentOutOfRangeException(nameof(other));
        return other.Entity | (other.Slot << 24) | (output ? 0 : InputBit);
    }

    private static bool TryDecode(int value, bool output, out Port other)
    {
        other = new Port(value & IdMask, (value >> 24) & 15);
        return (value & ~ValidBits) == 0 && other.Entity != 0 && ((value & InputBit) == 0) == output;
    }

    private int Index(int cell) => rows[cell / SlotsPerEntity] * SlotsPerEntity + cell % SlotsPerEntity;

    internal bool Matches(bool reversed)
    {
        int[] expected = reversed ? after : before;
        for (int i = 0; i < expected.Length; i++)
            if (table.Read(Index(i)) != expected[i]) return false;
        return true;
    }

    internal void Apply(WriteJournal journal)
    {
        // These four checked clears are the exact cells vanilla ClearObjectConn would touch.
        // Writing through the table avoids its fall-back slot search and unguarded reciprocal clear.
        foreach (int cell in writes)
            journal.Write(table, Index(cell), before[cell], 0);
        // Pair each local slot with its new reciprocal slot. No other cell is writable.
        journal.Write(table, Index(writes[0]), 0, after[writes[0]]);
        journal.Write(table, Index(writes[3]), 0, after[writes[3]]);
        journal.Write(table, Index(writes[2]), 0, after[writes[2]]);
        journal.Write(table, Index(writes[1]), 0, after[writes[1]]);
    }
}
