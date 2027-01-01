using System;
using System.Collections.Generic;

namespace BlueprintPlus.BulkRemoval
{
    /// <summary>Result of one precheck (before any live call is made).</summary>
    public enum PrecheckStatus
    {
        Ready = 0,
        AlreadyGone = 1,
        Stale = 2,
        Excluded = 3
    }

    /// <summary>One classified removal item (building, prebuild or vegetation).</summary>
    public sealed class RemovalRecord
    {
        public int Id;
        /// <summary>"building", "prebuild", "vegetation".</summary>
        public string Kind = "building";
        public RemovalOutcome Outcome;
        public RemovalPhase Phase;
        public string Detail;
    }

    /// <summary>
    /// Pure bookkeeping for one removal run. DeletedNow is the ONLY outcome
    /// that may enter an undo payload; AlreadyGone is not an error.
    /// </summary>
    public sealed class RemovalLedger
    {
        private readonly List<RemovalRecord> _records = new List<RemovalRecord>();

        public IReadOnlyList<RemovalRecord> Records => _records;

        public int Count(RemovalOutcome outcome)
        {
            int count = 0;
            for (int i = 0; i < _records.Count; i++) if (_records[i].Outcome == outcome) count++;
            return count;
        }

        public int DeletedNowCount => Count(RemovalOutcome.DeletedNow);
        public int AlreadyGoneCount => Count(RemovalOutcome.AlreadyGone);
        public int ExcludedCount => Count(RemovalOutcome.Excluded);
        public int StaleCount => Count(RemovalOutcome.Stale);
        public int FailedCount => Count(RemovalOutcome.Failed);
        public int TotalCount => _records.Count;

        /// <summary>True when nothing failed and nothing was stale/excluded.</summary>
        public bool Clean => FailedCount == 0 && StaleCount == 0 && ExcludedCount == 0;

        public RemovalRecord Add(int id, string kind, RemovalOutcome outcome, RemovalPhase phase, string detail = null)
        {
            var record = new RemovalRecord { Id = id, Kind = kind ?? "building", Outcome = outcome, Phase = phase, Detail = detail };
            _records.Add(record);
            return record;
        }

        public List<int> Ids(RemovalOutcome outcome)
        {
            var ids = new List<int>();
            for (int i = 0; i < _records.Count; i++)
                if (_records[i].Outcome == outcome) ids.Add(_records[i].Id);
            return ids;
        }

        /// <summary>Ids that were really deleted by this run (buildings/prebuilds only).</summary>
        public List<int> DeletedBuildingIds()
        {
            var ids = new List<int>();
            for (int i = 0; i < _records.Count; i++)
            {
                RemovalRecord r = _records[i];
                if (r.Outcome == RemovalOutcome.DeletedNow && r.Kind != "vegetation") ids.Add(r.Id);
            }
            return ids;
        }
    }

    public static class RemovalClassification
    {
        /// <summary>
        /// Classifies an item before the live call. <paramref name="excluded"/>
        /// is a policy decision (station exclusion, disabled feature...).
        /// </summary>
        public static PrecheckStatus Precheck(bool present, bool sameIdentity, bool excluded)
        {
            if (excluded) return PrecheckStatus.Excluded;
            if (!present) return PrecheckStatus.AlreadyGone;
            if (!sameIdentity) return PrecheckStatus.Stale;
            return PrecheckStatus.Ready;
        }

        /// <summary>
        /// Classifies the result of a live delete call:
        /// true return = DeletedNow; false/exception = AlreadyGone only when the
        /// object is really absent afterwards, otherwise Failed.
        /// </summary>
        public static RemovalOutcome AfterCall(bool returnedTrue, bool threw, bool presentAfter)
        {
            if (returnedTrue) return RemovalOutcome.DeletedNow;
            if (!presentAfter) return RemovalOutcome.AlreadyGone;
            return RemovalOutcome.Failed;
        }

        public static PrecheckStatus ToPrecheck(RemovalOutcome outcome)
        {
            switch (outcome)
            {
                case RemovalOutcome.AlreadyGone: return PrecheckStatus.AlreadyGone;
                case RemovalOutcome.Stale: return PrecheckStatus.Stale;
                case RemovalOutcome.Excluded: return PrecheckStatus.Excluded;
                default: return PrecheckStatus.Ready;
            }
        }
    }
}
