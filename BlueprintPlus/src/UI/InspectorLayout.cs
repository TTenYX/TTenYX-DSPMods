using System;

namespace BlueprintPlus.UI;

internal enum InspectorSection
{
    Description, Facilities, Foundation, Decorations, Recipes, BeltMarkers,
    Logistics, SizeAnchor, Shortcuts, Share
}

// All dimensions are in the native inspector's 382-unit scroll pane, after
// its 6-unit side insets. Keep layout and hit rectangles in the same space.
internal static class InspectorLayout
{
    internal const float Gap = 10f;
    internal const float DescriptionRow = 28f;
    internal const float DescriptionInputTop = DescriptionRow + 2f;
    internal const float DescriptionHit = 72f;
    internal const float SizeInputX = 58f, SizeInputWidth = 120f;
    internal const float AnchorX = 280f, AnchorY = 2f, AnchorPitch = 31f, AnchorSide = 26f;
    internal const float SizeHeight = AnchorY + 2 * AnchorPitch + AnchorSide + 6f;
    internal const float GridX = 12f, Cell = 46f;
    internal const int Columns = 8;
    internal const float LogisticsWidth = Cell * Columns / 2f;
    internal const float ModeLeft = 48f, LimitRight = LogisticsWidth - 7f;
    internal const float KeyWidth = 76f, HelpX = 100f, HelpWidth = 268f;
    internal const float KeyFooterHeight = 26f;
    internal const int LimitFontSize = 16, LimitCaptionSize = 12;
    internal const float LimitCaptionWidth = 28f, LimitCaptionGap = 4f, LimitBoxWidth = 76f;
    internal const float LimitCaptionRight = LimitRight - 47f;
    internal const float LimitCaptionX = LimitCaptionRight - LimitCaptionWidth;
    internal const float ModeWidth = LimitCaptionX - 2f - ModeLeft;
    internal static readonly InspectorSection[] SectionOrder =
    {
        InspectorSection.Description, InspectorSection.Facilities, InspectorSection.Foundation,
        InspectorSection.Decorations, InspectorSection.Recipes, InspectorSection.BeltMarkers,
        InspectorSection.Logistics, InspectorSection.SizeAnchor, InspectorSection.Shortcuts,
        InspectorSection.Share
    };

    // Use the game's freshly measured height; no cumulative adjustment when
    // a setting is toggled without a native Refresh. Native input overhangs by 2.
    internal static float DescriptionHeight(float nativeHeight) =>
        Math.Max(64f, nativeHeight - 22f + 2f);

    internal static int Rows(int count, int columns) => (count + columns - 1) / columns;
    internal static float LimitCaptionXFor(float digitWidth) =>
        Math.Min(LimitCaptionX, LimitRight - digitWidth - LimitCaptionGap - LimitCaptionWidth);
    internal static float ModeWidthFor(float digitWidth) =>
        Math.Max(1f, Math.Min(94f, LimitCaptionXFor(digitWidth) - 2f - ModeLeft));
    internal static float GroupGap(int row) => row == 6 || row == 12 ? 5f : 0f;
    // 15 shortcut guide rows -> binding index in HotkeyPlan (row 14 is fixed Shift+LMB, -1).
    // Row 11 = binding 12 (Ctrl+H batch settings), row 12 = binding 11 (Alt+R plant step),
    // row 13 = binding 13 (Ctrl+O quick library). GroupGap boundaries stay before Ctrl+Z (6) and Alt+R (12).
    internal static readonly int[] KeyHintBindingIndices =
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 11, 13, -1 };
    internal static float KeyHeight(float textHeight) => Math.Max(22f, (float)Math.Ceiling(textHeight) + 2f);
}
