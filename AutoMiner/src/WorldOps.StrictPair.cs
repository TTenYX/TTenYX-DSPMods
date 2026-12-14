using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AutoMiner.Planning;

namespace AutoMiner;

internal static partial class WorldOps
{
    internal readonly struct StrictPairResult
    {
        internal readonly int Queued;
        internal readonly bool Removed, SafeToRetry;

        internal StrictPairResult(int queued, bool removed, bool safeToRetry) =>
            (Queued, Removed, SafeToRetry) = (queued, removed, safeToRetry);
    }

    private sealed class StrictSlot
    {
        internal bool Paid, Refundable;
        internal int Inc;
        internal bool White;
        internal int[] Token;
        internal ObjectStamp Stamp;
        internal PrebuildData Plan;
        internal int HashAddress;
        internal int Id => -Stamp.Id;
        internal bool Finishing, Finished, Boost;
    }

    private static bool strictStageActive;

    // Main thread only. The caller preflights the full plan, and Prepare checks each
    // pose against the live scene without masking any previously staged prebuild.
    // The callbacks must not mutate the world. On a clean rollback with staged IDs,
    // retry only after the native construction tick has cleared its recycled targets.
    internal static StrictPairResult StageStrictPair(Player player, PlanetFactory f, List<ObjectStamp> roots,
        List<VerifiedSite> sites, PlacementRules rules, Func<bool> stillRequested, Func<bool> checkClearedSite,
        Func<int, VerifiedSite> prepareSite, Action<int, int, bool> recordGhost, Func<bool> validateStaged = null)
    {
        if (strictStageActive || player == null || f == null || roots == null || sites == null ||
            stillRequested == null || prepareSite == null || sites.Count < 1 || sites.Count > 2 || roots.Count > 1 ||
            (roots.Count != 0 && (sites.Count != 2 || roots[0].Proto != Large || roots[0].Id <= 0 ||
                checkClearedSite == null || !rules.AcceptsRemoval(1, 1)))) return default;

        var count = sites.Count;
        var planetId = f.planet?.id ?? 0;
        var replacing = roots.Count == 1;
        var old = replacing ? roots[0] : default;
        var slots = new StrictSlot[count];
        for (var i = 0; i < count; ++i) slots[i] = new StrictSlot();
        var accepted = false;
        var removed = false;
        var interrupted = false;
        string reason = null;

        strictStageActive = true;
        try
        {
            try
            {
                if (Stage()) return new StrictPairResult(count, removed, false);
            }
            catch (Exception ex) { Fault(accepted ? "finish" : "stage", ex); }
            finally
            {
                // Once the complete stage has been accepted, vanilla finalization
                // may have changed terrain/entities. Never roll that phase back.
                if (!accepted) RollBack();
            }

            var retry = !interrupted && !accepted && !removed && CurrentFactory();
            var details = $"strict miner stage rejected: planet={planetId}, wanted={count}, removed={removed}, retry={retry}, reason={reason}";
            if (retry) AutoMinerPlugin.Trace(details);
            else AutoMinerPlugin.Warn(details);
            return new StrictPairResult(0, removed, retry);
        }
        finally { strictStageActive = false; }

        bool Stage()
        {
            var proto = LDB.items.Select(Large);
            if (proto == null || !proto.IsEntity || !proto.CanBuild) return Reject("invalid miner prototype", unsafeState: true);
            if (!CheckRequest()) return Reject("request or preflight changed");

            // Unlike BuildBatch's one-at-a-time dispatch, keep the exact real
            // funding (including inc) until the entire prebuild stage is accepted.
            // The one authorized old body funds A before any stock or virtual units.
            var architect = CheatEnablerCompat.ArchitectMode;
            var finish = architect || CheatEnablerCompat.InstantBuild;
            for (var i = replacing ? 1 : 0; i < count; ++i)
            {
                if (architect) continue;
                if (!CurrentFactory()) return Reject("factory changed during reservation", unsafeState: true);
                var before = Stock(player, Large);
                var slot = slots[i];
                if (before == 0)
                {
                    slot.White = true;
                    continue;
                }
                if (before < 0 || !TakeOne(player, Large, out var inc) || Stock(player, Large) != before - 1)
                    return Reject("real stock debit not confirmed", unsafeState: true);
                slot.Paid = slot.Refundable = true;
                slot.Inc = inc;
            }
            if (!CheckRequest()) return Reject("request or preflight changed after reservation");

            if (replacing)
            {
                if (!SameRemoval(roots, PreviewRemoval(player, f, roots, rules.AllowDistantRemoval)) || !CurrentFactory() ||
                    !CanRetireIsolated(f, old)) return Reject("old miner is no longer isolated/authorized");
                bool retired;
                try { retired = ConsumeBuiltAsset(player, f, old, rules.AllowDistantRemoval); }
                finally
                {
                    // DismantleFinally returns contents but never the body. Credit
                    // the body only when its slot really became empty, even if a
                    // later native notification threw. A recycled slot is uncertain.
                    if (old.Id < f.entityPool?.Length && f.entityPool[old.Id].id == 0)
                        removed = slots[0].Paid = slots[0].Refundable = true;
                }
                if (!retired || !removed || !CurrentFactory()) return Reject("old miner retirement unconfirmed", unsafeState: true);
                RefreshStrictColliders(f);
                if (!checkClearedSite()) return Reject("cleared sites rejected");
            }

            for (var i = 0; i < count; ++i)
            {
                if (!CurrentFactory() || (i > 0 && !StrictGhostMatches(f, slots[0], requireBuildCollider: true)))
                    return Reject("factory or first staged miner changed", unsafeState: true);
                var site = prepareSite(i);
                if (!CurrentFactory() || (i > 0 && !StrictGhostMatches(f, slots[0], requireBuildCollider: true)))
                    return Reject("factory or first staged miner changed during native check", unsafeState: true);
                if (!CanStage(site)) return Reject($"native site {i + 1} rejected");
                sites[i] = site;

                var slot = slots[i];
                slot.Plan = site.Data;
                slot.Plan.itemRequired = slot.White ? 1 : 0;
                slot.Plan.parameters = (int[])site.Data.parameters.Clone();
                var data = slot.Plan;
                // Vanilla copies the struct into its slot, retaining this freshly
                // cloned array. The reference is a birth token even when IDs,
                // colliders or model handles are later recycled at the same pose.
                data.parameters = slot.Token = (int[])slot.Plan.parameters.Clone();
                slot.Refundable = false; // No refund for a dispatched, unproven spawn.
                var id = f.AddPrebuildDataWithComponents(data);
                if (id <= 0 || !CurrentFactory() || !TryObject(f, -id, out var stamp) ||
                    !ReferenceEquals(f.prebuildPool[id].parameters, slot.Token) || !MatchesPrebuild(f, id, slot.Plan, slot.White))
                    return Reject($"site {i + 1} spawn unconfirmed ({id})", unsafeState: true);
                slot.Stamp = stamp;
                slot.HashAddress = f.prebuildPool[id].hashAddress;
                if (!StrictGhostMatches(f, slot, requireBuildCollider: true))
                    return Reject($"site {i + 1} has no intact build collider", unsafeState: true);
                recordGhost?.Invoke(i, id, slot.White);
                if (i + 1 < count && CurrentFactory()) RefreshStrictColliders(f);
            }

            if (!AllOwned()) return Reject("staged prebuild changed", unsafeState: true);
            if (validateStaged != null && !validateStaged()) return Reject("complete stage rejected");
            if (!AllOwned()) return Reject("staged prebuild changed during final check", unsafeState: true);
            accepted = true;

            // Both real colliders were available to the native checks before any
            // CE construction. Instant build consumes only funded ghosts and may
            // flatten; no further native preview/replanning after this point.
            var speed = AutoMinerPlugin.MinerSpeedEnabled;
            foreach (var slot in slots)
                if (speed || finish) StrictCompletion.Track(f, slot, speed);
            if (!finish) return true;
            foreach (var slot in slots)
            {
                if (slot.White || slot.Finished) continue;
                if (!CurrentFactory() || !StrictGhostMatches(f, slot, requireBuildCollider: true))
                    return Reject("accepted prebuild changed before finish", unsafeState: true);
                f.BuildFinally(player, slot.Id);
                if (!slot.Finished) return Reject("accepted prebuild finish unconfirmed", unsafeState: true);
            }
            if (!CurrentFactory()) return Reject("factory changed during finish", unsafeState: true);
            foreach (var slot in slots)
                if (!slot.Finished && !StrictGhostMatches(f, slot, requireBuildCollider: true))
                    return Reject("accepted pending prebuild changed during finish", unsafeState: true);
            return true;
        }

        bool CurrentPlayer() => GameMain.data == f.gameData && GameMain.mainPlayer == player;
        bool CurrentFactory() => CurrentPlayer() && player.factory == f && GameMain.localPlanet == f.planet &&
            f.planet?.factory == f && f.planet.factoryLoaded && f.planet.physics != null;

        bool CheckRequest()
        {
            if (!CurrentFactory() || !GameMain.isRunning || !stillRequested() || !CurrentFactory() || sites.Count != count ||
                roots.Count != (replacing ? 1 : 0) || (replacing && (!roots[0].Equals(old) || !CanRetireIsolated(f, old) ||
                    (!rules.AllowDistantRemoval && !InReach(player, old.Position))))) return false;
            foreach (var site in sites)
                if (!CanStage(site)) return false;
            return true;
        }

        bool CanStage(VerifiedSite site)
        {
            if (site == null || site.NeedsGround || site.OreIds == null || site.OreIds.Length < rules.MinimumFor(false)) return false;
            var data = site.Data;
            var start = MineralParameterOffset(Large);
            if (data.protoId != Large || data.itemRequired != 0 || data.isDestroyed || data.filterId <= 0 ||
                data.parameters == null || data.paramCount != start + site.OreIds.Length || data.paramCount > data.parameters.Length ||
                !CanQueue(player, data.pos, rules.AllowOutsideRange)) return false;
            foreach (var id in site.OreIds)
                if (!TryVein(f, id, out var ore) || ore.type == EVeinType.Oil || !Visible(f.planet, ore) ||
                    ore.productId != data.filterId || Array.IndexOf(data.parameters, id, start, site.OreIds.Length) < 0) return false;
            return true;
        }

        bool AllOwned()
        {
            if (!CurrentFactory()) return false;
            foreach (var slot in slots)
                if (!StrictGhostMatches(f, slot, requireBuildCollider: true)) return false;
            return true;
        }

        void RollBack()
        {
            var refresh = false;
            for (var i = count - 1; i >= 0; --i)
            {
                var slot = slots[i];
                if (slot.Id == 0) continue;
                try
                {
                    if (!CurrentFactory() || !StrictGhostMatches(f, slot, requireBuildCollider: false))
                    {
                        Reject($"rollback ownership lost for prebuild {slot.Id}", unsafeState: true);
                        continue;
                    }
                    // Do not use the dismantle tool: it auto-refunds green ghosts
                    // at inc=0, including CE's virtual units. This call refunds none.
                    f.RemovePrebuildWithComponents(slot.Id);
                    if (!StrictPrebuildSlotEmpty(f, slot.Id))
                    {
                        Reject($"rollback removal unconfirmed for prebuild {slot.Id}", unsafeState: true);
                        continue;
                    }
                    slot.Refundable = slot.Paid;
                    refresh = true;
                }
                catch (Exception ex) { Fault($"rollback prebuild {slot.Id}", ex); }
            }
            if (refresh)
            {
                try
                {
                    if (CurrentFactory()) RefreshStrictColliders(f);
                    else Reject("factory changed during rollback", unsafeState: true);
                }
                catch (Exception ex) { Fault("rollback collider refresh", ex); }
            }
            foreach (var slot in slots)
            {
                if (!slot.Refundable) continue;
                slot.Refundable = false; // Never retry a refund that may have taken effect.
                try
                {
                    if (CurrentPlayer()) player.TryAddItemToPackage(Large, 1, slot.Inc, true);
                    else Reject("refund owner changed", unsafeState: true);
                }
                catch (Exception ex) { Fault("refund", ex); }
            }
        }

        bool Reject(string why, bool unsafeState = false)
        {
            if (reason == null || (unsafeState && !interrupted)) reason = why;
            interrupted |= unsafeState;
            return false;
        }

        void Fault(string action, Exception ex)
        {
            Reject(action + " threw", unsafeState: true);
            AutoMinerPlugin.Warn($"strict miner {action}: {ex}");
        }
    }

