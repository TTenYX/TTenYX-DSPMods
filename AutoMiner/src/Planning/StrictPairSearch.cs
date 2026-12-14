using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace AutoMiner.Planning;

// Pure upper-bound search. Native validation must use these poses unchanged,
// read back the actual IDs, and recheck the footprints and scene conditions.
internal static class StrictPairSearch
{
    private const float Sphere = 200f;
    private const float GridStep = 0.5f;
    private const int HalfGrid = 400, GridWidth = 2 * HalfGrid + 1;
    private const float OreMargin = 0.001f;
    private const float Support = 20f + 2f * OreMargin;
    private const float CollisionInset = 0.002f;
    private const float YawStep = 2.011694f;
    private const int FineTicks = 22, YawsPerCardinal = 2 * FineTicks + 1;
    private const int LeafSize = 8;
    private static readonly YawSample[] Yaws = MakeYaws();

    internal sealed class FixedSite
    {
        internal readonly Vector3 Position;
        internal readonly Quaternion Rotation;
        private readonly int[] ids;
        private readonly LocalBox[] preview, body;

        internal FixedSite(Vector3 position, Quaternion rotation, int[] oreIds, LocalBox[] preview, LocalBox[] body)
        {
            Position = position;
            Rotation = rotation;
            ids = oreIds == null ? Array.Empty<int>() : (int[])oreIds.Clone();
            this.preview = preview == null ? Array.Empty<LocalBox>() : (LocalBox[])preview.Clone();
            this.body = body == null ? Array.Empty<LocalBox>() : (LocalBox[])body.Clone();
        }

        internal ReadOnlySpan<int> OreIds => ids;
        internal ReadOnlySpan<LocalBox> Preview => preview;
        internal ReadOnlySpan<LocalBox> Body => body;
    }

    internal readonly struct Candidate
    {
        internal readonly int Index, Bindings;
        internal readonly Vector3 Up;
        internal readonly float Yaw;

        internal Candidate(int index, Vector3 up, float yaw, int bindings)
        { Index = index; Up = up; Yaw = yaw; Bindings = bindings; }
    }

    internal readonly struct Pair
    {
        internal readonly Candidate First, Second;
        internal readonly int Bindings, Shared;

        internal Pair(Candidate first, Candidate second, int shared)
        { First = first; Second = second; Bindings = first.Bindings + second.Bindings; Shared = shared; }
    }

    // Domain: 0.5 m lattice on the tangent plane at 200 m, radially projected.
    // The primary cube face is centred on aim, with stock north as its tangent
    // heading. The other five faces cover unusually broad clusters without a
    // gnomonic singularity; seams belong to the lowest-numbered face. Keep
    // only positions within the conservative 20 m chord support of a target.
    // Yaws are cardinal + k * stock fine step, k in [-22,22], independently
    // for each position and each miner. This is not a continuous optimum.
    internal static Cursor Build(OreSample[] ores, Vector3 aim, float nativeRadius, LocalBox[] preview, LocalBox[] body,
        int[] required, FixedSite anchor, CancellationToken token) =>
        new(ores, aim, nativeRadius, preview, body, required, anchor, token);

    // Serial ownership (including Exclude, Rewind and stats reads). Index is
    // stable for this cursor; -1 is the unchanged anchor, always First. Use
    // FixedSite's exact pose for it, not the diagnostic Up/Yaw decomposition.
    internal sealed class Cursor
    {
        private readonly List<Origin> origins = new();
        private readonly List<Site> sites = new();
        private readonly List<ulong> coverage = new(), witnesses = new();
        private readonly List<Node> nodes = new();
        private readonly List<ulong> summaries = new();
        private readonly Stack<Block> frontier = new();
        private readonly float radius;
        private readonly ShapeSet shape, fixedShape;
        private readonly Frame fixedFrame;
        private readonly Candidate fixedCandidate;
        private readonly Vector3 fixedPosition;
        private readonly int fixedNode = -1;
        private readonly int wordCount, witnessWords, stride;
        private readonly ulong[] requiredMask;
        private readonly int[] order, bucket, leaves;
        private readonly bool[] excluded;
        private readonly WorldBox[] leftBoxes, rightBoxes;
        private int leftCached = int.MinValue, rightCached = int.MinValue;
        private readonly int minimumTotal, maximumTotal;
        private int total, shared, split, nextShared;
        private Block leaf;
        private int leftSlot, rightSlot;
        private bool inLeaf;

        internal int CandidateCount => sites.Count; // Excludes the fixed site.
        internal int PositionCount => origins.Count; // Nonempty coverage at some yaw.
        internal int TargetCount { get; }
        internal int ExcludedCount { get; private set; }
        internal int ActiveCandidateCount => CandidateCount - ExcludedCount;
        internal long PairsYielded { get; private set; }
        internal long BlocksVisited { get; private set; }
        internal long OverlapPruned { get; private set; }
        internal long PairTests { get; private set; } // Exact leaf OBB tests, not native checks.

