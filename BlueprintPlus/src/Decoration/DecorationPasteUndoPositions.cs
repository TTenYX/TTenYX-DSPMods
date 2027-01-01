using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BlueprintPlus.BulkRemoval;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.Decoration
{
    /// <summary>
    /// Tracks only decorations from paste Undo records. A native BuildFinally
    /// height write may advance the expected pose, but never changes the recorded
    /// blueprint or weakens the pose checks used by bulk removal.
    /// </summary>
    internal static class DecorationPasteUndoPositions
    {
        private sealed class Watch
        {
            internal readonly WeakReference<DecorationVegetationSnapshot> Snapshot;
            internal Vector3 Position;
            internal bool Observed;

            internal Watch(DecorationVegetationSnapshot snapshot)
            {
                Snapshot = new WeakReference<DecorationVegetationSnapshot>(snapshot);
                Position = snapshot.Pos;
            }
        }

        private sealed class FactoryWatches
        {
            internal readonly Dictionary<int, Watch> ById = new Dictionary<int, Watch>();
            private int _sweepAt = 256;

            internal void Put(DecorationVegetationSnapshot snap)
            {
                if (ById.Count >= _sweepAt)
                {
                    var expired = new List<int>();
                    foreach (var pair in ById)
                        if (!pair.Value.Snapshot.TryGetTarget(out _)) expired.Add(pair.Key);
                    foreach (int id in expired) ById.Remove(id);
                    _sweepAt = Math.Max(256, ById.Count * 2);
                }
                ById[snap.Id] = new Watch(snap);
            }
        }

        private static ConditionalWeakTable<PlanetFactory, FactoryWatches> _watches = new ConditionalWeakTable<PlanetFactory, FactoryWatches>();
        private static bool _canObserve;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var invalidate = new HarmonyMethod(AccessTools.Method(typeof(DecorationPasteUndoPositions), nameof(BeforeRemove)))
                    { priority = Priority.First };
                // These native methods both recycle the slot directly. Reform
                // revert can then copy stock vegetation in without calling Add.
                harmony.Patch(AccessTools.Method(typeof(PlanetFactory), nameof(PlanetFactory.RemoveVegeData)), prefix: invalidate);
                harmony.Patch(AccessTools.Method(typeof(PlanetFactory), nameof(PlanetFactory.RemoveVegeWithComponents)), prefix: invalidate);
                _canObserve = true;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("undo-height-recycle", "Paste Undo slot invalidation unavailable; keeping the original pose check", e);
            }
        }

        internal static void Reset()
        {
            _canObserve = false;
            _watches = new ConditionalWeakTable<PlanetFactory, FactoryWatches>();
        }

        internal static void Track(PlanetFactory factory, DecorationVegetationSnapshot snapshot)
        {
            if (!_canObserve || factory == null) return;
            try
            {
                FactoryWatches watches = _watches.GetValue(factory, _ => new FactoryWatches());
                lock (watches) watches.Put(snapshot);
            }
            catch (Exception e) { DecorationLog.ErrorOnce("undo-height-track", "Paste Undo pose watch could not be recorded", e); }
        }

        private static void BeforeRemove(PlanetFactory __instance, int id)
        {
            if (!_watches.TryGetValue(__instance, out FactoryWatches watches)) return;
            lock (watches) watches.ById.Remove(id);
        }

        internal static void Observe(PlanetFactory factory, int id, Vector3 position)
        {
            if (!_canObserve || factory == null || !_watches.TryGetValue(factory, out FactoryWatches watches)) return;
            lock (watches)
            {
                if (!watches.ById.TryGetValue(id, out Watch watch) || !watch.Snapshot.TryGetTarget(out var snap)) return;
                if (!DecorationCodec.IsFinite(position) || !DecorationRuntime.IsLiveVege(factory, id)) return;
                ref VegeData live = ref factory.vegePool[id];
                if (live.original || !DecorationCodec.IsFinite(live.pos) ||
                    !DecorationSnapshotUtil.MatchesPose(snap, watch.Position, live.id, live.protoId, live.modelIndex,
                        live.pos, live.rot, live.scl)) return;
                watch.Position = position;
                watch.Observed = true;
            }
        }

        internal static bool Matches(PlanetFactory factory, DecorationVegetationSnapshot snapshot, DecorationVegetationSnapshot live)
        {
            // Preserve existing exact matching, including a plant restored by
            // an intervening dismantle Undo. A different pose needs positive
            // evidence of the native write for this still-allocated slot.
            if (DecorationSnapshotUtil.SameIdentity(snapshot, live)) return true;
            if (!_canObserve || factory == null || snapshot == null || live == null || live.IsOriginal ||
                !DecorationCodec.IsFinite(live.Pos) || !_watches.TryGetValue(factory, out FactoryWatches watches)) return false;
            lock (watches)
            {
                return watches.ById.TryGetValue(snapshot.Id, out Watch watch) && watch.Observed &&
                    watch.Snapshot.TryGetTarget(out var tracked) && ReferenceEquals(tracked, snapshot) &&
                    DecorationSnapshotUtil.MatchesPose(snapshot, watch.Position, live.Id, live.ProtoId, live.ModelIndex,
                        live.Pos, live.Rot, live.Scl);
            }
        }
    }
}
