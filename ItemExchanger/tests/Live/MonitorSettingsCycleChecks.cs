using System;
using UnityEngine;
using Bridge = ItemExchanger.IcarusIIBridge;

public sealed partial class ReplicatorProbe
{
    private long _cycleStarted, _cycleSaveKey, _cycleLegacyKey;
    private int _cycleOtherTicks, _cycleOtherTarget;

    private void AddMonitorSettingsCycleSteps()
    {
        Do("monitor-cycle-idle-change-and-legacy-fixture", () =>
        {
            var slider = McWindow.periodSlider;
            int before = McMonitor.curPeriodTickCount;
            slider.value = slider.maxValue * .25f;
            Check(McEnabled && !McGate.isOn && McMonitor.spawnItemOperator == 0 && slider.interactable &&
                  McMonitor.curPeriodTickCount != before && McMonitor.curPeriodTickCount >= 60 && McMonitor.curPeriodTickCount < 3600,
                "monitor-cycle-idle-period-edit", $"editable={slider.interactable}; ticks={McMonitor.curPeriodTickCount}");

            Ui.ShutMonitorWindow();
            McMonitor.pcId = 0; // migration should not depend on window or power
            McMonitor.SetPeriodTickCount(60);
            McMonitor.SetTargetCargoBytes(1200);
            McMonitor.SetSpawnOperator(2);
            ref var other = ref McTraffic.monitorPool[_mcOtherId];
            _cycleOtherTicks = other.curPeriodTickCount;
            _cycleOtherTarget = other.targetCargoBytes;
            other.SetPeriodTickCount(600);
            other.SetTargetCargoBytes(1234);
            _cycleStarted = GameMain.gameTick;
        });
        WaitUntil("monitor-cycle-offscreen-private-ticks", 4f, 3, () => GameMain.gameTick >= _cycleStarted + 3);
        Do("monitor-cycle-offscreen-reopen-fixed", () =>
        {
            ref var other = ref McTraffic.monitorPool[_mcOtherId];
            Check(!McWindow.active && McEnabled && McMonitor.spawnItemOperator == 2 &&
                  McMonitor.curPeriodTickCount == 3600 && McMonitor.targetCargoBytes == 72000 &&
                  !Bridge.IsMonitorEnabled(McPlanet, other.entityId) && other.curPeriodTickCount == 600 && other.targetCargoBytes == 1234,
                "monitor-cycle-offscreen-legacy", $"cycle={McMonitor.curPeriodTickCount}; target={McMonitor.targetCargoBytes}; inactive={other.curPeriodTickCount}/{other.targetCargoBytes}");
            other.SetPeriodTickCount(_cycleOtherTicks);
            other.SetTargetCargoBytes(_cycleOtherTarget);
            // A 60-second value from the old program is not a new explicit mode selection.
            McMonitor.SetTargetCargoBytes(18000);
            McMonitor.SetSpawnOperator(1);
            McOpen(_mcId);
        });
        Wait(.05f, 6);
        Do("monitor-cycle-locked-input-and-amount", () =>
        {
            var period = McWindow.periodSlider;
            McMonitor.spawnItemAccumulator = .75;
            period.value = period.maxValue * .25f; // same change callback as the vanilla mouse-wheel path
            Check(McWindow.active && McGate.isOn && !period.interactable && Mathf.Approximately(period.value, period.maxValue) &&
                  McMonitor.curPeriodTickCount == 3600 && McMonitor.targetCargoBytes == 18000 && McMonitor.spawnItemAccumulator == .75,
                "monitor-cycle-ui-lock", $"editable={period.interactable}; slider={period.value}/{period.maxValue}; ticks={McMonitor.curPeriodTickCount}; target={McMonitor.targetCargoBytes}");
            var amount = McWindow.cargoFlowSlider;
            amount.value = Mathf.Round((amount.maxValue + amount.minValue) * .5f);
            bool amountSliderWorks = McMonitor.targetCargoBytes >= 35000 && McMonitor.targetCargoBytes <= 37000;
            McWindow.cargoFlowInputField.text = "237";
            McWindow.cargoFlowInputField.onEndEdit.Invoke("237");
            Check(amountSliderWorks && amount.interactable && McWindow.cargoFlowInputField.interactable &&
                  McMonitor.targetCargoBytes == 2370 && McMonitor.curPeriodTickCount == 3600,
                "monitor-cycle-amount-edit", $"sliderWorked={amountSliderWorks}; edited={McMonitor.targetCargoBytes}; ticks={McMonitor.curPeriodTickCount}");
        });
        Do("monitor-cycle-stop-and-release", () =>
        {
            string hit = McClick(McGate.transform);
            var period = McWindow.periodSlider;
            bool retained = McMonitor.curPeriodTickCount == 3600 && McMonitor.targetCargoBytes == 2370;
            period.value = period.maxValue * .5f;
            Check(retained && McEnabled && !McGate.isOn && McMonitor.spawnItemOperator == 0 && period.interactable &&
                  McMonitor.curPeriodTickCount > 60 && McMonitor.curPeriodTickCount < 3600,
                "monitor-cycle-stop-unlocks", $"retained={retained}; editable={period.interactable}; ticks={McMonitor.curPeriodTickCount}; hit={hit}");
            McMonitor.pcId = _mcOriginal.pcId;
        });
        Wait(.05f, 6);
    }

