using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        private static string FirstFrame(string stack)
        {
            if (string.IsNullOrEmpty(stack)) return "";
            string[] parts = stack.Split('\n');
            return parts.Length > 0 ? parts[0].Trim().Replace("in <filename unknown>:0", "") : "";
        }

        private static void SafeCloseAll(PlayerAction_Build action)
        {
            try { CloseAllBuildTools(action); } catch { }
            try
            {
                if (UIRoot.instance != null && UIRoot.instance.uiGame != null)
                {
                    try { UIRoot.instance.uiGame.blueprintPasteInspector._Close(); } catch { }
                }
            }
            catch { }
        }
        public static bool SkipBuildModelOpenFixture()
        {
            return false;
        }

        public static void RunBug1Check()
        {
            bool cfgOrig = NcCfg.B("BlueprintOnGasGiants");
            int limitOrig = 0;
            PlanetData planetOrig = null;
            EBlueprintMode modeOrig = EBlueprintMode.None;
            PlanetData gas = null;
            ItemProto gasItem = null;
            bool bPasteOff = false, bCopyOff = false, bPasteOn = false, restoredOk = false;
            string detail = "";
            BlueprintData origClipboard = null;

            PlayerAction_Build action = GameMain.mainPlayer != null && GameMain.mainPlayer.controller != null
                ? GameMain.mainPlayer.controller.actionBuild : null;
            PropertyInfo localProp = typeof(GameData).GetProperty("localPlanet", Nc.All);
            string fixtureHarmonyId = "local.blueprintplus.nc.bug1fixture";
            HarmonyLib.Harmony fixtureHarmony = null;

            try
            {
                if (localProp == null) throw new Exception("GameData.localPlanet property missing");
                if (GameMain.data == null || GameMain.data.galaxy == null || GameMain.mainPlayer == null || GameMain.mainPlayer.controller == null)
                    throw new Exception("GameMain data/player not running");
                planetOrig = localProp.GetValue(GameMain.data, null) as PlanetData;
                limitOrig = GameMain.history.blueprintLimit;

                StarData[] stars = GameMain.data.galaxy.stars;
                if (stars != null)
                {
                    for (int s = 0; s < stars.Length && gas == null; s++)
                    {
                        if (stars[s] == null || stars[s].planets == null) continue;
                        PlanetData[] ps = stars[s].planets;
                        for (int p = 0; p < ps.Length; p++)
                        {
                            if (ps[p] != null && ps[p].gasItems != null && ps[p].gasItems.Length > 0)
                            {
                                gas = ps[p];
                                break;
                            }
                        }
                    }
                }
                ItemProto[] items = LDB.items.dataArray;
                for (int i = 0; items != null && i < items.Length; i++)
                {
                    if (items[i] != null && items[i].BuildInGas)
                    {
                        gasItem = items[i];
                        break;
                    }
                }
                if (gas == null || gasItem == null) throw new Exception("gas giant or gas item fixture not found");

                BlueprintData bp = MakeProbeBlueprint((short)gasItem.ID);
                string b64 = bp.ToBase64String();
                detail += "gasPlanet=" + gas.displayName + " gasItem=" + gasItem.ID + " b64Len=" + (b64 != null ? b64.Length : 0);

                if (action == null) throw new Exception("actionBuild null");
                modeOrig = action.blueprintMode;
                origClipboard = action.blueprintClipboard;
                CloseAllBuildTools(action);
                action.blueprintMode = EBlueprintMode.None;
                GameMain.history.blueprintLimit = 999;

                // Remote gas giant is not locally loaded (planet.loaded=false), so BuildModel.Open()
                // would dereference a null factoryModel for gizmo renderers. Skip ONLY BuildModel.Open()
                // gizmo init during these three calls; every patched gate/tool method runs unmodified.
                MethodInfo modelOpen = typeof(BuildModel).GetMethod("Open", Nc.All);
                MethodInfo skipOpen = typeof(NcChecks).GetMethod("SkipBuildModelOpenFixture", Nc.All);
                fixtureHarmony = new HarmonyLib.Harmony(fixtureHarmonyId);
                fixtureHarmony.Patch(modelOpen, prefix: new HarmonyLib.HarmonyMethod(skipOpen));

                NcCfg.SB("BlueprintOnGasGiants", false);
                localProp.SetValue(GameMain.data, gas, null);

                string innerEx = "";
                try { GameMain.mainPlayer.controller.OpenBlueprintPasteMode(bp, "", false); }
                catch (Exception ie1) { innerEx += " ie1=" + ie1.GetType().Name + "[" + FirstFrame(ie1.StackTrace) + "]"; }
                bPasteOff = !action.blueprintPasteTool.active && action.blueprintMode != EBlueprintMode.Paste;
                detail += " pasteOff=(" + (!action.blueprintPasteTool.active) + ", mode=" + action.blueprintMode + ")";

                SafeCloseAll(action);
                action.blueprintMode = EBlueprintMode.None;

                try { GameMain.mainPlayer.controller.OpenBlueprintCopyMode(false); }
                catch (Exception ie2) { innerEx += " ie2=" + ie2.GetType().Name + "[" + FirstFrame(ie2.StackTrace) + "]"; }
                bCopyOff = !action.blueprintCopyTool.active && action.blueprintMode != EBlueprintMode.Copy;
                detail += " copyOff=(" + (!action.blueprintCopyTool.active) + ", mode=" + action.blueprintMode + ")";

                SafeCloseAll(action);
                action.blueprintMode = EBlueprintMode.None;

                NcCfg.SB("BlueprintOnGasGiants", true);
                try { GameMain.mainPlayer.controller.OpenBlueprintPasteMode(bp, "", false); }
                catch (Exception ie3) { innerEx += " ie3=" + ie3.GetType().Name + "[" + FirstFrame(ie3.StackTrace) + "]"; }
                bPasteOn = action.blueprintMode == EBlueprintMode.Paste || action.blueprintPasteTool.active;
                detail += " pasteOn=(mode=" + action.blueprintMode + ", active=" + action.blueprintPasteTool.active + ")";
                if (innerEx.Length > 0) detail += " tailEx=" + innerEx;
            }
            catch (Exception e)
            {
                detail += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try
                {
                    if (fixtureHarmony != null)
                        fixtureHarmony.UnpatchAll(fixtureHarmonyId);
                }
                catch (Exception ue) { detail += " unpatchEX=" + ue.Message; }
                try
                {
                    if (action != null)
                    {
                        SafeCloseAll(action);
                        action.blueprintMode = modeOrig;
                    }
                }
                catch (Exception ce)
                {
                    detail += " closeEX=" + ce.Message;
                }
                try { localProp.SetValue(GameMain.data, planetOrig, null); } catch (Exception e1) { detail += " restorePlanetEX=" + e1.Message; }
                if (action != null)
                {
                    try
                    {
                        MethodInfo setRef = action.GetType().GetMethod("SetFactoryReferences", Nc.All);
                        if (setRef != null) setRef.Invoke(action, null);
                        action.blueprintClipboard = origClipboard;
                        action.blueprintMode = modeOrig;
                    }
                    catch (Exception e4) { detail += " restoreActionEX=" + e4.Message; }
                }
                try { GameMain.history.blueprintLimit = limitOrig; } catch (Exception e2) { detail += " restoreLimitEX=" + e2.Message; }
                try { NcCfg.SB("BlueprintOnGasGiants", cfgOrig); } catch (Exception e3) { detail += " restoreCfgEX=" + e3.Message; }
                try
                {
                    if (GameCamera.instance != null && GameCamera.instance.blueprintPoser != null && planetOrig != null)
                        GameCamera.instance.blueprintPoser.planetRadius = planetOrig.realRadius;
                }
                catch { }

                bool pNow = ReferenceEquals(localProp.GetValue(GameMain.data, null), planetOrig);
                bool stillPatched = HarmonyLib.Harmony.GetPatchInfo(typeof(BuildModel).GetMethod("Open", Nc.All))?.Prefixes
                    ?.Any(x => x.PatchMethod != null && x.PatchMethod.DeclaringType == typeof(NcChecks)) ?? false;
                restoredOk = pNow && GameMain.history.blueprintLimit == limitOrig
                    && NcCfg.B("BlueprintOnGasGiants") == cfgOrig && !stillPatched;
                detail += " restoredOk=" + restoredOk;
            }

            Nc.Report(Bug1Name, bPasteOff && bCopyOff && bPasteOn && restoredOk, detail);
        }
    }
}
