using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace BlueprintPlus.BulkRemoval
{
    /// <summary>
    /// Pure, deterministic removal closure planner.
    ///
    /// Root eligibility (dismantle filters, reach, coverage) is the caller's
    /// job and is deliberately NOT re-applied here: everything handed in as a
    /// root is accepted. Dependencies added by the closure are never filtered
    /// by root policy; they only have to be live objects of the right kind.
    ///
    /// Ctrl+X (BlueprintSelection): the roots are the committed blueprint
    /// selection (entities/prebuilds/vegetation are handled by the caller).
    /// Only DIRECT attachments that would dangle are added: inserters and
    /// addon devices linked from a root. Adjacent belts are never swallowed.
    ///
    /// F3 (DragRemove): the legacy multi-hop logistics closure, expressed as a
    /// worklist fixed point so newly added belts are expanded too.
    /// </summary>
    public static class RemovalPlanner
    {
        /// <summary>Above this node count the per-node classification runs in parallel.</summary>
        public const int ParallelThreshold = 2048;

        public static RemovalPlan Plan(RemovalSnapshot snapshot, RemovalMode mode, IEnumerable<int> roots)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));

            var rootSet = new HashSet<int>();
            if (roots != null)
            {
                foreach (int id in roots)
                {
                    if (id == 0 || rootSet.Contains(id)) continue;
                    if (snapshot.TryGet(id, out _)) rootSet.Add(id);
                }
            }

            var rootList = new List<int>(rootSet);
            rootList.Sort();
            var missingRoots = new List<int>();
            if (roots != null)
            {
                var seen = new HashSet<int>();
                foreach (int id in roots)
                {
                    if (id == 0 || !seen.Add(id)) continue;
                    if (!rootSet.Contains(id)) missingRoots.Add(id);
                }
                missingRoots.Sort();
            }

            RemovalNode[] ordered = snapshot.OrderedNodes;
            int n = ordered.Length;
            var indexById = new Dictionary<int, int>(n);
            for (int i = 0; i < n; i++) indexById[ordered[i].ObjId] = i;

            // Per-node predicates used by the F3 fixed point. They only depend on
            // the frozen snapshot and the accepted root set, so they are computed
            // up-front: serially for small inputs, in parallel for large ones.
            // Both paths compute the same values and the result is only consumed
            // through deterministic lookups, so the plan is identical either way.
            var connectsNonLogistics = new bool[n];
            var externalNonLogistics = new bool[n];

            if (mode == RemovalMode.DragRemove && n > 0)
            {
                if (n >= ParallelThreshold)
                {
                    Parallel.For(0, n, i => ClassifyNode(ordered[i], indexById, ordered, rootSet, connectsNonLogistics, externalNonLogistics));
                }
                else
                {
                    for (int i = 0; i < n; i++) ClassifyNode(ordered[i], indexById, ordered, rootSet, connectsNonLogistics, externalNonLogistics);
                }
            }

            var accepted = new HashSet<int>(rootSet);
            var queue = new Queue<int>();
            foreach (int id in rootList) queue.Enqueue(id);
            var added = new List<int>();

            if (mode == RemovalMode.BlueprintSelection)
            {
                // Minimal closure: expand the roots only. Direct inserters and
                // addon devices attached to a root are added; nothing else is.
                while (queue.Count > 0)
                {
                    int id = queue.Dequeue();
                    if (!snapshot.TryGet(id, out RemovalNode node)) continue;
                    int[] links = node.Links;
                    for (int port = 0; port < links.Length && port < RemovalNode.PortCount; port++)
                    {
                        int linkedId = links[port];
                        if (linkedId == 0 || accepted.Contains(linkedId)) continue;
                        if (!snapshot.TryGet(linkedId, out RemovalNode linked)) continue;
                        if (!linked.IsBelt && (linked.IsInserter || linked.IsAttachment))
                        {
                            accepted.Add(linkedId);
                            added.Add(linkedId);
                        }
                    }
                }
            }
            else
            {
                // F3 fixed point: every newly accepted belt goes back on the
                // worklist, so its sorter links and its qualifying neighbour
                // belts are expanded in turn (the old one-round expansion missed
                // those).
                while (queue.Count > 0)
                {
                    int id = queue.Dequeue();
                    if (!snapshot.TryGet(id, out RemovalNode node)) continue;
                    if (node.IsInserter) continue;
                    if (node.IsBelt)
                    {
                        int idx = indexById[id];
                        if (connectsNonLogistics[idx])
                        {
                            // The belt touches a non-logistics object: all of its
                            // belt/inserter neighbours belong to the cascade.
                            for (int port = 0; port < node.Links.Length && port < RemovalNode.PortCount; port++)
                            {
                                int linkedId = node.Links[port];
                                if (TryAddLogistics(snapshot, accepted, queue, added, linkedId)) { }
                            }
                        }
                        // Adjacent belts: only when the neighbour belt itself
                        // touches a non-logistics object that is not selected.
                        for (int port = 0; port < 4 && port < node.Links.Length; port++)
                        {
                            int linkedId = node.Links[port];
                            if (linkedId == 0 || accepted.Contains(linkedId)) continue;
                            if (!snapshot.TryGet(linkedId, out RemovalNode adjacent) || !adjacent.IsBelt) continue;
                            if (!indexById.TryGetValue(linkedId, out int adjacentIdx)) continue;
                            if (!externalNonLogistics[adjacentIdx]) continue;
                            accepted.Add(linkedId);
                            added.Add(linkedId);
                            queue.Enqueue(linkedId);
                        }
                        continue;
                    }
                    if (node.IsBeltAddon) continue; // mirrors the old addonType==Belt skip
                    // Non-belt facilities / storage / etc.: all linked belts and
                    // inserters are dependencies.
                    for (int port = 0; port < node.Links.Length && port < RemovalNode.PortCount; port++)
                    {
                        int linkedId = node.Links[port];
                        TryAddLogistics(snapshot, accepted, queue, added, linkedId);
                    }
                }
            }

            var planned = new List<int>(accepted.Count);
            foreach (int id in accepted)
            {
                if (snapshot.TryGet(id, out RemovalNode node)) planned.Add(id);
            }
            planned.Sort((a, b) => CompareOrder(snapshot, a, b));

            var dependencies = new List<int>();
            foreach (int id in planned)
            {
                if (!rootSet.Contains(id)) dependencies.Add(id);
            }

            return new RemovalPlan
            {
                Mode = mode,
                RootIds = rootList.ToArray(),
                PlannedIds = planned.ToArray(),
                DependencyIds = dependencies.ToArray(),
                MissingRootIds = missingRoots.ToArray()
            };
        }

        private static void ClassifyNode(RemovalNode node, Dictionary<int, int> indexById, RemovalNode[] ordered, HashSet<int> rootSet,
            bool[] connectsNonLogistics, bool[] externalNonLogistics)
        {
            if (node == null || !node.IsBelt) return;
            int idx = indexById[node.ObjId];
            for (int port = 0; port < 2 && port < node.Links.Length; port++)
            {
                int linkedId = node.Links[port];
                if (linkedId == 0) continue;
                if (!indexById.TryGetValue(linkedId, out int otherIdx)) continue;
                RemovalNode other = ordered[otherIdx];
                if (!other.IsLogistics)
                {
                    connectsNonLogistics[idx] = true;
                    break;
                }
            }
            for (int port = 0; port < 2 && port < node.Links.Length; port++)
            {
                int linkedId = node.Links[port];
                if (linkedId == 0 || rootSet.Contains(linkedId)) continue;
                if (!indexById.TryGetValue(linkedId, out int otherIdx)) continue;
                if (!ordered[otherIdx].IsLogistics)
                {
                    externalNonLogistics[idx] = true;
                    break;
                }
            }
        }

        private static bool TryAddLogistics(RemovalSnapshot snapshot, HashSet<int> accepted, Queue<int> queue, List<int> added, int linkedId)
        {
            if (linkedId == 0 || accepted.Contains(linkedId)) return false;
            if (!snapshot.TryGet(linkedId, out RemovalNode linked)) return false;
            if (!linked.IsLogistics) return false;
            accepted.Add(linkedId);
            added.Add(linkedId);
            queue.Enqueue(linkedId);
            return true;
        }

        /// <summary>
        /// Deterministic deletion order: inserters first, then attached addon
        /// devices, then belts, then everything else. Within a class, ascending
        /// ObjId (negative prebuild ids come first). Deleting dependents before
        /// their hosts avoids leaving dangling links behind mid-batch.
        /// </summary>
        public static int OrderPriority(RemovalNode node)
        {
            if (node.IsInserter) return 0;
            if (node.IsBelt) return 2;
            if (node.IsAttachment) return 1;
            return 3;
        }

        private static int CompareOrder(RemovalSnapshot snapshot, int a, int b)
        {
            snapshot.TryGet(a, out RemovalNode na);
            snapshot.TryGet(b, out RemovalNode nb);
            int pa = OrderPriority(na);
            int pb = OrderPriority(nb);
            if (pa != pb) return pa.CompareTo(pb);
            return a.CompareTo(b);
        }
    }
}
