using System;
using System.IO;
using System.Linq;
using SorterReverser.Core;
using SorterReverser.Game;
using UnityEngine;
using static SorterReverser.Tests.NativeFixture;

namespace SorterReverser.Tests;

internal static partial class NativeCases
{
    internal static bool Run(Action<string> log)
    {
        int pass = 0, fail = 0;
        Case("T03/T04 box/belt native control, two reversals, exact cargo and neighbors", BoxBelt);
        Case("T03 box/box native bulk transport in both directions", BoxBox);
        Case("T03 belt/belt native transport with different signed offsets", BeltBelt);
        Case("T03/T09 assembler emits products and receives designated ingredients only", Assembler);
        Case("T06 empty finished tick after continuous bidirectional transfers", Bidirectional);
        Case("T06 known counterexample: residual cargo stays at two with uninterrupted transfers", StickyBidirectional);
        Case("T07 reject partial stacks and wait for native return", InFlight);
        Case("T10 reject stale path, mismatched owner, and attached factory with zero writes", Reject);
        Case("T11 restore native target and pose after injected stages", Restore);
        Case("T12 native InserterComponent and InserterPose binary round-trip", Serialize);
        Case("T19 real BepInEx configuration defaults off, persists and opts in", DiscardConfig);
        Case("T19 ordinary/stacking sorters discard only held cargo, keep filter and keep shipping", DiscardWhileLoaded);
        Case("T19 recurring two-cargo backlog reverses without waiting for a naturally empty tick", DiscardStickyCycle);
        Case("T19 invalid/stale plans and a disabled option never discard cargo", DiscardRejectsStale);
        Case("T19/T11 failures after discard restore cargo, proliferation, animation and old flow", DiscardRollback);
        Case("T02 production selection allows cargo progress but rejects changed endpoints and replaced pools", ProductionSelection);
        Case("T14 power follows first covering network and restores exact membership", ProductionPower);
        Case("T14 cross-bucket index growth preserves neighboring encoded addresses and rolls back", ProductionHash);
        log($"SUMMARY PASS={pass} FAIL={fail}");
        return fail == 0;

        void Case(string name, Action test)
        {
            try { test(); ++pass; log($"PASS {name}"); }
            catch (Exception ex) { ++fail; log($"FAIL {name}: {ex}"); }
        }
    }

    private static void BoxBelt()
    {
        var f = new NativeFixture();
        var reverseControl = new NativeFixture(reversed: true);
        var originalGraph = f.Factory.entityConnPool.ToArray();
        var originalEntity = f.Entity;
        var originalPose = f.Pose;
        var beltPool = f.Factory.cargoTraffic.beltPool.ToArray();
        f.Path.InsertItemDirect(OtherSample, Iron, 4, 8); // same path, another physical segment, same item
        f.OtherPath.InsertItemDirect(BeltSample, Iron, 4, 12); // same item on a neighboring belt
        f.OtherPath.InsertItemDirect(OtherSample, Copper, 4, 4);
        Same(CommitStatus.Reversed, f.Prepare().Commit());
        Need(f.Factory.entityConnPool.SequenceEqual(reverseControl.Factory.entityConnPool), "reciprocal graph differs from native reverse control");
        Need(f.SerializedState().SequenceEqual(reverseControl.SerializedState()), "native targets/pose bytes differ from reverse control");
        Need(f.Entity.pos.Equals(reverseControl.Entity.pos) && f.Entity.rot.Equals(reverseControl.Entity.rot), "source pose differs");
        Need(f.Factory.cargoTraffic.beltPool.SequenceEqual(beltPool), "a belt segment was changed");
        foreach (var g in new[] { f, reverseControl })
        {
            g.FeedBelt(3, 6); g.Step(30);
            g.FeedBelt(2, 8); g.Step(30);
            Same((0, 0, 0), ReadCargo(g.Path, BeltSample));
            BoxContains(g.Box, 5, 14);
            Empty(g);
        }
        Same(((int)Iron, 4, 8), ReadCargo(f.Path, OtherSample));
        Same(((int)Iron, 4, 12), ReadCargo(f.OtherPath, BeltSample));
        Same(((int)Copper, 4, 4), ReadCargo(f.OtherPath, OtherSample));
        Same(CommitStatus.Reversed, f.Prepare().Commit());
        Need(f.Factory.entityConnPool.SequenceEqual(originalGraph), "second reversal did not restore original native graph");
        Need(f.Entity.Equals(originalEntity) && f.Pose.Equals(originalPose), "second reversal changed original pose/alt/hash");
        // Clear each stack as it arrives. A stationary loaded path otherwise exercises vanilla's
        // squeeze logic, not two independent insertions at the original center.
        int shippedInc = 0;
        for (int n = 0; n < 2; n++)
        {
            for (int tick = 0; tick < 20 && ReadCargo(f.Path, BeltSample).Item1 == 0; tick++) f.Step();
            var (id, count, inc) = ReadCargo(f.Path, BeltSample);
            Same((int)Iron, id);
            Same(1, count);
            Same(id, f.Path.TryPickItem(BeltSample - 2, 5, Iron, out byte removed, out byte removedInc));
            Same(count, (int)removed);
            Same(inc, (int)removedInc);
            shippedInc += inc;
            Empty(f);
        }
        Same(3, f.Box.GetItemCount(Iron, out int remainingInc));
        // Vanilla divides proliferation unevenly between single items; assert conservation.
        Same(14, remainingInc + shippedInc);
    }

