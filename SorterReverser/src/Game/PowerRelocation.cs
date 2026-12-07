using System;
using System.Collections.Generic;
using PowerNetworkStructures;
using UnityEngine;

namespace SorterReverser.Game;

// PowerSystem.OnConsumerAdded in 29151 chooses the first live network with a covering node,
// then adds the consumer to every covering node in that network. OnConsumerRemoving only
// knows the current network ID. Journal membership directly so failure between those writes
// cannot strand a consumer, or reattach it to a different historical network during rollback.
internal sealed class PowerRelocation
{
    private readonly PowerSystem power;
    private readonly PowerNetwork[] networks;
    private readonly PowerConsumerComponent[] consumers;
    private readonly int networkCursor;
    private readonly float planetRadius;
    private readonly PowerConsumerComponent before;
    private readonly PowerConsumerComponent after;
    private readonly Membership[] memberships;
    private bool consumerAttempted;

    internal int ConsumerId => before.id;
    internal PowerConsumerComponent Before => before;
    internal PowerConsumerComponent After => after;

    private PowerRelocation(PowerSystem power, PowerConsumerComponent before, PowerConsumerComponent after,
        Membership[] memberships)
    {
        this.power = power;
        networks = power.netPool;
        consumers = power.consumerPool;
        networkCursor = power.netCursor;
        planetRadius = power.planet.realRadius;
        this.before = before;
        this.after = after;
        this.memberships = memberships;
    }

    internal static bool TryPrepare(PowerSystem power, int consumerId, int sorterId, Vector3 oldPosition,
        Vector3 newPosition, out PowerRelocation? plan, out string reason)
    {
        plan = null;
        reason = "sorter power consumer ownership or plug position is invalid";
        if (!Endpoint.Has(power.consumerPool, consumerId) || consumerId >= power.consumerCursor ||
            power.planet is null || power.netPool is null || power.netCursor <= 0 || power.netCursor > power.netPool.Length)
            return false;

        PowerConsumerComponent before = power.consumerPool[consumerId];
        float newAltitude = newPosition.magnitude;
        float oldAltitude = oldPosition.magnitude;
        float projectedRadius = power.planet.realRadius + 0.2f;
        if (before.id != consumerId || before.entityId != sorterId || before.networkId < 0 ||
            before.networkId >= power.netCursor || !before.plugPos.Equals(oldPosition) ||
            !Finite(before.plugAlt) || Math.Abs(before.plugAlt - oldAltitude) > 0.001f ||
            !Finite(projectedRadius) || projectedRadius < 1f || !Finite(newAltitude) || newAltitude < 1f)
            return false;

        // Keep vanilla's float division/order near the coverage boundary.
        float divisor = newAltitude / projectedRadius;
        Vector3 plug = new Vector3(newPosition.x / divisor, newPosition.y / divisor, newPosition.z / divisor);
        if (!Endpoint.IsFinite(plug)) return false;

        reason = "sorter consumer membership or power node topology is inconsistent";
        int nextNetwork = 0;
        bool foundOldNetwork = false;
        bool foundOldNode = false;
        var memberships = new List<Membership>();
        var distinctLists = new HashSet<List<int>>();
        for (int i = 0; i < power.netCursor; i++)
        {
            PowerNetwork? network = power.netPool[i];
            if (i > 0 && (network is null || network.id == 0)) continue;
            if (network is null || network.id != i || network.nodes is null || network.consumers is null ||
                !distinctLists.Add(network.consumers) ||
                !TryLocate(network.consumers, consumerId, out bool inNetwork, out int networkIndex) ||
                inNetwork != (i == before.networkId) || (i == 0 && network.nodes.Count != 0))
                return false;
            if (inNetwork) foundOldNetwork = true;

            int lastNode = 0;
            for (int j = 0; j < network.nodes.Count; j++)
            {
                Node node = network.nodes[j];
                if (node is null || node.id <= lastNode || !Endpoint.Has(power.nodePool, node.id) ||
                    power.nodePool[node.id].id != node.id || power.nodePool[node.id].networkId != i ||
                    node.consumers is null || !distinctLists.Add(node.consumers) ||
                    !TryLocate(node.consumers, consumerId, out bool inNode, out int nodeIndex) ||
                    (inNode && !inNetwork) || !Finite(node.x) || !Finite(node.y) || !Finite(node.z) ||
                    !Finite(node.coverRadius2) || node.coverRadius2 < 0f)
                    return false;
                lastNode = node.id;
                if (inNode) foundOldNode = true;

                bool willCover = false;
                if (nextNetwork == 0 || nextNetwork == i)
                {
                    float x = plug.x - node.x, y = plug.y - node.y, z = plug.z - node.z;
                    willCover = x * x + y * y + z * z <= node.coverRadius2;
                    if (willCover) nextNetwork = i;
                }
                if (inNode || willCover)
                    memberships.Add(new Membership(network, node, j, node.consumers, nodeIndex, inNode, willCover));
            }

            // Network zero is added after scanning all live networks; it has no nodes.
            if (i > 0 && (inNetwork || nextNetwork == i))
                memberships.Add(new Membership(network, null, -1, network.consumers, networkIndex, inNetwork, nextNetwork == i));
        }
        if (!foundOldNetwork || (before.networkId != 0 && !foundOldNode)) return false;
        if (before.networkId == 0 || nextNetwork == 0)
        {
            PowerNetwork network = power.netPool[0];
            if (!TryLocate(network.consumers, consumerId, out bool has, out int index)) return false;
            memberships.Add(new Membership(network, null, -1, network.consumers, index, has, nextNetwork == 0));
        }

        PowerConsumerComponent after = before;
        after.plugPos = newPosition;
        after.plugAlt = newAltitude;
        after.networkId = nextNetwork;
        plan = new PowerRelocation(power, before, after, memberships.ToArray());
        reason = string.Empty;
        return true;
    }

