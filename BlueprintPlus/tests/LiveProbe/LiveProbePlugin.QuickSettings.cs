using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BlueprintPlus.LiveProbe
{
    public sealed partial class LiveProbePlugin
    {
        private const string QuickGear = "QuickSettingsGear", QuickRows = "QuickRowsSlider",
            QuickColumns = "QuickColumnsSlider", QuickDisplayRows = "QuickDisplayRowsSlider";
        private const string QuickSettingsWindow = "BlueprintPlus.QuickBlueprintSettingsWindow";
        private const string QuickSettingsShot = "quick-blueprint-settings-1200.png";
        private const uint QuickV3Magic = 0x33534251u;

        private static bool QuickSettingsVisible() => GameObject.Find(QuickSettingsWindow) != null;
        private static RectTransform QuickSettingsRoot() => (RectTransform)(GameObject.Find(QuickSettingsWindow)
            ?? throw new InvalidOperationException("No active quick blueprint settings window")).transform;
        private static RectTransform QuickCloseButton(RectTransform root) => (RectTransform)(root.Find("panel-bg/btn-box/close-wnd-btn")
            ?? throw new InvalidOperationException("No native close button: " + root.name));
        private static Slider QuickSlider(string name) => BatchControl<Slider>(QuickSettingsRoot(), name);
        private static void CloseQuickSettings() => QuickClick(QuickCloseButton(QuickSettingsRoot()));
        private static (int rows, int columns, int displayRows) QuickSettingsValues() =>
            ((int)QuickSlider(QuickRows).value, (int)QuickSlider(QuickColumns).value, (int)QuickSlider(QuickDisplayRows).value);

        private static bool QuickGearLayout(RectTransform root, out string detail)
        {
            var pin = LocalQuickBounds(QuickNode("QuickPin"), root);
            var gear = QuickNode(QuickGear);
            var area = LocalQuickBounds(gear, root);
            var close = LocalQuickBounds(QuickCloseButton(root), root);
            var card = LocalQuickBounds(QuickSlot(0), root);
            var first = QuickRay(ScreenBounds(gear).center);
            detail = $"pin={pin} gear={area} close={close} cardTop={card.yMax:F1} first={first.pointerEnter?.name}";
            bool removed = !root.GetComponentsInChildren<RectTransform>(true)
                .Any(t => t.name == "QuickMinus" || t.name == "QuickPlus" || t.name == "QuickCapacity");
            return removed && gear.rect.size == new Vector2(32, 32) && Within(area, root.rect) &&
                area.xMin >= pin.xMax && Close(area.center.y, pin.center.y, .1f) &&
                area.xMax <= close.xMin + .1f && area.yMin > card.yMax && CanClick(gear, first);
        }

        private static bool SliderRay(Slider slider, PointerEventData pointer) => pointer.pointerEnter &&
            ExecuteEvents.GetEventHandler<IPointerDownHandler>(pointer.pointerEnter) == slider.gameObject &&
            ExecuteEvents.GetEventHandler<IDragHandler>(pointer.pointerEnter) == slider.gameObject;

        // Use the real EventSystem raycaster and native Slider pointer handlers. No value assignment,
        // private listener invocation or desktop input. Endpoints are deliberately pulled past the rail.
        private static void DragQuickSlider(string name, float value)
        {
            var slider = QuickSlider(name);
            var ptr = QuickRay(ScreenBounds(slider.handleRect).center);
            if (!slider.IsInteractable() || !SliderRay(slider, ptr) || slider.direction != Slider.Direction.LeftToRight)
                throw new InvalidOperationException($"Blocked slider {name}: first hit={ptr.pointerEnter?.name} at {ptr.position}");
            var target = slider.gameObject;
            var track = ScreenBounds((RectTransform)slider.handleRect.parent);
            float t = (value - slider.minValue) / (slider.maxValue - slider.minValue);
            var end = QuickRay(new Vector2(Mathf.LerpUnclamped(track.xMin, track.xMax, t), track.center.y));
            ptr.button = PointerEventData.InputButton.Left;
            ptr.pointerId = -1;
            ptr.rawPointerPress = ptr.pointerEnter;
            ptr.pointerPress = ptr.pointerDrag = target;
            if (!ExecuteEvents.Execute(target, ptr, ExecuteEvents.pointerDownHandler))
                throw new InvalidOperationException("No native slider pointer-down: " + name);
            try
            {
                ExecuteEvents.Execute(target, ptr, ExecuteEvents.initializePotentialDrag);
                ptr.dragging = true;
                ptr.delta = end.position - ptr.position;
                ptr.position = end.position;
                ptr.pointerCurrentRaycast = end.pointerCurrentRaycast;
                ptr.pointerEnter = end.pointerEnter;
                if (!ExecuteEvents.Execute(target, ptr, ExecuteEvents.dragHandler))
                    throw new InvalidOperationException("No native slider drag: " + name);
            }
            finally { ExecuteEvents.Execute(target, ptr, ExecuteEvents.pointerUpHandler); }
            if (slider.value != Mathf.Clamp(Mathf.Round(value), 1f, 10f))
                throw new InvalidOperationException($"Native slider {name} reached {slider.value} instead of {value}");
        }

        private static string QuickSliderNumber(Slider slider) => slider.handleRect.Find("Text")?.GetComponent<Text>()?.text;

        private static object QuickRegisteredSaveHandler()
        {
            var plugins = BepInEx.Bootstrap.Chainloader.PluginInfos;
            var core = plugins["org.dspmodding.dspcore"].Instance.GetType().Assembly;
            string guid = plugins.Values.Single(p => p.Instance?.GetType().Assembly == ModAssembly()).Metadata.GUID;
            var registry = GetStatic<object>(ModType(core, "DSPCore.DspCore"), "Saves");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var registered = (IEnumerable)registry.GetType().GetMethod("GetAll", flags).Invoke(registry, null);
            var entry = registered.Cast<object>().Single(x => (string)x.GetType().GetProperty("ModGuid", flags).GetValue(x) == guid);
            return entry.GetType().GetProperty("Handler", flags).GetValue(entry);
        }

        private static void QuickSaveCall(object handler, string method, params object[] args) =>
            AccessTools.Method(handler.GetType(), method).Invoke(handler, args);

        private static byte[] ExportRegisteredQuick(object handler)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            QuickSaveCall(handler, "Export", writer);
            writer.Flush();
            return stream.ToArray();
        }

        private static void ImportRegisteredQuick(object handler, byte[] bytes)
        {
            using var reader = new BinaryReader(new MemoryStream(bytes, false));
            QuickSaveCall(handler, "Import", reader);
        }

        private static byte[] QuickV3(int r, int c, int display, string[] paths) =>
            QuickBlock(QuickV3Magic, new[] { (byte)r, (byte)c, (byte)display }, paths);

        private void QuickSettingsSnapshots(Type shelf, string a, string b)
        {
            var handler = QuickRegisteredSaveHandler(); // Narrow: only BlueprintPlus's registered callbacks, no file writes or world loading.
            byte[] saved = ExportRegisteredQuick(handler);
            int Capacity() => GetStatic<int>(shelf, "Capacity");
            int Revision() => GetStatic<int>(shelf, "Revision");
            string Slot(int i) => (string)StaticCall(shelf, "Get", i);
            bool Set(int i, string path) => (bool)StaticCall(shelf, "Set", i, path);
            bool Resize(int count) => (bool)StaticCall(shelf, "Resize", count);
            bool Configure(int r, int c, int d) => ConfigureQuick(shelf, r, c, d);
            try
            {
                QuickSaveCall(handler, "IntoOtherSave");
                Configure(3, 7, 4);
                int revision = Revision();
                var invalid = new[] { (0, 7, 4), (11, 7, 4), (3, 0, 4), (3, 11, 4), (3, 7, 0), (3, 7, 11) };
                bool unchanged = invalid.All(v => !Configure(v.Item1, v.Item2, v.Item3)) && !Configure(3, 7, 4) &&
                    !Resize(15) && !Resize(77) && Revision() == revision && QuickState(shelf) == (3, 7, 4) && Capacity() == 21;
                Check("quick grid rejects invalid dimensions and old resize follows the current column count",
                    unchanged && Resize(14) && QuickState(shelf) == (2, 7, 4) && Capacity() == 14);

                QuickSaveCall(handler, "IntoOtherSave");
                var bindings = new string[100];
                bindings[0] = a;
                bindings[13] = "工厂/" + b;
                bindings[59] = b;
                bindings[99] = "星球/" + a;
                bool planted = Configure(10, 10, 4) && bindings.Select((path, i) => path == null || Set(i, path)).All(ok => ok);
                Check("quick QBS3 export matches the independent 100-slot UTF-8 and CRC wire block",
                    planted && Capacity() == 100 && Slot(99) == bindings[99] && Slot(100) == null && !Set(100, a) &&
                    ExportRegisteredQuick(handler).SequenceEqual(QuickV3(10, 10, 4, bindings)));

                bool compacted = Configure(3, 7, 4) && Slot(99) == null && !Set(99, b);
                StaticCall(shelf, "BeforeSave");
                bool edited = Configure(1, 3, 2) && Set(0, b);
                byte[] snapshotA = ExportRegisteredQuick(handler);
                QuickSaveCall(handler, "IntoOtherSave");
                bool defaults = QuickState(shelf) == (2, 5, 2) && Capacity() == 10 &&
                    Configure(10, 10, 2) && Enumerable.Range(0, 100).All(i => Slot(i) == null);
                Check("quick registered missing-block callback restores all three defaults without leaking hidden bindings", defaults);

                Configure(2, 3, 1);
                var bindingsB = new string[100];
                bindingsB[5] = b;
                bool seededB = Set(5, b);
                byte[] snapshotB = ExportRegisteredQuick(handler);
                ImportRegisteredQuick(handler, snapshotA);
                Check("quick registered QBS3 readback restores A layout, ordered hidden paths and its pre-save edits snapshot",
                    compacted && edited && snapshotA.SequenceEqual(QuickV3(3, 7, 4, bindings)) && QuickState(shelf) == (3, 7, 4) &&
                    Capacity() == 21 && Slot(0) == a && Slot(13) == bindings[13] && Slot(99) == null &&
                    Configure(10, 10, 10) && Enumerable.Range(0, 100).All(i => Slot(i) == bindings[i]));
                ImportRegisteredQuick(handler, snapshotB);
                Check("quick registered QBS3 readback isolates B layout and binding from A",
                    seededB && snapshotB.SequenceEqual(QuickV3(2, 3, 1, bindingsB)) && QuickState(shelf) == (2, 3, 1) &&
                    Capacity() == 6 && Configure(10, 10, 1) && Enumerable.Range(0, 100).All(i => Slot(i) == bindingsB[i]));
                ImportRegisteredQuick(handler, snapshotA);
                bool legacyDims = Configure(2, 5, 2);
                Check("quick a hidden binding past 50 forces QBS3 even with otherwise legacy-compatible dimensions",
                    legacyDims && Slot(99) == null && ExportRegisteredQuick(handler).SequenceEqual(QuickV3(2, 5, 2, bindings)));

                var corrupt = (byte[])snapshotA.Clone();
                corrupt[corrupt.Length - 1] ^= 1;
                var unsafePaths = (string[])bindings.Clone();
                unsafePaths[99] = "../outside.txt";
                var bad = new[] { corrupt, snapshotA.Take(snapshotA.Length - 1).ToArray(), snapshotA.Append((byte)0).ToArray(),
                    QuickV3(0, 7, 4, bindings), QuickV3(3, 11, 4, bindings), QuickV3(3, 7, 11, bindings), QuickV3(3, 7, 4, unsafePaths) };
                bool rejected = true;
                foreach (byte[] bytes in bad)
                {
                    ImportRegisteredQuick(handler, snapshotA);
                    ImportRegisteredQuick(handler, bytes);
                    rejected &= QuickState(shelf) == (2, 5, 2) && Capacity() == 10 && Configure(10, 10, 2) &&
                        Enumerable.Range(0, 100).All(i => Slot(i) == null);
                }
                Check("quick corrupt or invalid QBS3 resets every dimension and slot without a partial import", rejected, $"invalid blocks={bad.Length}");
            }
            finally { ImportRegisteredQuick(handler, saved); }
        }

        private int ActiveQuickCards() => QuickRoot().GetComponentsInChildren<RectTransform>()
            .Count(t => t.name.StartsWith("QuickSlot-", StringComparison.Ordinal));

        private IEnumerable<int> QuickSettingsChecks(Type feature, Type shelf, string a, string b)
        {
            var originalPosition = GetStatic<Vector2>(feature, "Position");
            var saved = ExportQuick(shelf);
            var options = UIRoot.instance.optionWindow;
            float nativeVolume = options.audioVolumeComp.value;
            bool Active() => GetStatic<bool>(feature, "Active");
            bool Pinned() => GetStatic<bool>(feature, "Pinned");
            int Revision() => GetStatic<int>(shelf, "Revision");
            string Slot(int i) => (string)StaticCall(shelf, "Get", i);
            void Move(float x, float y) => StaticCall(feature, "MoveTo", x, y);
            void OpenSettings() => QuickClick(QuickNode(QuickGear));
            var screen = new Rect(0, 0, Screen.width, Screen.height);
            try
            {
                Move(0, .9f);
                yield return 4;
                var root = QuickRoot();
                var gear = QuickNode(QuickGear);
                var art = gear.Find("gear")?.GetComponent<Image>();
                var source = options.buildingWarnButtons[3].transform.Find("image").GetComponent<Image>();
                int revision = Revision();
                OpenSettings();
                yield return 5;
                var settings = QuickSettingsRoot();
                var pane = ScreenBounds(settings);
                var shelfArea = ScreenBounds(root);
                Check("quick PF gear opens a distinct native settings window beside the unchanged shelf",
                    Active() && QuickGearLayout(root, out _) && art && source.sprite && art.sprite == source.sprite && !art.raycastTarget &&
                    gear.GetComponent<UIButton>().highlighted && settings.parent == root.parent && settings != root &&
                    Within(pane, screen) && pane.xMin > shelfArea.xMax && Revision() == revision && ExportQuick(shelf).SequenceEqual(saved),
                    $"gear={art?.sprite?.name} shelf={shelfArea} settings={pane}");

                var template = options.audioVolumeComp;
                var sliders = settings.GetComponentsInChildren<Slider>();
                var visibleTexts = settings.GetComponentsInChildren<Text>().Select(t => t.text).ToArray();
                bool native = sliders.Length == 3 && sliders.All(slider => slider != template && slider.IsInteractable() && slider.wholeNumbers &&
                    slider.minValue == 1 && slider.maxValue == 10 && slider.direction == Slider.Direction.LeftToRight &&
                    slider.fillRect.GetComponent<Image>().sprite == template.fillRect.GetComponent<Image>().sprite &&
                    slider.handleRect.GetComponent<Image>().sprite == template.handleRect.GetComponent<Image>().sprite &&
                    SliderRay(slider, QuickRay(ScreenBounds(slider.handleRect).center)) && slider.onValueChanged.GetPersistentEventCount() == 0);
                var controls = settings.GetComponentsInChildren<Button>().Where(x => x.isActiveAndEnabled && x.IsInteractable()).ToArray();
                bool onlyClose = controls.Length == 1 && controls[0].transform == QuickCloseButton(settings);
                Check("quick settings show three reachable original integer sliders with the defaults and no apply button",
                    native && onlyClose && QuickState(shelf) == (2, 5, 2) && QuickSettingsValues() == (2, 5, 2) &&
                    new[] { QuickRows, QuickColumns, QuickDisplayRows }.Select(n => QuickSliderNumber(QuickSlider(n))).SequenceEqual(new[] { "2", "5", "2" }) &&
                    new[] { "快速蓝图库设置", "行数", "列数", "窗口显示行数" }.All(visibleTexts.Contains),
                    $"values={QuickSettingsValues()} native={native} buttons={string.Join(",", controls.Select(x => x.name))}");
                var scrollHint = settings.Find("QuickSettingsScrollHint")?.GetComponent<Text>();
                var saveHint = settings.Find("QuickSettingsSaveHint")?.GetComponent<Text>();
                var rowLabel = settings.Find("QuickRowsLabel")?.GetComponent<Text>();
                Check("quick settings hint text is white like the row labels without changing copy or geometry",
                    scrollHint && saveHint && rowLabel && scrollHint.color == rowLabel.color && saveHint.color == rowLabel.color &&
                    ColorUtility.ToHtmlStringRGBA(rowLabel.color) == "E6EDF3FF" &&
                    scrollHint.text == "行数超出窗口显示行数时，滚动查看其余卡片。" &&
                    saveHint.text == "三个滑块均为 1～10，调整即时生效，随存档保存。" &&
                    scrollHint.fontSize == 13 && saveHint.fontSize == 13 &&
                    Close(scrollHint.rectTransform.anchoredPosition.y, -193, .1f) &&
                    Close(saveHint.rectTransform.anchoredPosition.y, -216, .1f),
                    $"row={ColorUtility.ToHtmlStringRGBA(rowLabel ? rowLabel.color : Color.clear)} " +
                    $"scroll={ColorUtility.ToHtmlStringRGBA(scrollHint ? scrollHint.color : Color.clear)} " +
                    $"save={ColorUtility.ToHtmlStringRGBA(saveHint ? saveHint.color : Color.clear)}");
                foreach (int frames in QuickScreenshot(QuickSettingsShot)) yield return frames;

                CloseQuickSettings();
                yield return 3;
                bool closed = Active() && !QuickSettingsVisible() && !gear.GetComponent<UIButton>().highlighted;
                Move(1, 0);
                yield return 3;
                OpenSettings();
                yield return 4;
                settings = QuickSettingsRoot();
                pane = ScreenBounds(settings);
                shelfArea = ScreenBounds(root);
                Check("quick native settings close preserves the shelf, and reopening at the right bottom edge flips the pane into reach",
                    closed && Within(pane, screen) && pane.xMax < shelfArea.xMin &&
                    CanClick(QuickCloseButton(settings), QuickRay(ScreenBounds(QuickCloseButton(settings)).center)) &&
                    SliderRay(QuickSlider(QuickDisplayRows), QuickRay(ScreenBounds(QuickSlider(QuickDisplayRows).handleRect).center)) &&
                    Revision() == revision && QuickSettingsValues() == (2, 5, 2), $"shelf={shelfArea} settings={pane}");
                CloseQuickSettings();

                Move(0, .9f);
                StaticCall(shelf, "Set", 4, a);
                StaticCall(shelf, "Set", 6, b);
                StaticCall(shelf, "Set", 9, a);
                StaticCall(feature, "Refresh");
                yield return 3;
                var sample = Enumerable.Range(0, 10).Select(Slot).ToArray();
                var initial = CaptureQuickHeader();
                OpenSettings();
                yield return 3;
                DragQuickSlider(QuickColumns, 0);
                bool immediateNarrow = QuickState(shelf) == (2, 1, 2) && root.rect.size == new Vector2(304, 316);
                yield return 4;
                var narrow = ScreenBounds(root);
                var one = QuickSlot(0);
                var two = QuickSlot(1);
                var first = LocalQuickBounds(one, root);
                var second = LocalQuickBounds(two, root);
                Check("quick one-column slider bound reflows from the first index and hides rather than deleting the tail",
                    immediateNarrow && QuickSettingsValues() == (2, 1, 2) && QuickSliderNumber(QuickSlider(QuickColumns)) == "1" &&
                    Within(narrow, screen) && ActiveQuickCards() == 2 && Slot(0) == a && Slot(1) == b && Slot(2) == null && Slot(9) == null &&
                    Close(first.center.x, root.rect.center.x, .1f) && Close(first.yMin - second.yMin, 120, .1f) &&
                    QuickGearLayout(root, out _) && QuickHit(feature, ScreenBounds(two).center, 1), $"one={first} two={second}");

                DragQuickSlider(QuickColumns, 11);
                bool immediateWide = QuickState(shelf) == (2, 10, 2) && root.rect.size == new Vector2(1146, 316) &&
                    QuickSliderNumber(QuickSlider(QuickColumns)) == "10" && QuickSettingsValues() == (2, 10, 2);
                CloseQuickSettings(); // The independent pane may overlap the wider shelf until it is closed/reopened.
                yield return 4;
                Rect RowCell(int index) => LocalQuickBounds(QuickSlot(index), root);
                Check("quick ten-column slider bound restores the tail in order with native card pitch and no inaccessible column",
                    immediateWide && ActiveQuickCards() == 20 && Enumerable.Range(0, 10).Select(Slot).SequenceEqual(sample) &&
                    Close(RowCell(9).xMin - RowCell(0).xMin, 9 * 110, .1f) && Close(RowCell(10).xMin, RowCell(0).xMin, .1f) &&
                    Close(RowCell(0).yMin - RowCell(10).yMin, 120, .1f) && Close(ScreenBounds(root).yMax, initial.frame.yMax, .5f) &&
                    Enumerable.Range(0, 20).All(i => Within(ScreenBounds(QuickSlot(i)), screen) && QuickHit(feature, ScreenBounds(QuickSlot(i)).center, i)),
                    $"frame={ScreenBounds(root)} lastColumn={RowCell(9)} nextRow={RowCell(10)}");

                OpenSettings();
                yield return 4;
                DragQuickSlider(QuickColumns, 5);
                yield return 3;
                Check("quick switching back to five columns restores original grid order and never changes the native volume option",
                    QuickSettingsValues() == (2, 5, 2) && QuickState(shelf) == (2, 5, 2) &&
                    Enumerable.Range(0, 10).Select(Slot).SequenceEqual(sample) && ActiveQuickCards() == 10 &&
                    SameQuickHeader(initial, CaptureQuickHeader()) && options.audioVolumeComp.value == nativeVolume);

                QuickClick(QuickCloseButton(root));
                yield return 4;
                Check("quick closing the main window with its native close button also closes the settings pane", !Active() && !QuickSettingsVisible() && Pinned());
                DispatchQuickChord();
                yield return 4;
                OpenSettings();
                yield return 4;
                var oldPane = QuickSettingsRoot();
                root = QuickRoot();
                // Enter only BlueprintPlus's real world-change cleanup and use its registered import callback.
                // We stay in the already-fenced sandbox: no SaveCurrentGame, sidecar or physical world reload.
                StaticCall(feature, "Shutdown");
                var switched = new string[100];
                switched[0] = b;
                ImportRegisteredQuick(QuickRegisteredSaveHandler(), QuickV3(3, 3, 1, switched));
                yield return 6;
                Check("quick the world-change cleanup never retains the old settings or main window instance across a save callback",
                    Active() && QuickRoot() != root && (!oldPane || !oldPane.gameObject.activeInHierarchy) && !QuickSettingsVisible() &&
                    QuickState(shelf) == (3, 3, 1) && Slot(0) == b && Slot(1) == null && Pinned());
                OpenSettings();
                yield return 4;
                Check("quick reopening settings after the isolated save transition uses the imported layout and bindings",
                    QuickSettingsValues() == (3, 3, 1) && Slot(0) == b && ActiveQuickCards() == 9);
            }
            finally
            {
                if (QuickSettingsVisible()) CloseQuickSettings();
                ImportQuick(shelf, saved);
                if (!Active()) DispatchQuickChord();
                StaticCall(feature, "Refresh");
                Move(originalPosition.x, originalPosition.y);
            }
            yield return 4;
        }
    }
}