        internal Cursor(OreSample[] ores, Vector3 aim, float nativeRadius, LocalBox[] preview, LocalBox[] body,
            int[] required, FixedSite anchor, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (ores == null) throw new ArgumentNullException(nameof(ores));
            if (!(nativeRadius > 0f) || !Finite(nativeRadius)) throw new ArgumentOutOfRangeException(nameof(nativeRadius));
            radius = nativeRadius;
            shape = new ShapeSet(preview, body);
            fixedShape = anchor == null ? null : new ShapeSet(anchor.Preview, anchor.Body);
            var boxCount = Math.Max(shape.Boxes.Length, fixedShape?.Boxes.Length ?? 0);
            leftBoxes = new WorldBox[boxCount];
            rightBoxes = new WorldBox[boxCount];

            // IDs are distinct for scoring. Witness bits identify physical points,
            // not IDs (even duplicate input IDs cannot alias collision witnesses).
            var index = new Dictionary<int, int>();
            var points = new List<TargetPoint>();
            for (var i = 0; i < ores.Length; ++i)
            {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                var ore = ores[i];
                if (!ore.Target) continue;
                if (!TryUnit(ore.At200, out var up)) throw new ArgumentException("Invalid target vein direction.", nameof(ores));
                if (!index.TryGetValue(ore.Id, out var bit)) index.Add(ore.Id, bit = index.Count);
                points.Add(new TargetPoint(up * Sphere, up * (radius + 7f), up * (radius + 7.5f), bit));
            }
            TargetCount = index.Count;
            wordCount = Words(TargetCount);
            witnessWords = shape.HasShared ? Words(checked(points.Count * 2)) : 0;
            stride = checked(2 * wordCount + witnessWords);
            requiredMask = new ulong[wordCount];
            var possible = TargetCount != 0;
            if (required != null)
                for (var i = 0; i < required.Length; ++i)
                {
                    if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                    if (index.TryGetValue(required[i], out var bit)) Set(requiredMask, bit);
                    else possible = false;
                }

            var fixedMask = new ulong[wordCount];
            var fixedProof = new ulong[witnessWords];
            if (anchor != null)
            {
                fixedPosition = anchor.Position;
                if (!TryUnit(fixedPosition, out var up) || !TryUnit(anchor.Rotation, out var rotation))
                    throw new ArgumentException("Invalid fixed miner transform.", nameof(anchor));
                fixedFrame = Frame.FromRotation(rotation);
                var count = 0;
                var ids = anchor.OreIds;
                for (var i = 0; i < ids.Length; ++i)
                {
                    if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                    if (index.TryGetValue(ids[i], out var bit) && Set(fixedMask, bit)) ++count;
                }
                var north = Frame.NorthAt(fixedPosition);
                var yaw = Wrap(MathF.Atan2(Vector3.Dot(fixedFrame.Z, north.X),
                    Vector3.Dot(fixedFrame.Z, north.Z)) * (180f / MathF.PI));
                fixedCandidate = new Candidate(-1, up, yaw, count);
                possible &= count != 0;
                if (witnessWords != 0 && fixedShape.HasShared)
                    for (var i = 0; i < points.Count; ++i)
                    {
                        if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                        var point = points[i];
                        if (fixedShape.ContainsShared(fixedFrame.Local(point.Low - fixedPosition))) Set(fixedProof, 2 * i);
                        if (fixedShape.ContainsShared(fixedFrame.Local(point.High - fixedPosition))) Set(fixedProof, 2 * i + 1);
                    }
            }

            if (possible)
            {
                if (!TryUnit(aim, out var aimUp)) aimUp = Vector3.Normalize(points[0].At200);
                Generate(points, aimUp, token);
            }
            order = new int[sites.Count + (anchor == null ? 0 : 1)];
            leaves = new int[sites.Count];
            excluded = new bool[sites.Count];

            var largest = 0;
            for (var i = 0; i < sites.Count; ++i)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                largest = Math.Max(largest, sites[i].Bindings);
            }
            bucket = new int[largest + 1];
            Array.Fill(bucket, -1);
            BuildBuckets(largest, token);
            if (anchor != null)
            {
                order[sites.Count] = -1;
                coverage.AddRange(fixedMask);
                witnesses.AddRange(fixedProof);
                fixedNode = MakeNode(sites.Count, sites.Count + 1, -1, token);
            }

            minimumTotal = anchor == null ? 2 : fixedCandidate.Bindings + 1;
            maximumTotal = anchor == null ? 2 * largest : fixedCandidate.Bindings + largest;
            Rewind();
            token.ThrowIfCancellationRequested();
        }

        // Restart enumeration without undoing site exclusions or counters.
        internal void Rewind()
        {
            inLeaf = false;
            frontier.Clear();
            total = maximumTotal;
            ResetTier(fixedNode < 0 ? total / 2 : Math.Min(fixedCandidate.Bindings, total - fixedCandidate.Bindings));
        }

        // Exclude only a site independently invalid in the captured scene. A
        // rejection specific to a pair must not exclude either of its sites.
        internal void Exclude(int index)
        {
            int node;
            if (index == -1 && fixedNode >= 0)
            {
                node = fixedNode;
                if (nodes[node].Live == 0) return;
            }
            else
            {
                if ((uint)index >= (uint)sites.Count) throw new ArgumentOutOfRangeException(nameof(index));
                if (excluded[index]) return;
                excluded[index] = true;
                ++ExcludedCount;
                node = leaves[index];
            }
            // Old unions remain upper bounds; the intersections remain valid
            // lower bounds and common-point collision witnesses after exclusion.
            for (; node >= 0;)
            {
                var n = nodes[node];
                --n.Live;
                nodes[node] = n;
                node = n.Parent;
            }
        }

