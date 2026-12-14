using System.Collections.Generic;

namespace AutoMiner;

internal static class MineralFilter
{
    internal static bool IsTypeId(int id) => id > 0 && id <= byte.MaxValue && id != (int)EVeinType.Max;

    internal static List<EVeinType> Catalog(VeinProto[] database, HashSet<EVeinType> available)
    {
        var all = new HashSet<EVeinType>(available);
        if (database != null)
            foreach (var vein in database)
                if (vein != null && IsTypeId(vein.ID)) all.Add((EVeinType)vein.ID);
        // Keep the vanilla row stable even if the catalog is temporarily unavailable.
        for (var id = 1; id < (int)EVeinType.Max; ++id) all.Add((EVeinType)id);
        var ordered = new List<EVeinType>(all);
        ordered.Sort();
        return ordered;
    }

    internal static void Reconcile(HashSet<EVeinType> available, HashSet<EVeinType> selected,
        HashSet<EVeinType> current, bool reset)
    {
        if (reset) selected.Clear();
        selected.IntersectWith(current);
        foreach (var type in current)
            if (reset || !available.Contains(type)) selected.Add(type);
        available.Clear();
        available.UnionWith(current);
    }

    internal static void Toggle(HashSet<EVeinType> available, HashSet<EVeinType> selected, EVeinType type)
    {
        if (type == EVeinType.None)
        {
            if (selected.SetEquals(available)) selected.Clear();
            else
            {
                selected.Clear();
                selected.UnionWith(available);
            }
        }
        else if (available.Contains(type) && !selected.Remove(type)) selected.Add(type);
    }
}
