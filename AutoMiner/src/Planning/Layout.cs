using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace AutoMiner.Planning;

internal readonly struct SolidBox
{
    private readonly Vector3 center, extent, x, y, z;
    private readonly float radius;

    internal SolidBox(Vector3 center, Vector3 extent, Quaternion rotation)
    {
        this.center = center;
        this.extent = extent;
        radius = extent.Length();
        x = Vector3.Transform(Vector3.UnitX, rotation);
        y = Vector3.Transform(Vector3.UnitY, rotation);
        z = Vector3.Transform(Vector3.UnitZ, rotation);
    }

    internal bool Touches(in SolidBox other)
    {
        var delta = other.center - center;
        var limit = radius + other.radius + 0.0002f;
        if (delta.LengthSquared() > limit * limit) return false;
        for (var i = 0; i != 3; ++i)
            if (Apart(Axis(i), delta, other) || Apart(other.Axis(i), delta, other)) return false;
        for (var i = 0; i != 3; ++i)
            for (var j = 0; j != 3; ++j)
                if (Apart(Vector3.Cross(Axis(i), other.Axis(j)), delta, other)) return false;
        return true;
    }

    private Vector3 Axis(int i) => i == 0 ? x : i == 1 ? y : z;

    private bool Apart(Vector3 axis, Vector3 delta, in SolidBox other)
    {
        if (axis.LengthSquared() < 1e-10f) return false;
        return MathF.Abs(Vector3.Dot(delta, axis)) > RadiusOn(axis) + other.RadiusOn(axis) + 0.0001f;
    }

    private float RadiusOn(Vector3 axis) => MathF.Abs(Vector3.Dot(axis, x)) * extent.X
        + MathF.Abs(Vector3.Dot(axis, y)) * extent.Y + MathF.Abs(Vector3.Dot(axis, z)) * extent.Z;
}

internal static class Layout
{
    private const int BeamWidth = 40;

    private sealed class Option
    {
        internal readonly int Id, Nodes;
        internal readonly double Cost;
        internal readonly ulong[] Mask;

        internal Option(int id, int nodes, double cost, ulong[] mask)
        {
            Id = id;
            Nodes = nodes;
            Cost = cost;
            Mask = mask;
        }
    }

    private sealed class State
    {
        internal readonly int[] Chosen;
        internal readonly ulong[] Covered;
        internal readonly int Bindings, Distinct, Required;
        internal readonly double Preference;

        internal State(int[] chosen, ulong[] covered, int bindings, int distinct, int required, double preference)
        {
            Chosen = chosen;
            Covered = covered;
            Bindings = bindings;
            Distinct = distinct;
            Required = required;
            Preference = preference;
        }
    }

