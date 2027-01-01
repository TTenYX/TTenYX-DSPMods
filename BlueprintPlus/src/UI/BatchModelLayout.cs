using System;

namespace BlueprintPlus.UI;

/// <summary>Pack the selected models left to right. Only a wide count widens its own tile.</summary>
internal sealed class BatchModelLayout
{
    internal const int Width = 688, Top = 144, Icon = 27, CountX = 27, TileHeight = 32;
    private const int Gap = 3, Pitch = TileHeight + 4;
    private int _nextX;
    internal int Rows { get; private set; } = 1;

    internal (int x, int y, int width) Place(float countTextWidth)
    {
        int width = CountX + Math.Max(10, (int)Math.Ceiling(countTextWidth) + 2) + 2;
        if (_nextX + width > Width)
        {
            ++Rows;
            _nextX = 0;
        }
        int x = _nextX;
        _nextX += width + Gap;
        return (x, Top + (Rows - 1) * Pitch, width);
    }

    // The second line uses the spare fifth field row. For additional modded models,
    // grow the window and let FitToCanvas scale it, never clip or scroll the icons.
    internal int GroupsTop => Top + Rows * Pitch + 4;
    internal int TableTop => GroupsTop + 62;
    internal int FieldRows => Rows == 1 ? 5 : 4;
    internal int ExtraHeight => Math.Max(Rows - 2, 0) * Pitch;
}
