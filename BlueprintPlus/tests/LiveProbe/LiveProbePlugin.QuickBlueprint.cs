using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BlueprintPlus.LiveProbe
{
    public sealed partial class LiveProbePlugin
    {
        private IEnumerator<int> _quickChecks;
        private const string QuickLongName = "2160 蓝矩阵循环产线物流补给标准建造模块物流蓝图原版卡片名称对照用于测试多行显示与原生裁切";
        private static bool QuickRequested => Environment.GetEnvironmentVariable("BPTO_QUICK_BLUEPRINT_V3") == "1";

        private static bool SameQuickPath(string actual, string expected) => !string.IsNullOrEmpty(actual) &&
            string.Equals(Path.GetFullPath(actual).TrimEnd('\\', '/'), Path.GetFullPath(expected).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase);

        // A matching env var alone is insufficient: a stray probe in the real profile must never
        // create a blueprint or toggle the player's window. Verify before calling lazy GameConfig getters.
        private string QuickPrivateLibrary(string request)
        {
            if (!QuickRequested || !Guid.TryParseExact(request, "N", out var id) || request != id.ToString("N"))
                throw new InvalidOperationException("No isolated quick blueprint request");
            var run = Path.Combine(@"X:\BlueprintPlus-Isolated", request);
            var docs = Path.Combine(run, "documents");
            var bep = Path.Combine(run, "TEST", "BepInEx");
            var gameDocs = Path.Combine(docs, "Dyson Sphere Program");
            var library = Path.Combine(gameDocs, "Blueprint");
            if (!SameQuickPath(Application.dataPath, Path.Combine(run, "game", "DSPGAME_Data")) ||
                !SameQuickPath(_dir, Path.Combine(bep, "plugins", "BlueprintPlusLiveProbe")) ||
                !SameQuickPath(Paths.ConfigPath, Path.Combine(bep, "config")) || !SameQuickPath(GameConfig.overrideDocumentFolder, docs) ||
                !File.Exists(Path.Combine(run, "launch-once.json")) ||
                File.ReadAllText(Path.Combine(_dir, "expected-run.txt")).Trim() != request)
                throw new InvalidOperationException("Wrong game, claim, plugin, config or document root");
            foreach (var dir in new[] { library, Paths.ConfigPath, _dir })
                for (var p = new DirectoryInfo(dir); p != null; p = p.Parent)
                    if (!p.Exists || (p.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Absent or redirected private directory: " + p.FullName);
            if (!SameQuickPath(GameConfig.gameSaveFolder, Path.Combine(gameDocs, "Save")) ||
                !SameQuickPath(GameConfig.blueprintFolder, library) || !SameQuickPath(UIRoot.instance.uiGame.blueprintBrowser.rootPath, library) ||
                !GameMain.isRunning || DSPGame.IsMenuDemo || GameMain.data?.gameDesc?.isSandboxMode != true)
                throw new InvalidOperationException("Private sandbox or blueprint roots do not match");
            return library;
        }

        private static void CreateQuickSample(string path, byte[] data)
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.Write(data, 0, data.Length);
        }

        private static bool SampleMatches(string path, byte[] data) => File.Exists(path) &&
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 && new FileInfo(path).Length == data.Length &&
            File.ReadAllBytes(path).SequenceEqual(data);

        private static void RemoveQuickSample(string path, byte[] data)
        {
            if (!SampleMatches(path, data)) throw new IOException("Private blueprint changed or missing: " + path);
            File.Delete(path);
        }

        private static byte[] ExportQuick(Type shelf)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            StaticCall(shelf, "Export", writer);
            writer.Flush();
            return stream.ToArray();
        }

        private static void ImportQuick(Type shelf, byte[] bytes)
        {
            using var reader = new BinaryReader(new MemoryStream(bytes, false));
            StaticCall(shelf, "Import", reader);
        }

        private static byte[] LegacyQuickBlock(int capacity, string[] paths) => QuickBlock(0x31534251u, capacity, paths);

        private static (int rows, int columns, int displayRows) QuickState(Type shelf) =>
            GetStatic<(int rows, int columns, int displayRows)>(shelf, "Layout");

        private static bool ConfigureQuick(Type shelf, int rows, int columns, int displayRows) =>
            (bool)StaticCall(shelf, "Configure", rows, columns, displayRows);

        private static void LayOutQuick(Type feature, Type shelf, int rows, int columns, int displayRows)
        {
            ConfigureQuick(shelf, rows, columns, displayRows);
            if (QuickState(shelf) != (rows, columns, displayRows))
                throw new InvalidOperationException($"Could not configure quick shelf to {rows}/{columns}/{displayRows}: {QuickState(shelf)}");
            StaticCall(feature, "Refresh");
        }

        private static byte[] QuickBlock(uint magic, int capacity, string[] paths) => QuickBlock(magic, new[] { (byte)capacity }, paths);

        // Compose independent fixtures: format-specific header, all indexed
        // length-prefixed UTF-8 paths, and CRC-32 over the preceding bytes.
        private static byte[] QuickBlock(uint magic, byte[] header, string[] paths)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(magic);
            writer.Write(header);
            foreach (string path in paths)
            {
                byte[] data = path == null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(path);
                writer.Write((ushort)data.Length);
                writer.Write(data);
            }
            writer.Flush();
            uint crc = uint.MaxValue;
            foreach (byte value in stream.ToArray())
            {
                crc ^= value;
                for (int bit = 0; bit != 8; bit++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0u);
            }
            writer.Write(~crc);
            writer.Flush();
            return stream.ToArray();
        }

        private void QuickSnapshots(Type shelf, string a, string b, string absolute)
        {
            int Capacity() => GetStatic<int>(shelf, "Capacity");
            string Get(int i) => (string)StaticCall(shelf, "Get", i);
            bool Set(int i, string path) => (bool)StaticCall(shelf, "Set", i, path);
            bool Resize(int n) => (bool)StaticCall(shelf, "Resize", n);
            ConfigureQuick(shelf, 1, 5, 2);
            int revision = GetStatic<int>(shelf, "Revision");
            int[] invalid = Enumerable.Range(-1, 57).Where(n => n < 5 || n > 50 || n % 5 != 0).Where(Resize).ToArray();
            Check("quick shelf rejects traversal, absolute paths, hidden slots and invalid capacities",
                !Set(0, "../escape.txt") && !Set(0, absolute) && !Set(-1, a) && !Set(5, a) && invalid.Length == 0 &&
                GetStatic<int>(shelf, "Revision") == revision && Get(0) == null && Capacity() == 5,
                $"acceptedInvalid=[{string.Join(",", invalid)}]");
            StaticCall(shelf, "Reset");
            Set(0, a);
            Resize(20);
            Set(19, b);
            Resize(5);
            StaticCall(shelf, "BeforeSave");
            Set(0, b); // A snapshot must not observe an edit made after BeforeSave.
            byte[] first = ExportQuick(shelf);
            StaticCall(shelf, "Reset");
            bool fresh = QuickState(shelf) == (2, 5, 2) && Capacity() == 10 && Get(0) == null &&
                Resize(50) && Enumerable.Range(0, 50).All(i => Get(i) == null);
            Resize(10);
            Set(1, b);
            byte[] second = ExportQuick(shelf);
            ImportQuick(shelf, first);
            Check("quick A snapshot preserves its pre-edit path and hidden twentieth binding",
                QuickState(shelf) == (1, 5, 2) && Capacity() == 5 && Get(0) == a && Get(1) == null &&
                Get(19) == null && Resize(20) && Get(19) == b);
            ImportQuick(shelf, second);
            Check("quick B snapshot and new world inherit no visible or hidden A bindings",
                fresh && QuickState(shelf) == (2, 5, 2) && Capacity() == 10 && Get(0) == null && Get(1) == b &&
                Resize(50) && Enumerable.Range(10, 40).All(i => Get(i) == null));
            ImportQuick(shelf, first);
            Check("quick reload discards later unsaved edits and restores A independently",
                QuickState(shelf) == (1, 5, 2) && Capacity() == 5 && Get(0) == a && Get(1) == null);

            var migration = new List<string>();
            for (int old = 2; old <= 20; old++)
            {
                var paths = new string[20];
                paths[0] = a;
                paths[old - 1] = b;
                paths[19] = b;
                if (old < 19) paths[old] = a; // Just outside the original visible range.
                int rounded = ((old + 4) / 5) * 5;
                ImportQuick(shelf, LegacyQuickBlock(old, paths));
                int capacity = Capacity();
                bool layout = QuickState(shelf) == (rounded / 5, 5, 2);
                bool roundedSlots = Enumerable.Range(0, 20).All(i => Get(i) == (i < rounded ? paths[i] : null));
                bool resaved = ExportQuick(shelf).SequenceEqual(LegacyQuickBlock(rounded, paths));
                if (capacity != 20) Resize(20);
                bool restored = Enumerable.Range(0, 20).All(i => Get(i) == paths[i]);
                if (capacity != rounded || !layout || !roundedSlots || !resaved || !restored)
                    migration.Add($"{old}->{capacity} expected={rounded} layout={layout} slots={roundedSlots} resaved={resaved} restored={restored}");
            }
            Check("quick legacy QBS1 capacities round up without losing any original or hidden bindings",
                migration.Count == 0, migration.Count == 0 ? "old capacities 2..20" : string.Join("; ", migration));
            StaticCall(shelf, "Reset");
        }

        // Patch only DSPCore's chord predicates during one synchronous dispatch; never send a key
        // to the desktop, the raw Unity input loop, or the vanilla O binding.
        private static void DispatchQuickChord()
        {
            var core = BepInEx.Bootstrap.Chainloader.PluginInfos["org.dspmodding.dspcore"].Instance.GetType().Assembly;
            var runtime = ModType(core, "DSPCore.KeyBindRuntime");
            var patch = new Harmony("TTenYX.DSP.BlueprintPlus.LiveProbe.QuickChord");
            var tap = new HarmonyMethod(AccessTools.Method(typeof(LiveProbePlugin), nameof(QuickFixtureInput)));
            try
            {
                patch.Patch(AccessTools.DeclaredMethod(runtime, "CurrentModifiers"), transpiler: tap);
                patch.Patch(AccessTools.DeclaredMethod(runtime, "IsTriggered"), transpiler: tap);
                StaticCall(runtime, "Update");
            }
            finally { patch.UnpatchSelf(); }
        }

        private static IEnumerable<CodeInstruction> QuickFixtureInput(IEnumerable<CodeInstruction> instructions)
        {
            var held = AccessTools.Method(typeof(Input), nameof(Input.GetKey), new[] { typeof(KeyCode) });
            var down = AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) });
            foreach (var i in instructions)
            {
                if (i.Calls(held)) i.operand = AccessTools.Method(typeof(LiveProbePlugin), nameof(QuickHeld));
                if (i.Calls(down)) i.operand = AccessTools.Method(typeof(LiveProbePlugin), nameof(QuickDown));
                yield return i;
            }
        }

        public static bool QuickHeld(KeyCode key) => key == KeyCode.LeftControl;
        public static bool QuickDown(KeyCode key) => key == KeyCode.O;

        private static RectTransform QuickRoot() => (RectTransform)(GameObject.Find("BlueprintPlus.QuickBlueprintWindow")
            ?? throw new InvalidOperationException("No active quick blueprint window")).transform;
        private static RectTransform QuickNode(string name) => BatchControl<RectTransform>(QuickRoot(), name);
        private static RectTransform QuickSlot(int i) => QuickNode("QuickSlot-" + i);

        private static Rect ScreenBounds(RectTransform rt)
        {
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            // Use the actual raycaster's camera; Generic Menus can sit above the windows canvas.
            var raycaster = rt.GetComponentInParent<GraphicRaycaster>();
            var pts = raycaster ? corners.Select(p => RectTransformUtility.WorldToScreenPoint(raycaster.eventCamera, p)).ToArray()
                : corners.Select(UIRoot.WorldToScreenPoint).ToArray();
            return Rect.MinMaxRect(pts.Min(v => v.x), pts.Min(v => v.y), pts.Max(v => v.x), pts.Max(v => v.y));
        }

        private static Rect LocalQuickBounds(RectTransform node, RectTransform space)
        {
            var corners = new Vector3[4];
            node.GetWorldCorners(corners);
            var pts = corners.Select(space.InverseTransformPoint).ToArray();
            return Rect.MinMaxRect(pts.Min(v => v.x), pts.Min(v => v.y), pts.Max(v => v.x), pts.Max(v => v.y));
        }

        private static bool Within(Rect r, Rect bounds) => r.width > 0 && r.height > 0 && r.xMin >= bounds.xMin - 1 &&
            r.yMin >= bounds.yMin - 1 && r.xMax <= bounds.xMax + 1 && r.yMax <= bounds.yMax + 1;

        private static PointerEventData QuickRay(Vector2 point)
        {
            var pointer = new PointerEventData(EventSystem.current) { position = point, pressPosition = point };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            if (hits.Count != 0)
            {
                pointer.pointerPressRaycast = pointer.pointerCurrentRaycast = hits[0];
                pointer.pointerEnter = hits[0].gameObject;
            }
            return pointer;
        }

        private static bool QuickHit(Type feature, Vector2 point, int expected)
        {
            object[] args = { point, -1 };
            return (bool)StaticCall(feature, "Hit", args) && (int)args[1] == expected;
        }

        private static bool CanClick(RectTransform rt, PointerEventData p) => p.pointerEnter != null &&
            ExecuteEvents.GetEventHandler<IPointerClickHandler>(p.pointerEnter) == rt.gameObject;

        private static void QuickClick(RectTransform rt, bool right = false, bool nativeSelection = false)
        {
            PointerEventData p = QuickRay(ScreenBounds(rt).center);
            if (!CanClick(rt, p))
                throw new InvalidOperationException($"Blocked {rt.name}: first hit={p.pointerEnter?.name} at {p.position}");
            p.button = right ? PointerEventData.InputButton.Right : PointerEventData.InputButton.Left;
            p.pointerId = right ? -2 : -1;
            p.clickCount = 1;
            p.eligibleForClick = true;
            var target = rt.gameObject;
            var events = EventSystem.current;
            // StandaloneInputModule deselects an old button before the new pointer down.
            if (nativeSelection && ExecuteEvents.GetEventHandler<ISelectHandler>(p.pointerEnter) != events.currentSelectedGameObject)
                events.SetSelectedGameObject(null, p);
            ExecuteEvents.Execute(target, p, ExecuteEvents.pointerDownHandler);
            p.pointerPress = target;
            p.rawPointerPress = p.pointerEnter;
            ExecuteEvents.Execute(target, p, ExecuteEvents.pointerUpHandler);
            if (!ExecuteEvents.Execute(target, p, ExecuteEvents.pointerClickHandler))
                throw new InvalidOperationException("No click handler: " + rt.name);
        }

        private static void DoubleQuick(int i)
        {
            QuickClick(QuickSlot(i));
            QuickClick(QuickSlot(i));
        }

        private static bool DragQuick(int from, int to)
        {
            var source = QuickSlot(from);
            var target = QuickSlot(to);
            var p = QuickRay(ScreenBounds(source).center);
            var end = QuickRay(ScreenBounds(target).center);
            if (!CanClick(source, p) || !CanClick(target, end)) return false;
            p.button = PointerEventData.InputButton.Left;
            p.pointerDrag = source.gameObject;
            p.eligibleForClick = true;
            if (!ExecuteEvents.Execute(p.pointerDrag, p, ExecuteEvents.beginDragHandler)) return false;
            try
            {
                p.dragging = true;
                p.delta = end.position - p.position;
                p.position = end.position;
                p.pointerCurrentRaycast = end.pointerCurrentRaycast;
                p.pointerEnter = end.pointerEnter;
                return !p.eligibleForClick && ExecuteEvents.Execute(p.pointerDrag, p, ExecuteEvents.dragHandler) &&
                    ExecuteEvents.Execute(target.gameObject, p, ExecuteEvents.dropHandler);
            }
            finally { ExecuteEvents.Execute(p.pointerDrag, p, ExecuteEvents.endDragHandler); }
        }

        private void QuickLayout(Type feature, int height, int count, bool upperRight)
        {
            var root = QuickRoot();
            var screen = new Rect(0, 0, Screen.width, Screen.height);
            var rect = ScreenBounds(root);
            float scale = (float)Screen.height / height;
            int h = count == 20 ? 556 : 196;
            string label = $"quick {height} / {count} slots";
            bool atEdge = upperRight ? Mathf.Abs(rect.xMax - screen.xMax) < 2 && Mathf.Abs(rect.yMax - screen.yMax) < 2 :
                Mathf.Abs(rect.xMin) < 2 && Mathf.Abs(rect.yMin) < 2;
            Check(label + " frame fits and follows the actual canvas scale", UICanvasScalerHandler.uiLayoutHeight == height &&
                root.rect.size == new Vector2(596, h) && Within(rect, screen) && atEdge &&
                Close(rect.width, 596 * scale, 1.5f) && Close(rect.height, h * scale, 1.5f), $"bounds={rect} scale={scale} screen={screen.size}");

            var title = QuickNode("QuickTitle");
            var titleRect = ScreenBounds(title);
            var text = title.GetComponent<Text>();
            var localTitle = LocalQuickBounds(title, root);
            var titlePoint = new Vector2(titleRect.xMin + text.preferredWidth * scale / 2f, titleRect.center.y);
            var drag = root.GetComponent<UIWindowDrag>();
            var titleHit = QuickRay(titlePoint).pointerEnter;
            bool draggable = drag && drag.isActiveAndEnabled && drag.dragTrans == root && drag.dragTrigger && titleHit &&
                ExecuteEvents.GetEventHandler<IPointerDownHandler>(titleHit) == drag.dragTrigger.gameObject &&
                drag.dragTrigger.triggers.Any(t => t.eventID == EventTriggerType.PointerDown) &&
                drag.dragTrigger.triggers.Any(t => t.eventID == EventTriggerType.PointerUp);
            Check(label + " normal-weight top-left title renders, exposes native drag and consumes browser drops", Within(titleRect, rect) &&
                text.text == "快速蓝图库" && text.fontStyle == FontStyle.Normal && text.fontSize == 16 && text.alignment == TextAnchor.MiddleLeft &&
                text.material == text.defaultMaterial && text.GetComponents<BaseMeshEffect>().Length == 0 &&
                Close(localTitle.xMin - root.rect.xMin, 36, .1f) && Close(root.rect.yMax - localTitle.yMax, 22, .1f) &&
                Close(localTitle.height, 28, .1f) && text.canvasRenderer.GetMesh()?.vertexCount >= 4 * text.text.Length &&
                draggable && QuickHit(feature, titlePoint, -1), $"title={localTitle} font={text.font?.name} material={text.material?.name} drag={drag?.dragTrigger?.name} first={titleHit?.name}");

            var bad = new List<string>();
            var visible = root.GetComponentsInChildren<RectTransform>().Where(t => t.name.StartsWith("QuickSlot-", StringComparison.Ordinal)).ToArray();
            var seen = new List<Rect>();
            for (int i = 0; i < count; ++i)
            {
                var slot = QuickSlot(i);
                Rect area = ScreenBounds(slot);
                Rect local = LocalQuickBounds(slot, root);
                var ray = QuickRay(area.center);
                if (slot.rect.size != new Vector2(100, 110) || !Within(area, rect) || area.Overlaps(titleRect) ||
                    !Close(local.xMin - root.rect.xMin, 28 + i % 5 * 110, .1f) ||
                    !Close(root.rect.yMax - local.yMax, 58 + i / 5 * 120, .1f) ||
                    seen.Any(r => r.Overlaps(area)) || !CanClick(slot, ray) || !QuickHit(feature, area.center, i))
                    bad.Add($"{i}:{local}/{ray.pointerEnter?.name}");
                seen.Add(area);
            }
            Check(label + " each slot is fully on-screen, distinct and receives the first raycast", visible.Length == count && bad.Count == 0,
                $"visible={visible.Length} blocked={string.Join(",", bad)}");

            Check(label + " gear replaces the row controls and is reachable between the pin and close button",
                QuickGearLayout(root, out string header), header);
        }

        // Iterator steps run on the existing probe Update, including errors and its absolute deadline.
        private IEnumerator<int> QuickBlueprintChecks()
        {
            string request = Environment.GetEnvironmentVariable("BPTO_RUN_REQUEST");
            string library = QuickPrivateLibrary(request);
            var mod = ModAssembly();
            var feature = ModType(mod, "BlueprintPlus.Features.QuickBlueprintFeature");
            var shelf = ModType(mod, "BlueprintPlus.Features.QuickBlueprintShelf");
            var core = ModType(mod, "BlueprintPlus.Core.DspCoreBridge");
            var game = UIRoot.instance.uiGame;
            var browser = game.blueprintBrowser;
            var build = GameMain.mainPlayer.controller.actionBuild;
            var paste = build.blueprintPasteTool;
            var previousCmd = GameMain.mainPlayer.controller.cmd;
            var clipboard = build.blueprintClipboard;
            var previousBlueprint = paste.blueprint;
            string previousPath = paste.blueprintPath, browserPath = browser.openPath;
            // Keep the raw value including the automatic-height sentinel, not just its current resolution.
            int layout = GetStatic<int>(typeof(UICanvasScalerHandler), "_uiLayoutHeight_config");
            var saved = ExportQuick(shelf);
            var position = GetStatic<Vector2>(feature, "Position");
            bool Active() => GetStatic<bool>(feature, "Active");
            bool Pinned() => GetStatic<bool>(feature, "Pinned");
            int Capacity() => GetStatic<int>(shelf, "Capacity");
            string Slot(int i) => (string)StaticCall(shelf, "Get", i);
            void Press(string name) => QuickClick(QuickNode(name));
            void Move(float x, float y) => StaticCall(feature, "MoveTo", x, y);
            void DisplayFullRows(int rows) => LayOutQuick(feature, shelf, rows, 5, rows);

            Check("quick Ctrl+O and per-save callbacks are registered with DSPCore",
                GetStatic<bool>(core, "QuickKeyRegistered") && GetStatic<bool>(core, "QuickSaveRegistered"));
            bool clean = !Active() && !Pinned() && !QuickSettingsVisible() && QuickState(shelf) == (2, 5, 2) &&
                Capacity() == 10 && Enumerable.Range(0, 10).All(i => Slot(i) == null) &&
                build.blueprintMode == EBlueprintMode.None && !browser.active && UIMessageBox.TopMessage() == null &&
                UIAutoSave.autoSaveTime == 0 && GameSave.dontSaveToLastExit;
            Check("quick isolated sandbox starts hidden, unpinned, empty and without saving", clean,
                $"active={Active()} pinned={Pinned()} layout={QuickState(shelf)} capacity={Capacity()} mode={build.blueprintMode} autosave={UIAutoSave.autoSaveTime}");
            if (!clean) yield break;

            string a = "Quick-" + request + "-A.txt", b = "Quick-" + request + "-B.txt";
            string pathA = Path.Combine(library, a), pathB = Path.Combine(library, b);
            var originalBelt = BlueprintData.CreateFromFile(Path.Combine(_dir, "sample-belt.txt"));
            if (BlueprintData.IsNullOrEmpty(originalBelt)) throw new InvalidDataException("Unreadable test belt blueprint");
            originalBelt.shortDesc = QuickLongName;
            // Native serialization supplies a valid header and signature. Only disposable A gets the long label.
            byte[] belt = Encoding.ASCII.GetBytes(originalBelt.ToBase64String());
            if (belt.Length == 0 || belt.Length > 32768) throw new InvalidDataException("Invalid private long-title fixture size");
            using (var sha = SHA256.Create())
                Log($"quick A fixture bytes={belt.Length} sha256={BitConverter.ToString(sha.ComputeHash(belt)).Replace("-", "").ToLowerInvariant()} request={request}");
            var pole = File.ReadAllBytes(Path.Combine(_dir, "sample-pole.txt"));
            byte[] currentA = null, currentB = null;
            try
            {
                CreateQuickSample(pathA, belt);
                currentA = belt;
                CreateQuickSample(pathB, pole);
                currentB = pole;
                var longBelt = BlueprintData.CreateFromFile(pathA);
                Check("quick independent library fixtures load through native BlueprintData",
                    longBelt?.buildings.Single().itemId == 2003 && longBelt.shortDesc == QuickLongName &&
                    BlueprintData.CreateFromFile(pathB)?.buildings.Single().itemId == 2201, "request=" + request);
                QuickSnapshots(shelf, a, b, pathA);
                QuickExtendedSnapshots(shelf, a, b);
                QuickSettingsSnapshots(shelf, a, b);
                DispatchQuickChord();
                yield return 20;
                Check("quick DSPCore Ctrl+O dispatch opens the shelf without the vanilla browser", Active() && !browser.active);
                if (!Active()) yield break;
                foreach (int frames in QuickPinChecks(feature)) yield return frames;
                // Exercise a real overlap, not the default left-edge placement.
                Move(.42f, .64f);
                yield return 3;
                game.OpenBlueprintBrowser();
                yield return 6;
                var root = QuickRoot();
                var slotFirst = QuickSlot(0);
                var point = ScreenBounds(slotFirst).center;
                var firstRay = QuickRay(point);
                var layers = new List<RaycastResult>();
                EventSystem.current.RaycastAll(firstRay, layers);
                bool overlap = layers.Any(hit => hit.gameObject && hit.gameObject.transform.IsChildOf(browser.rectTrans));
                int shelfSibling = root.GetSiblingIndex(), browserSibling = browser.rectTrans.GetSiblingIndex();
                Check("quick pinned shelf regains foreground over the vanilla browser at a shared click point", Pinned() && browser.active &&
                    overlap && root.parent == browser.rectTrans.parent && shelfSibling > browserSibling &&
                    CanClick(slotFirst, firstRay) && QuickHit(feature, point, 0),
                    $"shared={overlap} pinned={Pinned()} browser={browser.active} point={point} indices={shelfSibling}/{browserSibling} " +
                    $"hits={string.Join("/", layers.Take(5).Select(hit => hit.gameObject.name))}");
                game.ShutAllFunctionWindow();
                Move(position.x, position.y);
                yield return 5;
                Check("quick pinned shelf survives native close-all", Active() && !browser.active);
                StaticCall(feature, "BindFromBrowser", 0, pathA);
                StaticCall(feature, "BindFromBrowser", 1, pathB);
                StaticCall(feature, "BindFromBrowser", 2, Path.Combine(_dir, "sample-belt.txt"));
                yield return 5;
                Check("quick browser drops bind only paths inside the library", Slot(0) == a && Slot(1) == b && Slot(2) == null &&
                    QuickSlot(0).GetComponent<UIButton>().tips.tipText.Contains(a));
                bool swap = DragQuick(0, 1) && Slot(0) == b && Slot(1) == a;
                yield return 2;
                Check("quick drag and reverse drag exchange two slots without starting paste", swap && DragQuick(1, 0) &&
                    Slot(0) == a && Slot(1) == b && build.blueprintMode == EBlueprintMode.None);
                StaticCall(feature, "BindFromBrowser", 0, pathB);
                var replace = UIMessageBox.TopMessage();
                bool pending = replace != null && Slot(0) == a;
                replace?.OnButton1Click();
                yield return 10;
                Check("quick replacing an occupied shortcut requires confirmation and honors cancel", pending && Slot(0) == a && UIMessageBox.TopMessage() == null);

                UICanvasScalerHandler.uiLayoutHeight = 1200;
                yield return 8;
                foreach (int frames in QuickSettingsChecks(feature, shelf, a, b)) yield return frames;
                root = QuickRoot(); // The world-change fixture recreates the native frame.
                foreach (int frames in QuickResizeTopEdgeChecks(feature, shelf)) yield return frames;

                DisplayFullRows(4);
                StaticCall(shelf, "Set", 19, b);
                DisplayFullRows(1);
                foreach (int height in new[] { 900, 1200, 1440 })
                {
                    UICanvasScalerHandler.uiLayoutHeight = height;
                    yield return 10;
                    Move(1, 1);
                    yield return 5;
                    QuickLayout(feature, height, 5, true);
                    DisplayFullRows(4);
                    yield return 5;
                    QuickLayout(feature, height, 20, true);
                    // MoveTo.y now selects an upper edge. Leave room for all four rows
                    // when checking the fully expanded window flush with the bottom.
                    Move(0, QuickFullBottomY(QuickRoot(), 556));
                    yield return 5;
                    QuickLayout(feature, height, 20, false);
                    foreach (int frames in QuickScreenshot($"quick-blueprint-{height}.png")) yield return frames;
                    if (height != 1440) DisplayFullRows(1);
                }
                Check("quick restoring capacity reveals the hidden last card", Slot(19) == b &&
                    QuickSlot(19).GetComponent<UIButton>().tips.tipText.Contains(b));
                QuickClick(QuickSlot(19), right: true);
                yield return 4;
                bool menuFits = Within(ScreenBounds(QuickNode("QuickMenu")), ScreenBounds(root)) &&
                    CanClick(QuickNode("QuickRebind"), QuickRay(ScreenBounds(QuickNode("QuickRebind")).center));
                Press("QuickRemove");
                Check("quick edge context menu removes only its shortcut, never the source", menuFits && Slot(19) == null &&
                    Slot(1) == b && SampleMatches(pathB, pole) && !root.Find("QuickMenu").gameObject.activeSelf);
                DisplayFullRows(1);
                UICanvasScalerHandler.uiLayoutHeight = 1200;
                yield return 8;
                foreach (int frames in QuickOverflowChecks(feature, shelf, a, b)) yield return frames;
                foreach (int frames in QuickTenRowsChecks(feature, shelf, a, b)) yield return frames;
                Move(0, 0);
                yield return 3;
                var beforePick = CaptureQuickHeader();
                QuickClick(QuickNode(QuickGear));
                yield return 3;
                bool settingsBeforePick = QuickSettingsVisible();
                QuickClick(QuickSlot(2));
                yield return 8;
                var bar = QuickNode("QuickPickBar");
                var pickText = QuickNode("Selection").GetComponent<Text>();
                bool SlotHighlighted(int i)
                {
                    var rim = QuickSlot(i).Find("in-use-rim");
                    var badge = QuickSlot(i).Find("in-use-badge");
                    return rim && badge && rim.gameObject.activeInHierarchy && badge.gameObject.activeInHierarchy;
                }
                Check("quick empty slot opens vanilla browser and a reachable binding bar without a confirm button", browser.active &&
                    GetStatic<int>(feature, "Picking") == 2 && pickText.text.Contains("第 3 格") &&
                    root.Find("QuickPickBar/QuickConfirm") == null && root.Find("QuickPickBar/QuickCancel") != null &&
                    Within(ScreenBounds(bar), ScreenBounds(root)) &&
                    Within(ScreenBounds(root), new Rect(0, 0, Screen.width, Screen.height)) &&
                    new[] { browser.cutButton, browser.newFileButton, browser.newFolderButton, browser.upLevelButton }.All(t => t && t.gameObject.activeSelf),
                    $"text='{pickText.text}' confirm={root.Find("QuickPickBar/QuickConfirm") != null} cancel={root.Find("QuickPickBar/QuickCancel") != null}");
                foreach (int frames in QuickScreenshot("quick-blueprint-pick-1200.png")) yield return frames;
                var slot0Area = ScreenBounds(QuickSlot(0));
                var slot1Area = ScreenBounds(QuickSlot(1));
                var shelfGap = new Vector2((slot0Area.xMax + slot1Area.xMin) * .5f, slot0Area.center.y);
                Check("quick picking accepts every slot as a drop target and consumes non-slot shelf areas without binding or file moves", browser.active &&
                    QuickHit(feature, ScreenBounds(QuickSlot(0)).center, 0) &&
                    QuickHit(feature, ScreenBounds(QuickSlot(2)).center, 2) &&
                    QuickHit(feature, shelfGap, -1) &&
                    QuickHit(feature, ScreenBounds(bar).center, -1) &&
                    QuickHit(feature, ScreenBounds(QuickNode("QuickTitle")).center, -1),
                    $"slot0={QuickHit(feature, ScreenBounds(QuickSlot(0)).center, 0)} " +
                    $"gap={QuickHit(feature, shelfGap, -1)} bar={QuickHit(feature, ScreenBounds(bar).center, -1)}");
                QuickClick(QuickNode(QuickGear));
                Check("quick native picking closes settings and prevents reopening while the binding bar is active",
                    settingsBeforePick && !QuickSettingsVisible() && !QuickNode(QuickGear).GetComponent<Button>().IsInteractable() &&
                    browser.active && GetStatic<int>(feature, "Picking") == 2 && Slot(2) == null);
                var duringPick = CaptureQuickHeader();
                bool fixedWhilePicking = SameQuickHeader(beforePick, duringPick);
                Press("QuickCancel");
                yield return 3;
                Check("quick cancel exits picking without editing any shortcut", GetStatic<int>(feature, "Picking") == -1 &&
                    !bar.gameObject.activeSelf && Slot(2) == null && Slot(0) == a && Slot(1) == b);
                Check("quick opening and canceling the binding bar at the bottom never shifts the title or header controls",
                    fixedWhilePicking && SameQuickHeader(beforePick, CaptureQuickHeader()),
                    $"before={beforePick.frame} picking={duringPick.frame} after={ScreenBounds(root)}");
                if (browser.active) game.ShutBlueprintBrowser();
                yield return 3;
                QuickClick(QuickSlot(2));
                yield return 5;
                var pickedCard = QuickLibraryCard(browser, pathA);
                // A real pointer click: both the native Button and our additive CardPointer run.
                QuickClick(pickedCard, right: false, nativeSelection: true);
                yield return 6;
                Check("quick clicking a library card binds the picked slot directly, keeps the browser open and selects the native card",
                    Slot(2) == a && GetStatic<int>(feature, "Picking") == -1 && !bar.gameObject.activeSelf &&
                    browser.active && browser.inspector.active && browser.inspector.originalPath + ".txt" == a &&
                    UIMessageBox.TopMessage() == null,
                    $"slot2={Slot(2)} picking={GetStatic<int>(feature, "Picking")} browser={browser.active} " +
                    $"inspector={browser.inspector.active}/{browser.inspector.originalPath}");
                QuickClick(QuickNode(QuickGear));
                yield return 3;
                Check("quick settings are available after direct binding and reopen at the saved shelf values",
                    QuickSettingsVisible() && QuickSettingsValues() == QuickState(shelf));
                CloseQuickSettings();
                yield return 3;
                QuickClick(QuickSlot(4));
                yield return 5;
                StaticCall(feature, "BindFromBrowser", 3, pathB);
                yield return 6;
                Check("quick a drop while picking binds the slot under the pointer and ends picking without closing the browser",
                    Slot(3) == b && Slot(4) == null && GetStatic<int>(feature, "Picking") == -1 && browser.active &&
                    Slot(0) == a && Slot(2) == a, $"slot3={Slot(3)} slot4={Slot(4)} picking={GetStatic<int>(feature, "Picking")}");
                QuickClick(QuickSlot(4));
                yield return 5;
                StaticCall(feature, "BindFromBrowser", 0, pathB);
                yield return 5;
                var replacePick = UIMessageBox.TopMessage();
                bool pendingReplace = replacePick != null && Slot(0) == a && Slot(4) == null && GetStatic<int>(feature, "Picking") == 4;
                replacePick?.OnButton1Click();
                yield return 8;
                bool keptPick = Slot(0) == a && Slot(4) == null && GetStatic<int>(feature, "Picking") == 4 &&
                    UIMessageBox.TopMessage() == null;
                Press("QuickCancel");
                yield return 3;
                Check("quick a drop on an occupied slot while picking still asks before replacing and cancel keeps the picked slot",
                    pendingReplace && keptPick && Slot(0) == a && GetStatic<int>(feature, "Picking") == -1,
                    $"pending={pendingReplace} kept={keptPick} picking={GetStatic<int>(feature, "Picking")}");
                QuickClick(QuickSlot(3), right: true);
                yield return 4;
                Press("QuickRebind");
                yield return 5;
                bool rebindPicked = GetStatic<int>(feature, "Picking") == 3 && Slot(3) == b;
                QuickClick(QuickLibraryCard(browser, pathA), right: false, nativeSelection: true);
                yield return 6;
                Check("quick right-click Rebind then a library click replaces the occupied slot directly and keeps the browser open",
                    rebindPicked && Slot(3) == a && GetStatic<int>(feature, "Picking") == -1 && browser.active &&
                    browser.inspector.active && browser.inspector.originalPath + ".txt" == a && UIMessageBox.TopMessage() == null,
                    $"picked={rebindPicked} slot3={Slot(3)} picking={GetStatic<int>(feature, "Picking")} " +
                    $"browser={browser.active} inspector={browser.inspector.originalPath}");

                foreach (int frames in QuickLibraryChecks(feature, shelf, game, library, pathA, belt, pathB, pole)) yield return frames;

                // Put the shelf clear of the native inspector before exercising the real paste tool.
                Move(0.35f, 0.72f);
                StaticCall(shelf, "Set", 3, "Quick-" + request + "-missing.txt");
                StaticCall(feature, "Refresh");
                yield return 5;
                var factory = GameMain.localPlanet.factory;
                var entities = ReplayObjectIds(factory, false);
                var prebuilds = ReplayObjectIds(factory, true);
                var history = StaticCall(ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager"), "GetCurrentPlayerData");
                int undo = StackCount(history, "undoStack");
                bool Preview(string path, int proto) => build.blueprintMode == EBlueprintMode.Paste && paste.active &&
                    game.blueprintPasteInspector.active && ReferenceEquals(game.blueprintPasteInspector.blueprint, paste.blueprint) &&
                    SameQuickPath(paste.blueprintPath, path) && paste.blueprint?.buildings?.Length == 1 && paste.blueprint.buildings[0].itemId == proto &&
                    build.blueprintClipboard?.buildings?[0].itemId == proto && !browser.active && Active();
                bool Unbuilt() => entities.SetEquals(ReplayObjectIds(factory, false)) && prebuilds.SetEquals(ReplayObjectIds(factory, true)) &&
                    StackCount(history, "undoStack") == undo;
                QuickClick(QuickSlot(0));
                bool single = build.blueprintMode == EBlueprintMode.None && !browser.active;
                QuickClick(QuickSlot(0));
                yield return 8;
                Check("quick single click is inert and double click enters native paste without building", single && Preview(pathA, 2003) && Unbuilt(),
                    $"single={single} mode={build.blueprintMode} active={paste.active} ready={VFInput.readyToEnterBlueprintMode} path={paste.blueprintPath}");
                if (!paste.active) yield break;
                Check("quick active paste highlights every quick slot bound to the same blueprint path and no others",
                    Preview(pathA, 2003) && SlotHighlighted(0) && SlotHighlighted(2) && !SlotHighlighted(1) && !SlotHighlighted(3) &&
                    QuickSlot(0).Find("in-use-rim").GetComponent<Image>().color == (Color)new Color32(198, 247, 255, 255) &&
                    QuickSlot(0).Find("in-use-badge").GetComponentInChildren<Text>().text == "使用中",
                    $"active={paste.blueprintPath} slots={string.Join(",", Enumerable.Range(0, 5).Where(SlotHighlighted))}");
                foreach (int frames in QuickScreenshot("quick-blueprint-inuse-1200.png")) yield return frames;
                var previous = paste.blueprint;
                DoubleQuick(3);
                Check("quick missing file keeps the binding, preview and existing world", Slot(3) == "Quick-" + request + "-missing.txt" &&
                    ReferenceEquals(previous, paste.blueprint) && Preview(pathA, 2003) && UIMessageBox.TopMessage() == null && Unbuilt());
                DoubleQuick(1);
                yield return 5;
                Check("quick changing an unedited preview needs no confirmation", UIMessageBox.TopMessage() == null && Preview(pathB, 2201));
                Check("quick switching the active blueprint moves the in-use highlight",
                    Preview(pathB, 2201) && SlotHighlighted(1) && !SlotHighlighted(0) && !SlotHighlighted(2),
                    $"slots={string.Join(",", Enumerable.Range(0, 5).Where(SlotHighlighted))}");
                previous = paste.blueprint;
                previous.shortDesc = "Unsaved quick edit";
                game.blueprintPasteInspector.Refresh(true, false, true);
                DoubleQuick(0);
                var draft = UIMessageBox.TopMessage();
                bool protectedEdit = draft != null && ReferenceEquals(previous, paste.blueprint);
                draft?.OnButton1Click();
                yield return 10;
                Check("quick cancel keeps an edited native preview intact", protectedEdit && ReferenceEquals(previous, paste.blueprint) &&
                    previous.shortDesc == "Unsaved quick edit" && Preview(pathB, 2201));
                DoubleQuick(0);
                draft = UIMessageBox.TopMessage();
                // Deliberately replace only our own disposable A file while confirmation is pending.
                QuickPrivateLibrary(request);
                RemoveQuickSample(pathA, currentA);
                currentA = null;
                CreateQuickSample(pathA, pole);
                currentA = pole;
                bool prompted = draft != null;
                draft?.OnButton2Click();
                yield return 10;
                Check("quick accepting re-reads the latest file at the same path without placing", prompted && Preview(pathA, 2201) &&
                    !ReferenceEquals(previous, paste.blueprint) && Unbuilt() &&
                    SlotHighlighted(0) && SlotHighlighted(2) && !SlotHighlighted(1));
                var pinnedPasteEsc = QuickEscape(feature, build);
                yield return 5;
                Check("quick pinned shelf passes Escape to the native paste tool", pinnedPasteEsc.NativeTookIt && Pinned() && Active() &&
                    build.blueprintMode == EBlueprintMode.None && !paste.active && !game.blueprintPasteInspector.active &&
                    !SlotHighlighted(0) && !SlotHighlighted(1) && !SlotHighlighted(2), pinnedPasteEsc.ToString());

                Press("QuickPin");
                GameMain.mainPlayer.controller.OpenBlueprintCopyMode(false);
                yield return 6;
                var copy = build.blueprintCopyTool;
                int selectedObject = entities.First(i => factory.entityPool[i].protoId == 2303);
                copy.selectedObjIds.Add(selectedObject);
                copy.RefreshBlueprintData();
                var copyBefore = copy.blueprint;
                DoubleQuick(1);
                var askCopy = UIMessageBox.TopMessage();
                prompted = askCopy != null;
                askCopy?.OnButton1Click();
                yield return 10;
                Check("quick cancel retains the committed copy selection", prompted && copy.active && build.blueprintMode == EBlueprintMode.Copy &&
                    copy.selectedObjIds.Contains(selectedObject) && ReferenceEquals(copyBefore, copy.blueprint) && Unbuilt());
                DoubleQuick(1);
                askCopy = UIMessageBox.TopMessage();
                prompted = askCopy != null;
                askCopy?.OnButton2Click();
                yield return 10;
                Check("quick confirmed copy switch enters preview and leaves both library files intact", prompted && Preview(pathB, 2201) &&
                    Unbuilt() && SampleMatches(pathA, pole) && SampleMatches(pathB, pole));
                var unpinnedPasteEsc = QuickEscape(feature, build);
                yield return 5;
                Check("quick unpinned shelf also passes Escape to the native paste tool", unpinnedPasteEsc.NativeTookIt && !Pinned() && Active() &&
                    build.blueprintMode == EBlueprintMode.None && !paste.active && !game.blueprintPasteInspector.active, unpinnedPasteEsc.ToString());
                game.OpenBlueprintBrowser();
                yield return 5;
                QuickClick(QuickLibraryCard(browser, pathA), right: false, nativeSelection: true);
                yield return 1;
                QuickClick(QuickLibraryCard(browser, pathA), right: false, nativeSelection: true);
                yield return 8;
                bool nativeEntryHighlighted = Preview(pathA, 2201) && SlotHighlighted(0) && SlotHighlighted(2) && !SlotHighlighted(1) &&
                    !SlotHighlighted(3);
                build.Close();
                yield return 6;
                Check("quick using a bound blueprint from the native library highlights every matching slot and clearing removes it",
                    nativeEntryHighlighted && build.blueprintMode == EBlueprintMode.None &&
                    !SlotHighlighted(0) && !SlotHighlighted(2) && Slot(0) == a && Slot(2) == a,
                    $"entry={nativeEntryHighlighted} mode={build.blueprintMode} " +
                    $"slots={string.Join(",", Enumerable.Range(0, 5).Where(SlotHighlighted))}");
                if (browser.active) game.ShutBlueprintBrowser();
                yield return 3;
                foreach (int frames in QuickEscapeChecks(feature, shelf, game, build, selectedObject, pathB)) yield return frames;
                QuickClick(QuickNode(QuickGear));
                yield return 3;
                bool settingsBeforeChord = QuickSettingsVisible();
                DispatchQuickChord();
                yield return 3;
                Check("quick second Ctrl+O hides the shelf without changing shortcuts or opening the browser",
                    !Active() && !browser.active && Slot(0) == a && Slot(1) == b && Slot(2) == a);
                Check("quick closing the shelf with Ctrl+O also closes its settings window", settingsBeforeChord && !QuickSettingsVisible());
            }
            finally
            {
                try
                {
                    UICanvasScalerHandler.uiLayoutHeight = layout;
                    if (UIMessageBox.TopMessage() != null) UIMessageBox.CloseTopMessage();
                    if (browser.active) game.ShutBlueprintBrowser();
                    browser.openPath = browserPath;
                    if (build.blueprintMode != EBlueprintMode.None) build.Close();
                    GameMain.mainPlayer.controller.cmd = previousCmd;
                    build.blueprintClipboard = clipboard;
                    paste.blueprint = previousBlueprint;
                    paste.blueprintPath = previousPath;
                    ImportQuick(shelf, saved);
                    Move(position.x, position.y);
                    if (Pinned()) StaticCall(feature, "TogglePin");
                    if (Active()) StaticCall(feature, "Close");
                }
                finally
                {
                    QuickPrivateLibrary(request);
                    try { if (currentA != null) RemoveQuickSample(pathA, currentA); }
                    finally { if (currentB != null) RemoveQuickSample(pathB, currentB); }
                }
            }
            yield return 6;
            Check("quick sandbox UI, canvas and shelf restored; private files removed",
                !Active() && !QuickSettingsVisible() && !Pinned() && !browser.active && UIMessageBox.TopMessage() == null &&
                build.blueprintMode == EBlueprintMode.None &&
                GetStatic<Vector2>(feature, "Position") == position &&
                GetStatic<int>(typeof(UICanvasScalerHandler), "_uiLayoutHeight_config") == layout && ExportQuick(shelf).SequenceEqual(saved) &&
                !File.Exists(pathA) && !File.Exists(pathB));
            Log("quick-layout-settings: complete request=" + request);
        }
    }
}
