using System.Collections;
using System.IO;
using System.Reflection;
using BepInEx;
using UnityEngine;

namespace ItemExchanger.E2ELoadSaveProbe;

/// <summary>
/// Test-only launcher helper: after VFPreload reaches the main menu, load the
/// named fixed save through the same native calls as UIMainMenu's continue
/// handler. Run with e2e_runner.py --with-loader; removed after the test.
/// </summary>
[BepInPlugin("TTenYX.E2E.ItemExchanger.LoadSave", "ItemExchanger E2E LoadSave Probe", "0.1.0")]
[BepInDependency("TTenYX.DSP.ItemExchanger")]
public sealed class E2ELoadSaveProbePlugin : BaseUnityPlugin
{
    private IEnumerator Start()
    {
        string dir = Path.Combine(Paths.PluginPath, "ItemExchanger.E2ELoadSaveProbe");
        string target = Path.Combine(dir, "target-save.txt");
        string result = Path.Combine(dir, "load-result.txt");
        Logger.LogInfo("E2ELoadSaveProbe: waiting for VFPreload.dbDone + main menu");
        while (!VFPreload.dbDone || UIRoot.instance == null || UIRoot.instance.uiMainMenu == null ||
               !UIRoot.instance.uiMainMenu.active)
        {
            yield return null;
        }
        yield return null;
        yield return null;
        string name = File.Exists(target) ? File.ReadAllText(target).Trim() : string.Empty;
        GameDesc desc = string.IsNullOrEmpty(name) ? null : GameSave.LoadGameDesc(name);
        if (desc == null)
        {
            File.WriteAllText(result, "ERROR: named save missing / desc null: " + name);
            Logger.LogError("E2ELoadSaveProbe: named fixed save missing: " + name);
            yield break;
        }
        typeof(UIMainMenu).GetField("locked", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(UIRoot.instance.uiMainMenu, true);
        DSPGame.StartGame(name);
        DSPGame.WillEnableSandboxTools = desc.isSandboxMode;
        DSPGame.LoadWithGoalLevel = desc.goalLevel;
        DSPGame.RecordPlayVersion();
        File.WriteAllText(result, "REQUESTED: " + name + "; sandbox=" + desc.isSandboxMode);
        Logger.LogInfo("E2ELoadSaveProbe: requested named fixed save: " + name + "; sandbox=" + desc.isSandboxMode);
    }
}
