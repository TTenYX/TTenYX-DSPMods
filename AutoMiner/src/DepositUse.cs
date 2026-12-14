using System;
using System.Collections.Generic;

namespace AutoMiner;

internal sealed class DepositUse
{
    internal readonly struct ExistingLarge
    {
        internal readonly WorldOps.ObjectStamp Stamp;
        internal readonly List<int> Nodes;
        internal readonly bool Pending, Shared;

        internal ExistingLarge(WorldOps.ObjectStamp stamp, List<int> nodes, bool pending, bool shared)
        {
            Stamp = stamp;
            Nodes = nodes;
            Pending = pending;
            Shared = shared;
        }

        // Only a built, cluster-local machine may take part in reuse planning.
        internal bool Removable => !Pending && !Shared;
    }

    internal readonly List<WorldOps.ObjectStamp> Roots = new();
    internal readonly HashSet<int> Required = new();
    internal readonly HashSet<int> Retained = new();
    // Advanced miners already touching this cluster, whether built or pending.
    // They cap the pair at two machines and one of them may be replaced.
    internal readonly List<ExistingLarge> Large = new();
    internal int OldBindings { get; private set; }
    internal bool IncludesLarge { get; private set; }
    internal bool Shared { get; private set; }
    internal bool Pending { get; private set; }

    internal static DepositUse Capture(PlanetFactory factory, HashSet<int> targets, bool replace)
    {
        var use = new DepositUse();
        var miners = factory.factorySystem.minerPool;
        for (var i = 1; i < factory.factorySystem.minerCursor && i < miners.Length; ++i)
        {
            ref var miner = ref miners[i];
            if (miner.id != i || miner.type != EMinerType.Vein || !WorldOps.TryObject(factory, miner.entityId, out var stamp) ||
                stamp.Miner != i || !WorldOps.IsSolidMiner(stamp.Proto) || miner.veins == null ||
                miner.veinCount <= 0 || miner.veinCount > miner.veins.Length) continue;
            var points = 0;
            var targetNodes = new List<int>(miner.veinCount);
            var hasOtherLiveNodes = false;
            for (var j = 0; j < miner.veinCount; ++j)
            {
                var id = miner.veins[j];
                if (targets.Contains(id))
                {
                    if (targetNodes.Contains(id)) continue;
                    targetNodes.Add(id);
                    if (!replace) use.Retained.Add(id);
                    else ++points;
                }
                else if (WorldOps.TryVein(factory, id, out _)) hasOtherLiveNodes = true;
            }
            if (targetNodes.Count > 0 && stamp.Proto == WorldOps.Large)
            {
                targetNodes.Sort();
                use.Large.Add(new ExistingLarge(stamp, targetNodes, pending: false, shared: hasOtherLiveNodes));
            }
            if (!replace || points == 0) continue;
            if (hasOtherLiveNodes)
            {
                use.Shared = true;
                continue;
            }

            use.Roots.Add(stamp);
            use.IncludesLarge |= stamp.Proto == WorldOps.Large;
            use.OldBindings += points;
            use.Required.UnionWith(targetNodes);
        }

        for (var i = 1; i < factory.prebuildCursor && i < factory.prebuildPool.Length; ++i)
        {
            ref var ghost = ref factory.prebuildPool[i];
            if (ghost.id != i || !WorldOps.IsSolidMiner(ghost.protoId) || ghost.parameters == null) continue;
            var offset = WorldOps.MineralParameterOffset(ghost.protoId);
            var pendingNodes = new List<int>();
            for (var j = offset; j < ghost.paramCount && j < ghost.parameters.Length; ++j)
            {
                var id = ghost.parameters[j];
                if (!targets.Contains(id)) continue;
                // Never authorize demolition of a pending or reconstructable miner.
                if (replace) use.Pending = true;
                else if (!ghost.isDestroyed) use.Retained.Add(id);
                if (!pendingNodes.Contains(id)) pendingNodes.Add(id);
            }
            if (pendingNodes.Count > 0 && ghost.protoId == WorldOps.Large && WorldOps.TryObject(factory, -i, out var ghostStamp))
            {
                pendingNodes.Sort();
                use.Large.Add(new ExistingLarge(ghostStamp, pendingNodes, pending: true, shared: false));
            }
        }
        return use;
    }

    internal bool MatchesAdvanced(DepositUse current)
    {
        if (Large.Count != current.Large.Count) return false;
        for (var i = 0; i < Large.Count; ++i)
        {
            var a = Large[i];
            var b = current.Large[i];
            if (!a.Stamp.Equals(b.Stamp) || a.Pending != b.Pending || a.Shared != b.Shared || a.Nodes.Count != b.Nodes.Count) return false;
            for (var j = 0; j < a.Nodes.Count; ++j)
                if (a.Nodes[j] != b.Nodes[j]) return false;
        }
        return true;
    }

    internal int ReusableBodies(int newProto) => WorldOps.CountMatchingBodies(Roots, newProto);

    internal bool MatchesReplacement(DepositUse current) => !current.Pending && !current.Shared &&
        WorldOps.SameRemoval(Roots, current.Roots) && OldBindings == current.OldBindings && Required.SetEquals(current.Required);
}
