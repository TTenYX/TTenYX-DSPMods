using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        private static float AngleDeltaDeg(float from, float to)
        {
            float d = (to - from) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        private static void PatchPlantInput(Harmony h)
        {
            MethodInfo downM = typeof(Input).GetMethod("GetKeyDown", new Type[] { typeof(KeyCode) });
            MethodInfo heldM = typeof(Input).GetMethod("GetKey", new Type[] { typeof(KeyCode) });
            h.Patch(downM, prefix: new HarmonyMethod(typeof(NcPlantInputHooks), "GetKeyDownPre"));
            h.Patch(heldM, prefix: new HarmonyMethod(typeof(NcPlantInputHooks), "GetKeyPre"));
        }

        public static IEnumerator RunPlantAndHotkeyChecks()
        {
            // 1. Hotkey rebind immediate effect on Camera (slot 0)
            bool cfgCamOrig = NcCfg.B("CameraToggle");
            string hot0Orig = NcCfg.Hot(0).Value;
            FieldInfo thirdF = NcTypes.CameraFeature.GetField("_thirdPerson", Nc.All);
            bool thirdOrig = thirdF != null && (bool)thirdF.GetValue(null);
            bool dispOk = false, oldJIgnored = false, newF8Works = false, rebindRestored = false;
            string dRebind = "";

            try
            {
                NcCfg.SB("CameraToggle", true);
                NcCfg.Hot(0).Value = "F8";
                string disp = Nc.HotDisplay(0);
                dispOk = !string.IsNullOrEmpty(disp) && disp.IndexOf("F8", StringComparison.OrdinalIgnoreCase) >= 0;

                thirdF.SetValue(null, false);
                TickLocalChordForced(0, KeyCode.J);
                bool afterJ = (bool)thirdF.GetValue(null);
                oldJIgnored = !afterJ;

                thirdF.SetValue(null, false);
                TickLocalChordForced(0, KeyCode.F8);
                bool afterF8 = (bool)thirdF.GetValue(null);
                newF8Works = afterF8;

                dRebind = "display=" + disp + " afterJ=" + afterJ + " afterF8=" + afterF8;
            }
            catch (Exception e)
            {
                dRebind += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { NcCfg.Hot(0).Value = hot0Orig; } catch { }
                try { NcCfg.SB("CameraToggle", cfgCamOrig); } catch { }
                try { if (thirdF != null) thirdF.SetValue(null, thirdOrig); } catch { }
                rebindRestored = NcCfg.Hot(0).Value == hot0Orig && NcCfg.B("CameraToggle") == cfgCamOrig;
            }
            Nc.Report("hotkey rebind Camera to F8 takes effect immediately", dispOk && oldJIgnored && newF8Works && rebindRestored,
                dRebind + " restored=" + rebindRestored);

            // 2. TryPollLocalPlantRotation local fallback with Alt+R and rebound F6
            string hot11Orig = NcCfg.Hot(11).Value;
            MethodInfo pollM = NcTypes.LocalHotkeyFallback.GetMethod("TryPollLocalPlantRotation", Nc.All);
            var harmPoll = new Harmony("bpto.nc.plantpoll." + Guid.NewGuid().ToString("N"));
            bool altROk = false, altMismatchIgnored = false, f6Ok = false, pollRestored = false;
            string dPoll = "";

            try
            {
                if (pollM == null) throw new Exception("TryPollLocalPlantRotation missing");
                var kr = NcTypes.DspCoreBridge.GetField("KeyRegistered", Nc.All).GetValue(null) as bool[];
                bool keyReg11 = kr != null && kr.Length > 11 && kr[11];

                PatchPlantInput(harmPoll);
                PatchAllowInput(harmPoll);

                NcCfg.Hot(11).Value = "Alt+R";
                NcPlantInputHooks.ResetState();
                NcPlantInputHooks.Active = true;
                NcPlantInputHooks.Key = KeyCode.R;
                NcPlantInputHooks.Alt = true;
                NcPlantInputHooks.Down = true;
                NcPlantInputHooks.Held = true;

                object[] args1 = new object[] { false, false };
                bool ret1 = (bool)pollM.Invoke(null, args1);
                bool p1 = (bool)args1[0], h1 = (bool)args1[1];
                altROk = ret1 && p1 && h1;

                NcPlantInputHooks.Alt = false;
                object[] args2 = new object[] { false, false };
                bool ret2 = (bool)pollM.Invoke(null, args2);
                bool p2 = (bool)args2[0], h2 = (bool)args2[1];
                altMismatchIgnored = ret2 && !p2 && !h2;

                NcCfg.Hot(11).Value = "F6";
                NcPlantInputHooks.Key = KeyCode.F6;
                NcPlantInputHooks.Alt = false;
                NcPlantInputHooks.Down = true;
                NcPlantInputHooks.Held = true;
                object[] args3 = new object[] { false, false };
                bool ret3 = (bool)pollM.Invoke(null, args3);
                bool p3 = (bool)args3[0], h3 = (bool)args3[1];
                f6Ok = ret3 && p3 && h3;

                dPoll = "keyReg11=" + keyReg11 + " altR=(" + ret1 + "," + p1 + "," + h1 + ") noAlt=(" + ret2 + "," + p2 + "," + h2 + ") f6=(" + ret3 + "," + p3 + "," + h3 + ")";
            }
            catch (Exception e)
            {
                dPoll += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                NcPlantInputHooks.ResetState();
                NcInputAllowHook.Active = false;
                try { harmPoll.UnpatchSelf(); } catch { }
                try { NcCfg.Hot(11).Value = hot11Orig; } catch { }
                pollRestored = NcCfg.Hot(11).Value == hot11Orig;
            }
            Nc.Report("TryPollLocalPlantRotation simulates Alt+R and rebound F6 via local input",
                altROk && altMismatchIgnored && f6Ok && pollRestored, dPoll + " restored=" + pollRestored);

            // 3. PlantRotationStep real angle stepping via PlantRotationFeature hooks
            bool prCfgOrig = NcCfg.B("PlantRotationStep");
            string hot11OrigB = NcCfg.Hot(11).Value;
            Type bridgeT = NcTypes.DspCoreBridge;
            FieldInfo dbgPF = bridgeT.GetField("DebugForcePlantRotationPressed", Nc.All);
            FieldInfo dbgHF = bridgeT.GetField("DebugForcePlantRotationHeld", Nc.All);
            FieldInfo lastStepF = NcTypes.PlantRotationFeature.GetField("_lastStepFrame", Nc.All);
            object origLastStep = lastStepF != null ? lastStepF.GetValue(null) : null;

            PlayerAction_Plant plant = GameMain.mainPlayer != null && GameMain.mainPlayer.controller != null
                ? GameMain.mainPlayer.controller.actionPlant : null;
            bool oldCursorValid = plant != null && plant.cursorValid;
            Vector3 oldCastPos = plant != null ? plant.castGroundPos : Vector3.zero;
            Vector3 oldCastSnapped = plant != null ? plant.castGroundPosSnapped : Vector3.zero;

            var harmStep = new Harmony("bpto.nc.plantstep." + Guid.NewGuid().ToString("N"));
            bool stepOk = false, sameFrameOk = false, nextStepOk = false, offNoStepOk = false, stepRestored = false;
            string dStep = "";

            try
            {
                if (plant == null || lastStepF == null) throw new Exception("actionPlant or _lastStepFrame missing");
                if (dbgPF != null) dbgPF.SetValue(null, false);
                if (dbgHF != null) dbgHF.SetValue(null, false);

                VegeProto vp = LDB.veges.Select(1504);
                if (vp == null) vp = LDB.veges.dataArray.FirstOrDefault(v => v != null && v.ID > 0);
                if (vp == null) throw new Exception("no vege proto available");

                NcCfg.SB("PlantRotationStep", true);
                NcCfg.Hot(11).Value = "Alt+R";
                PatchPlantInput(harmStep);
                PatchAllowInput(harmStep);

                NcPlantInputHooks.ResetState();
                NcPlantInputHooks.Active = true;
                NcPlantInputHooks.Key = KeyCode.R;
                NcPlantInputHooks.Alt = true;
                NcPlantInputHooks.Down = false;
                NcPlantInputHooks.Held = false;

                Vector3 anchor = GameMain.mainPlayer.position;
                plant.SetFactoryReferences();
                plant.SetHandVege(vp.ID);
                plant.cursorValid = true;
                plant.castGroundPos = anchor;
                plant.castGroundPosSnapped = anchor;
                plant.handPlantPreview = null;
                lastStepF.SetValue(null, -1);

                plant.DeterminePlantPreview();
                float yaw0 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;

                NcPlantInputHooks.Down = true;
                NcPlantInputHooks.Held = true;
                lastStepF.SetValue(null, -1);
                plant.DeterminePlantPreview();
                float yaw1 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;

                plant.DeterminePlantPreview();
                float yaw2 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;

                lastStepF.SetValue(null, Time.frameCount - 1);
                plant.DeterminePlantPreview();
                float yaw3 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;

                bool previewsNonNull = plant.handPlantPreview != null && yaw0 > -900f && yaw1 > -900f && yaw2 > -900f && yaw3 > -900f;
                stepOk = previewsNonNull && Mathf.Abs(AngleDeltaDeg(yaw0, yaw1) - 90f) < 1f;
                sameFrameOk = previewsNonNull && Mathf.Abs(AngleDeltaDeg(yaw1, yaw2)) < 1f;
                nextStepOk = previewsNonNull && Mathf.Abs(AngleDeltaDeg(yaw2, yaw3) - 90f) < 1f;

                NcCfg.SB("PlantRotationStep", false);
                plant.handPlantPreview = null;
                plant.DeterminePlantPreview();
                float yawOff0 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                lastStepF.SetValue(null, -1);
                plant.DeterminePlantPreview();
                float yawOff1 = plant.handPlantPreview != null ? plant.handPlantPreview.lrot : -999f;
                offNoStepOk = plant.handPlantPreview != null && Mathf.Abs(AngleDeltaDeg(yawOff0, yawOff1)) < 1f;

                dStep = "yaw=" + yaw0.ToString("F1") + "->" + yaw1.ToString("F1") + "->" + yaw2.ToString("F1") + "->" + yaw3.ToString("F1") +
                    " off=(" + yawOff0.ToString("F1") + "->" + yawOff1.ToString("F1") + ")";
            }
            catch (Exception e)
            {
                dStep += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                NcPlantInputHooks.ResetState();
                NcInputAllowHook.Active = false;
                try { harmStep.UnpatchSelf(); } catch { }
                if (plant != null)
                {
                    try { plant.SetHandVein(0); } catch { }
                    try { plant.SetHandVege(0); } catch { }
                    try { plant.handPlantPreview = null; } catch { }
                    try { plant.SetNoneMode(); } catch { }
                    try { plant.cursorValid = oldCursorValid; plant.castGroundPos = oldCastPos; plant.castGroundPosSnapped = oldCastSnapped; } catch { }
                }
                try { if (dbgPF != null) dbgPF.SetValue(null, false); } catch { }
                try { if (dbgHF != null) dbgHF.SetValue(null, false); } catch { }
                try { lastStepF.SetValue(null, origLastStep); } catch { }
                try { NcCfg.SB("PlantRotationStep", prCfgOrig); NcCfg.Hot(11).Value = hot11OrigB; } catch { }
                stepRestored = NcCfg.B("PlantRotationStep") == prCfgOrig &&
                    (dbgPF == null || !(bool)dbgPF.GetValue(null)) && (dbgHF == null || !(bool)dbgHF.GetValue(null));
            }
            Nc.Report("PlantRotationStep steps hand-planted preview 90 deg without DSPCore debug flags",
                stepOk && sameFrameOk && nextStepOk && offNoStepOk && stepRestored, dStep + " restored=" + stepRestored);

            yield break;
        }
    }
}
