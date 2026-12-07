using System;
using SorterReverser.Core;
using UnityEngine;

namespace SorterReverser.Game;

// Synchronous, single-sorter edit at the settled GameLogic.LogicFrame boundary.
internal sealed class LiveReversal : IReversalState
{
    private static readonly Quaternion OutputRole = new Quaternion(0f, 1f, 0f, 0f);
    private static readonly Quaternion InverseOutputRole = new Quaternion(0f, -1f, 0f, 0f);
    private readonly SorterSelection selection;
    private readonly bool discard;
    private readonly Func<bool> canWrite;
    private readonly LiveDerivedState derived;
    private readonly EntityData before, after;
    private readonly InserterPose oldPose, newPose;
    private readonly InserterComponent oldSorter, newTargets, newSorter;
    private readonly AnimData[] animations;
    private readonly AnimData oldAnim, newAnim;
    private bool cargoAttempted;

    private LiveReversal(SorterSelection selection, bool discard, Func<bool> canWrite, LiveDerivedState derived,
        EntityData before, EntityData after, InserterPose oldPose, InserterPose newPose, InserterComponent oldSorter)
    {
        this.selection = selection;
        this.discard = discard;
        this.canWrite = canWrite;
        this.derived = derived;
        (this.before, this.after, this.oldPose, this.newPose, this.oldSorter) = (before, after, oldPose, newPose, oldSorter);
        newTargets = oldSorter;
        newTargets.pickTarget = selection.Insert.Port.Entity;
        newTargets.pickTargetTypedId = selection.Insert.TypedId;
        newTargets.pickOffset = SorterSelection.PickupOffset(selection.Insert, selection.Pick);
        newTargets.insertTarget = selection.Pick.Port.Entity;
        newTargets.insertTargetTypedId = selection.Pick.TypedId;
        newTargets.insertOffset = selection.Pick.Offset;
        newTargets.careNeeds = selection.Pick.CareNeeds;
        animations = selection.Factory.entityAnimPool;
        oldAnim = animations[selection.EntityId];
        newAnim = oldAnim;
        newSorter = newTargets;
        if (discard)
        {
            newSorter.itemId = 0;
            newSorter.itemCount = 0;
            newSorter.itemInc = 0;
            newSorter.stackCount = 0;
            newSorter.stage = EInserterStage.Picking;
            newSorter.time = 0;
        }
        // The default gate already requires an idle/empty hand. Bidirectional animation can
        // still show the item just delivered in this tick; don't render it in reverse.
        newAnim.state = 0;
        newAnim.time = 0f;
        if (oldSorter.bidirectional) newAnim.prepare_length = 0f;
    }

    internal static bool IsReady(InserterComponent s) => VanillaRules.AtSafePoint(s.bidirectional,
        s.stage == EInserterStage.Picking, s.time, s.itemId, s.itemCount, s.itemInc, s.stackCount);

    internal static bool TryPrepare(SorterSelection choice, bool discard, Func<bool> canWrite,
        out LiveReversal? state, out string reason)
    {
        state = null;
        if (!canWrite() || !choice.IsCurrent()) { reason = "selection changed"; return false; }
        PlanetFactory f = choice.Factory;
        int id = choice.EntityId;
        InserterComponent s = choice.System.inserterPool[choice.InserterId];
        if ((!discard && !IsReady(s)) || (uint)s.stage > (uint)EInserterStage.Returning || !Endpoint.Has(f.entityAnimPool, id))
        { reason = "sorter is not at a safe point"; return false; }
        EntityData before = f.entityPool[id];
        InserterPose oldPose = choice.System.inserterPosePool[choice.InserterId];
        EntityData after = before;
        after.pos = oldPose.pos2;
        after.rot = oldPose.rot2 * InverseOutputRole;
        after.alt = after.pos.magnitude;
        after.simpleHash.InitHashBits(after.pos.x, after.pos.y, after.pos.z);
        InserterPose newPose = oldPose;
        newPose.pos2 = before.pos;
        newPose.rot2 = before.rot * OutputRole;
        newPose.t1 = choice.Insert.PoseType;
        newPose.t2 = choice.Pick.PoseType;
        if (!LiveDerivedState.TryPrepare(f, id, s, before, after, oldPose, newPose, out var derived, out reason) || derived is null)
            return false;
        state = new LiveReversal(choice, discard, canWrite, derived, before, after, oldPose, newPose, s);
        return true;
    }