    private static void BoxBox()
    {
        var f = new NativeFixture(boxPair: true);
        StorageComponent boxB = f.Factory.factoryStorage.storagePool[2];
        Same(CommitStatus.Reversed, f.Prepare().Commit());
        boxB.grids[0].count = 6;
        boxB.grids[0].inc = 18;
        f.Step(180);
        BoxContains(f.Box, 6, 18);
        BoxContains(boxB, 0, 0);
        Empty(f);
        Same(CommitStatus.Reversed, f.Prepare().Commit());
        f.Step(180);
        BoxContains(f.Box, 0, 0);
        BoxContains(boxB, 6, 18);
        Empty(f);
    }

    private static void BeltBelt()
    {
        var f = new NativeFixture(beltPair: true);
        int a = 55; // belt 4: start 44 + pivot 10 + offset 1
        foreach (bool reversed in new[] { true, false })
        {
            Same(CommitStatus.Reversed, f.Prepare().Commit());
            CargoPath source = reversed ? f.Path : f.OtherPath;
            CargoPath target = reversed ? f.OtherPath : f.Path;
            int sourceCenter = reversed ? BeltSample : a;
            int targetCenter = reversed ? a : BeltSample;
            source.InsertItemDirect(sourceCenter, Iron, 3, 9);
            f.Step(30);
            Same((0, 0, 0), ReadCargo(source, sourceCenter));
            Same(((int)Iron, 3, 9), ReadCargo(target, targetCenter));
        }
    }

    private static void Assembler()
    {
        var f = new NativeFixture(machine: true);
        ref AssemblerComponent machine = ref f.System.assemblerPool[1];
        f.Sorter.filter = 0;
        machine.produced[0] = 2;
        for (int i = 0; i < 2; i++)
        {
            f.Step(12);
            Same(((int)Copper, 1, 0), ReadCargo(f.Path, BeltSample));
            Same((int)Copper, f.Path.TryPickItem(BeltSample - 2, 5, Copper, out _, out _));
        }
        f.Step(30);
        Need(machine.produced[0] == 0 && machine.served[0] == 0, "assembler did not send only products");
        Same(CommitStatus.Reversed, f.Prepare().Commit());
        Need(f.Sorter.careNeeds, "careNeeds not recomputed for native assembler input");
        for (int i = 0; i < 2; i++)
        {
            f.FeedBelt(3, 6);
            f.Step(30);
            Same((0, 0, 0), ReadCargo(f.Path, BeltSample));
        }
        Need(machine.served[0] == 6 && machine.incServed[0] == 12, "assembler intake amount/inc mismatch");
        f.Path.InsertItemDirect(BeltSample, Copper, 1, 2);
        f.Step(30);
        Same(((int)Copper, 1, 2), ReadCargo(f.Path, BeltSample));
    }

