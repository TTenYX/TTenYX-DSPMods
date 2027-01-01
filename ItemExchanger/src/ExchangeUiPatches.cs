using HarmonyLib;

namespace ItemExchanger;

[HarmonyPatch]
internal static class ExchangeUiPatches
{
    [HarmonyPatch(typeof(UIMonitorWindow), "_OnDestroy")]
    [HarmonyPrefix]
    private static void DisposeUi() => ExchangeUi.Dispose();

    [HarmonyPatch(typeof(UIMonitorWindow), "_OnClose")]
    [HarmonyPostfix]
    private static void RestoreUi(UIMonitorWindow __instance) => ExchangeUi.RestoreLayout(__instance);

    private static bool TryGetLockedMonitor(UIMonitorWindow window, out MonitorComponent[] pool, out int id)
    {
        pool = window.cargoTraffic?.monitorPool;
        id = window.monitorId;
        if (window.factory == null || pool == null || id <= 0 || id >= pool.Length || pool[id].id != id)
        {
            return false;
        }

        ref MonitorComponent monitor = ref pool[id];
        return MonitorExchangeCycle.IsActive(true, monitor.spawnItemOperator) &&
            ExchangeSaveData.IsEnabled(window.factory.planetId, monitor.entityId);
    }

    [HarmonyPatch(typeof(UIMonitorWindow), "_OnUpdate")]
    [HarmonyPrefix]
    private static void SyncLockedCycleBeforeUpdate(UIMonitorWindow __instance)
    {
        if (!TryGetLockedMonitor(__instance, out var pool, out int id)) return;
        var slider = __instance.periodSlider;
        if (pool[id].curPeriodTickCount != MonitorExchangeCycle.FixedTicks || slider.value != slider.maxValue)
        {
            // Rebind after off-screen normalization, even if the period slider
            // still shows the pre-migration value from an earlier refresh.
            ExchangeUi.RefreshWindow(__instance);
        }
    }

    [HarmonyPatch(typeof(UIMonitorWindow), "_OnUpdate")]
    [HarmonyPostfix]
    private static void MonitorWindowUpdatePostfix(UIMonitorWindow __instance)
    {
        ExchangeUi.Sync(__instance);
    }

    [HarmonyPatch(typeof(UIMonitorWindow), "RefreshMonitorWindow")]
    [HarmonyPrefix]
    private static void NormalizeCycleBeforeRefresh(UIMonitorWindow __instance, ref long ___updateTimestamp)
    {
        if (!TryGetLockedMonitor(__instance, out var pool, out int id)) return;

        try
        {
            // Native refresh rebinds both controls together, including when
            // an active older monitor is opened while the game is paused.
            var slider = __instance.periodSlider;
            if (pool[id].curPeriodTickCount != MonitorExchangeCycle.FixedTicks || slider.value != slider.maxValue)
                ___updateTimestamp = 0L;
            ExchangeRuntime.NormalizeCycle(ref pool[id]);
        }
        catch (System.Exception e)
        {
            ExchangeUi.WarnOnce("fixed-cycle refresh failed", e);
        }
    }

    [HarmonyPatch(typeof(UIMonitorWindow), "RefreshMonitorWindow")]
    [HarmonyPostfix]
    private static void MonitorWindowRefreshPostfix(UIMonitorWindow __instance)
    {
        ExchangeUi.Sync(__instance);
    }

    [HarmonyPatch(typeof(UIMonitorWindow), "OnPeriodValueChange")]
    [HarmonyPrefix]
    private static bool PreventLockedPeriodChange(UIMonitorWindow __instance, bool ___event_lock)
    {
        if (___event_lock || !TryGetLockedMonitor(__instance, out _, out _)) return true;

        // The native keyboard shortcut writes slider.value even if the slider
        // is greyed out. Downstream target controls still use this slider value
        // in their unit conversion; restore it without recursively notifying.
        var slider = __instance.periodSlider;
        slider.SetValueWithoutNotify(slider.maxValue);
        return false;
    }

    // The native sandbox checkbox is also set (with notifications) by window
    // refresh. Only the MOD mode gate and an explicit blue switch click may
    // apply a preset; otherwise opening a monitor overwrites its custom rate.
    [HarmonyPatch(typeof(UIMonitorWindow), "OnSpawnSwitchButtonClick")]
    [HarmonyPostfix]
    private static void SpawnSwitchPostfix(UIMonitorWindow __instance)
    {
        ExchangeUi.AfterSpawnModeButton(__instance);
    }
}
