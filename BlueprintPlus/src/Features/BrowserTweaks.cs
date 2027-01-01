using System;
using System.IO;
using BepInEx;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintPlus.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace BlueprintPlus.Features;

/// <summary>
/// Small Blueprint Browser quality-of-life patches: remembered directory and
/// Shift-preserved metadata on string paste. (The extra toolbar paste button was
/// removed on 2026-12-19 at the user's request: the top bar stays vanilla 4 buttons.)
/// </summary>
[HarmonyPatch]
internal static class BrowserTweaks
{
    private static string _lastDirectory;

    private sealed class PasteSnapshot
    {
        internal string ShortDesc;
        internal string Desc;
        internal EIconLayout Layout;
        internal int Icon0, Icon1, Icon2, Icon3, Icon4;
    }

    [HarmonyPatch(typeof(UIBlueprintBrowser), nameof(UIBlueprintBrowser.SetCurrentDirectory))]
    [HarmonyPostfix]
    private static void AfterSetDirectory(UIBlueprintBrowser __instance)
    {
        if (!ModConfig.RememberBrowserFolder.Value) return;
        try
        {
            if (__instance.currentDirectoryInfo != null && __instance.currentDirectoryInfo.Exists)
                _lastDirectory = __instance.currentDirectoryInfo.FullName;
        }
        catch { }
    }

    [HarmonyPatch(typeof(UIBlueprintBrowser), "_OnOpen")]
    [HarmonyPrefix]
    private static void BeforeBrowserOpen(UIBlueprintBrowser __instance)
    {
        if (!ModConfig.RememberBrowserFolder.Value) return;
        if (!string.IsNullOrEmpty(_lastDirectory) && Directory.Exists(_lastDirectory))
            __instance.openPath = _lastDirectory;
    }

    [HarmonyPatch(typeof(BlueprintData), nameof(BlueprintData.GenerateNewFileName))]
    [HarmonyPrefix]
    private static void BeforeGenerateNewFileName(ref string path)
    {
        if (ModConfig.RememberBrowserFolder.Value && string.IsNullOrEmpty(path) &&
            !string.IsNullOrEmpty(_lastDirectory) && Directory.Exists(_lastDirectory))
            path = _lastDirectory;
    }

    [HarmonyPatch(typeof(BlueprintData), nameof(BlueprintData.GenerateNewFolderName))]
    [HarmonyPrefix]
    private static void BeforeGenerateNewFolderName(ref string path)
    {
        if (ModConfig.RememberBrowserFolder.Value && string.IsNullOrEmpty(path) &&
            !string.IsNullOrEmpty(_lastDirectory) && Directory.Exists(_lastDirectory))
            path = _lastDirectory;
    }

    [HarmonyPatch(typeof(UIBlueprintInspector), "OnPasteClick")]
    [HarmonyPrefix]
    private static void BeforePasteString(UIBlueprintInspector __instance, out object __state)
    {
        __state = null;
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.KeepBlueprintDescription.Value) return;
        if (!Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift)) return;
        if (__instance.blueprint == null || string.IsNullOrEmpty(GUIUtility.systemCopyBuffer)) return;

        BlueprintData bp = __instance.blueprint;
        __state = new PasteSnapshot
        {
            ShortDesc = bp.shortDesc,
            Desc = bp.desc,
            Layout = bp.layout,
            Icon0 = bp.icon0,
            Icon1 = bp.icon1,
            Icon2 = bp.icon2,
            Icon3 = bp.icon3,
            Icon4 = bp.icon4
        };
    }

    [HarmonyPatch(typeof(UIBlueprintInspector), "OnPasteClick")]
    [HarmonyPostfix]
    private static void AfterPasteString(UIBlueprintInspector __instance, object __state)
    {
        if (!(__state is PasteSnapshot snap) || __instance.blueprint == null) return;
        BlueprintData bp = __instance.blueprint;
        bp.shortDesc = snap.ShortDesc;
        bp.desc = snap.Desc;
        bp.layout = snap.Layout;
        bp.icon0 = snap.Icon0;
        bp.icon1 = snap.Icon1;
        bp.icon2 = snap.Icon2;
        bp.icon3 = snap.Icon3;
        bp.icon4 = snap.Icon4;
        __instance.Refresh(false, true, true);
    }

    [HarmonyPatch(typeof(UIBlueprintBrowser), "_OnCreate")]
    [HarmonyPostfix]
    private static void AfterBrowserCreated(UIBlueprintBrowser __instance)
    {
        try
        {
            if (__instance.GetComponent<BlueprintDragController>() == null)
                __instance.gameObject.AddComponent<BlueprintDragController>();
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Could not attach blueprint drag controller: " + e.Message);
        }
    }
}
