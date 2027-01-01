using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace BlueprintPlus.LiveProbe
{
    [BepInPlugin("TTenYX.DSP.BlueprintPlus.LiveProbe", "BlueprintPlus live probe", "0.0.1")]
    public sealed partial class LiveProbePlugin : BaseUnityPlugin
    {
        private const int Seed = 62931853;
        private int _stage;
        private int _frames;
        private int _lastStage = -1;
        private float _stageStart;
        private bool _cheatImmediateOriginal;
        private bool _cheatImmediateTouched;
        private int _menuWaited;
        private float _deadline;
        private string _dir;
        private GameDesc _desc;
        private readonly StringBuilder _report = new StringBuilder();
        private int _pass, _fail;
        private bool _finished;
        private bool _awaitBuilding;
        private Vector3 _buildingAnchor;
        private int _buildingBaseline;
        private List<int> _buildingIds = new List<int>();
        private bool _awaitRedo;
        private int _hotBaseline;
        private int _hotSacrificeId;
        private List<object> _buildingVegSnaps = new List<object>();
        private int _mixedUndoBefore;
        private int _mixedRedoBefore;
        private string _mixedWireText = "";
        private int[] _mixedFixtureIds = new int[0];
        private int _mixedPasteLiveBefore;
        private int _mixedPasteLiveAfter;
        private int _mixedPasteTotalBefore;
        private int _mixedPasteBuildingEntries;
        private int[] _mixedDecorProtos = new int[0];
        private int[] _mixedPasteIds = new int[0];
        private int _mixedUndoStackBeforeUndo;
        private int _mixedRedoStackBeforeUndo;
        private int _mixedUndoStackBeforeRedo;
        private int _mixedRedoStackBeforeRedo;
        private bool _mixedUndoTriggered;
        private bool _mixedUndoVerified;
        private bool _mixedRedoVerified;
        private int[] _mixedRedoIds = new int[0];
        private int _mixedWitnessId;
        private int _mixedWitnessProto;
        private int _mixedSecondUndoBefore;
        private int _mixedSecondRedoBefore;
        private int _mixedSecondUndoStackBeforeRedo;
        private int _mixedSecondRedoStackBeforeRedo;
        private int _hotPasteEntities;
        private int _hotPastePrebuilds;
        private int _hotPasteLive;
        private int _hotPasteUndo;
        private int _hotPasteRedo;
        private int[] _hotPasteCaptured = new int[0];
        private bool _hotPastePreviewVerified;
        private bool _hotPasteNoSideEffects;
        private int _forceLiveBefore, _forceUndoBefore, _forceRedoBefore, _forceBeltBefore, _forceStorageBefore;
        private int[] _forcePlantedIds = new int[0];
        private int[] _forcePlantedEntries = new int[0];
        private bool _forcePreviewVerified;
        private bool _forcePasteVerified;
        private int _forceUndoAfterPaste, _forceRedoAfterPaste;
        private int _forceUndoBeforeUndo, _forceRedoBeforeUndo;
        private bool _forceUndoVerified;
        private int _forceUndoBeforeRedo, _forceRedoBeforeRedo;
        private int[] _forceRedoIds = new int[0];
        private bool _forceRedoVerified;
        private int _forceUndoBeforeSecondUndo, _forceRedoBeforeSecondUndo;
        private bool _forceSecondUndoVerified;
        private int _forceOffLiveBefore, _forceOffUndoBefore, _forceOffRedoBefore;
        private int _forceOffBeltBefore, _forceOffStorageBefore, _forceOffProto1099Before;
        private bool _forceOffPreviewVerified;
        private bool _forceOffNoSideEffects;
        private bool _forceOffRestored;
        private UIBlueprintInspector _inspectorUi;
        private UIButton _inspectorTip;
        private bool _inspectorTipBefore;
        private UIButton _inspectorLongTip;
        private UIButton _inspectorRightTip;
        private string _inspectorLongTitle = "";
        private string _inspectorLongBody = "";
        private string _inspectorRightTitle = "";
        private string _inspectorRightBody = "";
        private bool _inspectorRightBefore;

        private void Awake()
        {
            _dir = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;
            Log("awake dir=" + _dir);
            string request = Environment.GetEnvironmentVariable("BPTO_RUN_REQUEST");
            if (!string.IsNullOrEmpty(request)) Log("isolated request=" + request);
        }

        private void Log(string s)
        {
            string line = Time.realtimeSinceStartup.ToString("0.0") + " " + s;
            _report.AppendLine(line);
            Logger.LogInfo("[LiveProbe] " + s);
            try { File.WriteAllText(Path.Combine(_dir, "liveprobe.log"), _report.ToString(), new UTF8Encoding(false)); } catch { }
        }

        private void Check(string name, bool ok, string detail = "")
        {
            if (ok) _pass++; else _fail++;
            Log((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " :: " + detail));
        }

        private void Update()
        {
            try
            {
                if (_finished) return;
                if (_stage != _lastStage) { _lastStage = _stage; _stageStart = Time.realtimeSinceStartup; }
                if (_deadline > 0f && Time.realtimeSinceStartup > _deadline)
                {
                    Log("TIMEOUT stage=" + _stage);
                    Finish();
                    return;
                }
                switch (_stage)
                {
                    case 0:
                        if (!TryMenuReady()) return;
                        if (++_menuWaited < 20) return;
                        Log("menu ready");
                        UIMessageBox top = UIMessageBox.TopMessage();
                        if (top != null)
                        {
                            string mt = top.m_TitleText != null ? top.m_TitleText.text : "";
                            string mb = top.m_MessageText != null ? top.m_MessageText.text : "";
                            Log("MENU_NOTICE title=[" + mt + "] body=[" + mb.Replace("\n", "\\n") + "]");
                            _stage = 90; _frames = 0; return;
                        }
                        Log("MENU_NOTICE none");
                        LaunchSandbox();
                        break;
                    case 90:
                        if (++_frames < 20 || Time.realtimeSinceStartup - _stageStart < 20 / 30f) return;
                        UIMessageBox.CloseAllMessage();
                        LaunchSandbox();
                        break;
                    case 1:
                        GameSave.dontSaveToLastExit = true;
                        if (!GameMain.isRunning || DSPGame.IsMenuDemo || GameMain.data == null || GameMain.mainPlayer == null ||
                            GameMain.data.localLoadedPlanetFactory == null || GameMain.gameTick < 2) return;
                        Log("sandbox ready tick=" + GameMain.gameTick + " planet=" + (GameMain.localPlanet != null ? GameMain.localPlanet.displayName : "null"));
                        _stage = 2; _frames = 0;
                        break;
                    case 2:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 20 || Time.realtimeSinceStartup - _stageStart < 20 / 30f) return;
                        RunSelectAllInputChecks();
                        RunCore();
                        if (_awaitBuilding) { _stage = 3; _frames = 0; return; }
                        Finish();
                        break;
                    case 3:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 90 || Time.realtimeSinceStartup - _stageStart < 90 / 30f) return;
                        if (CountProto(GameMain.localPlanet.factory, 2003, true, false) == 0)
                        {
                            if (Time.realtimeSinceStartup - _stageStart < 2.5f) return;
                            int forced = ForceFinishPrebuilds(GameMain.localPlanet.factory, 2003);
                            Log("building wait: forced finish prebuilds=" + forced);
                            if (forced > 0) return;
                        }
                        RunBuildingCheck();
                        if (_awaitRedo) { _stage = 4; _frames = 0; return; }
                        Finish();
                        break;
                    case 4:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 120 || Time.realtimeSinceStartup - _stageStart < 120 / 30f) return;
                        RunBuildingRedo();
                        _stage = 5; _frames = 0;
                        break;
                    case 5:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 5 || Time.realtimeSinceStartup - _stageStart < 5 / 30f) return;
                        RunHotToggleDisable();
                        _stage = 6; _frames = 0;
                        break;
                    case 6:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 5 || Time.realtimeSinceStartup - _stageStart < 5 / 30f) return;
                        RunHotToggleDisabledChecks();
                        _stage = 7; _frames = 0;
                        break;
                    case 7:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 5 || Time.realtimeSinceStartup - _stageStart < 5 / 30f) return;
                        RunHotToggleReenabledChecks();
                        BeginMixedCopyFixture();
                        _stage = 8; _frames = 0;
                        break;
                    case 8:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 120 || Time.realtimeSinceStartup - _stageStart < 120 / 30f) return;
                        // The legacy mixed-copy fixture asserts the old building-area-only
                        // exclusion of one decoration. Keep it deterministic under the new
                        // default-on option, then restore the default before paste tests.
                        SetVegeBoundsConfig(ModType(ModAssembly(), "BlueprintPlus.Config.ModConfig"), false);
                        RunMixedCopyChecks();
                        bool beganMixedPaste = BeginMixedPasteFixture();
                        SetVegeBoundsConfig(ModType(ModAssembly(), "BlueprintPlus.Config.ModConfig"), true);
                        if (beganMixedPaste) { _stage = 9; _frames = 0; return; }
                        Finish();
                        break;
                    case 9:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 60 || Time.realtimeSinceStartup - _stageStart < 60 / 30f) return;
                        RunMixedPasteChecks();
                        if (_mixedUndoTriggered) { _stage = 10; _frames = 0; return; }
                        Finish();
                        break;
                    case 10:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 20 || Time.realtimeSinceStartup - _stageStart < 20 / 30f) return;
                        RunMixedUndoChecks();
                        if (_mixedUndoVerified) { BeginMixedRedo(); _stage = 11; _frames = 0; return; }
                        Finish();
                        break;
                    case 11:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 60 || Time.realtimeSinceStartup - _stageStart < 60 / 30f) return;
                        RunMixedRedoChecks();
                        if (_mixedRedoVerified && BeginMixedSecondUndo()) { _stage = 12; _frames = 0; return; }
                        Finish();
                        break;
                    case 12:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 20 || Time.realtimeSinceStartup - _stageStart < 20 / 30f) return;
                        if (RunMixedSecondUndoChecks()) { BeginMixedSecondRedo(); _stage = 13; _frames = 0; return; }
                        Finish();
                        break;
                    case 13:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 60 || Time.realtimeSinceStartup - _stageStart < 60 / 30f) return;
                        RunMixedSecondRedoChecks();
                        BeginHotDisableForMixedPreview();
                        _stage = 14; _frames = 0;
                        break;
                    case 14:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 5 || Time.realtimeSinceStartup - _stageStart < 5 / 30f) return;
                        RunHotDisabledMixedPreviewChecks();
                        _stage = 15; _frames = 0;
                        break;
                    case 15:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 5 || Time.realtimeSinceStartup - _stageStart < 5 / 30f) return;
                        RunHotReenabledMixedStateChecks();
                        RunEnabledBlockedMixedChecks();
                        if (BeginEnabledForcePaste()) { _stage = 16; _frames = 0; return; }
                        Finish();
                        break;
                    case 16:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 20 || Time.realtimeSinceStartup - _stageStart < 20 / 30f) return;
                        RunEnabledForcePasteChecks();
                        BeginEnabledForceUndo();
                        _stage = 17; _frames = 0;
                        break;
                    case 17:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 20 || Time.realtimeSinceStartup - _stageStart < 20 / 30f) return;
                        if (RunEnabledForceUndoChecks())
                        {
                            BeginEnabledForceRedo();
                            _stage = 18; _frames = 0;
                            return;
                        }
                        Finish();
                        break;
                    case 18:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 60 || Time.realtimeSinceStartup - _stageStart < 60 / 30f) return;
                        if (RunEnabledForceRedoChecks())
                        {
                            BeginEnabledForceSecondUndo();
                            _stage = 19; _frames = 0;
                            return;
                        }
                        Finish();
                        break;
                    case 19:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 20 || Time.realtimeSinceStartup - _stageStart < 20 / 30f) return;
                        RunEnabledForceSecondUndoChecks();
                        BeginHotDisableForMixedPreview();
                        _stage = 20; _frames = 0;
                        break;
                    case 20:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 5 || Time.realtimeSinceStartup - _stageStart < 5 / 30f) return;
                        try { RunDisabledForcePasteChecks(); }
                        finally { SetDecorationConfig(ModType(ModAssembly(), "BlueprintPlus.Config.ModConfig"), true); }
                        _stage = 21; _frames = 0;
                        break;
                    case 21:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 5 || Time.realtimeSinceStartup - _stageStart < 5 / 30f) return;
                        RunForceFinalReenabledChecks();
                        SetVegeBoundsConfig(ModType(ModAssembly(), "BlueprintPlus.Config.ModConfig"), true);
                        RunAreaExpansionChecks();
                        RunInspectorUiChecks();
                        _stage = 22; _frames = 0;
                        break;
                    case 22:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 40 || Time.realtimeSinceStartup - _stageStart < 40 / 30f) return;
                        RunInspectorHoverChecks();
                        _stage = 23; _frames = 0;
                        break;
                    case 23:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 40 || Time.realtimeSinceStartup - _stageStart < 40 / 30f) return;
                        RunInspectorRightmostHoverChecks();
                        _stage = 24; _frames = 0;
                        break;
                    case 24:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 10 || Time.realtimeSinceStartup - _stageStart < 10 / 30f) return;
                        // Run the new-feature checks while the belt fixture is still
                        // alive, so Alt+A is verified with a real building as well as
                        // all natural vegetation. These checks do not delete anything.
                        RunNewFeatureChecks();
                        RunDismantleVegetationChecks();
                        _stage = 25; _frames = 0;
                        break;
                    case 25:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 5 || Time.realtimeSinceStartup - _stageStart < 5 / 30f) return;
                        RunBuildProtectionChecks();
                        string replayPath = Path.Combine(_dir, "sample-replay.txt");
                        if (File.Exists(replayPath))
                        {
                            RunRecordedMixedBlueprint(replayPath);
                            RunReusedDecorationSlotCheck();
                        }
                        RunBatchSettingsChecks();
                        if (_batchShotTool != null) { _stage = 26; _frames = 0; return; }
                        Finish();
                        break;
                    case 26:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 20) return;
                        CheckRenderedBatchWindow();
                        ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "batch-settings-window.png"));
                        _stage = 27; _frames = 0;
                        break;
                    case 27:
                        GameSave.dontSaveToLastExit = true;
                        if (!File.Exists(Path.Combine(_dir, "batch-settings-window.png")) && ++_frames < 90) return;
                        OpenBatchProbeChoices();
                        _stage = 28; _frames = 0;
                        break;
                    case 28:
                        GameSave.dontSaveToLastExit = true;
                        if (++_frames < 8) return;
                        ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "batch-settings-choices.png"));
                        _stage = 29; _frames = 0;
                        break;
                    case 29:
                        GameSave.dontSaveToLastExit = true;
                        if (!File.Exists(Path.Combine(_dir, "batch-settings-choices.png")) && ++_frames < 90) return;
                        CloseBatchProbeWindow(_batchShotTool);
                        if (QuickRequested) { _quickChecks = QuickBlueprintChecks(); _stage = 30; _frames = 4; return; }
                        Finish();
                        break;
                    case 30:
                        GameSave.dontSaveToLastExit = true;
                        if (--_frames > 0) return;
                        if (_quickChecks.MoveNext()) { _frames = _quickChecks.Current; return; }
                        Finish();
                        break;
                }
            }
            catch (Exception e)
            {
                Log("EXCEPTION stage=" + _stage + " " + e);
                if (_stage == 30) Check("quick blueprint suite completed", false, e.Message);
                Finish();
            }
        }

        private static bool TryMenuReady()
        {
            UIRoot r = UIRoot.instance;
            return r != null && VFPreload.dbDone && r.uiMainMenu != null && r.uiMainMenu.active && !(GameMain.isRunning && !DSPGame.IsMenuDemo);
        }

        private void LaunchSandbox()
        {
            GameSave.dontSaveToLastExit = true;
            string expectedRun = Path.Combine(_dir, "expected-run.txt");
            if (File.Exists(expectedRun) && File.ReadAllText(expectedRun).Trim() != Environment.GetEnvironmentVariable("BPTO_RUN_REQUEST"))
            {
                Check("isolated run claim", false, "refusing to enter the sandbox");
                Finish();
                return;
            }
            string saveRoot = Path.GetFullPath(GameConfig.gameSaveFolder).TrimEnd('\\', '/');
            string expectedSaveRoot = Path.Combine(_dir, "expected-save-root.txt");
            Log("game save root: " + saveRoot);
            if (!File.Exists(expectedSaveRoot) ||
                !saveRoot.Equals(File.ReadAllText(expectedSaveRoot).Trim(), StringComparison.OrdinalIgnoreCase))
            {
                Check("game save root matches runner inventory", false, "refusing to enter the sandbox");
                Finish();
                return;
            }
            _desc = new GameDesc();
            _desc.SetForNewGame(UniverseGen.algoVersion, Seed, 32, 1, 1f);
            _desc.isPeaceMode = true;
            _desc.isSandboxMode = true;
            _desc.goalLevel = EGoalLevel.Off;
            _deadline = Time.realtimeSinceStartup + 180f;
            _stage = 1;
            DSPGame.StartGameSkipPrologue(_desc);
        }

        private void SetCheatImmediate(bool enabled)
        {
            try
            {
                Type fp = null;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    fp = asm.GetType("CheatEnabler.Patches.Factory.FactoryPatch", false);
                    if (fp != null) break;
                }
                if (fp == null) { Log("CheatEnabler FactoryPatch not found; instant-build fixture unavailable"); return; }
                FieldInfo f = fp.GetField("ImmediateEnabled", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (f == null) { Log("CheatEnabler ImmediateEnabled field not found"); return; }
                object entry = f.GetValue(null);
                PropertyInfo p = entry.GetType().GetProperty("Value");
                bool current = (bool)p.GetValue(entry, null);
                if (!_cheatImmediateTouched) { _cheatImmediateOriginal = current; _cheatImmediateTouched = true; }
                if (current != enabled) p.SetValue(entry, enabled, null);
                Log("CheatEnabler ImmediateBuild fixture set: " + current + "->" + enabled + " (in-memory)");
            }
            catch (Exception e) { Log("SetCheatImmediate failed: " + e.Message); }
        }

        private void Finish()
        {
            if (_finished) return;
            _finished = true;
            GameSave.dontSaveToLastExit = true;
            // Dispose advances the private fixture's finally blocks even on a deadline or exception.
            try { _quickChecks?.Dispose(); }
            catch (Exception ex) { Check("quick blueprint cleanup", false, ex.Message); }
            Log("PROBE_SUMMARY pass=" + _pass + " fail=" + _fail);
            try { File.WriteAllText(Path.Combine(_dir, "probe-done.txt"), "pass=" + _pass + " fail=" + _fail + "\n", new UTF8Encoding(false)); } catch { }
            if (_cheatImmediateTouched)
            {
                try { SetCheatImmediate(_cheatImmediateOriginal); } catch { }
            }
            Application.Quit();
        }

        private static Assembly ModAssembly()
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "BlueprintPlus") return a;
            return null;
        }

        private static Type ModType(Assembly a, string name)
        {
            Type t = a.GetType(name, false);
            if (t == null) throw new Exception("mod type missing: " + name);
            return t;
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

        private static T GetStatic<T>(Type t, string name)
        {
            FieldInfo f = t.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (f != null) return (T)f.GetValue(null);
            PropertyInfo p = t.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (p != null) return (T)p.GetValue(null, null);
            throw new MissingMemberException(t.FullName, name);
        }

        private static T FieldOf<T>(object o, string name)
        {
            FieldInfo f = o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f == null) throw new MissingFieldException(o.GetType().FullName, name);
            return (T)f.GetValue(o);
        }

        private static float Dist(Vector3 a, Vector3 b) => (a - b).magnitude;

        private static bool Close(float a, float b, float eps = 1e-4f) => Math.Abs(a - b) <= eps;

        private void RunCore()
        {
            SetCheatImmediate(true);
            Assembly mod = ModAssembly();
            Check("mod assembly loaded", mod != null);
            if (mod == null) return;
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type patches = ModType(mod, "BlueprintPlus.Decoration.DecorationPatches");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type snapType = ModType(mod, "BlueprintPlus.Decoration.DecorationVegetationSnapshot");

            bool active = GetStatic<bool>(rt, "Active");
            int installed = GetStatic<int>(patches, "InstalledCount");
            bool standalone = GetStatic<bool>(rt, "StandaloneDetected");
            bool tookOver = GetStatic<bool>(rt, "StandaloneTakenOver");
            object cfgEntry = cfg.GetField("DecorationBlueprint", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
            bool cfgValue = (bool)cfgEntry.GetType().GetProperty("Value").GetValue(cfgEntry, null);
            Check("decoration Active", active);
            Check("decoration patches installed", installed == 19, "installed=" + installed);
            Check("DecorationBlueprint default true", cfgValue, "config=" + cfgValue);
            Check("no standalone duplication", !standalone && !tookOver, "detected=" + standalone + " takenOver=" + tookOver);
            Check("standalone plugin not in chainloader", !BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.dspmod.decorationblueprint"));

            PlanetFactory factory = GameMain.localPlanet.factory;
            int cursor = factory.vegeCursor;
            int live = 0, copyable = 0;
            var ids = new List<int>();
            for (int id = 1; id < Math.Min(cursor, factory.vegePool.Length); id++)
            {
                if (factory.vegePool[id].id != id) continue;
                live++;
                if ((bool)StaticCall(rt, "IsCopyableVegetation", factory.vegePool[id])) { copyable++; if (ids.Count < 32) ids.Add(id); }
            }
            Log("vege census cursor=" + cursor + " live=" + live + " copyable=" + copyable + " sampled=" + ids.Count);
            Check("sandbox has live copyable vegetation", copyable > 0 && ids.Count > 0);
            if (ids.Count == 0) return;

            foreach (string label in new[] { "belt", "pole" })
            {
                string samplePath = Path.Combine(_dir, "sample-" + label + ".txt");
                if (!File.Exists(samplePath)) { Log("sample " + label + " not copied"); continue; }
                BlueprintData sample = BlueprintData.CreateFromFile(samplePath);
                if (sample == null || !sample.isValid) { Log("sample " + label + " invalid"); continue; }
                string parts = "";
                if (sample.buildings != null) foreach (BlueprintBuilding b in sample.buildings) parts += "(" + b.itemId + "/" + b.modelIndex + "/recipe" + b.recipeId + "/pos" + b.localOffset_x + "," + b.localOffset_z + ")";
                Log("sample " + label + " valid=" + sample.isValid + " buildings=" + (sample.buildings == null ? -1 : sample.buildings.Length) + " areas=" + (sample.areas == null ? -1 : sample.areas.Length) + " " + parts);
            }

            int firstId = ids[0];
            VegeData original = factory.vegePool[firstId];
            int beforeCount = CountLiveCopyable(factory, rt);
            object snap = StaticCall(rt, "TryCaptureVegetation", factory, firstId, null);
            // Invoke again with an output holder because reflection out parameters are returned in the array.
            object[] capArgs = { factory, firstId, null };
            MethodInfo cap = null;
            foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                if (m.Name == "TryCaptureVegetation" && m.GetParameters().Length == 3) { cap = m; break; }
            bool capOk = cap != null && (bool)cap.Invoke(null, capArgs);
            snap = capArgs[2];
            Check("capture live vegetation snapshot", capOk && snap != null && snap.GetType() == snapType, "id=" + firstId + " proto=" + original.protoId + " stateFlags=" + original.stateFlags);
            if (snap == null) return;
            short sProto = FieldOf<short>(snap, "ProtoId");
            short sModel = FieldOf<short>(snap, "ModelIndex");
            Vector3 sPos = FieldOf<Vector3>(snap, "Pos");
            Quaternion sRot = FieldOf<Quaternion>(snap, "Rot");
            Vector3 sScl = FieldOf<Vector3>(snap, "Scl");
            byte sFlags = FieldOf<byte>(snap, "StateFlags");
            uint sHash = FieldOf<uint>(snap, "HashBits");
            Check("snapshot matches live source", sProto == original.protoId && sModel == original.modelIndex && Dist(sPos, original.pos) < 1e-4f && sFlags == original.stateFlags);

            bool removed = (bool)StaticCall(rt, "RemoveVegetation", factory, firstId);
            bool gone = !(firstId < factory.vegeCursor && factory.vegePool[firstId].id == firstId);
            int afterRemove = CountLiveCopyable(factory, rt);
            Check("live RemoveVegetation really removes", removed && gone && afterRemove == beforeCount - 1, "removed=" + removed + " gone=" + gone + " before=" + beforeCount + " after=" + afterRemove);
            object[] restArgs = { factory, snap, null };
            MethodInfo rest = null;
            foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                if (m.Name == "RestoreVegetation" && m.GetParameters().Length == 3) { rest = m; break; }
            bool restOk = rest != null && (bool)rest.Invoke(null, restArgs);
            int newId = restArgs[2] is int ? (int)restArgs[2] : -1;
            Check("live RestoreVegetation returns a new id", restOk && newId > 0 && newId < factory.vegeCursor, "ok=" + restOk + " oldId=" + firstId + " newId=" + newId);
            if (newId <= 0 || newId >= factory.vegePool.Length) return;
            VegeData re = factory.vegePool[newId];
            int afterRestore = CountLiveCopyable(factory, rt);
            Check("restored instance is live with identical identity", afterRestore == beforeCount && re.id == newId && re.protoId == sProto && re.modelIndex == sModel,
                "count=" + afterRestore + " oldId=" + firstId + " newId=" + newId + " proto=" + re.protoId + " model=" + re.modelIndex);
            Check("pose/scale/state/hash preserved", Dist(re.pos, sPos) < 1e-4f && Quaternion.Dot(re.rot, sRot) > 1f - 1e-5f && Dist(re.scl, sScl) < 1e-4f && re.stateFlags == sFlags && re.hash.bits == sHash,
                "dpos=" + Dist(re.pos, sPos).ToString("E2") + " dot=" + Quaternion.Dot(re.rot, sRot).ToString("F6") + " dscl=" + Dist(re.scl, sScl).ToString("E2") + " flags=" + re.stateFlags + "/" + sFlags + " hash=" + re.hash.bits + "/" + sHash);
            Check("restored model and collider ids valid", re.modelId > 0 && re.colliderId > 0, "modelId=" + re.modelId + " colliderId=" + re.colliderId);

            // Second lifecycle: delete the restored instance, put it back once more.
            bool rem2 = (bool)StaticCall(rt, "RemoveVegetation", factory, newId);
            int midCount = CountLiveCopyable(factory, rt);
            object[] rest2Args = { factory, snap, null };
            bool rest2 = rest != null && (bool)rest.Invoke(null, rest2Args);
            int id2 = rest2Args[2] is int ? (int)rest2Args[2] : -1;
            int finalCount = CountLiveCopyable(factory, rt);
            bool live2 = id2 > 0 && id2 < factory.vegeCursor && factory.vegePool[id2].id == id2 && factory.vegePool[id2].protoId == sProto && Dist(factory.vegePool[id2].pos, sPos) < 1e-4f;
            Check("second remove/restore cycle", rem2 && midCount == beforeCount - 1 && rest2 && live2 && finalCount == beforeCount,
                "removed=" + rem2 + " mid=" + midCount + " restored=" + rest2 + " id=" + id2 + " final=" + finalCount);

            // Actual copy-tool hooks: DecorationCopySession is seeded through GetSession, then the game's own
            // GenerateGratBox / GenerateBlueprintData run with the installed Harmony prefixes.
            BuildTool_BlueprintCopy copy = GameMain.mainPlayer.controller.actionBuild.blueprintCopyTool;
            Type utils = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils");
            StaticCall(utils, "InitTool", copy);
            GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.Copy;
            copy._Open();
            Check("copy tool opens as active copy mode", copy.active && GameMain.mainPlayer.controller.actionBuild.blueprintMode == EBlueprintMode.Copy);
            copy.DetermineSegment();
            object session = StaticCall(rt, "GetSession", copy, true);
            object rawSelection = session.GetType().GetField("_selected", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session);
            var selection = (HashSet<int>)rawSelection;
            // Pick a small local group around the restored vegetation.
            var chosen = new List<int> { id2 };
            var candidates = new List<int>();
            for (int i = 1; i < Math.Min(factory.vegeCursor, factory.vegePool.Length); i++)
            {
                if (i == id2 || factory.vegePool[i].id != i) continue;
                if (!(bool)StaticCall(rt, "IsCopyableVegetation", factory.vegePool[i])) continue;
                if (Dist(factory.vegePool[i].pos, factory.vegePool[id2].pos) < 12f) candidates.Add(i);
            }
            candidates.Sort((a, b) => Dist(factory.vegePool[a].pos, factory.vegePool[id2].pos).CompareTo(Dist(factory.vegePool[b].pos, factory.vegePool[id2].pos)));
            for (int i = 0; i < Math.Min(2, candidates.Count); i++) chosen.Add(candidates[i]);
            for (int i = 0; i < chosen.Count; i++) selection.Add(chosen[i]);
            Log("copy session seeded ids=" + string.Join(",", chosen) + " count=" + chosen.Count);
            copy.blueprint = BlueprintData.CreateNew();
            copy.GenerateGratBox();
            int areas = copy.curActiveAreaGratBoxCursor;
            bool generated = copy.GenerateBlueprintData();
            BlueprintData bp = copy.blueprint;
            int n = bp != null && bp.buildings != null ? bp.buildings.Length : -1;
            Check("copy hooks generate decoration-only blueprint", generated && bp != null && bp.isValid && areas > 0 && n == chosen.Count, "returned=" + generated + " areas=" + areas + " buildings=" + n + " chosen=" + chosen.Count);
            if (bp != null && bp.buildings != null && bp.buildings.Length > 0)
            {
                int recognized = 0; int paramOk = 0;
                foreach (BlueprintBuilding b in bp.buildings)
                {
                    if ((bool)StaticCall(rt, "IsPlaceholder", b)) recognized++;
                    if (b.itemId == 1099 && b.parameters != null && b.parameters.Length == 4) paramOk++;
                }
                Check("each generated entry is a recognized decoration placeholder", recognized == n && paramOk == n, "recognized=" + recognized + " params=" + paramOk + " item=" + bp.buildings[0].itemId + " model=" + bp.buildings[0].modelIndex);
                Check("blueprint entries round-trip through game wire format", RoundTripMatches(bp, out string rtInfo), rtInfo);
            }
            copy.DeterminePreviews();
            int previewCount = copy.bpCursor;
            int previewDecor = 0;
            for (int i = 1; i < previewCount && i < copy.bpPool.Length; i++)
                if (copy.bpPool[i] != null && (bool)StaticCall(rt, "IsPlaceholder", copy.bpPool[i])) previewDecor++;
            Check("copy preview pool populated with decoration previews", previewCount > 1 && previewDecor == chosen.Count,
                "bpCursor=" + previewCount + " decorationPreviews=" + previewDecor + " expected=" + chosen.Count);
            copy._Close();
            GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.None;

            // Direct codec conversion check on a live instance: pack -> placeholder -> resolve proto / scale.
            BlueprintBuilding mb = (BlueprintBuilding)StaticCall(mod.GetType("BlueprintPlus.Decoration.DecorationCodec"), "MakeBuilding", GameMain.localPlanet, factory.vegePool[id2], 0, 0, new BPGratBox { x = -3.15f, y = -1.58f, z = 3.15f, w = 1.58f }, copy.segment, BlueprintUtils.GetLatitudeRadPerGrid(copy.segment));
            bool made = mb != null && mb.itemId == 1099 && mb.parameters != null && mb.parameters.Length == 4 && mb.parameters[0] == sProto && (bool)StaticCall(rt, "IsPlaceholder", mb);
            Check("decoration codec packs live instance as sand placeholder", made, mb == null ? "null" : "item=" + mb.itemId + " params=" + (mb.parameters == null ? "null" : string.Join(",", mb.parameters)));

            BlueprintData generatedForPaste = BlueprintData.CreateNew(bp.ToBase64String());
            try { RunPasteAndCtrlX(mod, rt, utils, copy, generatedForPaste, chosen, factory); }
            catch (Exception e) { Check("paste/Ctrl+X flow completed without exception", false, e.ToString()); }
            try { if (copy.active) copy._Close(); } catch { }
            GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.None;
            Log("DONE core; restoredId=" + id2 + " blueprintBuildings=" + n);
        }

        private void RunPasteAndCtrlX(Assembly mod, Type rt, Type utils, BuildTool_BlueprintCopy copy,
            BlueprintData bp, List<int> chosen, PlanetFactory factory)
        {
            Type recType = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
            var snaps = new List<object>();
            for (int i = 0; i < chosen.Count; i++)
            {
                object[] args = { factory, chosen[i], null };
                MethodInfo cap = null;
                foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    if (m.Name == "TryCaptureVegetation" && m.GetParameters().Length == 3) { cap = m; break; }
                bool ok = cap != null && (bool)cap.Invoke(null, args);
                Check("capture chosen decoration before paste", ok && args[2] != null, "id=" + chosen[i]);
                if (ok && args[2] != null) snaps.Add(args[2]);
            }
            int baseline = CountLiveCopyable(factory, rt);
            int removedForPaste = 0;
            for (int i = 0; i < chosen.Count; i++)
                if ((bool)StaticCall(rt, "RemoveVegetation", factory, chosen[i])) removedForPaste++;
            int afterRemove = CountLiveCopyable(factory, rt);
            Check("originals removed for paste test", removedForPaste == chosen.Count && afterRemove == baseline - chosen.Count,
                "removed=" + removedForPaste + " baseline=" + baseline + " after=" + afterRemove);

            BuildTool_BlueprintPaste paste = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            BlueprintData previousBlueprint = paste.blueprint;
            string previousPath = paste.blueprintPath;
            bool prestage = false, valid = false;
            string conds = "";
            try
            {
                // A fresh sandbox starts with the blueprint tech limits at zero. The fixture
                // grants telemetry/fixture limits in memory only, exactly as the older probe
                // did, so the real native build-condition stage can run.
                GameMain.history.blueprintLimit = 1000;
                GameMain.history.bpReformLimit = 1000;
                StaticCall(utils, "InitTool", paste);
                MethodInfo open = AccessTools.Method(paste.GetType(), "_OnOpen");
                if (open == null) throw new MissingMethodException("BuildTool_BlueprintPaste._OnOpen");
                open.Invoke(paste, null);
                paste.yaw = 0f;
                Array.Clear(paste.dotsSnapped, 0, paste.dotsSnapped.Length);
                Vector3 anchor = FieldOf<Vector3>(snaps[0], "Pos");
                paste.dotsSnapped[0] = anchor;
                paste.dotsCursor = 1;
                paste.blueprint = bp;
                paste.cursorValid = true;
                paste.GenerateBlueprintGratBoxes();
                paste.DeterminePreviewsPrestage(true);
                Log("paste state before check: bpCursor=" + paste.bpCursor + " dots=" + paste.dotsCursor + " buildings=" + (paste.blueprint == null || paste.blueprint.buildings == null ? -1 : paste.blueprint.buildings.Length) + " yaw=" + paste.yaw + " result=" + paste.result);
                string boxes = "";
                for (int gi = 0; gi < paste.gratBoxCursor && gi < paste.bpGratBoxConditionArr.Length; gi++)
                {
                    IntVector4 c = paste.bpGratBoxConditionArr[gi];
                    boxes += "[" + c.x + "," + c.y + "," + c.z + "," + c.w + "] ";
                }
                Log("paste diag bMeetTech=" + paste.bMeetTech + " planet=" + (paste.planet == null ? "null" : paste.planet.displayName) +
                    " gasItems=" + (paste.planet == null || paste.planet.gasItems == null ? -1 : paste.planet.gasItems.Length) +
                    " bpLimit=" + GameMain.history.blueprintLimit + " reformLimit=" + GameMain.history.bpReformLimit +
                    " reformCount=" + (paste.blueprint == null || paste.blueprint.reformData == null ? -1 : paste.blueprint.reformData.reformCount) +
                    " gratBoxCursor=" + paste.gratBoxCursor + " conditions=" + boxes + " segment=" + paste.segment +
                    " isAreaValid=" + paste.isAreaValid + " errorTypes=" + (paste._tmp_error_types == null ? -1 : paste._tmp_error_types.Count));
                prestage = paste.CheckBuildConditionsPrestage();
                PasteConditions(paste, out conds);
                Log("paste prestage=" + prestage + " " + conds);
                if (prestage)
                {
                    PlayerAction_Build ab = GameMain.mainPlayer.controller.actionBuild;
                    paste.ActiveColliders(ab.model);
                    valid = paste.CheckBuildConditions();
                    paste.DeterminePreviews();
                    paste.DeactiveColliders(ab.model);
                    PasteConditions(paste, out conds);
                    Log("paste CheckBuildConditions=" + valid + " " + conds + " result=" + paste.result);
                }
                Check("decoration paste reaches valid native build previews", prestage && valid && paste.bpCursor == chosen.Count,
                    "prestage=" + prestage + " valid=" + valid + " bpCursor=" + paste.bpCursor + " " + conds);
                if (prestage && valid)
                {
                    paste.CreatePrebuilds();
                    System.Collections.IEnumerable rawIds = (System.Collections.IEnumerable)recType.GetProperty("CapturedIds", BindingFlags.Public | BindingFlags.Static).GetValue(null, null);
                    var planted = new List<int>();
                    if (rawIds != null) foreach (int id in rawIds) planted.Add(id);
                    int afterPaste = CountLiveCopyable(factory, rt);
                    Check("paste actually plants every decoration placeholder", planted.Count == chosen.Count && afterPaste == baseline,
                        "recorded=" + planted.Count + " liveCopyable=" + afterPaste + " baseline=" + baseline + " ids=" + string.Join(",", planted));
                    bool allLive = true, allShape = true;
                    string detail = "";
                    var usedSource = new bool[snaps.Count];
                    for (int i = 0; i < planted.Count; i++)
                    {
                        int vid = planted[i];
                        bool live = vid > 0 && vid < factory.vegeCursor && vid < factory.vegePool.Length && factory.vegePool[vid].id == vid;
                        if (!live) { allLive = false; continue; }
                        VegeData v = factory.vegePool[vid];
                        // The vanilla paste walks bpPool in reverse, so captured order is not
                        // the selection order. Match by the immutable decoration shape, not by id.
                        int matched = -1;
                        for (int s = 0; s < snaps.Count; s++)
                        {
                            if (usedSource[s]) continue;
                            if (v.protoId == FieldOf<short>(snaps[s], "ProtoId") && Dist(v.scl, FieldOf<Vector3>(snaps[s], "Scl")) < 0.003f)
                            { matched = s; break; }
                        }
                        float dpos = matched >= 0 ? Dist(v.pos, FieldOf<Vector3>(snaps[matched], "Pos")) : -1f;
                        bool shape = matched >= 0 && dpos < 15f && IsFinite(v.pos) && IsFinite(v.rot);
                        if (matched >= 0) usedSource[matched] = true;
                        if (!shape) allShape = false;
                        detail += " [id=" + vid + " proto=" + v.protoId + " scl=" + v.scl.ToString("F3") + " dpos=" + dpos.ToString("F2") + " state=" + v.stateFlags + " collider=" + v.colliderId + " match=" + matched + "]";
                    }
                    Check("pasted decorations are live with preserved proto/scale and sane pose", allLive && allShape, detail.Trim());
                    int originalStateCount = 0;
                    for (int i = 0; i < planted.Count && i < snaps.Count; i++)
                        if (factory.vegePool[planted[i]].stateFlags == FieldOf<byte>(snaps[i], "StateFlags")) originalStateCount++;
                    Log("pasted stateFlags equal to source count=" + originalStateCount + "/" + planted.Count + " (new plants may legitimately be non-original)");
                    // Keep the recorded ids for the committed-selection Ctrl+X test.
                    for (int i = 0; i < planted.Count; i++)
                    {
                        object[] args = { factory, planted[i], null };
                        MethodInfo cap = null;
                        foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                            if (m.Name == "TryCaptureVegetation" && m.GetParameters().Length == 3) { cap = m; break; }
                        if (cap != null && (bool)cap.Invoke(null, args) && args[2] != null) snaps[i] = args[2];
                    }
                }
            }
            finally
            {
                try { paste.ResetStatesOnClose(); } catch { }
                try { paste.ClearErrorMessage(true); } catch { }
                paste.blueprint = previousBlueprint;
                paste.blueprintPath = previousPath;
            }
            if (!(prestage && valid)) return;

            // Ctrl+X path: active blueprint-copy committed decoration selection only.
            int liveBeforeCtrlX = CountLiveCopyable(factory, rt);
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            object hist = StaticCall(um, "GetCurrentPlayerData");
            hist.GetType().GetMethod("ResetUndo", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(hist, new object[] { false });
            int startUndo = StackCount(hist, "undoStack");
            StaticCall(utils, "InitTool", copy);
            GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.Copy;
            copy._Open();
            copy.DetermineSegment();
            object session = StaticCall(rt, "GetSession", copy, true);
            var selection = (HashSet<int>)session.GetType().GetField("_selected", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session);
            for (int i = 0; i < snaps.Count; i++) selection.Add(FieldOf<int>(snaps[i], "Id"));
            // Reflectively log the GUI/modal veto conditions without changing them.
            bool inputing = VFInput.inputing, onGui = VFInput.onGUI;
            bool hasModal = UIMessageBox.TopMessage() != null;
            Type rs = ModType(mod, "BlueprintPlus.Core.RuntimeState");
            bool worldAllowed = GetStatic<bool>(rs, "WorldEditsAllowed");
            Log("Ctrl+X preconditions active=" + copy.active + " mode=" + GameMain.mainPlayer.controller.actionBuild.blueprintMode.ToString() +
                " selected=" + selection.Count + " roots=" + copy.selectedObjIds.Count + " inputing=" + inputing + " onGUI=" + onGui + " modal=" + hasModal + " worldAllowed=" + worldAllowed);
            Type feat = ModType(mod, "BlueprintPlus.Features.BlueprintSelectionDismantleFeature");
            StaticCall(feat, "Trigger");
            int afterCtrlX = CountLiveCopyable(factory, rt);
            int undoAfter = StackCount(hist, "undoStack");
            int redoAfter = StackCount(hist, "redoStack");
            int stillSelected = (int)session.GetType().GetProperty("SelectedCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(session, null);
            Check("Ctrl+X removes exactly committed vegetation and records one undo entry",
                afterCtrlX == liveBeforeCtrlX - snaps.Count && undoAfter == startUndo + 1 && redoAfter == 0 && stillSelected == 0 && copy.selectedObjIds.Count == 0,
                "live=" + afterCtrlX + " before=" + liveBeforeCtrlX + " undo=" + undoAfter + " redo=" + redoAfter + " committedLeft=" + stillSelected);

            StaticCall(um, "TryUndo");
            int afterUndo = CountLiveCopyable(factory, rt);
            undoAfter = StackCount(hist, "undoStack"); redoAfter = StackCount(hist, "redoStack");
            Check("Ctrl+X Undo restores all removed vegetation", afterUndo == liveBeforeCtrlX && undoAfter == startUndo && redoAfter == 1,
                "live=" + afterUndo + " expected=" + liveBeforeCtrlX + " undo=" + undoAfter + " redo=" + redoAfter);
            List<int> restoredIds = FindRestoredIds(factory, rt, beforeIds: null, snapList: snaps);
            Check("Undo restored live vegetation of the same proto/model", restoredIds.Count == snaps.Count,
                "restoredIds=" + string.Join(",", restoredIds));
            StaticCall(um, "TryRedo");
            int afterRedo = CountLiveCopyable(factory, rt);
            undoAfter = StackCount(hist, "undoStack"); redoAfter = StackCount(hist, "redoStack");
            Check("Ctrl+X Redo removes the restored vegetation again", afterRedo == liveBeforeCtrlX - snaps.Count && undoAfter == startUndo + 1 && redoAfter == 0,
                "live=" + afterRedo + " expected=" + (liveBeforeCtrlX - snaps.Count) + " undo=" + undoAfter + " redo=" + redoAfter);
            Log("DONE paste + Ctrl+X vegetation undo/redo; liveCount=" + afterRedo);
            _awaitBuilding = SetupBuildingPaste(rt, utils, paste, snaps);
        }

        private bool SetupBuildingPaste(Type rt, Type utils, BuildTool_BlueprintPaste paste, List<object> vegSnaps)
        {
            PlanetFactory factory = GameMain.localPlanet.factory;
            _buildingVegSnaps = new List<object>(vegSnaps);
            _buildingAnchor = FieldOf<Vector3>(vegSnaps[0], "Pos");
            // Fixture preparation only: make room on the disposable sandbox terrain.
            int cleared = 0;
            for (int id = 1; id < Math.Min(factory.vegeCursor, factory.vegePool.Length); id++)
            {
                if (factory.vegePool[id].id != id || !(bool)StaticCall(rt, "IsCopyableVegetation", factory.vegePool[id])) continue;
                if (Dist(factory.vegePool[id].pos, _buildingAnchor) > 28f) continue;
                if ((bool)StaticCall(rt, "RemoveVegetation", factory, id)) cleared++;
            }
            _buildingBaseline = CountLiveCopyable(factory, rt);
            string samplePath = Path.Combine(_dir, "sample-belt.txt");
            BlueprintData building = BlueprintData.CreateFromFile(samplePath);
            if (building == null || !building.isValid || building.buildings == null || building.buildings.Length != 1)
            { Check("native belt fixture blueprint loaded", false, samplePath); return false; }
            int remain;
            int added = GameMain.mainPlayer.package.AddItem(2003, 50, 0, out remain);
            int beforeEnt = CountProto(factory, 2003, true, true);
            Log("building fixture: clearedTrees=" + cleared + " anchor=" + _buildingAnchor.ToString("F2") + " packageAdded=" + added + " beforeEntityOrPrebuild=" + beforeEnt + " bpLimit=" + GameMain.history.blueprintLimit);
            BlueprintData prevBp = paste.blueprint;
            string prevPath = paste.blueprintPath;
            bool prestage = false, valid = false;
            string conds = "";
            try
            {
                StaticCall(utils, "InitTool", paste);
                MethodInfo open = AccessTools.Method(paste.GetType(), "_OnOpen");
                if (open == null) throw new MissingMethodException("BuildTool_BlueprintPaste._OnOpen");
                open.Invoke(paste, null);
                paste.yaw = 0f;
                Array.Clear(paste.dotsSnapped, 0, paste.dotsSnapped.Length);
                paste.dotsSnapped[0] = _buildingAnchor;
                paste.dotsCursor = 1;
                paste.blueprint = building;
                paste.cursorValid = true;
                paste.GenerateBlueprintGratBoxes();
                paste.DeterminePreviewsPrestage(true);
                prestage = paste.CheckBuildConditionsPrestage();
                PasteConditions(paste, out conds);
                Log("building paste prestage=" + prestage + " bpCursor=" + paste.bpCursor + " gratBoxes=" + paste.gratBoxCursor + " " + conds);
                if (prestage)
                {
                    PlayerAction_Build ab = GameMain.mainPlayer.controller.actionBuild;
                    paste.ActiveColliders(ab.model);
                    valid = paste.CheckBuildConditions();
                    Log("building paste CheckBuildConditions=" + valid + " result=" + paste.result + " " + conds);
                    paste.DeterminePreviews();
                    PasteConditions(paste, out conds);
                    Log("building paste after DeterminePreviews " + conds);
                    paste.DeactiveColliders(ab.model);
                }
                Check("native building paste passes build conditions in fixture world", prestage && valid, "prestage=" + prestage + " valid=" + valid + " " + conds);
                if (prestage && valid)
                {
                    paste.CreatePrebuilds();
                    int prebuilds = CountProto(factory, 2003, false, true);
                    int entities = CountProto(factory, 2003, true, false);
                    Log("building paste CreatePrebuilds done: entities=" + entities + " prebuilds=" + prebuilds + " bpCursor=" + paste.bpCursor);
                    for (int i = 0; i < paste.bpCursor; i++)
                        if (paste.bpPool[i] != null && paste.bpPool[i].objId != 0) _buildingIds.Add(paste.bpPool[i].objId);
                }
            }
            finally
            {
                try { paste.ResetStatesOnClose(); } catch { }
                try { paste.ClearErrorMessage(true); } catch { }
                paste.blueprint = prevBp;
                paste.blueprintPath = prevPath;
            }
            return prestage && valid;
        }

        private static int CountProto(PlanetFactory f, int itemOrProto, bool entities, bool prebuilds)
        {
            int n = 0;
            if (entities)
                for (int i = 1; i < Math.Min(f.entityCursor, f.entityPool.Length); i++)
                    if (f.entityPool[i].id == i && f.entityPool[i].protoId == itemOrProto) n++;
            if (prebuilds)
                for (int i = 1; i < Math.Min(f.prebuildCursor, f.prebuildPool.Length); i++)
                    if (f.prebuildPool[i].id == i && f.prebuildPool[i].protoId == itemOrProto) n++;
            return n;
        }

        private static List<int> LiveBuildingIds(PlanetFactory f, int proto)
        {
            var r = new List<int>();
            for (int i = 1; i < Math.Min(f.entityCursor, f.entityPool.Length); i++)
                if (f.entityPool[i].id == i && f.entityPool[i].protoId == proto) r.Add(i);
            return r;
        }

        private static int ForceFinishPrebuilds(PlanetFactory factory, int proto)
        {
            int forced = 0;
            if (factory == null || factory.prebuildPool == null || GameMain.mainPlayer == null) return 0;
            int cursor = Math.Min(factory.prebuildCursor, factory.prebuildPool.Length);
            for (int i = 1; i < cursor; i++)
            {
                if (factory.prebuildPool[i].id != i || factory.prebuildPool[i].protoId != proto) continue;
                try { factory.BuildFinally(GameMain.mainPlayer, i); forced++; } catch { }
            }
            return forced;
        }

        private void RunBuildingCheck()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type utils = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            PlanetFactory factory = GameMain.localPlanet.factory;
            var ids = LiveBuildingIds(factory, 2003);
            Log("building wait done: entityCursor=" + factory.entityCursor + " proto2003 entities=" + CountProto(factory, 2003, true, true) + " ids=" + string.Join(",", ids) + " toolIds=" + string.Join(",", _buildingIds));
            Log("building wait state: tick=" + GameMain.gameTick + " paused=" + GameMain.isPaused + " focused=" + Application.isFocused +
                " timeScale=" + Time.timeScale + " running=" + GameMain.isRunning + " inScreen=" + VFInput.inScreen +
                " energy=" + (GameMain.mainPlayer != null && GameMain.mainPlayer.mecha != null ? GameMain.mainPlayer.mecha.coreEnergy : -1f));
            Check("native paste created a real belt entity in the sandbox", ids.Count == 1 && CountProto(factory, 2003, false, true) == 0,
                "entities=" + ids.Count + " prebuilds=" + CountProto(factory, 2003, false, true));
            if (ids.Count != 1) return;
            _buildingIds = ids;
            object hist = StaticCall(um, "GetCurrentPlayerData");
            hist.GetType().GetMethod("ResetUndo", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(hist, new object[] { false });
            int startUndo = StackCount(hist, "undoStack");
            BuildTool_BlueprintCopy copy = GameMain.mainPlayer.controller.actionBuild.blueprintCopyTool;
            StaticCall(utils, "InitTool", copy);
            GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.Copy;
            copy._Open();
            copy.DetermineSegment();
            copy.selectedObjIds.Add(ids[0]);
            Log("building Ctrl+X precondition active=" + copy.active + " selected=" + copy.selectedObjIds.Count + " activeGrid=" + (GameMain.localPlanet.aux.activeGrid != null ? GameMain.localPlanet.aux.activeGrid.segment : -1));
            try
            {
                Type feat = ModType(mod, "BlueprintPlus.Features.BlueprintSelectionDismantleFeature");
                StaticCall(feat, "Trigger");
                int leftEntities = LiveBuildingIds(factory, 2003).Count;
                int leftPrebuilds = CountProto(factory, 2003, false, true);
                int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
                Check("Ctrl+X removes one selected belt and records a building undo step",
                    leftEntities == 0 && leftPrebuilds == 0 && undoN == startUndo + 1 && redoN == 0 && copy.selectedObjIds.Count == 0 && copy.bpCursor <= 1,
                    "entities=" + leftEntities + " prebuilds=" + leftPrebuilds + " undo=" + undoN + " redo=" + redoN + " selected=" + copy.selectedObjIds.Count + " copyPreviews=" + copy.bpCursor);
                StaticCall(um, "TryUndo");
                int undoed = CountProto(factory, 2003, true, true);
                undoN = StackCount(hist, "undoStack"); redoN = StackCount(hist, "redoStack");
                Check("building Undo re-creates the belt and moves history to redo", undoed == 1 && undoN == startUndo && redoN == 1,
                    "entitiesOrPrebuilds=" + undoed + " undo=" + undoN + " redo=" + redoN);
                _awaitRedo = redoN == 1;
            }
            catch (Exception e) { Check("building Ctrl+X/Undo flow completed without exception", false, e.ToString()); }
        }

        private void RunBuildingRedo()
        {
            Assembly mod = ModAssembly();
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            PlanetFactory factory = GameMain.localPlanet.factory;
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int before = CountProto(factory, 2003, true, true);
            Log("building before Redo after settle: entities=" + CountProto(factory, 2003, true, false) + " prebuilds=" + CountProto(factory, 2003, false, true) + " ids=" + string.Join(",", LiveBuildingIds(factory, 2003)));
            StaticCall(um, "TryRedo");
            int after = CountProto(factory, 2003, true, true);
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            Check("building Redo removes the restored belt again", before == 1 && after == 0 && undoN == 1 && redoN == 0,
                "before=" + before + " after=" + after + " undo=" + undoN + " redo=" + redoN);
        }

        private static object DecorationConfigEntry(Type cfg)
        {
            return cfg.GetField("DecorationBlueprint", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
        }

        private static bool DecorationConfigValue(Type cfg)
        {
            object entry = DecorationConfigEntry(cfg);
            return (bool)entry.GetType().GetProperty("Value").GetValue(entry, null);
        }

        private static void SetDecorationConfig(Type cfg, bool value)
        {
            object entry = DecorationConfigEntry(cfg);
            entry.GetType().GetProperty("Value").SetValue(entry, value, null);
        }

        private static object VegeBoundsConfigEntry(Type cfg)
        {
            return cfg.GetField("DecorationVegeBounds", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
        }

        private static bool VegeBoundsConfigValue(Type cfg)
        {
            object entry = VegeBoundsConfigEntry(cfg);
            return (bool)entry.GetType().GetProperty("Value").GetValue(entry, null);
        }

        private static void SetVegeBoundsConfig(Type cfg, bool value)
        {
            object entry = VegeBoundsConfigEntry(cfg);
            entry.GetType().GetProperty("Value").SetValue(entry, value, null);
        }

        private void RunHotToggleDisable()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type utils = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            PlanetFactory factory = GameMain.localPlanet.factory;
            BuildTool_BlueprintCopy copy = GameMain.mainPlayer.controller.actionBuild.blueprintCopyTool;
            StaticCall(utils, "InitTool", copy);
            GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.Copy;
            if (!copy.active) copy._Open();
            copy.DetermineSegment();
            object session = StaticCall(rt, "GetSession", copy, true);
            var selection = (HashSet<int>)session.GetType().GetField("_selected", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session);
            _hotSacrificeId = 0;
            for (int i = 1; i < Math.Min(factory.vegeCursor, factory.vegePool.Length); i++)
            {
                if (factory.vegePool[i].id != i || !(bool)StaticCall(rt, "IsCopyableVegetation", factory.vegePool[i])) continue;
                _hotSacrificeId = i;
                break;
            }
            if (_hotSacrificeId > 0) selection.Add(_hotSacrificeId);
            int[] committed = (int[])StaticCall(rt, "GetSelectedVegetationIds");
            bool hasCommitted = (bool)StaticCall(rt, "HasCommittedVegetationSelection");
            _hotBaseline = CountLiveCopyable(factory, rt);
            Check("hot toggle has committed decoration selection before disable",
                _hotSacrificeId > 0 && hasCommitted && committed.Length > 0 && Array.IndexOf(committed, _hotSacrificeId) >= 0,
                "id=" + _hotSacrificeId + " committed=" + committed.Length + " has=" + hasCommitted + " baseline=" + _hotBaseline);
            bool activeBefore = GetStatic<bool>(rt, "Active");
            bool cfgBefore = DecorationConfigValue(cfg);
            Log("hot toggle OFF requested activeBefore=" + activeBefore + " cfgBefore=" + cfgBefore + " copyActive=" + copy.active);
            SetDecorationConfig(cfg, false);
        }

        private void RunHotToggleDisabledChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type patches = ModType(mod, "BlueprintPlus.Decoration.DecorationPatches");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type rs = ModType(mod, "BlueprintPlus.Core.RuntimeState");
            PlanetFactory factory = GameMain.localPlanet.factory;
            bool active = GetStatic<bool>(rt, "Active");
            bool cfgValue = DecorationConfigValue(cfg);
            int installed = GetStatic<int>(patches, "InstalledCount");
            bool worldAllowed = GetStatic<bool>(rs, "WorldEditsAllowed");
            bool sessionCleared = GetStatic<object>(rt, "_session") == null;
            bool hasCommitted = (bool)StaticCall(rt, "HasCommittedVegetationSelection");
            int[] committed = (int[])StaticCall(rt, "GetSelectedVegetationIds");
            Check("hot-disable closes gate and clears committed decoration selection",
                !active && !cfgValue && installed == 19 && worldAllowed && sessionCleared && !hasCommitted && committed.Length == 0,
                "active=" + active + " config=" + cfgValue + " installed=" + installed + " worldAllowed=" + worldAllowed +
                " sessionCleared=" + sessionCleared + " hasCommitted=" + hasCommitted + " committedIds=" + committed.Length);
            bool removed = (bool)StaticCall(rt, "RemoveVegetation", factory, _hotSacrificeId);
            int after = CountLiveCopyable(factory, rt);
            Check("hot-disabled runtime rejects live vegetation removal",
                !removed && after == _hotBaseline && factory.vegePool[_hotSacrificeId].id == _hotSacrificeId,
                "returned=" + removed + " before=" + _hotBaseline + " after=" + after + " id=" + _hotSacrificeId);
            Log("hot toggle ON requested after disabled checks");
            SetDecorationConfig(cfg, true);
        }

        private void RunHotToggleReenabledChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type patches = ModType(mod, "BlueprintPlus.Decoration.DecorationPatches");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type rs = ModType(mod, "BlueprintPlus.Core.RuntimeState");
            PlanetFactory factory = GameMain.localPlanet.factory;
            bool active = GetStatic<bool>(rt, "Active");
            bool cfgValue = DecorationConfigValue(cfg);
            int installed = GetStatic<int>(patches, "InstalledCount");
            bool worldAllowed = GetStatic<bool>(rs, "WorldEditsAllowed");
            bool sessionCleared = GetStatic<object>(rt, "_session") == null;
            bool hasCommitted = (bool)StaticCall(rt, "HasCommittedVegetationSelection");
            int[] committed = (int[])StaticCall(rt, "GetSelectedVegetationIds");
            Check("hot re-enable restores gate without resurrecting stale selection",
                active && cfgValue && installed == 19 && worldAllowed && sessionCleared && !hasCommitted && committed.Length == 0,
                "active=" + active + " config=" + cfgValue + " installed=" + installed + " worldAllowed=" + worldAllowed +
                " sessionCleared=" + sessionCleared + " hasCommitted=" + hasCommitted + " committedIds=" + committed.Length);
            int before = CountLiveCopyable(factory, rt);
            object[] capArgs = { factory, _hotSacrificeId, null };
            MethodInfo cap = null;
            foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                if (m.Name == "TryCaptureVegetation" && m.GetParameters().Length == 3) { cap = m; break; }
            bool captured = cap != null && (bool)cap.Invoke(null, capArgs) && capArgs[2] != null;
            bool removed = (bool)StaticCall(rt, "RemoveVegetation", factory, _hotSacrificeId);
            int afterRemove = CountLiveCopyable(factory, rt);
            object[] restArgs = { factory, capArgs[2], null };
            MethodInfo rest = null;
            foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                if (m.Name == "RestoreVegetation" && m.GetParameters().Length == 3) { rest = m; break; }
            bool restored = rest != null && (bool)rest.Invoke(null, restArgs);
            int newId = restArgs[2] is int ? (int)restArgs[2] : -1;
            int afterRestore = CountLiveCopyable(factory, rt);
            bool live = newId > 0 && newId < factory.vegeCursor && factory.vegePool[newId].id == newId;
            Check("hot re-enable permits real vegetation remove and restore",
                captured && removed && afterRemove == before - 1 && restored && live && afterRestore == before,
                "captured=" + captured + " removed=" + removed + " count=" + before + "->" + afterRemove + "->" + afterRestore + " newId=" + newId);
            Log("DONE hot toggle; config=true active=" + GetStatic<bool>(rt, "Active") + " liveCopyable=" + afterRestore);
        }

        private void BeginMixedCopyFixture()
        {
            Assembly mod = ModAssembly();
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            object hist = StaticCall(um, "GetCurrentPlayerData");
            _mixedUndoBefore = StackCount(hist, "undoStack");
            _mixedRedoBefore = StackCount(hist, "redoStack");
            Log("mixed fixture before second Undo: undo=" + _mixedUndoBefore + " redo=" + _mixedRedoBefore +
                " proto2003=" + CountProto(GameMain.localPlanet.factory, 2003, true, true));
            StaticCall(um, "TryUndo");
            int forcedCopy = ForceFinishPrebuilds(GameMain.localPlanet.factory, 2003);
            if (forcedCopy > 0) Log("mixed copy fixture: forced finish prebuilds after undo=" + forcedCopy);
        }

        private void RunMixedCopyChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type utils = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils");
            PlanetFactory factory = GameMain.localPlanet.factory;
            object hist = StaticCall(um, "GetCurrentPlayerData");
            List<int> entities = LiveBuildingIds(factory, 2003);
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            Check("second Undo after Redo restores the real belt again",
                entities.Count == 1 && _mixedUndoBefore == 1 && _mixedRedoBefore == 0 && undoN == 0 && redoN == 1,
                "entities=" + entities.Count + " ids=" + string.Join(",", entities) + " undo " + _mixedUndoBefore + "->" + undoN +
                " redo " + _mixedRedoBefore + "->" + redoN);
            if (entities.Count != 1) return;

            // Fixture: re-plant the three pasted snapshots near the belt, using the product's real restore path.
            int liveBefore = CountLiveCopyable(factory, rt);
            var fxIds = new List<int>();
            MethodInfo rest = null;
            foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                if (m.Name == "RestoreVegetation" && m.GetParameters().Length == 3) { rest = m; break; }
            foreach (object snap in _buildingVegSnaps)
            {
                object[] args = { factory, snap, null };
                if (rest != null && (bool)rest.Invoke(null, args) && args[2] is int) fxIds.Add((int)args[2]);
            }
            int liveAfter = CountLiveCopyable(factory, rt);
            _mixedFixtureIds = fxIds.ToArray();
            Log("mixed fixture restored decor: count=" + fxIds.Count + " ids=" + string.Join(",", fxIds) +
                " liveCopyable=" + liveBefore + "->" + liveAfter + " beltId=" + entities[0]);
            if (fxIds.Count == 0) { Check("mixed fixture has live vegetation beside belt", false, "no snapshot restored"); return; }

            BuildTool_BlueprintCopy copy = GameMain.mainPlayer.controller.actionBuild.blueprintCopyTool;
            StaticCall(utils, "InitTool", copy);
            GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.Copy;
            if (!copy.active) copy._Open();
            copy.DetermineSegment();
            object session = StaticCall(rt, "GetSession", copy, true);
            var selection = (HashSet<int>)session.GetType().GetField("_selected", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session);
            selection.Clear();
            copy.selectedObjIds.Clear();
            copy.selectedObjIds.Add(entities[0]);

            // First let vanilla copy the real belt alone.
            copy.blueprint = BlueprintData.CreateNew();
            copy.GenerateGratBox();
            int baseAreas = copy.curActiveAreaGratBoxCursor;
            bool baselineGenerated = copy.GenerateBlueprintData();
            BlueprintData baseline = copy.blueprint;
            int baseN = baseline != null && baseline.buildings != null ? baseline.buildings.Length : -1;
            int baseReal = 0, baseDecor = 0;
            if (baseline != null && baseline.buildings != null)
                foreach (BlueprintBuilding b in baseline.buildings)
                    if ((bool)StaticCall(rt, "IsPlaceholder", b)) baseDecor++; else baseReal++;
            Log("mixed baseline with empty committed selection: generated=" + baselineGenerated + " areas=" + baseAreas +
                " buildings=" + baseN + " real=" + baseReal + " decor=" + baseDecor);
            Check("native copy baseline includes real belt and in-area decoration entries",
                baselineGenerated && baseAreas > 0 && baseReal > 0 && baseline.isValid,
                "generated=" + baselineGenerated + " areas=" + baseAreas + " buildings=" + baseN +
                " real=" + baseReal + " decor=" + baseDecor + " valid=" + (baseline != null && baseline.isValid));
            if (!baselineGenerated || baseReal <= 0) return;

            for (int i = 0; i < fxIds.Count; i++) selection.Add(fxIds[i]);
            copy.blueprint = BlueprintData.CreateNew();
            copy.GenerateGratBox();
            int mixedAreas = copy.curActiveAreaGratBoxCursor;
            bool mixedGenerated = copy.GenerateBlueprintData();
            BlueprintData bp = copy.blueprint;
            int total = bp != null && bp.buildings != null ? bp.buildings.Length : -1;
            int decor = 0, real = 0, placeholderShapeOk = 0;
            try
            {
                BPGratBox[] gb = copy.tropicGratBoxRadRangeArr;
                if (gb != null && gb.Length > 0)
                    Log("mixed geom toolBox=" + gb[0].x.ToString("0.0000") + "," + gb[0].y.ToString("0.0000") + "," + gb[0].z.ToString("0.0000") + "," + gb[0].w.ToString("0.0000"));
                if (bp != null && bp.areas != null && bp.areas.Length > 0)
                    Log("mixed geom bpArea0=" + bp.areas[0].width + "x" + bp.areas[0].height + " seg=" + bp.areas[0].areaSegments + " w=" + bp.dragBoxSize_x + " h=" + bp.dragBoxSize_y);
                if (bp != null && bp.buildings != null)
                    foreach (BlueprintBuilding dbg in bp.buildings)
                        Log("mixed geom item=" + dbg.itemId + " area=" + dbg.areaIndex + " local=" + dbg.localOffset_x.ToString("0.0000") + "," + dbg.localOffset_y.ToString("0.0000"));
            }
            catch (Exception dbgEx) { Log("mixed geom log failed: " + dbgEx.Message); }
            if (bp != null && bp.buildings != null)
            {
                foreach (BlueprintBuilding b in bp.buildings)
                {
                    if ((bool)StaticCall(rt, "IsPlaceholder", b))
                    {
                        decor++;
                        if (b.itemId == 1099 && b.parameters != null && b.parameters.Length == 4) placeholderShapeOk++;
                    }
                    else real++;
                }
            }
            Check("mixed copy keeps real belt and includes decoration placeholders",
                mixedGenerated && bp != null && bp.isValid && mixedAreas > 0 && real == baseReal && decor > 0 && total == real + decor,
                "generated=" + mixedGenerated + " valid=" + (bp != null && bp.isValid) + " areas=" + mixedAreas +
                " buildings=" + total + " real=" + real + " decor=" + decor + " baselineReal=" + baseReal);
            string wireInfo = "";
            bool wireOk = decor > 0 && placeholderShapeOk == decor && RoundTripMatches(bp, out wireInfo);
            _mixedWireText = bp != null ? bp.ToBase64String() : "";
            Check("mixed blueprint wire round-trip preserves building and decoration entries",
                wireOk, wireInfo + " real=" + real + " decor=" + decor);

            copy.DeterminePreviews();
            int previews = copy.bpCursor;
            int previewDecor = 0;
            for (int i = 1; i < previews && i < copy.bpPool.Length; i++)
                if (copy.bpPool[i] != null && (bool)StaticCall(rt, "IsPlaceholder", copy.bpPool[i])) previewDecor++;
            int previewReal = Math.Max(0, previews - 1) - previewDecor;
            Check("mixed copy preview pool contains both real and decoration previews",
                previews > 1 && previewDecor == fxIds.Count && previewReal > 0,
                "bpCursor=" + previews + " decorationPreviews=" + previewDecor + " buildingPreviews=" + previewReal +
                " selectedDecor=" + fxIds.Count + " blueprintDecor=" + decor);
            Log("DONE mixed copy: real=" + real + " decor=" + decor + " areas=" + mixedAreas +
                " selectedDecor=" + fxIds.Count + " previews=" + previews);
            try { copy._Close(); } catch { }
            GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.None;
        }

        private bool BeginMixedPasteFixture()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type utils = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils");
            PlanetFactory factory = GameMain.localPlanet.factory;
            if (string.IsNullOrEmpty(_mixedWireText)) { Log("mixed paste fixture missing wire text"); return false; }
            BlueprintData mixed = BlueprintData.CreateNew(_mixedWireText);
            if (mixed == null || !mixed.isValid || mixed.buildings == null || mixed.buildings.Length == 0)
            {
                Log("mixed paste fixture invalid wire blueprint"); return false;
            }
            var placeholders = new List<BlueprintBuilding>();
            var protos = new List<int>();
            foreach (BlueprintBuilding b in mixed.buildings)
            {
                if (!(bool)StaticCall(rt, "IsPlaceholder", b)) continue;
                placeholders.Add(b);
                if (b.parameters != null && b.parameters.Length > 0) protos.Add(b.parameters[0]);
            }
            _mixedDecorProtos = protos.ToArray();
            _mixedPasteBuildingEntries = mixed.buildings.Length;
            Log("mixed paste wire parsed: buildings=" + mixed.buildings.Length + " placeholders=" + placeholders.Count +
                " protos=" + string.Join(",", protos) + " valid=" + mixed.isValid);
            if (placeholders.Count == 0 || protos.Count != placeholders.Count) return false;

            // Fixture cleanup: remove the three temporary restored decorations, then remove the real belt with real Redo.
            int liveBefore = CountLiveCopyable(factory, rt);
            int removed = 0;
            for (int i = 0; i < _mixedFixtureIds.Length; i++)
                if ((bool)StaticCall(rt, "RemoveVegetation", factory, _mixedFixtureIds[i])) removed++;
            int liveClean = CountLiveCopyable(factory, rt);
            Log("mixed paste fixture removed decor=" + removed + " liveCopyable=" + liveBefore + "->" + liveClean);
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int undoBefore = StackCount(hist, "undoStack"), redoBefore = StackCount(hist, "redoStack");
            StaticCall(um, "TryRedo");
            int totalAfterRedo = CountProto(factory, 2003, true, true);
            int undoAfter = StackCount(hist, "undoStack"), redoAfter = StackCount(hist, "redoStack");
            Log("mixed paste fixture TryRedo removes belt: proto2003=" + totalAfterRedo + " undo=" + undoBefore + "->" + undoAfter +
                " redo=" + redoBefore + "->" + redoAfter);
            if (totalAfterRedo != 0) return false;

            int remain;
            int added = GameMain.mainPlayer.package.AddItem(2003, 50, 0, out remain);
            Log("mixed paste fixture package.AddItem(2003,50)=" + added + " remain=" + remain);
            BuildTool_BlueprintPaste paste = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            BlueprintData previousBlueprint = paste.blueprint;
            string previousPath = paste.blueprintPath;
            bool prestage = false, valid = false;
            string conds = "";
            try
            {
                StaticCall(utils, "InitTool", paste);
                MethodInfo open = AccessTools.Method(paste.GetType(), "_OnOpen");
                if (open == null) throw new MissingMethodException("BuildTool_BlueprintPaste._OnOpen");
                open.Invoke(paste, null);
                paste.yaw = 0f;
                Array.Clear(paste.dotsSnapped, 0, paste.dotsSnapped.Length);
                paste.dotsSnapped[0] = _buildingAnchor;
                paste.dotsCursor = 1;
                paste.blueprint = mixed;
                paste.cursorValid = true;
                paste.GenerateBlueprintGratBoxes();
                paste.DeterminePreviewsPrestage(true);
                Log("mixed paste precheck bpCursor=" + paste.bpCursor + " entries=" + mixed.buildings.Length +
                    " areas=" + paste.gratBoxCursor + " dots=" + paste.dotsCursor + " result=" + paste.result);
                prestage = paste.CheckBuildConditionsPrestage();
                PasteConditions(paste, out conds);
                Log("mixed paste prestage=" + prestage + " " + conds);
                if (prestage)
                {
                    PlayerAction_Build ab = GameMain.mainPlayer.controller.actionBuild;
                    paste.ActiveColliders(ab.model);
                    valid = paste.CheckBuildConditions();
                    paste.DeterminePreviews();
                    paste.DeactiveColliders(ab.model);
                    PasteConditions(paste, out conds);
                    Log("mixed paste CheckBuildConditions=" + valid + " result=" + paste.result + " bpCursor=" + paste.bpCursor + " " + conds);
                }
                Check("mixed blueprint paste reaches valid native build previews",
                    prestage && valid, "prestage=" + prestage + " valid=" + valid + " bpCursor=" + paste.bpCursor + " " + conds);
                if (prestage && valid)
                {
                    _mixedPasteLiveBefore = CountLiveCopyable(factory, rt);
                    _mixedPasteTotalBefore = CountProto(factory, 2003, true, true);
                    paste.CreatePrebuilds();
                    int forcedMixed = ForceFinishPrebuilds(factory, 2003);
                    if (forcedMixed > 0) Log("mixed paste fixture: forced finish prebuilds=" + forcedMixed);
                    int totalAfter = CountProto(factory, 2003, true, true);
                    Type recType = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
                    var rawIds = (System.Collections.IEnumerable)recType.GetProperty("CapturedIds", BindingFlags.Public | BindingFlags.Static).GetValue(null, null);
                    var planted = new List<int>();
                    if (rawIds != null) foreach (int id in rawIds) planted.Add(id);
                    _mixedPasteLiveAfter = CountLiveCopyable(factory, rt);
                    _mixedPasteIds = planted.ToArray();
                    Log("mixed paste CreatePrebuilds: proto2003 " + _mixedPasteTotalBefore + "->" + totalAfter +
                        " entities=" + CountProto(factory, 2003, true, false) + " prebuilds=" + CountProto(factory, 2003, false, true) +
                        " planted=" + string.Join(",", planted) + " liveCopyable=" + _mixedPasteLiveBefore + "->" + _mixedPasteLiveAfter);
                }
                return prestage && valid;
            }
            catch (Exception e) { Log("mixed paste setup exception: " + e); return false; }
            finally
            {
                try { paste.ResetStatesOnClose(); } catch { }
                try { paste.ClearErrorMessage(true); } catch { }
                paste.blueprint = previousBlueprint;
                paste.blueprintPath = previousPath;
            }
        }

        private void RunMixedPasteChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            PlanetFactory factory = GameMain.localPlanet.factory;
            int entities = CountProto(factory, 2003, true, false);
            int prebuilds = CountProto(factory, 2003, false, true);
            int total = CountProto(factory, 2003, true, true);
            Check("mixed paste creates the real belt and not a prebuild",
                total == _mixedPasteTotalBefore + 1 && entities >= 1 && prebuilds == 0,
                "before=" + _mixedPasteTotalBefore + " after total=" + total + " entities=" + entities + " prebuilds=" + prebuilds);
            int live = CountLiveCopyable(factory, rt);
            int decor = _mixedDecorProtos.Length;
            Check("mixed paste plants every decoration placeholder without extra vegetation",
                _mixedPasteIds.Length == decor && live == _mixedPasteLiveBefore + decor,
                "captured=" + _mixedPasteIds.Length + " expectedDecor=" + decor + " liveCopyable=" + _mixedPasteLiveBefore + "->" + live);
            var actualProtos = new List<int>();
            int liveOk = 0, linked = 0;
            for (int i = 0; i < _mixedPasteIds.Length; i++)
            {
                int id = _mixedPasteIds[i];
                if (id <= 0 || id >= factory.vegeCursor || id >= factory.vegePool.Length || factory.vegePool[id].id != id) continue;
                liveOk++;
                VegeData v = factory.vegePool[id];
                actualProtos.Add(v.protoId);
                if (v.modelId > 0 && v.colliderId > 0) linked++;
            }
            var want = new List<int>(_mixedDecorProtos); actualProtos.Sort(); want.Sort();
            bool sameProtos = actualProtos.Count == want.Count;
            if (sameProtos) for (int i = 0; i < want.Count; i++) if (actualProtos[i] != want[i]) { sameProtos = false; break; }
            Check("mixed-pasted decorations are live with expected protos and model/collider links",
                liveOk == decor && linked == decor && sameProtos,
                "live=" + liveOk + "/" + decor + " linked=" + linked + " protos=" + string.Join(",", actualProtos) +
                " expected=" + string.Join(",", _mixedDecorProtos) + " same=" + sameProtos);
            Log("DONE mixed paste: entities=" + entities + " prebuilds=" + prebuilds + " planted=" + string.Join(",", _mixedPasteIds) + " liveCopyable=" + live);
            BeginMixedUndo();
        }

        private void BeginMixedUndo()
        {
            Assembly mod = ModAssembly();
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            object hist = StaticCall(um, "GetCurrentPlayerData");
            _mixedUndoStackBeforeUndo = StackCount(hist, "undoStack");
            _mixedRedoStackBeforeUndo = StackCount(hist, "redoStack");
            Log("mixed Undo requested: stack undo=" + _mixedUndoStackBeforeUndo + " redo=" + _mixedRedoStackBeforeUndo +
                " planted=" + string.Join(",", _mixedPasteIds));
            StaticCall(um, "TryUndo");
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            _mixedUndoTriggered = _mixedUndoStackBeforeUndo > 0 && _mixedRedoStackBeforeUndo == 0 &&
                undoN == _mixedUndoStackBeforeUndo - 1 && redoN == _mixedRedoStackBeforeUndo + 1;
            Log("mixed Undo returned: stack undo=" + undoN + " redo=" + redoN + " recognized=" + _mixedUndoTriggered);
        }

        private void RunMixedUndoChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            PlanetFactory factory = GameMain.localPlanet.factory;
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            int total = CountProto(factory, 2003, true, true);
            int prebuilds = CountProto(factory, 2003, false, true);
            int live = CountLiveCopyable(factory, rt);
            int oldAlive = 0;
            for (int i = 0; i < _mixedPasteIds.Length; i++)
            {
                int id = _mixedPasteIds[i];
                if (id > 0 && id < factory.vegeCursor && id < factory.vegePool.Length && factory.vegePool[id].id == id) oldAlive++;
            }
            _mixedUndoVerified = _mixedUndoTriggered && total == 0 && prebuilds == 0 &&
                live == _mixedPasteLiveBefore && oldAlive == 0 &&
                undoN == _mixedUndoStackBeforeUndo - 1 && redoN == _mixedRedoStackBeforeUndo + 1;
            Check("mixed-paste Undo removes both the real belt and its planted decorations",
                _mixedUndoVerified,
                "proto2003 total=" + total + " prebuilds=" + prebuilds + " oldPlantedAlive=" + oldAlive +
                " liveCopyable=" + _mixedPasteLiveBefore + "->" + live + " undo=" + _mixedUndoStackBeforeUndo + "->" + undoN +
                " redo=" + _mixedRedoStackBeforeUndo + "->" + redoN);
        }

        private void BeginMixedRedo()
        {
            Assembly mod = ModAssembly();
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            object hist = StaticCall(um, "GetCurrentPlayerData");
            _mixedUndoStackBeforeRedo = StackCount(hist, "undoStack");
            _mixedRedoStackBeforeRedo = StackCount(hist, "redoStack");
            Log("mixed Redo requested: stack undo=" + _mixedUndoStackBeforeRedo + " redo=" + _mixedRedoStackBeforeRedo);
            StaticCall(um, "TryRedo");
            int forcedRedo = ForceFinishPrebuilds(GameMain.localPlanet.factory, 2003);
            if (forcedRedo > 0) Log("mixed Redo: forced finish prebuilds=" + forcedRedo);
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            Log("mixed Redo returned: stack undo=" + undoN + " redo=" + redoN +
                " proto2003=" + CountProto(GameMain.localPlanet.factory, 2003, true, true) +
                " liveCopyable=" + CountLiveCopyable(GameMain.localPlanet.factory, ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime")));
        }

        private void RunMixedRedoChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type recType = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
            PlanetFactory factory = GameMain.localPlanet.factory;
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            int total = CountProto(factory, 2003, true, true);
            int prebuilds = CountProto(factory, 2003, false, true);
            int live = CountLiveCopyable(factory, rt);
            var rawIds = (System.Collections.IEnumerable)recType.GetProperty("CapturedIds", BindingFlags.Public | BindingFlags.Static).GetValue(null, null);
            var planted = new List<int>();
            if (rawIds != null) foreach (int id in rawIds) planted.Add(id);
            var actualProtos = new List<int>();
            int liveOk = 0, linked = 0;
            foreach (int id in planted)
            {
                if (id <= 0 || id >= factory.vegeCursor || id >= factory.vegePool.Length || factory.vegePool[id].id != id) continue;
                liveOk++;
                VegeData v = factory.vegePool[id];
                actualProtos.Add(v.protoId);
                if (v.modelId > 0 && v.colliderId > 0) linked++;
            }
            var want = new List<int>(_mixedDecorProtos); actualProtos.Sort(); want.Sort();
            bool sameProtos = actualProtos.Count == want.Count;
            if (sameProtos) for (int i = 0; i < want.Count; i++) if (actualProtos[i] != want[i]) { sameProtos = false; break; }
            int decor = _mixedDecorProtos.Length;
            _mixedRedoIds = planted.ToArray();
            _mixedRedoVerified = total == 1 && prebuilds == 0 && live == _mixedPasteLiveBefore + decor && planted.Count == decor &&
                liveOk == decor && linked == decor && sameProtos &&
                undoN == _mixedUndoStackBeforeRedo + 1 && redoN == _mixedRedoStackBeforeRedo - 1;
            Check("mixed-paste Redo rebuilds the real belt and replants its decorations",
                _mixedRedoVerified,
                "proto2003 total=" + total + " prebuilds=" + prebuilds + " liveCopyable=" + _mixedPasteLiveBefore + "->" + live +
                " captured=" + string.Join(",", planted) + " live=" + liveOk + "/" + decor + " linked=" + linked +
                " protos=" + string.Join(",", actualProtos) + " same=" + sameProtos +
                " undo=" + _mixedUndoStackBeforeRedo + "->" + undoN + " redo=" + _mixedRedoStackBeforeRedo + "->" + redoN);
            Log("DONE mixed Undo/Redo: planted before=" + string.Join(",", _mixedPasteIds) + " after=" + string.Join(",", planted) +
                " liveCopyable=" + live + " proto2003=" + total);
        }

        private bool BeginMixedSecondUndo()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            PlanetFactory factory = GameMain.localPlanet.factory;
            int trackedProto = 0;
            for (int i = 0; i < _mixedRedoIds.Length; i++)
            {
                int id = _mixedRedoIds[i];
                if (id > 0 && id < factory.vegeCursor && id < factory.vegePool.Length && factory.vegePool[id].id == id)
                { trackedProto = factory.vegePool[id].protoId; break; }
            }
            // Take a fresh snapshot of a natural live plant of the same proto far from the belt.
            // Restoring it creates a distinct later id; sharing a restored old snapshot position
            // with the paste area would let the real Redo's belt placement clear that fixture.
            object witnessSnap = null;
            int sourceWitnessId = 0;
            MethodInfo cap = null;
            foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                if (m.Name == "TryCaptureVegetation" && m.GetParameters().Length == 3) { cap = m; break; }
            float farDist = 0f;
            if (cap != null && trackedProto != 0)
            {
                int limit = Math.Min(factory.vegeCursor, factory.vegePool.Length);
                for (int id = 1; id < limit; id++)
                {
                    VegeData v = factory.vegePool[id];
                    if (v.id != id || v.protoId != trackedProto) continue;
                    float d = Dist(v.pos, _buildingAnchor);
                    if (d <= 15f || d <= farDist) continue;
                    object[] probe = { factory, id, null };
                    if ((bool)cap.Invoke(null, probe) && probe[2] != null)
                    {
                        witnessSnap = probe[2]; sourceWitnessId = id; farDist = d;
                        if (d >= 30f) break;
                    }
                }
            }
            if (trackedProto == 0 || witnessSnap == null)
            {
                Log("mixed witness fixture unavailable: trackedProto=" + trackedProto + " sourceFound=" + (witnessSnap != null));
                return false;
            }
            MethodInfo rest = null;
            foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                if (m.Name == "RestoreVegetation" && m.GetParameters().Length == 3) { rest = m; break; }
            object[] args = { factory, witnessSnap, null };
            bool restored = rest != null && (bool)rest.Invoke(null, args) && args[2] is int;
            _mixedWitnessId = restored ? (int)args[2] : 0;
            _mixedWitnessProto = FieldOf<short>(witnessSnap, "ProtoId");
            int live = CountLiveCopyable(factory, rt);
            int expectedLive = _mixedPasteLiveBefore + _mixedDecorProtos.Length + 1;
            Log("mixed witness fixture: sourceId=" + sourceWitnessId + " distance=" + farDist.ToString("F1") + " restored=" + restored +
                " id=" + _mixedWitnessId + " proto=" + _mixedWitnessProto +
                " trackedProto=" + trackedProto + " sameType=" + (trackedProto == _mixedWitnessProto) +
                " trackedIds=" + string.Join(",", _mixedRedoIds) + " liveCopyable=" + live + "/" + expectedLive);
            if (!restored || _mixedWitnessId <= 0 || trackedProto != _mixedWitnessProto || live != expectedLive) return false;

            object hist = StaticCall(um, "GetCurrentPlayerData");
            _mixedSecondUndoBefore = StackCount(hist, "undoStack");
            _mixedSecondRedoBefore = StackCount(hist, "redoStack");
            Log("second mixed Undo requested: stack undo=" + _mixedSecondUndoBefore + " redo=" + _mixedSecondRedoBefore +
                " tracked=" + string.Join(",", _mixedRedoIds) + " witness=" + _mixedWitnessId);
            StaticCall(um, "TryUndo");
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            bool triggered = _mixedSecondUndoBefore > 0 && _mixedSecondRedoBefore == 0 &&
                undoN == _mixedSecondUndoBefore - 1 && redoN == _mixedSecondRedoBefore + 1;
            Log("second mixed Undo returned: stack undo=" + undoN + " redo=" + redoN + " recognized=" + triggered);
            return triggered;
        }

        private bool RunMixedSecondUndoChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            PlanetFactory factory = GameMain.localPlanet.factory;
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            int total = CountProto(factory, 2003, true, true);
            int prebuilds = CountProto(factory, 2003, false, true);
            int live = CountLiveCopyable(factory, rt);
            int trackedAlive = 0;
            for (int i = 0; i < _mixedRedoIds.Length; i++)
            {
                int id = _mixedRedoIds[i];
                if (id > 0 && id < factory.vegeCursor && id < factory.vegePool.Length && factory.vegePool[id].id == id) trackedAlive++;
            }
            bool witnessAlive = _mixedWitnessId > 0 && _mixedWitnessId < factory.vegeCursor && _mixedWitnessId < factory.vegePool.Length &&
                factory.vegePool[_mixedWitnessId].id == _mixedWitnessId && factory.vegePool[_mixedWitnessId].protoId == _mixedWitnessProto;
            bool ok = total == 0 && prebuilds == 0 && live == _mixedPasteLiveBefore + 1 && trackedAlive == 0 && witnessAlive &&
                undoN == _mixedSecondUndoBefore - 1 && redoN == _mixedSecondRedoBefore + 1;
            Check("second mixed Undo removes only its tracked pair and keeps a later same-type tree",
                ok,
                "proto2003 total=" + total + " trackedAlive=" + trackedAlive + "/" + _mixedRedoIds.Length +
                " witnessAlive=" + witnessAlive + " witness=" + _mixedWitnessId + "/proto" + _mixedWitnessProto +
                " liveCopyable=" + live + " undo=" + _mixedSecondUndoBefore + "->" + undoN + " redo=" + _mixedSecondRedoBefore + "->" + redoN);
            return ok;
        }

        private void BeginMixedSecondRedo()
        {
            Assembly mod = ModAssembly();
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            object hist = StaticCall(um, "GetCurrentPlayerData");
            _mixedSecondUndoStackBeforeRedo = StackCount(hist, "undoStack");
            _mixedSecondRedoStackBeforeRedo = StackCount(hist, "redoStack");
            Log("second mixed Redo requested: stack undo=" + _mixedSecondUndoStackBeforeRedo + " redo=" + _mixedSecondRedoStackBeforeRedo);
            StaticCall(um, "TryRedo");
            int forcedRedo2 = ForceFinishPrebuilds(GameMain.localPlanet.factory, 2003);
            if (forcedRedo2 > 0) Log("second mixed Redo: forced finish prebuilds=" + forcedRedo2);
            Log("second mixed Redo returned: stack undo=" + StackCount(hist, "undoStack") + " redo=" + StackCount(hist, "redoStack"));
        }

        private void RunMixedSecondRedoChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type recType = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
            PlanetFactory factory = GameMain.localPlanet.factory;
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            int total = CountProto(factory, 2003, true, true);
            int prebuilds = CountProto(factory, 2003, false, true);
            int live = CountLiveCopyable(factory, rt);
            var rawIds = (System.Collections.IEnumerable)recType.GetProperty("CapturedIds", BindingFlags.Public | BindingFlags.Static).GetValue(null, null);
            var planted = new List<int>();
            if (rawIds != null) foreach (int id in rawIds) planted.Add(id);
            var actualProtos = new List<int>();
            int liveOk = 0, linked = 0;
            bool includedWitness = false;
            foreach (int id in planted)
            {
                if (id == _mixedWitnessId) includedWitness = true;
                if (id <= 0 || id >= factory.vegeCursor || id >= factory.vegePool.Length || factory.vegePool[id].id != id) continue;
                liveOk++;
                VegeData v = factory.vegePool[id];
                actualProtos.Add(v.protoId);
                if (v.modelId > 0 && v.colliderId > 0) linked++;
            }
            var want = new List<int>(_mixedDecorProtos); actualProtos.Sort(); want.Sort();
            bool sameProtos = actualProtos.Count == want.Count;
            if (sameProtos) for (int i = 0; i < want.Count; i++) if (actualProtos[i] != want[i]) { sameProtos = false; break; }
            bool witnessAlive = _mixedWitnessId > 0 && _mixedWitnessId < factory.vegeCursor && _mixedWitnessId < factory.vegePool.Length &&
                factory.vegePool[_mixedWitnessId].id == _mixedWitnessId && factory.vegePool[_mixedWitnessId].protoId == _mixedWitnessProto;
            int decor = _mixedDecorProtos.Length;
            bool ok = total == 1 && prebuilds == 0 && live == _mixedPasteLiveBefore + 1 + decor && planted.Count == decor &&
                liveOk == decor && linked == decor && sameProtos && witnessAlive && !includedWitness &&
                undoN == _mixedSecondUndoStackBeforeRedo + 1 && redoN == _mixedSecondRedoStackBeforeRedo - 1;
            Check("second mixed Redo replants only its tracked pair while the witness tree stays live",
                ok,
                "proto2003 total=" + total + " prebuilds=" + prebuilds + " liveCopyable=" + live +
                " captured=" + string.Join(",", planted) + " live=" + liveOk + "/" + decor + " linked=" + linked +
                " protos=" + string.Join(",", actualProtos) + " same=" + sameProtos +
                " witnessAlive=" + witnessAlive + " witnessCaptured=" + includedWitness +
                " undo=" + _mixedSecondUndoStackBeforeRedo + "->" + undoN + " redo=" + _mixedSecondRedoStackBeforeRedo + "->" + redoN);
            Log("DONE second mixed Undo/Redo: tracked=" + string.Join(",", planted) + " witness=" + _mixedWitnessId +
                " liveCopyable=" + live + " proto2003=" + total);
        }

        private void BeginHotDisableForMixedPreview()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Log("hot-disabled mixed preview OFF requested active=" + GetStatic<bool>(rt, "Active") +
                " cfg=" + DecorationConfigValue(cfg));
            SetDecorationConfig(cfg, false);
        }

        private void RunHotDisabledMixedPreviewChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type utils = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type rs = ModType(mod, "BlueprintPlus.Core.RuntimeState");
            Type recType = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
            PlanetFactory factory = GameMain.localPlanet.factory;
            bool active = GetStatic<bool>(rt, "Active");
            bool cfgValue = DecorationConfigValue(cfg);
            bool worldAllowed = GetStatic<bool>(rs, "WorldEditsAllowed");
            int installed = GetStatic<int>(ModType(mod, "BlueprintPlus.Decoration.DecorationPatches"), "InstalledCount");
            bool hasCommitted = (bool)StaticCall(rt, "HasCommittedVegetationSelection");
            int capturedOnDisable = 0;
            foreach (int id in (System.Collections.IEnumerable)recType.GetProperty("CapturedIds", BindingFlags.Public | BindingFlags.Static).GetValue(null, null))
                capturedOnDisable++;
            Check("hot-disabled mixed preview starts with gate closed, cleared recorder and native builds still allowed",
                !active && !cfgValue && worldAllowed && installed == 19 && !hasCommitted && capturedOnDisable == 0,
                "active=" + active + " cfg=" + cfgValue + " worldAllowed=" + worldAllowed + " installed=" + installed +
                " hasCommitted=" + hasCommitted + " capturedOnDisable=" + capturedOnDisable);

            _hotPasteEntities = CountProto(factory, 2003, true, false);
            _hotPastePrebuilds = CountProto(factory, 2003, false, true);
            _hotPasteLive = CountLiveCopyable(factory, rt);
            object hist = StaticCall(um, "GetCurrentPlayerData");
            _hotPasteUndo = StackCount(hist, "undoStack");
            _hotPasteRedo = StackCount(hist, "redoStack");
            var beforeIds = new List<int>();
            foreach (int id in (System.Collections.IEnumerable)recType.GetProperty("CapturedIds", BindingFlags.Public | BindingFlags.Static).GetValue(null, null))
                beforeIds.Add(id);
            _hotPasteCaptured = beforeIds.ToArray();

            BlueprintData mixed = BlueprintData.CreateNew(_mixedWireText);
            BuildTool_BlueprintPaste paste = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            BlueprintData previousBlueprint = paste.blueprint;
            string previousPath = paste.blueprintPath;
            bool prestage = false, valid = false;
            int previewCount = -1, failedPreviewCount = 0;
            string conditions = "";
            try
            {
                StaticCall(utils, "InitTool", paste);
                MethodInfo open = AccessTools.Method(paste.GetType(), "_OnOpen");
                if (open == null) throw new MissingMethodException("BuildTool_BlueprintPaste._OnOpen");
                open.Invoke(paste, null);
                paste.yaw = 0f;
                Array.Clear(paste.dotsSnapped, 0, paste.dotsSnapped.Length);
                paste.dotsSnapped[0] = _buildingAnchor;
                paste.dotsCursor = 1;
                paste.blueprint = mixed;
                paste.cursorValid = true;
                paste.GenerateBlueprintGratBoxes();
                paste.DeterminePreviewsPrestage(true);
                previewCount = paste.bpCursor;
                prestage = paste.CheckBuildConditionsPrestage();
                if (prestage)
                {
                    PlayerAction_Build ab = GameMain.mainPlayer.controller.actionBuild;
                    paste.ActiveColliders(ab.model);
                    valid = paste.CheckBuildConditions();
                    for (int i = 0; i < Math.Min(paste.bpCursor, paste.bpPool.Length); i++)
                        if (paste.bpPool[i] != null && paste.bpPool[i].condition == EBuildCondition.Failure) failedPreviewCount++;
                    PasteConditions(paste, out conditions);
                    paste.DeterminePreviews();
                    paste.DeactiveColliders(ab.model);
                }
            }
            catch (Exception e) { Log("hot-disabled mixed preview exception: " + e); }
            finally
            {
                try { paste.ResetStatesOnClose(); } catch { }
                try { paste.ClearErrorMessage(true); } catch { }
                paste.blueprint = previousBlueprint;
                paste.blueprintPath = previousPath;
            }
            int decor = _mixedDecorProtos.Length;
            _hotPastePreviewVerified = prestage && !valid && previewCount == mixed.buildings.Length &&
                failedPreviewCount == decor && !paste.result.HasFlag(EBlueprintPasteResult.HasReform);
            Check("hot-disabled mixed preview is rejected with every decoration placeholder failed",
                _hotPastePreviewVerified,
                "prestage=" + prestage + " valid=" + valid + " bpCursor=" + previewCount + " failedPreviews=" + failedPreviewCount +
                "/" + decor + " conditions=[" + conditions + "]");

            int entities = CountProto(factory, 2003, true, false);
            int prebuilds = CountProto(factory, 2003, false, true);
            int live = CountLiveCopyable(factory, rt);
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            var afterIds = new List<int>();
            foreach (int id in (System.Collections.IEnumerable)recType.GetProperty("CapturedIds", BindingFlags.Public | BindingFlags.Static).GetValue(null, null))
                afterIds.Add(id);
            bool sameCapture = afterIds.Count == _hotPasteCaptured.Length;
            if (sameCapture) for (int i = 0; i < afterIds.Count; i++) if (afterIds[i] != _hotPasteCaptured[i]) { sameCapture = false; break; }
            _hotPasteNoSideEffects = entities == _hotPasteEntities && prebuilds == _hotPastePrebuilds && live == _hotPasteLive &&
                undoN == _hotPasteUndo && redoN == _hotPasteRedo && sameCapture;
            Check("hot-disabled mixed preview creates no belt or vegetation and leaves undo and recorder empty",
                _hotPasteNoSideEffects,
                "entities=" + _hotPasteEntities + "->" + entities + " prebuilds=" + _hotPastePrebuilds + "->" + prebuilds +
                " liveCopyable=" + _hotPasteLive + "->" + live + " undo=" + _hotPasteUndo + "->" + undoN +
                " redo=" + _hotPasteRedo + "->" + redoN + " captured=" + string.Join(",", afterIds) + " same=" + sameCapture);
            Log("hot-disabled mixed preview ON requested after checks");
            SetDecorationConfig(cfg, true);
        }

        private void RunHotReenabledMixedStateChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type rs = ModType(mod, "BlueprintPlus.Core.RuntimeState");
            Type recType = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
            PlanetFactory factory = GameMain.localPlanet.factory;
            bool active = GetStatic<bool>(rt, "Active");
            bool cfgValue = DecorationConfigValue(cfg);
            bool worldAllowed = GetStatic<bool>(rs, "WorldEditsAllowed");
            int installed = GetStatic<int>(ModType(mod, "BlueprintPlus.Decoration.DecorationPatches"), "InstalledCount");
            int entities = CountProto(factory, 2003, true, false);
            int prebuilds = CountProto(factory, 2003, false, true);
            int live = CountLiveCopyable(factory, rt);
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            bool witnessAlive = _mixedWitnessId > 0 && factory.vegePool[_mixedWitnessId].id == _mixedWitnessId &&
                factory.vegePool[_mixedWitnessId].protoId == _mixedWitnessProto;
            var captured = new List<int>();
            foreach (int id in (System.Collections.IEnumerable)recType.GetProperty("CapturedIds", BindingFlags.Public | BindingFlags.Static).GetValue(null, null))
                captured.Add(id);
            bool sameCapture = captured.Count == _hotPasteCaptured.Length;
            if (sameCapture) for (int i = 0; i < captured.Count; i++) if (captured[i] != _hotPasteCaptured[i]) { sameCapture = false; break; }
            bool ok = _hotPastePreviewVerified && _hotPasteNoSideEffects && active && cfgValue && worldAllowed && installed == 19 &&
                entities == _hotPasteEntities && prebuilds == _hotPastePrebuilds && live == _hotPasteLive &&
                undoN == _hotPasteUndo && redoN == _hotPasteRedo && sameCapture && witnessAlive;
            Check("hot-reenabled mixed state has no residue and keeps prior belt, vegetation, undo and witness intact",
                ok,
                "previewRejected=" + _hotPastePreviewVerified + " noSideEffects=" + _hotPasteNoSideEffects +
                " active=" + active + " cfg=" + cfgValue + " worldAllowed=" + worldAllowed + " installed=" + installed +
                " entities=" + entities + "/" + _hotPasteEntities + " prebuilds=" + prebuilds + "/" + _hotPastePrebuilds +
                " liveCopyable=" + live + "/" + _hotPasteLive + " undo=" + undoN + "/" + _hotPasteUndo +
                " redo=" + redoN + "/" + _hotPasteRedo + " captured=" + string.Join(",", captured) + " same=" + sameCapture +
                " witnessAlive=" + witnessAlive);
        }

        private void RunEnabledBlockedMixedChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type rs = ModType(mod, "BlueprintPlus.Core.RuntimeState");
            Type utils = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type recType = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
            PlanetFactory factory = GameMain.localPlanet.factory;
            bool active = GetStatic<bool>(rt, "Active");
            bool cfgValue = DecorationConfigValue(cfg);
            bool worldAllowed = GetStatic<bool>(rs, "WorldEditsAllowed");
            int installed = GetStatic<int>(ModType(mod, "BlueprintPlus.Decoration.DecorationPatches"), "InstalledCount");
            int liveBefore = CountLiveCopyable(factory, rt);
            int beltEntitiesBefore = CountProto(factory, 2003, true, false);
            int beltPrebuildsBefore = CountProto(factory, 2003, false, true);
            int beltTotalBefore = CountProto(factory, 2003, true, true);
            int storageEntitiesBefore = CountProto(factory, 2101, true, false);
            int storagePrebuildsBefore = CountProto(factory, 2101, false, true);
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int undoBefore = StackCount(hist, "undoStack"), redoBefore = StackCount(hist, "redoStack");
            var capturedBefore = new List<int>();
            foreach (int id in (System.Collections.IEnumerable)recType.GetProperty("CapturedIds", BindingFlags.Public | BindingFlags.Static).GetValue(null, null))
                capturedBefore.Add(id);

            // Negative fixture only: take the real product-generated mixed wire and replace its
            // single real belt entry with a native small-storage prototype at the same transform.
            // The two decoration placeholders and wire topology remain untouched.
            BlueprintData blocked = BlueprintData.CreateNew(_mixedWireText);
            int realCount = 0, decorCountBefore = 0, changed = 0;
            foreach (BlueprintBuilding b in blocked.buildings)
            {
                if ((bool)StaticCall(rt, "IsPlaceholder", b)) { decorCountBefore++; continue; }
                realCount++;
                if (changed++ != 0) continue;
                PrefabDesc pd = LDB.items.Select(2101).prefabDesc;
                Log("blocked fixture real entry: item=" + b.itemId + " model=" + b.modelIndex + " -> item=2101 model=" + pd.modelIndex);
                b.itemId = 2101;
                b.modelIndex = (short)pd.modelIndex;
                b.parameters = new int[0];
                b.inputObj = null; b.outputObj = null;
                b.pitch = 0f; b.pitch2 = 0f; b.tilt = 0f; b.tilt2 = 0f;
            }
            bool fixtureWellFormed = blocked.isValid && blocked.buildings.Length == 3 && changed == 1 && realCount == 1 && decorCountBefore == 2;

            BuildTool_BlueprintPaste paste = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            BlueprintData previousBlueprint = paste.blueprint;
            string previousPath = paste.blueprintPath;
            bool prestage = false, valid = true, recoveryPrestage = false, recoveryValid = false;
            int previewCount = -1, firstItem = -1, decorPreviews = 0, recoveryCount = -1;
            string conditions = "", recoveryConditions = "";
            try
            {
                StaticCall(utils, "InitTool", paste);
                MethodInfo open = AccessTools.Method(paste.GetType(), "_OnOpen");
                if (open == null) throw new MissingMethodException("BuildTool_BlueprintPaste._OnOpen");
                open.Invoke(paste, null);
                paste.yaw = 0f;
                Array.Clear(paste.dotsSnapped, 0, paste.dotsSnapped.Length);
                paste.dotsSnapped[0] = _buildingAnchor;
                paste.dotsCursor = 1;
                paste.blueprint = blocked;
                paste.cursorValid = true;
                paste.ClearErrorMessage(true);
                paste.GenerateBlueprintGratBoxes();
                paste.DeterminePreviewsPrestage(true);
                previewCount = paste.bpCursor;
                try
                {
                    for (int i = 0; i < Math.Min(previewCount, paste.bpPool.Length); i++)
                    {
                        BuildPreview dbgBp = paste.bpPool[i];
                        if (dbgBp == null) continue;
                        Log("blocked preview[" + i + "] item=" + (dbgBp.item != null ? dbgBp.item.ID.ToString() : "null") +
                            " lpos=" + dbgBp.lpos.x.ToString("0.000") + "," + dbgBp.lpos.y.ToString("0.000") + "," + dbgBp.lpos.z.ToString("0.000") +
                            " cond=" + dbgBp.condition + " dAnchor=" + Vector3.Distance(dbgBp.lpos, _buildingAnchor).ToString("0.000"));
                    }
                    int vc = Math.Min(factory.vegeCursor, factory.vegePool.Length);
                    for (int i = 1; i < vc; i++)
                    {
                        if (factory.vegePool[i].id != i) continue;
                        float dist = Vector3.Distance(factory.vegePool[i].pos, _buildingAnchor);
                        if (dist < 6f) Log("blocked nearby vege id=" + i + " proto=" + factory.vegePool[i].protoId + " dist=" + dist.ToString("0.000") + " pos=" + factory.vegePool[i].pos.x.ToString("0.000") + "," + factory.vegePool[i].pos.y.ToString("0.000") + "," + factory.vegePool[i].pos.z.ToString("0.000"));
                    }
                }
                catch (Exception dbgE) { Log("blocked diag failed: " + dbgE.Message); }
                for (int i = 0; i < Math.Min(previewCount, paste.bpPool.Length); i++)
                {
                    BuildPreview bp = paste.bpPool[i];
                    if (bp == null || bp.item == null) continue;
                    if (i == 0) firstItem = bp.item.ID;
                    else if (bp.item.ID == 1099) decorPreviews++;
                }
                prestage = paste.CheckBuildConditionsPrestage();
                if (prestage)
                {
                    PlayerAction_Build ab = GameMain.mainPlayer.controller.actionBuild;
                    paste.ActiveColliders(ab.model);
                    try
                    {
                        valid = paste.CheckBuildConditions();
                        PasteConditions(paste, out conditions);
                        paste.DeterminePreviews();
                    }
                    finally { paste.DeactiveColliders(ab.model); }
                }
                Check("enabled blocked-mixed fixture starts active with one native storage and two decoration previews",
                    active && cfgValue && worldAllowed && installed == 19 && fixtureWellFormed && prestage && previewCount == 3 && firstItem == 2101 && decorPreviews == 2,
                    "active=" + active + " cfg=" + cfgValue + " worldAllowed=" + worldAllowed + " installed=" + installed +
                    " wireValid=" + blocked.isValid + " entries=" + blocked.buildings.Length + " realChanged=" + changed +
                    " liveCopyable=" + liveBefore + " prestage=" + prestage + " bpCursor=" + previewCount + " firstItem=" + firstItem +
                    " decorPreviews=" + decorPreviews + " storagePreviewConditions=[" + conditions + "]");
                bool storageFailedNative = conditions == "0:NeedGround 1:Ok 2:Ok " || conditions == "0:Collide 1:Ok 2:Ok ";
                Check("enabled mixed preview is rejected when the real entry fails a native precondition and placeholders stay Ok",
                    prestage && !valid && previewCount == 3 && firstItem == 2101 && decorPreviews == 2 && storageFailedNative,
                    "prestage=" + prestage + " productValid=" + valid + " previewItems=" + firstItem + "+" + decorPreviews + "x1099 conditions=[" + conditions + "]");

                int live = CountLiveCopyable(factory, rt);
                int beltEntities = CountProto(factory, 2003, true, false);
                int beltPrebuilds = CountProto(factory, 2003, false, true);
                int beltTotal = CountProto(factory, 2003, true, true);
                int storageEntities = CountProto(factory, 2101, true, false);
                int storagePrebuilds = CountProto(factory, 2101, false, true);
                int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
                var capturedAfter = new List<int>();
                foreach (int id in (System.Collections.IEnumerable)recType.GetProperty("CapturedIds", BindingFlags.Public | BindingFlags.Static).GetValue(null, null))
                    capturedAfter.Add(id);
                bool sameCapture = capturedAfter.Count == capturedBefore.Count;
                if (sameCapture) for (int i = 0; i < capturedAfter.Count; i++) if (capturedAfter[i] != capturedBefore[i]) { sameCapture = false; break; }
                bool noWrites = storageEntities == storageEntitiesBefore && storagePrebuilds == storagePrebuildsBefore &&
                    storageEntities == 0 && storagePrebuilds == 0 &&
                    beltEntities == beltEntitiesBefore && beltPrebuilds == beltPrebuildsBefore && beltTotal == beltTotalBefore &&
                    beltEntities == 1 && beltPrebuilds == 0 && live == liveBefore && live == 4284 &&
                    undoN == undoBefore && redoN == redoBefore && undoN == 2 && redoN == 0 && sameCapture && capturedAfter.Count == 0;
                Check("rejected enabled mixed preview creates no storage, prebuild or vegetation and leaves undo and recorder empty",
                    noWrites,
                    "storageEntities=" + storageEntitiesBefore + "->" + storageEntities + " storagePrebuilds=" + storagePrebuildsBefore + "->" + storagePrebuilds +
                    " beltEntities=" + beltEntitiesBefore + "->" + beltEntities + " beltPrebuilds=" + beltPrebuildsBefore + "->" + beltPrebuilds +
                    " liveCopyable=" + liveBefore + "->" + live + " undo=" + undoBefore + "->" + undoN + " redo=" + redoBefore + "->" + redoN +
                    " captured=" + string.Join(",", capturedAfter) + " same=" + sameCapture);

                // Recovery: after the rejected attempt, the original unmodified mixed wire must still preview natively.
                BlueprintData original = BlueprintData.CreateNew(_mixedWireText);
                paste.ClearErrorMessage(true);
                paste.yaw = 0f;
                Array.Clear(paste.dotsSnapped, 0, paste.dotsSnapped.Length);
                paste.dotsSnapped[0] = _buildingAnchor;
                paste.dotsCursor = 1;
                paste.blueprint = original;
                paste.cursorValid = true;
                paste.GenerateBlueprintGratBoxes();
                paste.DeterminePreviewsPrestage(true);
                recoveryCount = paste.bpCursor;
                recoveryPrestage = paste.CheckBuildConditionsPrestage();
                if (recoveryPrestage)
                {
                    PlayerAction_Build ab = GameMain.mainPlayer.controller.actionBuild;
                    paste.ActiveColliders(ab.model);
                    try
                    {
                        recoveryValid = paste.CheckBuildConditions();
                        PasteConditions(paste, out recoveryConditions);
                        paste.DeterminePreviews();
                    }
                    finally { paste.DeactiveColliders(ab.model); }
                }
                int liveAfterRecovery = CountLiveCopyable(factory, rt);
                int undoAfterRecovery = StackCount(hist, "undoStack"), redoAfterRecovery = StackCount(hist, "redoStack");
                bool recoveryClean = CountProto(factory, 2101, true, true) == 0 && CountProto(factory, 2003, true, false) == 1 &&
                    CountProto(factory, 2003, false, true) == 0 && liveAfterRecovery == liveBefore && undoAfterRecovery == undoBefore && redoAfterRecovery == redoBefore;
                Check("enabled mixed preview recovers after rejection: original wire is valid and world counts remain unchanged",
                    recoveryPrestage && recoveryValid && recoveryCount == 3 && recoveryConditions == "0:Ok 1:Ok 2:Ok " && recoveryClean,
                    "recoveryPrestage=" + recoveryPrestage + " recoveryValid=" + recoveryValid + " bpCursor=" + recoveryCount +
                    " conditions=[" + recoveryConditions + "] liveCopyable=" + liveAfterRecovery + " undo=" + undoAfterRecovery + " redo=" + redoAfterRecovery +
                    " storageEntitiesOrPrebuilds=" + CountProto(factory, 2101, true, true) + " beltEntities=" + CountProto(factory, 2003, true, false));
            }
            catch (Exception e)
            {
                Check("enabled rejected-mixed preview and recovery complete without exception", false, e.ToString());
            }
            finally
            {
                try { paste.ResetStatesOnClose(); } catch { }
                try { paste.ClearErrorMessage(true); } catch { }
                paste.blueprint = previousBlueprint;
                paste.blueprintPath = previousPath;
            }
        }

        private BlueprintData CreateBlockedMixedFixtureForForce()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            BlueprintData blocked = BlueprintData.CreateNew(_mixedWireText);
            foreach (BlueprintBuilding b in blocked.buildings)
            {
                if ((bool)StaticCall(rt, "IsPlaceholder", b)) continue;
                PrefabDesc pd = LDB.items.Select(2101).prefabDesc;
                b.itemId = 2101;
                b.modelIndex = (short)pd.modelIndex;
                b.parameters = new int[0];
                b.inputObj = null;
                b.outputObj = null;
                b.pitch = 0f;
                b.pitch2 = 0f;
                b.tilt = 0f;
                b.tilt2 = 0f;
                break;
            }
            // CreateNew(wire) leaves optional metadata strings null; a blueprint loaded
            // from disk has them set. Fill them so the real redo Clone behaves normally.
            if (blocked.shortDesc == null) blocked.shortDesc = "";
            if (blocked.author == null) blocked.author = "";
            if (blocked.customVersion == null) blocked.customVersion = "";
            if (blocked.externalFields == null) blocked.externalFields = "";
            if (blocked.desc == null) blocked.desc = "";
            if (blocked.gameVersion == null) blocked.gameVersion = "";
            return blocked;
        }

        private static int[] ReadRecorderInts(Type recType, string property)
        {
            var list = new List<int>();
            PropertyInfo p = recType.GetProperty(property, BindingFlags.Public | BindingFlags.Static);
            System.Collections.IEnumerable raw = p == null ? null : p.GetValue(null, null) as System.Collections.IEnumerable;
            if (raw != null) foreach (int id in raw) list.Add(id);
            return list.ToArray();
        }

        private static int CountAliveIds(PlanetFactory factory, int[] ids)
        {
            int alive = 0;
            for (int i = 0; i < ids.Length; i++)
            {
                int id = ids[i];
                if (id > 0 && id < factory.vegeCursor && id < factory.vegePool.Length && factory.vegePool[id].id == id) alive++;
            }
            return alive;
        }

        private static bool SameProtos(List<int> actual, int[] expected)
        {
            var want = new List<int>(expected);
            actual.Sort();
            want.Sort();
            if (actual.Count != want.Count) return false;
            for (int i = 0; i < want.Count; i++) if (actual[i] != want[i]) return false;
            return true;
        }

        private bool BeginEnabledForcePaste()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type rs = ModType(mod, "BlueprintPlus.Core.RuntimeState");
            Type utils = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type recType = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
            PlanetFactory factory = GameMain.localPlanet.factory;
            BlueprintData blocked = CreateBlockedMixedFixtureForForce();
            BuildTool_BlueprintPaste paste = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            BlueprintData previousBlueprint = paste.blueprint;
            string previousPath = paste.blueprintPath;
            bool active = GetStatic<bool>(rt, "Active");
            bool cfgValue = DecorationConfigValue(cfg);
            bool worldAllowed = GetStatic<bool>(rs, "WorldEditsAllowed");
            int installed = GetStatic<int>(ModType(mod, "BlueprintPlus.Decoration.DecorationPatches"), "InstalledCount");
            object hist = StaticCall(um, "GetCurrentPlayerData");
            try
            {
                StaticCall(utils, "InitTool", paste);
                MethodInfo open = AccessTools.Method(paste.GetType(), "_OnOpen");
                if (open == null) throw new MissingMethodException("BuildTool_BlueprintPaste._OnOpen");
                open.Invoke(paste, null);
                paste.yaw = 0f;
                Array.Clear(paste.dotsSnapped, 0, paste.dotsSnapped.Length);
                paste.dotsSnapped[0] = _buildingAnchor;
                paste.dotsCursor = 1;
                paste.blueprint = blocked;
                paste.cursorValid = true;
                paste.ClearErrorMessage(true);
                paste.GenerateBlueprintGratBoxes();
                paste.DeterminePreviewsPrestage(true);
                bool prestage = paste.CheckBuildConditionsPrestage();
                bool valid = false;
                string conditions = "";
                if (prestage)
                {
                    PlayerAction_Build ab = GameMain.mainPlayer.controller.actionBuild;
                    paste.ActiveColliders(ab.model);
                    try
                    {
                        valid = paste.CheckBuildConditions();
                        PasteConditions(paste, out conditions);
                        paste.DeterminePreviews();
                    }
                    finally { paste.DeactiveColliders(ab.model); }
                }
                int decor = _mixedDecorProtos.Length;
                bool forceStorageFailedNative = conditions == "0:NeedGround 1:Ok 2:Ok " || conditions == "0:Collide 1:Ok 2:Ok ";
                _forcePreviewVerified = active && cfgValue && worldAllowed && installed == 19 && blocked.isValid &&
                    blocked.buildings.Length == 3 && prestage && !valid && paste.bpCursor == 3 &&
                    forceStorageFailedNative;
                Check("enabled force-paste fixture starts active with rejected storage and two valid decorations",
                    _forcePreviewVerified,
                    "active=" + active + " cfg=" + cfgValue + " worldAllowed=" + worldAllowed + " installed=" + installed +
                    " wireValid=" + blocked.isValid + " entries=" + blocked.buildings.Length + " prestage=" + prestage +
                    " nativeValid=" + valid + " bpCursor=" + paste.bpCursor + " conditions=[" + conditions + "]");

                _forceLiveBefore = CountLiveCopyable(factory, rt);
                _forceUndoBefore = StackCount(hist, "undoStack");
                _forceRedoBefore = StackCount(hist, "redoStack");
                _forceBeltBefore = CountProto(factory, 2003, true, true);
                _forceStorageBefore = CountProto(factory, 2101, true, true);
                Log("force enabled calling PasteForceDown: active=" + active + " live=" + _forceLiveBefore +
                    " undo=" + _forceUndoBefore + " redo=" + _forceRedoBefore + " belt=" + _forceBeltBefore + " storage=" + _forceStorageBefore);
                paste.PasteForceDown();

                int live = CountLiveCopyable(factory, rt);
                int beltTotal = CountProto(factory, 2003, true, true);
                int storageEntities = CountProto(factory, 2101, true, false);
                int storagePrebuilds = CountProto(factory, 2101, false, true);
                int proto1099Entities = CountProto(factory, 1099, true, false);
                int proto1099Prebuilds = CountProto(factory, 1099, false, true);
                int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
                _forcePlantedIds = ReadRecorderInts(recType, "CapturedIds");
                _forcePlantedEntries = ReadRecorderInts(recType, "CapturedEntryIndices");
                var actualProtos = new List<int>();
                for (int i = 0; i < _forcePlantedIds.Length; i++)
                {
                    int id = _forcePlantedIds[i];
                    if (id > 0 && id < factory.vegeCursor && id < factory.vegePool.Length && factory.vegePool[id].id == id)
                        actualProtos.Add(factory.vegePool[id].protoId);
                }
                bool entriesOk = _forcePlantedEntries.Length == 2 &&
                    Array.IndexOf(_forcePlantedEntries, 1) >= 0 && Array.IndexOf(_forcePlantedEntries, 2) >= 0;
                _forceUndoAfterPaste = undoN;
                _forceRedoAfterPaste = redoN;
                _forcePasteVerified = _forcePreviewVerified && _forcePlantedIds.Length == decor && actualProtos.Count == decor &&
                    SameProtos(actualProtos, _mixedDecorProtos) && entriesOk &&
                    live == _forceLiveBefore + decor && beltTotal == _forceBeltBefore &&
                    storageEntities == 0 && storagePrebuilds == 0 &&
                    proto1099Entities == 0 && proto1099Prebuilds == 0 &&
                    undoN == _forceUndoBefore + 1 && redoN == _forceRedoBefore;
                Check("enabled force-paste commits only the two valid decorations and records one undo step",
                    _forcePasteVerified,
                    "liveCopyable=" + _forceLiveBefore + "->" + live + " captured=" + string.Join(",", _forcePlantedIds) +
                    " entries=" + string.Join(",", _forcePlantedEntries) + " protos=" + string.Join(",", actualProtos) +
                    " belt=" + _forceBeltBefore + "->" + beltTotal + " storageEntities=" + storageEntities +
                    " storagePrebuilds=" + storagePrebuilds + " proto1099Entities=" + proto1099Entities +
                    " proto1099Prebuilds=" + proto1099Prebuilds + " undo=" + _forceUndoBefore + "->" + undoN +
                    " redo=" + _forceRedoBefore + "->" + redoN);
                return true;
            }
            catch (Exception e)
            {
                Check("enabled force-paste flow completes without exception", false, e.ToString());
                return false;
            }
            finally
            {
                try { paste.ClearErrorMessage(true); } catch { }
                paste.blueprint = previousBlueprint;
                paste.blueprintPath = previousPath;
            }
        }

        private void RunEnabledForcePasteChecks()
        {
            Log("DONE enabled force paste: planted=" + string.Join(",", _forcePlantedIds) +
                " entries=" + string.Join(",", _forcePlantedEntries) + " undo=" + _forceUndoAfterPaste + " redo=" + _forceRedoAfterPaste);
        }

        private void BeginEnabledForceUndo()
        {
            Assembly mod = ModAssembly();
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            object hist = StaticCall(um, "GetCurrentPlayerData");
            _forceUndoBeforeUndo = StackCount(hist, "undoStack");
            _forceRedoBeforeUndo = StackCount(hist, "redoStack");
            Log("force-paste Undo requested: stack undo=" + _forceUndoBeforeUndo + " redo=" + _forceRedoBeforeUndo);
            StaticCall(um, "TryUndo");
            Log("force-paste Undo returned: stack undo=" + StackCount(hist, "undoStack") + " redo=" + StackCount(hist, "redoStack") +
                " liveCopyable=" + CountLiveCopyable(GameMain.localPlanet.factory, ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime")));
        }

        private bool RunEnabledForceUndoChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            PlanetFactory factory = GameMain.localPlanet.factory;
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            int live = CountLiveCopyable(factory, rt);
            int beltTotal = CountProto(factory, 2003, true, true);
            int storageTotal = CountProto(factory, 2101, true, true);
            int plantedAlive = CountAliveIds(factory, _forcePlantedIds);
            _forceUndoVerified = _forcePasteVerified && plantedAlive == 0 && live == _forceLiveBefore &&
                beltTotal == _forceBeltBefore && storageTotal == _forceStorageBefore &&
                undoN == _forceUndoBeforeUndo - 1 && redoN == _forceRedoBeforeUndo + 1;
            Check("force-paste Undo removes only its two planted decorations and moves the action to redo",
                _forceUndoVerified,
                "plantedAlive=" + plantedAlive + "/" + _forcePlantedIds.Length + " liveCopyable=" + _forceLiveBefore + "->" + live +
                " belt=" + beltTotal + " storage=" + storageTotal +
                " undo=" + _forceUndoBeforeUndo + "->" + undoN + " redo=" + _forceRedoBeforeUndo + "->" + redoN);
            return _forceUndoVerified;
        }

        private void BeginEnabledForceRedo()
        {
            Assembly mod = ModAssembly();
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            object hist = StaticCall(um, "GetCurrentPlayerData");
            _forceUndoBeforeRedo = StackCount(hist, "undoStack");
            _forceRedoBeforeRedo = StackCount(hist, "redoStack");
            Log("force-paste Redo requested: stack undo=" + _forceUndoBeforeRedo + " redo=" + _forceRedoBeforeRedo);
            StaticCall(um, "TryRedo");
            Log("force-paste Redo returned: stack undo=" + StackCount(hist, "undoStack") + " redo=" + StackCount(hist, "redoStack") +
                " liveCopyable=" + CountLiveCopyable(GameMain.localPlanet.factory, ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime")));
        }

        private bool RunEnabledForceRedoChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type recType = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
            PlanetFactory factory = GameMain.localPlanet.factory;
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            int live = CountLiveCopyable(factory, rt);
            int beltTotal = CountProto(factory, 2003, true, true);
            int storageEntities = CountProto(factory, 2101, true, false);
            int storagePrebuilds = CountProto(factory, 2101, false, true);
            int proto1099Entities = CountProto(factory, 1099, true, false);
            int proto1099Prebuilds = CountProto(factory, 1099, false, true);
            _forceRedoIds = ReadRecorderInts(recType, "CapturedIds");
            int[] redoEntries = ReadRecorderInts(recType, "CapturedEntryIndices");
            var actualProtos = new List<int>();
            int liveOk = 0, linked = 0;
            for (int i = 0; i < _forceRedoIds.Length; i++)
            {
                int id = _forceRedoIds[i];
                if (id <= 0 || id >= factory.vegeCursor || id >= factory.vegePool.Length || factory.vegePool[id].id != id) continue;
                liveOk++;
                VegeData v = factory.vegePool[id];
                actualProtos.Add(v.protoId);
                if (v.modelId > 0 && v.colliderId > 0) linked++;
            }
            int decor = _mixedDecorProtos.Length;
            bool entriesOk = redoEntries.Length == 2 &&
                Array.IndexOf(redoEntries, 1) >= 0 && Array.IndexOf(redoEntries, 2) >= 0;
            _forceRedoVerified = _forceUndoVerified && _forceRedoIds.Length == decor && liveOk == decor && linked == decor &&
                SameProtos(actualProtos, _mixedDecorProtos) && entriesOk &&
                live == _forceLiveBefore + decor && beltTotal == _forceBeltBefore &&
                storageEntities == 0 && storagePrebuilds == 0 &&
                proto1099Entities == 0 && proto1099Prebuilds == 0 &&
                undoN == _forceUndoBeforeRedo + 1 && redoN == _forceRedoBeforeRedo - 1;
            Check("force-paste Redo restores only the two committed decorations and keeps the rejected storage absent",
                _forceRedoVerified,
                "redoCaptured=" + string.Join(",", _forceRedoIds) + " entries=" + string.Join(",", redoEntries) +
                " liveOk=" + liveOk + "/" + decor + " linked=" + linked + " protos=" + string.Join(",", actualProtos) +
                " liveCopyable=" + _forceLiveBefore + "->" + live + " belt=" + beltTotal +
                " storageEntities=" + storageEntities + " storagePrebuilds=" + storagePrebuilds +
                " proto1099Entities=" + proto1099Entities + " proto1099Prebuilds=" + proto1099Prebuilds +
                " undo=" + _forceUndoBeforeRedo + "->" + undoN + " redo=" + _forceRedoBeforeRedo + "->" + redoN);
            return _forceRedoVerified;
        }

        private void BeginEnabledForceSecondUndo()
        {
            Assembly mod = ModAssembly();
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            object hist = StaticCall(um, "GetCurrentPlayerData");
            _forceUndoBeforeSecondUndo = StackCount(hist, "undoStack");
            _forceRedoBeforeSecondUndo = StackCount(hist, "redoStack");
            Log("force-paste second Undo requested: stack undo=" + _forceUndoBeforeSecondUndo + " redo=" + _forceRedoBeforeSecondUndo +
                " tracked=" + string.Join(",", _forceRedoIds));
            StaticCall(um, "TryUndo");
            Log("force-paste second Undo returned: stack undo=" + StackCount(hist, "undoStack") + " redo=" + StackCount(hist, "redoStack") +
                " liveCopyable=" + CountLiveCopyable(GameMain.localPlanet.factory, ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime")));
        }

        private void RunEnabledForceSecondUndoChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            PlanetFactory factory = GameMain.localPlanet.factory;
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            int live = CountLiveCopyable(factory, rt);
            int beltTotal = CountProto(factory, 2003, true, true);
            int storageTotal = CountProto(factory, 2101, true, true);
            int redoAlive = CountAliveIds(factory, _forceRedoIds);
            _forceSecondUndoVerified = _forceRedoVerified && redoAlive == 0 && live == _forceLiveBefore &&
                beltTotal == _forceBeltBefore && storageTotal == _forceStorageBefore &&
                undoN == _forceUndoBeforeSecondUndo - 1 && redoN == _forceRedoBeforeSecondUndo + 1;
            Check("second Undo after force-paste Redo removes the rebound decorations and keeps its history pair",
                _forceSecondUndoVerified,
                "redoAlive=" + redoAlive + "/" + _forceRedoIds.Length + " liveCopyable=" + _forceLiveBefore + "->" + live +
                " belt=" + beltTotal + " storage=" + storageTotal +
                " undo=" + _forceUndoBeforeSecondUndo + "->" + undoN + " redo=" + _forceRedoBeforeSecondUndo + "->" + redoN);
        }

        private void RunDisabledForcePasteChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type rs = ModType(mod, "BlueprintPlus.Core.RuntimeState");
            Type utils = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type recType = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
            PlanetFactory factory = GameMain.localPlanet.factory;
            bool active = GetStatic<bool>(rt, "Active");
            bool cfgValue = DecorationConfigValue(cfg);
            bool worldAllowed = GetStatic<bool>(rs, "WorldEditsAllowed");
            int installed = GetStatic<int>(ModType(mod, "BlueprintPlus.Decoration.DecorationPatches"), "InstalledCount");
            object hist = StaticCall(um, "GetCurrentPlayerData");
            BlueprintData blocked = CreateBlockedMixedFixtureForForce();
            BuildTool_BlueprintPaste paste = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            BlueprintData previousBlueprint = paste.blueprint;
            string previousPath = paste.blueprintPath;
            try
            {
                StaticCall(utils, "InitTool", paste);
                MethodInfo open = AccessTools.Method(paste.GetType(), "_OnOpen");
                if (open == null) throw new MissingMethodException("BuildTool_BlueprintPaste._OnOpen");
                open.Invoke(paste, null);
                paste.yaw = 0f;
                Array.Clear(paste.dotsSnapped, 0, paste.dotsSnapped.Length);
                paste.dotsSnapped[0] = _buildingAnchor;
                paste.dotsCursor = 1;
                paste.blueprint = blocked;
                paste.cursorValid = true;
                paste.ClearErrorMessage(true);
                paste.GenerateBlueprintGratBoxes();
                paste.DeterminePreviewsPrestage(true);
                bool prestage = paste.CheckBuildConditionsPrestage();
                bool valid = false;
                string conditions = "";
                int secondModel = -1, secondCond = -1;
                if (prestage)
                {
                    PlayerAction_Build ab = GameMain.mainPlayer.controller.actionBuild;
                    paste.ActiveColliders(ab.model);
                    try
                    {
                        valid = paste.CheckBuildConditions();
                        PasteConditions(paste, out conditions);
                        if (paste.bpCursor > 1 && paste.bpPool[1] != null)
                        {
                            secondModel = paste.bpPool[1].bpgpuiModelId;
                            secondCond = (int)paste.bpPool[1].condition;
                        }
                        paste.DeterminePreviews();
                    }
                    finally { paste.DeactiveColliders(ab.model); }
                }
                bool forceOffStorageFailedNative = conditions == "0:NeedGround 1:Failure 2:Failure " || conditions == "0:Collide 1:Failure 2:Failure ";
                _forceOffPreviewVerified = _forceSecondUndoVerified && !active && !cfgValue && worldAllowed && installed == 19 &&
                    prestage && !valid && paste.bpCursor == 3 && forceOffStorageFailedNative &&
                    secondModel > 0 && secondCond == (int)EBuildCondition.Failure;
                Check("force-disabled fixture starts with gate closed and storage native rejection plus both placeholders failed",
                    _forceOffPreviewVerified,
                    "active=" + active + " cfg=" + cfgValue + " worldAllowed=" + worldAllowed + " installed=" + installed +
                    " prestage=" + prestage + " nativeValid=" + valid + " bpCursor=" + paste.bpCursor +
                    " conditions=[" + conditions + "] secondModel=" + secondModel + " secondCond=" + secondCond);

                _forceOffLiveBefore = CountLiveCopyable(factory, rt);
                _forceOffUndoBefore = StackCount(hist, "undoStack");
                _forceOffRedoBefore = StackCount(hist, "redoStack");
                _forceOffBeltBefore = CountProto(factory, 2003, true, true);
                _forceOffStorageBefore = CountProto(factory, 2101, true, true);
                _forceOffProto1099Before = CountProto(factory, 1099, true, true);
                int[] capturedBefore = ReadRecorderInts(recType, "CapturedIds");
                Log("force disabled calling PasteForceDown: live=" + _forceOffLiveBefore + " undo=" + _forceOffUndoBefore +
                    " redo=" + _forceOffRedoBefore + " belt=" + _forceOffBeltBefore + " storage=" + _forceOffStorageBefore +
                    " proto1099=" + _forceOffProto1099Before + " capturedBefore=" + string.Join(",", capturedBefore));
                paste.PasteForceDown();

                int live = CountLiveCopyable(factory, rt);
                int beltTotal = CountProto(factory, 2003, true, true);
                int storageEntities = CountProto(factory, 2101, true, false);
                int storagePrebuilds = CountProto(factory, 2101, false, true);
                int proto1099Entities = CountProto(factory, 1099, true, false);
                int proto1099Prebuilds = CountProto(factory, 1099, false, true);
                int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
                int[] capturedAfter = ReadRecorderInts(recType, "CapturedIds");
                int[] entriesAfter = ReadRecorderInts(recType, "CapturedEntryIndices");
                _forceOffNoSideEffects = _forceOffPreviewVerified && active == false && cfgValue == false &&
                    live == _forceOffLiveBefore && beltTotal == _forceOffBeltBefore &&
                    storageEntities == 0 && storagePrebuilds == 0 &&
                    proto1099Entities == 0 && proto1099Prebuilds == 0 &&
                    undoN == _forceOffUndoBefore && redoN == _forceOffRedoBefore &&
                    capturedAfter.Length == 0 && entriesAfter.Length == 0;
                Check("force-disabled paste writes nothing and adds no empty undo step or redo-branch change",
                    _forceOffNoSideEffects,
                    "liveCopyable=" + _forceOffLiveBefore + "->" + live + " belt=" + _forceOffBeltBefore + "->" + beltTotal +
                    " storageEntities=" + storageEntities + " storagePrebuilds=" + storagePrebuilds +
                    " proto1099Entities=" + proto1099Entities + " proto1099Prebuilds=" + proto1099Prebuilds +
                    " undo=" + _forceOffUndoBefore + "->" + undoN + " redo=" + _forceOffRedoBefore + "->" + redoN +
                    " capturedBefore=" + string.Join(",", capturedBefore) + " capturedAfter=" + string.Join(",", capturedAfter) +
                    " entriesAfter=" + string.Join(",", entriesAfter));
            }
            catch (Exception e)
            {
                Check("force-disabled paste completes without exception", false, e.ToString());
            }
            finally
            {
                try { paste.ClearErrorMessage(true); } catch { }
                paste.blueprint = previousBlueprint;
                paste.blueprintPath = previousPath;
            }
        }

        private void RunForceFinalReenabledChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type rs = ModType(mod, "BlueprintPlus.Core.RuntimeState");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            Type recType = ModType(mod, "BlueprintPlus.Decoration.DecorationPasteRecorder");
            PlanetFactory factory = GameMain.localPlanet.factory;
            bool active = GetStatic<bool>(rt, "Active");
            bool cfgValue = DecorationConfigValue(cfg);
            bool worldAllowed = GetStatic<bool>(rs, "WorldEditsAllowed");
            int installed = GetStatic<int>(ModType(mod, "BlueprintPlus.Decoration.DecorationPatches"), "InstalledCount");
            object hist = StaticCall(um, "GetCurrentPlayerData");
            int undoN = StackCount(hist, "undoStack"), redoN = StackCount(hist, "redoStack");
            int live = CountLiveCopyable(factory, rt);
            int[] captured = ReadRecorderInts(recType, "CapturedIds");
            int[] entries = ReadRecorderInts(recType, "CapturedEntryIndices");
            bool witnessAlive = _mixedWitnessId > 0 && _mixedWitnessId < factory.vegeCursor &&
                _mixedWitnessId < factory.vegePool.Length && factory.vegePool[_mixedWitnessId].id == _mixedWitnessId &&
                factory.vegePool[_mixedWitnessId].protoId == _mixedWitnessProto;
            _forceOffRestored = _forceOffNoSideEffects && active && cfgValue && worldAllowed && installed == 19 &&
                live == _forceOffLiveBefore && CountProto(factory, 2003, true, true) == _forceOffBeltBefore &&
                CountProto(factory, 2101, true, true) == _forceOffStorageBefore &&
                CountProto(factory, 1099, true, true) == _forceOffProto1099Before &&
                undoN == _forceOffUndoBefore && redoN == _forceOffRedoBefore &&
                captured.Length == 0 && entries.Length == 0 && witnessAlive;
            Check("force-disabled re-enable restores active gate with no world, history or recorder residue",
                _forceOffRestored,
                "active=" + active + " cfg=" + cfgValue + " worldAllowed=" + worldAllowed + " installed=" + installed +
                " liveCopyable=" + live + "/" + _forceOffLiveBefore + " belt=" + CountProto(factory, 2003, true, true) +
                " storage=" + CountProto(factory, 2101, true, true) + " proto1099=" + CountProto(factory, 1099, true, true) +
                " undo=" + undoN + "/" + _forceOffUndoBefore + " redo=" + redoN + "/" + _forceOffRedoBefore +
                " captured=" + string.Join(",", captured) + " entries=" + string.Join(",", entries) + " witnessAlive=" + witnessAlive);
        }

        private static string ExpectedDoodadSource(int protoId)
        {
            var names = new List<string>();
            if (LDB.doodads != null && LDB.doodads.dataArray != null)
            {
                foreach (DoodadProto doodad in LDB.doodads.dataArray)
                {
                    if (doodad == null || doodad.DecorationVegeIds == null || doodad.DecorationCounts == null) continue;
                    int n = Math.Min(doodad.DecorationVegeIds.Length, doodad.DecorationCounts.Length);
                    for (int i = 0; i < n; i++)
                    {
                        if (doodad.DecorationVegeIds[i] == protoId && doodad.DecorationCounts[i] > 0)
                        {
                            names.Add(doodad.Name.Translate());
                            break;
                        }
                    }
                }
            }
            return string.Join("、", names);
        }

        private static BlueprintBuilding CloneDecoration(BlueprintBuilding src)
        {
            var b = new BlueprintBuilding();
            b.areaIndex = src.areaIndex;
            b.localOffset_x = src.localOffset_x;
            b.localOffset_y = src.localOffset_y;
            b.localOffset_z = src.localOffset_z;
            b.localOffset_x2 = src.localOffset_x2;
            b.localOffset_y2 = src.localOffset_y2;
            b.localOffset_z2 = src.localOffset_z2;
            b.pitch = src.pitch;
            b.pitch2 = src.pitch2;
            b.yaw = src.yaw;
            b.yaw2 = src.yaw2;
            b.tilt = src.tilt;
            b.tilt2 = src.tilt2;
            b.itemId = 1099;
            b.modelIndex = src.modelIndex;
            b.parameters = src.parameters != null ? (int[])src.parameters.Clone() : new int[] { 0, 0, 0, 0 };
            return b;
        }

        private void RunAreaExpansionChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type utils = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoUtils");
            PlanetFactory factory = GameMain.localPlanet.factory;
            bool cfgOn = VegeBoundsConfigValue(cfg);
            Check("decoration area option is on by default", cfgOn, "DecorationVegeBounds=" + cfgOn);
            BuildTool_BlueprintCopy copy = null;
            var restored = new List<int>();
            try
            {
                int removed = 0;
                for (int i = 0; i < _mixedRedoIds.Length; i++)
                    if ((bool)StaticCall(rt, "RemoveVegetation", factory, _mixedRedoIds[i])) removed++;
                Log("area fixture removed redo decor=" + removed + "/" + _mixedRedoIds.Length + " liveCopyable=" + CountLiveCopyable(factory, rt));
                MethodInfo rest = null;
                foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    if (m.Name == "RestoreVegetation" && m.GetParameters().Length == 3) { rest = m; break; }
                foreach (object snap in _buildingVegSnaps)
                {
                    object[] args = { factory, snap, null };
                    if (rest != null && (bool)rest.Invoke(null, args) && args[2] is int) restored.Add((int)args[2]);
                }
                Log("area fixture restored decor=" + restored.Count + " ids=" + string.Join(",", restored) + " liveCopyable=" + CountLiveCopyable(factory, rt));
                List<int> belts = LiveBuildingIds(factory, 2003);
                if (belts.Count != 1 || restored.Count != 3)
                {
                    Check("decoration area fixture is ready", false, "belts=" + belts.Count + " restored=" + restored.Count);
                    return;
                }
                int beltId = belts[0];
                copy = GameMain.mainPlayer.controller.actionBuild.blueprintCopyTool;
                StaticCall(utils, "InitTool", copy);
                GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.Copy;
                if (!copy.active) copy._Open();
                copy.DetermineSegment();
                object session = StaticCall(rt, "GetSession", copy, true);
                var selection = (HashSet<int>)session.GetType().GetField("_selected", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session);
                selection.Clear();
                copy.selectedObjIds.Clear();
                copy.selectedObjIds.Add(beltId);
                for (int i = 0; i < restored.Count; i++) selection.Add(restored[i]);

                SetVegeBoundsConfig(cfg, false);
                copy.blueprint = BlueprintData.CreateNew();
                copy.GenerateGratBox();
                int offAreas = copy.curActiveAreaGratBoxCursor;
                bool offGen = copy.GenerateBlueprintData();
                BlueprintData offBp = copy.blueprint;
                int offReal = 0, offDecor = 0;
                if (offBp != null && offBp.buildings != null)
                    foreach (BlueprintBuilding b in offBp.buildings)
                        if ((bool)StaticCall(rt, "IsPlaceholder", b)) offDecor++; else offReal++;
                int offW = offBp != null ? offBp.dragBoxSize_x : -1;
                int offH = offBp != null ? offBp.dragBoxSize_y : -1;
                Log("area off: gen=" + offGen + " areas=" + offAreas + " w=" + offW + " h=" + offH + " real=" + offReal + " decor=" + offDecor + " liveCopyable=" + CountLiveCopyable(factory, rt));
                Check("with decoration area off, only decorations inside the building area are copied",
                    offGen && offBp != null && offBp.isValid && offReal == 1 && offDecor == 2 && offAreas > 0,
                    "gen=" + offGen + " valid=" + (offBp != null && offBp.isValid) + " areas=" + offAreas + " w=" + offW + " h=" + offH + " real=" + offReal + " decor=" + offDecor + " selectedDecor=" + restored.Count);

                SetVegeBoundsConfig(cfg, true);
                copy.blueprint = BlueprintData.CreateNew();
                copy.GenerateGratBox();
                int onAreas = copy.curActiveAreaGratBoxCursor;
                bool onGen = copy.GenerateBlueprintData();
                BlueprintData onBp = copy.blueprint;
                int onReal = 0, onDecor = 0;
                if (onBp != null && onBp.buildings != null)
                    foreach (BlueprintBuilding b in onBp.buildings)
                        if ((bool)StaticCall(rt, "IsPlaceholder", b)) onDecor++; else onReal++;
                int onW = onBp != null ? onBp.dragBoxSize_x : -1;
                int onH = onBp != null ? onBp.dragBoxSize_y : -1;
                bool expanded = onW >= offW && onH >= offH && (onW > offW || onH > offH);
                Log("area on: gen=" + onGen + " areas=" + onAreas + " w=" + onW + " h=" + onH + " real=" + onReal + " decor=" + onDecor + " liveCopyable=" + CountLiveCopyable(factory, rt));
                Check("with decoration area on, selected decorations expand the blueprint area and are all copied",
                    onGen && onBp != null && onBp.isValid && onReal == 1 && onDecor == 3 && onAreas >= offAreas && expanded,
                    "gen=" + onGen + " valid=" + (onBp != null && onBp.isValid) + " areas=" + onAreas + " w=" + onW + " h=" + onH + " real=" + onReal + " decor=" + onDecor + " expanded=" + expanded + " offW=" + offW + " offH=" + offH);

                float maxErr = -1f;
                int matched = 0;
                string alignDetail = "";
                if (onBp != null && onBp.areas != null && onBp.areas.Length > 0 && onBp.buildings != null)
                {
                    BlueprintBuilding beltEntry = null;
                    foreach (BlueprintBuilding b in onBp.buildings) if (b.itemId != 1099) { beltEntry = b; break; }
                    if (beltEntry != null && beltEntry.areaIndex >= 0 && beltEntry.areaIndex < onBp.areas.Length)
                    {
                        BlueprintArea area = onBp.areas[beltEntry.areaIndex];
                        float lngGrid = BlueprintUtils.GetLongitudeRadPerGrid(area.areaSegments, copy.segment);
                        float latGrid = BlueprintUtils.GetLatitudeRadPerGrid(copy.segment);
                        Vector3 bn = factory.entityPool[beltId].pos.normalized;
                        float beltLon = BlueprintUtils.GetLongitudeRad(bn);
                        float beltLat = BlueprintUtils.GetLatitudeRad(bn);
                        float ring = area.areaSegments * 5;
                        maxErr = 0f;
                        var used = new bool[onBp.buildings.Length];
                        foreach (int id in restored)
                        {
                            Vector3 vn = factory.vegePool[id].pos.normalized;
                            float dx = (BlueprintUtils.GetLongitudeRad(vn) - beltLon) / lngGrid;
                            if (dx > ring * 0.5f) dx -= ring;
                            else if (dx < -ring * 0.5f) dx += ring;
                            float ex = beltEntry.localOffset_x + dx;
                            float ey = beltEntry.localOffset_y + (BlueprintUtils.GetLatitudeRad(vn) - beltLat) / latGrid;
                            int best = -1; float bestErr = float.MaxValue;
                            for (int k = 0; k < onBp.buildings.Length; k++)
                            {
                                BlueprintBuilding b = onBp.buildings[k];
                                if (used[k] || b == null || b.itemId != 1099 || b.parameters == null || b.parameters.Length == 0) continue;
                                if (b.parameters[0] != factory.vegePool[id].protoId) continue;
                                float err = Math.Max(Math.Abs(b.localOffset_x - ex), Math.Abs(b.localOffset_y - ey));
                                if (err < bestErr) { bestErr = err; best = k; }
                            }
                            if (best >= 0) { used[best] = true; matched++; if (bestErr > maxErr) maxErr = bestErr; }
                            alignDetail += " [id" + id + " ex=" + ex.ToString("0.000") + " ey=" + ey.ToString("0.000") + " err=" + (best >= 0 ? bestErr.ToString("0.000") : "none") + "]";
                        }
                    }
                }
                Check("decoration local offsets align with the native blueprint areas",
                    matched == restored.Count && maxErr >= 0f && maxErr <= 0.05f,
                    "matched=" + matched + "/" + restored.Count + " maxErrGrid=" + maxErr.ToString("0.0000") + alignDetail);
            }
            catch (Exception e)
            {
                Check("decoration area expansion flow completes without exception", false, e.ToString());
            }
            finally
            {
                try { SetVegeBoundsConfig(cfg, true); } catch { }
                for (int i = 0; i < restored.Count; i++) { try { StaticCall(rt, "RemoveVegetation", factory, restored[i]); } catch { } }
                if (copy != null) { try { copy._Close(); } catch { } }
                try { GameMain.mainPlayer.controller.actionBuild.blueprintMode = EBlueprintMode.None; } catch { }
            }
        }

        private void RunInspectorUiChecks()
        {
            UIBlueprintInspector inspector = null;
            try
            {
                BlueprintData bp = BlueprintData.CreateNew(_mixedWireText);
                if (bp.shortDesc == null) bp.shortDesc = "";
                if (bp.author == null) bp.author = "";
                if (bp.customVersion == null) bp.customVersion = "";
                if (bp.externalFields == null) bp.externalFields = "";
                if (bp.desc == null) bp.desc = "";
                if (bp.gameVersion == null) bp.gameVersion = "";
                var decorations = new List<BlueprintBuilding>();
                var facilities = new List<BlueprintBuilding>();
                foreach (BlueprintBuilding b in bp.buildings)
                {
                    if (b.itemId == 1099) decorations.Add(b);
                    else facilities.Add(b);
                }
                int[] decorIds = { 1501, 1502, 1503, 1504, 1505, 1506, 1507, 1508 };
                if (decorations.Count == 0) { Check("inspector decoration fixture has a template", false, "decorations=0"); return; }
                BlueprintBuilding template = decorations[0];
                var ordered = new List<BlueprintBuilding>();
                for (int i = 0; i < decorIds.Length; i++)
                {
                    VegeProto proto = LDB.veges.Select(decorIds[i]);
                    BlueprintBuilding b = CloneDecoration(template);
                    b.parameters = new int[] { decorIds[i], 0, 0, 0 };
                    if (proto != null) b.modelIndex = (short)proto.ModelIndex;
                    b.localOffset_x = template.localOffset_x + i * 0.4f;
                    b.localOffset_y = template.localOffset_y + (i % 2) * 0.2f;
                    b.localOffset_x2 = b.localOffset_x;
                    b.localOffset_y2 = b.localOffset_y;
                    b.index = i;
                    ordered.Add(b);
                }
                ordered.AddRange(facilities);
                for (int i = 0; i < ordered.Count; i++) ordered[i].index = i;
                bp.buildings = ordered.ToArray();
                bp.CheckBuildingData();

                inspector = UIRoot.instance.uiGame.blueprintCopyInspector;
                try { inspector._Close(); } catch { }
                inspector.SetBlueprint(bp, "");
                inspector._Open();
                // Closing before the next frame must not strand the pending tooltip layout.
                inspector._Close();
                inspector.SetBlueprint(bp, "");
                inspector._Open();

                var tiles = new List<Transform>();
                foreach (Transform t in inspector.GetComponentsInChildren<Transform>(true))
                    if (t.name == "decor-tile" && t.gameObject.activeSelf) tiles.Add(t);
                tiles.Sort((a, b) => ((RectTransform)a).anchoredPosition.x.CompareTo(((RectTransform)b).anchoredPosition.x));
                Check("inspector renders one decoration icon tile per decoration kind",
                    tiles.Count == 8 && ordered.Count == 9,
                    "tiles=" + tiles.Count + " decorations=8 facilities=" + facilities.Count);

                bool iconsOk = tiles.Count == 8;
                bool namesHidden = tiles.Count == 8;
                bool tipsOk = tiles.Count == 8;
                string details = "";
                for (int i = 0; i < tiles.Count; i++)
                {
                    Transform tile = tiles[i];
                    Image icon = tile.Find("icon") != null ? tile.Find("icon").GetComponent<Image>() : null;
                    Text count = tile.Find("count") != null ? tile.Find("count").GetComponent<Text>() : null;
                    UIButton tip = tile.GetComponent<UIButton>();
                    string title = tip != null ? tip.tips.tipTitle : "";
                    VegeProto proto = null;
                    for (int k = 0; k < decorIds.Length; k++)
                    {
                        VegeProto p = LDB.veges.Select(decorIds[k]);
                        if (p != null && p.name == title) { proto = p; break; }
                    }
                    Text[] texts = tile.GetComponentsInChildren<Text>(true);
                    int activeTexts = 0;
                    string visibleText = "";
                    for (int k = 0; k < texts.Length; k++)
                    {
                        if (texts[k] == null || !texts[k].gameObject.activeInHierarchy) continue;
                        activeTexts++;
                        visibleText += texts[k].text + "|";
                    }
                    bool iconOk = proto != null && proto.iconSprite != null && icon != null && icon.sprite == proto.iconSprite && icon.gameObject.activeInHierarchy;
                    bool countOk = count != null && count.text == "1";
                    bool nameOk = activeTexts == 1 && visibleText == "1|" && (proto == null || !visibleText.Contains(proto.name));
                    iconsOk &= iconOk && countOk;
                    namesHidden &= nameOk;
                    string source = proto != null ? ExpectedDoodadSource(proto.ID) : "";
                    string desc = proto != null && proto.Description != null ? proto.Description.Translate() : "";
                    string expectedText = "来源：" + source + (string.IsNullOrEmpty(desc) ? "" : "\n" + desc);
                    bool tipOk = tip != null && proto != null && tip.tips.tipTitle == proto.name &&
                        tip.tips.tipText == expectedText && tip.tips.corner != 0 && tip.tips.itemId == 0 &&
                        !string.IsNullOrEmpty(source) && (string.IsNullOrEmpty(desc) || tip.tips.tipText.Contains(desc));
                    tipsOk &= tipOk;
                    details += " [tile" + i + " " + title + " icon=" + (icon != null && icon.sprite != null ? icon.sprite.name : "null") +
                        " count=" + (count != null ? count.text : "null") +
                        " activeTexts=" + activeTexts + " source=" + source + " tipOk=" + tipOk + "]";
                }
                Check("decoration tiles use the game's original icons and counts with no visible names",
                    iconsOk && namesHidden, details);
                Check("decoration hover tips carry name, acquisition source and description",
                    tipsOk, details);

                UIBlueprintComponentItem prefab = inspector.componentPrefab;
                UIBlueprintComponentItem[] native = prefab != null && prefab.transform.parent != null
                    ? prefab.transform.parent.GetComponentsInChildren<UIBlueprintComponentItem>(true)
                    : new UIBlueprintComponentItem[0];
                var visible = new List<UIBlueprintComponentItem>();
                bool hidden1099 = false;
                for (int i = 0; i < native.Length; i++)
                {
                    UIBlueprintComponentItem item = native[i];
                    if (item == null || item.itemId == 0) continue;
                    if (item.itemId == 1099 && !item.gameObject.activeSelf) hidden1099 = true;
                    if (item.gameObject.activeSelf) visible.Add(item);
                }
                bool gapClosed = hidden1099 && visible.Count == 1 && visible[0].itemId == 2003 && visible[0].position == 0;
                Check("inspector hides the merged 1099 tile and reflows facility icons without a gap",
                    gapClosed,
                    "hidden1099=" + hidden1099 + " visible=" + visible.Count +
                    " items=" + string.Join(",", visible.ConvertAll(x => x.itemId + "@" + x.position)));

                VegeProto longProto = LDB.veges.Select(1501);
                _inspectorLongTitle = longProto != null ? longProto.name : "";
                for (int i = 0; i < tiles.Count; i++)
                {
                    UIButton tip = tiles[i].GetComponent<UIButton>();
                    if (tip != null && tip.tips.tipTitle == _inspectorLongTitle) _inspectorLongTip = tip;
                }
                _inspectorRightTip = tiles.Count > 0 ? tiles[tiles.Count - 1].GetComponent<UIButton>() : null;
                if (_inspectorLongTip != null) _inspectorLongBody = _inspectorLongTip.tips.tipText;
                if (_inspectorRightTip != null)
                {
                    _inspectorRightTitle = _inspectorRightTip.tips.tipTitle;
                    _inspectorRightBody = _inspectorRightTip.tips.tipText;
                }
                _inspectorTip = _inspectorLongTip;
                _inspectorTipBefore = _inspectorTip != null && _inspectorTip.tipShowing;
                if (_inspectorTip != null) _inspectorTip.OnPointerEnter(null);
                _inspectorUi = inspector;
                inspector = null; // keep open for staged hover checks
            }
            catch (Exception e)
            {
                Check("inspector UI flow completes without exception", false, e.ToString());
            }
            finally
            {
                if (inspector != null)
                {
                    try { inspector._Close(); } catch { }
                }
            }
        }

        private bool CheckActiveTooltip(string expectedTitle, string expectedBody, out string detail)
        {
            detail = "";
            RectTransform layer = UIRoot.instance != null ? UIRoot.instance.buttonTipTransform : null;
            if (layer == null) { detail = "no buttonTipTransform"; return false; }
            UIButtonTip found = null;
            foreach (UIButtonTip t in layer.GetComponentsInChildren<UIButtonTip>(true))
            {
                if (t == null || !t.gameObject.activeInHierarchy || t.titleComp == null || t.subTextComp == null) continue;
                if (t.titleComp.text == expectedTitle) { found = t; break; }
            }
            if (found == null) { detail = "no active tip titled " + expectedTitle; return false; }
            RectTransform tr = found.trans != null ? found.trans : (RectTransform)found.transform;
            Vector3[] cs = new Vector3[4];
            tr.GetWorldCorners(cs);
            float left = float.MaxValue, right = float.MinValue, top = float.MinValue, bottom = float.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                Vector2 p = UIRoot.WorldToScreenPoint(cs[i]);
                if (p.x < left) left = p.x;
                if (p.x > right) right = p.x;
                if (p.y < bottom) bottom = p.y;
                if (p.y > top) top = p.y;
            }
            bool inside = left >= -1f && right <= Screen.width + 1f && bottom >= -1f && top <= Screen.height + 1f;
            string sub = found.subTextComp.text ?? "";
            bool textOk = sub == expectedBody;
            bool wrap = found.subTextComp.horizontalOverflow == HorizontalWrapMode.Wrap;
            float prefH = found.subTextComp.preferredHeight;
            float rectH = found.subTextComp.rectTransform.rect.height;
            bool fitsH = prefH <= rectH + 2f;
            float rectW = tr.rect.width;
            bool widthOk = rectW <= Screen.width - 2f && rectW <= 520f;
            detail = "title=" + found.titleComp.text + " inside=" + inside + " rect=[" + left.ToString("0") + "," + bottom.ToString("0") + ".." + right.ToString("0") + "," + top.ToString("0") + "] screen=" + Screen.width + "x" + Screen.height + " tipW=" + rectW.ToString("0") + " tipH=" + tr.rect.height.ToString("0") + " prefH=" + prefH.ToString("0.0") + " rectH=" + rectH.ToString("0.0") + " wrap=" + wrap + " textOk=" + textOk + " textLen=" + sub.Length;
            return inside && textOk && wrap && fitsH && widthOk;
        }

        private void RunInspectorHoverChecks()
        {
            try
            {
                bool shown = _inspectorTip != null && _inspectorTip.tipShowing;
                bool hiddenBefore = !_inspectorTipBefore;
                string detail;
                bool tipOk = CheckActiveTooltip(_inspectorLongTitle, _inspectorLongBody, out detail);
                Check("decoration tile hover shows the native tooltip and leaving hides it",
                    shown && hiddenBefore && tipOk, "before=" + _inspectorTipBefore + " shown=" + shown + " " + detail);
                if (_inspectorTip != null) _inspectorTip.OnPointerExit(null);
                bool hiddenAfter = _inspectorTip == null || !_inspectorTip.tipShowing;
                Check("long decoration description stays fully inside the screen and is not clipped",
                    shown && tipOk && hiddenAfter, "hiddenAfterExit=" + hiddenAfter + " " + detail);
                _inspectorRightBefore = _inspectorRightTip != null && _inspectorRightTip.tipShowing;
                if (_inspectorRightTip != null) _inspectorRightTip.OnPointerEnter(null);
            }
            catch (Exception e)
            {
                Check("decoration tile hover flow completes without exception", false, e.ToString());
            }
        }

        private void RunInspectorRightmostHoverChecks()
        {
            try
            {
                bool shown = _inspectorRightTip != null && _inspectorRightTip.tipShowing;
                bool hiddenBefore = !_inspectorRightBefore;
                string detail;
                bool tipOk = CheckActiveTooltip(_inspectorRightTitle, _inspectorRightBody, out detail);
                int corner = _inspectorRightTip != null ? _inspectorRightTip.tips.corner : 0;
                if (_inspectorRightTip != null) _inspectorRightTip.OnPointerExit(null);
                bool hiddenAfter = _inspectorRightTip == null || !_inspectorRightTip.tipShowing;
                Check("right-edge decoration tooltip flips inward and stays fully visible",
                    shown && hiddenBefore && tipOk && hiddenAfter,
                    "before=" + _inspectorRightBefore + " shown=" + shown + " corner=" + corner + " hiddenAfterExit=" + hiddenAfter + " " + detail);
            }
            catch (Exception e)
            {
                Check("right-edge decoration tooltip flow completes without exception", false, e.ToString());
            }
            finally
            {
                if (_inspectorUi != null)
                {
                    try { _inspectorUi._Close(); } catch { }
                    _inspectorUi = null;
                }
            }
        }

        private static int CountDismantleVegePreviews(BuildTool_Dismantle tool)
        {
            int n = 0;
            if (tool == null || tool.buildPreviews == null) return 0;
            for (int i = 0; i < tool.buildPreviews.Count; i++)
            {
                BuildPreview bp = tool.buildPreviews[i];
                if (bp != null && bp.objId == 0 && bp.item != null && bp.item.ID == 1099 &&
                    bp.condition == EBuildCondition.Failure) n++;
            }
            return n;
        }

        private List<int> RestoreSnapshotIds(PlanetFactory factory, Type rt, int start, int count)
        {
            var ids = new List<int>();
            MethodInfo rest = null;
            foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                if (m.Name == "RestoreVegetation" && m.GetParameters().Length == 3) { rest = m; break; }
            if (rest == null) return ids;
            for (int i = start; i < start + count && i < _buildingVegSnaps.Count; i++)
            {
                object[] args = { factory, _buildingVegSnaps[i], null };
                if ((bool)rest.Invoke(null, args) && args[2] is int) ids.Add((int)args[2]);
            }
            return ids;
        }

        private static List<int> CollectVegeInBox(PlanetFactory factory, BPGratBox box)
        {
            Type util = ModType(ModAssembly(), "BlueprintPlus.BulkRemoval.DecorationSnapshotUtil");
            object result = StaticCall(util, "CollectInBox", factory, box);
            return result as List<int> ?? new List<int>();
        }

        private static void SetDismantleConfirm(bool down, bool pressing)
        {
            VFInput.onGUIOperate = false;
            VFInput.inScreen = true;
            VFInput.axis_button.value[0] = pressing ? 1f : 0f;
            VFInput.axis_button.down[0] = down;
            VFInput.axis_button.up[0] = false;
        }

        private static void ClearDismantleConfirm()
        {
            VFInput.axis_button.value[0] = 0f;
            VFInput.axis_button.down[0] = false;
            VFInput.axis_button.up[0] = false;
        }

        private static void SetDismantleSingle(BuildTool_Dismantle tool, RaycastLogic rc, int vegeId, Vector3 pos)
        {
            tool.cursorType = 0;
            tool.castObjectId = 0;
            tool.castObject = false;
            tool.castGround = true;
            tool.castGroundPos = pos;
            tool.cursorValid = true;
            if (rc != null && rc.castAll != null && rc.castAll.Length > 0)
            {
                RaycastData hit = default(RaycastData);
                hit.objType = EObjectType.Vegetable;
                hit.objId = vegeId;
                hit.rch.dist = 1f;
                rc.castAll[0] = hit;
                rc.castAllCount = 1;
            }
        }

        private static void SetDismantleArea(BuildTool_Dismantle tool, RaycastLogic rc, Vector3 center, int size)
        {
            tool.cursorType = 1;
            tool.castObjectId = 0;
            tool.castObject = false;
            tool.castGround = true;
            tool.castGroundPos = center;
            tool.cursorSize = size;
            tool.cursorValid = true;
            if (rc != null) rc.castAllCount = 0;
        }

        private void RunDismantleVegetationChecks()
        {
            Assembly mod = ModAssembly();
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type um = ModType(mod, "BlueprintTweaks.FactoryUndo.UndoManager");
            PlanetFactory factory = GameMain.localPlanet.factory;
            BuildTool_Dismantle tool = GameMain.mainPlayer.controller.actionBuild.dismantleTool;
            RaycastLogic rc = tool != null && tool.controller != null ? tool.controller.cmd.raycast : null;
            bool oldOnGui = VFInput.onGUIOperate, oldInScreen = VFInput.inScreen;
            float oldVal = VFInput.axis_button != null && VFInput.axis_button.value.Length > 0 ? VFInput.axis_button.value[0] : 0f;
            bool oldDown = VFInput.axis_button != null && VFInput.axis_button.down.Length > 0 && VFInput.axis_button.down[0];
            bool oldUp = VFInput.axis_button != null && VFInput.axis_button.up.Length > 0 && VFInput.axis_button.up[0];
            int oldCastCount = rc != null ? rc.castAllCount : 0;
            RaycastData oldCast0 = rc != null && rc.castAll != null && rc.castAll.Length > 0 ? rc.castAll[0] : default(RaycastData);
            float oldBuildArea = tool != null && tool.player != null && tool.player.mecha != null ? tool.player.mecha.buildArea : 0f;
            var restored = new List<int>();
            try
            {
                if (tool == null || rc == null) { Check("F1/F2 dismantle tool is available", false, "tool=" + (tool != null) + " raycast=" + (rc != null)); return; }
                // The probe placed its fixtures at the building anchor, far from the
                // player's actual mecha position; temporarily widen the build area
                // so the native reach checks accept the fixture, then restore it.
                tool.player.mecha.buildArea = 1000f;
                object hist = StaticCall(um, "GetCurrentPlayerData");

                // ---- F1: preview, click delete, undo/redo ----
                var f1 = RestoreSnapshotIds(factory, rt, 0, 1);
                restored.AddRange(f1);
                if (f1.Count != 1) { Check("F1 decoration fixture ready", false, "restored=" + f1.Count); return; }
                int f1Id = f1[0];
                VegeProto f1Proto = LDB.veges.Select(factory.vegePool[f1Id].protoId);
                int beforeF1 = CountLiveCopyable(factory, rt);
                int undoBeforeF1 = StackCount(hist, "undoStack");
                SetDismantleSingle(tool, rc, f1Id, factory.vegePool[f1Id].pos);
                tool.DeterminePreviews();
                int f1Previews = CountDismantleVegePreviews(tool);
                string f1Text = tool.actionBuild.model.cursorText ?? "";
                Check("F1 previews the decoration under the cursor and names it",
                    f1Previews == 1 && f1Proto != null && f1Text.Contains(f1Proto.name),
                    "previews=" + f1Previews + " cursorText=" + f1Text + " proto=" + (f1Proto != null ? f1Proto.name : "null"));
                SetDismantleConfirm(true, true);
                tool.DismantleAction();
                ClearDismantleConfirm();
                int afterF1 = CountLiveCopyable(factory, rt);
                int undoAfterF1 = StackCount(hist, "undoStack");
                Check("F1 click deletes exactly one decoration and records one undo step",
                    afterF1 == beforeF1 - 1 && undoAfterF1 == undoBeforeF1 + 1,
                    "live=" + beforeF1 + "->" + afterF1 + " undo=" + undoBeforeF1 + "->" + undoAfterF1);
                StaticCall(um, "TryUndo");
                int f1UndoLive = CountLiveCopyable(factory, rt);
                StaticCall(um, "TryRedo");
                int f1RedoLive = CountLiveCopyable(factory, rt);
                Check("F1 decoration undo restores it and redo removes it again",
                    f1UndoLive == beforeF1 && f1RedoLive == beforeF1 - 1,
                    "live before=" + beforeF1 + " undo=" + f1UndoLive + " redo=" + f1RedoLive);

                // ---- facility filter gate ----
                var gate = RestoreSnapshotIds(factory, rt, 1, 1);
                restored.AddRange(gate);
                if (gate.Count == 1)
                {
                    tool.filterFacility = false;
                    SetDismantleSingle(tool, rc, gate[0], factory.vegePool[gate[0]].pos);
                    tool.DeterminePreviews();
                    int g1 = CountDismantleVegePreviews(tool);
                    SetDismantleArea(tool, rc, factory.vegePool[gate[0]].pos, 1);
                    tool.DeterminePreviews();
                    int g2 = CountDismantleVegePreviews(tool);
                    tool.filterFacility = true;
                    Check("F1/F2 decoration handling follows the facilities filter", g1 == 0 && g2 == 0,
                        "f1Previews=" + g1 + " f2Previews=" + g2);
                }
                else
                {
                    Check("F1/F2 filter fixture ready", false, "restored=" + gate.Count);
                }

                // ---- F1 building priority ----
                var pri = RestoreSnapshotIds(factory, rt, 2, 1);
                restored.AddRange(pri);
                List<int> beltIds = LiveBuildingIds(factory, 2003);
                if (pri.Count == 1 && beltIds.Count == 1)
                {
                    int beltId = beltIds[0];
                    SetDismantleSingle(tool, rc, pri[0], factory.vegePool[pri[0]].pos);
                    tool.castObjectId = beltId;
                    tool.castObject = true;
                    tool.castObjectPos = factory.entityPool[beltId].pos;
                    tool.DeterminePreviews();
                    int pv = CountDismantleVegePreviews(tool);
                    int total = tool.buildPreviews.Count;
                    Check("F1 keeps building priority when a building is under the cursor",
                        pv == 0 && total >= 1,
                        "vegePreviews=" + pv + " totalPreviews=" + total + " castObjectId=" + beltId);
                }
                else
                {
                    Check("F1 building priority fixture ready", false, "restored=" + pri.Count + " belts=" + beltIds.Count);
                }

                // ---- F2: area preview, press delete, undo/redo ----
                var f2 = RestoreSnapshotIds(factory, rt, 0, 3);
                restored.AddRange(f2);
                if (f2.Count == 0) { Check("F2 decoration fixture ready", false, "restored=0"); return; }
                int centerId = f2[0];
                float bestDist = -1f;
                foreach (int id in f2)
                {
                    float dist = Vector3.Distance(factory.vegePool[id].pos, _buildingAnchor);
                    if (dist > bestDist) { bestDist = dist; centerId = id; }
                }
                Vector3 center = factory.vegePool[centerId].pos;
                int chosenSize = 1;
                List<int> expected = new List<int>();
                for (int size = 1; size <= 5; size++)
                {
                    Vector4 rect = tool.actionBuild.planetAux.activeGrid.GratboxByCenterSize(center, size);
                    var box = new BPGratBox { x = rect.x, y = rect.y, z = rect.z, w = rect.w };
                    List<int> raw = CollectVegeInBox(factory, box);
                    var exp = new List<int>();
                    if (raw != null)
                    {
                        foreach (int id in raw)
                        {
                            float distSq = (factory.vegePool[id].pos - tool.player.position).sqrMagnitude;
                            if (distSq <= tool.player.mecha.buildArea * tool.player.mecha.buildArea) exp.Add(id);
                        }
                    }
                    if (exp.Count >= 1) { expected = exp; chosenSize = size; break; }
                }
                SetDismantleArea(tool, rc, center, chosenSize);
                tool.DeterminePreviews();
                int f2Previews = CountDismantleVegePreviews(tool);
                int f2Buildings = tool.buildPreviews.Count - f2Previews;
                string f2Text = tool.actionBuild.model.cursorText ?? "";
                Check("F2 previews every decoration in the grid and includes them in the count",
                    f2Previews == expected.Count && f2Previews >= 1 && f2Buildings == 0 && f2Text.Contains("(" + f2Previews + ")"),
                    "previews=" + f2Previews + " expected=" + expected.Count + " buildings=" + f2Buildings +
                    " cursorText=" + f2Text + " size=" + chosenSize + " centerId=" + centerId);
                int beforeF2 = CountLiveCopyable(factory, rt);
                int undoBeforeF2 = StackCount(hist, "undoStack");
                SetDismantleConfirm(false, true);
                tool.DismantleAction();
                ClearDismantleConfirm();
                int afterF2 = CountLiveCopyable(factory, rt);
                int undoAfterF2 = StackCount(hist, "undoStack");
                Check("F2 area confirm deletes every previewed decoration and records one undo step",
                    f2Previews >= 1 && afterF2 == beforeF2 - f2Previews && undoAfterF2 == undoBeforeF2 + 1,
                    "live=" + beforeF2 + "->" + afterF2 + " previews=" + f2Previews + " undo=" + undoBeforeF2 + "->" + undoAfterF2);
                StaticCall(um, "TryUndo");
                int f2UndoLive = CountLiveCopyable(factory, rt);
                StaticCall(um, "TryRedo");
                int f2RedoLive = CountLiveCopyable(factory, rt);
                Check("F2 decoration undo restores all and redo removes them again",
                    f2UndoLive == beforeF2 && f2RedoLive == beforeF2 - f2Previews,
                    "live before=" + beforeF2 + " undo=" + f2UndoLive + " redo=" + f2RedoLive + " previews=" + f2Previews);

                // ---- F2 mixed: belt + decorations in one grid, one undo ----
                var mix = RestoreSnapshotIds(factory, rt, 0, 3);
                restored.AddRange(mix);
                Vector3 mixCenter = _buildingAnchor;
                int mixSize = 3;
                List<int> mixExpected = new List<int>();
                for (int size = 3; size <= 7; size++)
                {
                    Vector4 rect = tool.actionBuild.planetAux.activeGrid.GratboxByCenterSize(mixCenter, size);
                    var box = new BPGratBox { x = rect.x, y = rect.y, z = rect.z, w = rect.w };
                    List<int> raw = CollectVegeInBox(factory, box);
                    var exp = new List<int>();
                    if (raw != null)
                    {
                        foreach (int id in raw)
                        {
                            float dsq = (factory.vegePool[id].pos - tool.player.position).sqrMagnitude;
                            if (dsq <= tool.player.mecha.buildArea * tool.player.mecha.buildArea) exp.Add(id);
                        }
                    }
                    if (exp.Count >= 1) { mixExpected = exp; mixSize = size; break; }
                }
                int mixBeltBefore = CountProto(factory, 2003, true, true);
                SetDismantleArea(tool, rc, mixCenter, mixSize);
                tool.DeterminePreviews();
                int mixVeg = CountDismantleVegePreviews(tool);
                int mixBuildings = tool.buildPreviews.Count - mixVeg;
                string mixText = tool.actionBuild.model.cursorText ?? "";
                Check("F2 mixed preview includes the belt and decorations in one count",
                    mixVeg == mixExpected.Count && mixVeg >= 1 && mixBuildings >= 1 && mixText.Contains("(" + (mixVeg + mixBuildings) + ")"),
                    "veg=" + mixVeg + " expectedVeg=" + mixExpected.Count + " buildings=" + mixBuildings + " cursorText=" + mixText + " size=" + mixSize);
                int mixVegBefore = CountLiveCopyable(factory, rt);
                int mixUndoBefore = StackCount(hist, "undoStack");
                SetDismantleConfirm(false, true);
                tool.DismantleAction();
                ClearDismantleConfirm();
                int mixVegAfter = CountLiveCopyable(factory, rt);
                int mixBeltAfter = CountProto(factory, 2003, true, true);
                int mixUndoAfter = StackCount(hist, "undoStack");
                Check("F2 mixed confirm deletes the belt and decorations and records one undo step",
                    mixBuildings == 1 && mixBeltAfter == mixBeltBefore - 1 && mixVegAfter == mixVegBefore - mixVeg && mixUndoAfter == mixUndoBefore + 1,
                    "belt=" + mixBeltBefore + "->" + mixBeltAfter + " veg=" + mixVegBefore + "->" + mixVegAfter + " undo=" + mixUndoBefore + "->" + mixUndoAfter + " buildings=" + mixBuildings);
                StaticCall(um, "TryUndo");
                int mixUndoVeg = CountLiveCopyable(factory, rt);
                int mixUndoBelt = CountProto(factory, 2003, true, true);
                StaticCall(um, "TryRedo");
                int mixRedoVeg = CountLiveCopyable(factory, rt);
                int mixRedoBelt = CountProto(factory, 2003, true, true);
                Check("F2 mixed undo restores the belt and decorations, and redo removes both",
                    mixUndoBelt >= 1 && mixUndoVeg == mixVegBefore && mixRedoBelt == mixBeltBefore - 1 && mixRedoVeg == mixVegBefore - mixVeg,
                    "undoBelt=" + mixUndoBelt + " undoVeg=" + mixUndoVeg + " redoBelt=" + mixRedoBelt + " redoVeg=" + mixRedoVeg +
                    " beforeVeg=" + mixVegBefore + " beforeBelt=" + mixBeltBefore);
            }
            catch (Exception e)
            {
                Check("F1/F2 decoration dismantle flow completes without exception", false, e.ToString());
            }
            finally
            {
                try { ClearDismantleConfirm(); } catch { }
                try { VFInput.onGUIOperate = oldOnGui; VFInput.inScreen = oldInScreen; } catch { }
                try
                {
                    if (VFInput.axis_button != null && VFInput.axis_button.value.Length > 0)
                    {
                        VFInput.axis_button.value[0] = oldVal;
                        VFInput.axis_button.down[0] = oldDown;
                        VFInput.axis_button.up[0] = oldUp;
                    }
                }
                catch { }
                try
                {
                    if (rc != null)
                    {
                        rc.castAllCount = oldCastCount;
                        if (rc.castAll != null && rc.castAll.Length > 0) rc.castAll[0] = oldCast0;
                    }
                }
                catch { }
                try
                {
                    if (tool != null)
                    {
                        if (tool.player != null && tool.player.mecha != null) tool.player.mecha.buildArea = oldBuildArea;
                        tool.cursorType = 0;
                        tool.castGround = false;
                        tool.castObjectId = 0;
                        tool.castObject = false;
                        tool.filterFacility = true;
                        tool.cursorSize = 3;
                        tool.buildPreviews.Clear();
                        if (tool.actionBuild != null && tool.actionBuild.model != null)
                        {
                            tool.actionBuild.model.cursorState = 0;
                            tool.actionBuild.model.cursorText = "";
                        }
                    }
                }
                catch { }
                for (int i = 0; i < restored.Count; i++)
                {
                    try { StaticCall(rt, "RemoveVegetation", factory, restored[i]); } catch { }
                }
                Log("DONE F1/F2 decoration dismantle checks; liveCopyable=" + CountLiveCopyable(factory, rt));
            }
        }

        private static bool ConfigBoolValue(Type cfg, string field)
        {
            object entry = cfg.GetField(field, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
            return (bool)entry.GetType().GetProperty("Value").GetValue(entry, null);
        }

        private static void SetConfigBoolValue(Type cfg, string field, bool value)
        {
            object entry = cfg.GetField(field, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
            entry.GetType().GetProperty("Value").SetValue(entry, value, null);
        }

        private static bool CloseAngle(float a, float b)
        {
            return Mathf.Abs(Mathf.DeltaAngle(a, b)) < 0.5f;
        }

        private static float YawFromRot(Vector3 pos, Quaternion rot)
        {
            Vector3 normalized = pos.normalized;
            Quaternion frame = Maths.SphericalRotation(normalized, 0f);
            frame.w = 0f - frame.w;
            Quaternion local = frame * rot;
            return local.eulerAngles.y;
        }

        private static void SetDebugPlantRotation(Type bridge, bool pressed, bool held)
        {
            bridge.GetField("DebugForcePlantRotationPressed", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(null, pressed);
            bridge.GetField("DebugForcePlantRotationHeld", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(null, held);
        }

        private void RunNewFeatureChecks()
        {
            Assembly mod = ModAssembly();
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            Type selType = ModType(mod, "BlueprintPlus.Features.BlueprintSelectAllFeature");
            Type rotType = ModType(mod, "BlueprintPlus.Features.PlantRotationFeature");
            Type bridge = ModType(mod, "BlueprintPlus.Core.DspCoreBridge");
            PlanetFactory factory = GameMain.localPlanet.factory;
            PlayerController controller = GameMain.mainPlayer.controller;
            PlayerAction_Build ab = controller.actionBuild;
            BuildTool_BlueprintCopy copy = ab.blueprintCopyTool;
            PlayerAction_Plant plant = controller.actionPlant;
            PlayerAction_Inspect inspect = controller.actionInspect;
            RaycastLogic rc = controller.cmd.raycast;
            bool oldShift = VFInput.shift, oldControl = VFInput.control, oldAlt = VFInput.alt;
            bool oldOnGui = VFInput.onGUIOperate, oldInScreen = VFInput.inScreen, oldOnGUI = VFInput.onGUI, oldReadyPlant = VFInput.readyToPlant, oldReadyBuild = VFInput.readyToBuild;
            float oldVal0 = VFInput.axis_button.value[0];
            bool oldDown0 = VFInput.axis_button.down[0];
            bool oldUp0 = VFInput.axis_button.up[0];
            VegeData oldCastVege = rc.castVege;
            VegeProto oldCastVegeProto = rc.castVegeProto;
            int oldCastCount = rc.castAllCount;
            RaycastData oldCast0 = rc.castAll != null && rc.castAll.Length > 0 ? rc.castAll[0] : default(RaycastData);
            var restored = new List<int>();
            try
            {
                bool sa = ConfigBoolValue(cfg, "BlueprintSelectAll");
                bool pr = ConfigBoolValue(cfg, "PlantRotationStep");
                bool hc = ConfigBoolValue(cfg, "PreserveHandCopyTransform");
                Check("new feature configs exist and default to on", sa && pr && hc,
                    "BlueprintSelectAll=" + sa + " PlantRotationStep=" + pr + " PreserveHandCopyTransform=" + hc);

                // ---------- Alt+A select all ----------
                ab.blueprintMode = EBlueprintMode.Copy;
                if (!copy.active) copy._Open();
                copy.ClearSelection();
                copy.RefreshBlueprintData();
                copy.DeterminePreviews();
                int expBuildings = 0;
                for (int i = 1; i < Math.Min(factory.entityCursor, factory.entityPool.Length); i++)
                    if (factory.entityPool[i].id == i) expBuildings++;
                for (int i = 1; i < Math.Min(factory.prebuildCursor, factory.prebuildPool.Length); i++)
                    if (factory.prebuildPool[i].id == i) expBuildings++;
                int expVeg = CountLiveCopyable(factory, rt);
                float t0 = Time.realtimeSinceStartup;
                // Turning off ordinary decoration-driven bounds must not clip an explicit all-selection.
                bool oldBounds = VegeBoundsConfigValue(cfg);
                try { SetVegeBoundsConfig(cfg, false); StaticCall(selType, "Trigger"); }
                finally { SetVegeBoundsConfig(cfg, oldBounds); }
                float selDt = Time.realtimeSinceStartup - t0;
                int[] decoIds = (int[])StaticCall(rt, "GetSelectedVegetationIds");
                int bpCount = copy.blueprint != null && copy.blueprint.buildings != null ? copy.blueprint.buildings.Length : -1;
                Log("Alt+A state: hasReform=" + copy.hasReform + " selectedObj=" + copy.selectedObjIds.Count + " deco=" + decoIds.Length +
                    " blueprint=" + bpCount + " areas=" + (copy.blueprint != null && copy.blueprint.areas != null ? copy.blueprint.areas.Length : -1) +
                    " gratBoxCursor=" + copy.curActiveAreaGratBoxCursor + " bpCursor=" + copy.bpCursor);
                Check("Alt+A selects all planet buildings and decorations/vegetation",
                    copy.selectedObjIds.Count == expBuildings && copy.preSelectObjIds.Count == 0 && decoIds.Length == expVeg && bpCount == expBuildings + expVeg,
                    "selectedBuildings=" + copy.selectedObjIds.Count + "/" + expBuildings + " preselection=" + copy.preSelectObjIds.Count +
                    " selectedVeg=" + decoIds.Length + "/" + expVeg +
                    " blueprintBuildings=" + bpCount + " expectedTotal=" + (expBuildings + expVeg));
                Check("Alt+A builds the blueprint and previews within a bounded time",
                    copy.bpCursor > 0 && selDt < 30f,
                    "bpCursor=" + copy.bpCursor + " seconds=" + selDt.ToString("F2") + " blueprintBuildings=" + bpCount);
                SetConfigBoolValue(cfg, "BlueprintSelectAll", false);
                copy.ClearSelection();
                copy.RefreshBlueprintData();
                copy.DeterminePreviews();
                StaticCall(selType, "Trigger");
                int[] offDeco = (int[])StaticCall(rt, "GetSelectedVegetationIds");
                bool offOk = copy.selectedObjIds.Count == 0 && offDeco.Length == 0;
                try { InvokeUxaSelectAll(); }
                finally { SetConfigBoolValue(cfg, "BlueprintSelectAll", true); }
                int[] uxaOnlyVeg = (int[])StaticCall(rt, "GetSelectedVegetationIds");
                Check("turning off BlueprintPlus select all keeps the original UXAssist building-only action",
                    offOk && expBuildings > 0 && copy.selectedObjIds.Count == expBuildings && uxaOnlyVeg.Length == 0,
                    $"btoDisabled={offOk} uxaBuildings={copy.selectedObjIds.Count}/{expBuildings} uxaCommittedVeg={uxaOnlyVeg.Length}");
                copy.ClearSelection();
                copy.ClearPreSelection();
                copy.RefreshBlueprintData();
                copy.DeterminePreviews();
                copy._Close();
                ab.blueprintMode = EBlueprintMode.None;

                // ---------- Alt+R hand-plant 90-degree step ----------
                Type uxaRot = null;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type found = asm.GetType("UXAssist.Patches.PlantRotationStep", false);
                    if (found != null) { uxaRot = found; break; }
                }
                if (uxaRot != null)
                {
                    try { StaticCall(uxaRot, "Uninit"); } catch (Exception de) { Log("UXA PlantRotationStep Uninit note: " + de.Message); }
                }
                bool keyOk = false;
                try { object[] ka = { false, false }; keyOk = (bool)StaticCall(bridge, "PollPlantRotationKey", ka); } catch { }
                Check("Alt+R plant rotation key is registered", keyOk, "keyHandle=" + keyOk);

                VegeProto vp = LDB.veges.Select(1504);
                if (vp == null) vp = LDB.veges.dataArray[0];
                plant.SetFactoryReferences();
                plant.SetHandVege(vp.ID);
                plant.cursorValid = true;
                plant.castGroundPos = _buildingAnchor;
                plant.castGroundPosSnapped = _buildingAnchor;
                plant.handPlantPreview = null;
                plant.DeterminePlantPreview();
                float yaw0 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                FieldInfo lastStep = rotType.GetField("_lastStepFrame", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                lastStep.SetValue(null, -1);
                SetDebugPlantRotation(bridge, true, true);
                plant.DeterminePlantPreview();
                float yaw1 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                plant.DeterminePlantPreview();
                float yaw2 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                lastStep.SetValue(null, Time.frameCount - 1);
                plant.DeterminePlantPreview();
                float yaw3 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                Check("Alt+R steps hand-planted vegetation to the next 90 degrees",
                    CloseAngle(yaw0, 0f) && CloseAngle(yaw1, 90f),
                    "yaw0=" + yaw0.ToString("F1") + " yaw1=" + yaw1.ToString("F1"));
                Check("Alt+R advances exactly one quarter turn per press and does not double-step while held",
                    CloseAngle(yaw2, 90f) && CloseAngle(yaw3, 180f),
                    "sameFrame=" + yaw2.ToString("F1") + " nextPress=" + yaw3.ToString("F1"));
                SetConfigBoolValue(cfg, "PlantRotationStep", false);
                plant.handPlantPreview = null;
                plant.DeterminePlantPreview();
                lastStep.SetValue(null, -1);
                plant.DeterminePlantPreview();
                float yawOff = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                SetConfigBoolValue(cfg, "PlantRotationStep", true);
                Check("Alt+R does nothing when its config is off", CloseAngle(yawOff, 0f),
                    "yaw=" + yawOff.ToString("F1"));
                VeinProto veinProto = null;
                for (int i = 0; i < LDB.veins.dataArray.Length; i++)
                {
                    VeinProto v = LDB.veins.dataArray[i];
                    if (v != null && v.ID > 0) { veinProto = v; break; }
                }
                bool veinOk = false;
                string veinDetail = "no vein proto";
                if (veinProto != null)
                {
                    SetDebugPlantRotation(bridge, false, false);
                    plant.SetHandVein(veinProto.ID);
                    plant.SetFactoryReferences();
                    plant.cursorValid = true;
                    plant.handPlantPreview = null;
                    plant.DeterminePlantPreview();
                    float vy0 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                    lastStep.SetValue(null, -1);
                    SetDebugPlantRotation(bridge, true, true);
                    plant.DeterminePlantPreview();
                    float vy1 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                    veinOk = CloseAngle(vy0, 0f) && CloseAngle(vy1, 90f);
                    veinDetail = "yaw0=" + vy0.ToString("F1") + " yaw1=" + vy1.ToString("F1");
                }
                Check("Alt+R also steps hand-planted veins", veinOk, veinDetail);
                SetDebugPlantRotation(bridge, false, false);
                plant.SetHandVein(0);
                plant.SetHandVege(0);
                plant.handPlantPreview = null;
                plant.SetNoneMode();

                // ---------- Shift+left-click copy keeps source scale + initial yaw ----------
                var fix = RestoreSnapshotIds(factory, rt, 0, 1);
                restored.AddRange(fix);
                if (fix.Count == 1)
                {
                    int srcId = fix[0];
                    VegeData src = factory.vegePool[srcId];
                    float expectedYaw = YawFromRot(src.pos, src.rot);
                    Vector3 expectedScl = src.scl;
                    rc.castVege = src;
                    rc.castVegeProto = LDB.veges.Select(src.protoId);
                    rc.castAllCount = 1;
                    RaycastData hit = default(RaycastData);
                    hit.objType = EObjectType.Vegetable;
                    hit.objId = srcId;
                    hit.rch.dist = 1f;
                    rc.castAll[0] = hit;
                    VFInput.shift = true;
                    VFInput.control = false;
                    VFInput.alt = false;
                    VFInput.onGUIOperate = false;
                    VFInput.onGUI = false;
                    VFInput.inScreen = true;
                    VFInput.readyToPlant = true;
                    VFInput.readyToBuild = true;
                    VFInput.axis_button.value[0] = 1f;
                    VFInput.axis_button.down[0] = true;
                    VFInput.axis_button.up[0] = false;
                    Log("Shift+click pre-state: copyBuilding=" + VFInput._copyBuilding + " readyPlant=" + VFInput.readyToPlant +
                        " readyBuild=" + VFInput.readyToBuild + " shift=" + VFInput.shift + " handVegeProto=" + plant.handVegeProtoId +
                        " handVeinProto=" + plant.handVeinProtoId + " plantActive=" + plant.active + " plantMode=" + plant.plantMode);
                    RunHandCopyTickWithFocusFixture(inspect);
                    Log("Shift+click post-state: handVegeProto=" + plant.handVegeProtoId + " handVeinProto=" + plant.handVeinProtoId +
                        " plantActive=" + plant.active + " plantMode=" + plant.plantMode + " cmdType=" + controller.cmd.type);
                    plant.SetFactoryReferences();
                    plant.cursorValid = true;
                    plant.castGroundPos = src.pos;
                    plant.castGroundPosSnapped = src.pos;
                    plant.handPlantPreview = null;
                    plant.DeterminePlantPreview();
                    ModelPreview preview = plant.handPlantPreview;
                    bool previewOk = preview != null && preview.type == EObjectType.Vegetable;
                    float gotYaw = previewOk ? preview.lrot : -999f;
                    float sclDist = previewOk ? Vector3.Distance(preview.scl, expectedScl) : -1f;
                    Check("Shift+left-click copy keeps the source decoration scale and initial yaw",
                        previewOk && CloseAngle(gotYaw, expectedYaw) && sclDist < 1e-4f,
                        "preview=" + previewOk + " yaw=" + gotYaw.ToString("F1") + " expectedYaw=" + expectedYaw.ToString("F1") +
                        " scl=" + (previewOk ? preview.scl.ToString("F3") : "null") + " expectedScl=" + expectedScl.ToString("F3") +
                        " sclDist=" + sclDist.ToString("E2"));
                }
                else
                {
                    Check("Shift+left-click copy fixture ready", false, "restored=" + fix.Count);
                }
            }
            catch (Exception e)
            {
                Check("new feature flow completes without exception", false, e.ToString());
            }
            finally
            {
                try { SetDebugPlantRotation(bridge, false, false); } catch { }
                try
                {
                    VFInput.shift = oldShift; VFInput.control = oldControl; VFInput.alt = oldAlt;
                    VFInput.onGUIOperate = oldOnGui; VFInput.inScreen = oldInScreen; VFInput.onGUI = oldOnGUI;
                    VFInput.readyToPlant = oldReadyPlant;
                    VFInput.readyToBuild = oldReadyBuild;
                    VFInput.axis_button.value[0] = oldVal0;
                    VFInput.axis_button.down[0] = oldDown0;
                    VFInput.axis_button.up[0] = oldUp0;
                    rc.castVege = oldCastVege;
                    rc.castVegeProto = oldCastVegeProto;
                    rc.castAllCount = oldCastCount;
                    if (rc.castAll != null && rc.castAll.Length > 0) rc.castAll[0] = oldCast0;
                }
                catch { }
                try
                {
                    plant.SetHandVein(0);
                    plant.SetHandVege(0);
                    plant.handPlantPreview = null;
                    plant.SetNoneMode();
                    controller.cmd.type = ECommand.None;
                }
                catch { }
                try { copy.ClearSelection(); if (copy.active) copy._Close(); ab.blueprintMode = EBlueprintMode.None; } catch { }
                for (int i = 0; i < restored.Count; i++)
                {
                    try { StaticCall(rt, "RemoveVegetation", factory, restored[i]); } catch { }
                }
            }
        }

        private static bool LiveVege(PlanetFactory factory, int id)
        {
            return factory != null && factory.vegePool != null && id > 0 && id < factory.vegeCursor && id < factory.vegePool.Length &&
                factory.vegePool[id].id == id;
        }

        private void RunBuildProtectionChecks()
        {
            Assembly mod = ModAssembly();
            Type cfg = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type rt = ModType(mod, "BlueprintPlus.Decoration.DecorationRuntime");
            PlanetFactory factory = GameMain.localPlanet.factory;
            bool defaultOn = ConfigBoolValue(cfg, "ProtectPlacedDecorationsOnBuild");
            Check("build protection config exists and defaults to on", defaultOn, "ProtectPlacedDecorationsOnBuild=" + defaultOn);
            MethodInfo rest = null;
            foreach (MethodInfo m in rt.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                if (m.Name == "RestoreVegetation" && m.GetParameters().Length == 3) { rest = m; break; }
            if (rest == null || _buildingVegSnaps.Count < 2)
            {
                Check("build protection fixture ready", false, "restore=" + (rest != null) + " snaps=" + _buildingVegSnaps.Count);
                return;
            }
            Vector3 anchor = _buildingAnchor;
            Vector3 up = anchor.normalized;
            Vector3 right = Vector3.Cross(Vector3.up, up).normalized;
            float radius = anchor.magnitude;
            var restored = new List<int>();
            try
            {
                object natSnap = _buildingVegSnaps[_buildingVegSnaps.Count - 2];
                object plrSnap = _buildingVegSnaps[_buildingVegSnaps.Count - 1];
                Vector3 natPos = (anchor + right * 0.5f).normalized * radius;
                Vector3 plrPos = (anchor - right * 0.5f).normalized * radius;
                SetSnapshotPlace(natSnap, natPos, true);
                SetSnapshotPlace(plrSnap, plrPos, false);
                object[] na = { factory, natSnap, null };
                object[] pa = { factory, plrSnap, null };
                bool natOk = (bool)rest.Invoke(null, na) && na[2] is int;
                bool plrOk = (bool)rest.Invoke(null, pa) && pa[2] is int;
                int natId = natOk ? (int)na[2] : 0;
                int plrId = plrOk ? (int)pa[2] : 0;
                if (natId > 0) restored.Add(natId);
                if (plrId > 0) restored.Add(plrId);
                bool flags = natId > 0 && plrId > 0 && factory.vegePool[natId].original && !factory.vegePool[plrId].original;
                ItemProto belt = LDB.items.Select(2003);
                int prebuildId = AddBeltPrebuild(factory, belt, anchor);
                Log("build protection fixture: anchor=" + anchor.ToString("F2") + " nat=" + natId + " plr=" + plrId +
                    " flags=" + flags + " prebuild=" + prebuildId + " beltColliderExt=" + (belt != null && belt.prefabDesc != null ? belt.prefabDesc.buildCollider.ext.ToString("F2") : "null"));
                if (prebuildId > 0) factory.BuildFinally(GameMain.mainPlayer, prebuildId);
                bool natLive = LiveVege(factory, natId);
                bool plrLive = LiveVege(factory, plrId);
                bool plrLinked = plrLive && factory.vegePool[plrId].modelId > 0 && factory.vegePool[plrId].colliderId > 0;
                Check("building completion removes natural vegetation but keeps the player-placed decoration",
                    flags && prebuildId > 0 && !natLive && plrLive && plrLinked,
                    "flags=" + flags + " prebuild=" + prebuildId + " naturalAlive=" + natLive + " playerAlive=" + plrLive + " playerLinked=" + plrLinked);

                SetConfigBoolValue(cfg, "ProtectPlacedDecorationsOnBuild", false);
                Vector3 anchor2 = (anchor + right * 4f).normalized * radius;
                Vector3 natPos2 = (anchor2 + right * 0.5f).normalized * radius;
                Vector3 plrPos2 = (anchor2 - right * 0.5f).normalized * radius;
                SetSnapshotPlace(natSnap, natPos2, true);
                SetSnapshotPlace(plrSnap, plrPos2, false);
                object[] nb = { factory, natSnap, null };
                object[] pb = { factory, plrSnap, null };
                bool natOk2 = (bool)rest.Invoke(null, nb) && nb[2] is int;
                bool plrOk2 = (bool)rest.Invoke(null, pb) && pb[2] is int;
                int natId2 = natOk2 ? (int)nb[2] : 0;
                int plrId2 = plrOk2 ? (int)pb[2] : 0;
                if (natId2 > 0) restored.Add(natId2);
                if (plrId2 > 0) restored.Add(plrId2);
                int prebuildId2 = AddBeltPrebuild(factory, belt, anchor2);
                if (prebuildId2 > 0) factory.BuildFinally(GameMain.mainPlayer, prebuildId2);
                bool natLive2 = LiveVege(factory, natId2);
                bool plrLive2 = LiveVege(factory, plrId2);
                SetConfigBoolValue(cfg, "ProtectPlacedDecorationsOnBuild", true);
                Check("building completion removes the player-placed decoration again when protection is off",
                    prebuildId2 > 0 && natId2 > 0 && plrId2 > 0 && !natLive2 && !plrLive2,
                    "prebuild=" + prebuildId2 + " nat=" + natId2 + " alive=" + natLive2 + " plr=" + plrId2 + " alive=" + plrLive2);
            }
            catch (Exception e)
            {
                try { SetConfigBoolValue(cfg, "ProtectPlacedDecorationsOnBuild", true); } catch { }
                Check("build protection flow completes without exception", false, e.ToString());
            }
            finally
            {
                try { SetConfigBoolValue(cfg, "ProtectPlacedDecorationsOnBuild", true); } catch { }
                for (int i = 0; i < restored.Count; i++)
                {
                    if (LiveVege(factory, restored[i]))
                    {
                        try { StaticCall(rt, "RemoveVegetation", factory, restored[i]); } catch { }
                    }
                }
            }
        }

        private static void SetSnapshotPlace(object snapshot, Vector3 pos, bool original)
        {
            snapshot.GetType().GetField("Pos").SetValue(snapshot, pos);
            SimpleHash hash = default(SimpleHash);
            hash.InitHashBits(pos.x, pos.y, pos.z);
            snapshot.GetType().GetField("HashBits").SetValue(snapshot, hash.bits);
            byte flags = (byte)snapshot.GetType().GetField("StateFlags").GetValue(snapshot);
            flags = original ? (byte)(flags | 0x80) : (byte)(flags & 0x7F);
            snapshot.GetType().GetField("StateFlags").SetValue(snapshot, flags);
        }

        private int AddBeltPrebuild(PlanetFactory factory, ItemProto belt, Vector3 pos)
        {
            if (factory == null || belt == null || belt.prefabDesc == null) return 0;
            PrebuildData pb = default(PrebuildData);
            pb.isDestroyed = false;
            pb.protoId = (short)belt.ID;
            pb.modelIndex = (short)belt.prefabDesc.modelIndex;
            pb.pos = pos;
            pb.pos2 = pos;
            pb.rot = Quaternion.identity;
            pb.rot2 = Quaternion.identity;
            pb.tilt = 0f;
            pb.InitParametersArray(0);
            try { return factory.AddPrebuildDataWithComponents(pb); }
            catch (Exception e) { Log("AddBeltPrebuild failed: " + e); return 0; }
        }

        private static bool IsFinite(Vector3 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        private static bool IsFinite(Quaternion q) => !float.IsNaN(q.x) && !float.IsNaN(q.y) && !float.IsNaN(q.z) && !float.IsNaN(q.w) && !float.IsInfinity(q.x) && !float.IsInfinity(q.y) && !float.IsInfinity(q.z) && !float.IsInfinity(q.w);

        private static void PasteConditions(BuildTool_BlueprintPaste paste, out string s)
        {
            var sb = new StringBuilder();
            int limit = Math.Min(paste.bpCursor, paste.bpPool.Length);
            for (int i = 0; i < limit; i++)
            {
                BuildPreview b = paste.bpPool[i];
                sb.Append(i).Append(':').Append(b == null ? "null" : b.condition.ToString()).Append(' ');
            }
            s = sb.ToString();
        }

        private static int StackCount(object hist, string field)
        {
            object stack = hist.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(hist);
            return (int)stack.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(stack, null);
        }

        private static List<int> FindRestoredIds(PlanetFactory factory, Type rt, int[] beforeIds, List<object> snapList)
        {
            var live = new List<int>();
            for (int id = 1; id < Math.Min(factory.vegeCursor, factory.vegePool.Length); id++)
            {
                if (factory.vegePool[id].id != id || !(bool)StaticCall(rt, "IsCopyableVegetation", factory.vegePool[id])) continue;
                for (int i = 0; i < snapList.Count; i++)
                {
                    short p = FieldOf<short>(snapList[i], "ProtoId");
                    Vector3 pos = FieldOf<Vector3>(snapList[i], "Pos");
                    Vector3 scl = FieldOf<Vector3>(snapList[i], "Scl");
                    if (factory.vegePool[id].protoId == p && Dist(factory.vegePool[id].pos, pos) < 1e-3f && Dist(factory.vegePool[id].scl, scl) < 0.003f)
                    { live.Add(id); break; }
                }
            }
            return live;
        }

        private static int CountLiveCopyable(PlanetFactory factory, Type rt)
        {
            int count = 0;
            for (int i = 1; i < Math.Min(factory.vegeCursor, factory.vegePool.Length); i++)
                if (factory.vegePool[i].id == i && (bool)StaticCall(rt, "IsCopyableVegetation", factory.vegePool[i])) count++;
            return count;
        }

        private static bool RoundTripMatches(BlueprintData bp, out string info)
        {
            info = "";
            try
            {
                string text = bp.ToBase64String();
                BlueprintData read = BlueprintData.CreateNew(text);
                if (read == null || !read.isValid) { info = "CreateNew returned null/invalid len=" + (text == null ? -1 : text.Length); return false; }
                if (read.buildings == null || read.buildings.Length != bp.buildings.Length) { info = "building count differs"; return false; }
                for (int i = 0; i < bp.buildings.Length; i++)
                {
                    BlueprintBuilding a = bp.buildings[i], b = read.buildings[i];
                    if (a.itemId != b.itemId || a.modelIndex != b.modelIndex || a.yaw != b.yaw || a.localOffset_x != b.localOffset_x || a.localOffset_z != b.localOffset_z || a.parameters == null || b.parameters == null || a.parameters.Length != b.parameters.Length) { info = "field mismatch at " + i; return false; }
                    for (int p = 0; p < a.parameters.Length; p++) if (a.parameters[p] != b.parameters[p]) { info = "param mismatch at " + i + "/" + p; return false; }
                }
                info = "encoded len=" + text.Length + " buildings=" + read.buildings.Length + " isValid=" + read.isValid;
                return true;
            }
            catch (Exception e) { info = e.GetType().Name + ": " + e.Message; return false; }
        }
    }
}
