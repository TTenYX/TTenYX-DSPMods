using System;
using System.Collections.Generic;

namespace AutoMiner.Planning;

internal static class BuildBatch
{
    internal enum Result { Rejected, Created, Uncertain }

    // No world mutation before the stock/state gate. Once native demolition starts,
    // only unspent materials are recoverable; this is not a world transaction.
    internal static int Submit(int count, int reclaimed, Func<(bool Taken, int Inc)> take,
        Func<bool> check, Func<int, bool> reclaim, Func<bool> remove, Func<int, Result> place, Action<int> giveBack)
    {
        if (count <= 0 || reclaimed < 0 || reclaimed > count || (reclaimed > 0 && remove == null)) return 0;
        var reserved = new Queue<int>(count);
        var created = 0;
        try
        {
            for (var i = 0; i < count - reclaimed; ++i)
            {
                var unit = take();
                if (!unit.Taken) return 0;
                reserved.Enqueue(unit.Inc);
            }
            if (!check()) return 0;
            for (var i = 0; i < reclaimed; ++i)
            {
                if (!reclaim(i)) return 0;
                reserved.Enqueue(0);
            }
            if (remove != null && !remove()) return 0;
            for (var i = 0; i < count; ++i)
            {
                var inc = reserved.Dequeue();
                var result = place(i);
                if (result == Result.Rejected) reserved.Enqueue(inc);
                if (result != Result.Created) break;
                ++created;
            }
            return created;
        }
        finally
        {
            // If the native create throws, the currently dispatched unit may already
            // be represented by a prebuild. Never refund a unit of uncertain ownership.
            while (reserved.Count > 0) giveBack(reserved.Dequeue());
        }
    }
}
