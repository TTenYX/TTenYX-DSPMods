using BpToolOpt.Config;
using BpToolOpt.Core;

namespace BpToolOpt.Features;

internal static class MirrorFeature
{
    internal static void Initialize()
    {
        BlueprintTweaks.BlueprintUtilsPatch2.Init();
    }

    internal static void ToggleLongitude()
    {
        if (!Usable()) return;
        BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong = !BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong;
        BlueprintTweaks.BlueprintUtilsPatch2.UpdateBlueprintDisplay();
    }

    internal static void ToggleLatitude()
    {
        if (!Usable()) return;
        BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat = !BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat;
        BlueprintTweaks.BlueprintUtilsPatch2.UpdateBlueprintDisplay();
    }

    internal static void SyncConfig()
    {
        if (ModConfig.MirrorBlueprints.Value && RuntimeState.WorldEditsAllowed) return;
        if (BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong || BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat)
        {
            BlueprintTweaks.BlueprintUtilsPatch2.mirrorLong = false;
            BlueprintTweaks.BlueprintUtilsPatch2.mirrorLat = false;
            BlueprintTweaks.BlueprintUtilsPatch2.UpdateBlueprintDisplay();
        }
    }

    private static bool Usable()
    {
        return RuntimeState.WorldEditsAllowed && ModConfig.MirrorBlueprints.Value;
    }
}
