using System;
using System.Linq;
using SorterReverser.Core;
using SorterReverser.Game;
using UnityEngine;
using static SorterReverser.Tests.NativeFixture;

namespace SorterReverser.Tests;

internal static partial class NativeCases
{
    private static void DetachedSafeGate()
    {
        var f = LoadedSorter(EInserterStage.Sending);
        var old = f.SerializedState();
        Need(!DetachedReversal.TryPrepare(f.Factory, S, f.Model, out _, out _, discardHeldCargo: false),
            "non-discard path accepted a loaded hand");
        Need(old.SequenceEqual(f.SerializedState()), "refused plan changed held cargo");

        var plan = f.Prepare(true);
        Need(old.SequenceEqual(f.SerializedState()), "preparation cleared cargo before commit");
        Same(CommitStatus.Reversed, plan.Commit());
        Empty(f);
    }

    private static void DiscardWhileLoaded()
    {
        foreach (var (stage, stacking) in new[]
            { (EInserterStage.Picking, false), (EInserterStage.Sending, false), (EInserterStage.Inserting, false),
              (EInserterStage.Sending, true), (EInserterStage.Inserting, true), (EInserterStage.Returning, false) })
        {
            var f = LoadedSorter(stage, stacking);
            var control = new NativeFixture(reversed: true);
            f.Box.grids[0].count = 4;
            f.Box.grids[0].inc = 8;
            f.Path.InsertItemDirect(BeltSample, Copper, 1, 2);
            f.OtherPath.InsertItemDirect(BeltSample, Iron, 4, 12);
            var beltPool = f.Factory.cargoTraffic.beltPool.ToArray();
            f.System.inserterPool[2] = new InserterComponent { id = 2, entityId = 6, filter = Copper, itemId = Copper, itemCount = 2, itemInc = 5, stackCount = 1 };
            var neighbor = f.System.inserterPool[2];
            f.Factory.entityAnimPool[6] = new AnimData { state = (uint)Copper, time = 0.25f, power = 1f };
            AnimData neighborAnimation = f.Factory.entityAnimPool[6];
            f.Factory.entitySignPool[S] = new SignData { iconType = 1, iconId0 = (uint)Iron };
            var filterSign = f.Factory.entitySignPool[S];
            var settingsBefore = (f.Sorter.filter, f.Sorter.grade, f.Sorter.canStack, f.Sorter.bidirectional,
                f.Sorter.stackInput, f.Sorter.stackOutput, f.Sorter.stt, f.Sorter.delay);
            var animBefore = f.Factory.entityAnimPool[S];

            Same(CommitStatus.Reversed, f.Prepare(true).Commit());
            Empty(f);
            Same(EInserterStage.Picking, f.Sorter.stage);
            Same(0, f.Sorter.time);
            Same(settingsBefore, (f.Sorter.filter, f.Sorter.grade, f.Sorter.canStack, f.Sorter.bidirectional,
                f.Sorter.stackInput, f.Sorter.stackOutput, f.Sorter.stt, f.Sorter.delay));
            ref AnimData animation = ref f.Factory.entityAnimPool[S];
            Same((0u, 0f, stacking ? 0f : animBefore.prepare_length, animBefore.working_length, animBefore.power),
                (animation.state, animation.time, animation.prepare_length, animation.working_length, animation.power));
            Need(f.Factory.entityConnPool.SequenceEqual(control.Factory.entityConnPool), "wrong reciprocal slots");
            Need(f.Factory.cargoTraffic.beltPool.SequenceEqual(beltPool), "another belt changed");
            Need(f.System.inserterPool[2].Equals(neighbor) && f.Factory.entityAnimPool[6].Equals(neighborAnimation), "neighbor cargo or animation changed");
            Need(f.Factory.entitySignPool[S].Equals(filterSign), "filter sign changed");
            BoxContains(f.Box, 4, 8);
            Same(((int)Copper, 1, 2), ReadCargo(f.Path, BeltSample));
            Same(((int)Iron, 4, 12), ReadCargo(f.OtherPath, BeltSample));

            f.Step(30);
            Empty(f);
            Same(((int)Copper, 1, 2), ReadCargo(f.Path, BeltSample));
            BoxContains(f.Box, 4, 8);
            Same((int)Copper, f.Path.TryPickItem(BeltSample - 2, 5, Copper, out _, out _));
            for (int i = 0; i < 2; i++)
            {
                f.FeedBelt(1, 3);
                f.Step(30);
            }
            BoxContains(f.Box, 6, 14);
            Empty(f);
        }
    }

