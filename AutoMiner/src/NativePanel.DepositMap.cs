using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace AutoMiner;

internal sealed partial class NativePanel
{
    private sealed partial class Window
    {
        private static readonly Color Hairline = new Color32(167, 216, 234, 48);
        private static readonly Color PlotInk = new Color32(0, 8, 13, 164);
        private static readonly Color BadgeBack = new Color32(8, 20, 28, 235);
        private static readonly Color PendingTint = new Color32(166, 214, 255, 242);
        private static Sprite dotSprite, ringSprite, badgeRingSprite, northSprite;
        private static Sprite panelSprite, borderSprite, oreSprite;
        private static Font cachedNumberFont;
        private static bool mapNativeAssetsSearched;

        private RectTransform depositMap, mapHeader, mapBody, mapPlot, mapNorthRoot, mapRulerRoot;
        private RectTransform mapDetailsRoot, mapPointRoot, mapMinerRoot, mapRangeRoot, mapEmptyRoot;
        private Image mapHeaderIcon, mapHeaderLine, mapPlotTopLine, mapPlotBottomLine, mapColumnLine;
        private Image mapCoverageLine, mapMinerLine, mapRateLine, mapCompactRateLine, mapEmptyIcon;
        private Image mapScaleBar, mapScaleTickL, mapScaleTickR;
        private Text mapTitle, mapCount, mapEmptyText, mapEmptyHint, mapPlotEmpty, mapPlotTitle;
        private Text mapCoverageTitle, mapMinerTitle, mapBuiltLabel, mapPendingLabel, mapBuiltZero, mapPendingZero;
        private Text mapStatBuilt, mapStatPending, mapStatUncovered, mapNote, mapRateLabel, mapRate, mapHint, mapHoverHint;
        private Text mapScaleLabel, mapLegendSolid, mapLegendDashed;
        private Image mapSolidKey, mapDashedKeyA, mapDashedKeyB;
        private readonly Image[] mapStateMarks = new Image[3], mapBuiltIcons = new Image[3], mapPendingIcons = new Image[3];
        private readonly Text[] mapStateLabels = new Text[3], mapStateValues = new Text[3], mapBuiltCounts = new Text[3], mapPendingCounts = new Text[3];
        private MapGridGraphic mapGrid;
        private MapRangeGraphic mapRangeGraphic;
        private readonly List<MapRangeGraphic> mapRangeBatches = new();
        private readonly List<DepositRangeArt> mapContours = new();
        private readonly List<MapPointView> mapPoints = new();
        private readonly List<MapMinerView> mapMiners = new();
        private long mapSignature, mapContourSignature;
        private bool mapHasSignature, mapHasContourSignature, mapLastLayoutHasRow;
        private float mapLayoutWidth, mapLayoutHeight;
        private DepositMapLayout mapLayout;
        private DepositRow[] mapRowsSeen;
        private (EVeinType Type, int Group) mapSelectionSeen;
        private bool mapSelectedSeen, mapFullRateSeen;

        private sealed class MapPointView
        {
            internal UIButton Button;
            internal Image Shadow, Dot;
            internal MapPointHitFilter HitFilter;
            internal Vector2 PlotCenter;
        }

        private sealed class MapMinerView
        {
            internal UIButton Button;
            internal Image Back, Ring, Icon;
            internal MapMinerHitFilter HitFilter;
        }

        // Node discs use a circular hit region so the larger fixed markers do
        // not capture pointer hits through their square button corners.
        private sealed class MapPointHitFilter : MonoBehaviour, ICanvasRaycastFilter
        {
            internal RectTransform Plot;
            internal Vector2 Center;
            internal float Radius;

