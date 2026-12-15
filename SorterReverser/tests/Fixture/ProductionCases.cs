using System;
using System.Linq;
using PowerNetworkStructures;
using SorterReverser.Core;
using SorterReverser.Game;
using UnityEngine;
using static SorterReverser.Tests.NativeFixture;

namespace SorterReverser.Tests;

internal static partial class NativeCases
{
    private static void ProductionSelection()
    {
        var f = new NativeFixture();
        Need(SorterSelection.TryRead(f.Factory, S, f.Model, out var selection, out var reason), reason);
        Need(selection is not null && selection.IsCurrent(), "selection lost its first readback");
        Same(BeltSample, selection!.Insert.Sample);
        Same(BeltOffset, (int)SorterSelection.PickupOffset(selection.Insert, selection.Pick));
        Need(selection.Owns(A) && selection.Owns(B) && !selection.Owns(SamePath), "unrelated belt was included");
        f.Sorter.itemId = Iron;
        f.Sorter.itemCount = 1;
        f.Sorter.itemInc = 2;
        f.Sorter.stackCount = 1;
        f.Sorter.stage = EInserterStage.Inserting;
        Need(selection.IsCurrent() && !VanillaRules.AtSafePoint(f.Sorter.bidirectional,
                f.Sorter.stage == EInserterStage.Picking, f.Sorter.time, f.Sorter.itemId, f.Sorter.itemCount,
                f.Sorter.itemInc, f.Sorter.stackCount),
            "ordinary cargo motion invalidated the request or passed the safe gate");
        f.Sorter.insertOffset--;
        Need(!selection.IsCurrent(), "new landing sample did not invalidate confirmation");
        f.Sorter.insertOffset++;
        f.Factory.entityConnPool = f.Factory.entityConnPool.ToArray();
        Need(!selection.IsCurrent(), "replaced connection pool did not invalidate confirmation");
    }

    private static void ProductionHash()
    {
        var system = Blank<HashSystem>();
        system.hashPool = new[] { 3, 9, 0, 0, 5, 0, 33, 0 };
        system.hashRecycle = new int[8];
        system.bucketOffsets = new[] { 0, 4, 6, 8 };
        system.bucketCursors = new[] { 2, 1, 1 };
        system.bucketRecycleCursors = new int[3];
        var oldPool = system.hashPool;
        var oldOffsets = system.bucketOffsets;
        Need(LiveDerivedState.StaticHashMove.TryPrepareSlots(system, 3, 0, 0, 1, out var move) && move is not null,
            "a saturated destination was rejected");
        move!.Apply();
        Same((1 << 22) | 1, move.AfterAddress);
        Same(9, system.hashPool[1]);
        Same(5, system.hashPool[system.bucketOffsets[1]]);
        Same(33, system.hashPool[system.bucketOffsets[2]]);
        Same(3, system.hashPool[system.bucketOffsets[1] + 1]);
        Same(0, system.hashPool[0]);
        Need(move.Matches(true) && move.Restore() && ReferenceEquals(system.hashPool, oldPool) &&
            ReferenceEquals(system.bucketOffsets, oldOffsets), "bucket storage or cursors did not roll back");
    }

    private static void ProductionPower()
    {
        var f = new NativeFixture();
        var p = f.Factory.planet;
        p.radius = 200f;
        p.scale = 1f;
        // Use uninitialized system to avoid native buffers; actual node/network/consumer types and the
        // mod's production relocation implementation are exercised against the installed assembly.
        var power = Blank<PowerSystem>();
        power.planet = p;
        power.consumerPool = new PowerConsumerComponent[8];
        power.consumerCursor = 6;
        power.netPool = new PowerNetwork[4];
        power.netCursor = 4;
        power.nodePool = new PowerNodeComponent[4];
        for (int i = 0; i < power.netCursor; ++i)
        {
            power.netPool[i] = new PowerNetwork();
            power.netPool[i].Reset(i);
        }
        var oldNode = NodeAt(1, 2, 0f);
        var first = NodeAt(2, 1, 4f);
        var second = NodeAt(3, 3, 4f);
        power.netPool[2].consumers.AddRange(new[] { 1, 4, 5 });
        oldNode.consumers.AddRange(new[] { 1, 4 });
        power.netPool[1].consumers.Add(2);
        first.consumers.Add(2);
        var old = new Vector3(0f, 200.2f, 0f);
        var next = new Vector3(4f, 200.2f, 0f);
        power.consumerPool[4] = new PowerConsumerComponent { id = 4, entityId = S, networkId = 2,
            plugPos = old, plugAlt = old.magnitude, workEnergyPerTick = 36, idleEnergyPerTick = 2, requiredEnergy = 36 };
        var consumer = power.consumerPool[4];
        Need(PowerRelocation.TryPrepare(power, 4, S, old, next, out var plan, out var error), error);
        Need(plan is not null && plan.MatchesBefore(), "prepared power state changed");
        plan!.Apply();
        Same(1, power.consumerPool[4].networkId);
        Same(consumer.requiredEnergy, power.consumerPool[4].requiredEnergy);
        Need(power.netPool[1].consumers.SequenceEqual(new[] { 2, 4 }) && first.consumers.SequenceEqual(new[] { 2, 4 }) &&
             power.netPool[2].consumers.SequenceEqual(new[] { 1, 5 }) && oldNode.consumers.SequenceEqual(new[] { 1 }) &&
             !second.consumers.Contains(4) && plan.MatchesAfter(), "first covering network or target-only membership failed");
        Need(plan.Restore() && plan.MatchesBefore() && power.consumerPool[4].Equals(consumer), "exact power rollback failed");
        Need(PowerRelocation.TryPrepare(power, 4, S, old, new Vector3(50f, 200.2f, 0f), out plan, out error), error);
        plan!.Apply();
        Same(0, power.consumerPool[4].networkId);
        Need(power.netPool[0].consumers.SequenceEqual(new[] { 4 }) && plan.MatchesAfter() && plan.Restore(), "zero-network path failed");

        Node NodeAt(int id, int network, float x)
        {
            var node = new Node(id) { x = x, y = 200.2f, coverRadius2 = 1f };
            power.nodePool[id].id = id;
            power.nodePool[id].networkId = network;
            power.netPool[network].nodes.Add(node);
            return node;
        }
    }
}
