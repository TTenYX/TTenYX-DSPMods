using HarmonyLib;

namespace ItemExchanger;

[HarmonyPatch]
internal static class ExchangeUiPatches
{
    [HarmonyPatch(typeof(UIMonitorWindow), "_OnUpdate")]
    [HarmonyPostfix]
    private static void MonitorWindowUpdatePostfix(UIMonitorWindow __instance)
    {
        ExchangeUi.Sync(__instance);
    }

    [HarmonyPatch(typeof(UIMonitorWindow), "RefreshMonitorWindow")]
    [HarmonyPostfix]
    private static void MonitorWindowRefreshPostfix(UIMonitorWindow __instance)
    {
        ExchangeUi.Sync(__instance);
    }

    [HarmonyPatch(typeof(UIMonitorWindow), nameof(UIMonitorWindow.OnSpawnToggleClick))]
    [HarmonyPostfix]
    private static void SpawnTogglePostfix(UIMonitorWindow __instance)
    {
        ExchangeUi.AfterSpawnModeButton(__instance);
    }

    [HarmonyPatch(typeof(UIMonitorWindow), "OnSpawnSwitchButtonClick")]
    [HarmonyPostfix]
    private static void SpawnSwitchPostfix(UIMonitorWindow __instance)
    {
        ExchangeUi.AfterSpawnModeButton(__instance);
    }
}
