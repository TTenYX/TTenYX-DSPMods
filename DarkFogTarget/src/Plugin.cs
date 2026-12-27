using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace DarkFogTarget;

[BepInPlugin("com.ttenyx.darkfogtarget", "DarkFogTarget", Version)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string Version = "0.1.0";
    private Harmony harmony;
    internal static ManualLogSource Log;

    private void Awake()
    {
        Log = Logger;
        harmony = new Harmony(Info.Metadata.GUID);
        try
        {
            harmony.PatchAll(typeof(MonitorPatch));
            string build = typeof(Plugin).Assembly.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 8);
            Logger.LogInfo($"DarkFogTarget {Version} ready; build={build}");
        }
        catch (Exception ex)
        {
            Logger.LogError("Hive monitor hooks unavailable; leaving vanilla UI intact. " + ex);
            harmony.UnpatchSelf();
        }
    }

    private void OnDestroy()
    {
        harmony?.UnpatchSelf();
        MonitorPatch.Clear();
        Log = null;
    }
}

[HarmonyPatch(typeof(UIDarkFogMonitorEntry))]
internal static class MonitorPatch
{
    private static readonly Dictionary<UIDarkFogMonitorEntry, MonitorRow> Rows = new();
    private static bool warned, reported;

    // The game refreshes a subset of rows each frame. No Update() scan, AI
    // patches, per-frame UI construction or access from a simulation worker.
    [HarmonyPostfix, HarmonyPatch("_OnUpdate")]
    private static void OnRefresh(UIDarkFogMonitorEntry __instance) => Refresh(__instance);

    [HarmonyPostfix, HarmonyPatch(nameof(UIDarkFogMonitorEntry.RefreshStarNameText))]
    private static void OnLocation(UIDarkFogMonitorEntry __instance) => Refresh(__instance);

    // Let the original method measure its own text with the original styling.
    [HarmonyPrefix, HarmonyPatch(nameof(UIDarkFogMonitorEntry.RefreshStarNameText))]
    private static void BeforeLocation(UIDarkFogMonitorEntry __instance) => Release(__instance);

    [HarmonyPostfix, HarmonyPatch("_OnClose")]
    private static void OnClose(UIDarkFogMonitorEntry __instance) => Release(__instance);

    private static void Refresh(UIDarkFogMonitorEntry entry)
    {
        if (entry.targetHive == null || !entry.active) return;
        try
        {
            if (!Rows.TryGetValue(entry, out var row))
            {
                if (entry.locationText == null || entry.thrtButton == null)
                {
                    Warn("missing locationText or thrtButton");
                    return;
                }
                Rows.Add(entry, row = new MonitorRow(entry));
            }
            row.Refresh(entry.targetHive);
            if (!reported)
            {
                reported = true;
                Plugin.Log?.LogInfo("Hive monitor row attached");
            }
        }
        catch (Exception ex)
        {
            Release(entry);
            Warn(ex.ToString());
        }
    }

    private static void Release(UIDarkFogMonitorEntry entry)
    {
        if (!Rows.TryGetValue(entry, out var row)) return;
        Rows.Remove(entry);
        try { row.Restore(); }
        catch (Exception ex) { Warn(ex.ToString()); }
    }

    private static void Warn(string message)
    {
        if (warned) return;
        warned = true;
        Plugin.Log?.LogWarning("DarkFogTarget UI fallback: " + message);
    }

    internal static void Clear()
    {
        foreach (var entry in new List<UIDarkFogMonitorEntry>(Rows.Keys)) Release(entry);
        reported = warned = false;
    }
}
