using System;
using System.Collections.Generic;

namespace AutoMiner;

internal sealed class DepositUse
{
    internal readonly List<WorldOps.ObjectStamp> Roots = new();
    internal readonly HashSet<int> Required = new();
    internal readonly HashSet<int> Retained = new();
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
            var hasOtherLiveNodes = false;
            for (var j = 0; j < miner.veinCount; ++j)
            {
                var id = miner.veins[j];
                if (targets.Contains(id))
                {
                    if (!replace) use.Retained.Add(id);
                    else if (Array.IndexOf(miner.veins, id, 0, j) < 0) ++points;
                }
                else if (replace && WorldOps.TryVein(factory, id, out _)) hasOtherLiveNodes = true;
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
            for (var j = 0; j < miner.veinCount; ++j)
                if (targets.Contains(miner.veins[j])) use.Required.Add(miner.veins[j]);
        }

        for (var i = 1; i < factory.prebuildCursor && i < factory.prebuildPool.Length; ++i)
        {
            ref var ghost = ref factory.prebuildPool[i];
            if (ghost.id != i || !WorldOps.IsSolidMiner(ghost.protoId) || ghost.parameters == null) continue;
            var offset = WorldOps.MineralParameterOffset(ghost.protoId);
            for (var j = offset; j < ghost.paramCount && j < ghost.parameters.Length; ++j)
            {
                var id = ghost.parameters[j];
                if (!targets.Contains(id)) continue;
                // Never authorize demolition of a pending or reconstructable miner.
                if (replace) { use.Pending = true; break; }
                if (!ghost.isDestroyed) use.Retained.Add(id);
            }
        }
        return use;
    }

    internal int ReusableBodies(int newProto) => WorldOps.CountMatchingBodies(Roots, newProto);

    internal bool MatchesReplacement(DepositUse current) => !current.Pending && !current.Shared &&
        WorldOps.SameRemoval(Roots, current.Roots) && OldBindings == current.OldBindings && Required.SetEquals(current.Required);
}
