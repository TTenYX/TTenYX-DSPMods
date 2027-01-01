using System;
using System.IO;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintPlus.Decoration;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency(DspCoreBridge.DspCoreGuid, BepInDependency.DependencyFlags.SoftDependency)]
public sealed class BlueprintPlusPlugin : BaseUnityPlugin
{
    public const string PluginGuid = "TTenYX.DSP.BlueprintPlus";
    public const string PluginName = "BlueprintPlus";
    public const string PluginVersion = "0.3.0";

    private const string BlueprintTweaksGuid = "org.kremnev8.plugin.BlueprintTweaks";
    private const string NebulaModGuid = "dsp.nebula-multiplayer";
    private const string FieldDragSortGuid = "TTenYX.BpFieldDragSort";
    private const string NebulaApiGuid = "dsp.nebula-multiplayer-api";

    internal static ManualLogSource Log;
    internal static BlueprintPlusPlugin Instance;
    private Harmony _harmony;
    private bool _noticeShown;
    private bool _takeoverNoticePending;
    private int _lastRefreshRevision = -1;
    private bool _uxaPlantRotationChecked;
    private int _uxaPlantRotationScanFrames;

    public void Awake()
    {
        Instance = this;
        Log = Logger;

        LegacyMigration.MigrateConfig(Config, Logger);
        ModConfig.Bind(Config);
        try { LocalHotkeyFallback.Bind(Config); }
        catch (Exception e) { Log.LogError("Local hotkey fallback bind failed: " + e); }
        Config.SettingChanged += OnSettingChanged;

        RuntimeState.BlueprintTweaksLoaded = Chainloader.PluginInfos.ContainsKey(BlueprintTweaksGuid);
        // The Nebula API package is commonly installed as a dependency of other
        // blueprint mods. Only the actual multiplayer mod signals a multiplayer
        // session environment; API-only installations stay in single-player mode.
        RuntimeState.NebulaPresent = Chainloader.PluginInfos.ContainsKey(NebulaModGuid);
        // BpFieldDragSort (BFDS) has been merged into BlueprintPlus. If an old BFDS copy is
        // still enabled in a profile (e.g. before r2modman rewrites mods.yml), take it
        // over at runtime: strip its Harmony patches and disable its plugin component.
        RuntimeState.FieldDragSortLoaded = Chainloader.PluginInfos.ContainsKey(FieldDragSortGuid);

        if (RuntimeState.BlueprintTweaksLoaded)
            Log.LogInfo("BlueprintTweaks is loaded. BlueprintPlus will take over its blueprint features once all plugins have started: BlueprintTweaks' Harmony patches are removed and its plugin is disabled, so only BlueprintPlus's blueprint features stay active.");

        if (RuntimeState.NebulaPresent)
        {
            Log.LogWarning("Nebula is loaded. BlueprintPlus enters single-player safe isolation: world, blueprint and save-changing features are disabled; only local viewing helpers remain.");
        }

        try
        {
            Features.MirrorFeature.Initialize();
            BlueprintTweaks.FactoryUndo.UndoManager.Init();
            _harmony = new Harmony(PluginGuid);
            if (RuntimeState.BlueprintTweaksLoaded)
            {
                // BlueprintTweaks patches several of the same methods with its
                // own transpilers. Remove its patches BEFORE installing ours so
                // our transpilers only ever see the original game IL.
                int before = CountOwnerPatches(BlueprintTweaksGuid);
                try { _harmony.UnpatchAll(BlueprintTweaksGuid); }
                catch (Exception e) { Log.LogWarning("Could not remove BlueprintTweaks patches before patching: " + e.Message); }
                int after = CountOwnerPatches(BlueprintTweaksGuid);
                Log.LogInfo($"BlueprintTweaks takeover (pre-patch): removed={before - after}, remaining={after}");
            }
            _harmony.PatchAll(typeof(BlueprintPlusPlugin).Assembly);
            Features.QuickBlueprintFeature.InstallEscapeHook(_harmony);
            BatchSettings.BatchTarget.Install(_harmony);
            try { DecorationRuntime.Initialize(_harmony); }
            catch (Exception e) { Log.LogError("Decoration runtime init failed: " + e); }
        }
        catch (Exception e)
        {
            Log.LogError("Harmony patch installation failed; BlueprintPlus is disabled for this session: " + e);
            try { _harmony?.UnpatchSelf(); } catch { }
            _harmony = null;
            return;
        }

        DspCoreBridge.TryRegister(this);

        System.Reflection.MethodBase refreshMethod = AccessTools.Method(typeof(UIBlueprintInspector), "Refresh");
        HarmonyLib.Patches info = refreshMethod != null ? Harmony.GetPatchInfo(refreshMethod) : null;
        int postfixes = info != null ? info.Postfixes.Count : -1;
        Log.LogInfo("patch check: UIBlueprintInspector.Refresh postfixes=" + postfixes + ", owners=" + PatchOwners(info) +
                    ", nebulaApiOnly=" + Chainloader.PluginInfos.ContainsKey(NebulaApiGuid));
        LogHookCount(typeof(BuildTool_Click), "CreatePrebuilds");
        LogHookCount(typeof(BuildTool_Dismantle), "DetermineActive");
        LogHookCount(typeof(AssemblerComponent), "InternalUpdate");
        LogHookCount(typeof(PlayerController), "OpenBlueprintPasteMode");
        LogHookCount(typeof(BlueprintUtils), "RefreshBuildPreview");
        LogHookCount(typeof(PlayerAction_Build), "Init");

        // Some BepInEx/Harmony builds have been observed to make assembly-wide
        // PatchAll skip otherwise valid patch classes. Verify the critical hook
        // and install it explicitly if this Harmony build did not find it.
        if (refreshMethod != null && !HasOwner(info, PluginGuid))
        {
            try
            {
                _harmony.Patch(refreshMethod,
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(UI.InspectorPatches), "AfterRefresh")));
                Log.LogInfo("explicit hook installed: UIBlueprintInspector.Refresh");
            }
            catch (Exception e)
            {
                Log.LogError("explicit inspector hook failed: " + e);
            }
        }

        System.Reflection.MethodBase exportMethod = AccessTools.Method(typeof(BlueprintData), "Export");
        HarmonyLib.Patches exportInfo = exportMethod != null ? Harmony.GetPatchInfo(exportMethod) : null;
        if (exportMethod != null && !HasOwner(exportInfo, PluginGuid))
        {
            try
            {
                _harmony.PatchAll(typeof(BlueprintPlus.Data.BlueprintDataPatches));
                Log.LogInfo("explicit hook class installed: BlueprintDataPatches");
            }
            catch (Exception e)
            {
                Log.LogError("explicit blueprint-data hooks failed: " + e);
            }
        }

        string mvid = typeof(BlueprintPlusPlugin).Assembly.ManifestModule.ModuleVersionId.ToString("N");
        Log.LogInfo($"BlueprintPlus {PluginVersion} ready; build={mvid.Substring(0, 8)}; bpt={RuntimeState.BlueprintTweaksLoaded} bfds={RuntimeState.FieldDragSortLoaded} nebula={RuntimeState.NebulaPresent}");
    }

    public void Update()
    {
        TryTakeOverFieldDragSort();
        TryTakeOverBlueprintTweaks();
        TryTakeOverUxaPlantRotation();
        Features.BlueprintSelectAllFeature.TryInstallUxaCompatibility(_harmony);
        try { DecorationRuntime.Tick(); }
        catch (Exception e) { Log.LogWarning("Decoration runtime tick failed: " + e.Message); }

        if (_takeoverNoticePending && !_noticeShown && CanShowNotice())
        {
            _noticeShown = true;
            _takeoverNoticePending = false;
            try
            {
                string title = UI.Loc.L("BlueprintPlus 已接管 BlueprintTweaks", "BlueprintPlus has taken over BlueprintTweaks");
                string body = UI.Loc.L(
                    "检测到已安装 BlueprintTweaks 和 BlueprintPlus。\n\nBlueprintPlus 已接管 BlueprintTweaks 的蓝图功能：BlueprintTweaks 的 Harmony 补丁已移除、插件已停用，本次游戏仅 BlueprintPlus 的蓝图功能生效。\n\n如需恢复 BlueprintTweaks，请停用 BlueprintPlus 后重启游戏。",
                    "BlueprintTweaks (BPT) is installed.\n\nBlueprintPlus has taken over its blueprint features: BPT's Harmony patches were removed and its plugin was disabled, so only BlueprintPlus's blueprint features are active for this session.\n\nTo restore BPT, disable BlueprintPlus and restart the game.");
                UIMessageBox.Show(title, body, "OK", 1);
            }
            catch (Exception e)
            {
                Log.LogWarning("Could not show takeover notice: " + e.Message);
            }
        }

        if (RuntimeState.CoreUiAllowed && RuntimeState.RefreshPending && RuntimeState.SettingsRevision != _lastRefreshRevision)
        {
            _lastRefreshRevision = RuntimeState.SettingsRevision;
            RuntimeState.RefreshPending = false;
            try { UI.InspectorEnhancer.OnSettingsChanged(); }
            catch (Exception e) { Log.LogWarning("settings refresh failed: " + e); }
        }

        Features.MirrorFeature.SyncConfig();
        Features.DragRemoveFeature.SyncConfig();
        Features.FieldDragSortFeature.Tick();
        Features.BlueprintBatchSettingsFeature.Tick();
        if (_harmony != null) Features.QuickBlueprintFeature.Tick();
        // Runs after the two Ticks above so QuickBlueprintFeature._world is already set
        // for this frame (first Ctrl+O press must not be swallowed by its _world check).
        LocalHotkeyFallback.Tick();
    }

    public void OnDestroy()
    {
        try { Config.SettingChanged -= OnSettingChanged; } catch { }
        try { LocalHotkeyFallback.Unbind(); } catch { }
        try { Features.FieldDragSortFeature.Shutdown(); } catch { }
        try { Features.BlueprintBatchSettingsFeature.Shutdown(); } catch { }
        Features.QuickBlueprintFeature.Shutdown();
        Features.BlueprintSelectAllFeature.Reset();
        try { DecorationRuntime.Shutdown(); } catch { }
        if (_harmony != null)
        {
            try { _harmony.UnpatchSelf(); } catch { }
            _harmony = null;
        }
    }

    private void OnSettingChanged(object sender, SettingChangedEventArgs e)
    {
        RuntimeState.MarkSettingsChanged();
        try
        {
            if (e != null && e.ChangedSetting != null && e.ChangedSetting.Definition.Key == "DragSortProperties")
                Features.FieldDragSortFeature.OnEnabledChanged();
        }
        catch (Exception ex)
        {
            Log.LogWarning("drag-sort settings handler failed: " + ex.Message);
        }
    }

    private static string PatchOwners(HarmonyLib.Patches info)
    {
        if (info == null) return "none";
        var names = new System.Collections.Generic.List<string>();
        for (int i = 0; i < info.Postfixes.Count; i++) names.Add(info.Postfixes[i].owner);
        return string.Join(",", names);
    }

    private static void LogHookCount(System.Type targetType, string methodName)
    {
        try
        {
            System.Reflection.MethodBase method = AccessTools.Method(targetType, methodName);
            HarmonyLib.Patches patches = method != null ? Harmony.GetPatchInfo(method) : null;
            if (patches == null)
            {
                Log.LogInfo("hook probe: " + targetType.Name + "." + methodName + " = none");
                return;
            }
            Log.LogInfo("hook probe: " + targetType.Name + "." + methodName +
                        " prefixes=" + patches.Prefixes.Count + " postfixes=" + patches.Postfixes.Count +
                        " transpilers=" + patches.Transpilers.Count);
        }
        catch (Exception e)
        {
            Log.LogWarning("hook probe failed: " + e.Message);
        }
    }

    private static bool HasOwner(HarmonyLib.Patches info, string owner)
    {
        if (info == null) return false;
        for (int i = 0; i < info.Postfixes.Count; i++)
            if (info.Postfixes[i].owner == owner) return true;
        return false;
    }

    private static bool CanShowNotice()
    {
        try
        {
            UIRoot root = UIRoot.instance;
            if (root == null || root.uiMainMenu == null || !root.uiMainMenu.active) return false;
            // UIRoot opens uiMainMenu from its own _OnOpen(), i.e. while VFPreload is
            // still showing the loading splash ("载入中… 解析主脑源码"). Wait until
            // the preload finished so the notice appears on the actual main menu.
            if (!VFPreload.dbDone) return false;
            return UIMessageBox.TopMessage() == null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// BpFieldDragSort is now part of BlueprintPlus. If its plugin is still loaded (old TEST
    /// profile enabling it alongside the merged build), remove its Harmony patches and
    /// disable its component so only BlueprintPlus's drag-sort runs. No user-facing notice.
    /// </summary>
    private void TryTakeOverFieldDragSort()
    {
        if (RuntimeState.FieldDragSortTakenOver || _harmony == null) return;

        BepInEx.PluginInfo info;
        if (!Chainloader.PluginInfos.TryGetValue(FieldDragSortGuid, out info) || info == null || info.Instance == null)
            return;

        try
        {
            int before = CountOwnerPatches(FieldDragSortGuid);
            _harmony.UnpatchAll(FieldDragSortGuid);
            int after = CountOwnerPatches(FieldDragSortGuid);

            MonoBehaviour behaviour = info.Instance as MonoBehaviour;
            bool disabled = false;
            if (behaviour != null)
            {
                try
                {
                    behaviour.enabled = false;
                    disabled = true;
                }
                catch (Exception e)
                {
                    Log.LogWarning("BpFieldDragSort plugin component could not be disabled: " + e.Message);
                }
            }

            RuntimeState.FieldDragSortTakenOver = true;
            Log.LogInfo($"BpFieldDragSort takeover (merged into BlueprintPlus): Harmony patches removed={before - after} (remaining={after}); pluginDisabled={disabled}");
        }
        catch (Exception e)
        {
            Log.LogWarning("BpFieldDragSort takeover failed: " + e.Message);
        }
    }

    /// <summary>
    /// BlueprintTweaks is still installed and enabled when BlueprintPlus is present.
    /// BlueprintPlus is the blueprint mod of this session: as soon as BlueprintTweaks
    /// has been loaded, remove its Harmony patches (owner = its GUID) and stop
    /// its plugin component so its Update handlers (keyboard shortcuts, etc.)
    /// no longer run. Only BlueprintPlus's own implementation stays active.
    /// </summary>
    private void TryTakeOverBlueprintTweaks()
    {
        if (RuntimeState.BlueprintTweaksTakenOver || _harmony == null) return;

        BepInEx.PluginInfo info;
        if (!Chainloader.PluginInfos.TryGetValue(BlueprintTweaksGuid, out info) || info == null || info.Instance == null)
            return;

        try
        {
            int before = CountOwnerPatches(BlueprintTweaksGuid);
            _harmony.UnpatchAll(BlueprintTweaksGuid);
            int after = CountOwnerPatches(BlueprintTweaksGuid);

            MonoBehaviour behaviour = info.Instance as MonoBehaviour;
            bool disabled = false;
            if (behaviour != null)
            {
                try
                {
                    behaviour.enabled = false;
                    disabled = true;
                }
                catch (Exception e)
                {
                    Log.LogWarning("BlueprintTweaks plugin component could not be disabled: " + e.Message);
                }
            }

            RuntimeState.BlueprintTweaksTakenOver = true;
            Log.LogInfo($"BlueprintTweaks takeover: Harmony patches removed={before - after} (remaining={after}); pluginDisabled={disabled}");
            if (after > 0)
                Log.LogWarning("BlueprintTweaks still has Harmony patches installed; some of its behaviour may remain active.");
            _takeoverNoticePending = true;
        }
        catch (Exception e)
        {
            Log.LogError("BlueprintTweaks takeover failed: " + e);
        }
    }

    /// <summary>
    /// The hand-plant 90-degree step used to live as a temporary patch in the
    /// user's UXAssist fork. BlueprintPlus now owns it (config + DSPCore key Alt+R).
    /// When that temporary UXAssist feature is still present, disable only its
    /// patch so the BlueprintPlus option is the single source of truth and the two
    /// patches cannot both run. No effect when UXAssist or that patch is absent.
    /// </summary>
    private void TryTakeOverUxaPlantRotation()
    {
        if (_uxaPlantRotationChecked) return;
        try
        {
            Type feature = null;
            foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                feature = assembly.GetType("UXAssist.Patches.PlantRotationStep", false);
                if (feature != null) break;
            }
            if (feature == null)
            {
                if (++_uxaPlantRotationScanFrames > 120) _uxaPlantRotationChecked = true;
                return;
            }
            _uxaPlantRotationChecked = true;
            System.Reflection.MethodInfo uninit = feature.GetMethod("Uninit",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (uninit == null)
            {
                Log.LogWarning("UXAssist temporary PlantRotationStep was found but has no Uninit; both 90-degree patches may run.");
                return;
            }
            uninit.Invoke(null, null);
            Log.LogInfo("UXAssist temporary PlantRotationStep taken over (disabled); BlueprintPlus owns the Alt+R hand-plant 90-degree step.");
        }
        catch (Exception e)
        {
            _uxaPlantRotationChecked = true;
            Log.LogWarning("UXAssist temporary PlantRotationStep takeover skipped: " + e.Message);
        }
    }

    private static int CountOwnerPatches(string owner)
    {
        int count = 0;
        foreach (System.Reflection.MethodBase method in Harmony.GetAllPatchedMethods())
        {
            HarmonyLib.Patches patches = Harmony.GetPatchInfo(method);
            if (patches == null) continue;
            count += Count(patches.Prefixes, owner) + Count(patches.Postfixes, owner) +
                     Count(patches.Transpilers, owner) + Count(patches.Finalizers, owner);
        }
        return count;
    }

    private static int Count(System.Collections.Generic.IEnumerable<Patch> list, string owner)
    {
        if (list == null) return 0;
        int n = 0;
        foreach (Patch patch in list)
            if (patch != null && patch.owner == owner) n++;
        return n;
    }
}