    internal CommitResult Commit() => ReversalTransaction.Run(selection.Connections, this);

    private ref EntityData Entity => ref selection.Factory.entityPool[selection.EntityId];
    private ref InserterComponent Sorter => ref selection.System.inserterPool[selection.InserterId];
    private ref InserterPose Pose => ref selection.System.inserterPosePool[selection.InserterId];
    private ref AnimData Animation => ref animations[selection.EntityId];
    private bool OwnsPools() => selection.MatchesIdentity() && ReferenceEquals(selection.Factory.entityAnimPool, animations);

    public bool MatchesBefore() => OwnsPools() && selection.IsCurrent() && Entity.Equals(before) &&
        Sorter.Equals(oldSorter) && Pose.Equals(oldPose) && Animation.Equals(oldAnim) && derived.MatchesBefore();

    public void ApplyTargets()
    {
        if (!canWrite() || !OwnsPools()) throw new InvalidOperationException("reversal lost write authority");
        // Inner native setters maintain typed IDs without performing two premature GPU updates.
        // The offsets already passed the original no-clamp checks; flags/needs are set explicitly.
        ref InserterComponent s = ref Sorter;
        s.SetInsertTarget(newTargets.insertTarget, selection.Factory.entityPool);
        s.SetPickTarget(newTargets.pickTarget, selection.Factory.entityPool);
        s.insertOffset = newTargets.insertOffset;
        s.pickOffset = newTargets.pickOffset;
        s.careNeeds = newTargets.careNeeds;
        if (!s.Equals(newTargets)) throw new InvalidOperationException("native target readback failed");
    }

    public void ApplyPose()
    {
        Pose = newPose;
        ref EntityData entity = ref Entity;
        entity.pos = after.pos;
        entity.rot = after.rot;
        entity.alt = after.alt;
        entity.simpleHash = after.simpleHash;
        derived.Apply();
    }

    public void ApplyCargoPolicy()
    {
        if (!canWrite() || !OwnsPools() || !selection.Connections.Matches(true) || !selection.SameEndpoints() ||
            !Sorter.Equals(newTargets) || !Animation.Equals(oldAnim) || !Pose.Equals(newPose) || !derived.MatchesAfter())
            throw new InvalidOperationException("new state changed before cargo and rendering commit");
        cargoAttempted = true;
        if (discard) WriteCargo(ref Sorter, newSorter);
        WriteAnimation(ref Animation, newAnim);
        derived.Refresh();
    }

    public bool MatchesAfter()
    {
        EntityData expected = after;
        expected.hashAddress = derived.AfterHashAddress;
        expected.colliderId = derived.AfterColliderId;
        return canWrite() && OwnsPools() && Entity.Equals(expected) && Pose.Equals(newPose) && Sorter.Equals(newSorter) &&
            Animation.Equals(newAnim) && selection.SameEndpoints() && derived.MatchesAfter();
    }

    public bool TryRestore()
    {
        if (!OwnsPools()) return false;
        ref EntityData entity = ref Entity;
        entity.pos = before.pos;
        entity.rot = before.rot;
        entity.alt = before.alt;
        entity.simpleHash = before.simpleHash;
        entity.hashAddress = before.hashAddress;
        entity.colliderId = before.colliderId;
        Pose = oldPose;
        ref InserterComponent s = ref Sorter;
        s.insertTarget = oldSorter.insertTarget;
        s.insertTargetTypedId = oldSorter.insertTargetTypedId;
        s.insertOffset = oldSorter.insertOffset;
        s.pickTarget = oldSorter.pickTarget;
        s.pickTargetTypedId = oldSorter.pickTargetTypedId;
        s.pickOffset = oldSorter.pickOffset;
        s.careNeeds = oldSorter.careNeeds;
        if (cargoAttempted)
        {
            if (discard) WriteCargo(ref s, oldSorter);
            WriteAnimation(ref Animation, oldAnim);
        }
        return derived.Restore();
    }

    private static void WriteCargo(ref InserterComponent target, InserterComponent value)
    {
        target.itemId = value.itemId;
        target.itemCount = value.itemCount;
        target.itemInc = value.itemInc;
        target.stackCount = value.stackCount;
        target.stage = value.stage;
        target.time = value.time;
    }

    private static void WriteAnimation(ref AnimData target, AnimData value)
    {
        target.state = value.state;
        target.time = value.time;
        target.prepare_length = value.prepare_length;
    }
}
