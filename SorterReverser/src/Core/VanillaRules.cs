namespace SorterReverser.Core;

internal static class VanillaRules
{
    // Both FactorySystem target setters bound the sample to [4, pathLength - 6].
    // The stored offset is relative to this belt's pivot, not its flow direction.
    internal static bool TryKeepBeltSample(int segmentStart, int segmentLength, int pivotOffset,
        int pathLength, short offset, out int sample)
    {
        sample = 0;
        long end = (long)segmentStart + segmentLength;
        if (segmentStart < 0 || segmentLength <= 0 || end > pathLength ||
            pivotOffset < 0 || pivotOffset >= segmentLength)
            return false;
        long center = (long)segmentStart + pivotOffset + offset;
        if (center < 4 || center > (long)pathLength - 6)
            return false;
        // BuildTool_Inserter may interpolate the physical pose into the next sample,
        // but the operation center is the index of the current interval, not its end.
        if (center < segmentStart || center >= end)
            return false;
        sample = (int)center;
        return true;
    }

    internal static bool AtSafePoint(bool bidirectional, bool picking, int time,
        int itemId, int itemCount, int itemInc, int stackCount)
        => itemId == 0 && itemCount == 0 && itemInc == 0 && stackCount == 0 &&
           (bidirectional || (picking && time == 0));
}
