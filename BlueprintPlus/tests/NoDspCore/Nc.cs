using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static class Nc
    {
        public const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        public static Action<string, bool, string> OnResult;

        public static void Report(string name, bool ok, string detail = "")
        {
            if (OnResult != null) OnResult(name, ok, detail ?? "");
            else Debug.Log((ok ? "PASS " : "FAIL ") + name + " " + detail);
        }

        public static void Safe(string name, Action body)
        {
            try { body(); }
            catch (Exception e) { Report(name, false, "EX " + e.GetType().Name + ": " + e.Message); }
        }

        public static IEnumerator SafeEnum(string name, Func<IEnumerator> body)
        {
            IEnumerator inner = null;
            try { inner = body(); }
            catch (Exception e) { Report(name, false, "EX start " + e.Message); yield break; }
            while (true)
            {
                bool more;
                try { more = inner.MoveNext(); }
                catch (Exception e) { Report(name, false, "EX step " + e.Message); yield break; }
                if (!more) yield break;
                yield return inner.Current;
            }
        }

        public static void WithLocalChord(int mask, KeyCode key, Action action)
        {
            var patch = new Harmony("bpto.nc.chord." + Guid.NewGuid().ToString("N"));
            try
            {
                Type lf = NcTypes.LocalHotkeyFallback;
                NcHooks.ModMask = mask;
                NcHooks.DownKey = key;
                patch.Patch(lf.GetMethod("CurrentModifierMask", All), prefix: new HarmonyMethod(typeof(NcHooks), "ModMaskPrefix"));
                patch.Patch(lf.GetMethod("QueryKeyDown", All), prefix: new HarmonyMethod(typeof(NcHooks), "KeyDownPrefix"));
                action();
            }
            finally
            {
                NcHooks.DownKey = KeyCode.None;
                NcHooks.ModMask = 0;
                patch.UnpatchSelf();
            }
        }

        public static void TickLocalChord(int mask, KeyCode key)
        {
            WithLocalChord(mask, key, () =>
                NcTypes.LocalHotkeyFallback.GetMethod("Tick", All).Invoke(null, null));
        }

        public static string HotDisplay(int index)
        {
            return (string)NcTypes.LocalHotkeyFallback.GetMethod("GetEffectiveDisplay", All).Invoke(null, new object[] { index });
        }

        public static int LocalCount()
        {
            return (int)NcTypes.LocalHotkeyFallback.GetMethod("LocalFallbackCount", All).Invoke(null, null);
        }
    }
}