    internal bool MatchesBefore() => Matches(afterMove: false);
    internal bool MatchesAfter() => Matches(afterMove: true);

    private bool SamePools() => ReferenceEquals(power.netPool, networks) && power.netCursor == networkCursor &&
        ReferenceEquals(power.consumerPool, consumers) && power.planet is not null && power.planet.realRadius.Equals(planetRadius) &&
        Endpoint.Has(consumers, ConsumerId) && ConsumerId < power.consumerCursor;

    private bool Matches(bool afterMove)
    {
        if (!SamePools() || !consumers[ConsumerId].Equals(afterMove ? after : before)) return false;
        foreach (Membership membership in memberships)
            if (!membership.Matches(power, ConsumerId, afterMove)) return false;
        return true;
    }

    internal void Apply()
    {
        if (!MatchesBefore()) throw new InvalidOperationException("Sorter power changed after preparation.");
        // Any insertion that might grow a List happens before any removal of an old membership.
        foreach (Membership membership in memberships)
            if (!membership.Had && membership.Has) membership.Apply(ConsumerId);
        foreach (Membership membership in memberships)
            if (membership.Had && !membership.Has) membership.Apply(ConsumerId);
        consumerAttempted = true;
        WriteConsumer(after);
    }

    internal bool Restore()
    {
        bool restored = true;
        for (int i = memberships.Length - 1; i >= 0; i--)
        {
            try { if (!memberships[i].Restore(power, ConsumerId)) restored = false; }
            catch { restored = false; }
        }
        if (consumerAttempted)
        {
            try
            {
                if (!SamePools() || !(consumers[ConsumerId].Equals(before) || consumers[ConsumerId].Equals(after)))
                    restored = false;
                else
                    WriteConsumer(before);
            }
            catch { restored = false; }
        }
        return MatchesBefore() && restored;
    }

    private void WriteConsumer(PowerConsumerComponent value)
    {
        ref PowerConsumerComponent target = ref consumers[ConsumerId];
        target.plugPos = value.plugPos;
        target.plugAlt = value.plugAlt;
        target.networkId = value.networkId;
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static bool TryLocate(List<int> list, int id, out bool present, out int index)
    {
        // Vanilla keeps both network/individual node consumer lists sorted. Check the insertion
        // neighbours and target multiplicity without enumerating every other consumer in the factory.
        int found = list.BinarySearch(id);
        present = found >= 0;
        index = present ? found : ~found;
        return (index == 0 || list[index - 1] < id) &&
            (index + (present ? 1 : 0) == list.Count || list[index + (present ? 1 : 0)] > id);
    }

    private sealed class Membership
    {
        private readonly PowerNetwork network;
        private readonly int networkId;
        private readonly Node? node;
        private readonly int nodeId;
        private readonly List<Node> networkNodes;
        private readonly int nodeIndex;
        private readonly float nodeX, nodeY, nodeZ, nodeRadius;
        private readonly List<int> list;
        private readonly int index;
        private readonly int count;
        private bool attempted;
        internal bool Had { get; }
        internal bool Has { get; }

        internal Membership(PowerNetwork network, Node? node, int nodeIndex, List<int> list, int index, bool had, bool has)
        {
            this.network = network;
            networkId = network.id;
            this.node = node;
            nodeId = node?.id ?? 0;
            networkNodes = network.nodes;
            this.nodeIndex = nodeIndex;
            (nodeX, nodeY, nodeZ, nodeRadius) = node is null ? default : (node.x, node.y, node.z, node.coverRadius2);
            this.list = list;
            this.index = index;
            count = list.Count;
            Had = had;
            Has = has;
        }

        internal bool Matches(PowerSystem power, int consumer, bool afterMove)
        {
            if (networkId >= power.netCursor || (uint)networkId >= (uint)power.netPool.Length ||
                !ReferenceEquals(power.netPool[networkId], network) || network.id != networkId ||
                !(node is null ? ReferenceEquals(network.consumers, list) :
                    ReferenceEquals(network.nodes, networkNodes) && nodeIndex < networkNodes.Count &&
                    ReferenceEquals(networkNodes[nodeIndex], node) && node.id == nodeId && Endpoint.Has(power.nodePool, nodeId) &&
                    power.nodePool[nodeId].id == nodeId && power.nodePool[nodeId].networkId == networkId &&
                    node.x.Equals(nodeX) && node.y.Equals(nodeY) && node.z.Equals(nodeZ) && node.coverRadius2.Equals(nodeRadius) &&
                    ReferenceEquals(node.consumers, list)))
                return false;
            return MatchesList(consumer, afterMove);
        }

        private bool MatchesList(int consumer, bool afterMove)
        {
            bool expected = afterMove ? Has : Had;
            int expectedCount = count + (afterMove ? (Has ? 1 : 0) - (Had ? 1 : 0) : 0);
            return list.Count == expectedCount && TryLocate(list, consumer, out bool present, out int actualIndex) &&
                present == expected && actualIndex == index;
        }

        internal void Apply(int consumer)
        {
            attempted = true;
            if (Has) list.Insert(index, consumer);
            else list.RemoveAt(index);
        }

        internal bool Restore(PowerSystem power, int consumer)
        {
            if (!attempted || Matches(power, consumer, afterMove: false)) return true;
            if (!Matches(power, consumer, afterMove: true)) return false;
            if (Had) list.Insert(index, consumer);
            else list.RemoveAt(index);
            return Matches(power, consumer, afterMove: false);
        }
    }
}