    private static void Bidirectional()
    {
        var f = new NativeFixture(boxPair: true);
        f.Sorter.bidirectional = true;
        f.Sorter.grade = 4;
        f.Sorter.canStack = true;
        f.Sorter.stackInput = 4;
        f.Sorter.stackOutput = 4;
        f.Box.grids[0].count = 100;
        f.Box.grids[0].inc = 300;
        f.Step(3);
        Need(f.Box.grids[0].count < 100 && f.Box.grids[0].count > 0, "native bidirectional flow not exercised");
        Need(f.Sorter.stage == EInserterStage.Sending, "fixture is not producing the active animation stage");
        Empty(f);
        int before = f.Box.grids[0].count;
        Same(CommitStatus.Reversed, f.Prepare().Commit());
        f.Step(3);
        Need(f.Box.grids[0].count > before, "new direction did not resume under the same tech settings");
        Empty(f);
        Need(f.Sorter.grade == 4 && f.Sorter.stackInput == 4 && f.Sorter.stackOutput == 4 && f.Sorter.bidirectional, "modified capabilities");
        BoxContains(f.Box, 100, 300);
    }

    private static void StickyBidirectional()
    {
        var f = new NativeFixture(boxPair: true);
        f.Sorter.bidirectional = true;
        f.Sorter.stackInput = 4;
        f.Sorter.stackOutput = 4;
        f.Sorter.grade = 4;
        var output = f.Factory.factoryStorage.storagePool[2];
        f.Box.grids[0].count = 100;
        output.grids[0].count = 100; // temporarily blocked
        f.Step(2);
        Same(4, f.Sorter.stackCount);
        output.grids[0].count = 0;
        output.ResetOptimizationFlags();
        f.Step();
        Same(2, f.Sorter.stackCount);
        int[] before = f.Factory.entityConnPool.ToArray();
        // Keep exactly two free input/output cells per tick; native transfer must stay productive.
        for (int i = 0; i < 660; i++)
        {
            f.Box.grids[0].count += 2;
            output.grids[0].count -= 2;
            f.Step();
            Same(2, f.Sorter.stackCount);
            Same((short)2, f.Sorter.itemCount);
            Same(2, output.grids[0].count);
            CannotPrepare(f);
        }
        Need(before.SequenceEqual(f.Factory.entityConnPool), "read-only wait unexpectedly changed the graph");
        // Once the source actually stops, the same native path drains without intervention.
        f.Box.grids[0].count = 0;
        f.Step();
        Empty(f);
        Same(CommitStatus.Reversed, f.Prepare().Commit());
    }

    private static void InFlight()
    {
        var f = new NativeFixture(boxPair: true);
        f.Sorter.stackInput = 4;
        f.Sorter.delay = 40000;
        f.Box.grids[0].count = 1;
        f.Box.grids[0].inc = 3;
        f.Step();
        Need(f.Sorter.stage == EInserterStage.Picking && f.Sorter.stackCount == 1, "not partially loaded");
        var graph = f.Factory.entityConnPool.ToArray();
        var serialized = f.SerializedState();
        CannotPrepare(f);
        Need(f.SerializedState().SequenceEqual(serialized), "preflight changed at-risk cargo");
        for (int i = 0; i < 30 && f.Sorter.stage != EInserterStage.Returning; i++) f.Step();
        Need(f.Sorter.stage == EInserterStage.Returning, "native return state not reached");
        CannotPrepare(f);
        Need(f.Factory.entityConnPool.SequenceEqual(graph), "wrote graph during return");
        f.Step(30);
        BoxContains(f.Factory.factoryStorage.storagePool[2], 1, 3);
        Same(CommitStatus.Reversed, f.Prepare().Commit());
    }

    private static void Reject()
    {
        var f = new NativeFixture();
        var plan = f.Prepare();
        f.Path.pointPos[BeltSample] += new Vector3(0.25f, 0f, 0f);
        Same(CommitStatus.Stale, plan.Commit());
        plan = f.Prepare();
        f.BoxModel.slotPoses[ASlot] = new Pose(new Vector3(0f, 0.3f, 0f), Quaternion.identity);
        Same(CommitStatus.Stale, plan.Commit());
        plan = f.Prepare();
        f.System.inserterPosePool = f.System.inserterPosePool.ToArray();
        Same(CommitStatus.Stale, plan.Commit());
        int[] graph = f.Factory.entityConnPool.ToArray();
        f.Factory.cargoTraffic.beltPool[1].entityId = NativeFixture.Parallel;
        CannotPrepare(f);
        f.Factory.cargoTraffic.beltPool[1].entityId = B;
        f.Factory.planet.factoryLoaded = true;
        CannotPrepare(f);
        Need(f.Factory.entityConnPool.SequenceEqual(graph), "reject path modified graph");
    }