        internal bool TryNext(out Pair pair, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            pair = default;
            while (total >= minimumTotal && (fixedNode >= 0
                ? nodes[fixedNode].Live != 0 && ActiveCandidateCount > 0 : ActiveCandidateCount > 1))
            {
                token.ThrowIfCancellationRequested();
                if (inLeaf)
                {
                    if (NextLeaf(out pair, token)) { ++PairsYielded; return true; }
                    inLeaf = false;
                    continue;
                }
                if (frontier.Count != 0)
                {
                    var block = frontier.Pop();
                    Inspect(block);
                    continue;
                }
                if (fixedNode >= 0 ? split >= 0 : split >= (total + 1) / 2)
                {
                    var a = fixedNode >= 0 ? fixedNode : Root(split);
                    var b = Root(total - (fixedNode >= 0 ? fixedCandidate.Bindings : split));
                    --split;
                    if (a >= 0 && b >= 0)
                    {
                        var firstBindings = fixedNode >= 0 ? fixedCandidate.Bindings : split + 1;
                        frontier.Push(new Block(a, b, Math.Min(firstBindings, total - firstBindings), false));
                    }
                    continue;
                }
                if (nextShared >= 0) ResetTier(nextShared);
                else
                {
                    --total;
                    ResetTier(fixedNode < 0 ? total / 2 : Math.Min(fixedCandidate.Bindings, total - fixedCandidate.Bindings));
                }
            }
            return false;
        }

        // Binding counts are exact for the optimistic masks. One spatial/angle
        // Morton tree per count avoids mixing binding tiers. At each total use
        // DFS, discovering the next lower possible intersection lazily. No
        // best-first heap that could grow to the size of the pair product.
        private void ResetTier(int value)
        {
            shared = value;
            nextShared = -1;
            split = fixedNode < 0 ? Math.Min(total - 1, bucket.Length - 1) : 0;
        }

        private int Root(int count) => count > 0 && count < bucket.Length ? bucket[count] : -1;

        private void Inspect(Block block)
        {
            ++BlocksVisited;
            var a = nodes[block.A];
            var b = nodes[block.B];
            if (a.Live == 0 || b.Live == 0 || (block.A == block.B && a.Live < 2)) return;
            var ma = block.A * stride;
            var mb = block.B * stride;
            var upper = 0;
            var lower = 0;
            for (var i = 0; i < wordCount; ++i)
            {
                var ua = summaries[ma + i];
                var ub = summaries[mb + i];
                if ((requiredMask[i] & ~(ua | ub)) != 0) return;
                upper += Pop(ua & ub);
                lower += Pop(summaries[ma + wordCount + i] & summaries[mb + wordCount + i]);
            }
            if (lower > shared) return; // All scores here have already been visited.

            if (!block.NoCollision)
                for (var i = 0; i < witnessWords; ++i)
                    if ((summaries[ma + 2 * wordCount + i] & summaries[mb + 2 * wordCount + i]) != 0)
                    {
                        // One actual world point lies inside a preview AND a
                        // built box at EVERY pose on each side of this block.
                        ++OverlapPruned;
                        return;
                    }
            upper = Math.Min(upper, block.MaxShared);
            if (upper < shared)
            {
                nextShared = Math.Max(nextShared, upper);
                return;
            }
            var noCollision = block.NoCollision || Separated(a, b, block.A == fixedNode ? fixedShape : shape,
                block.B == fixedNode ? fixedShape : shape);
            if (a.Left < 0 && b.Left < 0)
            {
                leaf = new Block(block.A, block.B, block.MaxShared, noCollision);
                leftSlot = a.Start;
                rightSlot = block.A == block.B ? leftSlot + 1 : b.Start;
                inLeaf = true;
            }
            else if (block.A == block.B)
            {
                // Unordered pairs exactly once, excluding the diagonal.
                Push(a.Right, a.Right);
                Push(a.Left, a.Right);
                Push(a.Left, a.Left);
            }
            else if (a.Left >= 0 && (b.Left < 0 || a.End - a.Start >= b.End - b.Start))
            {
                Push(a.Right, block.B);
                Push(a.Left, block.B);
            }
            else
            {
                Push(block.A, b.Right);
                Push(block.A, b.Left);
            }

            void Push(int left, int right) => frontier.Push(new Block(left, right, block.MaxShared, noCollision));
        }

        private bool NextLeaf(out Pair pair, CancellationToken token)
        {
            pair = default;
            var a = nodes[leaf.A];
            var b = nodes[leaf.B];
            if (a.Live == 0 || b.Live == 0) return false;
            for (; leftSlot < a.End; ++leftSlot, rightSlot = leaf.A == leaf.B ? leftSlot + 1 : b.Start)
            {
                var ai = order[leftSlot];
                if (ai >= 0 && excluded[ai]) continue;
                while (rightSlot < b.End)
                {
                    token.ThrowIfCancellationRequested();
                    var bi = order[rightSlot++];
                    if (bi >= 0 && excluded[bi]) continue;
                    var ma = Slot(ai) * wordCount;
                    var mb = Slot(bi) * wordCount;
                    var common = 0;
                    for (var i = 0; i < wordCount; ++i)
                    {
                        var ua = coverage[ma + i];
                        var ub = coverage[mb + i];
                        if ((requiredMask[i] & ~(ua | ub)) != 0) { common = -1; break; }
                        common += Pop(ua & ub);
                    }
                    if (common < 0 || common > shared) continue;
                    if (!leaf.NoCollision && WitnessOverlap(ai, bi)) continue;
                    if (common < shared) { nextShared = Math.Max(nextShared, common); continue; }
                    if (!leaf.NoCollision && Collides(ai, bi)) continue;
                    pair = new Pair(Result(ai), Result(bi), common);
                    return true;
                }
            }
            return false;
        }

