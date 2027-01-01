using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        public static void CheckEnvironment(string expectedConfigDir, string expectedSaveDir, string expectedLibDir)
        {
            Nc.Safe("env plugin guids without dspcore", () =>
            {
                var bad = new List<string>();
                foreach (var kv in Chainloader.PluginInfos)
                {
                    string key = kv.Key ?? "";
                    string guid = kv.Value != null && kv.Value.Metadata != null ? kv.Value.Metadata.GUID ?? "" : "";
                    if (key.IndexOf("dspcore", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        guid.IndexOf("dspcore", StringComparison.OrdinalIgnoreCase) >= 0)
                        bad.Add(key + "/" + guid);
                }
                Nc.Report("env plugin guids without dspcore", bad.Count == 0, "pluginCount=" + Chainloader.PluginInfos.Count + " bad=" + string.Join(",", bad.ToArray()));
            });

            Nc.Safe("env loaded assemblies without DSPCore", () =>
            {
                Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                var bad = asms.Where(a => a != null && a.GetName() != null && string.Equals(a.GetName().Name, "DSPCore", StringComparison.OrdinalIgnoreCase))
                    .Select(a => a.GetName().Name).ToArray();
                Nc.Report("env loaded assemblies without DSPCore", bad.Length == 0, "assemblies=" + asms.Length + " bad=" + string.Join(",", bad));
            });

            Nc.Safe("env DspCoreBridge registration flags all false", () =>
            {
                Type bt = NcTypes.DspCoreBridge;
                string[] names = { "OptionsRegistered", "QuickSaveRegistered", "QuickKeyRegistered" };
                bool ok = true;
                string detail = "";
                foreach (string n in names)
                {
                    bool found = MemberExists(bt, n);
                    object val = found ? GetMemberValue(bt, n) : null;
                    bool flag = found && val is bool b && !b;
                    ok = ok && flag;
                    detail += n + "=" + (found ? (val != null ? val.ToString() : "null") : "missing") + "; ";
                }
                Nc.Report("env DspCoreBridge registration flags all false", ok, detail);
            });

            Nc.Safe("env KeyRegistered array 14 all false", () =>
            {
                FieldInfo f = NcTypes.DspCoreBridge.GetField("KeyRegistered", Nc.All);
                var arr = f != null ? f.GetValue(null) as bool[] : null;
                bool ok = arr != null && arr.Length == 14 && arr.All(v => !v);
                string detail = arr == null ? "KeyRegistered null" : "len=" + arr.Length + " trueCount=" + arr.Count(v => v);
                Nc.Report("env KeyRegistered array 14 all false", ok, detail);
            });

            Nc.Safe("env local fallback count is 14", () =>
            {
                int cnt = Nc.LocalCount();
                Nc.Report("env local fallback count is 14", cnt == 14, "LocalCount=" + cnt);
            });

            Nc.Safe("env hotkey config entries 0 and 13 exist", () =>
            {
                bool ok = NcCfg.Hot(0) != null && NcCfg.Hot(13) != null;
                Nc.Report("env hotkey config entries 0 and 13 exist", ok,
                    "hot0=" + (NcCfg.Hot(0) != null ? NcCfg.Hot(0).Value : "null") + " hot13=" + (NcCfg.Hot(13) != null ? NcCfg.Hot(13).Value : "null"));
            });

            Nc.Safe("env AllKeys count is 42", () =>
            {
                int len = NcCfg.AllKeys != null ? NcCfg.AllKeys.Length : -1;
                Nc.Report("env AllKeys count is 42", len == 42, "AllKeys.Length=" + len);
            });

            Nc.Safe("env BepInEx config path under expected dir", () =>
            {
                string actual = Path.GetFullPath(BepInEx.Paths.ConfigPath);
                bool hasExp = !string.IsNullOrEmpty(expectedConfigDir);
                bool ok = !hasExp || IsUnderOrEqualPath(actual, expectedConfigDir);
                Nc.Report("env BepInEx config path under expected dir", ok,
                    "actual=" + actual + " expected=" + (expectedConfigDir ?? ""));
            });

            Nc.Safe("env gameSaveFolder matches expected save dir", () =>
            {
                string actual = Path.GetFullPath(GameConfig.gameSaveFolder);
                bool hasExp = !string.IsNullOrEmpty(expectedSaveDir);
                bool ok = !hasExp || NormFullPath(actual).Equals(NormFullPath(expectedSaveDir), StringComparison.OrdinalIgnoreCase);
                Nc.Report("env gameSaveFolder matches expected save dir", ok,
                    "actual=" + actual + " expected=" + (expectedSaveDir ?? ""));
            });

            Nc.Safe("env blueprintFolder under or equal expected lib dir", () =>
            {
                string actual = Path.GetFullPath(GameConfig.blueprintFolder);
                bool hasExp = !string.IsNullOrEmpty(expectedLibDir);
                bool ok = !hasExp || IsUnderOrEqualPath(actual, expectedLibDir);
                Nc.Report("env blueprintFolder under or equal expected lib dir", ok,
                    "actual=" + actual + " expected=" + (expectedLibDir ?? ""));
            });

            Nc.Safe("env all 14 hotkey displays non empty", () =>
            {
                var empties = new List<int>();
                for (int i = 0; i < 14; i++)
                {
                    string disp = Nc.HotDisplay(i);
                    if (string.IsNullOrWhiteSpace(disp)) empties.Add(i);
                }
                Nc.Report("env all 14 hotkey displays non empty", empties.Count == 0,
                    "emptyIndices=" + string.Join(",", empties.ConvertAll(x => x.ToString()).ToArray()));
            });
        }
    }
}
