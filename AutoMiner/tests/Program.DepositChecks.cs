using System;
using System.Collections.Generic;
using System.Linq;
using AutoMiner;
using Mono.Cecil;
using UnityEngine;

internal static partial class Program
{
    private static void CheckDepositList()
    {
        var layout = new BatchPanelLayout(BatchPanelLayout.StandardWidth, 16, 12);
        Expect(BatchPanelLayout.DefaultDepositRows == 20 &&
            new BatchPanelLayout(BatchPanelLayout.StandardWidth, 16, 100).DepositViewportRows == 32 &&
            new BatchPanelLayout(BatchPanelLayout.StandardWidth, 16, 1).DepositViewportRows == 4 &&
            new BatchPanelLayout(BatchPanelLayout.StandardWidth, 16, 32, 605).WindowHeight <= 605 - BatchPanelLayout.DepositScreenMargin,
            "Configured row capacity clamps to its settings range and the usable screen height");
        Expect(layout.DepositTop > BatchPanelLayout.ToolbarTop + layout.FilterHeight &&
            layout.DepositViewportHeight == 12 * BatchPanelLayout.DepositRowPitch &&
            layout.SummaryTop > layout.DepositTop + BatchPanelLayout.DepositHeaderHeight + layout.DepositViewportHeight,
            "List header, scrollbar viewport and existing batch summary cannot overlap");
        Expect(layout.DepositContentHeight(0) == layout.DepositViewportHeight && layout.DepositContentHeight(3) == layout.DepositViewportHeight &&
            layout.DepositContentHeight(12) == layout.DepositViewportHeight && layout.DepositContentHeight(45) == 45 * BatchPanelLayout.DepositRowPitch,
            "Folding or filtering below capacity leaves blank space; more rows enlarge only scroll content");
        Expect(BatchPanelLayout.DepositMachineBadgeRight >= BatchPanelLayout.DepositMachineIcon &&
            BatchPanelLayout.DepositMachineBadgeRight <= BatchPanelLayout.DepositMachineIcon + 6 &&
            BatchPanelLayout.DepositOrdinalEnd < BatchPanelLayout.DepositLabelInset + BatchPanelLayout.DepositDetailIndent,
            "The count overlaps the miner's lower-right edge; detail identifiers do not overlap the ore icon");
        Expect(BatchPanelLayout.FirstDepositRow(-22, 8, 4) == 0 && BatchPanelLayout.FirstDepositRow(24, 8, 4) == 1 &&
            BatchPanelLayout.FirstDepositRow(999, 8, 4) == 4 && BatchPanelLayout.FirstDepositRow(99, 2, 4) == 0,
            "Scrolling reaches the last four rows without reusing a row outside the data set");

        var factory = Record<PlanetFactory>();
        factory.veinPool = new VeinData[12];
        factory.veinCursor = factory.veinPool.Length;
        var planet = Record<PlanetData>();
        planet.radius = 200;
        planet.scale = 1;
        typeof(PlanetFactory).GetProperty(nameof(PlanetFactory.planet))!.GetSetMethod(true)!.Invoke(factory, new object[] { planet });
        for (var id = 1; id <= 5; ++id) Put(id, EVeinType.Copper, (short)id);
        Put(6, EVeinType.Iron, 11);
        Put(7, EVeinType.Iron, 12);
        Put(8, EVeinType.Iron, 13);
        Put(9, EVeinType.Iron, 11);
        Put(10, EVeinType.Oil, 20);
        Put(11, EVeinType.Copper, 6, 0);
        factory.factorySystem = Record<FactorySystem>();
        factory.factorySystem.minerPool = new MinerComponent[10];
        factory.factorySystem.minerCursor = 10;
        factory.entityPool = new EntityData[10];
        factory.entityCursor = 10;
        for (var id = 1; id <= 6; ++id)
            Miner(id, EMinerType.Vein, id == 1 ? WorldOps.Large : WorldOps.Small, new[] { 6, 6, 11, 10 });
        Miner(7, EMinerType.Oil, WorldOps.Oil, new[] { 10 });
        Miner(8, EMinerType.Vein, WorldOps.Small, new[] { 9 });
        factory.entityPool[8].minerId = 0;
        factory.prebuildCursor = 2;
        factory.prebuildPool = new PrebuildData[2];
        factory.prebuildPool[1] = new PrebuildData { id = 1, protoId = WorldOps.Small, paramCount = 1, parameters = new[] { 9 } };
        planet.factory = factory;
        var oilDirection = factory.veinPool[10].pos;
        var nearest = OreWork.ReadNearestDenseDeposit(planet, oilDirection, false, out var exposed, out var buried);
        Expect(nearest.id == 8 && buried == null && exposed.Count == 8 && exposed.All(v => v.type != EVeinType.Oil),
            "Nearest-deposit picking uses the mecha position, ignores even nearer oil, and does not include disabled buried nodes");
        nearest = OreWork.ReadNearestDenseDeposit(planet, factory.veinPool[9].pos, true, out _, out buried);
        Expect(nearest.id == 9 && buried.Count == 1 && buried[0].id == 9, "The explicit restoration option can include the nearest buried solid node");
        var visible = new HashSet<EVeinType>();
        var rows = DepositCensus.Read(factory, 2.0, visible);
        Expect(visible.SetEquals(new[] {EVeinType.Iron, EVeinType.Oil, EVeinType.Copper}), "Single census pass keeps all exposed types");
        var oilPos = factory.veinPool[10].pos;
        factory.veinPool[10].pos = new Vector3(0,145,0);
        visible.Clear();
        Expect(DepositCensus.Read(factory, 2.0, visible).Any(r => r.Type == EVeinType.Oil) && !visible.Contains(EVeinType.Oil),
            "Buried-only type remains listed but does not authorize a batch");
        factory.veinPool[10].pos = oilPos;
        var iron = rows.First(r => r.Type == EVeinType.Iron);
        Expect(iron.Mining.Small == 5 && iron.Mining.Large == 1 && iron.Mining.PerMinute == 480,
            "Cluster rates include the live settings of all six machines, regardless of buffer slowdown");
        ref var largeTest = ref factory.factorySystem.minerPool[1];
        largeTest.veins = new[] { 6, 7, 7, 6 };
        largeTest.veinCount = largeTest.veins.Length;
        var cross = DepositCensus.Read(factory, 2.0);
        var crossIron = cross.Where(r => r.Type == EVeinType.Iron).ToArray();
        Expect(crossIron[0].Mining.Large == 1 && crossIron[1].Mining.Large == 1 && crossIron[1].Mining.PerMinute == 180 &&
            crossIron[0].TypeMining.Large == 1 && crossIron[0].TypeMining.Small == 5 && crossIron[0].TypeMining.PerMinute == 660,
            "A machine spanning several clusters counts once in its mineral summary, but its distinct nodes all contribute rate");
        var oilStats = rows.Single(r => r.Type == EVeinType.Oil).Mining;
        Expect(oilStats.Oil == 1 && Math.Abs(oilStats.PerMinute - 60 * 15 * VeinData.oilSpeedMultiplier) < 1e-6 &&
            DepositCensus.TheoreticalPerBinding(0, 10000, 2) == 0, "Oil multiplies extraction by the actual seep yield and rejects invalid periods");
        Expect(rows.Length == 9 && rows.Select(r => ((int)r.Type, r.Group)).SequenceEqual(rows.Select(r => ((int)r.Type, r.Group)).OrderBy(p => p)),
            "Only live deposit groups are returned, ordered by mineral then native group index");
        Expect(iron.Group == 11 && iron.Total == 2 && iron.Covered == 1 && iron.Bindings == 6 && iron.Position.magnitude > 199,
            "A vein covered by six real miners counts once in Covered and six times in Bindings; invalid and pending miners don't count");
        Expect(rows.Single(r => r.Type == EVeinType.Oil).Bindings == 1, "Oil seep coverage comes from the native Oil Extractor");
        var selected = new HashSet<EVeinType> { EVeinType.Iron, EVeinType.Copper };
        Expect(rows.Count(r => selected.Contains(r.Type)) == 8 && rows.Count(r => r.Type == EVeinType.Iron) == 3,
            "Selecting three iron and five copper deposits displays all eight without changing row order");

        var list = new DepositListView();
        list.Rebuild(rows, selected);
        Expect(list.Entries.Count == 10 && list.Entries.Where(e => e.IsSummary).Select(e => e.GroupCount).SequenceEqual(new[] { 3, 5 }) &&
            list.Entries[0].IsSummary && !list.Entries[0].Collapsed && list.Entries[0].Row.Group == 0 && !list.Entries[1].IsSummary,
            "Expanded groups keep a separate summary above their real rows and cannot navigate from the summary");
        Expect(list.Entries[0].Total == 4 && list.Entries[0].Covered == 1 && list.Entries[0].Bindings == 6 && list.Entries[0].Ordinal == 0 &&
            list.Entries[1].Total == 2 && list.Entries[1].Covered == 1 && list.Entries[1].Ordinal == 1 &&
            list.Entries[0].HasOverlappingCoverage && !list.Entries[0].FullyCovered, "Summary numbers are totals, and only details are numbered");
        Expect(list.Entries[0].Mining.Small == 5 && list.Entries[0].Mining.Large == 1 && list.Entries[0].Mining.PerMinute == 480 &&
            list.Entries[1].Mining.PerMinute == 480, "Summary and detail both carry miner counts and theoretical output");
        Expect(list.Nodes == 9 && list.Covered == 1 && list.IncompleteGroups == 8 && list.Entries[0].Missing == 3,
            "Selected coverage excludes pending miners and overlapping bindings do not erase gaps");
        list.ToggleGroup(EVeinType.Iron);
        list.Rebuild(rows, selected);
        Expect(list.Entries[0].Mining.PerMinute == 480, "Collapsing does not hide or change the mineral's output data");
        Expect(list.Entries.Count == 7 && list.Entries[0].GroupCount == 3 && list.Entries[0].Collapsed &&
            list.Entries[1].IsSummary && list.Entries[1].Type == EVeinType.Copper && !list.Entries[2].IsSummary,
            "Folding iron hides only its detail rows and retains its same summary above copper");
        list.ToggleAll();
        list.Rebuild(rows, selected);
        Expect(list.AllCollapsed && list.Entries.Select(e => e.GroupCount).SequenceEqual(new[] { 3, 5 }) &&
            list.Entries[0].Total == 4 && list.Entries[0].Covered == 1 && list.Entries[0].Bindings == 6 && list.Entries[1].Total == 5,
            "Collapse all keeps the three mineral totals, not just deposit counts");
        Expect(list.Nodes == 9 && list.Covered == 1 && list.IncompleteGroups == 8,
            "Collapsing groups never changes the missing count");
        list.ToggleAll();
        list.Rebuild(rows, selected);
        Expect(!list.AllCollapsed && list.Entries.Count == 10, "Expand all restores every detail alongside both summaries");
        var oneDeposit = new DepositListView();
        oneDeposit.Rebuild(rows, new HashSet<EVeinType> { EVeinType.Oil });
        Expect(oneDeposit.Entries.Count == 2 && oneDeposit.Entries[0].GroupCount == 1 && oneDeposit.Entries[1].Row.Group == 20 &&
            oneDeposit.Entries.TrueForAll(e => e.FullyCovered && !e.HasOverlappingCoverage),
            "A fully covered single cluster shows green but no orange in both rows, and an exact binding count is not overlap");
        foreach (var key in new[] { DepositSort.Total, DepositSort.Covered, DepositSort.Equivalent })
        {
            list.ToggleSort(key);
            list.Rebuild(rows, selected);
            Expect(list.Entries[0].IsSummary && list.Entries[4].IsSummary && list.Entries[4].Type == EVeinType.Copper &&
                list.Entries.Skip(1).Take(3).Select(e => (e.Row.Group, e.Ordinal)).SequenceEqual(new[] { (12, 2), (13, 3), (11, 1) }) && list.Entries[5].Ordinal == 1,
                "Ascending sort leaves summaries in place and breaks ties by native group");
            list.ToggleSort(key);
            list.Rebuild(rows, selected);
            Expect(list.Descending && list.Entries[0].IsSummary && list.Entries[4].IsSummary &&
                list.Entries.Skip(1).Take(3).Select(e => (e.Row.Group, e.Ordinal)).SequenceEqual(new[] { (11, 1), (12, 2), (13, 3) }),
                "Descending sort only reverses the distinct detail values within each mineral");
        }
        {
            var row = new DepositRow(EVeinType.Coal, 11, 15, 15, 21, default, default, default);
            var entry = DepositListView.Entry.Detail(row, 1);
            Expect(entry.Bindings - entry.Covered == 6 && entry.HasOverlappingCoverage,
                "The reuse column reads effective minus covered bindings");
            var single = DepositListView.Entry.Detail(new DepositRow(EVeinType.Coal, 12, 13, 13, 13, default, default, default), 2);
            Expect(single.Bindings - single.Covered == 0 && !single.HasOverlappingCoverage,
                "A single-machine deposit reports zero reuse");
        }
        {
            Expect(PanelText.Rate(2140800d, false) == "2.14M" && PanelText.Rate(2140800d, true) == "2,140,800",
                "The rate cell abbreviates with M by default and shows the exact number when enabled");
            Expect(PanelText.Rate(1400d, false) == "1.4K" && PanelText.Rate(1400d, true) == "1,400" &&
                PanelText.Rate(999d, false) == "999" && PanelText.Rate(2.5e9, false) == "2.5G",
                "K and G boundaries keep two decimals and stay exact below one thousand");
            Expect(PanelText.Rate(double.NaN, false) == "0" && PanelText.Rate(double.PositiveInfinity, true) == "0",
                "A non-finite rate never prints garbage into the table");
            Expect(BatchPanelLayout.PlacementCheckRows == 9 &&
                BatchPanelLayout.SmallMinimumTop >= BatchPanelLayout.PlacementCheckTop + 3 * BatchPanelLayout.PlacementCheckPitch +
                    BatchPanelLayout.PlacementCheckSize,
                "The tenth settings checkbox still fits above the first slider");
        }
        var byMissing = new DepositListView();
        var custom = new[] { (6, 4), (9, 1), (4, 4), (10, 2) }.Select((p,i) =>
            new DepositRow(EVeinType.Iron, i+1, p.Item1, p.Item2, p.Item2, default, default, default)).Reverse().ToArray();
        byMissing.ToggleSort(DepositSort.Missing);
        byMissing.Rebuild(custom, selected);
        Expect(byMissing.Entries.Skip(1).Select(e => e.Ordinal).SequenceEqual(new[] {2, 4, 1, 3}) &&
            byMissing.Entries[0].Missing == 18 && byMissing.IncompleteGroups == 3, "Largest gap first, stable native numbering and ties");
        byMissing.ToggleSort(DepositSort.Missing);
        byMissing.Rebuild(custom, selected);
        Expect(byMissing.Entries.Skip(1).Select(e => e.Ordinal).SequenceEqual(new[] {3, 1, 2, 4}), "Reverse gap sort keeps tie order");
        byMissing.Rebuild(custom, new HashSet<EVeinType>());
        Expect(byMissing.Nodes == 0 && byMissing.Covered == 0 && byMissing.IncompleteGroups == 0, "Empty selection clears aggregate");
        var shortScreen = new BatchPanelLayout(BatchPanelLayout.StandardWidth, 14);
        Expect(BatchPanelLayout.StatusTop + BatchPanelLayout.StatusHeight < BatchPanelLayout.ProgressTop &&
            BatchPanelLayout.ProgressTop + BatchPanelLayout.ProgressHeight < BatchPanelLayout.SummaryHeight &&
            new BatchPanelLayout(BatchPanelLayout.GasWidth, 14, 12, isGas: true).WindowHeight == 583, "Status, progress and preview geometry match");
        var fixedHeight = shortScreen.WindowHeight - shortScreen.DepositViewportHeight;
        Expect(BatchPanelLayout.ScreenDepositRows(720, fixedHeight) == 16 && BatchPanelLayout.ScreenDepositRows(1440, fixedHeight) == 32 &&
            BatchPanelLayout.DepositFoldX + BatchPanelLayout.DepositFoldWidth < BatchPanelLayout.DepositLabelInset && BatchPanelLayout.DepositDetailIndent > 0,
            "Fit complete rows and keep the group arrow clear of the mineral icon");
        var columns = new[]
        {
            (BatchPanelLayout.DepositTotalStart, BatchPanelLayout.DepositTotalSortX, BatchPanelLayout.DepositTotalEnd, 4),
            (BatchPanelLayout.DepositCoveredStart, BatchPanelLayout.DepositCoveredSortX, BatchPanelLayout.DepositCoveredEnd, 6),
            (BatchPanelLayout.DepositMissingStart, BatchPanelLayout.DepositMissingSortX, BatchPanelLayout.DepositMissingEnd, 3),
            (BatchPanelLayout.DepositEquivalentStart, BatchPanelLayout.DepositEquivalentSortX, BatchPanelLayout.DepositEquivalentEnd, 7)
        };
        var longName = PanelText.Mineral(EVeinType.Crysrub, true);
        Expect(longName == "有机晶体矿脉" &&
            BatchPanelLayout.DepositNameEnd - BatchPanelLayout.DepositTextInset - BatchPanelLayout.DepositDetailIndent >= longName.Length * BatchPanelLayout.DepositNameFontSize &&
            BatchPanelLayout.DepositNameEnd - BatchPanelLayout.DepositTextInset >= 100,
            "The compact name column preserves the long mineral label and a separately fitted summary");
        var previousRight = BatchPanelLayout.DepositNameEnd;
        foreach (var (left, sort, dataEnd, length) in columns)
        {
            Expect(left - previousRight >= 4 && dataEnd - left >= Math.Max(44, length * BatchPanelLayout.DepositHeaderFontSize) &&
                sort - dataEnd == BatchPanelLayout.DepositHeaderGap, "Each mineral header and numeric value fits with padding before the sort control");
            previousRight = sort + BatchPanelLayout.DepositSortWidth;
        }
        var locateLeft = shortScreen.InnerWidth - BatchPanelLayout.DepositScrollbarSpace - BatchPanelLayout.DepositLocateRight - BatchPanelLayout.DepositLocateWidth;
        Expect(BatchPanelLayout.DepositReuseStart - previousRight >= 4 &&
            BatchPanelLayout.DepositReuseWidth >= Math.Max(BatchPanelLayout.DepositNumberWidth, 5 * BatchPanelLayout.DepositHeaderFontSize) &&
            BatchPanelLayout.DepositMachinesStart - (BatchPanelLayout.DepositReuseStart + BatchPanelLayout.DepositReuseWidth) >= 5,
            "The derived reuse column sits between the effective count and the miner badges without overlap");
        Expect(BatchPanelLayout.DepositMachinesStart - previousRight >= 8 &&
            BatchPanelLayout.DepositMachinesWidth >= 2 * BatchPanelLayout.DepositMachineSlot &&
            BatchPanelLayout.DepositRateStart - (BatchPanelLayout.DepositMachinesStart + BatchPanelLayout.DepositMachinesWidth) >= 5 &&
            locateLeft - BatchPanelLayout.DepositRateEnd >= 8,
            "The last sort button, miner badges, theoretical rate and navigation have separate horizontal space");

        Expect(BatchPanelLayout.BatchButtonLeft + BatchPanelLayout.BatchButtonWidth < BatchPanelLayout.DenseIconLeft &&
            BatchPanelLayout.DenseIconLeft + BatchPanelLayout.IconSize < BatchPanelLayout.DenseButtonLeft &&
            BatchPanelLayout.DenseButtonLeft + BatchPanelLayout.DenseButtonWidth < shortScreen.InnerWidth,
            "The narrower batch button, small-miner icon and dense action fit the equipment toolbar without overlap");
        var toolbarWidths = new[]
        {
            new BatchPanelLayout(BatchPanelLayout.StandardWidth, 14),
            new BatchPanelLayout(1246, 14),
            new BatchPanelLayout(BatchPanelLayout.WideWidth, 14)
        };
        foreach (var layoutCase in toolbarWidths)
        {
            var switchX = BatchPanelLayout.AutoSupplyX(layoutCase.ListWidth);
            Expect(layoutCase.ListWidth == 760 && switchX == 582 &&
                switchX - BatchPanelLayout.GridButtonLeft - BatchPanelLayout.GridButtonWidth >= 16,
                "Auto supply stays inside the solid list column with clearance from Complete grid");
            Expect(BatchPanelLayout.CoverageSummaryLeft - BatchPanelLayout.FilterSelectionWidth >= 10 &&
                BatchPanelLayout.CoverageSummaryWidth(layoutCase.ListWidth) == 525 &&
                BatchPanelLayout.CoverageSummaryLeft + BatchPanelLayout.CoverageSummaryWidth(layoutCase.ListWidth) == layoutCase.ListWidth,
                "The summary stays right-aligned at the list edge without overlapping the filter label");
        }
        var gasHeader = new BatchPanelLayout(BatchPanelLayout.GasWidth, 3, isGas: true);
        Expect(gasHeader.ListWidth == gasHeader.InnerWidth && BatchPanelLayout.AutoSupplyX(gasHeader.ListWidth) == 692,
            "The gas page retains its existing switch position");

        using var module = ModuleDefinition.ReadModule(typeof(DepositNavigation).Assembly.Location);
        var window = module.GetType("AutoMiner.NativePanel").NestedTypes.Single(t => t.Name == "Window");
        var summaryButton = window.NestedTypes.Single(t => t.Name == "SummaryRowButton");
        Expect(summaryButton.Methods.Any(m => m.Name == "OnPointerDown") && summaryButton.Methods.Any(m => m.Name == "OnPointerClick") &&
            window.Methods.Single(m => m.Name == "CreateDepositTile").Body.Instructions.Count(i =>
                i.Operand is MethodReference m && m.Name.Contains("ToggleSummary", StringComparison.Ordinal)) == 2,
            "The row click and triangle share the same folding action, with a reused-row pointer guard");
        var createTile = window.Methods.Single(m => m.Name == "CreateDepositTile").Body.Instructions;
        var bindTiles = window.Methods.Single(m => m.Name == "BindDepositTiles").Body.Instructions;
        Expect(BatchPanelLayout.DepositSummaryEdge > 0 && 2 * BatchPanelLayout.DepositSummaryEdge < BatchPanelLayout.DepositRowPitch &&
            new[] { "top-edge", "bottom-edge" }.All(name => createTile.Any(i => Equals(i.Operand, name))) &&
            bindTiles.Any(i => i.Operand is FieldReference edge && edge.Name == "SummaryEdges"),
            "Summary edge strips stay inside the row and are toggled when pooled rows are rebound");
        var updateDeposits = window.Methods.Single(m => m.Name == "UpdateDeposits");
        var layoutCalls = updateDeposits.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().Select(m => m.Name).ToArray();
        Expect(layoutCalls.Count(n => n == "ApplyDepositLayout") == 1 && !layoutCalls.Contains("ResizeMain") && layoutCalls.Contains("DepositContentHeight"),
            "Only the independent viewport layout path may resize the window; a content refresh sizes only the scroll content");
        var locate = window.Methods.Single(m => m.Name == "DepositNavigateButton");
        var refs = locate.Body.Instructions.Select(i => i.Operand).OfType<MemberReference>().Select(m => m.Name).ToArray();
        Expect(refs.Contains("pauseButton") && refs.Contains("cursorFunctionButton3") && refs.Contains("CloneStyledButton") &&
            !refs.Contains("Configure"), "PF-style locate keeps native art, geometry and transitions instead of generic recoloring");
        var route = module.GetType("AutoMiner.DepositNavigation");
        var toggle = route.Methods.Single(m => m.Name == "Toggle");
        var stop = route.Methods.Single(m => m.Name == "Stop");
        bool Calls(MethodDefinition method, string name) => method.Body.Instructions.Any(i => i.Operand is MethodReference call && call.Name == name);
        Expect(Calls(toggle, "SetLocationTracking") && Calls(toggle, "MoveTo") && Calls(toggle, "Order") &&
            Calls(stop, "AbortOrder") && Calls(stop, "RemoveWarningData") && !Calls(stop, "ClearOrders"),
            "Navigation uses the native blue marker and movement, and cancels only the owned order and marker");

        void Put(int id, EVeinType type, short group, int amount = 15) => factory.veinPool[id] = new VeinData
        {
            id = id, type = type, groupIndex = group, amount = amount, minerCount = 4, colliderId = id,
            pos = new Vector3(0, id == 9 ? 150 : 200, id)
        };
        void Miner(int id, EMinerType type, int proto, int[] veins)
        {
            factory.entityPool[id] = new EntityData { id = id, minerId = id, protoId = (short)proto };
            factory.factorySystem.minerPool[id] = new MinerComponent { id = id, entityId = id, type = type, veinCount = veins.Length, veins = veins,
                period = 1200000, speed = proto == WorldOps.Large ? 30000 : 10000, speedDamper = 0.02f };
        }
    }
}
