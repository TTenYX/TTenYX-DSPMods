using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using AutoMiner.Planning;
using UnityEngine;

namespace AutoMiner;

internal sealed partial class OreWork
{
    private const int StrictTransportCount = 32;
    private const int StrictSiteCacheLimit = 96;
    private Task<StrictPairSearch.Cursor> strictBuild;
    private Task<StrictPairSearch.Pair[]> strictBatch;
    private StrictPairSearch.Cursor strictCursor;
    private StrictPairSearch.Pair[] strictProposals;
    private int strictOffset;
    private readonly Dictionary<int, VerifiedSite> strictCache = new();
    private readonly Queue<int> strictCacheOrder = new();
    private readonly HashSet<int> strictDead = new();
    private readonly HashSet<(int, int)> strictRejectedPairs = new();
    private StrictChoice strictBest;
    private float strictRadius, strictRange;
    private Vector3 strictPlayerPos;
    private ulong strictScene;
    private bool strictGround, strictUpperViolation;
    private int strictCells;
    private long strictSand, strictWaitTick = -1;
    private readonly Stopwatch strictWatch = new();
    private long strictNoteAt;
    private int strictBatches;

    private bool RebuildSingle => reuseRemoval != null;
    private bool KeepAnchor => !RebuildSingle && retainedFootprint != null;
    private int[] RequiredOldNodes => RebuildSingle ? retainedFootprint.OreIds : Array.Empty<int>();

    private sealed class StrictChoice
    {
        internal readonly StrictPairSearch.Pair Pair;
        internal readonly VerifiedSite First, Second;
        internal readonly PairScore Score;
        internal StrictChoice(StrictPairSearch.Pair pair, VerifiedSite first, VerifiedSite second, PairScore score) =>
            (Pair, First, Second, Score) = (pair, first, second, score);
    }

    private void BeginStrictSearch(OreSample[] samples)
    {
        strictRadius = planet.realRadius + 0.2f;
        var center = VerifiedSite.ToNum(aim);
        var radius = strictRadius;
        var required = RequiredOldNodes;
        var preview = LocalBoxes(desc.buildColliders, false);
        var body = LocalBoxes(desc.colliders, true);
        StrictPairSearch.FixedSite anchor = null;
        if (KeepAnchor)
        {
            var old = previousUse.Large[0].Stamp;
            var oldDesc = LDB.models.Select(old.Model)?.prefabDesc ?? desc;
            var q = old.Rotation;
            anchor = new StrictPairSearch.FixedSite(VerifiedSite.ToNum(old.Position), new System.Numerics.Quaternion(q.x, q.y, q.z, q.w),
                retainedFootprint.OreIds, LocalBoxes(oldDesc.buildColliders, false), LocalBoxes(oldDesc.colliders, true));
        }
        // Every copied target must participate in the optimistic bound.
        var captured = new HashSet<int>();
        foreach (var ore in samples) if (ore.Target) captured.Add(ore.Id);
        if (!captured.SetEquals(targets)) throw new InvalidOperationException("Strict pair snapshot omitted a target vein.");
        var token = cancel.Token;
        strictBuild = Task.Run(() => StrictPairSearch.Build(samples, center, radius, preview, body, required, anchor, token), token);
    }

