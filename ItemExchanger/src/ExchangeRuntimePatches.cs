using System;
using HarmonyLib;

namespace ItemExchanger;

[HarmonyPatch]
internal static class ExchangeRuntimePatches
{
    [HarmonyPatch(typeof(GameLogic), nameof(GameLogic.LogicFrame))]
    [HarmonyPrefix]
    private static void LogicFramePrefix()
    {
        ExchangeRuntime.BeginLogicFrame();
    }

    [HarmonyPatch(typeof(GameLogic), nameof(GameLogic.LogicFrame))]
    [HarmonyPostfix]
    private static void LogicFramePostfix()
    {
        ExchangeRuntime.EndLogicFrame();
    }

    // Single-thread path: this returns after every factory's MonitorGameTick.
    [HarmonyPatch(typeof(GameLogic), "FactoryCargoTrafficMiscGameTick")]
    [HarmonyPostfix]
    private static void SerialFactoryMonitorPassPostfix()
    {
        ExchangeRuntime.FlushAfterMonitorPass();
    }

    // Normal live path: workers call MonitorComponent.InternalUpdate directly
    // from _monitor_parallel. The last worker to leave the parallel misc pass
    // flushes generation before the phase barrier and statistics settlement.
    [HarmonyPatch(typeof(GameLogic), "FactoryCargoTrafficMiscGameTick_Parallel")]
    [HarmonyPrefix]
    private static void ParallelFactoryMonitorPassPrefix(int threadCount)
    {
        ExchangeRuntime.NoteParallelWorkerEnter(threadCount);
    }

    [HarmonyPatch(typeof(GameLogic), "FactoryCargoTrafficMiscGameTick_Parallel")]
    [HarmonyPostfix]
    private static void ParallelFactoryMonitorPassPostfix()
    {
        ExchangeRuntime.NoteParallelWorkerExit();
    }

    [HarmonyPatch(typeof(CargoTraffic), nameof(CargoTraffic.MonitorGameTick))]
    [HarmonyPrefix]
    private static void MonitorGameTickPrefix()
    {
        ExchangeRuntime.BeginMonitorTick();
    }

    [HarmonyPatch(typeof(CargoTraffic), nameof(CargoTraffic.MonitorGameTick))]
    [HarmonyPostfix]
    private static void MonitorGameTickPostfix(CargoTraffic __instance)
    {
        ExchangeRuntime.EndMonitorTick(__instance);
    }

    [HarmonyPatch(typeof(MonitorComponent), nameof(MonitorComponent.InternalUpdate))]
    [HarmonyPrefix]
    private static void MonitorInternalUpdatePrefix(ref MonitorComponent __instance, CargoTraffic _traffic, out byte __state)
    {
        __state = 0;
        if (__instance.spawnItemOperator == 0 || _traffic?.factory == null)
        {
            return;
        }

        try
        {
            if (ExchangeSaveData.IsEnabled(_traffic.factory.planetId, __instance.entityId))
            {
                __state = __instance.spawnItemOperator;
                // Suppress the native free sandbox branch while the original still does
                // flow measurement, power bookkeeping, alarms and animation updates.
                __instance.spawnItemOperator = 0;
                if (MonitorExchangeCycle.IsActive(true, __state) &&
                    __instance.curPeriodTickCount != MonitorExchangeCycle.FixedTicks)
                {
                    // A failed normalization still leaves the native free branch
                    // suppressed. The runtime refuses to settle a drifting period.
                    ExchangeRuntime.NormalizeCycle(ref __instance);
                }
            }
        }
        catch (Exception e)
        {
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: monitor prefix failed: " + e.Message);
        }
    }

    [HarmonyPatch(typeof(MonitorComponent), nameof(MonitorComponent.InternalUpdate))]
    [HarmonyPostfix]
    private static void MonitorInternalUpdatePostfix(ref MonitorComponent __instance, CargoTraffic _traffic, byte __state)
    {
        if (__state == 0)
        {
            return;
        }

        try
        {
            __instance.spawnItemOperator = __state;
            ExchangeRuntime.OnMonitorUpdated(ref __instance, _traffic, __state);
        }
        catch (Exception e)
        {
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: monitor postfix failed: " + e.Message);
        }
    }

    [HarmonyPatch(typeof(MonitorComponent), nameof(MonitorComponent.InternalUpdate))]
    [HarmonyFinalizer]
    private static void RestoreOperatorOnFailure(ref MonitorComponent __instance, byte __state, Exception __exception)
    {
        // An exception in the original skips its postfix. Do not persist our
        // temporary sandbox suppression if that happens.
        if (__exception != null && __state != 0) __instance.spawnItemOperator = __state;
    }

    [HarmonyPatch(typeof(CargoTraffic), nameof(CargoTraffic.NewMonitorComponent))]
    [HarmonyPostfix]
    private static void NewMonitorComponentPostfix(CargoTraffic __instance, int entityId)
    {
        try
        {
            if (__instance?.factory != null)
            {
                // New placements, including blueprint copies, always start opted out.
                ExchangeSaveData.Forget(__instance.factory.planetId, entityId);
            }
        }
        catch (Exception e)
        {
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: new monitor cleanup failed: " + e.Message);
        }
    }

    [HarmonyPatch(typeof(CargoTraffic), nameof(CargoTraffic.RemoveMonitorComponent))]
    [HarmonyPrefix]
    private static void RemoveMonitorComponentPrefix(CargoTraffic __instance, int id)
    {
        try
        {
            if (__instance?.factory == null || id <= 0 || id >= __instance.monitorCursor)
            {
                return;
            }

            MonitorComponent monitor = __instance.monitorPool[id];
            if (monitor.id == id)
            {
                ExchangeSaveData.Forget(__instance.factory.planetId, monitor.entityId);
            }
        }
        catch (Exception e)
        {
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: remove monitor cleanup failed: " + e.Message);
        }
    }
}
