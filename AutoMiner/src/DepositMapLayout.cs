using System;

namespace AutoMiner;

internal readonly struct DepositMapFit
{
    internal DepositMapFit(float scale, float originX, float originY) => (Scale, OriginX, OriginY) = (scale, originX, originY);
    internal float Scale { get; }
    internal float OriginX { get; }
    internal float OriginY { get; }
    internal (float X, float Y) Project(float x, float y) => (OriginX + x * Scale, OriginY - y * Scale);
}

// UI units from the confirmed preview. All coordinates are top-left; the
// world projection fit is shared by the grid, contour mesh, nodes and miners.
internal readonly struct DepositMapLayout
{
    internal const float Side = 12f, Gap = 16f, AsideWidth = 212f, StackBelow = 560f;
    internal const float HeaderHeight = 41f, SectionY = 46f, PlotTop = 70f, HintHeight = 18f;
    internal const float MinPaneHeight = 416f, RowHeight = 24f;
    internal const float HeaderCountWidth = 104f, HeaderTextGap = 8f;
    internal const float NorthLeftFromRight = 32f, NorthWidth = 24f, NorthTop = 9f, NorthHeight = 32f;
    internal const float RulerHeight = 22f, RulerScaleX = 12f, RulerScaleLabelOffset = 6f, RulerScaleLabelWidth = 52f;
    internal const float PadLeft = 24f, PadRight = 59f, PadTop = 24f, PadBottom = 42f;
    internal const float MaxScale = 20f, LargestBadgeRadius = 17f;
    // Approved visual marker size (not a collision-scale claim). Change
    // NodeDiscDiameter alone to 64f for the larger pass; rim, hit and legend
    // sizes derive from it.
    internal const float NodeDiscDiameter = 32f;
    internal const float NodeDiscMinRim = 2f, NodeLegendGap = 6f, NodeHitPadding = 4f;
    internal static float NodeRim => Math.Max(NodeDiscMinRim, NodeDiscDiameter / 16f);
    internal static float NodeVisualDiameter => NodeDiscDiameter + 2f * NodeRim;
    internal static float NodeHitDiameter => NodeVisualDiameter + NodeHitPadding;
    internal static float NodeLegendDiameter => NodeDiscDiameter < 48f ? 14f : 18f;
    internal static float NodePickRadiusSquared
    {
        get
        {
            var r = NodeVisualDiameter * 0.5f;
            return r * r;
        }
    }
    internal const float SlotPitch = 42f, SlotIcon = 18f, SlotNumberOffset = 19f, SlotNumberWidth = 22f;
    internal const float CompactMinerWidth = 202f, CountWidth = 36f;
    internal readonly bool Stacked;
    internal readonly float Inner, PlotWidth, PlotHeight, ReadoutX, ReadoutWidth, ReadoutTop;
    internal readonly float LegendY, HintY, ReadoutNoteY, BuiltY, PendingY, RateY;

    internal DepositMapLayout(float width, float height)
    {
        Stacked = width < StackBelow;
        Inner = width - 2f * Side;
        PlotWidth = Stacked ? Inner : Inner - Gap - AsideWidth;
        PlotHeight = height - (Stacked ? 265f : PlotTop + 52f);
        ReadoutX = Stacked ? Side : Side + PlotWidth + Gap;
        ReadoutWidth = Stacked ? Inner : AsideWidth;
        var plotBottom = PlotTop + PlotHeight;
        LegendY = plotBottom + 5f;
        ReadoutTop = Stacked ? plotBottom + 30f : SectionY;
        ReadoutNoteY = ReadoutTop + (Stacked ? 52f : 103f);
        BuiltY = ReadoutNoteY + (Stacked ? 31f : 57f);
        PendingY = BuiltY + RowHeight;
        RateY = Stacked ? PendingY : PendingY + RowHeight + 12f;
        HintY = Stacked ? PendingY + RowHeight + 3f : LegendY + 19f;
    }

    internal static float HeaderCountLeft(float width) => width - Side - HeaderCountWidth;
    internal static float HeaderTitleRight(float width, bool hasRow) => hasRow ? HeaderCountLeft(width) - HeaderTextGap : width - Side;

    internal float StatusY(int index) => ReadoutTop + 27f + (Stacked ? 0f : index * RowHeight);
    internal float StatusX(int index) => ReadoutX + (Stacked ? index * ReadoutWidth / 3f : 0f);
    internal float StatusWidth => Stacked ? ReadoutWidth / 3f - 6f : ReadoutWidth;
    internal bool ShowHover => PlotWidth >= 310f;

    internal static DepositMapFit Fit(float minX, float maxX, float minY, float maxY, float mapWidth, float mapHeight)
    {
        var spanX = Math.Max(0.001f, maxX - minX);
        var spanY = Math.Max(0.001f, maxY - minY);
        var availW = Math.Max(1f, mapWidth - PadLeft - PadRight);
        var availH = Math.Max(1f, mapHeight - PadTop - PadBottom);
        // Do not force a lower zoom limit that would clip an elongated deposit.
        var scale = Math.Min(Math.Min(availW / spanX, availH / spanY), MaxScale);
        return new DepositMapFit(scale,
            PadLeft + availW * 0.5f - (minX + maxX) * 0.5f * scale,
            PadTop + availH * 0.5f + (minY + maxY) * 0.5f * scale);
    }

    internal static float NiceGridStep(float pixelsPerMetre) => NiceStep(pixelsPerMetre, 38f);
    internal static float NiceBarMeters(float pixelsPerMetre) => NiceStep(pixelsPerMetre, 34f);

    private static float NiceStep(float scale, float minimumPixels)
    {
        if (!(scale > 0f) || float.IsInfinity(scale)) return 2f;
        var needed = minimumPixels / (double)scale;
        var decade = Math.Pow(10d, Math.Floor(Math.Log10(needed)));
        return (float)(decade * (needed <= decade ? 1d : needed <= decade * 2d ? 2d : needed <= decade * 5d ? 5d : 10d));
    }
}
