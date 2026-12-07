using System;

namespace SorterReverser.Core;

// SaveCurrentGame is synchronous in stock DSP. Also serialize the entry/exit bookkeeping
// against a mod invoking that same API from another thread or from inside a render patch.
internal sealed class CommitGate
{
    private readonly object sync = new object();
    private int saves;
    private bool committing;
    private object? refusedWorld;

    internal bool BeginCommit()
    {
        lock (sync)
        {
            if (committing || saves != 0) return false;
            committing = true;
            return true;
        }
    }

    internal void EndCommit(object? failedWorld = null)
    {
        lock (sync)
        {
            if (failedWorld is not null) refusedWorld = failedWorld;
            committing = false;
        }
    }

    internal bool BeginSave(object? world)
    {
        lock (sync)
        {
            if (committing || (world is not null && ReferenceEquals(world, refusedWorld))) return false;
            saves++;
            return true;
        }
    }

    internal void EndSave()
    {
        lock (sync) { if (saves > 0) saves--; }
    }
}
