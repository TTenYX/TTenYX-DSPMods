using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlueprintPlus.BulkRemoval
{
    /// <summary>
    /// Main-thread adapter that freezes the live factory objects needed by the
    /// pure planner into immutable DTOs. Never touches private game members:
    /// only public pools, ReadObjectConn and GetPrefabDesc are used.
    /// </summary>
    public static class RemovalSnapshotBuilder
    {
        public static bool TryReadNode(PlanetFactory factory, BuildTool tool, int objId, out RemovalNode node)
        {
            node = null;
            if (factory == null || tool == null || objId == 0) return false;

            PrefabDesc desc;
            try
            {
                desc = tool.GetPrefabDesc(objId);
            }
            catch (Exception)
            {
                return false;
            }
            if (desc == null) return false;

            var n = new RemovalNode
            {
                ObjId = objId,
                ProtoId = 0,
                ModelIndex = 0,
                IsEntity = objId > 0,
                IsBelt = desc.isBelt,
                IsInserter = desc.isInserter,
                IsStation = desc.isStation,
                IsBeltAddon = desc.addonType == EAddonType.Belt,
                IsAttachment = desc.isInserter || desc.addonType != EAddonType.None || desc.isPiler || desc.isMonitor || desc.isSpraycoster,
                Links = new int[RemovalNode.PortCount],
                SlotCount = RemovalNode.PortCount
            };
            try
            {
                // Mirrors the legacy chain-reaction pre-selection: it walked
                // exactly prefabDesc.slotPoses.Length slots (clamped to the 16
                // link slots we snapshot).
                if (desc.slotPoses != null)
                    n.SlotCount = desc.slotPoses.Length < RemovalNode.PortCount ? desc.slotPoses.Length : RemovalNode.PortCount;
            }
            catch (Exception) { }

            try
            {
                if (objId > 0)
                {
                    EntityData[] pool = factory.entityPool;
                    if (pool == null || objId >= pool.Length) return false;
                    EntityData e = pool[objId];
                    if (e.id != objId) return false;
                    n.ProtoId = e.protoId;
                    n.ModelIndex = e.modelIndex;
                    n.Pos = e.pos;
                    n.Rot = e.rot;
                }
                else
                {
                    int index = -objId;
                    PrebuildData[] pool = factory.prebuildPool;
                    if (pool == null || index >= pool.Length) return false;
                    PrebuildData p = pool[index];
                    if (p.id != index) return false;
                    n.ProtoId = p.protoId;
                    n.ModelIndex = p.modelIndex;
                    n.Pos = p.pos;
                    n.Rot = p.rot;
                }

                for (int port = 0; port < RemovalNode.PortCount; port++)
                {
                    factory.ReadObjectConn(objId, port, out _, out int otherId, out _);
                    n.Links[port] = otherId;
                }
            }
            catch (Exception)
            {
                return false;
            }

            node = n;
            return true;
        }

        /// <summary>
        /// Freezes the object graph reachable from <paramref name="roots"/>.
        /// Ctrl+X: only the roots' direct links are read (minimal closure).
        /// F3: every non-inserter / non-belt-addon node is expanded along all
        /// 16 ports, giving the planner the complete fixed-point input.
        /// </summary>
        public static RemovalSnapshot CaptureGraph(PlanetFactory factory, BuildTool tool, IEnumerable<int> roots, RemovalMode mode)
        {
            var nodes = new Dictionary<int, RemovalNode>();
            if (factory == null || tool == null || roots == null) return new RemovalSnapshot(nodes.Values);

            var rootSet = new HashSet<int>();
            foreach (int id in roots) if (id != 0) rootSet.Add(id);
            if (rootSet.Count == 0) return new RemovalSnapshot(nodes.Values);

            var queue = new Queue<int>();
            foreach (int id in rootSet) queue.Enqueue(id);

            while (queue.Count > 0)
            {
                int id = queue.Dequeue();
                if (nodes.ContainsKey(id)) continue;
                if (!TryReadNode(factory, tool, id, out RemovalNode node)) continue;
                nodes[id] = node;

                bool expand;
                if (mode == RemovalMode.BlueprintSelection)
                {
                    expand = rootSet.Contains(id);
                }
                else
                {
                    // Roots always expose their direct links (chain-reaction
                    // selection inspects them). Beyond the roots only belts can
                    // ever enter the F3 closure, so only their neighbours are
                    // read: expanding other non-logistics nodes would walk the
                    // whole factory graph for one drag box and they would never
                    // be accepted as dependencies anyway.
                    expand = rootSet.Contains(id) || node.IsBelt;
                }
                if (!expand) continue;

                for (int port = 0; port < node.Links.Length && port < RemovalNode.PortCount; port++)
                {
                    int linkedId = node.Links[port];
                    if (linkedId == 0 || nodes.ContainsKey(linkedId)) continue;
                    queue.Enqueue(linkedId);
                }
            }

            return new RemovalSnapshot(nodes.Values);
        }

        public static RemovalNode ReadNodeOrNull(PlanetFactory factory, BuildTool tool, int objId)
        {
            return TryReadNode(factory, tool, objId, out RemovalNode node) ? node : null;
        }
    }
}
