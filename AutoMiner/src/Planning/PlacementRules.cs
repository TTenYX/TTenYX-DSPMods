namespace AutoMiner.Planning;

internal readonly struct PlacementRules
{
    internal const int DefaultSmallMinimum = 4;
    internal const int MinSmallMinimum = 1, MaxSmallMinimum = 15;
    internal const bool DefaultAllowOutsideRange = true;
    internal const bool DefaultReplaceExistingMiners = false;
    internal const bool DefaultDenseSmallMiners = false, DefaultRestoreBuried = true;
    // When enabled, only two-machine outcomes may be accepted for a deposit.
    internal const bool DefaultReuseLarge = true;

    internal int SmallMinimum { get; }
    internal bool AllowOutsideRange { get; }
    internal bool ReplaceExistingMiners { get; }
    internal bool AllowDistantRemoval { get; }
    internal bool DenseSmallMiners { get; }
    internal bool RestoreBuried { get; }
    internal bool ReuseLarge { get; }

    internal PlacementRules(int smallMinimum, bool allowOutsideRange, bool replaceExistingMiners = DefaultReplaceExistingMiners,
        bool allowDistantRemoval = false, bool denseSmallMiners = DefaultDenseSmallMiners, bool restoreBuried = DefaultRestoreBuried,
        bool reuseLarge = DefaultReuseLarge)
    {
        SmallMinimum = System.Math.Clamp(smallMinimum, MinSmallMinimum, MaxSmallMinimum);
        AllowOutsideRange = allowOutsideRange;
        ReplaceExistingMiners = replaceExistingMiners;
        AllowDistantRemoval = replaceExistingMiners && allowDistantRemoval;
        DenseSmallMiners = denseSmallMiners;
        RestoreBuried = restoreBuried;
        ReuseLarge = reuseLarge;
    }

    internal PlacementRules ForMultiplayer(bool batch) =>
        new(SmallMinimum, allowOutsideRange: batch, denseSmallMiners: !batch && DenseSmallMiners,
            restoreBuried: false, reuseLarge: false);

    internal static PlacementRules ForPlanet(bool replace, bool reuseLarge = DefaultReuseLarge) =>
        new(DefaultSmallMinimum, true, replace, allowDistantRemoval: true, restoreBuried: false, reuseLarge: reuseLarge);

    internal bool AcceptsRemoval(int roots, int removals) => roots == 0 ? removals == 0 : ReplaceExistingMiners && removals >= roots;

    internal int MinimumFor(bool smallMiner) => smallMiner ? SmallMinimum : 1;

    internal static int SmallLayoutSlots(int targets, bool dense) => dense
        ? (int)System.Math.Clamp(targets * 2L, 16, 40)
        : System.Math.Clamp(targets, 1, 12);

    internal static bool CanQueue(bool inRange, bool allowOutsideRange, bool originalCheckerReady) =>
        originalCheckerReady && (inRange || allowOutsideRange);

    internal static bool PreservesReplacement(bool smallToSmall, bool retainsEveryOldNode, int oldBindings, int newBindings) =>
        retainsEveryOldNode && (!smallToSmall || newBindings >= oldBindings);
}
