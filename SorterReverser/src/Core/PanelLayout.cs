namespace SorterReverser.Core;

internal readonly struct ReverseButtonPlacement
{
    internal ReverseButtonPlacement(float left, float width, bool iconOnly, bool clamped)
    {
        Left = left;
        Width = width;
        IconOnly = iconOnly;
        Clamped = clamped;
    }

    internal float Left { get; }
    internal float Width { get; }
    internal bool IconOnly { get; }
    internal bool Clamped { get; }
}

internal static class PanelLayout
{
    internal const float PillWidth = 54f;
    internal const float IconWidth = 26f;

    // Place a control immediately right of the sorter name. Coordinates are
    // window-local; anchorLeft is the window's left edge in that space. A title
    // too wide for the pill falls back to an icon-only tag, and the close-button
    // reserve keeps either variant inside the panel.
    internal static ReverseButtonPlacement ReverseButton(float anchorLeft, float windowWidth, float titleRight,
        float gap = 10f, float reserve = 46f, float margin = 4f)
    {
        float minLeft = anchorLeft + margin;
        float width = PillWidth;
        float maxLeft = anchorLeft + windowWidth - reserve - width;
        bool clamped = false;
        if (float.IsNaN(titleRight))
        {
            return new ReverseButtonPlacement(maxLeft, width, false, true);
        }
        float left = titleRight + gap;
        bool iconOnly = false;
        if (left > maxLeft)
        {
            iconOnly = true;
            width = IconWidth;
            maxLeft = anchorLeft + windowWidth - reserve - width;
            if (left > maxLeft)
            {
                left = maxLeft;
                clamped = true;
            }
        }
        if (left < minLeft)
        {
            left = minLeft;
            clamped = true;
        }
        return new ReverseButtonPlacement(left, width, iconOnly, clamped);
    }
}