            public bool IsRaycastLocationValid(Vector2 screen, Camera camera)
            {
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Plot, screen, camera, out var local)) return false;
                var bounds = Plot.rect;
                var point = new Vector2(local.x - bounds.xMin, bounds.yMax - local.y);
                return (point - Center).sqrMagnitude <= Radius * Radius;
            }
        }

        // Badges draw above ore symbols, but their transparent hit rectangles
        // must not hide a nearby ore's tooltip. A tie still selects the miner.
        private sealed class MapMinerHitFilter : MonoBehaviour, ICanvasRaycastFilter
        {
            internal RectTransform Plot;
            internal List<MapPointView> Points;
            internal Vector2 Center;

            public bool IsRaycastLocationValid(Vector2 screen, Camera camera)
            {
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Plot, screen, camera, out var local)) return false;
                var bounds = Plot.rect;
                var point = new Vector2(local.x - bounds.xMin, bounds.yMax - local.y);
                var distance = (point - Center).sqrMagnitude;
                foreach (var ore in Points)
                {
                    if (!ore.Button.gameObject.activeInHierarchy) continue;
                    var toOre = (point - ore.PlotCenter).sqrMagnitude;
                    if (toOre < DepositMapLayout.NodePickRadiusSquared && toOre + 0.1f < distance) return false;
                }
                return true;
            }
        }

        private static Color StateInk(int i) => i == 0 ? FullCoverageInk : i == 1 ? ReuseInk : OverlapInk;
        private static Sprite StateSprite(int i) => i == 1 ? ringSprite : dotSprite;

        private void LoadMapArt()
        {
            if (dotSprite == null)
            {
                dotSprite = MarkSprite("Dot", (x, y) => (0.465f - Mathf.Sqrt(x * x + y * y)) * 42f);
                ringSprite = MarkSprite("Ring", (x, y) =>
                {
                    var r = Mathf.Sqrt(x * x + y * y);
                    return Mathf.Min(0.465f - r, r - 0.295f) * 42f;
                });
                badgeRingSprite = MarkSprite("BadgeRing", (x, y) =>
                {
                    var r = Mathf.Sqrt(x * x + y * y);
                    return Mathf.Min(0.473f - r, r - 0.407f) * 62f;
                });
                northSprite = MarkSprite("North", (x, y) => Mathf.Min(0.41f - Mathf.Abs(y), (0.42f - y) * 0.53f - Mathf.Abs(x)) * 55f);
            }
            if (mapNativeAssetsSearched) return;
            mapNativeAssetsSearched = true;
            void Take(Sprite sprite)
            {
                if (sprite == null) return;
                if (sprite.name == "window-content-2") panelSprite ??= sprite;
                else if (sprite.name == "window-border-4") borderSprite ??= sprite;
                else if (sprite.name == "ore-icon") oreSprite ??= sprite;
            }
            if (UIRoot.instance != null)
                foreach (var image in UIRoot.instance.GetComponentsInChildren<Image>(true)) Take(image.sprite);
            if (panelSprite == null || borderSprite == null || oreSprite == null)
                foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>()) Take(sprite);
            if (panelSprite == null)
                AutoMinerPlugin.Warn("AutoMiner map native sprites partly unavailable (no plot sprite); using flat plot surface.");
            foreach (var candidate in Resources.FindObjectsOfTypeAll<Font>())
                if (candidate != null && candidate.name == "SAIRASB") { cachedNumberFont = candidate; break; }
        }

        private static Sprite MarkSprite(string name, Func<float, float, float> alpha)
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "AutoMinerMap" + name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; ++y)
                for (var x = 0; x < size; ++x)
                {
                    var a = alpha((x + 0.5f) / size - 0.5f, (y + 0.5f) / size - 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
                }
            texture.SetPixels32(pixels);
            texture.Apply(false);
            var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = texture.name;
            return sprite;
        }

        private static void Style(Image image, Sprite art, bool sliced = false)
        {
            image.sprite = art;
            image.type = art != null && sliced ? Image.Type.Sliced : Image.Type.Simple;
            image.pixelsPerUnitMultiplier = sliced ? 2f : 1f;
            image.raycastTarget = false;
        }

        private static Image MarkBox(RectTransform parent, string name, Color color, Sprite art = null)
        {
            var image = Paint(Box(parent, name, 0, 0, 1, 1), color);
            Style(image, art);
            return image;
        }

        private Text MapLabel(RectTransform parent, string value, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft, bool numeric = false, int minimum = 0)
        {
            var label = Label(parent, value, size, color, 0, 0, 10, 24, align);
            if (numeric && cachedNumberFont != null) label.font = cachedNumberFont;
            label.horizontalOverflow = minimum > 0 ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            if (minimum > 0)
            {
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = minimum;
                label.resizeTextMaxSize = size;
            }
            return label;
        }

        private void BuildDepositMap()
        {
            if (depositMap != null) return;
            LoadMapArt();
            depositMap = Box(body, "deposit-map", 0, 0, 0, 0);
            depositMap.gameObject.SetActive(false);
            mapHeader = Box(depositMap, "map-header", 0, 0, 0, 0);
            Paint(mapHeader, new Color32(0, 0, 0, 56));
            mapHeaderLine = MarkBox(mapHeader, "header-line", Hairline);
            mapHeaderIcon = MarkBox(mapHeader, "map-header-icon", Color.white);
            mapHeaderIcon.preserveAspect = true;
            mapTitle = MapLabel(mapHeader, "", 18, Ink, minimum: 12);
            mapCount = MapLabel(mapHeader, "", 14, Ink, TextAnchor.MiddleRight, minimum: 10);
            mapBody = Box(depositMap, "map-body", 0, 0, 0, 0);
            mapPlotTitle = MapLabel(mapBody, L("矿机覆盖范围", "Mining ranges"), 14, Ink);
            mapPlot = Box(mapBody, "map-plot", 0, 0, 0, 0);
            Style(Paint(mapPlot, PlotInk), panelSprite, true);
            mapPlot.gameObject.AddComponent<RectMask2D>();
            mapGrid = Box(mapPlot, "grid", 0, 0, 0, 0).gameObject.AddComponent<MapGridGraphic>();
            mapGrid.raycastTarget = false;
            mapRangeRoot = Box(mapPlot, "map-ranges", 0, 0, 0, 0);
            AddRangeBatch();
            mapRangeGraphic = mapRangeBatches[0];
            mapPlotTopLine = MarkBox(mapPlot, "plot-top-line", Hairline);
            mapPlotBottomLine = MarkBox(mapPlot, "plot-bottom-line", new Color32(167, 216, 234, 29));
            mapNorthRoot = Box(mapPlot, "map-north", 0, 0, 24, 32);
            Place(MarkBox(mapNorthRoot, "north-arrow", ProgressInk, northSprite).rectTransform, 6, 0, 12, 12);
            Place(MapLabel(mapNorthRoot, "N", 12, Ink, TextAnchor.MiddleCenter, true).rectTransform, 0, 12, 24, 19);
            mapRulerRoot = Box(mapPlot, "map-ruler", 0, 0, 1, 22);
            mapScaleBar = MarkBox(mapRulerRoot, "scale-bar", Ink);
            mapScaleTickL = MarkBox(mapRulerRoot, "scale-tick-left", Ink);
            mapScaleTickR = MarkBox(mapRulerRoot, "scale-tick-right", Ink);
            mapScaleLabel = MapLabel(mapRulerRoot, "", 11, Ink, numeric: true);
            mapPlotEmpty = MapLabel(mapPlot, L("没有可投影的矿点", "No plottable veins"), 14, Hint, TextAnchor.MiddleCenter);
            mapPointRoot = Box(mapPlot, "map-points", 0, 0, 0, 0);
            mapMinerRoot = Box(mapPlot, "map-miners", 0, 0, 0, 0);

            mapSolidKey = MarkBox(mapBody, "range-legend-built", MapRangeGraphic.BuiltInk);
            mapDashedKeyA = MarkBox(mapBody, "range-legend-pending-a", MapRangeGraphic.PendingInk);
            mapDashedKeyB = MarkBox(mapBody, "range-legend-pending-b", MapRangeGraphic.PendingInk);
            mapLegendSolid = MapLabel(mapBody, L("已建范围", "Built range"), 12, Ink);
            mapLegendDashed = MapLabel(mapBody, L("待建范围", "Pending range"), 12, Ink);
            mapHoverHint = MapLabel(mapBody, L("悬停看明细", "Hover for details"), 11, Hint, TextAnchor.MiddleRight);
            mapHint = MapLabel(mapBody, L("轮廓是采矿范围，点色表示绑定", "Outlines show range; node colours show bindings"), 11, Hint, minimum: 10);
            mapColumnLine = MarkBox(mapBody, "readout-separator", Hairline);
            mapDetailsRoot = Box(mapBody, "map-details", 0, 0, 0, 0);
            mapCoverageTitle = MapLabel(mapDetailsRoot, L("矿点覆盖", "Node coverage"), 14, Ink);
            mapCoverageLine = MarkBox(mapDetailsRoot, "coverage-separator", Hairline);
            for (var i = 0; i < mapStateLabels.Length; ++i)
            {
                mapStateMarks[i] = MarkBox(mapDetailsRoot, "state-mark-" + i, StateInk(i), StateSprite(i));
                mapStateLabels[i] = MapLabel(mapDetailsRoot, i == 0 ? L("已建覆盖", "Built") :
                    i == 1 ? L("仅待建覆盖", "Pending only") : L("无矿机覆盖", "No miner"), 13, Ink, minimum: 11);
                mapStateValues[i] = MapLabel(mapDetailsRoot, "", 16, StateInk(i), TextAnchor.MiddleRight, true, 11);
            }
            (mapStatBuilt, mapStatPending, mapStatUncovered) = (mapStateValues[0], mapStateValues[1], mapStateValues[2]);
            mapNote = MapLabel(mapDetailsRoot, L("左表未覆盖 = 仅待建 + 无矿机", "Missing = pending only + no miner"), 11, Hint, minimum: 10);
            mapMinerLine = MarkBox(mapDetailsRoot, "miner-separator", Hairline);
            mapMinerTitle = MapLabel(mapDetailsRoot, L("矿机", "Miners"), 14, Ink);
            mapBuiltLabel = MapLabel(mapDetailsRoot, "", 13, Ink, minimum: 11);
            mapPendingLabel = MapLabel(mapDetailsRoot, "", 13, Ink, minimum: 11);
            mapBuiltZero = MapLabel(mapDetailsRoot, L("0 台", "0"), 13, Hint, TextAnchor.MiddleRight);
            mapPendingZero = MapLabel(mapDetailsRoot, L("0 台", "0"), 13, Hint, TextAnchor.MiddleRight);
            for (var i = 0; i < mapBuiltIcons.Length; ++i)
            {
                var sprite = LDB.items.Select(MapMinerProto((DepositMinerKind)i))?.iconSprite;
                mapBuiltIcons[i] = MarkBox(mapDetailsRoot, "built-miner-icon-" + i, Color.white, sprite);
                mapPendingIcons[i] = MarkBox(mapDetailsRoot, "pending-miner-icon-" + i, PendingTint, sprite);
                mapBuiltIcons[i].preserveAspect = mapPendingIcons[i].preserveAspect = true;
                mapBuiltCounts[i] = MapLabel(mapDetailsRoot, "", 13, Ink, TextAnchor.MiddleRight, numeric: true, minimum: 10);
                mapPendingCounts[i] = MapLabel(mapDetailsRoot, "", 13, Ink, TextAnchor.MiddleRight, numeric: true, minimum: 10);
            }
            mapRateLine = MarkBox(mapDetailsRoot, "rate-separator", Hairline);
            mapCompactRateLine = MarkBox(mapDetailsRoot, "compact-rate-separator", Hairline);
            mapRateLabel = MapLabel(mapDetailsRoot, L("已建理论产量", "Built output"), 12, Ink, minimum: 10);
            mapRate = MapLabel(mapDetailsRoot, "", 16, ProgressInk, TextAnchor.MiddleRight, true, 11);

            mapEmptyRoot = Box(depositMap, "map-empty", 0, 0, 1, 1);
            mapEmptyIcon = MarkBox(mapEmptyRoot, "empty-ore-icon", Hint, oreSprite ?? LDB.veins.Select((int)EVeinType.Iron)?.iconSprite);
            mapEmptyIcon.preserveAspect = true;
            mapEmptyIcon.enabled = mapEmptyIcon.sprite != null;
            mapEmptyText = MapLabel(mapEmptyRoot, "", 16, Ink, TextAnchor.MiddleCenter, minimum: 12);
            mapEmptyHint = MapLabel(mapEmptyRoot, "", 13, Hint, TextAnchor.MiddleCenter, minimum: 10);
        }

        private void AddRangeBatch()
        {
            var batch = Box(mapRangeRoot, "range-contours-" + mapRangeBatches.Count, 0, 0, 0, 0).gameObject.AddComponent<MapRangeGraphic>();
            batch.raycastTarget = false;
            mapRangeBatches.Add(batch);
        }

        private void ApplyDepositMapLayout(BatchPanelLayout grid)
        {
            var visible = grid.RightPaneWidth > 0 && !showingGas;
            if (!visible)
            {
                if (depositMap != null && depositMap.gameObject.activeSelf)
                {
                    CloseDepositMapTips();
                    SetVisible(depositMap, false);
                    mapHasSignature = false;
                }
                return;
            }
            BuildDepositMap();
            Place(depositMap, grid.RightPaneX, grid.DepositTop, grid.RightPaneWidth, grid.RightPaneHeight);
            SetVisible(depositMap, true);
        }

        private void CloseDepositMapTips()
        {
            foreach (var point in mapPoints) if (point.Button.tipShowing) point.Button.CloseTip();
            foreach (var miner in mapMiners) if (miner.Button.tipShowing) miner.Button.CloseTip();
        }

        private void LayoutDepositMap(float paneWidth, float paneHeight, bool hasRow)
        {
            mapLayoutWidth = paneWidth;
            mapLayoutHeight = paneHeight;
            mapLastLayoutHasRow = hasRow;
            mapLayout = new DepositMapLayout(paneWidth, paneHeight);
            var p = mapLayout;
            const float side = DepositMapLayout.Side, top = DepositMapLayout.PlotTop, h = DepositMapLayout.HeaderHeight;
            Place(mapHeader, 0, 0, paneWidth, h);
            Place(mapHeaderLine.rectTransform, 0, h - 1, paneWidth, 1);
            Place(mapHeaderIcon.rectTransform, side, 8, 24, 24);
            var titleX = side + (hasRow ? 33 : 0);
            Place(mapTitle.rectTransform, titleX, 0, DepositMapLayout.HeaderTitleRight(paneWidth, hasRow) - titleX, h);
            Place(mapCount.rectTransform, DepositMapLayout.HeaderCountLeft(paneWidth), 0, DepositMapLayout.HeaderCountWidth, h);
            Place(mapEmptyRoot, 0, h, paneWidth, paneHeight - h);
            var centerY = (paneHeight - h) * 0.5f;
            Place(mapEmptyIcon.rectTransform, (paneWidth - 30) * 0.5f, centerY - 53, 30, 30);
            Place(mapEmptyText.rectTransform, side, centerY - 14, p.Inner, 28);
            Place(mapEmptyHint.rectTransform, side, centerY + 15, p.Inner, 24);
            Place(mapBody, 0, 0, paneWidth, paneHeight);
            Place(mapPlotTitle.rectTransform, side, DepositMapLayout.SectionY, p.PlotWidth, 22);
            Place(mapPlot, side, top, p.PlotWidth, p.PlotHeight);
            Place(mapGrid.rectTransform, 0, 0, p.PlotWidth, p.PlotHeight);
            Place(mapRangeRoot, 0, 0, p.PlotWidth, p.PlotHeight);
            Place(mapPlotTopLine.rectTransform, 3, 0, p.PlotWidth - 6, 1);
            Place(mapPlotBottomLine.rectTransform, 3, p.PlotHeight - 1, p.PlotWidth - 6, 1);
            Place(mapNorthRoot, p.PlotWidth - DepositMapLayout.NorthLeftFromRight, DepositMapLayout.NorthTop,
                DepositMapLayout.NorthWidth, DepositMapLayout.NorthHeight);
            Place(mapRulerRoot, 0, p.PlotHeight - DepositMapLayout.RulerHeight, p.PlotWidth, DepositMapLayout.RulerHeight);
            Place(mapPlotEmpty.rectTransform, side, p.PlotHeight * 0.5f - 12, p.PlotWidth - 2 * side, 24);
            Place(mapPointRoot, 0, 0, p.PlotWidth, p.PlotHeight);
            Place(mapMinerRoot, 0, 0, p.PlotWidth, p.PlotHeight);
            Place(mapSolidKey.rectTransform, side, p.LegendY + 8, 18, 1);
            Place(mapDashedKeyA.rectTransform, side + 100, p.LegendY + 8, 6, 1);
            Place(mapDashedKeyB.rectTransform, side + 109, p.LegendY + 8, 6, 1);
            Place(mapLegendSolid.rectTransform, side + 24, p.LegendY, 75, 18);
            Place(mapLegendDashed.rectTransform, side + 124, p.LegendY, 93, 18);
            Place(mapHoverHint.rectTransform, side + p.PlotWidth - 90, p.LegendY, 90, 18);
            SetVisible(mapHoverHint, p.ShowHover);
            Place(mapHint.rectTransform, side, p.HintY, p.Stacked ? p.Inner : p.PlotWidth, DepositMapLayout.HintHeight);
            Place(mapColumnLine.rectTransform, p.ReadoutX - 8, 48, 1, p.PlotHeight + top - 48);
            SetVisible(mapColumnLine, !p.Stacked);
            LayoutMapReadout(p);
        }

        private void LayoutMapReadout(DepositMapLayout p)
        {
            var x = p.ReadoutX;
            var w = p.ReadoutWidth;
            Place(mapCoverageTitle.rectTransform, x, p.ReadoutTop, w, 22);
            Place(mapCoverageLine.rectTransform, x, p.ReadoutTop + 24, w, 1);
            SetVisible(mapCoverageLine, !p.Stacked);
            for (var i = 0; i < mapStateLabels.Length; ++i)
            {
                var legend = DepositMapLayout.NodeLegendDiameter;
                var sx = p.StatusX(i);
                var sy = p.StatusY(i);
                Place(mapStateMarks[i].rectTransform, sx, sy + (DepositMapLayout.RowHeight - legend) * 0.5f, legend, legend);
                Place(mapStateLabels[i].rectTransform, sx + legend + DepositMapLayout.NodeLegendGap, sy,
                    p.StatusWidth - legend - DepositMapLayout.NodeLegendGap - DepositMapLayout.CountWidth - 3, 24);
                Place(mapStateValues[i].rectTransform, sx + p.StatusWidth - DepositMapLayout.CountWidth, sy, DepositMapLayout.CountWidth, 24);
            }
            Place(mapNote.rectTransform, x, p.ReadoutNoteY, w, 22);
            Place(mapMinerLine.rectTransform, x, p.ReadoutNoteY + 26, w, 1);
            Place(mapMinerTitle.rectTransform, x, p.ReadoutNoteY + 31, w, 22);
            SetVisible(mapMinerTitle, !p.Stacked);
            TextIs(mapBuiltLabel, p.Stacked ? L("已建矿机", "Built miners") : L("已建", "Built"));
            TextIs(mapPendingLabel, p.Stacked ? L("待建矿机", "Pending") : L("待建", "Pending"));
            Place(mapBuiltLabel.rectTransform, x, p.BuiltY, 70, 24);
            Place(mapPendingLabel.rectTransform, x, p.PendingY, 70, 24);
            var rw = p.Stacked ? DepositMapLayout.CompactMinerWidth : w;
            Place(mapBuiltZero.rectTransform, x + rw - 44, p.BuiltY, 44, 24);
            Place(mapPendingZero.rectTransform, x + rw - 44, p.PendingY, 44, 24);
            SetVisible(mapRateLine, !p.Stacked);
            SetVisible(mapCompactRateLine, p.Stacked);
            if (p.Stacked)
            {
                var left = x + rw + 16;
                var rateWidth = w - rw - 16;
                Place(mapCompactRateLine.rectTransform, left - 8, p.BuiltY + 4, 1, 40);
                mapRateLabel.alignment = TextAnchor.MiddleRight;
                Place(mapRateLabel.rectTransform, left, p.BuiltY, rateWidth, 22);
                Place(mapRate.rectTransform, left, p.RateY, rateWidth, 24);
            }
            else
            {
                Place(mapRateLine.rectTransform, x, p.RateY - 6, w, 1);
                mapRateLabel.alignment = TextAnchor.MiddleLeft;
                Place(mapRateLabel.rectTransform, x, p.RateY, 86, 24);
                Place(mapRate.rectTransform, x + 88, p.RateY, w - 88, 24);
            }
        }

        private void EnsureDepositSelection(DepositRow[] rows)
        {
            rows ??= Array.Empty<DepositRow>();
            var selectedExists = false;
            if (hasSelectedDeposit)
                foreach (var row in rows)
                    if (row.Type == selectedDeposit.Type && row.Group == selectedDeposit.Group && listSelection.Contains(row.Type))
                    {
                        selectedExists = true;
                        break;
                    }
            if (selectedExists) return;
            for (var i = 0; i < depositList.Entries.Count; ++i)
            {
                var entry = depositList.Entries[i];
                if (entry.IsSummary) continue;
                selectedDeposit = (entry.Row.Type, entry.Row.Group);
                hasSelectedDeposit = true;
                selectionDirty = true;
                return;
            }
            hasSelectedDeposit = false;
            selectionDirty = true;
        }

        private void SelectDeposit(DepositRow row)
        {
            selectedDeposit = (row.Type, row.Group);
            hasSelectedDeposit = true;
            selectionDirty = true;
        }

        private DepositRow? SelectedRow()
        {
            if (!hasSelectedDeposit || lastDeposits == null) return null;
            foreach (var row in lastDeposits)
                if (row.Type == selectedDeposit.Type && row.Group == selectedDeposit.Group && listSelection.Contains(row.Type)) return row;
            return null;
        }

        private int OrdinalOf(DepositRow row)
        {
            var ordinal = 0;
            if (lastDeposits == null) return 1;
            foreach (var item in lastDeposits)
            {
                if (item.Type != row.Type) continue;
                ++ordinal;
                if (item.Group == row.Group) return ordinal;
            }
            return Math.Max(1, ordinal);
        }

        private static long ContourSignature(DepositRow row)
        {
            unchecked
            {
                var p = row.Projection;
                long key = (int)row.Type * 31L + row.Group;
                void Mix(int n) => key = key * 31 + n;
                Mix(p.Up.GetHashCode()); Mix(p.East.GetHashCode()); Mix(p.North.GetHashCode()); Mix(p.Radius.GetHashCode());
                foreach (var miner in row.Miners)
                {
                    Mix((int)miner.Kind); Mix(miner.Built ? 1 : 0); Mix(miner.ModelIndex);
                    Mix(miner.WorldPosition.GetHashCode()); Mix(miner.WorldRotation.GetHashCode());
                }
                return key;
            }
        }

        private static long ReadoutSignature(DepositRow row, int ordinal, long geometry)
        {
            unchecked
            {
                long key = geometry;
                void Mix(int n) => key = key * 31 + n;
                Mix(ordinal); Mix(row.Total); Mix(row.Covered); Mix(row.PendingCovered);
                Mix(row.Mining.PerMinute.GetHashCode()); Mix(AutoMinerPlugin.FullRateEnabled ? 1 : 0);
                foreach (var point in row.Nodes)
                {
                    Mix(point.VeinId); Mix((int)point.State); Mix(point.Local.GetHashCode());
                }
                foreach (var miner in row.Miners)
                {
                    Mix(miner.Local.GetHashCode()); Mix(miner.BoundNodes); Mix(miner.Funded ? 1 : 0);
                }
                return key;
            }
        }

        private void UpdateDepositMap()
        {
            if (!wide || depositMap == null || !depositMap.gameObject.activeSelf) return;
            var w = depositMap.sizeDelta.x;
            var h = depositMap.sizeDelta.y;
            var sameSize = Mathf.Abs(mapLayoutWidth - w) < 0.5f && Mathf.Abs(mapLayoutHeight - h) < 0.5f;
            var fullRate = AutoMinerPlugin.FullRateEnabled;
            if (mapHasSignature && sameSize && ReferenceEquals(mapRowsSeen, lastDeposits) &&
                mapSelectedSeen == hasSelectedDeposit && mapSelectionSeen == selectedDeposit && mapFullRateSeen == fullRate) return;
            mapRowsSeen = lastDeposits;
            mapSelectionSeen = selectedDeposit;
            mapSelectedSeen = hasSelectedDeposit;
            mapFullRateSeen = fullRate;
            var row = SelectedRow();
            var hasRow = row.HasValue;
            var relayout = mapLastLayoutHasRow != hasRow || !sameSize;
            if (relayout) LayoutDepositMap(w, h, hasRow);
            SetVisible(mapCount, hasRow);
            SetVisible(mapHeaderIcon, hasRow);
            SetVisible(mapBody, hasRow);
            SetVisible(mapDetailsRoot, hasRow);
            SetVisible(mapEmptyRoot, !hasRow);
            if (!hasRow)
            {
                if (mapHasSignature) CloseDepositMapTips();
                TextIs(mapTitle, L("矿簇详情", "Deposit details"));
                var noMatch = depositList.Entries.Count == 0;
                TextIs(mapEmptyText, noMatch ? L("没有匹配的矿簇", "No matching deposits") : L("未选择矿簇", "No deposit selected"));
                TextIs(mapEmptyHint, noMatch ? L("调整上方矿物筛选后再查看", "Adjust the mineral filters above") : L("展开矿组后选择矿簇", "Expand a group and choose a deposit"));
                mapRangeGraphic.BuiltCount = mapRangeGraphic.PendingCount = 0;
                mapHasSignature = false;
                return;
            }
            var value = row.Value;
            var ordinal = OrdinalOf(value);
            var geometry = ContourSignature(value);
            var signature = ReadoutSignature(value, ordinal, geometry);
            if (mapHasSignature && signature == mapSignature && !relayout) return;
            mapHasSignature = true;
            mapSignature = signature;
            var mineral = PanelText.Mineral(value.Type, PanelText.UsesChinese(Localization.CurrentLanguageLCID));
            var vein = LDB.veins.Select((int)value.Type);
            mapHeaderIcon.sprite = vein?.iconSprite ?? LDB.items.Select(vein?.MiningItem ?? 0)?.iconSprite;
            mapHeaderIcon.enabled = mapHeaderIcon.sprite != null;
            TextIs(mapTitle, $"{mineral} #{ordinal:D2}");
            TextIs(mapCount, L($"{value.Total} 个矿点", $"{value.Total} nodes"));
            SetMapCount(mapStatBuilt, value.Covered, StateInk(0));
            SetMapCount(mapStatPending, value.PendingCovered, StateInk(1));
            SetMapCount(mapStatUncovered, value.Uncovered, StateInk(2));
            TextIs(mapRate, PanelText.Rate(value.Mining.PerMinute, AutoMinerPlugin.FullRateEnabled) + " /min");
            mapRate.color = value.Mining.PerMinute > 0d ? ProgressInk : Ink;
            var built = new[] { value.Mining.Small, value.Mining.Large, value.Mining.Oil };
            var pending = new int[3];
            foreach (var miner in value.Miners) if (!miner.Built) ++pending[(int)miner.Kind];
            PlaceMachineCounts(built, mapBuiltIcons, mapBuiltCounts, mapBuiltZero, mapLayout.BuiltY);
            PlaceMachineCounts(pending, mapPendingIcons, mapPendingCounts, mapPendingZero, mapLayout.PendingY);
            if (!mapHasContourSignature || mapContourSignature != geometry)
            {
                mapContours.Clear();
                foreach (var miner in value.Miners)
                {
                    if (miner.Kind == DepositMinerKind.Oil) continue;
                    var outline = DepositRangeContour.Build(value, miner);
                    if (outline != null && outline.Length >= 3) mapContours.Add(new DepositRangeArt(outline, miner.Built));
                }
                mapHasContourSignature = true;
                mapContourSignature = geometry;
            }
            UpdateMapPlot(value, mineral, ordinal);
        }

        private static void SetMapCount(Text label, int count, Color color)
        {
            TextIs(label, count.ToString(CultureInfo.InvariantCulture));
            label.color = count == 0 ? Hint : color;
        }

        private void PlaceMachineCounts(int[] values, Image[] icons, Text[] labels, Text zero, float y)
        {
            var count = 0;
            foreach (var value in values) if (value > 0) ++count;
            SetVisible(zero, count == 0);
            var width = mapLayout.Stacked ? DepositMapLayout.CompactMinerWidth : mapLayout.ReadoutWidth;
            var left = mapLayout.ReadoutX + width - count * DepositMapLayout.SlotPitch;
            for (var i = 0; i < icons.Length; ++i)
            {
                var present = values[i] > 0;
                SetVisible(icons[i], present);
                SetVisible(labels[i], present);
                if (!present) continue;
                var art = i == 1 ? DepositMapLayout.SlotIcon : DepositMapLayout.SlotIcon - 2;
                Place(icons[i].rectTransform, left, y + (24 - art) / 2f, art, art);
                Place(labels[i].rectTransform, left + DepositMapLayout.SlotNumberOffset, y, DepositMapLayout.SlotNumberWidth, 24);
                TextIs(labels[i], "×" + values[i].ToString(CultureInfo.InvariantCulture));
                left += DepositMapLayout.SlotPitch;
            }
        }

        private void UpdateMapPlot(DepositRow row, string mineral, int ordinal)
        {
            var p = mapLayout;
            var hasPoints = row.Nodes.Length != 0;
            SetVisible(mapRulerRoot, hasPoints);
            SetVisible(mapNorthRoot, hasPoints);
            SetVisible(mapPlotEmpty, !hasPoints);
            SetVisible(mapRangeRoot, hasPoints);
            SetVisible(mapPointRoot, hasPoints);
            SetVisible(mapMinerRoot, hasPoints);
            mapGrid.enabled = hasPoints;
            if (!hasPoints)
            {
                CloseDepositMapTips();
                mapRangeGraphic.BuiltCount = mapRangeGraphic.PendingCount = 0;
                return;
            }
            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minY = float.MaxValue;
            var maxY = float.MinValue;
            void Include(Vector2 point)
            {
                minX = Mathf.Min(point.x, minX); maxX = Mathf.Max(point.x, maxX);
                minY = Mathf.Min(point.y, minY); maxY = Mathf.Max(point.y, maxY);
            }
            foreach (var n in row.Nodes) Include(n.Local);
            foreach (var m in row.Miners) Include(m.Local);
            foreach (var shape in mapContours) foreach (var vertex in shape.Outline) Include(vertex);
            var fit = DepositMapLayout.Fit(minX, maxX, minY, maxY, p.PlotWidth, p.PlotHeight);
            mapGrid.SetFit(fit);
            var metres = DepositMapLayout.NiceBarMeters(fit.Scale);
            var barWidth = metres * fit.Scale;
            const float start = DepositMapLayout.RulerScaleX;
            Place(mapScaleBar.rectTransform, start, 11, barWidth, 1);
            Place(mapScaleTickL.rectTransform, start, 8, 1, 7);
            Place(mapScaleTickR.rectTransform, start + barWidth - 1, 8, 1, 7);
            Place(mapScaleLabel.rectTransform, start + barWidth + DepositMapLayout.RulerScaleLabelOffset, 1, DepositMapLayout.RulerScaleLabelWidth, 20);
            TextIs(mapScaleLabel, metres.ToString("0.##", CultureInfo.InvariantCulture) + " m");
            DrawContours(fit);
            DrawNodes(row, fit, mineral, ordinal);
            DrawMiners(row, fit, mineral, ordinal);
        }

        private void DrawContours(DepositMapFit fit)
        {
            var built = 0;
            foreach (var c in mapContours) if (c.Built) ++built;
            mapRangeGraphic.BuiltCount = built;
            mapRangeGraphic.PendingCount = mapContours.Count - built;
            const int batchSize = MapRangeGraphic.BatchSize;
            var batches = Mathf.Max(1, (mapContours.Count + batchSize - 1) / batchSize);
            while (mapRangeBatches.Count < batches) AddRangeBatch();
            for (var i = 0; i < mapRangeBatches.Count; ++i)
            {
                var batch = mapRangeBatches[i];
                SetVisible(batch, i < batches);
                if (i >= batches) continue;
                Place(batch.rectTransform, 0, 0, mapLayout.PlotWidth, mapLayout.PlotHeight);
                batch.Assign(mapContours, i * batchSize, Mathf.Min(batchSize, mapContours.Count - i * batchSize), fit);
            }
        }

        private void DrawNodes(DepositRow row, DepositMapFit fit, string mineral, int ordinal)
        {
            var hit = DepositMapLayout.NodeHitDiameter;
            var visual = DepositMapLayout.NodeVisualDiameter;
            var disc = DepositMapLayout.NodeDiscDiameter;
            var shadowInset = (hit - visual) * 0.5f;
            var discInset = (hit - disc) * 0.5f;
            while (mapPoints.Count < row.Nodes.Length)
            {
                var button = MapHoverButton(mapPointRoot, "map-point", hit);
                var rect = (RectTransform)button.transform;
                var filter = button.gameObject.AddComponent<MapPointHitFilter>();
                filter.Plot = mapPlot;
                var shadow = MarkBox(rect, "point-shadow", BadgeBack, dotSprite);
                var dot = MarkBox(rect, "point-dot", Color.white, dotSprite);
                Place(shadow.rectTransform, shadowInset, shadowInset, visual, visual);
                Place(dot.rectTransform, discInset, discInset, disc, disc);
                mapPoints.Add(new MapPointView { Button = button, Shadow = shadow, Dot = dot, HitFilter = filter });
            }
            var count = 0;
            for (var state = 0; state < 3; ++state)
                foreach (var node in row.Nodes)
                {
                    if ((int)node.State != state) continue;
                    var view = mapPoints[count++];
                    var (px, py) = fit.Project(node.Local.x, node.Local.y);
                    view.PlotCenter = new Vector2(px, py);
                    view.HitFilter.Center = view.PlotCenter;
                    view.HitFilter.Radius = hit * 0.5f;
                    Place((RectTransform)view.Button.transform, px - hit / 2, py - hit / 2, hit, hit);
                    Place(view.Shadow.rectTransform, shadowInset, shadowInset, visual, visual);
                    Place(view.Dot.rectTransform, discInset, discInset, disc, disc);
                    var index = 2 - state;
                    view.Dot.color = StateInk(index);
                    view.Dot.sprite = StateSprite(index);
                    view.Shadow.sprite = dotSprite;
                    SetVisible(view.Button, true);
                    var title = index == 0 ? L("已建覆盖", "Built coverage") : index == 1 ? L("仅待建覆盖", "Pending-only coverage") : L("无矿机覆盖", "No miner coverage");
                    var status = index == 0 ? L("已被建成的矿机绑定", "Bound by a built miner") : index == 1 ? L("仅被待建矿机引用", "Referenced only by pending miners") : L("未被任何矿机引用", "Not referenced by any miner");
                    SetMapTip(view.Button, title, $"{mineral} #{ordinal:D2} · {status}");
                }
            for (var i = count; i < mapPoints.Count; ++i) SetVisible(mapPoints[i].Button, false);
        }

        private static int MapMinerProto(DepositMinerKind type) => type == DepositMinerKind.Large ? WorldOps.Large : type == DepositMinerKind.Oil ? WorldOps.Oil : WorldOps.Small;

        private void DrawMiners(DepositRow row, DepositMapFit fit, string mineral, int ordinal)
        {
            while (mapMiners.Count < row.Miners.Length)
            {
                var button = MapHoverButton(mapMinerRoot, "map-miner", 34);
                var rect = (RectTransform)button.transform;
                var badge = MarkBox(rect, "miner-icon", Color.white);
                var filter = rect.gameObject.AddComponent<MapMinerHitFilter>();
                filter.Plot = mapPlot;
                filter.Points = mapPoints;
                mapMiners.Add(new MapMinerView
                {
                    Button = button, Back = MarkBox(rect, "miner-back", BadgeBack), Ring = MarkBox(rect, "miner-ring", Color.white), Icon = badge,
                    HitFilter = filter
                });
                badge.transform.SetAsLastSibling();
                badge.preserveAspect = true;
            }
            for (var i = 0; i < mapMiners.Count; ++i)
            {
                var view = mapMiners[i];
                if (i >= row.Miners.Length) { SetVisible(view.Button, false); continue; }
                var m = row.Miners[i];
                var large = m.Kind == DepositMinerKind.Large;
                var oil = m.Kind == DepositMinerKind.Oil;
                var side = large ? 34f : oil ? 27f : 24f;
                var art = large ? 27f : oil ? 21f : 18f;
                var (px, py) = fit.Project(m.Local.x, m.Local.y);
                view.HitFilter.Center = new Vector2(px, py);
                Place((RectTransform)view.Button.transform, px - side / 2, py - side / 2, side, side);
                Place(view.Back.rectTransform, 0, 0, side, side);
                Place(view.Ring.rectTransform, 0, 0, side, side);
                Place(view.Icon.rectTransform, (side - art) / 2, (side - art) / 2, art, art);
                Style(view.Back, large && panelSprite != null ? panelSprite : dotSprite, large && panelSprite != null);
                Style(view.Ring, large && borderSprite != null ? borderSprite : badgeRingSprite, large && borderSprite != null);
                view.Ring.color = m.Built ? MapRangeGraphic.BuiltInk : MapRangeGraphic.PendingInk;
                view.Icon.sprite = LDB.items.Select(MapMinerProto(m.Kind))?.iconSprite;
                view.Icon.enabled = view.Icon.sprite != null;
                view.Icon.color = m.Built ? Color.white : PendingTint;
                SetVisible(view.Button, true);
                var kind = large ? L("大型采矿机", "Advanced Mining Machine") : oil ? L("原油萃取站", "Oil Extractor") : L("小型采矿机", "Mining Machine");
                var state = m.Built ? L("已建", "Built") : m.Funded ? L("待建（已供料）", "Pending (funded)") : L("待建（未供料）", "Pending (unfunded)");
                SetMapTip(view.Button, $"{kind} · {state}", L($"绑定 {m.BoundNodes} 个矿点 · {mineral} #{ordinal:D2}", $"{m.BoundNodes} bound node(s) · {mineral} #{ordinal:D2}"));
            }
        }

        private sealed class MapGridGraphic : MaskableGraphic
        {
            private DepositMapFit fit;
            internal void SetFit(DepositMapFit value) { fit = value; SetVerticesDirty(); }

            protected override void OnPopulateMesh(VertexHelper vh)
            {
                vh.Clear();
                var step = DepositMapLayout.NiceGridStep(fit.Scale) * fit.Scale;
                if (step <= 1f) return;
                var r = rectTransform.rect;
                var color = new Color32(132, 189, 209, 30);
                for (var x = Mathf.Repeat(fit.OriginX, step); x < r.width - 7; x += step)
                    if (x >= 7) Quad(vh, r.xMin + x - 0.5f, r.yMin + 7, r.xMin + x + 0.5f, r.yMax - 7, color);
                for (var y = Mathf.Repeat(fit.OriginY, step); y < r.height - 7; y += step)
                    if (y >= 7) Quad(vh, r.xMin + 7, r.yMax - y - 0.5f, r.xMax - 7, r.yMax - y + 0.5f, color);
            }

            private static void Quad(VertexHelper vh, float left, float bottom, float right, float top, Color32 color)
            {
                var i = vh.currentVertCount;
                var v = UIVertex.simpleVert;
                v.color = color;
                v.position = new Vector3(left, bottom); vh.AddVert(v);
                v.position = new Vector3(left, top); vh.AddVert(v);
                v.position = new Vector3(right, top); vh.AddVert(v);
                v.position = new Vector3(right, bottom); vh.AddVert(v);
                vh.AddTriangle(i, i + 1, i + 2);
                vh.AddTriangle(i, i + 2, i + 3);
            }
        }

        private UIButton MapHoverButton(RectTransform parent, string name, float size)
        {
            var button = BaseButton(parent, null, 0, 0, size, size, () => { }, pointerOnly: true);
            button.name = name;
            var image = button.GetComponent<Image>();
            image.color = Color.clear;
            image.raycastTarget = true;
            button.transitions = Array.Empty<UIButton.Transition>();
            button.highlighted = false;
            button.tips.corner = 3;
            button.tips.delay = 0.25f;
            button.tips.topLevel = true;
            return button;
        }

        private static void SetMapTip(UIButton button, string title, string body)
        {
            if (button.tips.tipTitle == title && button.tips.tipText == body) return;
            button.tips.tipTitle = title;
            button.tips.tipText = body;
            if (button.tipShowing) button.UpdateTip();
        }
    }
}
