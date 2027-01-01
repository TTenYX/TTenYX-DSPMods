using BepInEx.Configuration;
using BepInEx.Logging;
using BlueprintPlus.Config;

namespace BlueprintTweaks;

/// <summary>
/// Compatibility surface for the BlueprintTweaks-derived implementations in
/// this assembly. Only the small number of plugin members they touch is mapped
/// to BlueprintPlus's own config and logging; no BPT assembly is referenced.
/// </summary>
internal static class BlueprintTweaksPlugin
{
    internal static ManualLogSource logger => BlueprintPlus.BlueprintPlusPlugin.Log;
    internal static bool genesisBookIsInstalled => false;
    internal static ConfigEntry<bool> undoExcludeStations => ModConfig.UndoExcludeStations;
    internal static ConfigEntry<int> undoMaxHistory => ModConfig.UndoMaxHistory;
    internal static ConfigEntry<bool> showUndoClearedMessage => ModConfig.ShowUndoClearedMessage;
    internal static ConfigEntry<bool> excludeStations => ModConfig.DragRemoveExcludeStations;
    internal static ConfigEntry<bool> resetFunctionsOnMenuExit => ModConfig.ResetOnBuildModeExit;
    internal static DragRemoveBuildTool tool;
}
