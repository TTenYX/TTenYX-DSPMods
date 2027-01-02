using System;
using System.Collections.Generic;

namespace AutoMiner;

internal sealed class QueuedMiner
{
    internal OreWork Job;
    internal readonly string LabelZh, LabelEn;

    internal QueuedMiner(OreWork job, string labelZh, string labelEn)
    {
        Job = job;
        LabelZh = labelZh;
        LabelEn = labelEn;
    }

    internal string Label(bool chinese) => chinese ? LabelZh : LabelEn;
}

// FIFO of independent single-site targets. OreWork objects are captured when
// Alt+Q is pressed (including that press's rule settings); the plugin ticks
// one target at a time, waits for its automatic grid round, and never relies
// on the held tool or panel visibility.
internal sealed class OrderedTargetQueue<T> where T : class
{
    internal const int Capacity = 16;
    internal const float TimeoutSeconds = 10f;

    internal sealed class Entry
    {
        internal readonly T Item;
        internal readonly HashSet<int> Veins;
        internal bool CoverPending;

        internal Entry(T item, IEnumerable<int> veins)
        {
            Item = item;
            Veins = new HashSet<int>(veins ?? Array.Empty<int>());
        }
    }

    internal enum AddResult { Added, Duplicate, Full }

    private readonly Queue<Entry> pending = new();
    private readonly List<Entry> all = new();

    internal Entry Current { get; private set; }
    internal int Success { get; private set; }
    internal int Skipped { get; private set; }
    internal float Elapsed { get; private set; }
    internal bool Active => Current != null || pending.Count > 0;
    internal bool HasCurrentJob => Current != null && !Current.CoverPending;
    internal bool WaitingCover => Current != null && Current.CoverPending;
    internal int PendingCount => pending.Count;
    internal int Outstanding => (Current != null ? 1 : 0) + pending.Count;
    internal int Processed => Success + Skipped;
    internal int Total => Processed + Outstanding;
    internal int CurrentOrdinal => Processed + 1;
    internal bool TimedOut => HasCurrentJob && Elapsed >= TimeoutSeconds;
    internal IReadOnlyList<Entry> Entries => all;

    internal AddResult Add(T item, IEnumerable<int> veins)
    {
        var candidate = new Entry(item, veins);
        foreach (var entry in all)
            foreach (var vein in candidate.Veins)
                if (entry.Veins.Contains(vein)) return AddResult.Duplicate;
        if (Outstanding >= Capacity) return AddResult.Full;
        all.Add(candidate);
        if (Current == null)
        {
            Current = candidate;
            Elapsed = 0f;
        }
        else pending.Enqueue(candidate);
        return AddResult.Added;
    }

    internal void MarkCoverPending()
    {
        if (Current != null) Current.CoverPending = true;
    }

    // Returns the next target that became current, or null when the queue is done.
    internal T CompleteCurrent(bool success)
    {
        if (Current == null) return null;
        if (success) ++Success; else ++Skipped;
        all.Remove(Current);
        Current = pending.Count > 0 ? pending.Dequeue() : null;
        Elapsed = 0f;
        return Current?.Item;
    }

    internal void Advance(float seconds)
    {
        if (HasCurrentJob) Elapsed += Math.Max(0f, seconds);
    }

    internal void Reset()
    {
        pending.Clear();
        all.Clear();
        Current = null;
        Success = Skipped = 0;
        Elapsed = 0f;
    }
}