    private bool TickStrictSearch()
    {
        if (strictWaitTick == GameMain.gameTick) return false;
        if (strictBuild != null)
        {
            if (!strictBuild.IsCompleted) return false;
            strictCursor = strictBuild.GetAwaiter().GetResult();
            strictBuild = null;
            if (!StrictPriorUse()) return StrictInterrupted("target or old miner changed before validation");
            var bounds = new Bounds(initialNodes[targetOrder[0]].normalized * strictRadius, Vector3.zero);
            foreach (var p in initialNodes.Values) bounds.Encapsulate(p.normalized * strictRadius);
            // Every generated body is within the 20 m normalized support of a
            // selected vein. NativeSurvey adds its own prefab collider padding.
            bounds.Expand(2f * 20.01f * strictRadius / 200f);
            if (KeepAnchor) bounds.Encapsulate(retainedFootprint.Data.pos);
            survey = new NativeSurvey(player, planet, item, desc, click, bounds, trackScene: true);
            strictScene = survey.SceneSignature;
            strictPlayerPos = player.position;
            strictRange = player.mecha.buildArea;
            strictGround = restoration == null && AutoMinerPlugin.FoundationEnabled;
            if (strictGround)
            {
                strictCells = FoundationWork.Stock(player);
                strictSand = player.sandCount;
            }
            AutoMinerPlugin.Note($"reuse strict search: planet={planet.id}, seed={targetOrder[0]}, targets={targets.Count}, poses={strictCursor.CandidateCount}, positions={strictCursor.PositionCount}, anchored={KeepAnchor}, rebuild={RebuildSingle}, elapsed={elapsed.ElapsedMilliseconds}ms");
            strictWatch.Start();
            strictNoteAt = 0;
            return QueueStrictBatch(1);
        }
        if (strictBatch != null)
        {
            if (!strictBatch.IsCompleted)
            {
                StrictProgress(strictWatch.ElapsedMilliseconds);
                return false;
            }
            strictProposals = strictBatch.GetAwaiter().GetResult();
            strictBatch = null;
            strictOffset = 0;
            if (!StrictSceneStillCurrent()) return StrictInterrupted("scene changed while searching");
            if (strictProposals.Length == 0)
            {
                AutoMinerPlugin.Note($"reuse strict no pair: seed={targetOrder[0]}, batches={strictBatches}, visited={strictCursor.BlocksVisited}, tested={strictCursor.PairTests}, excluded={strictCursor.ExcludedCount}, elapsed={strictWatch.ElapsedMilliseconds}ms");
                return FinishStrictSearch();
            }
            if (++strictBatches % 8 == 0 || strictWatch.ElapsedMilliseconds > 2500 && strictNoteAt == 0)
                AutoMinerPlugin.Note($"reuse strict probe: seed={targetOrder[0]}, batches={strictBatches}, proposals={strictProposals.Length}, checked={nativeChecks}, tested={strictCursor.PairTests}, best={(strictBest == null ? "none" : strictBest.Score.Bindings + "/" + strictBest.Score.Shared)}, elapsed={strictWatch.ElapsedMilliseconds}ms");
        }

        var frame = Stopwatch.StartNew();
        var before = nativeChecks;
        // No fixed deadline for the job. Only this frame's native work is bounded.
        while (strictOffset < strictProposals.Length && nativeChecks - before < 11 && frame.Elapsed.TotalMilliseconds < 3.5)
        {
            var draft = strictProposals[strictOffset++];
            var upper = new PairScore(draft.Bindings, draft.Shared);
            // The next unvisited bound (and therefore every later bound) cannot
            // beat the measured incumbent. Scores are independent of visit order.
            if (strictBest != null && !upper.BetterThan(strictBest.Score)) return FinishStrictSearch();
            if (strictDead.Contains(draft.First.Index) || strictDead.Contains(draft.Second.Index)) continue;
            var first = draft.First.Index < 0 ? retainedFootprint : ProbeStrict(draft.First);
            if (first == null) continue;
            var second = ProbeStrict(draft.Second);
            if (strictUpperViolation) return StrictInterrupted("native bindings exceeded detached bound");
            if (!ScoreStrictPair(first, second, out var actual)) continue;
            if (actual.BetterThan(upper)) return StrictInterrupted("native pair score exceeded detached bound");
            if (strictBest == null || actual.BetterThan(strictBest.Score)) strictBest = new StrictChoice(draft, first, second, actual);
            if (actual.Equals(upper)) return FinishStrictSearch();
        }
        return strictOffset < strictProposals.Length ? false : QueueStrictBatch(StrictTransportCount);
    }

    private void StrictProgress(long elapsedMs)
    {
        if (elapsedMs < 2500 || elapsedMs - strictNoteAt < 2500) return;
        strictNoteAt = elapsedMs;
        AutoMinerPlugin.Note($"reuse strict running: seed={targetOrder[0]}, visited={strictCursor.BlocksVisited}, pairs={strictCursor.PairsYielded}, tested={strictCursor.PairTests}, excluded={strictCursor.ExcludedCount}, checked={nativeChecks}, elapsed={elapsedMs}ms");
        // Long proofs must not look like a dead button: show live counts, not a fake ETA.
        if (batchCurrent == null && elapsedMs >= 5000)
            AutoMinerPlugin.Notify($"双机搜索仍在进行：已检查 {nativeChecks} 个落点。按 Esc 可取消。",
                $"Pair search still running: {nativeChecks} poses checked. Press Esc to cancel.");
    }

