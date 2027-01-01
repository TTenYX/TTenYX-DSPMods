using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public partial class RealSaveProbePlugin
    {
        private IEnumerator MainFlow()
        {
            Exception createErr = null;
            IEnumerator root = null;
            try { root = MainFlowBody(); }
            catch (Exception e) { createErr = Unwrap(e); }
            if (createErr != null)
            {
                Check("main flow exception", false, createErr.ToString());
                Finish();
                yield break;
            }

            Stack<IEnumerator> stack = new Stack<IEnumerator>();
            stack.Push(root);
            while (!_done && stack.Count > 0)
            {
                object cur;
                Exception stepErr;
                bool more = TryStep(stack.Peek(), out cur, out stepErr);
                if (stepErr != null)
                {
                    Check("main flow exception", false, stepErr.GetType().Name + ": " + stepErr.Message);
                    Info("exception stack: " + stepErr.StackTrace);
                    break;
                }
                if (!more)
                {
                    stack.Pop();
                    continue;
                }
                if (cur is IEnumerator nested)
                {
                    stack.Push(nested);
                    continue;
                }
                yield return cur;
            }
            Finish();
        }

        private static bool TryStep(IEnumerator e, out object cur, out Exception err)
        {
            cur = null;
            err = null;
            if (e == null) return false;
            try
            {
                bool more = e.MoveNext();
                if (more) cur = e.Current;
                return more;
            }
            catch (Exception ex)
            {
                err = Unwrap(ex);
                return false;
            }
        }

        private static Exception Unwrap(Exception e)
        {
            if (e is TargetInvocationException tie && tie.InnerException != null) return tie.InnerException;
            return e;
        }

        private MethodInfo FindNc(string methodName)
        {
            Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (Assembly a in asms)
                {
                    bool isProbeA = string.Equals(SafeAsmName(a), "ProbeA", StringComparison.Ordinal);
                    if (pass == 0 && !isProbeA) continue;
                    if (pass == 1 && isProbeA) continue;
                    Type t = SafeGetType(a, NamespaceStr + ".NcChecks");
                    if (t == null) continue;
                    MethodInfo m = t.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
                    if (m != null) return m;
                }
            }
            return null;
        }

        private bool InvokeNc(string methodName, object[] args)
        {
            MethodInfo mi = FindNc(methodName);
            if (mi == null)
            {
                Check("missing method " + methodName, false, "NcChecks static method not found");
                return false;
            }
            try
            {
                mi.Invoke(null, args);
                return true;
            }
            catch (Exception e)
            {
                Check("invoke " + methodName, false, Unwrap(e).Message);
                return false;
            }
        }

        private void CallSyncSafe(string label, Action body)
        {
            try { body(); }
            catch (Exception e) { Check("invoke " + label, false, Unwrap(e).Message); }
        }

        private IEnumerator DriveNcCo(string methodName, object[] args)
        {
            MethodInfo mi = FindNc(methodName);
            if (mi == null)
            {
                Check("missing method " + methodName, false, "NcChecks coroutine method not found");
                yield break;
            }
            IEnumerator inner = null;
            string invokeErr = null;
            try { inner = mi.Invoke(null, args) as IEnumerator; }
            catch (Exception e) { invokeErr = Unwrap(e).Message; }
            if (invokeErr != null)
            {
                Check("invoke " + methodName, false, invokeErr);
                yield break;
            }
            if (inner == null)
            {
                Check("invoke " + methodName, false, "returned null or non-IEnumerator");
                yield break;
            }

            Info("starting coroutine " + methodName);
            float c0 = Time.realtimeSinceStartup;
            while (!_done)
            {
                object cur;
                Exception stepErr;
                bool more = TryStep(inner, out cur, out stepErr);
                if (stepErr != null)
                {
                    Check("co " + methodName, false, stepErr.Message);
                    yield break;
                }
                if (!more) break;
                if (Time.realtimeSinceStartup - c0 > 170f)
                {
                    Check("co " + methodName + " timeout", false, "exceeded 170s wall");
                    yield break;
                }
                yield return cur;
            }
            Info("finished coroutine " + methodName + " in " + (Time.realtimeSinceStartup - c0).ToString("0.0") + "s");
        }

        private IEnumerator MainFlowBody()
        {
            if (!ReadInputFiles()) yield break;
            Check("save guard hooks installed", _guardPatched == 4 && _noSaveField != null,
                "patched=" + _guardPatched + " dontSaveField=" + (_noSaveField != null) + " err=" + _guardInitError);

            float m0 = Time.realtimeSinceStartup;
            while (!_done && !MenuReady())
            {
                if (Time.realtimeSinceStartup - m0 > 100f)
                {
                    Check("main menu ready within 100s", false, "timeout; dbDone=" + ReadStaticBool(typeof(VFPreload), "dbDone"));
                    yield break;
                }
                yield return null;
            }
            if (_done) yield break;

            int closed = CloseAllMessageBoxes();
            Info("main menu ready in " + (Time.realtimeSinceStartup - m0).ToString("0.0") + "s; msgCloseMethods=" + closed);
            for (int i = 0; i < 3; i++) yield return null;
            CloseAllMessageBoxes();

            float tLoad0 = Time.realtimeSinceStartup;
            SetNoSaveGuard();
            Time.timeScale = 1f;

            GameDesc desc = null;
            string descErr = null;
            try { desc = GameSave.LoadGameDesc(_saveName); }
            catch (Exception e) { descErr = e.Message; }
            if (desc == null)
            {
                Check("realsave LoadGameDesc non-null", false,
                    "saveName=" + _saveName + " folder=" + GameConfig.gameSaveFolder + " err=" + descErr);
                yield break;
            }
            Check("realsave LoadGameDesc non-null", true,
                "galaxySeed=" + desc.galaxySeed + " sandbox=" + desc.isSandboxMode + " goal=" + desc.goalLevel);

            string startErr = StartNamedSave(desc);
            SetNoSaveGuard();
            if (startErr != null)
            {
                Check("realsave DSPGame.StartGame invoked", false, startErr);
                yield break;
            }
            Info("load requested for " + _saveName + " saveFolder=" + GameConfig.gameSaveFolder);

            while (!_done)
            {
                SetNoSaveGuard();
                try
                {
                    if (GameMain.isPaused) GameMain.Resume();
                    Time.timeScale = 1f;
                }
                catch { }

                if (WorldReady())
                {
                    _inWorldAt = Time.realtimeSinceStartup;
                    Check("save load entered world", true, "loadSec=" + (Time.realtimeSinceStartup - tLoad0).ToString("0.00"));
                    Info("world entered in " + (Time.realtimeSinceStartup - tLoad0).ToString("0.0") + "s; tick=" + GameMain.gameTick);
                    ReportSeedMatch(desc);
                    break;
                }
                if (Time.realtimeSinceStartup - tLoad0 > 150f)
                {
                    Check("save load entered world", false,
                        "timeout 150s running=" + GameMain.isRunning + " tick=" + GameMain.gameTick
                        + " menuDemo=" + ReadStaticBool(typeof(DSPGame), "IsMenuDemo"));
                    yield break;
                }
                yield return null;
            }
            if (_done) yield break;

            yield return RunFeatureStage();
            yield return RunEvidenceStage();
            yield return RunSoakStage();
        }

        private bool ReadInputFiles()
        {
            string loadFile = Path.Combine(_dir, "load-save.txt");
            if (!File.Exists(loadFile))
            {
                Check("realsave load-save.txt readable", false, "missing " + loadFile);
                return false;
            }
            try { _saveName = File.ReadAllText(loadFile, Encoding.UTF8).Trim(); }
            catch (Exception e)
            {
                Check("realsave load-save.txt readable", false, e.Message);
                return false;
            }
            if (_saveName.EndsWith(".dsv", StringComparison.OrdinalIgnoreCase))
                _saveName = _saveName.Substring(0, _saveName.Length - 4);
            if (_saveName.Length == 0)
            {
                Check("realsave load-save.txt readable", false, "empty saveName");
                return false;
            }

            _saveRoot = ReadOptionalTxt("save-root.txt");
            _libRoot = ReadOptionalTxt("lib-root.txt");
            _saveLabel = ReadOptionalTxt("save-label.txt");
            _expectModdsv = ReadOptionalTxt("expect-moddsv.txt");

            int v;
            _soakSeconds = 35f;
            if (int.TryParse(ReadOptionalTxt("soak-seconds.txt"), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v > 0)
                _soakSeconds = v;
            _expectMin = 1;
            if (int.TryParse(ReadOptionalTxt("expect-min-entities.txt"), NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                _expectMin = v;

            Info("inputs saveName=" + _saveName + " label=" + _saveLabel + " saveRoot=" + _saveRoot
                + " libRoot=" + _libRoot + " soakSec=" + _soakSeconds + " expectMin=" + _expectMin
                + " expectModdsv=[" + _expectModdsv + "]");
            return true;
        }

        private string ReadOptionalTxt(string name)
        {
            string p = Path.Combine(_dir, name);
            if (!File.Exists(p)) return "";
            try { return File.ReadAllText(p, Encoding.UTF8).Trim(); }
            catch (Exception e) { Info("read " + name + " failed: " + e.Message); return ""; }
        }

        private string StartNamedSave(GameDesc desc)
        {
            try
            {
                SetNoSaveGuard();
                Time.timeScale = 1f;
                typeof(UIMainMenu).GetField("locked", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.SetValue(UIRoot.instance.uiMainMenu, true);
                DSPGame.StartGame(_saveName);
                DSPGame.WillEnableSandboxTools = desc.isSandboxMode;
                DSPGame.LoadWithGoalLevel = desc.goalLevel;
                DSPGame.RecordPlayVersion();
                SetNoSaveGuard();
                return null;
            }
            catch (Exception e)
            {
                return Unwrap(e).ToString();
            }
        }

        private void ReportSeedMatch(GameDesc desc)
        {
            int s1 = 0, s2 = 0;
            bool h1 = TryReadSeed(desc, out s1);
            bool h2 = GameMain.data != null && TryReadSeed(GameMain.data.gameDesc, out s2);
            if (h1 && h2)
                Check("realsave loaded seed matches save desc", s1 == s2, "descSeed=" + s1 + " worldSeed=" + s2);
            else
                Info("seed field missing on GameDesc; skipped seed match (descRead=" + h1 + " worldRead=" + h2 + ")");
        }

        private static bool MenuReady()
        {
            return ReadStaticBool(typeof(VFPreload), "dbDone")
                && UIRoot.instance != null
                && UIRoot.instance.uiMainMenu != null
                && UIRoot.instance.uiMainMenu.isActiveAndEnabled;
        }

        private static bool WorldReady()
        {
            return GameMain.isRunning
                && GameMain.data != null
                && GameMain.localPlanet != null
                && GameMain.mainPlayer != null
                && GameMain.data.localLoadedPlanetFactory != null
                && !ReadStaticBool(typeof(DSPGame), "IsMenuDemo")
                && GameMain.gameTick >= 1;
        }
    }
}
