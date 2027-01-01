using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        private static void RestoreInspectorState(UIBlueprintInspector insp, string b64, string path, string newPath,
            UIBlueprintInspector.EUsage usage, bool active)
        {
            if (insp == null) return;
            try
            {
                BlueprintData bp = !string.IsNullOrEmpty(b64) ? BlueprintData.CreateNew(b64) : null;
                insp.usage = usage;
                insp.blueprint = bp;
                insp.originalPath = path;
                insp.newPath = newPath;
                if (active && !insp.active) insp._Open();
                else if (!active && insp.active) insp._Close();
                if (insp.active && bp != null) insp.Refresh(false, true, true, false);
            }
            catch { }
        }

        private static BlueprintData MakeDescBlueprint(string desc)
        {
            BlueprintData bp = MakeProbeBlueprint(2001);
            bp.shortDesc = desc;
            return bp;
        }

        private static void InvokeInspectorRefresh(UIBlueprintInspector insp)
        {
            MethodInfo refresh = insp.GetType().GetMethods(Nc.All)
                .FirstOrDefault(m => m.Name == "Refresh" && m.GetParameters().Length >= 3);
            if (refresh != null) InvokeMethod(insp, refresh, false, true, true);
        }

        public static IEnumerator RunBrowserFeatureChecks(string privateLibRoot)
        {
            string browserRoot = GameConfig.blueprintFolder;
            string testDir = Path.Combine(browserRoot, "zz-bpto-probe-dir");
            bool createdDirByUs = false;
            string realTxt = Path.Combine(testDir, "sample-" + Guid.NewGuid().ToString("N") + ".txt");
            bool fileCreatedByUs = false;

            UIGame game = UIRoot.instance != null ? UIRoot.instance.uiGame : null;
            UIBlueprintBrowser browser = null;
            UIBlueprintInspector insp = null;
            bool browserWasActive = false;
            string origB64 = null, origPath = "", origNewPath = "";
            UIBlueprintInspector.EUsage origUsage = UIBlueprintInspector.EUsage.Browser;
            bool origInspActive = false;

            try
            {
                if (game == null) throw new Exception("UIRoot uiGame null");
                if (!Directory.Exists(browserRoot)) Directory.CreateDirectory(browserRoot);

                browser = GetMemberValue(game, "blueprintBrowser") as UIBlueprintBrowser ?? UnityEngine.Object.FindObjectOfType<UIBlueprintBrowser>();
                browserWasActive = browser != null && browser.active;
                game.GetType().GetMethod("OpenBlueprintBrowser", Nc.All).Invoke(game, null);
                if (browser == null) browser = UnityEngine.Object.FindObjectOfType<UIBlueprintBrowser>();
                if (browser == null) throw new Exception("UIBlueprintBrowser not found after OpenBlueprintBrowser");
                insp = browser.inspector;
                if (insp == null) throw new Exception("browser.inspector null");

                origInspActive = insp.active;
                origB64 = insp.blueprint != null ? insp.blueprint.ToBase64String() : null;
                origPath = insp.originalPath ?? "";
                origNewPath = insp.newPath ?? "";
                origUsage = insp.usage;

                createdDirByUs = !Directory.Exists(testDir);
                if (createdDirByUs) Directory.CreateDirectory(testDir);
                BlueprintData fileBp = MakeProbeBlueprint(2001);
                string fileContent = fileBp.ToBase64String();
                File.WriteAllText(realTxt, fileContent);
                fileCreatedByUs = true;

                // ---------- DragSortProperties ----------
                bool dragCfgOrig = NcCfg.B("DragSortProperties");
                bool dragOk = false;
                string dragDetail = "";
                string extOrig = null;
                BlueprintData dragBp = null;
                try
                {
                    NcCfg.SB("DragSortProperties", true);
                    insp.gameObject.SetActive(true);
                    if (!insp.active) insp._Open();
                    insp.usage = UIBlueprintInspector.EUsage.Browser;

                    dragBp = MakeProbeBlueprint(2001);
                    extOrig = dragBp.externalFields;
                    dragBp.externalFields = "alpha:1;beta:2;gamma:3;";
                    insp.SetBlueprint(dragBp, realTxt);
                    InvokeInspectorRefresh(insp);
                    MethodInfo onRef = NcTypes.FieldDragSortFeature.GetMethod("OnInspectorRefresh", Nc.All);
                    InvokeMethod(null, onRef, insp);

                    FieldInfo countF = typeof(UIBlueprintInspector).GetField("fieldEntryActiveCount", Nc.All);
                    int activeRows = countF != null ? (int)countF.GetValue(insp) : -1;
                    var handles = insp.GetComponentsInChildren<Transform>(true)
                        .Where(t => t != null && t.name == "bpt-drag-handle").ToArray();
                    bool anyHandle = handles.Length > 0;

                    NcCfg.SB("DragSortProperties", false);
                    MethodInfo onChg = NcTypes.FieldDragSortFeature.GetMethod("OnEnabledChanged", Nc.All);
                    InvokeMethod(null, onChg);

                    var handlesAfter = insp.GetComponentsInChildren<Transform>(true)
                        .Where(t => t != null && t.name == "bpt-drag-handle").ToArray();
                    bool allInactive = handles.All(h => h == null || !h.gameObject.activeSelf) &&
                        handlesAfter.All(h => h == null || !h.gameObject.activeSelf);

                    dragOk = activeRows >= 1 && anyHandle && allInactive;
                    dragDetail = "activeRows=" + activeRows + " handlesCreated=" + handles.Length + " allInactiveAfterOff=" + allInactive;
                }
                catch (Exception e)
                {
                    dragDetail += " EX=" + e.GetType().Name + ": " + e.Message;
                }
                finally
                {
                    try { if (dragBp != null && extOrig != null) dragBp.externalFields = extOrig; } catch { }
                    try { NcCfg.SB("DragSortProperties", dragCfgOrig); InvokeMethod(null, NcTypes.FieldDragSortFeature.GetMethod("OnEnabledChanged", Nc.All)); } catch { }
                    try { UIItemPicker.Close(); } catch { }
                    RestoreInspectorState(insp, origB64, origPath, origNewPath, origUsage, origInspActive);
                }
                Nc.Report("DragSortProperties creates row handles and disables them when off", dragOk, dragDetail);

                // ---------- RememberBrowserFolder ----------
                FieldInfo lastDirF = NcTypes.BrowserTweaks.GetField("_lastDirectory", Nc.All);
                string origLastDir = lastDirF != null ? lastDirF.GetValue(null) as string : null;
                bool remCfgOrig = NcCfg.B("RememberBrowserFolder");
                bool lastDirMatch = false, reopenMatch = false, offKeptLast = false;
                string remDetail = "";

                try
                {
                    if (lastDirF == null) throw new Exception("_lastDirectory field missing");
                    NcCfg.SB("RememberBrowserFolder", true);
                    browser.SetCurrentDirectory(testDir);
                    string ld1 = lastDirF.GetValue(null) as string;
                    lastDirMatch = !string.IsNullOrEmpty(ld1) &&
                        NormFullPath(ld1).Equals(NormFullPath(testDir), StringComparison.OrdinalIgnoreCase);

                    browser._Close();
                    game.GetType().GetMethod("OpenBlueprintBrowser", Nc.All).Invoke(game, null);
                    for (int i = 0; i < 4; i++) yield return null;

                    browser = UnityEngine.Object.FindObjectOfType<UIBlueprintBrowser>();
                    string curFull = browser != null && browser.currentDirectoryInfo != null ? browser.currentDirectoryInfo.FullName : null;
                    string openNow = browser != null ? browser.openPath : null;
                    reopenMatch = (curFull != null && NormFullPath(curFull).Equals(NormFullPath(testDir), StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(openNow) && NormFullPath(openNow).Equals(NormFullPath(testDir), StringComparison.OrdinalIgnoreCase));

                    NcCfg.SB("RememberBrowserFolder", false);
                    string beforeManual = lastDirF.GetValue(null) as string;
                    browser.SetCurrentDirectory(browserRoot);
                    string afterManual = lastDirF.GetValue(null) as string;
                    offKeptLast = string.Equals(beforeManual, afterManual, StringComparison.Ordinal) &&
                        browser.currentDirectoryInfo != null &&
                        NormFullPath(browser.currentDirectoryInfo.FullName).Equals(NormFullPath(browserRoot), StringComparison.OrdinalIgnoreCase);

                    remDetail = "lastDir1=" + ld1 + " curAfterReopen=" + curFull + " openPath=" + openNow +
                        " offBefore=" + beforeManual + " offAfter=" + afterManual;
                }
                finally
                {
                    try { NcCfg.SB("RememberBrowserFolder", remCfgOrig); } catch { }
                    try { if (lastDirF != null) lastDirF.SetValue(null, origLastDir); } catch { }
                    try { if (browser != null) browser._Close(); } catch { }
                    RestoreInspectorState(insp, origB64, origPath, origNewPath, origUsage, origInspActive);
                }
                Nc.Report("RememberBrowserFolder remembers folder on reopen and ignores changes when off",
                    lastDirMatch && reopenMatch && offKeptLast, remDetail);

                // ---------- KeepBlueprintDescription ----------
                bool keepCfgOrig = NcCfg.B("KeepBlueprintDescription");
                string clipOrig = GUIUtility.systemCopyBuffer;
                bool origShiftOnly = NcHooks.ShiftOnly;
                var harmShift = new Harmony("bpto.nc.shift." + Guid.NewGuid().ToString("N"));
                bool keepOnShift = false, replacedNoShift = false, replacedOff = false;
                string keepDetail = "";

                try
                {
                    MethodInfo getKeyM = typeof(Input).GetMethod("GetKey", new Type[] { typeof(KeyCode) });
                    harmShift.Patch(getKeyM, prefix: new HarmonyMethod(typeof(NcHooks), "ShiftKeyPrefix"));
                    MethodInfo onPasteM = typeof(UIBlueprintInspector).GetMethod("OnPasteClick", Nc.All);
                    if (onPasteM == null) throw new Exception("OnPasteClick missing");

                    BlueprintData bpB = MakeDescBlueprint("NEW-DESC-DIFFERENT");
                    string b64B = bpB.ToBase64String();
                    if (string.IsNullOrEmpty(b64B)) throw new Exception("bpB ToBase64String empty");

                    insp.gameObject.SetActive(true);
                    if (!insp.active) insp._Open();
                    insp.usage = UIBlueprintInspector.EUsage.Browser;

                    NcCfg.SB("KeepBlueprintDescription", true);
                    NcHooks.ShiftOnly = true;
                    insp.SetBlueprint(MakeDescBlueprint("KEEP-DESC-MARK"), realTxt);
                    GUIUtility.systemCopyBuffer = b64B;
                    InvokeMethod(insp, onPasteM);
                    string desc1 = insp.blueprint != null ? insp.blueprint.shortDesc : null;
                    keepOnShift = desc1 == "KEEP-DESC-MARK";

                    NcCfg.SB("KeepBlueprintDescription", true);
                    NcHooks.ShiftOnly = false;
                    insp.SetBlueprint(MakeDescBlueprint("KEEP-DESC-MARK"), realTxt);
                    GUIUtility.systemCopyBuffer = b64B;
                    InvokeMethod(insp, onPasteM);
                    string desc2 = insp.blueprint != null ? insp.blueprint.shortDesc : null;
                    replacedNoShift = desc2 != null && desc2 != "KEEP-DESC-MARK";

                    NcCfg.SB("KeepBlueprintDescription", false);
                    NcHooks.ShiftOnly = true;
                    insp.SetBlueprint(MakeDescBlueprint("KEEP-DESC-MARK"), realTxt);
                    GUIUtility.systemCopyBuffer = b64B;
                    InvokeMethod(insp, onPasteM);
                    string desc3 = insp.blueprint != null ? insp.blueprint.shortDesc : null;
                    replacedOff = desc3 != null && desc3 != "KEEP-DESC-MARK";

                    keepDetail = "shiftOnCfg=" + desc1 + " noShiftOnCfg=" + desc2 + " shiftOffCfg=" + desc3;
                }
                catch (Exception e)
                {
                    keepDetail += " EX=" + e.GetType().Name + ": " + e.Message;
                }
                finally
                {
                    NcHooks.ShiftOnly = origShiftOnly;
                    try { harmShift.UnpatchSelf(); } catch { }
                    try { NcCfg.SB("KeepBlueprintDescription", keepCfgOrig); } catch { }
                    try { GUIUtility.systemCopyBuffer = clipOrig; } catch { }
                    try { UIItemPicker.Close(); } catch { }
                    RestoreInspectorState(insp, origB64, origPath, origNewPath, origUsage, origInspActive);
                }
                Nc.Report("KeepBlueprintDescription preserves desc only with Shift and config on",
                    keepOnShift && replacedNoShift && replacedOff, keepDetail);

                // ---------- TierEditing ----------
                bool tierCfgOrig = NcCfg.B("TierEditing");
                bool openedOn = false, openedOff = false, pickerInited = true;
                string tierDetail = "";

                try
                {
                    insp.gameObject.SetActive(true);
                    if (!insp.active) insp._Open();
                    insp.usage = UIBlueprintInspector.EUsage.Browser;
                    BlueprintData tierBp = MakeProbeBlueprint(2001);
                    insp.SetBlueprint(tierBp, realTxt);

                    object view = insp.GetComponents<MonoBehaviour>().FirstOrDefault(m => m != null && NcTypes.InspectorView.IsInstanceOfType(m));
                    if (view == null)
                        view = InvokeMethod(null, NcTypes.InspectorView.GetMethod("Ensure", Nc.All), insp);
                    if (view == null) throw new Exception("InspectorView component missing");
                    FieldInfo viF = view.GetType().GetField("_inspector", Nc.All);
                    if (viF != null) viF.SetValue(view, insp);

                    MethodInfo htM = view.GetType().GetMethod("HandleTierClick", Nc.All);
                    if (htM == null) throw new Exception("HandleTierClick missing");

                    object picker = GetMemberValue(UIRoot.instance.uiGame, "itemPicker");
                    if (picker != null && MemberExists(picker.GetType(), "inited"))
                        pickerInited = (bool)GetMemberValue(picker, "inited");

                    NcCfg.SB("TierEditing", true);
                    UIItemPicker.Close();
                    InvokeMethod(view, htM, 2001);
                    openedOn = UIItemPicker.isOpened;

                    UIItemPicker.Close();
                    NcCfg.SB("TierEditing", false);
                    UIItemPicker.Close();
                    InvokeMethod(view, htM, 2001);
                    openedOff = UIItemPicker.isOpened;

                    tierDetail = "pickerInited=" + pickerInited + " isOpenedOn=" + openedOn + " isOpenedOff=" + openedOff;
                }
                catch (Exception e)
                {
                    tierDetail += " EX=" + e.GetType().Name + ": " + e.Message;
                }
                finally
                {
                    try { UIItemPicker.Close(); } catch { }
                    try { NcCfg.SB("TierEditing", tierCfgOrig); } catch { }
                    RestoreInspectorState(insp, origB64, origPath, origNewPath, origUsage, origInspActive);
                }
                Nc.Report("TierEditing gates HandleTierClick item picker popup", openedOn && !openedOff, tierDetail);
            }
            finally
            {
                try { UIItemPicker.Close(); } catch { }
                if (insp != null) RestoreInspectorState(insp, origB64, origPath, origNewPath, origUsage, origInspActive);
                try { if (browser != null && !browserWasActive && browser.active) browser._Close(); } catch { }
                try { if (fileCreatedByUs && File.Exists(realTxt)) File.Delete(realTxt); } catch { }
                try { if (createdDirByUs && Directory.Exists(testDir)) Directory.Delete(testDir, false); } catch { }
            }
        }
    }
}
