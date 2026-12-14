using System.Collections.Generic;

namespace AutoMiner;

// Gas selection is a view filter only. It is deliberately not a placement input.
internal sealed class CollectorFilter
{
    private readonly HashSet<int> available = new();
    private readonly HashSet<int> selected = new();
    private readonly HashSet<int> next = new();
    internal int SelectedCount => selected.Count;
    internal int AvailableCount => available.Count;
    internal bool All => available.Count > 0 && selected.Count == available.Count;
    internal bool Includes(int id) => selected.Contains(id);

    internal void Reconcile(CollectorResource[] resources, bool reset)
    {
        next.Clear();
        foreach (var resource in resources) next.Add(resource.ItemId);
        if (reset) selected.Clear();
        selected.IntersectWith(next);
        foreach (var id in next)
            if (reset || !available.Contains(id)) selected.Add(id);
        available.Clear();
        available.UnionWith(next);
    }

    internal bool Toggle(int id)
    {
        if (id == 0)
        {
            if (available.Count == 0) return false;
            if (All) selected.Clear();
            else selected.UnionWith(available);
        }
        else
        {
            if (!available.Contains(id)) return false;
            if (!selected.Remove(id)) selected.Add(id);
        }
        return true;
    }
}
