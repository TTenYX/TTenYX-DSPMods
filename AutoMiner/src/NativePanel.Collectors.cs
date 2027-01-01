using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AutoMiner;

internal sealed partial class NativePanel
{
    private sealed partial class Window
    {
        private readonly CollectorFilter gasFilter = new();
        private readonly List<(int Id, UIButton Button, Image Icon)> gasChoices = new();
        private readonly List<CollectorResource> gasVisible = new();
        private readonly List<GasTile> gasTiles = new();
        private CollectorCensus gasCensus = CollectorCensus.Empty;
        private PlanetData gasPlanet;
        private PlanetFactory gasFactory;
        private RectTransform gasFilters, gasHeader, gasRowsRoot, depositRowsRoot;
        private Text gasSelection;
        private UIButton gasAll;
        private float layoutTop;
        private int firstGasRow = -1;
        private bool showingGas, gasSelectionChanged;

        private sealed class GasTile
        {
            internal RectTransform Root;
            internal Image Icon;
            internal Text Name, BaseRate, Collectors, Full, Stock, Rate;
        }

        private static void SetVisible(Component control, bool visible)
        {
            if (control.gameObject.activeSelf != visible) control.gameObject.SetActive(visible);
        }

        private void BuildGasList()
        {
            const float h = BatchPanelLayout.DepositHeaderHeight;
            gasFilters = Box(body, "gas-resource-toolbar", 0, BatchPanelLayout.ToolbarTop, inner, 0);
            gasAll = ButtonAt(gasFilters, "ALL", 0, 0, BatchPanelLayout.AllWidth, IconSize, () => ToggleGas(0));
            gasAll.tips.tipTitle = L("全选／清空可见资源", "Show or hide all resources");
            gasAll.tips.tipText = L("只改变列表显示，不改变采集。", "Changes the list only, not collection.");
            gasSelection = Label(gasFilters, "", 13, Hint, 0, 0, inner, 19);
            gasRowsRoot = Box(depositContent, "collector-resources", 0, 0,
                BatchPanelLayout.GasTableWidth - BatchPanelLayout.DepositScrollbarSpace, 0);
            gasHeader = Box(depositSection, "gas-header", 0, 0, BatchPanelLayout.GasTableWidth, h);
            GasCell(gasHeader, L("气巨资源", "Gas giant resource"), 8, BatchPanelLayout.GasNameEnd, h, Hint, TextAnchor.MiddleLeft);
            GasHeading(L("基础丰富度 /s", "Base rate /s"), BatchPanelLayout.GasBaseX, BatchPanelLayout.GasBaseEnd);
            GasHeading(L("采集器数量", "Collectors"), BatchPanelLayout.GasCollectorsX, BatchPanelLayout.GasCollectorsEnd);
            GasHeading(L("满仓台数", "Full collectors"), BatchPanelLayout.GasFullX, BatchPanelLayout.GasFullEnd);
            GasHeading(L("库存 / 容量", "Stored / capacity"), BatchPanelLayout.GasStockX, BatchPanelLayout.GasStockEnd);
            GasHeading(L("理论产量 /min", "Theoretical /min"), BatchPanelLayout.GasRateX, BatchPanelLayout.GasRateEnd);
            SetVisible(gasFilters, false);
            SetVisible(gasHeader, false);
            SetVisible(gasRowsRoot, false);

            void GasHeading(string title, float start, float end) => GasCell(gasHeader, title, start, end, h, Hint);
        }