    private bool QueueStrictBatch(int count)
    {
        var solver = strictCursor;
        var denied = strictRejectedPairs;
        var token = cancel.Token;
        strictBatch = Task.Run(() =>
        {
            var poses = new List<StrictPairSearch.Pair>(count);
            while (poses.Count < count && solver.TryNext(out var pair, token))
                if (!denied.Contains(PairKey(pair))) poses.Add(pair);
            return poses.ToArray();
        }, token);
        return false;
    }

    private static (int, int) PairKey(StrictPairSearch.Pair pair) =>
        (Math.Min(pair.First.Index, pair.Second.Index), Math.Max(pair.First.Index, pair.Second.Index));

    private VerifiedSite ProbeStrict(StrictPairSearch.Candidate candidate)
    {
        if (strictCache.TryGetValue(candidate.Index, out var cached)) return cached;
        var p = VerifiedSite.ToUnity(candidate.Up) * strictRadius;
        // Use the exact stock pose for which the detached bound was computed.
        var pose = new SurveyPose(p, Maths.SphericalRotation(p, candidate.Yaw));
        var site = Validate(pose, RebuildSingle ? reuseRemovalIds : removals, allowGround: strictGround);
        if (site == null)
        {
            if (strictDead.Count < 4)
                AutoMinerPlugin.Note($"reuse strict pose rejected: index={candidate.Index}, bindings={candidate.Bindings}, native={lastCondition}, reason={survey?.LastRejection}");
            strictDead.Add(candidate.Index);
            strictCursor.Exclude(candidate.Index);
            return null;
        }
        strictUpperViolation |= site.OreIds.Length > candidate.Bindings;
        // Native prebuilds carry 2,048 station parameters apiece. Eviction does
        // not remove a pose from the search, it only makes us revalidate it.
        if (strictCacheOrder.Count >= StrictSiteCacheLimit) strictCache.Remove(strictCacheOrder.Dequeue());
        strictCache.Add(candidate.Index, site);
        strictCacheOrder.Enqueue(candidate.Index);
        return site;
    }

    private bool StrictMaterials(VerifiedSite a, VerifiedSite b) =>
        (long)a.GroundCells + b.GroundCells <= strictCells && (long)a.GroundSand + b.GroundSand <= strictSand;

    private bool ScoreStrictPair(VerifiedSite first, VerifiedSite second, out PairScore score)
    {
        score = default;
        if (first == null || second == null) return false;
        if ((first.NeedsGround || second.NeedsGround) && (!strictGround || !StrictMaterials(first, second))) return false;
        return TryPairScore(first, second, RequiredOldNodes, out score);
    }

    internal static bool TryPairScore(VerifiedSite first, VerifiedSite second, int[] required, out PairScore score)
    {
        score = default;
        return first != null && second != null && !first.Intersects(second) &&
            PairScore.TryMeasure(first.OreIds, second.OreIds, required, out score);
    }

    private bool StrictStableNodes() => GameMain.isRunning && WorldSame && SnapshotMatches();

    private bool StrictPriorUse()
    {
        if (!StrictStableNodes()) return false;
        var use = DepositUse.Capture(factory, targets, false);
        if (!previousUse.MatchesAdvanced(use)) return false;
        if (!RebuildSingle) return true;
        var old = use.Large[0];
        return old.Removable && WorldOps.CanRetireIsolated(factory, old.Stamp) &&
            WorldOps.SameRemoval(reuseRemoval, WorldOps.PreviewRemoval(player, factory, reuseRemoval, reuseRules.AllowDistantRemoval));
    }

    private bool StrictSceneStillCurrent()
    {
        if (!StrictStableNodes() || (restoration == null && strictGround != AutoMinerPlugin.FoundationEnabled) ||
            (!rules.AllowOutsideRange && (!strictPlayerPos.Equals(player.position) || strictRange != player.mecha.buildArea)) ||
            (strictGround && (strictCells != FoundationWork.Stock(player) || strictSand != player.sandCount))) return false;
        survey.RefreshScene();
        return strictScene == survey.SceneSignature;
    }