    private static bool StrictPrebuildSlotEmpty(PlanetFactory f, int id) =>
        id > 0 && id < f.prebuildPool?.Length && f.prebuildPool[id].id == 0;

    private static void RefreshStrictColliders(PlanetFactory f)
    {
        f.planet.physics.SetPlanetPhysicsColliderDirty();
        f.planet.physics.RefreshColliders();
    }

    private static bool StrictGhostMatches(PlanetFactory f, StrictSlot slot, bool requireBuildCollider)
    {
        var id = slot.Id;
        if (id <= 0 || !Still(f, slot.Stamp) || !MatchesPrebuild(f, id, slot.Plan, slot.White) ||
            f.prebuildConnPool == null || id >= f.prebuildConnPool.Length / 16 || HasConnection(f, -id)) return false;
        ref var ghost = ref f.prebuildPool[id];
        if (!ReferenceEquals(ghost.parameters, slot.Token) || ghost.hashAddress != slot.HashAddress ||
            ghost.builderLaunched || ghost.ruinId != 0 || ghost.extraInfoId != 0) return false;
        // Native cleanup follows the whole chain, not just its first build shape.
        var collider = ghost.colliderId;
        var hasBuild = false;
        var chunks = f.planet.physics.colChunks;
        for (var i = 0; collider > 0 && i < 64; ++i)
        {
            var chunk = collider >> 20;
            var index = collider & 0xFFFFF;
            if (chunks == null || chunk >= chunks.Length || index == 0) return false;
            var pool = chunks[chunk]?.colliderPool;
            if (pool == null || index >= pool.Length) return false;
            ref var shape = ref pool[index];
            if (shape.idType == 0 || shape.objId != id || shape.objType != EObjectType.Prebuild) return false;
            hasBuild |= shape.isForBuild;
            collider = shape.link;
        }
        return collider == 0 && (!requireBuildCollider || hasBuild);
    }

