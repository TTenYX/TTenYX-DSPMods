using System;

namespace AutoMiner.Planning;

// The two primary objectives are lexicographic. The shared count is the ID
// intersection, not the number of veins on the whole planet nor a size gate.
internal readonly struct PairScore : IEquatable<PairScore>
{
    internal readonly int Bindings, Shared;
    internal PairScore(int bindings, int shared) => (Bindings, Shared) = (bindings, shared);

    internal bool BetterThan(PairScore other) => Bindings > other.Bindings ||
        (Bindings == other.Bindings && Shared > other.Shared);
    public bool Equals(PairScore other) => Bindings == other.Bindings && Shared == other.Shared;
    public override bool Equals(object value) => value is PairScore score && Equals(score);
    public override int GetHashCode() => unchecked(Bindings * 397 ^ Shared);

    // NativeSurvey and DepositUse supply sorted, duplicate-free vein IDs.
    internal static bool TryMeasure(int[] a, int[] b, int[] required, out PairScore score)
    {
        score = default;
        if (a == null || b == null || a.Length == 0 || b.Length == 0) return false;
        if (required != null)
            foreach (var id in required)
                if (Array.BinarySearch(a, id) < 0 && Array.BinarySearch(b, id) < 0) return false;
        score = new PairScore(a.Length + b.Length, CountShared(a, b));
        return true;
    }

    internal static int CountShared(int[] a, int[] b)
    {
        var i = 0;
        var j = 0;
        var shared = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i] < b[j]) ++i;
            else if (a[i] > b[j]) ++j;
            else { ++shared; ++i; ++j; }
        }
        return shared;
    }
}