    private bool FinishStrictSearch()
    {
        if (!StrictSceneStillCurrent() || !StrictPriorUse()) return StrictInterrupted("scene changed before committing the ranked pair");
        if (strictBest == null)
        {
            ReuseMachines = retainedFootprint == null ? 0 : 1;
            Blocked($"strict pair exhausted; checked={nativeChecks}; testedPairs={strictCursor.PairTests}; excluded={strictCursor.ExcludedCount}");
            if (batchCurrent == null) AutoMinerPlugin.Notify("本轮搜索范围内未找到可施工的双机方案，未铺设矿机。",
                "No buildable pair was found within this search domain. No miner was queued.");
            return true;
        }
        var best = strictBest;
        AutoMinerPlugin.Note($"reuse strict plan: planet={planet.id}, seed={targetOrder[0]}, bindings={best.Score.Bindings}, shared={best.Score.Shared}, checked={nativeChecks}, testedPairs={strictCursor.PairTests}, verifiedRank=True, elapsed={elapsed.ElapsedMilliseconds}ms");
        return CommitStrictPair(best);
    }

    private bool CommitStrictPair(StrictChoice best)
    {
        var roots = reuseRemoval ?? new List<WorldOps.ObjectStamp>();
        var masked = RebuildSingle ? reuseRemovalIds : removals;
        var sites = KeepAnchor ? new List<VerifiedSite> { best.Second } : new List<VerifiedSite> { best.First, best.Second };
        var stagedIds = new int[sites.Count];
        if (!CheckAll(masked, strictGround)) return Retry("pair changed during preflight");
        for (var i = 0; i < sites.Count; ++i)
        {
            if (!sites[i].NeedsGround) continue;
            if (!LayFoundation(sites[i].Data.pos, out var reason))
            {
                if (FoundationWork.TakeWarn() && FoundationWork.Shortfall(player, out var zh, out var en)) AutoMinerPlugin.Notify(zh, en);
                return StrictInterrupted("foundation=" + reason);
            }
            ++foundations;
            RefreshSnapshot();
            if (!StrictStableNodes() || !CheckAll(masked, strictGround)) return StrictInterrupted("pair changed after laying foundation");
        }
        if (!StrictPriorUse() || !CheckAll(masked, false)) return Retry("pair did not pass final preflight");
        if (restoration != null && !restoration.Publish()) return StrictInterrupted("buried veins changed");

        WorldOps.TopUp(player, factory, item.ID, sites.Count);
        var result = WorldOps.StageStrictPair(player, factory, roots, sites, RebuildSingle ? reuseRules : rules,
            StrictPriorUse, RebuildSingle ? AfterRemoval : null, Prepare,
            (i, id, _) => stagedIds[i] = id, CheckStaged);
        if (result.Queued == sites.Count) return RecordStrictPair(best.Score, result.Queued, result.Removed);
        if (result.SafeToRetry) return Retry("pair not accepted; staging rolled back");
        return StrictInterrupted("pair submission stopped", result.Removed);

        bool Matches(VerifiedSite first, VerifiedSite second) => ScoreStrictPair(first, second, out var score) && score.Equals(best.Score);
        bool CheckAll(HashSet<int> ignored, bool allowGround)
        {
            for (var i = 0; i < sites.Count; ++i)
            {
                var live = Validate(new SurveyPose(sites[i].Data), ignored, allowGround: allowGround);
                if (live == null) return false;
                sites[i] = live;
            }
            return KeepAnchor ? Matches(retainedFootprint, sites[0]) : Matches(sites[0], sites[1]);
        }
        bool AfterRemoval()
        {
            survey.RefreshScene();
            return StrictStableNodes() && CheckAll(removals, false);
        }
        VerifiedSite Prepare(int index)
        {
            if (!StrictStableNodes()) return null;
            // Never hide A or the protected anchor from B's real native check.
            survey.RefreshScene();
            var site = Validate(new SurveyPose(sites[index].Data), removals);
            if (site == null) return null;
            var matches = KeepAnchor ? Matches(retainedFootprint, site) :
                index == 0 ? Matches(site, sites[1]) : Matches(sites[0], site);
            return matches ? site : null;
        }
        bool CheckStaged()
        {
            if (!StrictStableNodes()) return false;
            var current = DepositUse.Capture(factory, targets, false).Large;
            if (current.Count != 2) return false;
            if (KeepAnchor && !current.Exists(x => x.Stamp.Equals(previousUse.Large[0].Stamp))) return false;
            foreach (var id in stagedIds) if (id <= 0 || !current.Exists(x => x.Stamp.Id == -id)) return false;
            return Matches(Body(current[0]), Body(current[1]));
        }
        bool Retry(string why)
        {
            if (foundations != 0 || restoration?.Published == true || !StrictPriorUse() || !StrictSceneStillCurrent()) return StrictInterrupted(why);
            AutoMinerPlugin.Note($"reuse strict retry: seed={targetOrder[0]}, native={lastCondition}, reason={why}");
            if (stagedIds[0] > 0) strictWaitTick = GameMain.gameTick; // Let vanilla retire drone targets before reusing an ID.
            strictRejectedPairs.Add(PairKey(best.Pair));
            strictBest = null;
            strictCursor.Rewind();
            return QueueStrictBatch(1);
        }
    }

