using System.Collections.Generic;

namespace BlueprintTweaks
{
    /// <summary>
    /// Pure batch accounting used by <see cref="RemoveHelper"/>. A requested
    /// object counts as deleted only after the game's dismantle call returned
    /// true; skipped objects and failed calls never make a batch complete.
    /// </summary>
    public sealed class DismantleResult
    {
        public DismantleResult(int requested)
        {
            Requested = requested;
        }

        public int Requested { get; }
        public List<int> DeletedIds { get; } = new List<int>();
        public List<int> FailedIds { get; } = new List<int>();
        /// <summary>Legacy union of everything that was not deleted: excluded + stale + already gone.</summary>
        public List<int> SkippedIds { get; } = new List<int>();
        /// <summary>Policy/filter exclusions (e.g. station exclusion, feature disabled).</summary>
        public List<int> ExcludedIds { get; } = new List<int>();
        /// <summary>Identity mismatch before the live call.</summary>
        public List<int> StaleIds { get; } = new List<int>();
        /// <summary>Planned item that was already absent (before or after the call): not an error.</summary>
        public List<int> AlreadyGoneIds { get; } = new List<int>();
        public int DeletedVegetationCount { get; set; }
        public int FailedVegetationCount { get; set; }
        public int AlreadyGoneVegetationCount { get; set; }
        public int ExcludedVegetationCount { get; set; }

        /// <summary>Legacy strict meaning: every requested id was deleted and nothing failed.</summary>
        public bool Complete => DeletedIds.Count == Requested && FailedIds.Count == 0;

        /// <summary>
        /// New accounting: no failure, no stale/excluded item. Already-gone
        /// planned items are tolerated (nothing to delete is not an error).
        /// </summary>
        public bool Clean => FailedIds.Count == 0 && StaleIds.Count == 0 && ExcludedIds.Count == 0;
    }

    public enum DragReleaseAction
    {
        None,
        Continue,
        Cancel,
        Commit
    }

    /// <summary>
    /// Release/cancel decisions for F3 drag removal. A normal left-button
    /// release always ends the selection, including a stationary click; only
    /// an open query dialog (or a lost cursor with no release yet) keeps it.
    /// </summary>
    public static class DragReleasePolicy
    {
        public static DragReleaseAction Decide(
            bool isSelecting,
            bool waitingForPlayerInput,
            bool cancelReleased,
            bool confirmReleased,
            bool explicitConfirm,
            bool cursorValid)
        {
            if (!isSelecting || waitingForPlayerInput)
            {
                return DragReleaseAction.None;
            }

            if (cancelReleased)
            {
                return DragReleaseAction.Cancel;
            }

            if (confirmReleased || (explicitConfirm && cursorValid))
            {
                return DragReleaseAction.Commit;
            }

            return DragReleaseAction.Continue;
        }
    }
}
