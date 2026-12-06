namespace AutoMiner.Planning;

internal readonly struct PlacementRules
{
    internal const int DefaultSmallMinimum = 4;
    internal const int MinSmallMinimum = 1, MaxSmallMinimum = 15;
    internal const bool DefaultAllowOutsideRange = true;
    internal const bool DefaultReplaceExistingMiners = false;

    internal int SmallMinimum { get; }
    internal bool AllowOutsideRange { get; }
    internal bool ReplaceExistingMiners { get; }
    internal bool AllowDistantRemoval { get; }

    internal PlacementRules(int smallMinimum, bool allowOutsideRange, bool replaceExistingMiners = DefaultReplaceExistingMiners,
        bool allowDistantRemoval = false)
    {
        SmallMinimum = System.Math.Clamp(smallMinimum, MinSmallMinimum, MaxSmallMinimum);
        AllowOutsideRange = allowOutsideRange;
        ReplaceExistingMiners = replaceExistingMiners;
        AllowDistantRemoval = replaceExistingMiners && allowDistantRemoval;
    }

    internal static PlacementRules ForPlanet(bool replace) => new(DefaultSmallMinimum, true, replace, allowDistantRemoval: true);

    internal bool AcceptsRemoval(int roots, int removals) => roots == 0 ? removals == 0 : ReplaceExistingMiners && removals >= roots;

    internal int MinimumFor(bool smallMiner) => smallMiner ? SmallMinimum : 1;

    internal static bool CanQueue(bool inRange, bool allowOutsideRange, bool originalCheckerReady) =>
        originalCheckerReady && (inRange || allowOutsideRange);

    internal static bool PreservesReplacement(bool smallToSmall, bool retainsEveryOldNode, int oldBindings, int newBindings) =>
        retainsEveryOldNode && (!smallToSmall || newBindings >= oldBindings);
}
