using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AutoMiner.SelfTest
{
    public sealed partial class SelfTestPlugin
    {
        private bool depositProbeEnabled;
        private string probePreferencePath;
        private object probePreferencePanel, probePreferenceOriginal, foldSettings, foldSelection;
        private float foldScroll;
        private Vector2 foldTableTop;
        private Rect foldedSupplyRect, foldedCoverageRect;
        private enum RangeStage { Open, Create, Select, Capture, Cleanup }
        private RangeStage rangeStage;
        private RangeFixture rangeFixture;
        private object rangeWindow;
        private float rangeCaptureAt;

        private void PrepareDepositPreference()
        {
            // No preference writes or new range fixtures in a user's profile.
            depositProbeEnabled = IsIsolatedHotkeyRun();
            if (!depositProbeEnabled) return;
            var panel = LiveField(AutoMinerInstance(), "panel");
            if (LiveField(panel, "main") != null) throw new InvalidOperationException("unexpected main window before preference isolation");
            var path = Path.Combine(Dir, "deposit-detail-preference-" + System.Guid.NewGuid().ToString("N") + ".txt");
            if (File.Exists(path)) throw new IOException("preference fixture path already exists");
            var preference = ReadPreference(path);
            if ((bool)LiveProp(preference, "Expanded")) throw new InvalidOperationException("new private preference did not default to collapsed");
            probePreferenceOriginal = LiveField(panel, "detailPreference");
            SetLiveField(panel, "detailPreference", preference);
            probePreferencePanel = panel;
            probePreferencePath = path;
        }

        private static object ReadPreference(string path) => Activator.CreateInstance(
            ResolveType("AutoMiner.DepositDetailPreference"), LiveF, null, new object[] { path }, null);

        private bool PreferenceRecorded(bool expanded)
        {
            return File.Exists(probePreferencePath) &&
                File.ReadAllText(probePreferencePath).Trim() == (expanded ? "expanded" : "collapsed") &&
                (bool)LiveProp(ReadPreference(probePreferencePath), "Expanded") == expanded &&
                !Directory.EnumerateFiles(Dir, Path.GetFileName(probePreferencePath) + ".*.tmp").Any();
        }

        private void CleanupDepositProbe()
        {
            CleanupRangeFixture();
            if (probePreferencePath == null) return;
            try
            {
                SetLiveField(probePreferencePanel, "detailPreference", probePreferenceOriginal);
                if (File.Exists(probePreferencePath)) File.Delete(probePreferencePath);
                if (Directory.EnumerateFiles(Dir, Path.GetFileName(probePreferencePath) + ".*.tmp").Any())
                    throw new IOException("the private preference write left a temporary file");
            }
            catch (Exception error) { Record("live deposit preference cleanup", false, error.ToString()); }
            probePreferencePanel = probePreferenceOriginal = null;
            probePreferencePath = null;
        }

        private static IEnumerable<CodeInstruction> SampleDetailFocus(IEnumerable<CodeInstruction> instructions)
        {
            var getter = AccessTools.PropertyGetter(typeof(Application), nameof(Application.isFocused));
            var replacement = AccessTools.Method(typeof(SelfTestPlugin), nameof(ReplayFocus));
            var removed = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(getter))
                {
                    instruction.operand = replacement;
                    ++removed;
                }
                yield return instruction;
            }
            if (removed != 1) throw new InvalidOperationException($"detail Button listener focus calls: {removed}");
        }

        private static MethodInfo FindDetailFocusCallback(object window)
        {
            // Resolve the owned ResetClick listener by its unique compiler
            // closure signature. The transpiler separately verifies its call.
            var types = new[] { window.GetType() }.Concat(window.GetType().GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
            return types.SelectMany(t => t.GetMethods(LiveF | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Single(m => m.Name.StartsWith("<ResetClick>b__", StringComparison.Ordinal) &&
                    m.ReturnType == typeof(void) && m.GetParameters().Length == 0);
        }

        private bool ClickDepositDetail(object window, out string witness)
        {
            var control = (UIButton)LiveField(window, "detailToggle");
            var button = control?.button ?? throw new InvalidOperationException("missing native detail toggle Button");
            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)button.transform;
            var canvas = button.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var dat = new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center)),
                button = PointerEventData.InputButton.Left,
                clickCount = 1
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(dat, hits);
            if (hits.Count == 0) { witness = "no first hit"; return false; }
            var hit = hits[0];
            dat.pointerCurrentRaycast = dat.pointerPressRaycast = hit;
            var target = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit.gameObject);
            witness = $"first={hit.gameObject.name} target={target?.name ?? "none"} focus={Application.isFocused}";
            if (target != button.gameObject || !button.isActiveAndEnabled || !button.interactable || UIMessageBox.activeCount != 0) return false;

            // The isolated window is shown without taking desktop focus. Sample
            // focus in this one guard only; the actual click, cloned listener,
            // overlay gate, and toggle state transition all remain native.
            Harmony focusPatch = null;
            var priorSample = hotkeyFixture;
            try
            {
                if (!Application.isFocused)
                {
                    focusPatch = new Harmony(Guid + ".DepositDetailFocus");
                    focusPatch.Patch(FindDetailFocusCallback(window), transpiler: new HarmonyMethod(
                        AccessTools.Method(typeof(SelfTestPlugin), nameof(SampleDetailFocus))));
                    hotkeyFixture = true;
                }
                ExecuteEvents.Execute(target, dat, ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(target, dat, ExecuteEvents.pointerUpHandler);
                return ExecuteEvents.Execute(target, dat, ExecuteEvents.pointerClickHandler);
            }
            finally
            {
                hotkeyFixture = priorSample;
                focusPatch?.UnpatchSelf();
            }
        }

        private static Rect RectIn(RectTransform child, RectTransform space)
        {
            var corners = new Vector3[4];
            child.GetWorldCorners(corners);
            var lo = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var hi = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var corner in corners)
            {
                Vector2 point = space.InverseTransformPoint(corner);
                lo = Vector2.Min(lo, point);
                hi = Vector2.Max(hi, point);
            }
            return Rect.MinMaxRect(lo.x, lo.y, hi.x, hi.y);
        }

        private static bool Fits(Rect outer, Rect inner, float tolerance = 1f) =>
            inner.xMin >= outer.xMin - tolerance && inner.yMin >= outer.yMin - tolerance &&
            inner.xMax <= outer.xMax + tolerance && inner.yMax <= outer.yMax + tolerance;
        private static bool Near(float a, float b) => Mathf.Abs(a - b) < 0.5f;
        private static RectTransform RootOf(object window) => (RectTransform)LiveField(window, "root");
        private static RectTransform MapOf(object window) => (RectTransform)LiveField(window, "depositMap");
        private static RectTransform ListOf(object window) => (RectTransform)LiveField(window, "depositSection");
        private static string Word(object window, string field) => ((Text)LiveField(window, field)).text;
        private static int Number(object row, string member) => Convert.ToInt32(LiveProp(row, member));
        private static int Bindings(object row, string field) => Convert.ToInt32(LiveField(row, field));
        private static bool IsWide(object window) => (bool)LiveProp(window, "Wide");
        private static bool UiShown(Component c) => c != null && c.gameObject.activeInHierarchy;

        private static bool MapClosed(object window)
        {
            var toggle = (UIButton)LiveField(window, "detailToggle");
            return UiShown(RootOf(window)) && !IsWide(window) && !UiShown(MapOf(window)) && UiShown(toggle) &&
                toggle.button != null && toggle.button.interactable && Word(window, "detailToggleCaption").Contains("展开") &&
                Near(RootOf(window).rect.width, 808) && Near(ListOf(window).rect.width, 760);
        }

        private void NextDetailStep(int step)
        {
            liveStep = step;
            liveFrames = 0;
        }

        private void ProbeDepositUiStep()
        {
            var section = ListOf(liveWindow);
            switch (liveStep)
            {
                case 200:
                    Record("live deposit default folded", MapClosed(liveWindow) && !File.Exists(probePreferencePath),
                        $"root={RootOf(liveWindow).rect.width:0.##} table={section.rect.width:0.##} wide={IsWide(liveWindow)} cached={File.Exists(probePreferencePath)}");
                    var initialToolbar = CaptureListToolbar(liveWindow);
                    foldedSupplyRect = initialToolbar.Supply;
                    foldedCoverageRect = initialToolbar.Coverage;
                    ScreenShot("live-deposit-map-folded.png");
                    NextDetailStep(201);
                    return;
                case 201:
                    Record("live deposit toggle raycast", ClickDepositDetail(liveWindow, out var ray), ray);
                    NextDetailStep(202);
                    return;
                case 202:
                    ProbeExpandedMap();
                    CheckListToolbar(liveWindow, "expanded", true);
                    ScreenShot("live-deposit-map.png");
                    NextDetailStep(203);
                    return;
                case 203:
                    var details = LiveEntries(liveList).Where(e => !(bool)LiveProp(e, "IsSummary")).Take(2).ToArray();
                    if (details.Length != 2) throw new InvalidOperationException("sandbox requires two initial deposits");
                    foldSelection = LiveField(details[1], "Row");
                    LiveCall(liveWindow, "SelectDeposit", foldSelection);
                    NextDetailStep(204);
                    return;
                case 204:
                    var entry = LiveEntries(liveList).First(e => !(bool)LiveProp(e, "IsSummary") && SameDeposit(LiveField(e, "Row"), foldSelection));
                    var ordinal = Bindings(entry, "Ordinal");
                    var title = Word(liveWindow, "mapTitle");
                    var edge = DepositEdgeShown(liveWindow, foldSelection);
                    var cover = Word(liveWindow, "mapStatBuilt");
                    Record("live deposit map selection", IsWide(liveWindow) && title.Contains($"#{ordinal:D2}") &&
                        cover == Number(foldSelection, "Covered").ToString() && edge,
                        $"title={title} expected=#{ordinal:D2} covered={cover} selectedEdge={edge}");
                    ScreenShot("live-deposit-map-selected.png");
                    NextDetailStep(205);
                    return;
                case 205:
                    // Make the scroll position nonzero, and keep a settings
                    // instance open to catch main/settings destruction on fold.
                    var scroll = (ScrollRect)LiveField(liveWindow, "depositScroll");
                    scroll.StopMovement();
                    scroll.verticalNormalizedPosition = 0.55f;
                    LiveCall(livePanel, "OpenSettings");
                    foldSettings = LiveField(livePanel, "settings");
                    NextDetailStep(206);
                    return;
                case 206:
                    // The settings window is independent and may overlap the
                    // toggle; put main in front without closing settings.
                    RootOf(liveWindow).SetAsLastSibling();
                    foldScroll = ((RectTransform)LiveField(liveWindow, "depositContent")).anchoredPosition.y;
                    var beforeFold = RectIn(section, (RectTransform)RootOf(liveWindow).parent);
                    foldTableTop = new Vector2(beforeFold.xMin, beforeFold.yMax);
                    var click = ClickDepositDetail(liveWindow, out var foldRay);
                    Record("live deposit fold raycast", click, foldRay);
                    NextDetailStep(207);
                    return;
                case 207:
                    var selection = SameDeposit(LiveCall(liveWindow, "SelectedRow"), foldSelection);
                    var same = ReferenceEquals(LiveField(livePanel, "main"), liveWindow) &&
                        ReferenceEquals(LiveField(liveWindow, "depositList"), liveList) &&
                        ReferenceEquals(foldSettings, LiveField(livePanel, "settings")) && UiShown(foldSettings as Component);
                    var at = ((RectTransform)LiveField(liveWindow, "depositContent")).anchoredPosition.y;
                    var afterFold = RectIn(section, (RectTransform)RootOf(liveWindow).parent);
                    var position = Vector2.Distance(foldTableTop, new Vector2(afterFold.xMin, afterFold.yMax)) < 1.5f;
                    var folded = MapClosed(liveWindow) && !RayOverMap(liveWindow) && PreferenceRecorded(false);
                    Record("live deposit fold", folded && same && selection && position && foldScroll > 0.5f && Near(foldScroll, at),
                        $"collapsed={folded} sameMainListSettings={same} selected={selection} scroll={foldScroll:0.#}->{at:0.#} leftTop={position}");
                    CheckListToolbar(liveWindow, "collapsed", false);
                    LiveCall(livePanel, "CloseSettings", "deposit probe done");
                    NextDetailStep(208);
                    return;
                case 208:
                    var clicked = ClickDepositDetail(liveWindow, out var reopenRay);
                    Record("live deposit unfold raycast", clicked, reopenRay);
                    NextDetailStep(209);
                    return;
                case 209:
                    var stillHasSelection = SameDeposit(LiveCall(liveWindow, "SelectedRow"), foldSelection);
                    var stillScrolled = Near(foldScroll, ((RectTransform)LiveField(liveWindow, "depositContent")).anchoredPosition.y);
                    var map = MapOf(liveWindow);
                    Record("live deposit reopen preference", IsWide(liveWindow) && UiShown(map) &&
                        ReferenceEquals(LiveField(livePanel, "main"), liveWindow) && stillScrolled && stillHasSelection && PreferenceRecorded(true),
                        $"expanded={IsWide(liveWindow)} selected={stillHasSelection} scroll={stillScrolled} file={PreferenceRecorded(true)}");
                    CheckListToolbar(liveWindow, "reopened", true);
                    LiveCall(livePanel, "ToggleOre", EVeinType.None);
                    NextDetailStep(210);
                    return;
                case 210:
                    var plotDetails = (RectTransform)LiveField(liveWindow, "mapDetailsRoot");
                    var empty = (Text)LiveField(liveWindow, "mapEmptyText");
                    Record("live deposit empty", UiShown(MapOf(liveWindow)) && !UiShown(plotDetails) && UiShown(empty) &&
                        empty.text.Length > 0 && !UiShown((RectTransform)LiveField(liveWindow, "mapNorthRoot")), $"placeholder={empty.text}");
                    ScreenShot("live-deposit-map-empty.png");
                    NextDetailStep(211);
                    return;
                case 211:
                    LiveCall(livePanel, "ToggleOre", EVeinType.None);
                    NextDetailStep(212);
                    return;
                case 212:
                    Record("live deposit empty restore", LiveCoverageMatches() && Word(liveWindow, "coverage") == liveCoverage &&
                        UiShown(MapOf(liveWindow)) && UiShown((RectTransform)LiveField(liveWindow, "mapDetailsRoot")),
                        $"entries={LiveEntries(liveList).Count} coverage={Word(liveWindow, "coverage")}");
                    NextDetailStep(1);
                    return;
            }
        }

        private static (Rect Supply, Rect Coverage) CaptureListToolbar(object window)
        {
            Canvas.ForceUpdateCanvases();
            var table = ListOf(window);
            var supply = (UIButton)LiveField(window, "autoSupplyButton");
            var coverage = (Text)LiveField(window, "coverage");
            return (RectIn((RectTransform)supply.transform, table), RectIn(coverage.rectTransform, table));
        }

        private void CheckListToolbar(object window, string state, bool expanded)
        {
            var toolbar = CaptureListToolbar(window);
            var table = ListOf(window);
            var supply = (UIButton)LiveField(window, "autoSupplyButton");
            var coverage = (Text)LiveField(window, "coverage");
            var grid = (UIButton)LiveField(window, "gridButton");
            var selection = (Text)LiveField(window, "selection");
            var gridRect = RectIn((RectTransform)grid.transform, table);
            var selectionRect = RectIn(selection.rectTransform, table);
            bool SameRect(Rect a, Rect b) => Near(a.xMin, b.xMin) && Near(a.yMin, b.yMin) &&
                Near(a.width, b.width) && Near(a.height, b.height);
            var stable = SameRect(toolbar.Supply, foldedSupplyRect) && SameRect(toolbar.Coverage, foldedCoverageRect);
            var map = MapOf(window);
            var inList = Near(toolbar.Supply.xMax + 2f, table.rect.xMax) && Near(toolbar.Coverage.xMax, table.rect.xMax) &&
                toolbar.Supply.xMin >= gridRect.xMax + 16f && toolbar.Coverage.xMin >= selectionRect.xMax + 9.5f;
            var outsideDetail = !expanded || (map != null && RectIn(map, table).xMin > toolbar.Coverage.xMax);
            var ray = ToolbarRayHits(supply);
            Record("live toolbar anchor " + state,
                IsWide(window) == expanded && stable && inList && outsideDetail && UiShown(supply) && UiShown(coverage) &&
                coverage.text.Length != 0 && coverage.alignment == TextAnchor.MiddleRight && !coverage.raycastTarget && ray,
                $"stable={stable} supplyRight={toolbar.Supply.xMax:F1} summaryRight={toolbar.Coverage.xMax:F1} listRight={table.rect.xMax:F1} ray={ray}");
        }

        private static bool ToolbarRayHits(UIButton supply)
        {
            var rect = (RectTransform)supply.transform;
            var canvas = rect.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var input = new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center))
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(input, hits);
            return hits.Count > 0 && (hits[0].gameObject.transform == rect || hits[0].gameObject.transform.IsChildOf(rect));
        }

        private static bool SameDeposit(object a, object b) => a != null && b != null &&
            (EVeinType)LiveProp(a, "Type") == (EVeinType)LiveProp(b, "Type") && Number(a, "Group") == Number(b, "Group");

        private static bool DepositEdgeShown(object window, object row)
        {
            foreach (var tile in (IList)LiveField(window, "depositTiles"))
            {
                if (!(bool)LiveField(tile, "Bound")) continue;
                var item = LiveField(tile, "Item");
                if (!(bool)LiveProp(item, "IsSummary") && SameDeposit(LiveField(item, "Row"), row))
                    return UiShown((RectTransform)LiveField(tile, "SelectedEdge"));
            }
            return false;
        }

        private static bool RayOverMap(object window)
        {
            var map = MapOf(window);
            if (map == null) return false;
            var rect = RootOf(window);
            var canvas = rect.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(camera, map.TransformPoint(map.rect.center))
            }, hits);
            return hits.Any(hit => hit.gameObject.transform == map || hit.gameObject.transform.IsChildOf(map));
        }

        private void ProbeExpandedMap()
        {
            var map = MapOf(liveWindow);
            var root = RootOf(liveWindow);
            var section = ListOf(liveWindow);
            var plot = (RectTransform)LiveField(liveWindow, "mapPlot");
            var points = (IList)LiveField(liveWindow, "mapPoints");
            var row = LiveCall(liveWindow, "SelectedRow");
            var statBuilt = Word(liveWindow, "mapStatBuilt");
            var statPending = Word(liveWindow, "mapStatPending");
            var statUncovered = Word(liveWindow, "mapStatUncovered");
            var title = Word(liveWindow, "mapTitle");
            var windowWide = IsWide(liveWindow);
            var expected = Mathf.Min(1570, ((RectTransform)root.parent).rect.width - 56);
            var tableHeight = section.rect.height;
            var total = Number(row, "Total");
            var enabled = points.Cast<object>().Where(p => UiShown((UIButton)LiveField(p, "Button"))).ToArray();
            var tip = enabled.Length > 0 && NativeTip((UIButton)LiveField(enabled[0], "Button"));
            var mapRect = RectIn(map, root);
            var tableRect = RectIn(section, root);
            var paneBottomGap = mapRect.yMin - root.rect.yMin;
            var ok = windowWide && expected >= 1246 && Near(root.rect.width, expected) && Near(section.rect.width, 760) &&
                Near(map.rect.width, expected - 826) && map.rect.width >= 420 && map.rect.height >= 416 &&
                Near(mapRect.yMax, tableRect.yMax) && Near(mapRect.xMin - tableRect.xMax, 18) && paneBottomGap >= 31 &&
                map.rect.height >= tableHeight + 49 && Fits(root.rect, mapRect) &&
                UiShown(map) && UiShown(plot) && Fits(map.rect, RectIn(plot, map)) &&
                enabled.Length == total && statBuilt == Number(row, "Covered").ToString() &&
                statPending == Number(row, "PendingCovered").ToString() && statUncovered == Number(row, "Uncovered").ToString() &&
                title.Contains("#") && tip && PreferenceRecorded(true);
            Record("live deposit map", ok,
                $"wide={windowWide} root={root.rect.width:0.##} table={section.rect.width:0.##} pane={map.rect.width:0.##}x{map.rect.height:0.##} plot={plot.rect.width:0.##} points={enabled.Length} states={statBuilt}/{statPending}/{statUncovered} title={title} tip={tip} paneBottom={paneBottomGap:0.#}");

            var name = (Text)LiveField(liveWindow, "mapTitle");
            var count = (Text)LiveField(liveWindow, "mapCount");
            var north = (RectTransform)LiveField(liveWindow, "mapNorthRoot");
            var titleRect = RectIn(name.rectTransform, map);
            var countRect = RectIn(count.rectTransform, map);
            var plotImage = plot.GetComponentsInChildren<Image>(true)
                .FirstOrDefault(i => UiShown(i) && i.sprite != null && i.sprite.name == "window-content-2" && i.type == Image.Type.Sliced);
            var headerGap = countRect.xMin - titleRect.xMax;
            var chromeOk = UiShown(name) && UiShown(count) && name.font != null && count.text == $"{total} 个矿点" &&
                headerGap >= 7.5f && UiShown(north) && Fits(plot.rect, RectIn(north, plot)) && plotImage != null;
            Record("live deposit map chrome", chromeOk,
                $"title={name.text} count={count.text} titleCountGap={headerGap:0.##} north={UiShown(north)} originalPlot={plotImage != null}");
            var rate = (Text)LiveField(liveWindow, "mapRate");
            var hint = (Text)LiveField(liveWindow, "mapHint");
            var note = (Text)LiveField(liveWindow, "mapNote");
            var validBounds = new[] { rate, hint, note }.All(t => UiShown(t) && Fits(map.rect, RectIn(t.rectTransform, map)));
            Record("live deposit map readout", validBounds && hint.text.Contains("范围") && hint.text.Contains("绑定") &&
                note.text.Contains("未覆盖") && note.text.Contains("待建") && note.text.Contains("无矿机"),
                $"rate={rate.text}; hint={hint.text}; note={note.text}; withinPane={validBounds}");
        }

        private void ProbeFooter(object window, UIButton stop, RectTransform bar)
        {
            var root = RootOf(window);
            var status = ((Text)LiveField(window, "status")).rectTransform;
            var s = RectIn(status, root);
            var b = RectIn(bar, root);
            var c = RectIn((RectTransform)stop.transform, root);
            var gap = b.yMin - root.rect.yMin;
            Record("live deposit compact footer", Fits(root.rect, s) && Fits(root.rect, b) && Fits(root.rect, c) &&
                !s.Overlaps(c) && !s.Overlaps(b) && !c.Overlaps(b) && gap >= 1 && gap < 18,
                $"root={root.rect.height:0.##} status={s} stop={c} progress={b} bottom={gap:0.##}");
        }

        private static bool NativeTip(UIButton btn) => btn.tips.corner == 3 &&
            !string.IsNullOrEmpty(btn.tips.tipTitle) && !string.IsNullOrEmpty(btn.tips.tipText);

        private static bool NearRgb(Color c, int r, int g, int b) =>
            Mathf.Abs(c.r * 255f - r) <= 10f && Mathf.Abs(c.g * 255f - g) <= 10f && Mathf.Abs(c.b * 255f - b) <= 10f;

        private void CaptureTriState()
        {
            switch (rangeStage)
            {
                case RangeStage.Open:
                    SetPanelRequest(false);
                    if (!(bool)LiveProp(LiveField(AutoMinerInstance(), "panel"), "IsOpen")) OpenPanelViaIntent();
                    rangeStage = RangeStage.Create;
                    captureFrames = 0;
                    return;
                case RangeStage.Create:
                    if (++captureFrames < 25) return;
                    rangeWindow = LiveField(LiveField(AutoMinerInstance(), "panel"), "main");
                    if (!UiShown(rangeWindow as Component) || !IsWide(rangeWindow))
                        throw new InvalidOperationException("reopening main did not restore the expanded detail preference");
                    rangeFixture = new RangeFixture(GameMain.mainPlayer.factory, GameMain.mainPlayer);
                    rangeFixture.Build();
                    SetLiveField(AutoMinerInstance(), "nextCensusFrame", 0);
                    captureFrames = 0;
                    rangeStage = RangeStage.Select;
                    return;
                case RangeStage.Select:
                    if (++captureFrames < 8) return;
                    var list = LiveField(rangeWindow, "depositList");
                    var entries = LiveEntries(list).Cast<object>().ToArray();
                    for (var i = 0; i < entries.Length; ++i)
                    {
                        var entry = entries[i];
                        if ((bool)LiveProp(entry, "IsSummary")) continue;
                        var row = LiveField(entry, "Row");
                        if ((EVeinType)LiveProp(row, "Type") != rangeFixture.Mineral || Number(row, "Group") != rangeFixture.Group) continue;
                        LiveCall(rangeWindow, "SelectDeposit", row);
                        var scroll = (ScrollRect)LiveField(rangeWindow, "depositScroll");
                        var available = Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height);
                        var offset = Mathf.Clamp(i * 24f - scroll.viewport.rect.height * 0.4f, 0f, available);
                        scroll.StopMovement();
                        scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x, offset);
                        rangeStage = RangeStage.Capture;
                        rangeCaptureAt = Time.realtimeSinceStartup + 4.5f; // Keep earlier task toasts out of this witness.
                        captureFrames = 0;
                        return;
                    }
                    throw new InvalidOperationException("the factory fixture deposit was not listed in the panel");
                case RangeStage.Capture:
                    if (++captureFrames < 20 || Time.realtimeSinceStartup < rangeCaptureAt) return;
                    CheckFactoryRange();
                    ScreenShot("live-deposit-map-tristate.png");
                    captureFrames = 0;
                    rangeStage = RangeStage.Cleanup;
                    return;
                case RangeStage.Cleanup:
                    if (++captureFrames < 20) return;
                    CleanupRangeFixture();
                    SetLiveField(AutoMinerInstance(), "nextCensusFrame", 0);
                    captureShot = false;
                    captureFrames = 0;
                    stage = Stage.CapturePanel;
                    return;
            }
        }

        private void CheckFactoryRange()
        {
            var row = LiveCall(rangeWindow, "SelectedRow");
            var total = Number(row, "Total");
            var covered = Number(row, "Covered");
            var pending = Number(row, "PendingCovered");
            var uncovered = Number(row, "Uncovered");
            var map = MapOf(rangeWindow);
            var nodes = (Array)LiveProp(row, "Nodes");
            var rowMiners = (Array)LiveProp(row, "Miners");
            var points = ((IList)LiveField(rangeWindow, "mapPoints")).Cast<object>()
                .Where(point => UiShown((UIButton)LiveField(point, "Button"))).ToArray();
            var miners = ((IList)LiveField(rangeWindow, "mapMiners")).Cast<object>()
                .Where(miner => UiShown((UIButton)LiveField(miner, "Button"))).ToArray();
            var actualColors = new int[3];
            var expectedPointSprites = new HashSet<Sprite>();
            var pointsMatch = points.Length == nodes.Length && total == nodes.Length;
            var circlesOk = true;
            var discsOk = true;
            var firstDot = 0f;
            var firstRim = 0f;
            var firstHit = 0f;
            for (var i = 0; i < points.Length; ++i)
            {
                var view = points[i];
                var image = (Image)LiveField(view, "Dot");
                var shadow = (Image)LiveField(view, "Shadow");
                var button = (UIButton)LiveField(view, "Button");
                var state = NearRgb(image.color, 140, 225, 150) ? 2 : NearRgb(image.color, 126, 196, 255) ? 1 :
                    NearRgb(image.color, 255, 177, 103) ? 0 : -1;
                if (state >= 0) actualColors[state]++;
                if (image.sprite != null) expectedPointSprites.Add(image.sprite);
                pointsMatch &= state >= 0 && image.sprite != null && NativeTip(button);
                circlesOk &= image.sprite != null && image.sprite.name == (state == 1 ? "AutoMinerMapRing" : "AutoMinerMapDot");
                discsOk &= Near(image.rectTransform.rect.width, 32f) &&
                    Near(shadow.rectTransform.rect.width, 36f) &&
                    Near(((RectTransform)button.transform).rect.width, 40f);
                if (i == 0)
                {
                    firstDot = image.rectTransform.rect.width;
                    firstRim = shadow.rectTransform.rect.width;
                    firstHit = ((RectTransform)button.transform).rect.width;
                }
            }
            var stateMarks = (Image[])LiveField(rangeWindow, "mapStateMarks");
            var legendShapes = new[] { "AutoMinerMapDot", "AutoMinerMapRing", "AutoMinerMapDot" };
            var legendColors = new[] { (140, 225, 150), (126, 196, 255), (255, 177, 103) };
            var legendOk = stateMarks != null && stateMarks.Length == 3;
            var legendWidth = 0f;
            for (var i = 0; legendOk && i < stateMarks.Length; ++i)
            {
                var mark = stateMarks[i];
                var (r, g, b) = legendColors[i];
                legendOk &= Near(mark.rectTransform.rect.width, 14f) && mark.sprite != null &&
                    mark.sprite.name == legendShapes[i] && NearRgb(mark.color, r, g, b);
                if (i == 0) legendWidth = mark.rectTransform.rect.width;
            }
            var expectedIcons = new Dictionary<Sprite, int>();
            foreach (var id in new[] { ItemProto.kVeinMinerId, ItemProto.kAdvancedVeinMinerId })
                expectedIcons.Add(LDB.items.Select(id).iconSprite, id);
            var builtSmall = 0;
            var pendingLarge = 0;
            var minerIconsOk = miners.Length == rowMiners.Length;
            foreach (var view in miners)
            {
                var ring = (Image)LiveField(view, "Ring");
                var icon = (Image)LiveField(view, "Icon");
                if (icon.sprite == null || !expectedIcons.TryGetValue(icon.sprite, out var id)) { minerIconsOk = false; continue; }
                if (id == ItemProto.kVeinMinerId && NearRgb(ring.color, 117, 223, 205) && Near(icon.rectTransform.rect.width, 18)) builtSmall++;
                if (id == ItemProto.kAdvancedVeinMinerId && NearRgb(ring.color, 128, 180, 249) && Near(icon.rectTransform.rect.width, 27)) pendingLarge++;
                minerIconsOk &= ring.sprite != null && NativeTip((UIButton)LiveField(view, "Button"));
            }
            var panel = UiShown(rangeWindow as Component) && UiShown(map) && IsWide(rangeWindow);
            var realBinding = rangeFixture.Matches(row, nodes) && covered == 1 && pending == 1 && uncovered == total - 2;
            var ok = panel && realBinding && pointsMatch && expectedPointSprites.Count == 2 && circlesOk && discsOk && legendOk &&
                actualColors[2] == covered && actualColors[1] == pending && actualColors[0] == uncovered &&
                minerIconsOk && builtSmall == 1 && pendingLarge == 1 &&
                Word(rangeWindow, "mapStatBuilt") == covered.ToString() && Word(rangeWindow, "mapStatPending") == pending.ToString() &&
                Word(rangeWindow, "mapStatUncovered") == uncovered.ToString();
            Record("live deposit map tri-state", ok,
                $"shown={panel} factoryBinding={realBinding} covered/pending/uncovered={covered}/{pending}/{uncovered} dotRGB={actualColors[2]}/{actualColors[1]}/{actualColors[0]} shapes={expectedPointSprites.Count} activePts={points.Length}/{total} miners={miners.Length}/{rowMiners.Length} small/large={builtSmall}/{pendingLarge}");
            Record("live deposit map node discs", panel && realBinding && circlesOk && discsOk && legendOk,
                $"circleStates={circlesOk} discs={discsOk} legend={legendOk} dot={firstDot:0} rim={firstRim:0} hit={firstHit:0} legendDot={legendWidth:0} shapes={expectedPointSprites.Count} legendShapes={string.Join("/", legendShapes)}");

            var range = (Graphic)LiveField(rangeWindow, "mapRangeGraphic");
            var bc = Bindings(range, "BuiltCount");
            var pc = Bindings(range, "PendingCount");
            Canvas.ForceUpdateCanvases();
            var drawn = range.canvasRenderer.GetMesh();
            var vertexCount = drawn?.vertexCount ?? 0;
            var solidInk = false;
            var dashedInk = false;
            if (drawn != null)
                foreach (Color32 c in drawn.colors32)
                {
                    solidInk |= c.r == 117 && c.g == 223 && c.b == 205 && c.a > 120;
                    dashedInk |= c.r == 128 && c.g == 180 && c.b == 249 && c.a > 120;
                }
            var nonInteractive = !range.raycastTarget;
            Record("live deposit range contours", panel && realBinding && bc == 1 && pc == 1 && vertexCount > 12 && solidInk && dashedInk && nonInteractive &&
                rangeFixture.GeometricUnbound > 0,
                $"native entity={rangeFixture.Entity} white prebuild={rangeFixture.Ghost} built/pending={bc}/{pc} mesh={vertexCount} solid/dashedInk={solidInk}/{dashedInk} noRay={nonInteractive} orangeInside={rangeFixture.GeometricUnbound}; explicit fixture params, not vanilla build placement validation");
        }

        private void CleanupRangeFixture()
        {
            if (rangeFixture == null) return;
            try { rangeFixture.Dispose(); }
            catch (Exception error) { Record("live deposit fixture cleanup", false, error.ToString()); }
            rangeFixture = null;
        }

        // Only used in the private, explicitly gated sandbox process. The
        // entity and ghost use vanilla creation and real ore-pool ids. Their
        // parameter arrays are intentionally controlled: one real ore inside
        // a contour is unbound. This proves presentation cannot silently use
        // geometry to replace the binding/production data.
        private sealed class RangeFixture : IDisposable
        {
            private readonly PlanetFactory factory;
            private readonly Player player;
            private readonly ConfigEntry<bool> autoSupply;
            private readonly ConfigFile config;
            private readonly bool priorSupply, priorSave;
            private readonly float priorBuildArea;
            private int builtVein, pendingVein;
            private Pose smallPose, largePose;
            internal EVeinType Mineral { get; private set; }
            internal int Group { get; private set; }
            internal int Entity { get; private set; }
            internal int Ghost { get; private set; }
            internal int GeometricUnbound { get; private set; }

            internal RangeFixture(PlanetFactory factory, Player player)
            {
                this.factory = factory;
                this.player = player;
                var plugin = (BepInEx.BaseUnityPlugin)AutoMinerInstance();
                config = plugin.Config;
                autoSupply = (ConfigEntry<bool>)LiveField(plugin, "autoSupply");
                priorSupply = autoSupply.Value;
                priorSave = config.SaveOnConfigSet;
                priorBuildArea = player.mecha.buildArea;
            }

            private static Pose Site(VeinData vein, float yaw, float setback)
            {
                var rot = Maths.SphericalRotation(vein.pos, yaw);
                var direction = (vein.pos.normalized * 200f + (rot * Vector3.forward) * setback).normalized;
                var pos = direction * Mathf.Max(vein.pos.magnitude + 0.2f, 200.2f);
                return new Pose(pos, Maths.SphericalRotation(pos, yaw));
            }

            internal void Build()
            {
                config.SaveOnConfigSet = false;
                autoSupply.Value = false;
                // Even a close private fixture cannot be supplied by drones.
                player.mecha.buildArea = 0;
                var busyGroups = new HashSet<(EVeinType, int)>();
                var veins = factory.veinPool;
                var veinEnd = Math.Min(factory.veinCursor, veins.Length);
                var system = factory.factorySystem;
                for (var i = 1; i < Math.Min(system.minerCursor, system.minerPool.Length); ++i)
                {
                    ref var m = ref system.minerPool[i];
                    if (m.id == i) Mark(m.veins, 0, m.veinCount);
                }
                for (var i = 1; i < Math.Min(factory.prebuildCursor, factory.prebuildPool.Length); ++i)
                {
                    ref var p = ref factory.prebuildPool[i];
                    if (p.id != i || p.isDestroyed) continue;
                    var d = LDB.items.Select(p.protoId)?.prefabDesc;
                    if (d != null && (d.veinMiner || d.oilMiner))
                        Mark(p.parameters, d.isVeinCollector ? 2048 : 0, p.paramCount);
                }
                foreach (var group in Enumerable.Range(1, veinEnd - 1).Select(i => veins[i])
                    .Where(v => v.id > 0 && v.amount > 0 && v.groupIndex > 0 && v.type != EVeinType.None && v.type != EVeinType.Oil)
                    .GroupBy(v => (v.type, (int)v.groupIndex)).Where(g => g.Count() >= 5 && !busyGroups.Contains(g.Key))
                    .OrderBy(g => g.Min(v => (v.pos - player.position).sqrMagnitude)))
                {
                    if (!ChooseSites(group.ToArray())) continue;
                    Mineral = group.Key.Item1;
                    Group = group.Key.Item2;
                    break;
                }
                if (builtVein == 0 || pendingVein == 0)
                    throw new InvalidOperationException("no unused surface cluster with disjoint native small/large sites and an unbound in-range ore");

                var small = LDB.items.Select(ItemProto.kVeinMinerId);
                var queued = Prebuild(small, smallPose, builtVein, false);
                if (queued <= 0) throw new InvalidOperationException("could not add the native small miner prebuild");
                void OnBuilt(PlanetFactory owner, int entity, int prebuild)
                {
                    if (ReferenceEquals(owner, factory) && queued == prebuild) Entity = entity;
                }
                PlanetFactory.onFactoryBuildEntity += OnBuilt;
                try { factory.BuildFinally(player, queued, true, false); }
                finally
                {
                    PlanetFactory.onFactoryBuildEntity -= OnBuilt;
                    if (queued < factory.prebuildCursor && factory.prebuildPool[queued].id == queued)
                        factory.RemovePrebuildWithComponents(queued);
                }
                if (Entity <= 0 || factory.entityPool[Entity].minerId <= 0)
                    throw new InvalidOperationException("native finished small miner has no component");
                Ghost = Prebuild(LDB.items.Select(ItemProto.kAdvancedVeinMinerId), largePose, pendingVein, true);
                if (Ghost <= 0) throw new InvalidOperationException("could not enqueue native advanced miner prebuild");

                void Mark(int[] references, int start, int count)
                {
                    if (references == null) return;
                    for (var i = start; i < Math.Min(count, references.Length); ++i)
                    {
                        var id = references[i];
                        if (id > 0 && id < veinEnd && veins[id].id == id)
                            busyGroups.Add((veins[id].type, (int)veins[id].groupIndex));
                    }
                }
            }

            private bool ChooseSites(VeinData[] group)
            {
                var sd = LDB.items.Select(ItemProto.kVeinMinerId).prefabDesc;
                var ld = LDB.items.Select(ItemProto.kAdvancedVeinMinerId).prefabDesc;
                foreach (var small in group)
                foreach (var large in group)
                {
                    if (small.id == large.id) continue;
                    for (var yaw = 0; yaw < 360; yaw += 45)
                    {
                        var ps = Site(small, yaw, 5.4f);
                        var pl = Site(large, yaw + 180, 10f);
                        if ((ps.position - pl.position).sqrMagnitude < 15f * 15f || !ClearSite(ps.position) || !ClearSite(pl.position) ||
                            !MinerComponent.IsTargetVeinInRange(small.pos, ps, sd) || !MinerComponent.IsTargetVeinInRange(large.pos, pl, ld)) continue;
                        var orange = 0;
                        foreach (var v in group)
                            if (v.id != small.id && v.id != large.id &&
                                (MinerComponent.IsTargetVeinInRange(v.pos, ps, sd) || MinerComponent.IsTargetVeinInRange(v.pos, pl, ld))) orange++;
                        if (orange == 0) continue;
                        smallPose = ps;
                        largePose = pl;
                        builtVein = small.id;
                        pendingVein = large.id;
                        GeometricUnbound = orange;
                        return true;
                    }
                }
                return false;
            }

            private bool ClearSite(Vector3 at)
            {
                var es = factory.entityPool;
                for (var i = 1; i < Math.Min(factory.entityCursor, es.Length); ++i)
                    if (es[i].id == i && (es[i].pos - at).sqrMagnitude < 16 * 16) return false;
                var ps = factory.prebuildPool;
                for (var i = 1; i < Math.Min(factory.prebuildCursor, ps.Length); ++i)
                    if (ps[i].id == i && !ps[i].isDestroyed && (ps[i].pos - at).sqrMagnitude < 16 * 16) return false;
                return true;
            }

            private int Prebuild(ItemProto item, Pose pose, int vein, bool white)
            {
                var offset = item.prefabDesc.isVeinCollector ? 2048 : 0;
                var values = new int[offset + 1];
                values[offset] = vein;
                return factory.AddPrebuildDataWithComponents(new PrebuildData
                {
                    protoId = (short)item.ID, modelIndex = (short)item.ModelIndex,
                    pos = pose.position, pos2 = pose.position, rot = pose.rotation, rot2 = pose.rotation,
                    itemRequired = white ? (short)1 : (short)0,
                    parameters = values, paramCount = values.Length,
                });
            }

            internal bool Matches(object row, Array nodes)
            {
                if ((EVeinType)LiveProp(row, "Type") != Mineral || Number(row, "Group") != Group ||
                    Ghost <= 0 || factory.prebuildPool[Ghost].id != Ghost || Entity <= 0 || factory.entityPool[Entity].id != Entity)
                    return false;
                ref var ghost = ref factory.prebuildPool[Ghost];
                ref var ent = ref factory.entityPool[Entity];
                var miner = factory.factorySystem.minerPool[ent.minerId];
                if (ent.protoId != ItemProto.kVeinMinerId || ghost.protoId != ItemProto.kAdvancedVeinMinerId || ghost.isDestroyed ||
                    ghost.itemRequired != 1 || ghost.paramCount != 2049 || ghost.parameters[2048] != pendingVein ||
                    miner.veinCount != 1 || miner.veins[0] != builtVein) return false;
                var states = nodes.Cast<object>().ToDictionary(n => Bindings(n, "VeinId"), n => Bindings(n, "State"));
                return states.TryGetValue(builtVein, out var built) && built == 2 &&
                    states.TryGetValue(pendingVein, out var queued) && queued == 1 &&
                    states.Count(kv => kv.Value == 2) == 1 && states.Count(kv => kv.Value == 1) == 1;
            }

            public void Dispose()
            {
                try
                {
                    if (Ghost > 0 && Ghost < factory.prebuildCursor && factory.prebuildPool[Ghost].id == Ghost &&
                        factory.prebuildPool[Ghost].protoId == ItemProto.kAdvancedVeinMinerId) factory.RemovePrebuildWithComponents(Ghost);
                    if (Entity > 0 && Entity < factory.entityCursor && factory.entityPool[Entity].id == Entity &&
                        factory.entityPool[Entity].protoId == ItemProto.kVeinMinerId) factory.RemoveEntityWithComponents(Entity, true);
                }
                finally
                {
                    player.mecha.buildArea = priorBuildArea;
                    try { autoSupply.Value = priorSupply; }
                    finally { config.SaveOnConfigSet = priorSave; }
                }
            }
        }
    }
}
