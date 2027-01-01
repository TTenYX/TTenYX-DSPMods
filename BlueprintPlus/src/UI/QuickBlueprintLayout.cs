using System;
using BlueprintPlus.Features;

namespace BlueprintPlus.UI;

/// <summary>Window and slot geometry in canvas units, independent of physical pixels.</summary>
internal static class QuickBlueprintLayout
{
    internal const int Side = 28, Top = 58, SlotW = 100, SlotH = 110, PitchX = 110, PitchY = 120;
    internal const int MinimumWidth = 304;
    internal const int DefaultWidth = 2 * Side + (QuickBlueprintShelf.DefaultColumns - 1) * PitchX + SlotW;
    internal const int MinimumHeight = Top + SlotH + Side;
    internal const int PickBar = 38;
    internal const int GearSize = 32, GearTop = 20, GearGap = 10, PinSize = 22, PinTop = 25, HeaderRight = 74;

    internal static int CardWidth(int columns) => SlotW + (columns - 1) * PitchX;
    internal static int CardHeight(int rows) => SlotH + (rows - 1) * PitchY;

    internal static (int width, int height) Size(int columns, int displayRows, bool picking) =>
        (Math.Max(MinimumWidth, 2 * Side + CardWidth(columns)), Top + CardHeight(displayRows) + Side + (picking ? PickBar : 0));

    internal static (float scale, float travelX, float travelY) Fit(float canvasW, float canvasH, float width, float height)
    {
        float scale = Math.Min(1f, Math.Min(canvasW / width, canvasH / height));
        return (scale, Math.Max(0, canvasW - width*scale), Math.Max(0, canvasH - height*scale));
    }

    // The header's travel and the common scale are independent of the row count.
    internal static (float scale, float travelX, float travelY) AnchorRange(float canvasW, float canvasH, float width) =>
        Fit(canvasW, canvasH, width, MinimumHeight);

    internal static float NormalizeTop(float topGap, float travel, float fallback) =>
        travel > 0 ? Math.Clamp(1f - topGap / travel, 0f, 1f) : fallback;

    internal static (float height, float cards) ExtendBelow(float canvasH, float scale, float topGap, int desiredHeight, bool picking)
    {
        float height = Math.Min(desiredHeight, Math.Max(MinimumHeight, (canvasH - topGap) / scale));
        // Ignore tiny floating point differences at exact screen edges.
        if (desiredHeight - height < .001f) height = desiredHeight;
        return (height, height - Top - Side - (picking ? PickBar : 0));
    }

    internal static float RevealRow(int row, float offset, float viewportHeight, float contentHeight)
    {
        float rowTop = row * PitchY;
        if (rowTop < offset || viewportHeight <= SlotH) offset = rowTop;
        else if (rowTop + SlotH > offset + viewportHeight) offset = rowTop + SlotH - viewportHeight;
        return Math.Clamp(offset, 0, Math.Max(0, contentHeight - viewportHeight));
    }
}

/// <summary>Only consecutive clicks on one binding can enter paste mode. A triple click fires once.</summary>
internal struct QuickClickPair
{
    private int _previousPlusOne;
    private float _time;
    internal void Clear() => _previousPlusOne = 0;
    internal bool Accept(int index, float time)
    {
        if (_previousPlusOne == index + 1 && time >= _time && time - _time < .3f)
        {
            Clear();
            return true;
        }
        _previousPlusOne = index + 1;
        _time = time;
        return false;
    }
}