    // Weighted selection with collider conflicts. Each footprint contributes its full
    // native binding count. The union is retained separately to protect old nodes
    // and prefer wider coverage at equal total output. Beam width bounds the search.
    internal static int[] Select(IReadOnlyList<int[]> choices, IReadOnlyList<int> targets,
        IReadOnlyCollection<int> mustKeep, int stock, int minimumPerSite, Func<int, int, bool> overlap,
        Func<int, double> cost, CancellationToken cancellation = default, IReadOnlyCollection<int> retained = null,
        bool exploreSmall = false, IReadOnlyList<int> incumbent = null, bool highDensity = false)
    {
        cancellation.ThrowIfCancellationRequested();
        if (stock <= 0 || targets.Count == 0 || choices.Count == 0) return Array.Empty<int>();
        var index = new Dictionary<int, int>(targets.Count);
        foreach (var id in targets)
            if (!index.ContainsKey(id)) index.Add(id, index.Count);
        var words = (index.Count + 63) / 64;
        var mandatory = new ulong[words];
        foreach (var id in mustKeep)
        {
            if (!index.TryGetValue(id, out var bit)) return Array.Empty<int>();
            mandatory[bit >> 6] |= 1UL << (bit & 63);
        }
        var minimum = 0;
        foreach (var word in mandatory) minimum += Pop(word);
        var options = new List<Option>(choices.Count);
        for (var i = 0; i < choices.Count; ++i)
        {
            var mask = new ulong[words];
            foreach (var id in choices[i])
                if (index.TryGetValue(id, out var bit)) mask[bit >> 6] |= 1UL << (bit & 63);
            var nodes = 0;
            foreach (var word in mask) nodes += Pop(word);
            if (nodes >= Math.Max(1, minimumPerSite)) options.Add(new Option(i, nodes, cost(i), mask));
        }
        // Sort by actual binding count instead of by the geometry worker's discovery order.
        options.Sort((a, b) =>
        {
            var order = b.Nodes.CompareTo(a.Nodes);
            if (order != 0) return order;
            order = a.Cost.CompareTo(b.Cost);
            return order != 0 ? order : a.Id.CompareTo(b.Id);
        });
        var pairs = new sbyte[options.Count, options.Count];
        // Existing miners occupy their real sites in the native check. Their
        // covered nodes only affect the union tie-break, never the per-site floor
        // or the value of repeated bindings for a new miner.
        var seed = new ulong[words];
        if (retained != null)
            foreach (var id in retained)
                if (index.TryGetValue(id, out var bit)) seed[bit >> 6] |= 1UL << (bit & 63);
        var baseDistinct = 0;
        var baseRequired = 0;
        for (var w = 0; w < words; ++w)
        {
            baseDistinct += Pop(seed[w]);
            baseRequired += Pop(seed[w] & mandatory[w]);
        }
        var empty = new State(Array.Empty<int>(), seed, 0, baseDistinct, baseRequired, 0);
        var beam = new List<State> { empty };
        State best = null, bestPartial = null;
        for (var depth = 0; depth < Math.Min(stock, options.Count); ++depth)
        {
            cancellation.ThrowIfCancellationRequested();
            // Keep every valid first site so two-machine layouts are compared exactly
            // within the candidate set, even when many similar sites outrank both.
            var width = depth == 0 && stock > 1 ? options.Count : BeamWidth;
            var next = new List<State>(width);
            foreach (var state in beam)
            {
                cancellation.ThrowIfCancellationRequested();
                var start = state.Chosen.Length == 0 ? 0 : state.Chosen[state.Chosen.Length - 1] + 1;
                for (var choice = start; choice < options.Count; ++choice)
                {
                    var option = options[choice];
                    var bindings = state.Bindings + option.Nodes;
                    var distinct = state.Distinct;
                    var required = state.Required;
                    for (var w = 0; w < words; ++w)
                    {
                        var added = option.Mask[w] & ~state.Covered[w];
                        distinct += Pop(added);
                        required += Pop(added & mandatory[w]);
                    }
                    // A candidate may add zero distinct nodes and still raise output.
                    var preference = state.Preference + option.Cost;
                    if (next.Count == width && !Better(required, bindings, distinct, depth + 1, preference, next[next.Count - 1])) continue;
                    if (!Fits(choice, state.Chosen)) continue;
                    var selected = new int[depth + 1];
                    state.Chosen.CopyTo(selected, 0);
                    selected[depth] = choice;
                    var covered = new ulong[words];
                    for (var w = 0; w < words; ++w) covered[w] = state.Covered[w] | option.Mask[w];
                    var child = new State(selected, covered, bindings, distinct, required, preference);
                    if (required == minimum && (best == null || Better(required, bindings, distinct, selected.Length, preference, best))) best = child;
                    var at = next.Count;
                    while (at > 0 && Better(required, bindings, distinct, selected.Length, preference, next[at - 1])) --at;
                    next.Insert(at, child);
                    if (next.Count > width) next.RemoveAt(width);
                }
            }
            if (next.Count == 0) break;
            beam = next;
            if (highDensity && best == null)
            {
                var leader = next[0];
                if (bestPartial == null || Better(leader.Required, leader.Bindings, leader.Distinct,
                    leader.Chosen.Length, leader.Preference, bestPartial)) bestPartial = leader;
            }
        }
        var order = new int[options.Count];
        for (var i = 0; i < order.Length; ++i) order[i] = i;
        // Saturate the beam winner: earlier-indexed compatible sites may have
        // been skipped due to the beam's strictly increasing indices.
        if (best != null) Consider(Fill(best, order));
        // The extra candidates may change early beam pruning. Preserve the actual
        // coarse plan as an incumbent, not just its sites as free options.
        if (incumbent != null && incumbent.Count <= stock)
        {
            var optionById = new int[choices.Count];
            Array.Fill(optionById, -1);
            for (var i = 0; i < options.Count; ++i) optionById[options[i].Id] = i;
            var previous = empty;
            foreach (var id in incumbent)
            {
                var choice = id >= 0 && id < optionById.Length ? optionById[id] : -1;
                if (choice < 0 || !Fits(choice, previous.Chosen)) { previous = null; break; }
                previous = AddSite(previous, choice);
            }
            if (previous != null) Consider(Fill(previous, order));
        }
        var opportunity = order;
        if (exploreSmall && stock >= 3 && options.Count >= 3)
        {
            // A beam full of good pairs can erase an open but lower-scoring
            // prefix. Three deterministic starts trade individual bindings for
            // lower conflict degree, keeping the beam result unless they beat it.
            var conflicts = new int[options.Count];
            for (var i = 0; i < conflicts.Length; ++i)
            {
                cancellation.ThrowIfCancellationRequested();
                for (var j = i + 1; j < conflicts.Length; ++j)
                    if (Conflicts(i, j)) { ++conflicts[i]; ++conflicts[j]; }
            }
            var byOpportunity = (int[])order.Clone();
            for (var penalty = 3; penalty <= 9; penalty += 3)
            {
                Array.Sort(byOpportunity, (a, b) =>
                {
                    var left = (long)options[a].Nodes * (options.Count - 1) - (long)penalty * conflicts[a];
                    var right = (long)options[b].Nodes * (options.Count - 1) - (long)penalty * conflicts[b];
                    var cmp = right.CompareTo(left);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });
                Consider(Fill(empty, byOpportunity));
            }
            opportunity = byOpportunity;
        }
        if (highDensity && stock > 1 && options.Count > 2)
            ImproveDense(best ?? bestPartial, opportunity);
        return best == null ? Array.Empty<int>() : Array.ConvertAll(best.Chosen, i => options[i].Id);

        // Only the dense solver walks these neighborhoods. Each trial is a full
        // constructive packing; never mutate the incumbent or accept a worse score.
        void ImproveDense(State start, int[] alternate)
        {
            if (start == null) return;
            const int Passes = 3, DropBudget = 64, ForceBudget = 96, PerNeighborhood = 16;
            var scratch = new int[Math.Min(stock, options.Count)];
            var covered = new ulong[words];
            var distinctForces = new HashSet<int>();
            var perNeighborhood = new Dictionary<(int, int), int>();
            for (var pass = 0; pass < Passes; ++pass)
            {
                cancellation.ThrowIfCancellationRequested();
                var anchor = start.Chosen;
                var winner = start;
                var drops = 0;
                for (var i = 0; i < anchor.Length && drops < DropBudget; ++i)
                {
                    Refill(i, -1, -1, order);
                    if (alternate != order) Refill(i, -1, -1, alternate);
                    ++drops;
                }
                for (var i = 0; i < anchor.Length && drops < DropBudget; ++i)
                for (var j = i + 1; j < anchor.Length && drops < DropBudget; ++j)
                {
                    Refill(i, j, -1, order);
                    if (alternate != order) Refill(i, j, -1, alternate);
                    ++drops;
                }

                // A candidate that blocks at most two members can seed a new
                // packing. Alternate the two rankings and cap attempts for each
                // set of displaced sites, so variants of one pose cannot eat the budget.
                distinctForces.Clear();
                perNeighborhood.Clear();
                var forces = 0;
                for (var k = 0; k < order.Length && forces < ForceBudget; ++k)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Force(order[k]);
                    if (forces < ForceBudget && alternate != order) Force(alternate[k]);
                }
                if (winner == start) break;
                start = winner;
                Consider(winner);

                void Force(int choice)
                {
                    if (!distinctForces.Add(choice)) return;
                    var first = -1;
                    var second = -1;
                    var weakest = 0;
                    for (var i = 0; i < anchor.Length; ++i)
                    {
                        if (choice == anchor[i]) return;
                        if (anchor[i] > anchor[weakest]) weakest = i; // binding/cost order
                        if (!Conflicts(choice, anchor[i])) continue;
                        if (first < 0) first = i;
                        else if (second < 0) second = i;
                        else return;
                    }
                    if (first < 0 && anchor.Length == stock) first = weakest;
                    var key = (first, second);
                    perNeighborhood.TryGetValue(key, out var used);
                    if (used >= PerNeighborhood) return;
                    perNeighborhood[key] = used + 1;
                    ++forces;
                    Refill(first, second, choice, order);
                    if (alternate != order) Refill(first, second, choice, alternate);
                }

                void Refill(int first, int second, int forced, int[] ranking)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var count = 0;
                    for (var i = 0; i < anchor.Length; ++i)
                        if (i != first && i != second) scratch[count++] = anchor[i];
                    if (forced >= 0) scratch[count++] = forced;
                    foreach (var choice in ranking)
                    {
                        if (count == stock) break;
                        if ((first >= 0 && choice == anchor[first]) ||
                            (second >= 0 && choice == anchor[second])) continue;
                        var fits = true;
                        for (var i = 0; i < count; ++i)
                            if (Conflicts(choice, scratch[i])) { fits = false; break; }
                        if (fits) scratch[count++] = choice;
                    }
                    var bindings = 0;
                    double preference = 0;
                    seed.CopyTo(covered, 0);
                    for (var i = 0; i < count; ++i)
                    {
                        var option = options[scratch[i]];
                        bindings += option.Nodes;
                        preference += option.Cost;
                        for (var w = 0; w < words; ++w) covered[w] |= option.Mask[w];
                    }
                    var distinct = 0;
                    var required = 0;
                    for (var w = 0; w < words; ++w)
                    {
                        distinct += Pop(covered[w]);
                        required += Pop(covered[w] & mandatory[w]);
                    }
                    if (!Better(required, bindings, distinct, count, preference, winner)) return;
                    var chosen = new int[count];
                    Array.Copy(scratch, chosen, count);
                    winner = new State(chosen, (ulong[])covered.Clone(), bindings, distinct, required, preference);
                }
            }
        }

        void Consider(State state)
        {
            if (state.Chosen.Length > 0 && state.Required == minimum &&
                (best == null || Better(state.Required, state.Bindings, state.Distinct, state.Chosen.Length, state.Preference, best)))
                best = state;
        }

        State Fill(State state, int[] ranking)
        {
            foreach (var choice in ranking)
            {
                if (state.Chosen.Length >= stock) break;
                cancellation.ThrowIfCancellationRequested();
                if (Fits(choice, state.Chosen)) state = AddSite(state, choice);
            }
            return state;
        }

        State AddSite(State state, int choice)
        {
            var option = options[choice];
            var selected = new int[state.Chosen.Length + 1];
            state.Chosen.CopyTo(selected, 0);
            selected[selected.Length - 1] = choice;
            var covered = new ulong[words];
            var distinct = state.Distinct;
            var required = state.Required;
            for (var w = 0; w < words; ++w)
            {
                var added = option.Mask[w] & ~state.Covered[w];
                distinct += Pop(added);
                required += Pop(added & mandatory[w]);
                covered[w] = state.Covered[w] | option.Mask[w];
            }
            return new State(selected, covered, state.Bindings + option.Nodes, distinct, required, state.Preference + option.Cost);
        }

        bool Fits(int choice, IReadOnlyList<int> chosen)
        {
            foreach (var previous in chosen)
                if (Conflicts(previous, choice)) return false;
            return true;
        }

        bool Conflicts(int first, int second)
        {
            if (first == second) return true;
            var low = Math.Min(first, second);
            var high = Math.Max(first, second);
            ref var pair = ref pairs[low, high];
            if (pair == 0) pair = overlap(options[low].Id, options[high].Id) ? (sbyte)-1 : (sbyte)1;
            return pair < 0;
        }
    }

    private static bool Better(int required, int bindings, int distinct, int machines, double preference, State other)
    {
        if (required != other.Required) return required > other.Required;
        if (bindings != other.Bindings) return bindings > other.Bindings;
        if (distinct != other.Distinct) return distinct > other.Distinct;
        if (machines != other.Chosen.Length) return machines < other.Chosen.Length;
        return preference < other.Preference;
    }

    private static int Pop(ulong value)
    {
        value -= (value >> 1) & 0x5555555555555555UL;
        value = (value & 0x3333333333333333UL) + ((value >> 2) & 0x3333333333333333UL);
        value = (value + (value >> 4)) & 0x0f0f0f0f0f0f0f0fUL;
        return (int)((value * 0x0101010101010101UL) >> 56);
    }
}
