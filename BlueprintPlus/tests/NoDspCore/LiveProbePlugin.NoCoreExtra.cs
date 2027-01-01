using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.LiveProbe
{
    internal static class NcPlantInputFixture
    {
        private static readonly Harmony PatchInstance = new Harmony("TTenYX.DSP.BlueprintPlus.NoCorePlantInput");
        private static bool _installed;
        public static bool Active;
        public static bool Pressed;
        public static bool Held;

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            PatchInstance.Patch(AccessTools.Method(typeof(Input), "GetKey", new[] { typeof(KeyCode) }),
                prefix: new HarmonyMethod(typeof(NcPlantInputFixture), nameof(GetKeyPrefix)));
            PatchInstance.Patch(AccessTools.Method(typeof(Input), "GetKeyDown", new[] { typeof(KeyCode) }),
                prefix: new HarmonyMethod(typeof(NcPlantInputFixture), nameof(GetKeyDownPrefix)));
        }

        private static bool IsModifier(KeyCode key)
        {
            return key == KeyCode.LeftShift || key == KeyCode.RightShift ||
                   key == KeyCode.LeftControl || key == KeyCode.RightControl ||
                   key == KeyCode.LeftAlt || key == KeyCode.RightAlt;
        }

        public static bool GetKeyPrefix(KeyCode key, ref bool __result)
        {
            if (!Active) return true;
            if (IsModifier(key))
            {
                __result = key == KeyCode.LeftAlt;
                return false;
            }
            if (key == KeyCode.R)
            {
                __result = Held || Pressed;
                return false;
            }
            return true;
        }

        public static bool GetKeyDownPrefix(KeyCode key, ref bool __result)
        {
            if (!Active) return true;
            if (key == KeyCode.R)
            {
                __result = Pressed;
                return false;
            }
            return true;
        }
    }

    public sealed partial class LiveProbePlugin
    {
        private IEnumerator _noCoreRoutine;
        private float _worldReadyAt;

        private void StartNoCoreStage()
        {
            _noCoreRoutine = NoCoreExtraSequence();
            _stage = 31;
            _frames = 0;
        }

        private bool SafeAdvanceNoCore()
        {
            try
            {
                return _noCoreRoutine != null && _noCoreRoutine.MoveNext();
            }
            catch (Exception e)
            {
                Check("no-core extra sequence completed without exception", false, e.ToString());
                return false;
            }
        }

        private void NcResult(string name, bool ok, string detail)
        {
            Check(name, ok, detail);
        }

        private void ReportNcInvokeError(string name, Exception e)
        {
            Exception inner = e is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : e;
            Check("nc invoke " + name, false, inner.ToString());
        }

        private object[] NcArgsFor(string name)
        {
            if (name == "CheckEnvironment")
                return new object[]
                {
                    Path.GetFullPath(Path.Combine(BepInEx.Paths.ConfigPath, "..")),
                    GameConfig.gameSaveFolder,
                    GameConfig.blueprintFolder
                };
            if (name == "RunBrowserFeatureChecks")
                return new object[] { GameConfig.blueprintFolder };
            return new object[0];
        }

        private IEnumerator NoCoreExtraSequence()
        {
            Assembly probeAsm = typeof(LiveProbePlugin).Assembly;
            Type ncType = probeAsm.GetType("BlueprintPlus.NoDspCoreChecks.Nc", false);
            if (ncType == null)
            {
                Check("no-core Nc base type present in probe assembly", false, "type missing");
                yield break;
            }
            ncType.GetField("OnResult", BindingFlags.Public | BindingFlags.Static).SetValue(null, new Action<string, bool, string>(NcResult));
            Log("NO_CORE_EXTRAS_BEGIN");
            GameSave.dontSaveToLastExit = true;

            string[] syncNames =
            {
                "CheckEnvironment",
                "RunBug1Check",
                "RunBug2Check",
                "RunBug3UndoCapacity",
                "RunGameplayToggleChecks",
                "TestInspectorPanelToggles",
                "RunRemainingConfigToggleChecks",
                "RunSelectAllCheck"
            };
            foreach (string name in syncNames)
            {
                Log("NO_CORE_SYNC_BEGIN " + name);
                try
                {
                    Type checks = probeAsm.GetType("BlueprintPlus.NoDspCoreChecks.NcChecks", true);
                    MethodInfo m = checks.GetMethod(name, BindingFlags.Public | BindingFlags.Static);
                    if (m == null)
                        Check("nc method present " + name, false, "method not found on NcChecks");
                    else
                        m.Invoke(null, NcArgsFor(name));
                }
                catch (Exception e)
                {
                    ReportNcInvokeError(name, e);
                }
                UIMessageBox.CloseAllMessage();
                for (int f = 0; f < 3; f++) yield return null;
                Log("NO_CORE_SYNC_END " + name);
            }

            string[] coNames =
            {
                "RunPlantAndHotkeyChecks",
                "RunBrowserFeatureChecks",
                "RunBug4HintCheck"
            };
            foreach (string name in coNames)
            {
                Log("NO_CORE_CO_BEGIN " + name);
                IEnumerator co = null;
                try
                {
                    Type checks = probeAsm.GetType("BlueprintPlus.NoDspCoreChecks.NcChecks", true);
                    MethodInfo m = checks.GetMethod(name, BindingFlags.Public | BindingFlags.Static);
                    if (m == null)
                    {
                        Check("nc method present " + name, false, "method not found on NcChecks");
                        continue;
                    }
                    co = m.Invoke(null, NcArgsFor(name)) as IEnumerator;
                    if (co == null) Check("nc coroutine non-null " + name, false, "returned null");
                }
                catch (Exception e)
                {
                    ReportNcInvokeError(name, e);
                }
                if (co != null)
                {
                    while (true)
                    {
                        bool more = false;
                        bool faulted = false;
                        try { more = co.MoveNext(); }
                        catch (Exception e) { ReportNcInvokeError(name + " step", e); faulted = true; }
                        if (faulted || !more) break;
                        UIMessageBox.CloseAllMessage();
                        yield return null;
                    }
                    try { (co as IDisposable)?.Dispose(); } catch { }
                }
                UIMessageBox.CloseAllMessage();
                for (int f = 0; f < 4; f++) yield return null;
                Log("NO_CORE_CO_END " + name);
            }

            NcPlantInputFixture.Active = false;
            NcPlantInputFixture.Pressed = false;
            NcPlantInputFixture.Held = false;
            Log("NO_CORE_EXTRAS_COMPLETE");
        }

        public static bool NoCoreSelectAllMask(ref int __result) { __result = 4; return false; }

        public static bool NoCoreSelectAllDown(KeyCode key, ref bool __result)
        {
            __result = key == KeyCode.A;
            return false;
        }

        private sealed class LocalShelfSaveBridge
        {
            public void Export(BinaryWriter writer) => CallShelf("Export", writer);
            public void Import(BinaryReader reader) => CallShelf("Import", reader);
            public void IntoOtherSave() => CallShelf("Reset");

            private static void CallShelf(string method, params object[] args)
            {
                Type shelf = ModAssembly().GetTypes().First(t => t.Name == "QuickBlueprintShelf");
                AccessTools.Method(shelf, method).Invoke(null, args);
            }
        }
    }
}
