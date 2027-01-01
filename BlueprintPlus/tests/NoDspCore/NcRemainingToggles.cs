using System;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        private static bool _ncFakeMouseActive;
        private static bool _ncFakeMouseHeld;

        public static bool NcFakeGetMouseButtonPrefix(int button, ref bool __result)
        {
            if (!_ncFakeMouseActive) return true;
            __result = button == 0 && _ncFakeMouseHeld;
            return false;
        }

        public static bool NcFakeGetMouseButtonDownPrefix(int button, ref bool __result)
        {
            if (!_ncFakeMouseActive) return true;
            __result = false;
            return false;
        }

        private static object ReadStaticMember(Type type, string name)
        {
            PropertyInfo pi = type.GetProperty(name, Nc.All);
            if (pi != null) return pi.GetValue(null, null);
            FieldInfo fi = type.GetField(name, Nc.All);
            if (fi != null) return fi.GetValue(null);
            return null;
        }

        private static T FieldVal<T>(object obj, string name) where T : class
        {
            FieldInfo fi = obj.GetType().GetField(name, Nc.All);
            return fi != null ? fi.GetValue(obj) as T : null;
        }

        public static void RunRemainingConfigToggleChecks()
        {
            // A. Remaining fold toggles (EnableFolding must be on for individual fold flags to apply)
            string[] foldKeys = { "CollapseDescription", "CollapseFacilities", "CollapseSizeAnchor", "CollapseLogistics", "CollapseBeltHints", "CollapseDecorations", "CollapseKeyHints" };
            var orig = new System.Collections.Generic.Dictionary<string, bool>();
            foreach (string k in foldKeys) orig[k] = NcCfg.B(k);
            bool origFolding = NcCfg.B("EnableFolding");
            bool origMove = NcCfg.B("MoveBlueprintsByDrag");

            bool foldOk1 = false, foldOk2 = false, foldOkDrag = false, reported1 = false, reported2 = false;
            GameObject tmpGo = null;
            string dragHarmonyId = "local.blueprintplus.nc.draginput";
            Harmony dragHarmony = null;

            try
            {
                NcCfg.SB("EnableFolding", true);
                UIMessageBox.CloseAllMessage();

                MonoBehaviour view = null;
                UnityEngine.Object[] views = Resources.FindObjectsOfTypeAll(NcTypes.InspectorView);
                for (int i = 0; i < views.Length; i++)
                {
                    MonoBehaviour mb = views[i] as MonoBehaviour;
                    if (mb == null) continue;
                    FieldInfo builtF = mb.GetType().GetField("_built", Nc.All);
                    if (builtF != null && (bool)builtF.GetValue(mb)) { view = mb; break; }
                }
                if (view == null) throw new Exception("built InspectorView instance not found");

                Type vt = view.GetType();
                MethodInfo applyDesc = vt.GetMethod("ApplyDescriptionFold", Nc.All);
                MethodInfo applyFac = vt.GetMethod("ApplyFacilitiesFold", Nc.All);
                MethodInfo applyPanel = vt.GetMethod("ApplyPanelFold", Nc.All);
                if (applyDesc == null || applyFac == null || applyPanel == null)
                    throw new Exception("fold methods missing");

                Func<string, bool> foldBodyActive = null;
                foldBodyActive = (key) =>
                {
                    switch (key)
                    {
                        case "CollapseDescription":
                            applyDesc.Invoke(view, null);
                            return FieldVal<RectTransform>(view, "_descGroup").gameObject.activeSelf;
                        case "CollapseFacilities":
                            applyFac.Invoke(view, null);
                            return FieldVal<RectTransform>(view, "_g2Content").gameObject.activeSelf;
                        case "CollapseSizeAnchor":
                            applyPanel.Invoke(view, new object[] {
                                FieldVal<RectTransform>(view, "_sizeRoot"), FieldVal<object>(view, "_sizeHeader"),
                                FieldVal<RectTransform>(view, "_sizeBody"), NcCfg.Entry("CollapseSizeAnchor"), 120f });
                            return FieldVal<RectTransform>(view, "_sizeBody").gameObject.activeSelf;
                        case "CollapseLogistics":
                            applyPanel.Invoke(view, new object[] {
                                FieldVal<RectTransform>(view, "_logisticsRoot"), FieldVal<object>(view, "_logisticsHeader"),
                                FieldVal<RectTransform>(view, "_logisticsBody"), NcCfg.Entry("CollapseLogistics"), 100f });
                            return FieldVal<RectTransform>(view, "_logisticsBody").gameObject.activeSelf;
                        case "CollapseBeltHints":
                            applyPanel.Invoke(view, new object[] {
                                FieldVal<RectTransform>(view, "_hintsRoot"), FieldVal<object>(view, "_hintsHeader"),
                                FieldVal<RectTransform>(view, "_hintsBody"), NcCfg.Entry("CollapseBeltHints"), 80f });
                            return FieldVal<RectTransform>(view, "_hintsBody").gameObject.activeSelf;
                        case "CollapseDecorations":
                            applyPanel.Invoke(view, new object[] {
                                FieldVal<RectTransform>(view, "_decorRoot"), FieldVal<object>(view, "_decorHeader"),
                                FieldVal<RectTransform>(view, "_decorBody"), NcCfg.Entry("CollapseDecorations"), 80f });
                            return FieldVal<RectTransform>(view, "_decorBody").gameObject.activeSelf;
                        case "CollapseKeyHints":
                            applyPanel.Invoke(view, new object[] {
                                FieldVal<RectTransform>(view, "_keyHintsRoot"), FieldVal<object>(view, "_keyHintsHeader"),
                                FieldVal<RectTransform>(view, "_keyHintsBody"), NcCfg.Entry("CollapseKeyHints"), 60f });
                            return FieldVal<RectTransform>(view, "_keyHintsBody").gameObject.activeSelf;
                    }
                    throw new Exception("unexpected fold key " + key);
                };

                // Note: FieldVal<T> with T=object returns object; for FoldHeader pass raw field value via helper
                string k1a = "CollapseDescription", k1b = "CollapseFacilities";
                NcCfg.SB(k1a, false); bool descShownWhenFalse = foldBodyActive(k1a);
                NcCfg.SB(k1a, true); bool descHiddenWhenTrue = !foldBodyActive(k1a);
                NcCfg.SB(k1b, false); bool facShownWhenFalse = foldBodyActive(k1b);
                NcCfg.SB(k1b, true); bool facHiddenWhenTrue = !foldBodyActive(k1b);

                NcCfg.SB("EnableFolding", false);
                NcCfg.SB(k1a, true); bool descShownWhenFoldMasterOff = foldBodyActive(k1a);
                NcCfg.SB(k1b, true); bool facShownWhenFoldMasterOff = foldBodyActive(k1b);
                NcCfg.SB("EnableFolding", true);

                foldOk1 = descShownWhenFalse && descHiddenWhenTrue && facShownWhenFalse && facHiddenWhenTrue
                    && descShownWhenFoldMasterOff && facShownWhenFoldMasterOff;
                Nc.Report("CollapseDescription and CollapseFacilities gate inspector description and facilities bodies",
                    foldOk1,
                    $"descF={descShownWhenFalse} descT={descHiddenWhenTrue} facF={facShownWhenFalse} facT={facHiddenWhenTrue} masterOff=(d={descShownWhenFoldMasterOff},f={facShownWhenFoldMasterOff})");
                reported1 = true;

                string[] bodyKeys = { "CollapseSizeAnchor", "CollapseLogistics", "CollapseBeltHints", "CollapseDecorations", "CollapseKeyHints" };
                bool allBody = true;
                string bodyDetail = "";
                foreach (string bk in bodyKeys)
                {
                    NcCfg.SB(bk, false);
                    bool shownF = foldBodyActive(bk);
                    NcCfg.SB(bk, true);
                    bool hiddenT = !foldBodyActive(bk);
                    bool pair = shownF && hiddenT;
                    allBody = allBody && pair;
                    bodyDetail += $" {bk}=(F:{shownF},T:{hiddenT})";
                }
                foldOk2 = allBody;
                Nc.Report("Remaining fold toggles gate size, logistics, belt hint, decoration and key hint bodies", foldOk2, bodyDetail.Trim());
                reported2 = true;
            }
            catch (Exception e)
            {
                if (!reported1) Nc.Report("CollapseDescription and CollapseFacilities gate inspector description and facilities bodies", false, "EX=" + e);
                if (!reported2) Nc.Report("Remaining fold toggles gate size, logistics, belt hint, decoration and key hint bodies", false, "aborted due to fold exception: " + e.Message);
            }
            finally
            {
                foreach (string k in foldKeys) NcCfg.SB(k, orig[k]);
                NcCfg.SB("EnableFolding", origFolding);
                NcCfg.SB("MoveBlueprintsByDrag", origMove);
            }

            // B. MoveBlueprintsByDrag: real BlueprintDragController.Update gate
            bool moveOrig = NcCfg.B("MoveBlueprintsByDrag");
            string dragDetail = "";
            try
            {
                UIMessageBox.CloseAllMessage();
                Type rtType = NcTypes.RuntimeState;
                object weObj = ReadStaticMember(rtType, "WorldEditsAllowed");
                bool worldEdits = weObj is bool && (bool)weObj;
                object qaObj = ReadStaticMember(NcTypes.QuickBlueprintFeature, "Active");
                bool quickActive = qaObj is bool && (bool)qaObj;

                UIBlueprintBrowser browser = UnityEngine.Object.FindObjectOfType<UIBlueprintBrowser>();
                if (browser == null)
                {
                    var allB = Resources.FindObjectsOfTypeAll<UIBlueprintBrowser>();
                    if (allB != null && allB.Length > 0) browser = allB[0];
                }
                if (browser == null) throw new Exception("UIBlueprintBrowser instance not found");

                tmpGo = new GameObject("nc_drag_toggle_probe_tmp");
                tmpGo.SetActive(false);
                Type ctrlType = NcTypes.BlueprintDragController;
                Component ctrl = tmpGo.AddComponent(ctrlType);
                ctrlType.GetField("_browser", Nc.All).SetValue(ctrl, browser);
                ctrlType.GetField("_dragging", Nc.All).SetValue(ctrl, false);
                ctrlType.GetField("_pressPoint", Nc.All).SetValue(ctrl, Input.mousePosition);
                MethodInfo updateM = ctrlType.GetMethod("Update", Nc.All);
                FieldInfo pressedF = ctrlType.GetField("_pressedItem", Nc.All);

                dragHarmony = new Harmony(dragHarmonyId);
                dragHarmony.Patch(typeof(Input).GetMethod("GetMouseButton", Nc.All),
                    prefix: new HarmonyMethod(typeof(NcChecks).GetMethod("NcFakeGetMouseButtonPrefix", Nc.All)));
                dragHarmony.Patch(typeof(Input).GetMethod("GetMouseButtonDown", Nc.All),
                    prefix: new HarmonyMethod(typeof(NcChecks).GetMethod("NcFakeGetMouseButtonDownPrefix", Nc.All)));
                _ncFakeMouseActive = true;
                _ncFakeMouseHeld = true;

                object dummy = FormatterServices.GetUninitializedObject(typeof(UIBlueprintFileItem));

                NcCfg.SB("MoveBlueprintsByDrag", false);
                pressedF.SetValue(ctrl, dummy);
                updateM.Invoke(ctrl, null);
                bool offCleared = pressedF.GetValue(ctrl) == null;

                NcCfg.SB("MoveBlueprintsByDrag", true);
                pressedF.SetValue(ctrl, dummy);
                ctrlType.GetField("_pressPoint", Nc.All).SetValue(ctrl, Input.mousePosition);
                updateM.Invoke(ctrl, null);
                bool onKept = pressedF.GetValue(ctrl) != null;

                foldOkDrag = offCleared && onKept && worldEdits && !quickActive;
                dragDetail = $"offCleared={offCleared} onKept={onKept} worldEdits={worldEdits} quickActive={quickActive}";
            }
            catch (Exception e)
            {
                foldOkDrag = false;
                dragDetail = "EX=" + e;
            }
            finally
            {
                _ncFakeMouseActive = false;
                _ncFakeMouseHeld = false;
                NcCfg.SB("MoveBlueprintsByDrag", moveOrig);
                if (dragHarmony != null)
                {
                    try { dragHarmony.UnpatchAll(dragHarmonyId); } catch { }
                }
                if (tmpGo != null) UnityEngine.Object.Destroy(tmpGo);
            }
            Nc.Report("MoveBlueprintsByDrag gates blueprint drag press state in controller Update", foldOkDrag, dragDetail);
        }
    }
}