    private static void Restore()
    {
        for (int stage = 1; stage <= 4; stage++)
        {
            var f = new NativeFixture();
            var plan = f.Prepare();
            var graph = f.Factory.entityConnPool.ToArray();
            var state = f.SerializedState();
            var entity = f.Entity;
            Same(CommitStatus.RolledBack, ReversalTransaction.Run(plan.Connections, new FaultAt(plan, stage)));
            Need(graph.SequenceEqual(f.Factory.entityConnPool) && state.SequenceEqual(f.SerializedState()) && f.Entity.Equals(entity),
                "native state did not restore");
            f.Box.grids[0].count = 1;
            f.Box.grids[0].inc = 3;
            f.Step(30);
            Same(((int)Iron, 1, 3), ReadCargo(f.Path, BeltSample));
        }
    }

    private static void Serialize()
    {
        var f = new NativeFixture();
        Same(CommitStatus.Reversed, f.Prepare().Commit());
        var s = default(InserterComponent);
        var p = default(InserterPose);
        using var bytes = new MemoryStream(f.SerializedState());
        using var r = new BinaryReader(bytes);
        s.Import(r, ref p, f.Factory.entityPool);
        p.Import(r);
        Need(s.Equals(f.Sorter) && p.Equals(f.Pose) && bytes.Position == bytes.Length, "native import did not preserve serialized state");
        f.Factory.ReadObjectConn(S, 0, out bool output, out int target, out int slot);
        Need(output && target == s.insertTarget && slot == ASlot, "native import would need to correct output target");
        f.Factory.ReadObjectConn(S, 1, out output, out target, out slot);
        Need(!output && target == s.pickTarget && slot == BSlot, "native import would need to correct input target");
        f.Sorter = s;
        f.Pose = p;
        f.FeedBelt(1, 3);
        f.Step(30);
        BoxContains(f.Box, 1, 3);
    }

    private static void CannotPrepare(NativeFixture f)
        => Need(!DetachedReversal.TryPrepare(f.Factory, S, f.Model, out _, out _), "unsafe state accepted");
    private static void Empty(NativeFixture f)
        => Need(f.Sorter.itemId == 0 && f.Sorter.itemCount == 0 && f.Sorter.itemInc == 0 && f.Sorter.stackCount == 0, "sorter holds cargo");
    private static void BoxContains(StorageComponent b, int count, int inc)
        => Need(b.GetItemCount(Iron, out int actualInc) == count && actualInc == inc, $"box expected {count}/{inc} got {b.GetItemCount(Iron)}/{actualInc}");
    private static void Same(CommitStatus status, CommitResult result)
        => Need(status == result.Status, $"expected {status}, got {result.Status}: {result.Failure}");
    private static void Same<T>(T expected, T actual) => Need(object.Equals(expected, actual), $"expected {expected}; got {actual}");
    private static void Need(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }

    private sealed class FaultAt : IReversalState
    {
        private readonly DetachedReversal state;
        private readonly int stage;
        internal FaultAt(DetachedReversal state, int stage) => (this.state, this.stage) = (state, stage);
        public bool MatchesBefore() => state.MatchesBefore();
        public void ApplyTargets() { state.ApplyTargets(); Fault(1); }
        public void ApplyPose() { state.ApplyPose(); Fault(2); }
        public void ApplyCargoPolicy() { state.ApplyCargoPolicy(); Fault(3); }
        public bool MatchesAfter() { Fault(4); return state.MatchesAfter(); }
        public bool TryRestore() => state.TryRestore();
        private void Fault(int i) { if (i == stage) throw new InvalidOperationException("deliberate fixture fault"); }
    }
}
