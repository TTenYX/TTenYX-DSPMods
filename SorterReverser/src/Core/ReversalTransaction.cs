using System;
using System.Collections.Generic;

namespace SorterReverser.Core;

internal interface IReversalState
{
    bool MatchesBefore();
    void ApplyTargets();
    void ApplyPose();
    void ApplyCargoPolicy();
    bool MatchesAfter();
    bool TryRestore();
}

internal enum CommitStatus { Reversed, Stale, RolledBack, RollbackFailed }

internal readonly struct CommitResult
{
    internal readonly CommitStatus Status;
    internal readonly Exception? Failure;

    internal CommitResult(CommitStatus status, Exception? failure = null) => (Status, Failure) = (status, failure);
}

internal static class ReversalTransaction
{
    internal static CommitResult Run(ConnectionPlan connections, IReversalState state)
    {
        try
        {
            if (!connections.Matches(reversed: false) || !state.MatchesBefore())
                return new CommitResult(CommitStatus.Stale);
        }
        catch (Exception ex) { return new CommitResult(CommitStatus.Stale, ex); }

        var journal = new WriteJournal();
        bool attemptedState = false;
        try
        {
            connections.Apply(journal);
            if (!connections.Matches(reversed: true))
                throw new InvalidOperationException("Connection readback did not match the exact swap.");
            attemptedState = true;
            state.ApplyTargets();
            state.ApplyPose();
            state.ApplyCargoPolicy();
            if (!state.MatchesAfter() || !connections.Matches(reversed: true))
                throw new InvalidOperationException("Final readback did not match the prepared state.");
            return new CommitResult(CommitStatus.Reversed);
        }
        catch (Exception failure)
        {
            var errors = new List<Exception> { failure };
            // Restore reciprocal links before the live adapter refreshes the original display.
            bool restoredGraph = journal.Restore(errors);
            bool restoredState = !attemptedState;
            if (attemptedState)
            {
                try { restoredState = state.TryRestore(); }
                catch (Exception ex) { errors.Add(ex); }
            }

            try { restoredGraph &= connections.Matches(reversed: false); }
            catch (Exception ex) { restoredGraph = false; errors.Add(ex); }
            try { restoredState &= state.MatchesBefore(); }
            catch (Exception ex) { restoredState = false; errors.Add(ex); }
            return new CommitResult(restoredState && restoredGraph ? CommitStatus.RolledBack : CommitStatus.RollbackFailed,
                errors.Count == 1 ? failure : new AggregateException(errors));
        }
    }
}

// A journal entry is recorded before a write so a throw after the write is also recoverable.
internal sealed class WriteJournal
{
    private readonly List<(IConnectionTable Table, int Index, int Old, int New)> entries =
        new List<(IConnectionTable, int, int, int)>(8);

    internal void Write(IConnectionTable table, int index, int oldValue, int newValue)
    {
        if (table.Read(index) != oldValue)
            throw new InvalidOperationException($"Connection cell {index} changed before write.");
        entries.Add((table, index, oldValue, newValue));
        table.Write(index, newValue);
        if (table.Read(index) != newValue)
            throw new InvalidOperationException($"Connection cell {index} did not retain the write.");
    }

    internal bool Restore(List<Exception> errors)
    {
        bool complete = true;
        for (int i = entries.Count - 1; i >= 0; --i)
        {
            var entry = entries[i];
            try
            {
                int current = entry.Table.Read(entry.Index);
                if (current == entry.Old) continue;
                if (current != entry.New)
                {
                    errors.Add(new InvalidOperationException($"Connection cell {entry.Index} no longer belongs to the transaction."));
                    complete = false;
                    continue;
                }
                entry.Table.Write(entry.Index, entry.Old);
                if (entry.Table.Read(entry.Index) != entry.Old) complete = false;
            }
            catch (Exception ex)
            {
                errors.Add(ex);
                complete = false;
            }
        }
        return complete;
    }
}