    private static void DiscardStickyCycle()
    {
        var f = new NativeFixture(boxPair: true);
        f.Sorter.bidirectional = f.Sorter.canStack = true;
        f.Sorter.grade = f.Sorter.stackInput = f.Sorter.stackOutput = 4;
        var oldOutput = f.Factory.factoryStorage.storagePool[2];
        f.Box.grids[0].count = oldOutput.grids[0].count = 100;
        f.Box.grids[0].inc = 300;
        f.Step(2);
        Same(4, f.Sorter.stackCount);
        oldOutput.grids[0].count = 0;
        oldOutput.ResetOptimizationFlags();
        f.Step();
        for (int i = 0; i < 3; i++)
        {
            f.Box.grids[0].count += 2;
            f.Box.grids[0].inc += 6;
            oldOutput.grids[0].count = oldOutput.grids[0].inc = 0;
            f.Step();
            Same(2, f.Sorter.stackCount);
            Same((short)6, f.Sorter.itemInc);
            BoxContains(oldOutput, 2, 6);
        }
        Need(!DetachedReversal.TryPrepare(f.Factory, S, f.Model, out _, out _, discardHeldCargo: false),
            "non-discard path bypassed a loaded arm");
        Same(CommitStatus.Reversed, f.Prepare(true).Commit());
        Empty(f);
        BoxContains(f.Box, 96, 288);
        BoxContains(oldOutput, 2, 6);
        f.Step();
        BoxContains(f.Box, 98, 294);
        BoxContains(oldOutput, 0, 0);
        Empty(f);
    }

    private static void DiscardRejectsStale()
    {
        var f = LoadedSorter(EInserterStage.Inserting);
        var old = f.SerializedState();
        var graph = f.Factory.entityConnPool.ToArray();
        var plan = f.Prepare(true);
        f.Factory.entityAnimPool[S].state = (uint)Copper;
        Same(CommitStatus.Stale, plan.Commit());
        Same((uint)Copper, f.Factory.entityAnimPool[S].state);
        Need(old.SequenceEqual(f.SerializedState()) && graph.SequenceEqual(f.Factory.entityConnPool), "stale animation: unexpected write");

        plan = f.Prepare(true);
        f.Path.pointPos[BeltSample] += new Vector3(0.25f, 0f, 0f);
        Same(CommitStatus.Stale, plan.Commit());
        Need(old.SequenceEqual(f.SerializedState()) && graph.SequenceEqual(f.Factory.entityConnPool), "stale path: unexpected write");

        f.Factory.ClearObjectConn(S, 0);
        graph = f.Factory.entityConnPool.ToArray();
        Need(!DetachedReversal.TryPrepare(f.Factory, S, f.Model, out _, out _, discardHeldCargo: true),
            "missing endpoint was accepted in discard mode");
        Need(old.SequenceEqual(f.SerializedState()) && graph.SequenceEqual(f.Factory.entityConnPool), "invalid graph: unexpected write");
    }

    private static void DiscardRollback()
    {
        foreach (bool stacking in new[] { false, true })
        for (int stage = 1; stage <= 4; stage++)
        {
            var f = LoadedSorter(EInserterStage.Inserting, stacking);
            var old = f.SerializedState();
            var graph = f.Factory.entityConnPool.ToArray();
            var animation = f.Factory.entityAnimPool[S];
            var entity = f.Entity;
            var plan = f.Prepare(true);
            Same(CommitStatus.RolledBack, ReversalTransaction.Run(plan.Connections, new FaultAt(plan, stage)));
            Need(old.SequenceEqual(f.SerializedState()) && graph.SequenceEqual(f.Factory.entityConnPool) &&
                 f.Entity.Equals(entity) && animation.Equals(f.Factory.entityAnimPool[S]), "discard rollback lost the preimage");
            f.Step(30);
            Same(((int)Iron, 3, 9), ReadCargo(f.Path, BeltSample));
            Empty(f);
        }
    }

    private static NativeFixture LoadedSorter(EInserterStage stage, bool stacking = false)
    {
        var f = new NativeFixture();
        f.Sorter.stage = stage;
        f.Sorter.time = 20000;
        if (stage != EInserterStage.Returning)
        {
            f.Sorter.itemId = Iron;
            f.Sorter.itemCount = 3;
            f.Sorter.itemInc = 9;
            f.Sorter.stackCount = 1;
        }
        if (stacking)
        {
            f.Sorter.grade = 4;
            f.Sorter.canStack = f.Sorter.bidirectional = true;
            f.Sorter.stackInput = f.Sorter.stackOutput = 4;
            f.Sorter.delay = 40000;
        }
        f.Factory.entityAnimPool[S] = new AnimData { state = (uint)Iron, time = 0.4f, prepare_length = 1f, working_length = 0.5f, power = 0.6f };
        return f;
    }

}