    // Legacy speed follow-up assumes prebuild and entity IDs are equal. The native
    // pools are independent; use the actual build event for strict ghosts only.
    private sealed class StrictCompletion
    {
        private static readonly ConditionalWeakTable<PlanetFactory, StrictCompletion> Tracked = new();
        private readonly PlanetFactory factory;
        private readonly Dictionary<int, StrictSlot> pending = new();

        private StrictCompletion(PlanetFactory factory)
        {
            this.factory = factory;
            factory.onPrebuildChange += OnPrebuildChange;
        }

        internal static void Track(PlanetFactory factory, StrictSlot slot, bool boost)
        {
            // The game clears global factory events on world reload. Rebind
            // idempotently for the current world instead of a one-shot type cctor.
            PlanetFactory.onFactoryBuildEntity -= OnBuilt;
            PlanetFactory.onFactoryBuildEntity += OnBuilt;
            slot.Boost = boost;
            Tracked.GetValue(factory, f => new StrictCompletion(f)).pending[slot.Id] = slot;
        }

        private void OnPrebuildChange(int id, int change)
        {
            if ((change != 1 && change != -1) || !pending.TryGetValue(id, out var slot)) return;
            // Removal fires while the ghost is still present. A later create in
            // the same slot invalidates even an identical-looking old ticket.
            var pool = factory.prebuildPool;
            if (change == -1 && id > 0 && id < pool?.Length && ReferenceEquals(pool[id].parameters, slot.Token) &&
                MatchesPrebuild(factory, id, slot.Plan, allowUnfunded: pool[id].itemRequired == 1)) slot.Finishing = true;
            else pending.Remove(id);
        }

        private static void OnBuilt(PlanetFactory factory, int entityId, int prebuildId)
        {
            if (factory == null || !Tracked.TryGetValue(factory, out var tracker) ||
                !tracker.pending.TryGetValue(prebuildId, out var slot)) return;
            tracker.pending.Remove(prebuildId);
            if (!slot.Finishing || !StrictPrebuildSlotEmpty(factory, prebuildId) || GameMain.data != factory.gameData ||
                entityId <= 0 || factory.entityPool == null || !TryObject(factory, entityId, out var entity) ||
                entity.Proto != Large || entity.Model != slot.Plan.modelIndex ||
                !entity.Position.Equals(slot.Plan.pos) || !entity.Rotation.Equals(slot.Plan.rot)) return;
            slot.Finished = true;
            if (!slot.Boost || AutoMinerPlugin.MinerSpeedEntry == null) return;
            try { MinerSpeed.Apply(factory, entityId); }
            catch (Exception ex) { AutoMinerPlugin.Warn($"strict miner speed follow-up skipped: {ex.Message}"); }
        }
    }
}
