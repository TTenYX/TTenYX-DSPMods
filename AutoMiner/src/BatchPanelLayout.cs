using System;

namespace AutoMiner;

// All coordinates are in the window's local design units. No control uses a
// stretched RectTransform's sizeDelta as a stand-in for rendered width.
internal readonly struct BatchPanelLayout
{
    internal const float StandardWidth = 650;
    internal const float SettingsWidth = 640, SettingsHeight = 420;
    internal const float SettingsColumnGap = 28, SettingsBottomPadding = 24;
    internal const float ShortcutTop = 31, ShortcutRowPitch = 86, ShortcutHintTop = 300, ShortcutHintHeight = 40;
    internal const float PinHitSize = 24, PinArtSize = 16, CloseReserve = 80, HeaderActionsWidth = 115;
    internal const float SettingsColumnWidth = (SettingsWidth - 2 * Side - SettingsColumnGap) / 2;
    internal const float SettingsSliderWidth = SettingsColumnWidth * 0.8f;

    internal static float MaxTitleWidth(float windowWidth, float titleLeft, bool actions) =>
        windowWidth - titleLeft - CloseReserve - (actions ? HeaderActionsWidth : 0);
    internal const float AllWidth = 56f * 0.8f;
    internal const float Side = 24, Header = 56, ToolbarTop = 30, IconSize = 28, IconPitch = 34, IconStart = AllWidth + 10f, RowPitch = 34;
    internal readonly float InnerWidth;
    internal readonly int Columns;
    internal readonly float FilterHeight, ListTop, ListHeight, SummaryTop, WindowHeight;

    internal BatchPanelLayout(float width, int filters, int visibleRows)
    {
        InnerWidth = width - 2 * Side;
        Columns = Math.Max(1, (int)((InnerWidth - IconStart + IconPitch - IconSize) / IconPitch));
        var filterRows = (filters + Columns - 1) / Columns;
        FilterHeight = filterRows == 0 ? 0 : filterRows * IconPitch + 20;
        ListTop = ToolbarTop + FilterHeight + 2;
        ListHeight = visibleRows == 0 ? 0 : 8 + visibleRows * RowPitch;
        SummaryTop = ListTop + (ListHeight > 0 ? ListHeight + 7 : 0);
        WindowHeight = Header + SummaryTop + 80;
    }

    internal float IconX(int index) => IconStart + (index % Columns) * IconPitch;
    internal float IconY(int index) => (index / Columns) * IconPitch;
}