    private static VerifiedSite Body(DepositUse.ExistingLarge miner, PrefabDesc model) => new VerifiedSite(
        new PrebuildData { pos = miner.Stamp.Position, rot = miner.Stamp.Rotation }, miner.Nodes.ToArray(), model, checkLargeFootprints: true);

    private VerifiedSite Body(DepositUse.ExistingLarge miner) => Body(miner, LDB.models.Select(miner.Stamp.Model)?.prefabDesc ?? desc);

    private bool RecordStrictPair(PairScore expected, int queued, bool rebuilt)
    {
        if (!WorldSame) return StrictInterrupted("world changed after submission", rebuilt);
        var actual = DepositUse.Capture(factory, targets, false);
        ReuseMachines = actual.Large.Count;
        ReuseDismantled = rebuilt;
        if (ReuseMachines != 2 || !ScoreStrictPair(Body(actual.Large[0]), Body(actual.Large[1]), out var score) || !expected.Equals(score))
            return StrictInterrupted($"pair readback did not preserve the approved score; machines={ReuseMachines}", rebuilt);
        ReuseShared = score.Shared;
        TargetNodes = targets.Count;
        CoveredNodes = actual.Retained.Count;
        Uncovered.Clear();
        foreach (var id in targetOrder) if (!actual.Retained.Contains(id)) Uncovered.Add(id);
        BatchOutcome = BatchResult.Placed;
        var built = 0;
        foreach (var machine in actual.Large) if (!machine.Pending) ++built;
        AutoMinerPlugin.Note($"reuse strict result: planet={planet.id}, seed={targetOrder[0]}, queued={queued}, machines=2, built={built}, bindings={score.Bindings}, shared={score.Shared}, covered={CoveredNodes}/{TargetNodes}, rebuilt={rebuilt}");
        if (batchCurrent == null)
            AutoMinerPlugin.Notify($"矿簇已有 2 台大矿机（本次安排 {queued} 台），共享 {score.Shared} 个矿点，累计覆盖 {score.Bindings} 点次。",
                $"Two advanced miners ({queued} newly queued) share {score.Shared} veins, for {score.Bindings} total bindings.");
        return true;
    }

    private bool StrictInterrupted(string reason, bool removed = false)
    {
        BatchOutcome = BatchResult.Interrupted;
        AutoMinerPlugin.Warn($"reuse strict interrupted: planet={planet.id}, seed={targetOrder[0]}, removed={removed}, foundations={foundations}, native={lastCondition}, reason={reason}");
        if (removed) AutoMinerPlugin.Notify("双机铺设中断，旧大矿机已回收。请检查现场和日志，不要重复触发。",
            "Pair placement stopped after the old advanced miner was removed. Check the site and log before retrying.");
        else if (batchCurrent == null) AutoMinerPlugin.Notify("双机铺设中断，请检查现场和日志。",
            "Pair placement stopped. Check the site and the log.");
        return true;
    }
}