        private int Slot(int index) => index < 0 ? sites.Count : index;
        private Vector3 Position(int index) => index < 0 ? fixedPosition : origins[sites[index].Origin].Up * radius;

        private Candidate Result(int index)
        {
            if (index < 0) return fixedCandidate;
            var s = sites[index];
            return new Candidate(index, origins[s.Origin].Up, Yaws[s.Yaw].Degrees, s.Bindings);
        }

        private bool WitnessOverlap(int a, int b)
        {
            var ma = Slot(a) * witnessWords;
            var mb = Slot(b) * witnessWords;
            for (var i = 0; i < witnessWords; ++i)
                if ((witnesses[ma + i] & witnesses[mb + i]) != 0) return true;
            return false;
        }

        private bool Collides(int a, int b)
        {
            var sa = a < 0 ? fixedShape : shape;
            var sb = b < 0 ? fixedShape : shape;
            var pa = Position(a);
            var pb = Position(b);
            var reach = Math.Max(sa.PreviewReach + sb.BodyReach, sb.PreviewReach + sa.BodyReach) + CollisionInset;
            if (Vector3.DistanceSquared(pa, pb) > reach * reach) return false;
            ++PairTests;
            CacheBoxes(a, pa, sa, leftBoxes, ref leftCached);
            CacheBoxes(b, pb, sb, rightBoxes, ref rightCached);
            for (var i = 0; i < sa.Boxes.Length; ++i)
                for (var j = 0; j < sb.Boxes.Length; ++j)
                {
                    var p = sa.Boxes[i].Role;
                    var q = sb.Boxes[j].Role;
                    if (((p & PreviewRole) != 0 && (q & BodyRole) != 0 || (p & BodyRole) != 0 && (q & PreviewRole) != 0)
                        && leftBoxes[i].Overlaps(rightBoxes[j])) return true;
                }
            return false;
        }

        private void CacheBoxes(int i, Vector3 point, ShapeSet set, WorldBox[] world, ref int cached)
        {
            if (cached == i) return;
            var transform = i < 0 ? fixedFrame : origins[sites[i].Origin].North.Turn(Yaws[sites[i].Yaw]);
            for (var j = 0; j < set.Boxes.Length; ++j) world[j] = new WorldBox(point, transform, set.Boxes[j]);
            cached = i;
        }

        private static bool Separated(in Node a, in Node b, ShapeSet sa, ShapeSet sb)
        {
            if (!(sa.PreviewReach > 0f && sb.BodyReach > 0f || sb.PreviewReach > 0f && sa.BodyReach > 0f)) return true;
            var delta = Vector3.Max(Vector3.Zero, Vector3.Max(a.Min - b.Max, b.Min - a.Max));
            var reach = Math.Max(sa.PreviewReach + sb.BodyReach, sb.PreviewReach + sa.BodyReach) + CollisionInset;
            return delta.LengthSquared() > reach * reach;
        }

