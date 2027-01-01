using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutoMiner.Planning;

// Broad phase only. Callers still compare the original squared chord distances.
// A small padding keeps inclusive float boundary hits in adjacent cells, even
// across zero. Never bucket latitude/longitude: seams and poles are ordinary XYZ.
internal sealed class NearbyCells
{
    private readonly double size;
    private readonly Dictionary<(int, int, int), List<int>> cells = new();

    internal NearbyCells(float maximumRange) => size = maximumRange * 1.00001 + 0.001;

    private int Cell(float coordinate) => (int)Math.Floor(coordinate / size);

    internal void Add(Vector3 p, int index)
    {
        var key = (Cell(p.x), Cell(p.y), Cell(p.z));
        if (!cells.TryGetValue(key, out var indices)) cells.Add(key, indices = new List<int>());
        indices.Add(index);
    }

    internal void Query(Vector3 p, List<int> result)
    {
        result.Clear();
        var x = Cell(p.x);
        var y = Cell(p.y);
        var z = Cell(p.z);
        for (var i = -1; i <= 1; ++i)
        for (var j = -1; j <= 1; ++j)
        for (var k = -1; k <= 1; ++k)
            if (cells.TryGetValue((x + i, y + j, z + k), out var indices)) result.AddRange(indices);
    }
}
