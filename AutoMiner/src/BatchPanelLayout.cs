using System;

namespace AutoMiner;

// All coordinates are in the window's local design units. No control uses a
// stretched RectTransform's sizeDelta as a stand-in for rendered width.
internal readonly struct BatchPanelLayout
{
    internal const float TableWidth = 760, GasTableWidth = 870, RightPaneMinHeight = 416, RightPaneFooterInfill = 50;
    internal const float StandardWidth = TableWidth + 2 * Side, GasWidth = GasTableWidth + 2 * Side;
    internal const float WideWidth = 1570, WindowMargin = 28, RightPaneGap = 18, MinRightPaneWidth = 420;
    internal const float DetailsToggleWidth = 104, DetailsToggleHeight = 24, DetailsToggleX = TableWidth - DetailsToggleWidth;
    internal const float SettingsWidth = 640;
    internal const float SettingsColumnGap = 28, SettingsBottomPadding = 24;
    internal const int ShortcutRows = 3;
    internal const float ShortcutTop = 31, ShortcutHeadingHeight = 22, ShortcutHeadingGap = 4;
    internal const float ShortcutButtonTop = ShortcutHeadingHeight + ShortcutHeadingGap, ShortcutButtonHeight = 30;
    internal const float ShortcutRowPitch = ShortcutButtonTop + ShortcutButtonHeight + 6;
    internal const float ShortcutHintTop = ShortcutTop + ShortcutRows * ShortcutRowPitch + 8, ShortcutHintHeight = 40;
    // Rows are ordered by topic, so the two sliders sit between checkboxes and
    // every top is derived from the row above it.
    internal const int PlacementCheckRows = 9;
    internal const float PlacementCheckTop = 27, PlacementCheckPitch = 32, PlacementCheckSize = 32;
    internal const float PlacementSliderBlock = 50;
    internal const float SmallMinimumTop = PlacementCheckTop + 4 * PlacementCheckPitch;
    internal const float MinerSpeedTop = SmallMinimumTop + PlacementSliderBlock;
    internal const float ReuseTop = MinerSpeedTop + PlacementCheckPitch;
    internal const float SingleReplaceTop = ReuseTop + PlacementCheckPitch;
    internal const float BatchReplaceTop = SingleReplaceTop + PlacementCheckPitch;
    internal const float RateFormatTop = BatchReplaceTop + PlacementCheckPitch;
    internal const float DepositRowsSliderTop = RateFormatTop + PlacementCheckPitch;
    internal const int MinDepositRows = 4, DefaultDepositRows = 20, MaxDepositRows = 32;
    // Two new rows below the list-rows slider: the auto-cover checkbox and the
    // A/B supply-mode selector (label + two half-width buttons).
    internal const float PowerCheckTop = DepositRowsSliderTop + 50 + 6;
    internal const float PowerModeLabelTop = PowerCheckTop + PlacementCheckPitch;
    internal const float PowerModeTop = PowerModeLabelTop + 20;
    internal const float PowerModeHeight = 30;
    internal const float SettingsHeight = Header + PowerModeTop + PowerModeHeight + SettingsBottomPadding;
    internal const float CheckHelpGap = 5, CheckHelpMaxWidth = 20;
    internal const float PinHitSize = 24, PinArtSize = 21, CloseReserve = 80;
    internal const float HeaderIconCenterY = 33, GearSize = 32, GearToPin = GearSize + 1, TextGearToPin = 78 + 3;
    internal const float HeaderActionsWidth = 8 + TextGearToPin + PinHitSize;
    internal const float ShortcutInputLeft = 20, ShortcutInputWidth = 120, ShortcutResetLeft = 160, ShortcutResetWidth = 80;
    internal const float SettingsColumnWidth = (SettingsWidth - 2 * Side - SettingsColumnGap) / 2;
    internal const float SettingsSliderWidth = SettingsColumnWidth * 0.8f;

    internal static float MaxTitleWidth(float windowWidth, float titleLeft, bool actions) =>
        windowWidth - titleLeft - CloseReserve - (actions ? HeaderActionsWidth : 0);
    internal const float AllWidth = 56f * 0.8f;
    internal const float Side = 24, Header = 56, IconSize = 28, IconPitch = 34, IconStart = AllWidth + 10f;
    internal const int EquipmentCount = 3;
    internal const float EquipmentTop = 28, EquipmentHeight = 36, EquipmentLeft = 5;
    internal const float BatchButtonLeft = EquipmentLeft + EquipmentCount * IconPitch + 8, BatchButtonWidth = 92;
    internal const float DenseIconLeft = BatchButtonLeft + BatchButtonWidth + 14;
    internal const float DenseButtonLeft = DenseIconLeft + IconSize + 4, DenseButtonWidth = 152;
    // "Complete grid": the planet-wide coverage + all-grid merge button.
    internal const float GridButtonLeft = DenseButtonLeft + DenseButtonWidth + 8;
    internal const float GridButtonWidth = 92;
    // Main toolbar controls share the list column, not the expandable window edge.
    internal const float AutoSupplyWidth = 176, AutoSupplyRightGap = 2;
    internal const float FilterSelectionWidth = 225, CoverageSummaryLeft = 235;
    internal static float ListWidthFor(bool isGas) => isGas ? GasTableWidth : TableWidth;
    internal static float AutoSupplyX(float listWidth) => listWidth - AutoSupplyWidth - AutoSupplyRightGap;
    internal static float CoverageSummaryWidth(float listWidth) => listWidth - CoverageSummaryLeft;
    internal const float ToolbarTop = EquipmentTop + EquipmentHeight + 6;
    internal readonly float InnerWidth;
    internal readonly int Columns;
    internal const float DepositHeaderHeight = 26, DepositRowPitch = 24, DepositFooterGap = 8;
    internal const float DepositSummaryEdge = 1;
    internal const float DepositScrollbarSpace = 14, DepositFoldHeight = 20, DepositFoldX = 3, DepositFoldWidth = 18;
    internal const float DepositTotalStart = 157, DepositCoveredStart = 233, DepositMissingStart = 330, DepositEquivalentStart = 405;
    internal const float DepositHeaderFontSize = 12, DepositHeaderGap = 4, DepositNumberWidth = 50;
    internal const float DepositLabelInset = 24, DepositTextInset = 48, DepositDetailIndent = 20;
    internal const float DepositOrdinalStart = 4, DepositOrdinalEnd = DepositLabelInset + DepositDetailIndent - 4;
    internal const float DepositNameFontSize = 14, DepositNameEnd = 153;
    internal const float DepositSortWidth = 16, DepositLocateWidth = 22, DepositLocateTemplateSize = 60;
    internal const float DepositTotalSortX = 212, DepositCoveredSortX = 309, DepositMissingSortX = 384, DepositEquivalentSortX = 493;
    internal const float DepositTotalEnd = DepositTotalSortX - DepositHeaderGap, DepositCoveredEnd = DepositCoveredSortX - DepositHeaderGap,
        DepositMissingEnd = DepositMissingSortX - DepositHeaderGap, DepositEquivalentEnd = DepositEquivalentSortX - DepositHeaderGap;
    internal const float DepositReuseStart = 513, DepositReuseWidth = 60;
    internal const float DepositMachinesStart = 580, DepositMachinesWidth = 52, DepositMachineSlot = 26, DepositMachineIcon = 18;
    internal const float DepositMachineBadgeRight = DepositMachineIcon + 6;
    internal const float DepositRateStart = 639, DepositRateWidth = 68, DepositRateEnd = DepositRateStart + DepositRateWidth;
    internal const float DepositLocateRight = 8, DepositScreenMargin = 24;
    internal const float GasNameX = 32, GasNameEnd = 195;
    internal const float GasBaseX = 208, GasBaseEnd = 294, GasCollectorsX = 313, GasCollectorsEnd = 392;
    internal const float GasFullX = 414, GasFullEnd = 492, GasStockX = 514, GasStockEnd = 700;
    internal const float GasRateX = 730, GasRateEnd = 850;
    internal const float SummaryHeight = 74, StatusTop = 22, StatusHeight = 38, StopWidth = 110, ProgressTop = 62, ProgressHeight = 3;
    internal readonly int DepositViewportRows;
    internal readonly float FilterHeight, DepositTop, DepositViewportHeight, SummaryTop, WindowHeight;
    internal readonly float RightPaneWidth, RightPaneHeight, RightPaneX, ListWidth, WorkAreaHeight;
    internal const float FooterWidth = TableWidth, FooterStatusWidth = TableWidth - StopWidth - 10, FooterStopX = TableWidth - StopWidth;
    internal float StopX => ListWidth - StopWidth;
    internal float StatusWidth => StopX - 10;

    internal BatchPanelLayout(float width, int filters, int maxRows = DefaultDepositRows, float screenHeight = 0, bool isGas = false)
    {
        if (isGas) width = GasWidth;
        else if (HasRightPane(width) && !HasVerticalRoom(width, filters, screenHeight)) width = StandardWidth;
        InnerWidth = width - 2 * Side;
        ListWidth = ListWidthFor(isGas);
        RightPaneWidth = isGas ? 0f : RightPaneWidthFor(width);
        RightPaneX = TableWidth + RightPaneGap;
        Columns = FilterColumns(width);
        FilterHeight = ToolbarHeight(filters, Columns);
        DepositTop = ToolbarTop + FilterHeight + 7;
        var fixedHeight = Header + DepositTop + DepositFooterGap + SummaryHeight;
        var windowWithoutRows = fixedHeight + DepositHeaderHeight;
        DepositViewportRows = Math.Min(Math.Clamp(maxRows, MinDepositRows, MaxDepositRows), ScreenDepositRows(screenHeight, windowWithoutRows));
        DepositViewportHeight = DepositViewportRows * DepositRowPitch;
        var tableHeight = DepositHeaderHeight + DepositViewportHeight;
        WorkAreaHeight = RightPaneWidth > 0 ? Math.Max(tableHeight, RightPaneMinHeight - RightPaneFooterInfill) : tableHeight;
        SummaryTop = DepositTop + WorkAreaHeight + DepositFooterGap;
        // The plot may use the right side beside the left footer without touching the frame.
        RightPaneHeight = RightPaneWidth > 0 ? WorkAreaHeight + RightPaneFooterInfill : 0f;
        WindowHeight = fixedHeight + WorkAreaHeight;
    }

    internal float DepositContentHeight(int count) => Math.Max(DepositViewportHeight, count * DepositRowPitch);

    internal static int ScreenDepositRows(float screenHeight, float windowWithoutRows) =>
        screenHeight > 0 && !float.IsInfinity(screenHeight)
            ? Math.Clamp((int)((screenHeight - windowWithoutRows - DepositScreenMargin) / DepositRowPitch), 1, MaxDepositRows)
            : MaxDepositRows;
    internal static bool HasRightPane(float windowWidth) =>
        windowWidth >= TableWidth + 2 * Side + RightPaneGap + MinRightPaneWidth;
    internal static float RightPaneWidthFor(float windowWidth) =>
        HasRightPane(windowWidth) ? windowWidth - 2 * Side - TableWidth - RightPaneGap : 0f;
    internal static float WidthForScreen(float screenWidth, float screenHeight = 0, int filters = 14)
    {
        var available = screenWidth > 0 && !float.IsInfinity(screenWidth)
            ? Math.Min(WideWidth, screenWidth - 2 * WindowMargin) : WideWidth;
        return HasRightPane(available) && HasVerticalRoom(available, filters, screenHeight) ? available : StandardWidth;
    }

    private static int FilterColumns(float width) =>
        Math.Max(1, (int)((width - 2 * Side - IconStart + IconPitch - IconSize) / IconPitch));

    private static float ToolbarHeight(int filters, int columns) =>
        filters > 0 ? ((filters + columns - 1) / columns) * IconPitch + 20 : 0;

    private static bool HasVerticalRoom(float width, int filters, float height) =>
        !(height > 0) || float.IsInfinity(height) || height >= Header + ToolbarTop + ToolbarHeight(filters, FilterColumns(width)) + 7 +
            RightPaneMinHeight - RightPaneFooterInfill + DepositFooterGap + SummaryHeight + DepositScreenMargin;
    internal static int FirstDepositRow(float scrollY, int count, int visible) =>
        Math.Clamp((int)(scrollY / DepositRowPitch), 0, Math.Max(0, count - visible));

    internal float IconX(int index) => IconStart + (index % Columns) * IconPitch;
    internal float IconY(int index) => (index / Columns) * IconPitch;

    internal static float EquipmentX(int index) => EquipmentLeft + index * IconPitch;
    internal static bool EquipmentAvailable(int mask, int index) => index >= 0 && index < EquipmentCount && (mask & (1 << index)) != 0;

    internal static int KeepOrChooseEquipment(int current, int available)
    {
        if (EquipmentAvailable(available, current)) return current;
        for (var index = 0; index < EquipmentCount; ++index)
            if (EquipmentAvailable(available, index)) return index;
        return -1;
    }

    internal static bool EquipmentHasTargets(int index, bool solids, bool oil) => index switch
    {
        0 => solids,
        1 => oil,
        2 => true, // Orbital collectors do not use the mineral filter.
        _ => false
    };
}
