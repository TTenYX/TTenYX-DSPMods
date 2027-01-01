using System.Collections.Generic;

namespace AutoMiner;

internal enum DepositSort { Native, Total, Covered, Missing, Equivalent }

// Presentation-only: sorting and folding do not change census snapshots or native vein ids.
internal sealed class DepositListView
{
    internal readonly List<Entry> Entries = new();
    private readonly List<DepositRow> sorted = new();
    private readonly Dictionary<(EVeinType, int), int> nativeOrdinals = new();
    private readonly HashSet<EVeinType> collapsed = new();
    private readonly List<EVeinType> visibleTypes = new();
    internal DepositSort Sort { get; private set; }
    internal bool Descending { get; private set; }
    internal long Nodes { get; private set; }
    internal long Covered { get; private set; }
    internal int IncompleteGroups { get; private set; }
    internal bool AllCollapsed => visibleTypes.Count != 0 && visibleTypes.TrueForAll(collapsed.Contains);

    internal void ResetGroups() => collapsed.Clear();

    internal void ToggleGroup(EVeinType type)
    {
        if (!collapsed.Remove(type)) collapsed.Add(type);
    }

    internal void ToggleAll()
    {
        var allCollapsed = AllCollapsed;
        foreach (var type in visibleTypes)
            if (allCollapsed) collapsed.Remove(type);
            else collapsed.Add(type);
    }

    internal void ToggleSort(DepositSort sort)
    {
        Descending = Sort == sort ? !Descending : sort == DepositSort.Missing;
        Sort = sort;
    }

    internal void Rebuild(DepositRow[] rows, HashSet<EVeinType> selected)
    {
        Entries.Clear();
        sorted.Clear();
        visibleTypes.Clear();
        Nodes = Covered = IncompleteGroups = 0;
        var ordered = true;
        foreach (var row in rows)
        {
            if (!selected.Contains(row.Type)) continue;
            if (sorted.Count != 0 && CompareNative(sorted[sorted.Count - 1], row) > 0) ordered = false;
            sorted.Add(row);
            Nodes += row.Total;
            Covered += row.Covered;
            if (row.Total > row.Covered) ++IncompleteGroups;
        }
        if (!ordered) sorted.Sort(CompareNative);
        nativeOrdinals.Clear();
        var ordinal = 0;
        var previous = EVeinType.None;
        foreach (var row in sorted)
        {
            if (previous != row.Type) { previous = row.Type; ordinal = 0; }
            nativeOrdinals[(row.Type, row.Group)] = ++ordinal;
        }
        if (Sort != DepositSort.Native) sorted.Sort(Compare);
        for (var start = 0; start < sorted.Count;)
        {
            var type = sorted[start].Type;
            var end = start + 1;
            while (end < sorted.Count && sorted[end].Type == type) ++end;
            visibleTypes.Add(type);
            var folded = collapsed.Contains(type);
            long total = 0, covered = 0, bindings = 0;
            for (var i = start; i < end; ++i)
            {
                total += sorted[i].Total;
                covered += sorted[i].Covered;
                bindings += sorted[i].Bindings;
            }
            Entries.Add(Entry.Summary(type, end - start, folded, sorted[start].TypeMining, total, covered, bindings));
            if (!folded)
                for (var i = start; i < end; ++i)
                {
                    var row = sorted[i];
                    Entries.Add(Entry.Detail(row, nativeOrdinals[(row.Type, row.Group)]));
                }
            start = end;
        }
    }

    private static int CompareNative(DepositRow a, DepositRow b) => a.Type != b.Type
        ? ((int)a.Type).CompareTo((int)b.Type) : a.Group.CompareTo(b.Group);

    private int Compare(DepositRow a, DepositRow b)
    {
        var byType = ((int)a.Type).CompareTo((int)b.Type);
        if (byType != 0) return byType;
        var byValue = Sort switch
        {
            DepositSort.Total => a.Total.CompareTo(b.Total),
            DepositSort.Covered => a.Covered.CompareTo(b.Covered),
            DepositSort.Missing => (a.Total - a.Covered).CompareTo(b.Total - b.Covered),
            DepositSort.Equivalent => a.Bindings.CompareTo(b.Bindings),
            _ => 0
        };
        if (byValue != 0) return Descending ? -byValue : byValue;
        return a.Group.CompareTo(b.Group);
    }

    internal readonly struct Entry
    {
        internal readonly EVeinType Type;
        internal readonly DepositRow Row;
        internal readonly int GroupCount, Ordinal;
        internal readonly bool Collapsed;
        internal readonly DepositMining Mining;
        internal readonly long Total, Covered, Bindings;
        internal bool IsSummary => GroupCount > 0;
        internal long Missing => Total - Covered;
        internal bool FullyCovered => Total > 0 && Covered == Total;
        internal bool HasOverlappingCoverage => Bindings > Covered;

        private Entry(EVeinType type, DepositRow row, int groupCount, bool collapsed, DepositMining mining, long total, long covered, long bindings, int ordinal) =>
            (Type, Row, GroupCount, Collapsed, Mining, Total, Covered, Bindings, Ordinal) = (type, row, groupCount, collapsed, mining, total, covered, bindings, ordinal);

        internal static Entry Summary(EVeinType type, int count, bool collapsed, DepositMining mining, long total, long covered, long bindings) =>
            new(type, default, count, collapsed, mining, total, covered, bindings, 0);
        internal static Entry Detail(DepositRow row, int ordinal) => new(row.Type, row, 0, false, row.Mining, row.Total, row.Covered, row.Bindings, ordinal);
    }
}
