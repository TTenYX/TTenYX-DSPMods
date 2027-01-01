namespace BlueprintPlus.Core;

internal static class RuntimeState
{
    /// <summary>BlueprintTweaks was loaded when the game started.</summary>
    internal static bool BlueprintTweaksLoaded;
    /// <summary>BlueprintTweaks' Harmony patches were removed and its plugin component disabled.</summary>
    internal static bool BlueprintTweaksTakenOver;
    /// <summary>Legacy BpFieldDragSort plugin was loaded (its feature now lives in BlueprintPlus).</summary>
    internal static bool FieldDragSortLoaded;
    /// <summary>BpFieldDragSort's Harmony patches were removed and its plugin component disabled.</summary>
    internal static bool FieldDragSortTakenOver;
    internal static bool NebulaPresent;
    internal static bool RefreshPending;
    internal static int SettingsRevision;

    internal static bool CoreUiAllowed => true;
    internal static bool WorldEditsAllowed => !NebulaPresent;

    internal static void MarkSettingsChanged()
    {
        RefreshPending = true;
        SettingsRevision++;
    }
}
