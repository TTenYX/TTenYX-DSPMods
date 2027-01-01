using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        public static void RunGameplayToggleChecks()
        {
            RunCameraToggleCheck();
            RunAxisGridChecks();
            RunMirrorToggleCheck();
            RunDragRemoveChecks();
            RunFactoryUndoCheck();
            RunUndoClearedMessageCheck();
            RunUndoExcludeStationsCheck();
            RunHandCopyAndBuildProtectChecks();
        }

        private static void RunCameraToggleCheck()
        {
            FieldInfo f = NcTypes.CameraFeature.GetField("_thirdPerson", Nc.All);
            bool origThird = f != null && (bool)f.GetValue(null);
            bool cfgOrig = NcCfg.B("CameraToggle");
            string hotOrig = NcCfg.Hot(0).Value;
            bool flippedOn = false, staysOff = false, restoredOk = false;
            string detail = "";

            try
            {
                if (f == null) throw new Exception("_thirdPerson field missing");
                NcCfg.Hot(0).Value = "J";

                NcCfg.SB("CameraToggle", true);
                f.SetValue(null, false);
                TickLocalChordForced(0, KeyCode.J);
                flippedOn = (bool)f.GetValue(null);

                f.SetValue(null, false);
                NcCfg.SB("CameraToggle", false);
                TickLocalChordForced(0, KeyCode.J);
                staysOff = !(bool)f.GetValue(null);

                detail = "onFlip=" + flippedOn + " offStay=" + staysOff;
            }
            catch (Exception e)
            {
                detail += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { if (f != null) f.SetValue(null, origThird); } catch { }
                try { NcCfg.SB("CameraToggle", cfgOrig); } catch { }
                try { NcCfg.Hot(0).Value = hotOrig; } catch { }
                restoredOk = NcCfg.B("CameraToggle") == cfgOrig && (f == null || (bool)f.GetValue(null) == origThird);
            }
            Nc.Report("CameraToggle gates local J third-person flip", flippedOn && staysOff && restoredOk, detail + " restored=" + restoredOk);
        }

        private static void RunAxisGridChecks()
        {
            Type ag = NcTypes.AxisGridFeature;
            FieldInfo lonF = ag.GetField("_lockedLongitude", Nc.All);
            FieldInfo latF = ag.GetField("_lockedLatitude", Nc.All);
            FieldInfo gridF = ag.GetField("Grid", Nc.All);
            object gridObj = gridF != null ? gridF.GetValue(null) : null;
            FieldInfo snapF = gridObj != null ? gridObj.GetType().GetField("ShouldSnap", Nc.All) : null;

            bool cfgAxis = NcCfg.B("AxisLock"), cfgGrid = NcCfg.B("GridControl"), cfgReset = NcCfg.B("ResetOnBuildModeExit");
            string hot1 = NcCfg.Hot(1).Value, hot2 = NcCfg.Hot(2).Value, hot3 = NcCfg.Hot(3).Value;
            bool oldOnGui = VFInput.onGUI;
            bool origLon = lonF != null && (bool)lonF.GetValue(null);
            bool origLat = latF != null && (bool)latF.GetValue(null);
            bool origSnap = snapF != null && (bool)snapF.GetValue(gridObj);

            var harm = new Harmony("bpto.nc.axis." + Guid.NewGuid().ToString("N"));
            bool axisOk = false, gridOk = false, resetOk = false, restoredOk = false;
            string dAxis = "", dGrid = "", dReset = "", err = "";

            try
            {
                if (lonF == null || latF == null || snapF == null) throw new Exception("axis/grid fields missing");
                MethodInfo groundM = ag.GetMethod("TryGetGroundPos", BindingFlags.NonPublic | BindingFlags.Static);
                if (groundM == null) throw new Exception("TryGetGroundPos missing");
                harm.Patch(groundM, prefix: new HarmonyMethod(typeof(NcHooks), "GroundPrefix"));
                NcHooks.GroundPos = Vector3.up;
                PatchAllowInput(harm);
                VFInput.onGUI = false;
                VFInput.inputing = false;
                NcCfg.Hot(1).Value = "Ctrl+T";
                NcCfg.Hot(2).Value = "Ctrl+G";
                NcCfg.Hot(3).Value = "Ctrl+B";

                NcCfg.SB("AxisLock", true);
                lonF.SetValue(null, false);
                TickLocalChordForced(2, KeyCode.T);
                bool lonOn = (bool)lonF.GetValue(null);

                lonF.SetValue(null, false);
                NcCfg.SB("AxisLock", false);
                TickLocalChordForced(2, KeyCode.T);
                bool lonOff = (bool)lonF.GetValue(null);

                NcCfg.SB("AxisLock", true);
                latF.SetValue(null, false);
                TickLocalChordForced(2, KeyCode.G);
                bool latOn = (bool)latF.GetValue(null);

                latF.SetValue(null, false);
                NcCfg.SB("AxisLock", false);
                TickLocalChordForced(2, KeyCode.G);
                bool latOff = (bool)latF.GetValue(null);

                axisOk = lonOn && !lonOff && latOn && !latOff;
                dAxis = "lonOn=" + lonOn + " lonOff=" + lonOff + " latOn=" + latOn + " latOff=" + latOff;

                bool auxOk = GameMain.localPlanet != null && GameMain.localPlanet.aux != null;
                NcCfg.SB("GridControl", true);
                snapF.SetValue(gridObj, false);
                TickLocalChordForced(2, KeyCode.B);
                bool snapOn = (bool)snapF.GetValue(gridObj);

                snapF.SetValue(gridObj, true);
                NcCfg.SB("GridControl", false);
                TickLocalChordForced(2, KeyCode.B);
                bool snapStayTrue = (bool)snapF.GetValue(gridObj);

                gridOk = auxOk && snapOn && snapStayTrue;
                dGrid = "aux=" + auxOk + " snapOn=" + snapOn + " snapOffKept=" + snapStayTrue;

                MethodInfo onClosed = ag.GetMethod("OnBlueprintPasteClosed", Nc.All);
                if (onClosed == null) throw new Exception("OnBlueprintPasteClosed missing");
                NcCfg.SB("ResetOnBuildModeExit", true);
                lonF.SetValue(null, true);
                latF.SetValue(null, true);
                snapF.SetValue(gridObj, true);
                onClosed.Invoke(null, null);
                bool rLon = !(bool)lonF.GetValue(null), rLat = !(bool)latF.GetValue(null), rSnap = !(bool)snapF.GetValue(gridObj);

                NcCfg.SB("ResetOnBuildModeExit", false);
                lonF.SetValue(null, true);
                latF.SetValue(null, true);
                onClosed.Invoke(null, null);
                bool kLon = (bool)lonF.GetValue(null), kLat = (bool)latF.GetValue(null);

                resetOk = rLon && rLat && rSnap && kLon && kLat;
                dReset = "resetOn=(" + rLon + "," + rLat + "," + rSnap + ") keepOff=(" + kLon + "," + kLat + ")";
            }
            catch (Exception e)
            {
                err = " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                NcInputAllowHook.Active = false;
                try { harm.UnpatchSelf(); } catch { }
                NcHooks.GroundPos = Vector3.zero;
                try { if (lonF != null) lonF.SetValue(null, origLon); } catch { }
                try { if (latF != null) latF.SetValue(null, origLat); } catch { }
                try { if (snapF != null && gridObj != null) snapF.SetValue(gridObj, origSnap); } catch { }
                try { NcCfg.SB("AxisLock", cfgAxis); NcCfg.SB("GridControl", cfgGrid); NcCfg.SB("ResetOnBuildModeExit", cfgReset); } catch { }
                try { NcCfg.Hot(1).Value = hot1; NcCfg.Hot(2).Value = hot2; NcCfg.Hot(3).Value = hot3; } catch { }
                VFInput.onGUI = oldOnGui;
                restoredOk = NcCfg.B("AxisLock") == cfgAxis && NcCfg.B("GridControl") == cfgGrid && NcCfg.B("ResetOnBuildModeExit") == cfgReset;
            }

            Nc.Report("AxisLock gates Ctrl+T longitude and Ctrl+G latitude", axisOk && restoredOk, dAxis + err);
            Nc.Report("GridControl gates Ctrl+B ShouldSnap toggle", gridOk && restoredOk, dGrid + err);
            Nc.Report("ResetOnBuildModeExit gates OnBlueprintPasteClosed reset", resetOk && restoredOk, dReset + err);
        }

        private static void RunMirrorToggleCheck()
        {
            Type mf = NcTypes.MirrorFeature;
            Type bt = NcTypes.T("BlueprintTweaks.BlueprintUtilsPatch2");
            FieldInfo mlF = bt.GetField("mirrorLong", Nc.All);
            FieldInfo mtF = bt.GetField("mirrorLat", Nc.All);
            bool mlOrig = mlF != null && (bool)mlF.GetValue(null);
            bool mtOrig = mtF != null && (bool)mtF.GetValue(null);
            bool cfgOrig = NcCfg.B("MirrorBlueprints");
            bool decoOrig = NcCfg.B("DecorationBlueprint");

            bool ok = false, restoredOk = false;
            string detail = "";
            try
            {
                foreach (UIBlueprintBrowser b in UnityEngine.Object.FindObjectsOfType<UIBlueprintBrowser>())
                    if (b != null && b.active) b._Close();

                if (mlF == null || mtF == null) throw new Exception("mirror fields missing");
                NcCfg.SB("DecorationBlueprint", false);
                MethodInfo tLong = mf.GetMethod("ToggleLongitude", Nc.All);
                MethodInfo tLat = mf.GetMethod("ToggleLatitude", Nc.All);
                MethodInfo sync = mf.GetMethod("SyncConfig", Nc.All);

                NcCfg.SB("MirrorBlueprints", true);
                mlF.SetValue(null, false);
                mtF.SetValue(null, false);
                InvokeMethod(null, tLong);
                InvokeMethod(null, tLat);
                bool ml1 = (bool)mlF.GetValue(null), mt1 = (bool)mtF.GetValue(null);

                NcCfg.SB("MirrorBlueprints", false);
                mlF.SetValue(null, false);
                mtF.SetValue(null, false);
                InvokeMethod(null, tLong);
                InvokeMethod(null, tLat);
                bool mlOff = (bool)mlF.GetValue(null), mtOff = (bool)mtF.GetValue(null);

                mlF.SetValue(null, true);
                mtF.SetValue(null, true);
                InvokeMethod(null, sync);
                bool mlSync = (bool)mlF.GetValue(null), mtSync = (bool)mtF.GetValue(null);

                ok = ml1 && mt1 && !mlOff && !mtOff && !mlSync && !mtSync;
                detail = "on=(" + ml1 + "," + mt1 + ") off=(" + mlOff + "," + mtOff + ") afterSyncOff=(" + mlSync + "," + mtSync + ")";
            }
            catch (Exception e)
            {
                detail += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { if (mlF != null) mlF.SetValue(null, mlOrig); } catch { }
                try { if (mtF != null) mtF.SetValue(null, mtOrig); } catch { }
                try { NcCfg.SB("MirrorBlueprints", cfgOrig); NcCfg.SB("DecorationBlueprint", decoOrig); } catch { }
                restoredOk = NcCfg.B("MirrorBlueprints") == cfgOrig && (mlF == null || (bool)mlF.GetValue(null) == mlOrig);
            }
            Nc.Report("MirrorBlueprints gates mirror toggles and SyncConfig", ok && restoredOk, detail + " restored=" + restoredOk);
        }

        private static void RunDragRemoveChecks()
        {
            bool okDrag = false, okExcl = false, restoredDrag = false, restoredExcl = false;
            string dDrag = "", dExcl = "";

            UIBuildMenu menu = null;
            BuildTool_Dismantle tool = null;
            FieldInfo catF = typeof(UIBuildMenu).GetField("currentCategory", Nc.All);
            int origCat = 0, origCursor = 0;
            bool cfgOrig = NcCfg.B("DragRemove");
            string hot8 = NcCfg.Hot(8).Value;

            try
            {
                menu = UIRoot.instance.uiGame.buildMenu;
                tool = GameMain.mainPlayer.controller.actionBuild.dismantleTool;
                if (menu == null || tool == null || catF == null) throw new Exception("buildMenu or dismantleTool unavailable");
                origCat = (int)catF.GetValue(menu);
                origCursor = (int)GetMemberValue(tool, "cursorType");

                NcCfg.Hot(8).Value = "F3";
                catF.SetValue(menu, 10);
                bool isDis = menu.isDismantleMode;
                SetMemberValue(tool, "cursorType", 0);

                NcCfg.SB("DragRemove", true);
                TickLocalChordForced(0, KeyCode.F3);
                int curOn = (int)GetMemberValue(tool, "cursorType");

                SetMemberValue(tool, "cursorType", 0);
                NcCfg.SB("DragRemove", false);
                TickLocalChordForced(0, KeyCode.F3);
                int curOff = (int)GetMemberValue(tool, "cursorType");

                okDrag = isDis && curOn == 2 && curOff == 0;
                dDrag = "isDismantleMode=" + isDis + " onCursor=" + curOn + " offCursor=" + curOff;
            }
            catch (Exception e)
            {
                dDrag += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { if (menu != null && catF != null) catF.SetValue(menu, origCat); } catch { }
                try { if (tool != null) SetMemberValue(tool, "cursorType", origCursor); } catch { }
                try { NcCfg.SB("DragRemove", cfgOrig); } catch { }
                try { NcCfg.Hot(8).Value = hot8; } catch { }
                restoredDrag = NcCfg.B("DragRemove") == cfgOrig && (menu == null || (int)catF.GetValue(menu) == origCat);
            }

            bool cfgExclOrig = NcCfg.B("DragRemoveExcludeStations");
            try
            {
                NcCfg.SB("DragRemoveExcludeStations", true);
                bool vOn = (bool)GetMemberValue(NcTypes.RemoveHelper, "ShouldExcludeStations");
                NcCfg.SB("DragRemoveExcludeStations", false);
                bool vOff = (bool)GetMemberValue(NcTypes.RemoveHelper, "ShouldExcludeStations");
                okExcl = vOn && !vOff;
                dExcl = "on=" + vOn + " off=" + vOff;
            }
            catch (Exception e)
            {
                dExcl += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { NcCfg.SB("DragRemoveExcludeStations", cfgExclOrig); } catch { }
                restoredExcl = NcCfg.B("DragRemoveExcludeStations") == cfgExclOrig;
            }

            Nc.Report("DragRemove gates F3 cursor switch in dismantle mode", okDrag && restoredDrag, dDrag + " restored=" + restoredDrag);
            Nc.Report("DragRemoveExcludeStations controls ShouldExcludeStations", okExcl && restoredExcl, dExcl + " restored=" + restoredExcl);
        }

        private static void RunFactoryUndoCheck()
        {
            bool cfgOrig = NcCfg.B("FactoryUndo");
            string hot6 = NcCfg.Hot(6).Value;
            var harm = new Harmony("bpto.nc.undo." + Guid.NewGuid().ToString("N"));
            bool onInc = false, offStay = false, restoredOk = false;
            string detail = "";

            try
            {
                MethodInfo tryUndo = NcTypes.UndoManager.GetMethod("TryUndo", Nc.All);
                if (tryUndo == null) throw new Exception("UndoManager.TryUndo missing");
                if (GameMain.localPlanet == null || GameMain.localPlanet.factory == null) throw new Exception("localPlanet.factory null");
                NcUndoCountHook.Count = 0;
                harm.Patch(tryUndo, prefix: new HarmonyMethod(typeof(NcUndoCountHook), "Prefix"));
                NcCfg.Hot(6).Value = "Ctrl+Z";

                NcCfg.SB("FactoryUndo", true);
                TickLocalChordForced(2, KeyCode.Z);
                int cOn = NcUndoCountHook.Count;

                NcCfg.SB("FactoryUndo", false);
                int cBeforeOff = NcUndoCountHook.Count;
                TickLocalChordForced(2, KeyCode.Z);
                int cOff = NcUndoCountHook.Count;

                onInc = cOn > 0;
                offStay = cOff == cBeforeOff;
                detail = "cOn=" + cOn + " cBeforeOff=" + cBeforeOff + " cOff=" + cOff;
            }
            catch (Exception e)
            {
                detail += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { harm.UnpatchSelf(); } catch { }
                NcUndoCountHook.Count = 0;
                try { NcCfg.SB("FactoryUndo", cfgOrig); NcCfg.Hot(6).Value = hot6; } catch { }
                restoredOk = NcCfg.B("FactoryUndo") == cfgOrig;
            }
            Nc.Report("FactoryUndo gates Ctrl+Z TryUndo invocation", onInc && offStay && restoredOk, detail + " restored=" + restoredOk);
        }

        private static void RunUndoClearedMessageCheck()
        {
            bool cfgOrig = NcCfg.B("ShowUndoClearedMessage");
            object pu = null;
            FieldInfo uf = null, rf = null, nbf = null, ndf = null;
            object origU = null, origR = null, origNB = null, origND = null;
            var harm = new Harmony("bpto.nc.pop." + Guid.NewGuid().ToString("N"));
            bool ok = false, restoredOk = false;
            string detail = "";

            try
            {
                pu = NcTypes.UndoManager.GetMethod("GetCurrentPlayerData", Nc.All).Invoke(null, null);
                if (pu == null) throw new Exception("PlayerUndo current data null");
                Type pt = pu.GetType();
                uf = pt.GetField("undoStack", Nc.All);
                rf = pt.GetField("redoStack", Nc.All);
                nbf = pt.GetField("notifyBuildListeners", Nc.All);
                ndf = pt.GetField("notifyDismantleListeners", Nc.All);
                if (uf == null || rf == null) throw new Exception("stack fields missing");
                origU = uf.GetValue(pu);
                origR = rf.GetValue(pu);
                origNB = nbf != null ? nbf.GetValue(pu) : null;
                origND = ndf != null ? ndf.GetValue(pu) : null;

                int stackSize = NcCfg.I("UndoMaxHistory");
                if (stackSize < 5) stackSize = 50;
                uf.SetValue(pu, Activator.CreateInstance(uf.FieldType, new object[] { stackSize }));
                rf.SetValue(pu, Activator.CreateInstance(rf.FieldType, new object[] { stackSize }));
                if (nbf != null) nbf.SetValue(pu, Activator.CreateInstance(nbf.FieldType));
                if (ndf != null) ndf.SetValue(pu, Activator.CreateInstance(ndf.FieldType));

                int patched = 0;
                foreach (MethodInfo m in typeof(UIRealtimeTip).GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (m.Name != "Popup") continue;
                    harm.Patch(m, prefix: new HarmonyMethod(typeof(NcPopCountHook), "Pre"));
                    patched++;
                }

                MethodInfo resetM = pt.GetMethod("ResetUndo", Nc.All);
                if (resetM == null) throw new Exception("ResetUndo missing");

                NcPopCountHook.Count = 0;
                NcCfg.SB("ShowUndoClearedMessage", true);
                InvokeMethod(pu, resetM, true);
                int onDelta = NcPopCountHook.Count;

                NcPopCountHook.Count = 0;
                NcCfg.SB("ShowUndoClearedMessage", false);
                InvokeMethod(pu, resetM, true);
                int offDelta = NcPopCountHook.Count;

                ok = patched > 0 && onDelta == 1 && offDelta == 0;
                detail = "popupMethods=" + patched + " onDelta=" + onDelta + " offDelta=" + offDelta;
            }
            catch (Exception e)
            {
                detail += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { if (pu != null && uf != null) uf.SetValue(pu, origU); } catch { }
                try { if (pu != null && rf != null) rf.SetValue(pu, origR); } catch { }
                try { if (pu != null && nbf != null) nbf.SetValue(pu, origNB); } catch { }
                try { if (pu != null && ndf != null) ndf.SetValue(pu, origND); } catch { }
                try { harm.UnpatchSelf(); } catch { }
                NcPopCountHook.Count = 0;
                try { NcCfg.SB("ShowUndoClearedMessage", cfgOrig); } catch { }
                restoredOk = NcCfg.B("ShowUndoClearedMessage") == cfgOrig && (pu == null || ReferenceEquals(uf.GetValue(pu), origU));
            }
            Nc.Report("ShowUndoClearedMessage gates ResetUndo popup", ok && restoredOk, detail + " restored=" + restoredOk);
        }

        private static void RunUndoExcludeStationsCheck()
        {
            bool cfgOrig = NcCfg.B("UndoExcludeStations");
            bool ok = false, restoredOk = false;
            string detail = "";

            try
            {
                Type t = NcTypes.T("BlueprintTweaks.FactoryUndo.UndoDismantle");
                ConstructorInfo ctor = t.GetConstructors(Nc.All).FirstOrDefault(c => c.GetParameters().Length == 7);
                if (ctor == null) throw new Exception("7-arg UndoDismantle ctor missing");
                Type p6 = ctor.GetParameters()[5].ParameterType;
                Type elem = p6.IsArray ? p6.GetElementType() : (p6.GetGenericArguments().Length > 0 ? p6.GetGenericArguments()[0] : typeof(object));
                Array vegArr = Array.CreateInstance(elem, 0);
                object puObj = NcTypes.UndoManager.GetMethod("GetCurrentPlayerData", Nc.All).Invoke(null, null);

                object inst = Activator.CreateInstance(t, new object[] { puObj, new int[0], null, new Vector3[0], 0f, vegArr, true });
                FieldInfo tsF = AccessTools.Field(t, "tracksStation");
                bool tracks = tsF != null && (bool)tsF.GetValue(inst);

                NcCfg.SB("UndoExcludeStations", true);
                bool readTrue = NcCfg.B("UndoExcludeStations");
                MethodInfo undoM = t.GetMethod("Undo", Nc.All);
                bool undoResult = (bool)InvokeMethod(inst, undoM, new object[] { null, null });

                NcCfg.SB("UndoExcludeStations", false);
                bool readFalse = !NcCfg.B("UndoExcludeStations");

                ok = tracks && readTrue && !undoResult && readFalse;
                detail = "tracksStation=" + tracks + " cfgTrue=" + readTrue + " undoRet=" + undoResult +
                    " cfgFalseReadback=" + readFalse + " (Undo skipped when config false to avoid null factory)";
            }
            catch (Exception e)
            {
                detail += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { NcCfg.SB("UndoExcludeStations", cfgOrig); } catch { }
                restoredOk = NcCfg.B("UndoExcludeStations") == cfgOrig;
            }
            Nc.Report("UndoExcludeStations skips station dismantle undo when enabled", ok && restoredOk, detail + " restored=" + restoredOk);
        }

        private static Type FindModTypeByName(string fullName, string shortName)
        {
            Type t = NcTypes.ModAsm.GetType(fullName, false);
            if (t != null) return t;
            try
            {
                foreach (Type x in NcTypes.ModAsm.GetTypes())
                    if (x != null && x.Name == shortName) return x;
            }
            catch (ReflectionTypeLoadException ex)
            {
                foreach (Type x in ex.Types)
                    if (x != null && x.Name == shortName) return x;
            }
            throw new Exception("MOD type not found: " + shortName);
        }

        private static void RunHandCopyAndBuildProtectChecks()
        {
            bool okHc = false, okBp = false;
            string dHc = "", dBp = "";

            bool cfgHcOrig = NcCfg.B("PreserveHandCopyTransform");
            try
            {
                Type t = FindModTypeByName("BlueprintPlus.Features.HandCopyTransformFeature", "HandCopyTransformFeature");
                PropertyInfo p = t.GetProperty("Enabled", Nc.All);
                if (p == null) throw new Exception("HandCopyTransformFeature.Enabled missing");
                NcCfg.SB("PreserveHandCopyTransform", true);
                bool vOn = (bool)p.GetValue(null, null);
                NcCfg.SB("PreserveHandCopyTransform", false);
                bool vOff = (bool)p.GetValue(null, null);
                okHc = vOn && !vOff;
                dHc = "enabledOn=" + vOn + " enabledOff=" + vOff;
            }
            catch (Exception e)
            {
                dHc += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { NcCfg.SB("PreserveHandCopyTransform", cfgHcOrig); } catch { }
            }

            bool cfgBpOrig = NcCfg.B("ProtectPlacedDecorationsOnBuild");
            FieldInfo depthF = null;
            Type bpType = null;
            int origDepth = 0;
            try
            {
                bpType = FindModTypeByName("BlueprintPlus.Decoration.DecorationBuildProtection", "DecorationBuildProtection");
                depthF = bpType.GetField("_buildFinallyDepth", Nc.All);
                if (depthF == null) throw new Exception("_buildFinallyDepth missing");
                origDepth = (int)depthF.GetValue(null);
                MethodInfo spM = bpType.GetMethod("ShouldPreserve", Nc.All);
                if (spM == null) throw new Exception("ShouldPreserve missing");

                PlanetFactory fac = GameMain.localPlanet != null ? GameMain.localPlanet.factory : null;
                int foundId = -1;
                if (fac != null && fac.vegePool != null)
                {
                    for (int i = 1; i < fac.vegePool.Length; i++)
                    {
                        VegeData v = fac.vegePool[i];
                        if (v.id == i && !v.original && v.protoId != 0)
                        {
                            foundId = i;
                            break;
                        }
                    }
                }

                depthF.SetValue(null, 1);
                if (foundId > 0)
                {
                    NcCfg.SB("ProtectPlacedDecorationsOnBuild", true);
                    bool onRes = (bool)InvokeMethod(null, spM, fac, foundId);
                    NcCfg.SB("ProtectPlacedDecorationsOnBuild", false);
                    bool offRes = (bool)InvokeMethod(null, spM, fac, foundId);
                    okBp = onRes && !offRes;
                    dBp = "vegeId=" + foundId + " on=" + onRes + " off=" + offRes;
                }
                else
                {
                    NcCfg.SB("ProtectPlacedDecorationsOnBuild", false);
                    bool rCfgOff = (bool)InvokeMethod(null, spM, fac, 1);
                    depthF.SetValue(null, 0);
                    NcCfg.SB("ProtectPlacedDecorationsOnBuild", true);
                    bool rDepth0 = (bool)InvokeMethod(null, spM, fac, 1);
                    okBp = !rCfgOff && !rDepth0;
                    dBp = "no planted non-original vege on this planet; cfgOffReturns=" + rCfgOff + " depth0Returns=" + rDepth0;
                }
            }
            catch (Exception e)
            {
                dBp += " EX=" + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                try { if (depthF != null) depthF.SetValue(null, origDepth); } catch { }
                try { NcCfg.SB("ProtectPlacedDecorationsOnBuild", cfgBpOrig); } catch { }
            }

            Nc.Report("PreserveHandCopyTransform config gates Enabled property", okHc, dHc);
            Nc.Report("ProtectPlacedDecorationsOnBuild gates ShouldPreserve", okBp, dBp);
        }
    }
}
