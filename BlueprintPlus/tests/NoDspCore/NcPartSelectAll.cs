using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        public static void RunSelectAllCheck()
        {
            bool cfgSaOrig = NcCfg.B("BlueprintSelectAll");
            bool cfgIncOrig = NcCfg.B("BlueprintSelectAllIncludeUnbuilt");
            string hot10Orig = NcCfg.Hot(10).Value;

            bool oldInputing = VFInput.inputing;
            bool oldFull = VFInput.inFullscreenGUI;
            bool oldCombat = VFInput.inCombatScreenGUI;
            object oldShot = GetMemberValue(typeof(VFInput), "inScreenshotMode");

            bool setupOk = false;
            bool ok1 = false, ok2 = false, ok3 = false;
            string d1 = "", d2 = "", d3 = "";
            string err = "";

            PlayerAction_Build action = null;
            BuildTool_BlueprintCopy copy = null;
            bool copyWasActive = false;
            EBlueprintMode modeOrig = EBlueprintMode.None;

            try
            {
                PlanetFactory factory = GameMain.localPlanet != null ? GameMain.localPlanet.factory : null;
                if (factory == null || GameMain.mainPlayer == null || GameMain.mainPlayer.controller == null)
                    throw new Exception("localPlanet factory or player unavailable");
                if (!GameMain.isRunning) throw new Exception("GameMain.isRunning false");
                if (GameMain.isPaused) GameMain.Resume();

                VFInput.inputing = false;
                VFInput.inFullscreenGUI = false;
                VFInput.inCombatScreenGUI = false;
                SetMemberValue(typeof(VFInput), "inScreenshotMode", false);

                for (int k = 0; k < 4; k++)
                {
                    UIMessageBox top = UIMessageBox.TopMessage();
                    if (top == null) break;
                    MethodInfo closeM = top.GetType().GetMethod("_Close", Nc.All);
                    if (closeM == null) break;
                    closeM.Invoke(top, null);
                }

                object batchOpen = GetMemberValue(NcTypes.BlueprintBatchSettingsFeature, "IsOpen");
                bool batchIsOpen = batchOpen is bool bb && bb;

                action = GameMain.mainPlayer.controller.actionBuild;
                copy = action.blueprintCopyTool;
                copyWasActive = copy.active;
                modeOrig = action.blueprintMode;

                action.blueprintMode = EBlueprintMode.Copy;
                if (!copy.active) copy._Open();
                copy.factory = factory;
                copy.DetermineSegment();
                copy.currSelectMethod = BuildTool_BlueprintCopy.SelectMethod.None;

                if (copy.selectedObjIds == null) copy.selectedObjIds = new HashSet<int>();
                FieldInfo preF = copy.GetType().GetField("preSelectObjIds", Nc.All);
                if (preF == null) throw new Exception("preSelectObjIds field missing");
                if (preF.GetValue(copy) == null)
                    preF.SetValue(copy, Activator.CreateInstance(preF.FieldType));

                FieldInfo lastFrameF = NcTypes.BlueprintSelectAllFeature.GetField("_lastCompletedFrame", Nc.All);
                NcCfg.Hot(10).Value = "Alt+A";

                setupOk = copy.active && action.blueprintMode == EBlueprintMode.Copy &&
                    ReferenceEquals(copy.factory, factory) && copy.selectedObjIds != null && preF.GetValue(copy) != null &&
                    UIMessageBox.TopMessage() == null && !batchIsOpen;

                Action resetSel = () =>
                {
                    copy.selectedObjIds.Clear();
                    copy.ClearPreSelection();
                    copy.currSelectMethod = BuildTool_BlueprintCopy.SelectMethod.None;
                    lastFrameF.SetValue(null, -1);
                };

                Func<int> countBuilt = () =>
                {
                    int n = 0;
                    EntityData[] entities = factory.entityPool;
                    if (entities != null)
                        for (int i = 1, cursor = Math.Min(factory.entityCursor, entities.Length); i < cursor; i++)
                            if (entities[i].id == i) n++;
                    return n;
                };
                Func<int> countPre = () =>
                {
                    int n = 0;
                    PrebuildData[] prebuilds = factory.prebuildPool;
                    if (prebuilds != null)
                        for (int i = 1, cursor = Math.Min(factory.prebuildCursor, prebuilds.Length); i < cursor; i++)
                            if (prebuilds[i].id == i) n++;
                    return n;
                };
                Func<int> countNeg = () =>
                {
                    int n = 0;
                    foreach (int id in copy.selectedObjIds) if (id < 0) n++;
                    return n;
                };

                NcCfg.SB("BlueprintSelectAll", true);
                NcCfg.SB("BlueprintSelectAllIncludeUnbuilt", true);
                int expBuilt1 = countBuilt(), expPre1 = countPre();
                resetSel();
                TickLocalChordForced(4, KeyCode.A);
                int selOn = copy.selectedObjIds.Count, negOn = countNeg();
                ok1 = setupOk && selOn == expBuilt1 + expPre1 && negOn == expPre1;
                d1 = "setup=" + setupOk + " sel=" + selOn + " exp=" + (expBuilt1 + expPre1) + " (built=" + expBuilt1 + " pre=" + expPre1 + ") neg=" + negOn;

                NcCfg.SB("BlueprintSelectAllIncludeUnbuilt", false);
                int expBuilt2 = countBuilt();
                resetSel();
                TickLocalChordForced(4, KeyCode.A);
                int selOnlyBuilt = copy.selectedObjIds.Count, negOnlyBuilt = countNeg();
                ok2 = selOnlyBuilt == expBuilt2 && negOnlyBuilt == 0;
                d2 = "sel=" + selOnlyBuilt + " expBuilt=" + expBuilt2 + " neg=" + negOnlyBuilt;

                NcCfg.SB("BlueprintSelectAll", false);
                lastFrameF.SetValue(null, -1);
                int beforeOff = copy.selectedObjIds.Count;
                TickLocalChordForced(4, KeyCode.A);
                int afterOff = copy.selectedObjIds.Count;
                ok3 = afterOff == beforeOff;
                d3 = "before=" + beforeOff + " after=" + afterOff;
            }
            catch (Exception e)
            {
                err = " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { if (copy != null) { copy.ClearSelection(); if (!copyWasActive && copy.active) copy._Close(); } } catch { }
                try { if (action != null) action.blueprintMode = modeOrig; } catch { }
                try { NcCfg.SB("BlueprintSelectAll", cfgSaOrig); } catch { }
                try { NcCfg.SB("BlueprintSelectAllIncludeUnbuilt", cfgIncOrig); } catch { }
                try { NcCfg.Hot(10).Value = hot10Orig; } catch { }
                VFInput.inputing = oldInputing;
                VFInput.inFullscreenGUI = oldFull;
                VFInput.inCombatScreenGUI = oldCombat;
                try { SetMemberValue(typeof(VFInput), "inScreenshotMode", oldShot); } catch { }
            }

            Nc.Report("select-all Alt+A with include unbuilt selects built and prebuilds", ok1, d1 + err);
            Nc.Report("select-all Alt+A without include unbuilt selects only built", ok2, d2 + err);
            Nc.Report("select-all disabled BlueprintSelectAll leaves selection unchanged", ok3, d3 + err);
        }
    }
}