        internal void PrepareResources(PlanetData local, bool isGas, CollectorCensus census, int maxRows)
        {
            var switched = showingGas != isGas;
            if (switched)
            {
                showingGas = isGas;
                SetVisible(filters, !isGas && ore.Count > 0);
                SetVisible(selection, !isGas && ore.Count > 0);
                SetVisible(coverage, !isGas && ore.Count > 0);
                SetVisible(depositHeader, !isGas);
                SetVisible(depositRowsRoot, !isGas);
                SetVisible(gasFilters, isGas);
                SetVisible(gasHeader, isGas);
                SetVisible(gasRowsRoot, isGas);
                // The content and scrollbar are shared. Do not keep a scroll
                // position, or a stale ore row binding, across page types.
                listPlanet = null;
                lastDeposits = null;
                depositList.ResetGroups();
                depositScroll.StopMovement();
                depositContent.anchoredPosition = Vector2.zero;
            }
            if (!isGas)
            {
                gasPlanet = null;
                gasFactory = null;
                gasCensus = CollectorCensus.Empty;
                return;
            }

            var newTarget = switched || local != gasPlanet || local.factory != gasFactory;
            var changed = newTarget || !ReferenceEquals(gasCensus, census);
            gasPlanet = local;
            gasFactory = local.factory;
            gasCensus = census;
            var choicesChanged = changed && !SameGasChoices(census.Resources);
            if (newTarget || choicesChanged) gasFilter.Reconcile(census.Resources, newTarget);
            var grid = new BatchPanelLayout(width, Math.Max(1, gasFilter.AvailableCount), maxRows, screenHeight, isGas: true);
            if (choicesChanged) RebuildGasChoices(census.Resources, grid);
            if (switched || choicesChanged)
            {
                gasFilters.sizeDelta = new Vector2(inner, grid.FilterHeight);
                Move(gasSelection, grid.FilterHeight - 20);
            }
            var layoutChanged = NeedsDepositLayout(grid);
            if (layoutChanged) ApplyDepositLayout(grid);
            if (changed)
                TextIs(mode, L($"采集器：已建 {census.Built} 台 · 待建 {census.Pending} 台　｜　筛选仅影响列表",
                    $"Collectors: {census.Built} built · {census.Pending} pending | Filters only change this list"));
            if (changed || gasSelectionChanged || layoutChanged)
            {
                var resetScroll = newTarget || choicesChanged || gasSelectionChanged;
                gasSelectionChanged = false;
                gasVisible.Clear();
                foreach (var resource in census.Resources)
                    if (gasFilter.Includes(resource.ItemId)) gasVisible.Add(resource);
                var count = gasVisible.Count;
                SetVisible(depositTrack, count > layoutRows);
                depositContent.sizeDelta = new Vector2(depositRowWidth, grid.DepositContentHeight(count));
                var oldY = resetScroll ? 0f : depositContent.anchoredPosition.y;
                depositScroll.StopMovement();
                depositContent.anchoredPosition = new Vector2(0, Mathf.Clamp(oldY, 0, depositContent.sizeDelta.y - grid.DepositViewportHeight));
                while (gasTiles.Count < Math.Min(count, layoutRows + 1)) gasTiles.Add(BuildGasTile());
                SetVisible(depositEmpty, count == 0);
                TextIs(depositEmpty, gasFilter.AvailableCount == 0 ? L("没有可采集的资源", "No collectable gas resources") :
                    L("在上方选择要查看的资源", "Choose resources to show above"));
                TextIs(gasSelection, L($"资源种类已选择　{gasFilter.SelectedCount}/{gasFilter.AvailableCount}",
                    $"Resource types selected: {gasFilter.SelectedCount}/{gasFilter.AvailableCount}"));
                firstGasRow = -1;
            }
            var fullRate = AutoMinerPlugin.FullRateEnabled;
            if (lastFullRate != fullRate) { lastFullRate = fullRate; firstGasRow = -1; }
            BindGasTiles();
        }

        private bool SameGasChoices(CollectorResource[] resources)
        {
            if (resources.Length != gasChoices.Count) return false;
            for (var i = 0; i < resources.Length; ++i)
                if (resources[i].ItemId != gasChoices[i].Id) return false;
            return true;
        }

        private void RebuildGasChoices(CollectorResource[] resources, BatchPanelLayout grid)
        {
            foreach (var tile in gasChoices)
            {
                SetVisible(tile.Button, false);
                Object.Destroy(tile.Button.gameObject);
            }
            gasChoices.Clear();
            foreach (var resource in resources)
            {
                var id = resource.ItemId;
                var item = LDB.items.Select(id);
                var name = item?.name ?? id.ToString();
                var x = grid.IconX(gasChoices.Count);
                var y = grid.IconY(gasChoices.Count);
                Image image = null;
                var tile = item?.iconSprite != null
                    ? Icon(gasFilters, item.iconSprite, name, x, y, () => ToggleGas(id), out image)
                    : ButtonAt(gasFilters, name.Substring(0, Math.Min(2, name.Length)), x, y, IconSize, IconSize, () => ToggleGas(id));
                tile.tips.tipTitle = name;
                gasChoices.Add((id, tile, image));
            }
        }

