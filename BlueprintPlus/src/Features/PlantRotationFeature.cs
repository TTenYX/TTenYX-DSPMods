using System;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.Features
{
    /// <summary>
    /// Port of the temporary UXAssist Alt+R hand-plant 90-degree step. Applies only
    /// to hand-planted vegetation and veins; plain R keeps the native fine rotation
    /// and Shift+R keeps native 45-degree steps. Buildings and placed objects are
    /// untouched.
    /// </summary>
    [HarmonyPatch]
    public static class PlantRotationFeature
    {
        private static ModelPreview _previewBeforeUpdate;
        private static float _yawBeforeUpdate;
        private static int _lastStepFrame = -1;

        private static float NextQuarterTurn(float yaw)
        {
            if (float.IsNaN(yaw) || float.IsInfinity(yaw)) return 90f;
            float normalized = yaw % 360f;
            if (normalized < 0f) normalized += 360f;
            int quarter = (int)Math.Floor(normalized / 90f);
            return (quarter + 1) * 90f % 360f;
        }

        private static bool ClaimStepPress(bool keyPressed, int currentFrame, ref int lastStepFrame)
        {
            if (!keyPressed || currentFrame == lastStepFrame) return false;
            lastStepFrame = currentFrame;
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerAction_Plant), nameof(PlayerAction_Plant.DeterminePlantPreview))]
        private static void DeterminePlantPreview_Prefix(PlayerAction_Plant __instance)
        {
            _previewBeforeUpdate = __instance.handPlantPreview;
            _yawBeforeUpdate = _previewBeforeUpdate != null ? _previewBeforeUpdate.lrot : 0f;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerAction_Plant), nameof(PlayerAction_Plant.DeterminePlantPreview))]
        private static void DeterminePlantPreview_Postfix(PlayerAction_Plant __instance)
        {
            try
            {
                if (ModConfig.PlantRotationStep == null || !ModConfig.PlantRotationStep.Value) return;
                ModelPreview preview = __instance.handPlantPreview;
                if (preview == null) return;
                if (preview.type != EObjectType.Vegetable && preview.type != EObjectType.Vein) return;

                bool pressed, held;
                // R8: never enter DSPCore handle polling when DSPCore did not register this key
                // (its method body touches KeyBindHandle, which is absent without DSPCore).
                if (DspCoreBridge.KeyRegistered[HotkeyPlan.PlantRotationIndex] ||
                    DspCoreBridge.DebugForcePlantRotationPressed || DspCoreBridge.DebugForcePlantRotationHeld)
                {
                    if (!DspCoreBridge.PollPlantRotationKey(out pressed, out held)) return;
                }
                else if (!LocalHotkeyFallback.TryPollLocalPlantRotation(out pressed, out held))
                {
                    return;
                }
                bool stepHeld = pressed || held;
                if (!stepHeld) return;
                bool stepPressed = ClaimStepPress(pressed, Time.frameCount, ref _lastStepFrame);
                bool samePreview = ReferenceEquals(preview, _previewBeforeUpdate);
                float yaw = samePreview ? _yawBeforeUpdate : 0f;
                if (stepPressed) yaw = NextQuarterTurn(yaw);
                preview.lrot = yaw;
                preview.rot = Maths.SphericalRotation(preview.pos, yaw);
            }
            catch (Exception e)
            {
                BlueprintPlusPlugin.Log.LogWarning("PlantRotationFeature failed: " + e.Message);
            }
        }
    }
}