    private static ref MonitorComponent CycleSavedMonitor(long key)
    {
        int planet = (int)(key >> 32), entity = (int)(uint)key;
        foreach (var factory in GameMain.data.factories)
        {
            if (factory == null || factory.planetId != planet || factory.cargoTraffic == null) continue;
            var traffic = factory.cargoTraffic;
            for (int id = 1; id < traffic.monitorCursor; ++id)
            {
                if (traffic.monitorPool[id].id == id && traffic.monitorPool[id].entityId == entity)
                    return ref traffic.monitorPool[id];
            }
        }
        throw new InvalidOperationException("cycle save fixture missing monitor key " + key);
    }

    private void SetCycleRoundTripSettings(long[] keys)
    {
        if (keys.Length < 2) throw new InvalidOperationException("two private monitor fixtures required");
        _cycleSaveKey = keys[0];
        _cycleLegacyKey = keys[1];
        ref var current = ref CycleSavedMonitor(_cycleSaveKey);
        current.SetPeriodTickCount(3600);
        current.SetTargetCargoBytes(2370);
        current.SetCargoFilter(0);
        current.SetSpawnOperator(1); // no filter => no output, even after reloading
        ref var legacy = ref CycleSavedMonitor(_cycleLegacyKey);
        legacy.SetTargetBelt(0, 0); // eligible for migration, cannot transact
        legacy.SetPeriodTickCount(600);
        legacy.SetTargetCargoBytes(2000);
        legacy.SetSpawnOperator(2);
    }

    private void CheckCycleRoundTripSettings(bool hasSidecar)
    {
        ref var current = ref CycleSavedMonitor(_cycleSaveKey);
        ref var legacy = ref CycleSavedMonitor(_cycleLegacyKey);
        Check(current.curPeriodTickCount == 3600 && current.targetCargoBytes == 2370 && current.spawnItemOperator == 1 &&
              legacy.curPeriodTickCount == (hasSidecar ? 3600 : 600) && legacy.targetCargoBytes == (hasSidecar ? 12000 : 2000) &&
              legacy.spawnItemOperator == 2 && McWindow?.active != true,
            hasSidecar ? "monitor-cycle-native-save-roundtrip" : "monitor-cycle-native-save-no-sidecar",
            $"current={current.curPeriodTickCount}/{current.targetCargoBytes}/op{current.spawnItemOperator}; " +
            $"legacy={legacy.curPeriodTickCount}/{legacy.targetCargoBytes}/op{legacy.spawnItemOperator}; hasSidecar={hasSidecar}");
    }
}