        private void ToggleGas(int id)
        {
            if (!active || !showingGas || gasPlanet != GameMain.localPlanet) return;
            if (gasFilter.Toggle(id)) gasSelectionChanged = true;
        }

        private void UpdateGasFilters()
        {
            State(gasAll, gasFilter.AvailableCount > 0, gasFilter.All);
            foreach (var tile in gasChoices)
            {
                var on = gasFilter.Includes(tile.Id);
                State(tile.Button, true, on);
                if (tile.Icon != null) InkIcon(tile.Icon, on ? 1f : 0.42f);
            }
        }

        private GasTile BuildGasTile()
        {
            const float h = BatchPanelLayout.DepositRowPitch;
            var row = Box(gasRowsRoot, "gas-resource", 0, 0, depositRowWidth, h);
            Paint(row, new Color(1f, 1f, 1f, 0.09f));
            const float edge = BatchPanelLayout.DepositSummaryEdge;
            Paint(Box(row, "top-edge", 0, 0, depositRowWidth, edge), SummaryEdgeInk);
            Paint(Box(row, "bottom-edge", 0, h - edge, depositRowWidth, edge), SummaryEdgeInk);
            var icon = Paint(Box(row, "icon", 8, 3, 18, 18), Color.white);
            icon.preserveAspect = true;
            return new GasTile
            {
                Root = row, Icon = icon,
                Name = GasCell(row, "", BatchPanelLayout.GasNameX, BatchPanelLayout.GasNameEnd, h, Ink, TextAnchor.MiddleLeft),
                BaseRate = GasCell(row, "", BatchPanelLayout.GasBaseX, BatchPanelLayout.GasBaseEnd, h, Ink),
                Collectors = GasCell(row, "", BatchPanelLayout.GasCollectorsX, BatchPanelLayout.GasCollectorsEnd, h, Ink),
                Full = GasCell(row, "", BatchPanelLayout.GasFullX, BatchPanelLayout.GasFullEnd, h, Ink),
                Stock = GasCell(row, "", BatchPanelLayout.GasStockX, BatchPanelLayout.GasStockEnd, h, Ink),
                Rate = GasCell(row, "", BatchPanelLayout.GasRateX, BatchPanelLayout.GasRateEnd, h, Ink)
            };
        }

        private Text GasCell(RectTransform parent, string value, float start, float end, float h, Color color,
            TextAnchor alignment = TextAnchor.MiddleRight)
        {
            var width = end - start;
            var slot = Box(parent, "cell", start, 0, width, h);
            slot.gameObject.AddComponent<RectMask2D>();
            var text = Label(slot, value, 13, color, 0, 0, width, h, alignment);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            Fit(text, value);
            return text;
        }

        private static void Fit(Text text, string value)
        {
            TextIs(text, value);
            text.fontSize = 13;
            while (text.fontSize > 8 && text.preferredWidth > text.rectTransform.sizeDelta.x) --text.fontSize;
        }

        private void BindGasTiles()
        {
            var first = BatchPanelLayout.FirstDepositRow(depositContent.anchoredPosition.y, gasVisible.Count, layoutRows);
            if (first == firstGasRow) return;
            firstGasRow = first;
            for (var i = 0; i < gasTiles.Count; ++i)
            {
                var tile = gasTiles[i];
                var index = first + i;
                var show = i <= layoutRows && index < gasVisible.Count;
                SetVisible(tile.Root, show);
                if (!show) continue;
                var row = gasVisible[index];
                Move(tile.Root, index * BatchPanelLayout.DepositRowPitch);
                var item = LDB.items.Select(row.ItemId);
                tile.Icon.sprite = item?.iconSprite;
                tile.Icon.enabled = tile.Icon.sprite != null;
                Fit(tile.Name, item?.name ?? row.ItemId.ToString());
                Fit(tile.BaseRate, row.BasePerSecond.ToString("0.####"));
                Fit(tile.Collectors, row.Collectors.ToString("N0"));
                Fit(tile.Full, row.FullCollectors.ToString("N0"));
                tile.Full.color = row.FullCollectors > 0 ? OverlapInk : Ink;
                Fit(tile.Stock, $"{row.Stored:N0} / {row.Capacity:N0}");
                Fit(tile.Rate, PanelText.Rate(row.TheoreticalPerMinute, AutoMinerPlugin.FullRateEnabled));
            }
        }
    }
}
