using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlueprintPlus.BulkRemoval
{
    public enum RemovalMode
    {
        /// <summary>Ctrl+X: committed blueprint selection roots + minimal dangling-attachment closure.</summary>
        BlueprintSelection = 0,
        /// <summary>F3 drag box: root filter plus the legacy multi-hop logistics closure.</summary>
        DragRemove = 1
    }

    public enum RemovalOutcome
    {
        DeletedNow = 0,
        AlreadyGone = 1,
        Excluded = 2,
        Stale = 3,
        Failed = 4
    }

    public enum RemovalPhase
    {
        None = 0,
        Plan = 1,
        Precheck = 2,
        Execute = 3
    }

    /// <summary>
    /// Immutable main-thread identity snapshot of one live factory object
    /// (entity id &gt; 0, prebuild id &lt; 0). Only plain data: safe to hand to
    /// a worker thread for planning.
    /// </summary>
    public sealed class RemovalNode
    {
        public const int PortCount = 16;

        public int ObjId;
        public int ProtoId;
        public int ModelIndex;
        public bool IsEntity;
        public bool IsBelt;
        public bool IsInserter;
        public bool IsStation;
        /// <summary>PrefabDesc.addonType == EAddonType.Belt: belt-attached addon device.</summary>
        public bool IsBeltAddon;
        /// <summary>Direct attachment (inserter or belt/storage addon device) that would dangle when its host goes away.</summary>
        public bool IsAttachment;
        public Vector3 Pos;
        public Quaternion Rot;
        /// <summary>16 slot links, otherObjId per port (0 = none).</summary>
        public int[] Links = new int[PortCount];
        /// <summary>PrefabDesc.slotPoses.Length (clamped to 16); used by chain-reaction selection.</summary>
        public int SlotCount;

        public bool IsLogistics => IsBelt || IsInserter;

        public bool SameIdentity(RemovalNode other)
        {
            if (other == null) return false;
            if (ObjId != other.ObjId || ProtoId != other.ProtoId || ModelIndex != other.ModelIndex) return false;
            if ((Pos - other.Pos).sqrMagnitude > 0.000001f) return false;
            return Mathf.Abs(Quaternion.Dot(Rot, other.Rot)) >= 0.9999f;
        }

        public RemovalNode Clone()
        {
            return new RemovalNode
            {
                ObjId = ObjId,
                ProtoId = ProtoId,
                ModelIndex = ModelIndex,
                IsEntity = IsEntity,
                IsBelt = IsBelt,
                IsInserter = IsInserter,
                IsStation = IsStation,
                IsBeltAddon = IsBeltAddon,
                IsAttachment = IsAttachment,
                Pos = Pos,
                Rot = Rot,
                Links = (int[])Links.Clone(),
                SlotCount = SlotCount
            };
        }
    }

    /// <summary>
    /// Immutable main-thread freeze of the reachable object graph needed by a
    /// removal plan. No live game objects are referenced from here.
    /// </summary>
    public sealed class RemovalSnapshot
    {
        private readonly Dictionary<int, RemovalNode> _nodes;
        private readonly RemovalNode[] _ordered;

        public RemovalSnapshot(IEnumerable<RemovalNode> nodes)
        {
            _nodes = new Dictionary<int, RemovalNode>();
            if (nodes != null)
            {
                foreach (RemovalNode node in nodes)
                {
                    if (node == null || node.ObjId == 0) continue;
                    _nodes[node.ObjId] = node;
                }
            }
            _ordered = new RemovalNode[_nodes.Count];
            _nodes.Values.CopyTo(_ordered, 0);
            Array.Sort(_ordered, (a, b) => a.ObjId.CompareTo(b.ObjId));
        }

        public int Count => _nodes.Count;

        public IReadOnlyDictionary<int, RemovalNode> Nodes => _nodes;

        /// <summary>Nodes sorted by ObjId (deterministic; used by the parallel pre-classification).</summary>
        public RemovalNode[] OrderedNodes => _ordered;

        public bool TryGet(int id, out RemovalNode node)
        {
            return _nodes.TryGetValue(id, out node);
        }
    }

    public sealed class RemovalPlan
    {
        public RemovalMode Mode;
        /// <summary>Accepted root ids (sorted ascending).</summary>
        public int[] RootIds = Array.Empty<int>();
        /// <summary>All planned ids in deterministic execution order (dependencies first).</summary>
        public int[] PlannedIds = Array.Empty<int>();
        /// <summary>Planned ids that are not roots (added by closure).</summary>
        public int[] DependencyIds = Array.Empty<int>();
        /// <summary>Root ids that were not present in the snapshot (ignored).</summary>
        public int[] MissingRootIds = Array.Empty<int>();

        private HashSet<int> _plannedSet;

        public bool Contains(int id)
        {
            if (_plannedSet == null) _plannedSet = new HashSet<int>(PlannedIds);
            return _plannedSet.Contains(id);
        }

        public bool ContainsRoot(int id)
        {
            return Array.IndexOf(RootIds, id) >= 0;
        }
    }
}
