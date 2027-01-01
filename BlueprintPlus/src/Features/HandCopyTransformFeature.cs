using System;
using BlueprintPlus.Config;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.Features
{
    /// <summary>
    /// The vanilla sandbox Shift+left-click "copy building" path also copies a
    /// hovered vegetation's prototype into the plant tool (PlayerAction_Inspect
    /// calls PlayerAction_Plant.SetHandVege). Vanilla rolls a random 0.95-1.05
    /// scale and resets yaw to 0, so the copied decoration/vegetation looks
    /// different from the source. This feature captures the source vege.scl and
    /// yaw when Shift+click copies it, then applies them to the hand-plant preview
    /// once (initial yaw) and keeps the exact scale until the hand proto changes.
    /// </summary>
    [HarmonyPatch]
    public static class HandCopyTransformFeature
    {
        private static bool _hasPending;
        private static int _pendingProto;
        private static Vector3 _pendingScale;
        private static float _pendingYaw;

        private static int _activeProto;
        private static Vector3 _activeScale;
        private static float _activeYaw;
        private static bool _applyInitialYaw;

        private static bool Enabled
        {
            get { return ModConfig.PreserveHandCopyTransform != null && ModConfig.PreserveHandCopyTransform.Value; }
        }

        private static void ClearActive()
        {
            _activeProto = 0;
            _activeScale = Vector3.one;
            _activeYaw = 0f;
            _applyInitialYaw = false;
        }

        private static float YawFromWorldRotation(Vector3 pos, Quaternion rot)
        {
            Vector3 normalized = pos.normalized;
            Quaternion frame = Maths.SphericalRotation(normalized, 0f);
            frame.w = 0f - frame.w;
            Quaternion local = frame * rot;
            return local.eulerAngles.y;
        }

        private static bool TryGetHoveredVege(PlayerAction_Inspect inspect, out int vegeId)
        {
            vegeId = 0;
            try
            {
                PlayerController controller = GameMain.mainPlayer != null ? GameMain.mainPlayer.controller : null;
                RaycastLogic raycast = controller != null ? controller.cmd.raycast : null;
                PlanetFactory factory = GameMain.localPlanet != null ? GameMain.localPlanet.factory : null;
                if (raycast == null || factory == null || factory.vegePool == null) return false;
                int id = raycast.castVege.id;
                if (id <= 0 && raycast.castAllCount > 0 && raycast.castAll != null)
                {
                    float best = float.MaxValue;
                    int count = Math.Min(raycast.castAllCount, raycast.castAll.Length);
                    for (int i = 0; i < count; i++)
                    {
                        RaycastData hit = raycast.castAll[i];
                        if (hit.objType != EObjectType.Vegetable || hit.objId <= 0) continue;
                        if (hit.rch.dist >= best) continue;
                        best = hit.rch.dist;
                        id = hit.objId;
                    }
                }
                if (id <= 0 || id >= factory.vegePool.Length) return false;
                VegeData vege = factory.vegePool[id];
                if (vege.id != id || vege.protoId == 0) return false;
                vegeId = id;
                return true;
            }
            catch
            {
                return false;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerAction_Inspect), nameof(PlayerAction_Inspect.GameTick))]
        private static void InspectGameTick_Prefix(PlayerAction_Inspect __instance)
        {
            try
            {
                _hasPending = false;
                if (!Enabled) { ClearActive(); return; }
                if (!VFInput._copyBuilding || !GameMain.sandboxToolsEnabled) return;
                int vegeId;
                if (!TryGetHoveredVege(__instance, out vegeId))
                {
                    // Shift+click on a building/nothing: a later manual plant must
                    // not inherit an older copied decoration's transform.
                    ClearActive();
                    return;
                }
                PlanetFactory factory = GameMain.localPlanet.factory;
                VegeData vege = factory.vegePool[vegeId];
                _pendingProto = vege.protoId;
                _pendingScale = vege.scl;
                _pendingYaw = YawFromWorldRotation(vege.pos, vege.rot);
                _hasPending = true;
            }
            catch (Exception e)
            {
                BlueprintPlusPlugin.Log.LogWarning("HandCopyTransform capture failed: " + e.Message);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerAction_Inspect), nameof(PlayerAction_Inspect.GameTick))]
        private static void InspectGameTick_Postfix()
        {
            // SetHandVege runs inside GameTick and consumes the pending source; do
            // not leave it armed for a later unrelated manual selection.
            _hasPending = false;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerAction_Plant), nameof(PlayerAction_Plant.SetHandVege))]
        private static void SetHandVege_Postfix(PlayerAction_Plant __instance, int vegeProtoId)
        {
            try
            {
                if (!Enabled) { ClearActive(); return; }
                if (!_hasPending || vegeProtoId == 0 || __instance.handVegeProtoId != _pendingProto)
                {
                    if (__instance.handVegeProtoId != _activeProto) ClearActive();
                    return;
                }
                _activeProto = _pendingProto;
                _activeScale = _pendingScale;
                _activeYaw = _pendingYaw;
                _applyInitialYaw = true;
                // Keep the native scale field sane too; the preview postfix applies
                // the exact (possibly non-uniform) source vector.
                if (__instance.handPlantPreview != null && __instance.handPlantPreview.type == EObjectType.Vegetable)
                    __instance.currentVegeScale = _activeScale.x;
            }
            catch (Exception e)
            {
                BlueprintPlusPlugin.Log.LogWarning("HandCopyTransform SetHandVege hook failed: " + e.Message);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerAction_Plant), nameof(PlayerAction_Plant.DeterminePlantPreview))]
        private static void DeterminePlantPreview_Postfix(PlayerAction_Plant __instance)
        {
            try
            {
                if (!Enabled) return;
                if (_activeProto == 0) return;
                if (__instance.handVegeProtoId != _activeProto) { ClearActive(); return; }
                ModelPreview preview = __instance.handPlantPreview;
                if (preview == null || preview.type != EObjectType.Vegetable) return;
                if (_applyInitialYaw)
                {
                    preview.lrot = _activeYaw;
                    preview.rot = Maths.SphericalRotation(preview.pos, _activeYaw);
                    _applyInitialYaw = false;
                }
                preview.scl = _activeScale;
            }
            catch (Exception e)
            {
                BlueprintPlusPlugin.Log.LogWarning("HandCopyTransform preview hook failed: " + e.Message);
            }
        }
    }
}