        private void BuildBuckets(int largest, CancellationToken token)
        {
            var offset = new int[largest + 2];
            for (var i = 0; i < sites.Count; ++i)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                ++offset[sites[i].Bindings + 1];
            }
            for (var i = 1; i < offset.Length; ++i) offset[i] += offset[i - 1];
            var cursors = (int[])offset.Clone();
            for (var i = 0; i < sites.Count; ++i)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                order[cursors[sites[i].Bindings]++] = i;
            }
            var temp = new int[sites.Count];
            var hist = new int[256];
            for (var i = 1; i <= largest; ++i)
            {
                token.ThrowIfCancellationRequested();
                var lo = offset[i];
                var hi = offset[i + 1];
                if (lo == hi) continue;
                // Stable radix sort. Use Morton order within equal witness
                // signatures; grouping common points upward lets a single
                // proof discard much larger Cartesian blocks.
                var src = order;
                var dst = temp;
                if (hi - lo > LeafSize)
                    for (var digit = 0; digit < 4 + witnessWords * 8; ++digit)
                    {
                        var witnessWord = (digit - 4) / 8;
                        var shift = (digit & 7) * 8;
                        if (digit >= 4) shift = ((digit - 4) & 7) * 8;
                        Array.Clear(hist, 0, hist.Length);
                        for (var j = lo; j < hi; ++j)
                        {
                            if ((j & 4095) == 0) token.ThrowIfCancellationRequested();
                            ++hist[Digit(src[j])];
                        }
                        if (hist[Digit(src[lo])] == hi - lo) continue;
                        var pos = lo;
                        for (var d = 0; d < hist.Length; ++d) { var n = hist[d]; hist[d] = pos; pos += n; }
                        for (var j = lo; j < hi; ++j)
                        {
                            if ((j & 4095) == 0) token.ThrowIfCancellationRequested();
                            var value = src[j];
                            dst[hist[Digit(value)]++] = value;
                        }
                        (src, dst) = (dst, src);

                        int Digit(int site) => (int)(digit < 4 ? sites[site].Key >> shift
                            : witnesses[site * witnessWords + witnessWord] >> shift) & 255;
                    }
                if (src != order)
                    for (var j = lo; j < hi; ++j)
                    {
                        if ((j & 4095) == 0) token.ThrowIfCancellationRequested();
                        order[j] = src[j];
                    }
                bucket[i] = MakeNode(lo, hi, -1, token);
            }
        }

        private int MakeNode(int lo, int hi, int parent, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var id = nodes.Count;
            nodes.Add(default);
            var m = summaries.Count;
            for (var i = 0; i < stride; ++i) summaries.Add(0);
            var n = new Node { Start = lo, End = hi, Parent = parent, Live = hi - lo, Left = -1, Right = -1 };
            if (hi - lo > LeafSize)
            {
                var mid = lo + (hi - lo) / 2;
                n.Left = MakeNode(lo, mid, id, token);
                n.Right = MakeNode(mid, hi, id, token);
                n.Min = Vector3.Min(nodes[n.Left].Min, nodes[n.Right].Min);
                n.Max = Vector3.Max(nodes[n.Left].Max, nodes[n.Right].Max);
                var a = n.Left * stride;
                var b = n.Right * stride;
                for (var i = 0; i < stride; ++i)
                    summaries[m + i] = i < wordCount ? summaries[a + i] | summaries[b + i] : summaries[a + i] & summaries[b + i];
            }
            else
            {
                n.Min = n.Max = Position(order[lo]);
                for (var i = wordCount; i < stride; ++i) summaries[m + i] = ulong.MaxValue;
                for (var j = lo; j < hi; ++j)
                {
                    var site = order[j];
                    if (site >= 0) leaves[site] = id;
                    var p = Position(site);
                    n.Min = Vector3.Min(n.Min, p);
                    n.Max = Vector3.Max(n.Max, p);
                    var slot = Slot(site);
                    for (var i = 0; i < wordCount; ++i)
                    {
                        var mask = coverage[slot * wordCount + i];
                        summaries[m + i] |= mask;
                        summaries[m + wordCount + i] &= mask;
                    }
                    for (var i = 0; i < witnessWords; ++i) summaries[m + 2 * wordCount + i] &= witnesses[slot * witnessWords + i];
                }
            }
            nodes[id] = n;
            return id;
        }

        private void Generate(List<TargetPoint> points, Vector3 aim, CancellationToken token)
        {
            var basis = Frame.NorthAt(aim);
            // Keep the grid tangent even for the tiny off-pole LookRotation fallback.
            var right = Vector3.Normalize(Vector3.Cross(aim, basis.Z));
            var forward = Vector3.Cross(right, aim);
            var charts = new[]
            {
                new Chart(aim, right, forward, 2, 3, 4, 5), new Chart(-aim, -right, forward, 3, 2, 4, 5),
                new Chart(right, -aim, forward, 1, 0, 4, 5), new Chart(-right, aim, forward, 0, 1, 4, 5),
                new Chart(forward, right, -aim, 2, 3, 1, 0), new Chart(-forward, right, aim, 2, 3, 0, 1)
            };
            var grid = new bool[GridWidth * GridWidth];
            var mask = new ulong[wordCount];
            var proof = new ulong[witnessWords];
            var near = new Near[points.Count];
            var facePoints = new List<int>(points.Count);
            for (var face = 0; face < charts.Length; ++face)
            {
                var chart = charts[face];
                Array.Clear(grid, 0, grid.Length);
                facePoints.Clear();
                var loX = HalfGrid + 1;
                var loZ = HalfGrid + 1;
                var hiX = -HalfGrid - 1;
                var hiZ = -HalfGrid - 1;
                for (var i = 0; i < points.Count; ++i)
                {
                    token.ThrowIfCancellationRequested();
                    if (!chart.SupportFor(points[i].At200, out var l, out var r, out var b, out var f)) continue;
                    facePoints.Add(i);
                    loX = Math.Min(loX, l); hiX = Math.Max(hiX, r);
                    loZ = Math.Min(loZ, b); hiZ = Math.Max(hiZ, f);
                    for (var x = l; x <= r; ++x)
                    {
                        token.ThrowIfCancellationRequested();
                        var first = GridIndex(x, b);
                        for (var k = 0; k <= f - b; ++k) grid[first + k] = true;
                    }
                }
                for (var x = loX; x <= hiX; ++x)
                {
                    token.ThrowIfCancellationRequested();
                    for (var z = loZ; z <= hiZ; ++z)
                    {
                        if (!grid[GridIndex(x, z)] || !chart.Owns(face, x, z)) continue;
                        token.ThrowIfCancellationRequested();
                        var up = Vector3.Normalize(Sphere * chart.Up + (x * GridStep) * chart.Right + (z * GridStep) * chart.Forward);
                        var atNative = up * radius;
                        var at200 = Vector3.Normalize(atNative) * Sphere;
                        var north = Frame.NorthAt(atNative);
                        var n = 0;
                        for (var p = 0; p < facePoints.Count; ++p)
                        {
                            if ((p & 255) == 255) token.ThrowIfCancellationRequested();
                            var i = facePoints[p];
                            var ore = points[i];
                            var d = ore.At200 - at200;
                            var length = d.LengthSquared();
                            if (length > Support * Support) continue;
                            near[n++] = new Near(i, ore.Bit, Vector3.Dot(d, north.X), Vector3.Dot(d, north.Z), length,
                                witnessWords == 0 ? default : north.Local(ore.Low - atNative),
                                witnessWords == 0 ? default : north.Local(ore.High - atNative));
                        }
                        if (n == 0) continue;
                        var heading = MathF.Atan2(Vector3.Dot(north.Z, chart.Right), Vector3.Dot(north.Z, chart.Forward)) * (180f / MathF.PI);
                        var baseKey = ((uint)face << 29) | Spread(x + HalfGrid) | (Spread(z + HalfGrid) << 1);
                        var origin = origins.Count;
                        var previousCount = sites.Count;
                        for (var y = 0; y < Yaws.Length; ++y)
                        {
                            if ((y & 15) == 0) token.ThrowIfCancellationRequested();
                            var yaw = Yaws[y];
                            if (mask.Length != 0) Array.Clear(mask, 0, mask.Length);
                            if (proof.Length != 0) Array.Clear(proof, 0, proof.Length);
                            var bindings = 0;
                            for (var j = 0; j < n; ++j)
                            {
                                if ((j & 255) == 255) token.ThrowIfCancellationRequested();
                                var ore = near[j];
                                var dz = ore.X * yaw.Sin + ore.Z * yaw.Cos;
                                // |d + 10*forward|² = |d|² + 20*d·forward + 100.
                                if (MathF.Abs(dz + 10f) > 7.75f + OreMargin ||
                                    ore.Length + 20f * dz > (10f + OreMargin) * (10f + OreMargin) - 100f ||
                                    MathF.Abs(ore.X * yaw.Cos - ore.Z * yaw.Sin) > 6.25f + OreMargin) continue;
                                if (Set(mask, ore.Bit)) ++bindings;
                                if (witnessWords == 0) continue;
                                if (shape.ContainsShared(WitnessLocal(ore.Low, yaw))) Set(proof, 2 * ore.Sample);
                                if (shape.ContainsShared(WitnessLocal(ore.High, yaw))) Set(proof, 2 * ore.Sample + 1);
                            }
                            if (bindings == 0) continue;
                            var azimuth = (int)(Wrap(heading + yaw.Degrees) / 2f);
                            sites.Add(new Site(origin, (byte)y, bindings, baseKey | (Spread(azimuth) << 2)));
                            coverage.AddRange(mask);
                            witnesses.AddRange(proof);
                        }
                        if (sites.Count != previousCount) origins.Add(new Origin(up, north));
                    }
                }
            }
        }
    }

    private readonly struct TargetPoint
    {
        internal readonly Vector3 At200, Low, High;
        internal readonly int Bit;
        internal TargetPoint(Vector3 point, Vector3 low, Vector3 high, int bit)
        { At200 = point; Low = low; High = high; Bit = bit; }
    }

    private readonly struct Near
    {
        internal readonly int Sample, Bit;
        internal readonly float X, Z, Length;
        internal readonly Vector3 Low, High;
        internal Near(int sample, int bit, float x, float z, float length, Vector3 low, Vector3 high)
        { Sample = sample; Bit = bit; X = x; Z = z; Length = length; Low = low; High = high; }
    }

    private readonly struct Origin
    {
        internal readonly Vector3 Up;
        internal readonly Frame North;
        internal Origin(Vector3 up, Frame north) { Up = up; North = north; }
    }

    private readonly struct Site
    {
        internal readonly int Origin, Bindings;
        internal readonly uint Key;
        internal readonly byte Yaw;
        internal Site(int origin, byte yaw, int bindings, uint key)
        { Origin = origin; Yaw = yaw; Bindings = bindings; Key = key; }
    }

    private struct Node
    {
        internal int Start, End, Left, Right, Parent, Live;
        internal Vector3 Min, Max;
    }

    private readonly struct Block
    {
        internal readonly int A, B, MaxShared;
        internal readonly bool NoCollision;
        internal Block(int a, int b, int maxShared, bool noCollision)
        { A = a; B = b; MaxShared = maxShared; NoCollision = noCollision; }
    }

    private readonly struct Chart
    {
        internal readonly Vector3 Up, Right, Forward;
        private readonly int left, right, back, front;
        internal Chart(Vector3 up, Vector3 x, Vector3 z, int rightFace, int leftFace, int frontFace, int backFace)
        { Up = up; Right = x; Forward = z; right = rightFace; left = leftFace; front = frontFace; back = backFace; }

        internal bool Owns(int face, int x, int z) =>
            !(x == -HalfGrid && left < face || x == HalfGrid && right < face ||
              z == -HalfGrid && back < face || z == HalfGrid && front < face);

        internal bool SupportFor(Vector3 ore, out int l, out int r, out int b, out int f)
        {
            // On its dominant cube face the denominator of gnomonic projection
            // is >= 1/sqrt(3). The support ball expands every dot product by at
            // most its chord radius. Choose endpoints by sign and round outward.
            const float faceFloor = 0.57734f;
            const float reach = Support + OreMargin;
            var d = Vector3.Dot(ore, Up) / Sphere;
            var high = d + reach / Sphere;
            l = r = b = f = 0;
            if (high < faceFloor) return false;
            var low = MathF.Max(faceFloor, d - reach / Sphere);
            Bounds(Vector3.Dot(ore, Right), low, high, out l, out r);
            Bounds(Vector3.Dot(ore, Forward), low, high, out b, out f);
            l = Math.Max(l, -HalfGrid); r = Math.Min(r, HalfGrid);
            b = Math.Max(b, -HalfGrid); f = Math.Min(f, HalfGrid);
            return l <= r && b <= f;

            static void Bounds(float center, float low, float high, out int lo, out int hi)
            {
                var min = center - reach;
                var max = center + reach;
                lo = (int)MathF.Floor(min / (min < 0f ? low : high) / GridStep);
                hi = (int)MathF.Ceiling(max / (max > 0f ? low : high) / GridStep);
            }
        }
    }

    private readonly struct YawSample
    {
        internal readonly float Degrees, Sin, Cos;
        internal YawSample(float angle)
        {
            Degrees = Wrap(angle);
            var rad = Degrees * (MathF.PI / 180f);
            Sin = MathF.Sin(rad);
            Cos = MathF.Cos(rad);
        }
    }

    private static YawSample[] MakeYaws()
    {
        var result = new YawSample[4 * YawsPerCardinal];
        for (var c = 0; c < 4; ++c)
        for (var k = -FineTicks; k <= FineTicks; ++k)
            result[c * YawsPerCardinal + k + FineTicks] = new YawSample(90f * c + k * YawStep);
        return result;
    }

    private readonly struct Frame
    {
        internal readonly Vector3 X, Y, Z;
        internal Frame(Vector3 x, Vector3 y, Vector3 z) { X = x; Y = y; Z = z; }
        internal Vector3 World(Vector3 p) => X * p.X + Y * p.Y + Z * p.Z;
        internal Vector3 Local(Vector3 p) => new(Vector3.Dot(p, X), Vector3.Dot(p, Y), Vector3.Dot(p, Z));
        internal Frame Turn(in YawSample yaw) => new(X * yaw.Cos - Z * yaw.Sin, Y, X * yaw.Sin + Z * yaw.Cos);
        internal static Frame FromRotation(Quaternion q) => new(Vector3.Transform(Vector3.UnitX, q),
            Vector3.Transform(Vector3.UnitY, q), Vector3.Transform(Vector3.UnitZ, q));

        internal static Frame NorthAt(Vector3 position)
        {
            var up = Vector3.Normalize(position);
            var east = Vector3.Cross(up, Vector3.UnitY);
            // Unity's Vector3.normalized zeroes a vector of magnitude <= 1e-5;
            // Maths.SphericalRotation consequently uses signed Z at the poles.
            var forward = east.LengthSquared() > 1e-10f
                ? Vector3.Normalize(Vector3.Cross(Vector3.Normalize(east), up)) : Vector3.UnitZ * (up.Y < 0f ? -1f : 1f);
            var x = Vector3.Normalize(Vector3.Cross(up, forward));
            return new Frame(x, Vector3.Cross(forward, x), forward);
        }
    }

    private static Vector3 WitnessLocal(Vector3 p, in YawSample yaw) =>
        new(p.X * yaw.Cos - p.Z * yaw.Sin, p.Y, p.X * yaw.Sin + p.Z * yaw.Cos);

    private const byte PreviewRole = 1, BodyRole = 2, BothRoles = PreviewRole | BodyRole;

    private sealed class ShapeSet
    {
        internal readonly Shape[] Boxes;
        internal readonly bool HasShared;
        internal readonly float PreviewReach, BodyReach;

        internal ShapeSet(ReadOnlySpan<LocalBox> preview, ReadOnlySpan<LocalBox> body)
        {
            var boxes = new List<Shape>(preview.Length + body.Length);
            Add(preview, PreviewRole);
            Add(body, BodyRole);
            boxes.Sort((a, b) => b.Role.CompareTo(a.Role));
            Boxes = boxes.ToArray();
            foreach (var box in Boxes)
            {
                HasShared |= box.Role == BothRoles;
                var reach = box.Center.Length() + box.Extent.Length();
                if ((box.Role & PreviewRole) != 0) PreviewReach = Math.Max(PreviewReach, reach);
                if ((box.Role & BodyRole) != 0) BodyReach = Math.Max(BodyReach, reach);
            }

            void Add(ReadOnlySpan<LocalBox> source, byte role)
            {
                foreach (var raw in source)
                {
                    var extent = raw.Extent - new Vector3(CollisionInset);
                    if (!(extent.X > 0f && extent.Y > 0f && extent.Z > 0f) || !Finite(extent) ||
                        !Finite(raw.Center) || !TryUnit(raw.Rotation, out var rotation)) continue;
                    var match = -1;
                    for (var i = 0; i < boxes.Count; ++i)
                    {
                        var box = boxes[i];
                        if (box.Center == raw.Center && box.Extent == extent && box.Rotation == rotation) { match = i; break; }
                    }
                    if (match < 0) boxes.Add(new Shape(raw.Center, extent, rotation, role));
                    else boxes[match] = new Shape(raw.Center, extent, rotation, (byte)(boxes[match].Role | role));
                }
            }
        }

        internal bool ContainsShared(Vector3 p)
        {
            foreach (var box in Boxes)
            {
                if (box.Role != BothRoles) break;
                var d = p - box.Center;
                var local = box.Identity ? d : box.Axes.Local(d);
                if (MathF.Abs(local.X) < box.Extent.X && MathF.Abs(local.Y) < box.Extent.Y && MathF.Abs(local.Z) < box.Extent.Z) return true;
            }
            return false;
        }
    }

    private readonly struct Shape
    {
        internal readonly Vector3 Center, Extent;
        internal readonly Quaternion Rotation;
        internal readonly Frame Axes;
        internal readonly byte Role;
        internal readonly bool Identity;
        internal Shape(Vector3 center, Vector3 extent, Quaternion rotation, byte role)
        {
            Center = center; Extent = extent; Rotation = rotation; Role = role;
            Identity = rotation.X == 0f && rotation.Y == 0f && rotation.Z == 0f;
            Axes = Frame.FromRotation(rotation);
        }
    }

    private readonly struct WorldBox
    {
        private readonly Vector3 center, extent, broad;
        private readonly Frame frame;

        internal WorldBox(Vector3 point, in Frame transform, in Shape box)
        {
            center = point + transform.World(box.Center);
            frame = box.Identity ? transform : new Frame(transform.World(box.Axes.X), transform.World(box.Axes.Y), transform.World(box.Axes.Z));
            extent = box.Extent;
            broad = Vector3.Abs(frame.X) * extent.X + Vector3.Abs(frame.Y) * extent.Y + Vector3.Abs(frame.Z) * extent.Z;
        }

        internal bool Overlaps(in WorldBox other)
        {
            var d = other.center - center;
            var wide = broad + other.broad;
            if (MathF.Abs(d.X) >= wide.X || MathF.Abs(d.Y) >= wide.Y || MathF.Abs(d.Z) >= wide.Z) return false;
            // Face normals and double-precision edge crosses of inward-biased
            // boxes; keep nearly parallel axes unless the cross is exactly zero.
            for (var i = 0; i < 3; ++i)
            {
                var j = i == 2 ? 0 : i + 1;
                var k = j == 2 ? 0 : j + 1;
                if (Apart(Axis(j), Axis(k), d, other) || Apart(other.Axis(j), other.Axis(k), d, other)) return false;
                for (var e = 0; e < 3; ++e)
                    if (Apart(Axis(i), other.Axis(e), d, other)) return false;
            }
            return true;
        }

        private Vector3 Axis(int i) => i == 0 ? frame.X : i == 1 ? frame.Y : frame.Z;

        private bool Apart(Vector3 a, Vector3 b, Vector3 d, in WorldBox other)
        {
            var x = (double)a.Y * b.Z - (double)a.Z * b.Y;
            var y = (double)a.Z * b.X - (double)a.X * b.Z;
            var z = (double)a.X * b.Y - (double)a.Y * b.X;
            if (x == 0d && y == 0d && z == 0d) return false;
            return DotAbs(d, x, y, z) >= OnAxis(x, y, z) + other.OnAxis(x, y, z);
        }

        private double OnAxis(double x, double y, double z) => DotAbs(frame.X, x, y, z) * extent.X
            + DotAbs(frame.Y, x, y, z) * extent.Y + DotAbs(frame.Z, x, y, z) * extent.Z;

        private static double DotAbs(Vector3 v, double x, double y, double z) => Math.Abs(v.X * x + v.Y * y + v.Z * z);
    }

    private static int GridIndex(int x, int z) => (x + HalfGrid) * GridWidth + z + HalfGrid;
    private static int Words(int n) => (n >> 6) + ((n & 63) == 0 ? 0 : 1);
    private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
    private static bool Finite(Vector3 v) => Finite(v.X) && Finite(v.Y) && Finite(v.Z);
    private static bool TryUnit(Vector3 v, out Vector3 unit)
    {
        var len = v.LengthSquared();
        if (!(len > 0f) || !Finite(len)) { unit = default; return false; }
        unit = Vector3.Normalize(v);
        return true;
    }
    private static bool TryUnit(Quaternion q, out Quaternion unit)
    {
        var len = q.LengthSquared();
        if (!(len > 0f) || !Finite(len)) { unit = default; return false; }
        unit = Quaternion.Normalize(q);
        return true;
    }
    private static float Wrap(float angle) => angle - 360f * MathF.Floor(angle / 360f);
    private static bool Set(ulong[] mask, int index)
    {
        var bit = 1UL << (index & 63);
        ref var word = ref mask[index >> 6];
        if ((word & bit) != 0) return false;
        word |= bit;
        return true;
    }
    private static int Pop(ulong value)
    {
        // SWAR popcount; the game targets netstandard2.1, not BitOperations.
        value -= (value >> 1) & 0x5555555555555555UL;
        value = (value & 0x3333333333333333UL) + ((value >> 2) & 0x3333333333333333UL);
        value = (value + (value >> 4)) & 0x0F0F0F0F0F0F0F0FUL;
        return (int)(unchecked(value * 0x0101010101010101UL) >> 56);
    }
    private static uint Spread(int value)
    {
        var bits = (uint)value & 0x3ff;
        bits = (bits | (bits << 16)) & 0x030000ff;
        bits = (bits | (bits << 8)) & 0x0300f00f;
        bits = (bits | (bits << 4)) & 0x030c30c3;
        return (bits | (bits << 2)) & 0x09249249;
    }
}
