using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutoMiner.Planning;

// Pure planning graph. Built nodes and ghosts are distinct: a ghost can complete
// a future path, but isn't a live network or another item to buy.
internal sealed class GridTopology
{
    internal readonly struct Node
    {
        internal readonly Vector3 Pos, S;
        internal readonly float Cover, Connect;
        internal readonly int Net;
        internal readonly bool Built, Pending;

        internal Node(Vector3 pos, Vector3 scaled, float cover, float connect, int net = 0,
            bool built = false, bool pending = false) =>
            (Pos, S, Cover, Connect, Net, Built, Pending) = (pos, scaled, cover, connect, net, built, pending);

        internal bool Covers(Vector3 p) => (S - p).sqrMagnitude <= Cover * Cover;
        internal bool Links(Node other)
        {
            var range = Math.Max(Connect, other.Connect);
            return (S - other.S).sqrMagnitude <= range * range;
        }
    }

    private readonly List<Node> points = new();
    private readonly List<int> parent = new();
    private readonly List<bool> live = new();
    private readonly Dictionary<int, int> byNet = new();
    private readonly NearbyCells cells;
    private readonly List<int> near = new();
    private int firstPlanned = int.MaxValue;
    private readonly float maxRange;
    internal int Count => points.Count;
    internal Node this[int index] => points[index];
    internal int Components { get; private set; }
    internal int BuiltNetworks => byNet.Count;

    // Range includes both modes, existing modded towers and the collision envelope.
    internal GridTopology(float maximumRange)
    {
        maxRange = maximumRange;
        cells = new NearbyCells(maximumRange);
    }

    internal int Find(int i)
    {
        while (parent[i] != i) i = parent[i] = parent[parent[i]];
        return i;
    }

    internal bool HasBuilt(int index) => live[Find(index)];

    private void Union(int a, int b)
    {
        a = Find(a); b = Find(b);
        if (a == b) return;
        parent[b] = a;
        live[a] |= live[b];
        --Components;
    }

    internal int Add(Node node)
    {
        if (node.Connect > maxRange || node.Cover > maxRange) throw new ArgumentOutOfRangeException(nameof(node));
        var index = Count;
        points.Add(node);
        if (!node.Built && index < firstPlanned) firstPlanned = index;
        parent.Add(index);
        live.Add(node.Built);
        ++Components;
        if (node.Built && node.Net > 0)
        {
            if (byNet.TryGetValue(node.Net, out var existing)) Union(existing, index);
            else byNet.Add(node.Net, index);
        }
        cells.Query(node.S, near);
        foreach (var i in near)
            if (node.Links(points[i])) Union(i, index);
        cells.Add(node.S, index);
        return index;
    }

    internal bool CollectCoverage(Vector3 scaled, HashSet<int> result)
    {
        cells.Query(scaled, near);
        var covered = false;
        foreach (var i in near)
        {
            if (!points[i].Covers(scaled)) continue;
            result.Add(i);
            covered = true;
        }
        return covered;
    }

    internal bool NearPlanned(Vector3 scaled, float distance)
    {
        if (Count - firstPlanned < 16)
        {
            for (var i = firstPlanned; i < Count; ++i)
                if (!points[i].Built && (points[i].S - scaled).sqrMagnitude < distance * distance) return true;
            return false;
        }
        cells.Query(scaled, near);
        foreach (var i in near)
            if (!points[i].Built && (points[i].S - scaled).sqrMagnitude < distance * distance) return true;
        return false;
    }

    internal static long Key(int a, int b) => ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);

    internal sealed class Pair
    {
        internal int A = -1, B = -1;
        internal long Comparisons;
    }

    // Compare only distinct components. In auto mode limit candidates to the
    // deposit's coverage nodes, or its island vs existing grids. Keep the old
    // (distance, lower index, higher index) ordering even for exact ties.
    internal IEnumerable<bool> Closest(Pair result, HashSet<long> failed, HashSet<int> only = null, int island = -1)
    {
        var map = new Dictionary<int, List<int>>();
        var groups = new List<List<int>>();
        for (var i = 0; i < Count; ++i)
        {
            if ((i & 511) == 511) yield return true;
            if (only != null && !only.Contains(i)) continue;
            var root = Find(i);
            if (island >= 0 && root != island)
            {
                if (!points[i].Built && !(points[i].Pending && live[root])) continue;
                root = -1; // Do not compare the other grids against each other.
            }
            if (!map.TryGetValue(root, out var group))
            {
                map.Add(root, group = new List<int>());
                groups.Add(group);
            }
            group.Add(i);
        }
        var best = float.MaxValue;
        for (var a = 0; a < groups.Count; ++a)
        for (var b = a + 1; b < groups.Count; ++b)
        foreach (var left in groups[a])
        foreach (var right in groups[b])
        {
            if ((++result.Comparisons & 2047) == 0) yield return true;
            var distance = (points[left].S - points[right].S).sqrMagnitude;
            if (distance > best) continue;
            var i = Math.Min(left, right);
            var j = Math.Max(left, right);
            if (distance == best && (i > result.A || i == result.A && j >= result.B)) continue;
            if (failed.Count > 0 && failed.Contains(Key(i, j))) continue;
            best = distance;
            result.A = i;
            result.B = j;
        }
    }
}
