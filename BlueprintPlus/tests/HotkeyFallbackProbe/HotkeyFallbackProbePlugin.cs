using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BlueprintPlus.HotkeyFallbackProbe
{
    /// <summary>
    /// Standalone live probe for local hotkey fallback, hotkey guide panel and
    /// Select All unbuilt filter. Deliberately has ZERO compile-time DSPCore reference:
    /// every product and DSPCore member is reached via reflection or method lookup by name.
    /// </summary>
    [BepInPlugin("TTenYX.DSP.BlueprintPlus.HotkeyFallbackProbe", "BlueprintPlus hotkey fallback probe", "0.0.1")]
    public sealed partial class HotkeyFallbackProbePlugin : BaseUnityPlugin
    {
        private const string DspCoreGuid = "org.dspmodding.dspcore";
        private const string UxaGuid = "org.soardev.uxassist";
        private const int Seed = 62931853;

        private string _dir;
        private string _scenario;
        private string _request;
        private string _expectedSaveRoot;
        private string _expectedDocsRoot;
        private readonly StringBuilder _report = new StringBuilder();
        private int _pass, _fail;
        private bool _started, _finished;
        private float _deadline;

        private Harmony _inputHarmony;
        private Harmony _countHarmony;
        private LogCapture _logCapture;
        private readonly Dictionary<int, int> _cbCalls = new Dictionary<int, int>();
        private readonly Dictionary<MethodBase, int> _cbMethodIndex = new Dictionary<MethodBase, int>();
        private int _realTickCount;

        private readonly Dictionary<ConfigEntryBase, object> _savedBoxed = new Dictionary<ConfigEntryBase, object>();
        private readonly List<ConfigEntryBase> _savedOrder = new List<ConfigEntryBase>();
        private Type _cfgType, _coreType, _lhfType, _selectAllType, _quickType, _batchType, _rotType, _cameraType, _axisType, _mirrorType;
        private ConfigEntry<string>[] _entries;
        private bool[] _keyRegistered;
        private GameDesc _desc;

        private static readonly string[] DefaultLabels =
        {
            "J", "Ctrl+T", "Ctrl+G", "Ctrl+B", "Shift+T", "Shift+G",
            "Ctrl+Z", "Shift+Z", "F3", "Ctrl+X", "Alt+A",
            "Ctrl+H", "Alt+R", "Ctrl+O", "Shift+左键"
        };

        private static readonly string[] BindingDefaults =
        {
            "J", "Ctrl+T", "Ctrl+G", "Ctrl+B", "Shift+T", "Shift+G",
            "Ctrl+Z", "Shift+Z", "F3", "Ctrl+X", "Alt+A", "Alt+R", "Ctrl+H", "Ctrl+O"
        };

        private void Awake()
        {
            _dir = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;
            _request = Environment.GetEnvironmentVariable("BPTO_RUN_REQUEST") ?? "";
            _scenario = ReadSmallFile(Path.Combine(_dir, "scenario.txt"), "no-dspcore");
            _expectedSaveRoot = ReadSmallFile(Path.Combine(_dir, "expected-save-root.txt"), "");
            _expectedDocsRoot = ReadSmallFile(Path.Combine(_dir, "expected-docs-root.txt"), "");
            Log("awake scenario=" + _scenario + " isolated request=" + _request);
            try
            {
                _logCapture = new LogCapture();
                BepInEx.Logging.Logger.Listeners.Add(_logCapture);
            }
            catch (Exception e) { Log("log capture init warning: " + e.Message); }
        }

        private static string ReadSmallFile(string path, string fallback)
        {
            try { return File.Exists(path) ? File.ReadAllText(path).Trim() : fallback; }
            catch { return fallback; }
        }

        private void Log(string s)
        {
            string line = Time.realtimeSinceStartup.ToString("0.0", CultureInfo.InvariantCulture) + " " + s;
            _report.AppendLine(line);
            Logger.LogInfo("[HotkeyProbe] " + s);
            try { File.WriteAllText(Path.Combine(_dir, "liveprobe.log"), _report.ToString(), new UTF8Encoding(false)); } catch { }
        }

        private void Check(string name, bool ok, string detail = "")
        {
            if (ok) _pass++; else _fail++;
            Log((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " :: " + detail));
        }

        private void Safe(string name, Action body)
        {
            try { body(); Check(name, true, "no exception"); }
            catch (Exception e) { Check(name, false, e.GetType().Name + ": " + e.Message); }
        }

        private bool IsNoDspCore => _scenario == "no-dspcore" || _scenario == "no-dspcore-uxa";
        private bool HasUxa => _scenario == "no-dspcore-uxa" || _scenario == "with-dspcore";

        private void Update()
        {
            if (_finished || _started) return;
            try
            {
                _started = true;
                StartCoroutine(RunAllGuarded());
            }
            catch (Exception e)
            {
                Log("FATAL start exception: " + e);
                Finish();
            }
        }

        private IEnumerator RunAllGuarded()
        {
            _deadline = Time.realtimeSinceStartup + 210f;
            // Flatten nested coroutines onto an explicit stack: Unity's built-in nested coroutine scheduler
            // swallows sub-coroutine exceptions and never resumes the outer enumerator, which would strand
            // the probe past its deadline without running CleanupAll/Finish. Driving MoveNext here keeps
            // every sub-suite step inside our try/catch and deadline checks.
            var stack = new Stack<IEnumerator>();
            stack.Push(RunAll());
            while (stack.Count > 0)
            {
                if (Time.realtimeSinceStartup > _deadline)
                {
                    Check("suite completed within deadline", false, "deadline exceeded");
                    break;
                }
                bool moved = false;
                object current = null;
                try
                {
                    IEnumerator top = stack.Peek();
                    moved = top.MoveNext();
                    current = moved ? top.Current : null;
                }
                catch (Exception e)
                {
                    Check("suite unhandled exception", false, e.GetType().Name + ": " + e.Message + " stack=" + e.StackTrace);
                    break;
                }
                if (!moved)
                {
                    stack.Pop();
                    continue;
                }
                if (current is IEnumerator nested)
                {
                    stack.Push(nested);
                    continue;
                }
                yield return current;
            }
            try { CleanupAll(); } catch (Exception ce) { Check("cleanup after guarded loop failed", false, ce.Message); }
            Finish();
        }

        private IEnumerator RunAll()
        {
            GameSave.dontSaveToLastExit = true;
            ResolveTypes();
            InstallInputTranspilers();
            InstallCallbackCounters();

            // 1. Menu-stage gate + load-context assertions before entering any world
            float menuWaitStart = Time.realtimeSinceStartup;
            while (!TryMenuReady() && Time.realtimeSinceStartup - menuWaitStart < 60f)
                yield return null;
            for (int i = 0; i < 20; i++) yield return null;

            bool dspLoaded = Chainloader.PluginInfos.ContainsKey(DspCoreGuid);
            Check("scenario plugin environment matches expectation",
                IsNoDspCore ? !dspLoaded : dspLoaded,
                "scenario=" + _scenario + " DspCoreLoaded=" + dspLoaded + " UxaLoaded=" + Chainloader.PluginInfos.ContainsKey(UxaGuid));
            bool dspAssemblyLoaded = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "DSPCore");
            Check("DSPCore assembly load state matches scenario", IsNoDspCore ? !dspAssemblyLoaded : dspAssemblyLoaded,
                "DSPCore assembly in AppDomain=" + dspAssemblyLoaded);
            bool uxaLoaded = Chainloader.PluginInfos.ContainsKey(UxaGuid);
            Check("UXAssist presence matches scenario", HasUxa ? uxaLoaded : !uxaLoaded, "UXA loaded=" + uxaLoaded);

            int regCount = _keyRegistered.Count(v => v);
            Type rtType = ModAssembly().GetType("BlueprintPlus.Core.RuntimeState", true);
            bool worldEditsAllowed = (bool)rtType.GetProperty("WorldEditsAllowed", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null, null);
            Check("KeyRegistered array at menu matches DSPCore registration",
                IsNoDspCore ? regCount == 0 : regCount == (worldEditsAllowed ? 14 : 13),
                "registered=" + regCount + " worldEditsAllowed=" + worldEditsAllowed);
            Check("KeyRegistered length is 14", _keyRegistered.Length == 14, "len=" + _keyRegistered.Length);
            Check("menu gate blocks local gameplay hotkeys",
                !(bool)StaticCall(_lhfType, "IsGameplayInputAllowed"), "menu IsGameplayInputAllowed must be false");
            int menuUndoBefore = Calls(6);
            WithChord(KeyCode.Z, false, true, false, () => StaticCall(_lhfType, "Tick"));
            Check("menu gate blocks injected Ctrl+Z from reaching Undo callback", Calls(6) == menuUndoBefore,
                "delta=" + (Calls(6) - menuUndoBefore));

            // Verify all 14 [Hotkeys] ConfigEntry<string> bindings exist in memory (boot log lines checked by runner after exit)
            bool entriesBound = _entries != null && _entries.Length == 14 &&
                _entries.All(e => e != null && e.Definition != null && e.Definition.Section == "Hotkeys");
            Check("all 14 [Hotkeys] ConfigEntry<string> entries are bound in memory", entriesBound,
                "entriesNull=" + (_entries == null) + " count=" + (_entries != null ? _entries.Length : -1));

            // Save root containment check before starting the sandbox game
            string saveRoot = Path.GetFullPath(GameConfig.gameSaveFolder).TrimEnd('\\', '/');
            Check("game save root equals private sandbox save root",
                !string.IsNullOrEmpty(_expectedSaveRoot) && saveRoot.Equals(Path.GetFullPath(_expectedSaveRoot).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase),
                "saveRoot=" + saveRoot);
            string docsRoot = Path.GetFullPath(GameConfig.blueprintFolder).TrimEnd('\\', '/');
            string expectedDocs = Path.GetFullPath(_expectedDocsRoot).TrimEnd('\\', '/');
            Check("documents root belongs to private sandbox", docsRoot.StartsWith(expectedDocs, StringComparison.OrdinalIgnoreCase),
                "docsRoot=" + docsRoot + " expected=" + expectedDocs);

            LaunchSandbox();
            float worldStart = Time.realtimeSinceStartup;
            while (!(GameMain.isRunning && !DSPGame.IsMenuDemo && GameMain.data != null && GameMain.mainPlayer != null &&
                     GameMain.data.localLoadedPlanetFactory != null && GameMain.localPlanet != null &&
                     GameMain.localPlanet.factory != null && GameMain.localPlanet.factoryLoaded && GameMain.gameTick >= 5) &&
                   Time.realtimeSinceStartup - worldStart < 90f)
                yield return null;

            GameSave.dontSaveToLastExit = true;
            if (GameMain.isPaused) GameMain.Resume();
            Check("sandbox world loaded in factory and unpaused", GameMain.isRunning && !DSPGame.IsMenuDemo &&
                GameMain.localPlanet != null && GameMain.localPlanet.factory != null && GameMain.localPlanet.factoryLoaded && !GameMain.isPaused,
                "tick=" + GameMain.gameTick + " factoryLoaded=" + (GameMain.localPlanet != null && GameMain.localPlanet.factoryLoaded));

            // Let BlueprintPlus.Update initialize QuickBlueprintFeature._world and install UXA bridge
            for (int i = 0; i < 25; i++) yield return null;

            // Snapshot config entries once so every temporary edit is restored in CleanupAll
            SnapshotConfig();

            int tickStart = _realTickCount;
            for (int i = 0; i < 12; i++) yield return null;
            int realTicks = _realTickCount - tickStart;
            Check("plugin Update drives LocalHotkeyFallback.Tick on real frames", realTicks >= 8,
                "ticks over 12 frames=" + realTicks);

            yield return RunHotkeySuite();

            if (GameMain.isRunning && GameMain.localPlanet != null)
                yield return RunSelectAllSuite();

            // UI panel check runs even if select-all fixture partially cleaned up
            if (GameMain.isRunning && UIRoot.instance != null && UIRoot.instance.uiGame != null)
                yield return RunPanelSuite();

            CleanupAll();
        }

        private bool TryMenuReady()
        {
            UIRoot r = UIRoot.instance;
            return r != null && VFPreload.dbDone && r.uiMainMenu != null && r.uiMainMenu.active && !(GameMain.isRunning && !DSPGame.IsMenuDemo);
        }

        private void LaunchSandbox()
        {
            GameSave.dontSaveToLastExit = true;
            _desc = new GameDesc();
            _desc.SetForNewGame(UniverseGen.algoVersion, Seed, 32, 1, 1f);
            _desc.isPeaceMode = true;
            _desc.isSandboxMode = true;
            _desc.goalLevel = EGoalLevel.Off;
            Log("launching sandbox via StartGameSkipPrologue");
            DSPGame.StartGameSkipPrologue(_desc);
        }

        private void ResolveTypes()
        {
            Assembly mod = ModAssembly();
            if (mod == null) throw new Exception("BlueprintPlus assembly not loaded");
            _cfgType = ModType(mod, "BlueprintPlus.Config.ModConfig");
            _coreType = ModType(mod, "BlueprintPlus.Core.DspCoreBridge");
            _lhfType = ModType(mod, "BlueprintPlus.Core.LocalHotkeyFallback");
            _selectAllType = ModType(mod, "BlueprintPlus.Features.BlueprintSelectAllFeature");
            _quickType = ModType(mod, "BlueprintPlus.Features.QuickBlueprintFeature");
            _batchType = ModType(mod, "BlueprintPlus.Features.BlueprintBatchSettingsFeature");
            _rotType = ModType(mod, "BlueprintPlus.Features.PlantRotationFeature");
            _cameraType = ModType(mod, "BlueprintPlus.Features.CameraFeature");
            _axisType = ModType(mod, "BlueprintPlus.Features.AxisGridFeature");
            _mirrorType = ModType(mod, "BlueprintPlus.Features.MirrorFeature");

            _keyRegistered = (bool[])GetStaticField(_coreType, "KeyRegistered");
            FieldInfo entriesField = _lhfType.GetField("Entries", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            _entries = (ConfigEntry<string>[])entriesField.GetValue(null);
        }

        private void SnapshotConfig()
        {
            string[] names =
            {
                "BlueprintSelectAll", "BlueprintSelectAllIncludeUnbuilt", "PlantRotationStep", "DecorationBlueprint",
                "CameraToggle", "AxisLock", "GridControl", "MirrorBlueprints", "FactoryUndo", "DragRemove",
                "BlueprintBatchSettings", "ShowKeyHints", "CollapseKeyHints", "EnableFolding", "SizeAnchorEditing",
                "RecipeEditing", "LogisticsEditing", "BeltHintEditing", "UIEnhancements"
            };
            foreach (string name in names)
            {
                FieldInfo f = _cfgType.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (f?.GetValue(null) is ConfigEntryBase entry) SaveEntry(entry);
            }
            foreach (ConfigEntryBase entry in _entries)
                if (entry != null) SaveEntry(entry);
            SetConfigBool("BlueprintSelectAll", true);
            SetConfigBool("BlueprintSelectAllIncludeUnbuilt", true);
            SetConfigBool("PlantRotationStep", true);
            SetConfigBool("DecorationBlueprint", true);
            SetConfigBool("ShowKeyHints", true);
            SetConfigBool("CollapseKeyHints", false);
            SetConfigBool("EnableFolding", true);
        }

        private void SaveEntry(ConfigEntryBase entry)
        {
            if (entry == null || _savedBoxed.ContainsKey(entry)) return;
            _savedBoxed[entry] = entry.BoxedValue;
            _savedOrder.Add(entry);
        }

        private void CleanupAll()
        {
            try { FixtureInput.Clear(); } catch { }
            try { CloseFocusedInputFixture(); } catch { }
            try { CleanupPlant(); } catch { }
            try { CloseWindowsAndModes(); } catch { }
            try { CleanupSelectAllFixture(); } catch { }
            try
            {
                for (int i = _savedOrder.Count - 1; i >= 0; i--)
                {
                    ConfigEntryBase entry = _savedOrder[i];
                    try { entry.BoxedValue = _savedBoxed[entry]; } catch { }
                }
            }
            catch { }
            try
            {
                Type rt = FindType("BlueprintPlus.Core.RuntimeState") ?? ModAssembly().GetType("BlueprintPlus.Core.RuntimeState", false);
                if (rt != null) StaticCall(rt, "MarkSettingsChanged");
                Type enh = ModAssembly().GetType("BlueprintPlus.UI.InspectorEnhancer", false);
                if (enh != null) StaticCall(enh, "OnSettingsChanged");
            }
            catch { }
            try { if (_inputHarmony != null) _inputHarmony.UnpatchSelf(); } catch { }
            try { if (_countHarmony != null) _countHarmony.UnpatchSelf(); } catch { }
            GameSave.dontSaveToLastExit = true;
        }

        private void CloseWindowsAndModes()
        {
            try { UIMessageBox.CloseAllMessage(); } catch { }
            try { StaticCall(_quickType, "Shutdown"); } catch { }
            try { StaticCall(_batchType, "Shutdown"); } catch { }
            try
            {
                var build = GameMain.mainPlayer?.controller?.actionBuild;
                if (build != null)
                {
                    build.blueprintCopyTool?.ClearSelection();
                    if (build.blueprintCopyTool != null && build.blueprintCopyTool.active) build.blueprintCopyTool._Close();
                    build.blueprintMode = EBlueprintMode.None;
                }
            }
            catch { }
            try
            {
                UIGame game = UIRoot.instance != null ? UIRoot.instance.uiGame : null;
                if (game != null)
                {
                    if (game.blueprintBrowser != null)
                    {
                        if (game.blueprintBrowser.inspector != null) game.blueprintBrowser.inspector._Close();
                        game.ShutBlueprintBrowser();
                    }
                }
            }
            catch { }
        }

        private void Finish()
        {
            if (_finished) return;
            _finished = true;
            try { FixtureInput.Clear(); } catch { }
            try { if (_inputHarmony != null) _inputHarmony.UnpatchSelf(); } catch { }
            try { if (_countHarmony != null) _countHarmony.UnpatchSelf(); } catch { }
            if (_logCapture != null)
            {
                int errCount = _logCapture.ModErrors.Count;
                Check("no unexpected Error/Fatal logs from BlueprintPlus plugin",
                    errCount == 0, errCount == 0 ? "errors=0" : string.Join(" | ", _logCapture.ModErrors.Take(3)));
                int rotWarns = _logCapture.ModWarnings.Count(m => m.Contains("PlantRotationFeature failed") || m.Contains("Local hotkey fallback tick failed") || m.Contains("Local hotkey callback"));
                Check("no hotkey/plant-rotation runtime failure warnings", rotWarns == 0, "badWarnings=" + rotWarns);
                try { BepInEx.Logging.Logger.Listeners.Remove(_logCapture); _logCapture.Dispose(); } catch { }
            }
            Log("probe final state: saves must remain untouched; private cfg never saved");
            Log("PROBE_SUMMARY pass=" + _pass + " fail=" + _fail);
            try { File.WriteAllText(Path.Combine(_dir, "probe-done.txt"), "pass=" + _pass + " fail=" + _fail + "\n", new UTF8Encoding(false)); } catch { }
            GameSave.dontSaveToLastExit = true;
            Application.Quit();
        }

        // ---------- Config helpers ----------

        private ConfigEntryBase Entry(string fieldName)
        {
            FieldInfo f = _cfgType.GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (f == null) throw new MissingFieldException(_cfgType.FullName, fieldName);
            ConfigEntryBase entry = f.GetValue(null) as ConfigEntryBase;
            if (entry != null) SaveEntry(entry);
            return entry;
        }

        private bool ConfigBool(string fieldName) => (bool)Entry(fieldName).BoxedValue;
        private void SetConfigBool(string fieldName, bool value)
        {
            ConfigEntryBase entry = Entry(fieldName);
            if ((bool)entry.BoxedValue != value) entry.BoxedValue = value;
        }

        private void SetHotkey(int index, string raw)
        {
            if (_entries[index].Value != raw) _entries[index].Value = raw;
        }

        private string HotkeyValue(int index) => _entries[index].Value;

        // ---------- Reflection & log helpers ----------

        private static string ReadLogFileSafe(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8, true))
                    return sr.ReadToEnd();
            }
            catch { return ""; }
        }

        private int CountInLog(string needle)
        {
            if (_logCapture == null || string.IsNullOrEmpty(needle)) return 0;
            lock (_logCapture.AllMessages)
                return _logCapture.AllMessages.Count(m => m != null && m.Contains(needle));
        }

        private sealed class LogCapture : ILogListener
        {
            public readonly List<string> ModWarnings = new List<string>();
            public readonly List<string> ModErrors = new List<string>();
            public readonly List<string> AllMessages = new List<string>();
            private bool _disposed;

            public void LogEvent(object sender, LogEventArgs eventArgs)
            {
                if (_disposed || eventArgs == null) return;
                string src = eventArgs.Source != null ? eventArgs.Source.SourceName : "";
                string msg = eventArgs.Data != null ? eventArgs.Data.ToString() : "";
                if (src.IndexOf("BlueprintPlus", StringComparison.Ordinal) >= 0 || msg.IndexOf("Hotkeys", StringComparison.Ordinal) >= 0)
                {
                    lock (AllMessages)
                    {
                        AllMessages.Add(eventArgs.Level + "|" + src + "|" + msg);
                        if ((eventArgs.Level & LogLevel.Warning) != 0) ModWarnings.Add(msg);
                        if ((eventArgs.Level & (LogLevel.Error | LogLevel.Fatal)) != 0 && src.IndexOf("BlueprintPlus", StringComparison.Ordinal) >= 0) ModErrors.Add(msg);
                    }
                }
            }

            public int CountWarning(string needle)
            {
                lock (AllMessages) return ModWarnings.Count(m => m.Contains(needle));
            }

            public int CountMessage(string needle)
            {
                lock (AllMessages) return AllMessages.Count(m => m.Contains(needle));
            }

            public void Dispose() { _disposed = true; }
        }

        // ---------- Fixture input & Harmony plumbing ----------

        public static class FixtureInput
        {
            public static bool Active;
            public static readonly HashSet<KeyCode> DownSet = new HashSet<KeyCode>();
            public static readonly HashSet<KeyCode> HeldSet = new HashSet<KeyCode>();

            public static void Clear() { Active = false; DownSet.Clear(); HeldSet.Clear(); }
            public static bool Down(KeyCode key) => Active ? DownSet.Contains(key) : Input.GetKeyDown(key);
            public static bool Held(KeyCode key) => Active ? HeldSet.Contains(key) : Input.GetKey(key);

            public static void SetChord(KeyCode main, bool shift, bool ctrl, bool alt, bool down = true, bool held = true)
            {
                DownSet.Clear();
                HeldSet.Clear();
                Active = true;
                if (shift) { HeldSet.Add(KeyCode.LeftShift); HeldSet.Add(KeyCode.RightShift); }
                if (ctrl) { HeldSet.Add(KeyCode.LeftControl); HeldSet.Add(KeyCode.RightControl); }
                if (alt) { HeldSet.Add(KeyCode.LeftAlt); HeldSet.Add(KeyCode.RightAlt); }
                if (held) HeldSet.Add(main);
                if (down) DownSet.Add(main);
            }
        }

        public static IEnumerable<CodeInstruction> ReplaceInputWithFixture(IEnumerable<CodeInstruction> instructions)
        {
            var held = AccessTools.Method(typeof(Input), nameof(Input.GetKey), new[] { typeof(KeyCode) });
            var down = AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) });
            var getHeld = AccessTools.Method(typeof(FixtureInput), nameof(FixtureInput.Held));
            var getDown = AccessTools.Method(typeof(FixtureInput), nameof(FixtureInput.Down));
            var code = instructions.ToList();
            int replaced = 0;
            foreach (var instruction in code)
            {
                if (instruction.Calls(held)) instruction.operand = getHeld;
                else if (instruction.Calls(down)) instruction.operand = getDown;
                else continue;
                replaced++;
            }
            if (replaced == 0) throw new InvalidOperationException("fixture transpiler located no Unity Input call");
            return code;
        }

        private void InstallInputTranspilers()
        {
            _inputHarmony = new Harmony("TTenYX.DSP.BlueprintPlus.HotkeyFallbackProbe.Input");
            var transpiler = new HarmonyMethod(typeof(HotkeyFallbackProbePlugin), nameof(ReplaceInputWithFixture));
            string[] targets = { "CurrentModifierMask", "QueryKeyDown", "TryPollLocalPlantRotation" };
            foreach (string name in targets)
            {
                MethodInfo m = _lhfType.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) throw new MissingMethodException(_lhfType.FullName, name);
                _inputHarmony.Patch(m, transpiler: transpiler);
            }

            Assembly coreAsm = FindAssembly("DSPCore");
            if (coreAsm != null)
            {
                Type keyRuntime = coreAsm.GetType("DSPCore.KeyBindRuntime", false);
                if (keyRuntime != null)
                {
                    foreach (string name in new[] { "CurrentModifiers", "IsTriggered" })
                    {
                        MethodInfo m = keyRuntime.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                        if (m != null) _inputHarmony.Patch(m, transpiler: transpiler);
                    }
                }
            }
        }

        public static void OnCountedCallback(MethodBase __originalMethod)
        {
            HotkeyFallbackProbePlugin self = Instance;
            if (self == null || __originalMethod == null) return;
            if (self._cbMethodIndex.TryGetValue(__originalMethod, out int idx))
            {
                self._cbCalls.TryGetValue(idx, out int c);
                self._cbCalls[idx] = c + 1;
            }
        }

        public static void OnLocalTickPostfix() { if (Instance != null) Instance._realTickCount++; }

        private static readonly (string typeName, string methodName)[] CountedCallbacks =
        {
            ("BlueprintPlus.Features.CameraFeature", "Toggle"),
            ("BlueprintPlus.Features.AxisGridFeature", "ToggleLongitude"),
            ("BlueprintPlus.Features.AxisGridFeature", "ToggleLatitude"),
            ("BlueprintPlus.Features.AxisGridFeature", "ToggleGridOffset"),
            ("BlueprintPlus.Features.MirrorFeature", "ToggleLongitude"),
            ("BlueprintPlus.Features.MirrorFeature", "ToggleLatitude"),
            ("BlueprintPlus.Features.UndoRedoFeature", "Undo"),
            ("BlueprintPlus.Features.UndoRedoFeature", "Redo"),
            ("BlueprintPlus.Features.DragRemoveFeature", "Toggle"),
            ("BlueprintPlus.Features.BlueprintSelectionDismantleFeature", "Trigger"),
            ("BlueprintPlus.Features.BlueprintSelectAllFeature", "Trigger"),
            ("", ""),
            ("BlueprintPlus.Features.BlueprintBatchSettingsFeature", "Trigger"),
            ("BlueprintPlus.Features.QuickBlueprintFeature", "Toggle"),
        };

        private void InstallCallbackCounters()
        {
            _countHarmony = new Harmony("TTenYX.DSP.BlueprintPlus.HotkeyFallbackProbe.Counts");
            Assembly mod = ModAssembly();
            var postfix = new HarmonyMethod(typeof(HotkeyFallbackProbePlugin), nameof(OnCountedCallback));
            for (int i = 0; i < CountedCallbacks.Length; i++)
            {
                _cbCalls[i] = 0;
                if (i == 11) continue;
                Type t = mod.GetType(CountedCallbacks[i].typeName, true);
                MethodInfo m = t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(x => x.Name == CountedCallbacks[i].methodName && x.GetParameters().Length == 0);
                if (m == null) throw new MissingMethodException(t.FullName, CountedCallbacks[i].methodName);
                _cbMethodIndex[m] = i;
                _countHarmony.Patch(m, postfix: postfix);
            }
            _countHarmony.Patch(_lhfType.GetMethod("Tick", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic),
                postfix: new HarmonyMethod(typeof(HotkeyFallbackProbePlugin), nameof(OnLocalTickPostfix)));
        }

        private int Calls(int index) => _cbCalls.TryGetValue(index, out int c) ? c : 0;

        private void WithChord(KeyCode main, bool shift, bool ctrl, bool alt, Action action)
        {
            try
            {
                FixtureInput.SetChord(main, shift, ctrl, alt);
                action();
            }
            finally { FixtureInput.Clear(); }
        }

        private void FireLocalTickOnce(KeyCode main, bool shift, bool ctrl, bool alt)
        {
            WithChord(main, shift, ctrl, alt, () => StaticCall(_lhfType, "Tick"));
        }

        private static HotkeyFallbackProbePlugin Instance => BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("TTenYX.DSP.BlueprintPlus.HotkeyFallbackProbe", out var info)
            ? info.Instance as HotkeyFallbackProbePlugin : null;

        private static Assembly ModAssembly() => FindAssembly("BlueprintPlus");

        private static Assembly FindAssembly(string simpleName)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == simpleName) return a;
            return null;
        }

        private static Type FindType(string fullName)
        {
            Assembly own = ModAssembly();
            Type t = own != null ? own.GetType(fullName, false) : null;
            if (t != null) return t;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { t = a.GetType(fullName, false); } catch { continue; }
                if (t != null) return t;
            }
            return null;
        }

        private static Type ModType(Assembly a, string name)
        {
            Type t = a.GetType(name, false);
            if (t == null) throw new Exception("type missing: " + name + " in " + a.GetName().Name);
            return t;
        }

        private static object GetStaticField(Type t, string name)
        {
            FieldInfo f = t.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (f != null) return f.GetValue(null);
            PropertyInfo p = t.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (p != null) return p.GetValue(null, null);
            throw new MissingFieldException(t.FullName, name);
        }

        private static void SetStaticField(Type t, string name, object value)
        {
            FieldInfo f = t.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (f != null) { f.SetValue(null, value); return; }
            PropertyInfo p = t.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (p != null) { p.SetValue(null, value, null); return; }
            throw new MissingFieldException(t.FullName, name);
        }

        private static object GetInstanceField(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(o);
            }
            throw new MissingFieldException(o.GetType().FullName, name);
        }

        private static void SetInstanceField(object o, string name, object value)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) { f.SetValue(o, value); return; }
            }
            throw new MissingFieldException(o.GetType().FullName, name);
        }

        private static object StaticCall(Type t, string name, params object[] args)
        {
            foreach (MethodInfo m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != name || m.GetParameters().Length != args.Length) continue;
                try { return m.Invoke(null, args); }
                catch (ArgumentException) { continue; }
                catch (TargetInvocationException e) { throw new Exception(t.Name + "." + name + " threw " + e.InnerException, e.InnerException); }
            }
            throw new MissingMethodException(t.FullName, name);
        }

        private static float YawFromRot(Vector3 pos, Quaternion rot)
        {
            Vector3 fwd = rot * Vector3.forward;
            Vector3 north = Vector3.Cross(Vector3.up, pos.normalized);
            if (north.sqrMagnitude < 1e-6f) north = Vector3.right;
            north.Normalize();
            Vector3 east = Vector3.Cross(pos.normalized, north).normalized;
            float e = Vector3.Dot(fwd, east);
            float n = Vector3.Dot(fwd, north);
            return Mathf.Repeat(Mathf.Atan2(e, n) * Mathf.Rad2Deg, 360f);
        }

        private static bool CloseAngle(float a, float b) => Mathf.Abs(Mathf.DeltaAngle(a, b)) < 1.5f;
    }
}
