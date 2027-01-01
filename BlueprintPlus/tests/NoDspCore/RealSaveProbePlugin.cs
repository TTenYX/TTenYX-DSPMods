using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static class SaveBlockHooks
    {
        public static int Blocks;

        public static bool Pre()
        {
            Blocks++;
            return false;
        }
    }

    [BepInPlugin("TTenYX.DSP.BlueprintPlus.RealSaveProbe", "BPTO RealSave Probe", "1.0.0")]
    public partial class RealSaveProbePlugin : BaseUnityPlugin
    {
        internal const string NamespaceStr = "BlueprintPlus.NoDspCoreChecks";

        private readonly UTF8Encoding _utf8NoBom = new UTF8Encoding(false);
        private readonly List<string> _lines = new List<string>();

        private string _dir = "";
        private string _saveRoot = "";
        private string _libRoot = "";
        private string _saveName = "";
        private string _saveLabel = "";
        private string _expectModdsv = "";
        private float _soakSeconds = 35f;
        private int _expectMin = 1;

        private float _inWorldAt = -1f;
        private bool _done;
        private string _finishReason = "normal";
        private int _pass;
        private int _fail;

        private FieldInfo _noSaveField;
        private int _guardPatched;
        private string _guardInitError = "";

        private int _lastLiveEntities;
        private int _lastLibTxtCount;
        private bool _expectMinEntitiesPass;

        private void Awake()
        {
            _dir = Path.GetDirectoryName(base.Info.Location) ?? ".";
            AudioListener.volume = 0f;
            Application.runInBackground = true;
            GameSave.dontSaveToLastExit = true;
            InstallSaveGuards();
            Nc.OnResult = ReportFromNc;
            DontDestroyOnLoad(gameObject);
            StartCoroutine(MainFlow());
        }

        private void InstallSaveGuards()
        {
            try
            {
                _noSaveField = typeof(GameSave).GetField("dontSaveToLastExit", BindingFlags.Public | BindingFlags.Static);
                if (_noSaveField != null) _noSaveField.SetValue(null, true);
            }
            catch (Exception e)
            {
                _guardInitError += "field:" + e.Message + "; ";
            }

            Harmony harmony = new Harmony("bpto.realsave.saveguard");
            string[] names = { "SaveCurrentGame", "AutoSave", "AutoSaveAfterErrored", "SaveAsLastExit" };
            foreach (string mn in names)
            {
                try
                {
                    MethodInfo m = typeof(GameSave).GetMethod(mn, BindingFlags.Public | BindingFlags.Static);
                    if (m != null)
                    {
                        harmony.Patch(m, prefix: new HarmonyMethod(typeof(SaveBlockHooks), "Pre"));
                        _guardPatched++;
                    }
                    else
                    {
                        Debug.LogWarning("[REALSAVE] SaveGuard target method missing: " + mn);
                        _guardInitError += "missing:" + mn + "; ";
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[REALSAVE] SaveGuard patch failed for " + mn + ": " + e.Message);
                    _guardInitError += mn + ":" + e.Message + "; ";
                }
            }
            Debug.Log("[REALSAVE] SaveGuard installed patched=" + _guardPatched + " dontSaveField=" + (_noSaveField != null));
        }

        private void Update()
        {
            AudioListener.volume = 0f;
            Application.runInBackground = true;
            SetNoSaveGuard();
            if (_done) return;

            if (_inWorldAt > 0f && Time.realtimeSinceStartup - _inWorldAt > 258f)
            {
                _finishReason = "IN_WORLD_TIME_CAP";
                Info("IN_WORLD_TIME_CAP elapsed=" + (Time.realtimeSinceStartup - _inWorldAt).ToString("0.0"));
                Debug.Log("IN_WORLD_TIME_CAP");
                Check("in-world finished before hard time cap", false, "IN_WORLD_TIME_CAP");
                Finish();
            }
        }

        private void ReportFromNc(string n, bool ok, string d)
        {
            Check(n, ok, d ?? "");
        }

        private void Check(string name, bool ok, string detail = "")
        {
            if (_done) return;
            if (ok) _pass++; else _fail++;
            string line = (ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " -- " + detail);
            _lines.Add(line);
            Debug.Log("[REALSAVE] " + line);
            FlushLines();
        }

        private new void Info(string msg)
        {
            string line = "INFO " + msg;
            _lines.Add(line);
            Debug.Log("[REALSAVE] " + msg);
            FlushLines();
        }

        private void FlushLines()
        {
            try
            {
                File.WriteAllLines(Path.Combine(_dir, "realprobe.log"), _lines.ToArray(), _utf8NoBom);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[REALSAVE] FlushLines failed: " + e.Message);
            }
        }

        private void Finish()
        {
            if (_done) return;
            _done = true;
            AudioListener.volume = 0f;
            SetNoSaveGuard();
            GameSave.dontSaveToLastExit = true;

            string summary = "PROBE_SUMMARY pass=" + _pass + " fail=" + _fail;
            _lines.Add("INFO finish reason=" + _finishReason
                + " saveGuardBlocks=" + SaveBlockHooks.Blocks
                + " guardPatched=" + _guardPatched
                + " inWorldSeconds=" + (_inWorldAt > 0f ? (Time.realtimeSinceStartup - _inWorldAt).ToString("0.0") : "n/a"));
            _lines.Add(summary);
            Debug.Log(summary);
            Debug.Log("[REALSAVE] " + summary);

            try
            {
                File.WriteAllLines(Path.Combine(_dir, "realprobe.log"), _lines.ToArray(), _utf8NoBom);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[REALSAVE] write realprobe.log failed: " + e.Message);
            }
            try
            {
                File.WriteAllText(Path.Combine(_dir, "probe-done.txt"),
                    "pass=" + _pass + " fail=" + _fail + "\n", _utf8NoBom);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[REALSAVE] write probe-done.txt failed: " + e.Message);
            }

            Application.Quit();
        }

        private void SetNoSaveGuard()
        {
            try
            {
                GameSave.dontSaveToLastExit = true;
                if (_noSaveField != null) _noSaveField.SetValue(null, true);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[REALSAVE] SetNoSaveGuard failed: " + e.Message);
            }
        }

        private static string NormPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            try { return Path.GetFullPath(p).TrimEnd('\\', '/'); }
            catch { return p.TrimEnd('\\', '/'); }
        }

        private static bool IsUnderOrEqual(string child, string root)
        {
            if (string.IsNullOrEmpty(child) || string.IsNullOrEmpty(root)) return false;
            string c = NormPath(child);
            string r = NormPath(root);
            if (string.Equals(c, r, StringComparison.OrdinalIgnoreCase)) return true;
            return c.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryReadSeed(object d, out int value)
        {
            value = 0;
            if (d == null) return false;
            string[] names = { "seed", "galaxySeed" };
            foreach (string n in names)
            {
                try
                {
                    FieldInfo f = d.GetType().GetField(n, Nc.All);
                    object raw = f != null ? f.GetValue(d) : null;
                    PropertyInfo p = f == null ? d.GetType().GetProperty(n, Nc.All) : null;
                    if (p != null) raw = p.GetValue(d, null);
                    if (raw != null) { value = Convert.ToInt32(raw); return true; }
                }
                catch { }
            }
            return false;
        }

        private static bool ReadStaticBool(Type t, string name)
        {
            try
            {
                FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (f != null) return (bool)f.GetValue(null);
                PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                return p != null && (bool)p.GetValue(null, null);
            }
            catch { return false; }
        }

        private static string SafeAsmName(Assembly a)
        {
            try { return a.GetName().Name; } catch { return ""; }
        }

        private static Type SafeGetType(Assembly a, string fullName)
        {
            try { return a.GetType(fullName, false); } catch { return null; }
        }

        private static Type FindTypeByShortName(string shortName)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = SafeGetType(a, shortName);
                if (t != null && t.Name == shortName) return t;
            }
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach (Type t in a.GetExportedTypes())
                        if (t != null && t.Name == shortName) return t;
                }
                catch { }
            }
            return null;
        }

        private int CloseAllMessageBoxes()
        {
            int invoked = 0;
            Type t = FindTypeByShortName("UIMessageBox");
            if (t == null) return 0;
            string[] wanted = { "CloseAll", "CloseAllMessage", "CloseAllMessages" };
            foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (m.GetParameters().Length != 0) continue;
                bool match = false;
                foreach (string w in wanted) if (m.Name == w) match = true;
                if (!match) continue;
                try { m.Invoke(null, null); invoked++; }
                catch (Exception e) { Info("CloseAllMessageBoxes invoke failed: " + Unwrap(e).Message); }
            }
            return invoked;
        }

        private static long FileLengthSafe(string p)
        {
            try { return File.Exists(p) ? new FileInfo(p).Length : 0L; }
            catch { return 0L; }
        }
    }
}
