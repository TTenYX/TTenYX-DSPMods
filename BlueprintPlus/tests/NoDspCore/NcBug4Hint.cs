using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        public static IEnumerator RunBug4HintCheck()
        {
            Type qf = NcTypes.QuickBlueprintFeature;
            FieldInfo visF = qf.GetField("_visible", Nc.All);
            bool origVisible = (bool)visF.GetValue(null);
            bool hintOk = false;
            bool openedByLocalKey = true;
            string detail = "";
            Component winComp = null;
            try
            {
                GameMain.Resume();
                VFInput.inputing = false;
                if (!origVisible)
                {
                    Nc.TickLocalChord(2, KeyCode.O);
                    for (int i = 0; i < 8; i++) yield return null;
                    openedByLocalKey = (bool)NcChecks.StaticMember(qf, "Active");
                    Nc.Report("quick local Ctrl+O opens window without DSPCore", openedByLocalKey, "Active=" + openedByLocalKey);
                }

                GameObject gear = GameObject.Find("QuickSettingsGear");
                if (gear == null)
                    gear = Resources.FindObjectsOfTypeAll<RectTransform>()
                        .Where(r => r != null && r.name == "QuickSettingsGear")
                        .Select(r => r.gameObject).FirstOrDefault();
                if (gear != null)
                    ExecuteEvents.Execute(gear, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
                for (int i = 0; i < 5; i++) yield return null;

                winComp = Resources.FindObjectsOfTypeAll<MonoBehaviour>()
                    .FirstOrDefault(m => m != null && NcTypes.QuickBlueprintSettingsWindow.IsInstanceOfType(m) && m.gameObject.activeSelf);
                Text hint = winComp != null ? winComp.GetType().GetField("_saveHint", Nc.All)?.GetValue(winComp) as Text : null;
                string txt = hint != null ? hint.text : "";
                bool noSaveClaim = txt.IndexOf("随存档保存", StringComparison.Ordinal) < 0
                    && txt.IndexOf("save with the game", StringComparison.OrdinalIgnoreCase) < 0;
                bool sessionClaim = txt.Contains("本局") || txt.IndexOf("session", StringComparison.OrdinalIgnoreCase) >= 0;
                bool widthOk = hint == null || hint.preferredWidth <= hint.rectTransform.rect.width + 4f;
                hintOk = hint != null && noSaveClaim && sessionClaim && widthOk;
                detail = "gearFound=" + (gear != null) + " winFound=" + (winComp != null)
                    + " width=" + (hint != null ? hint.preferredWidth + "/" + hint.rectTransform.rect.width : "n/a")
                    + " text=" + txt;
                Nc.Report(Bug4Name, hintOk, detail);
            }
            finally
            {
                if (winComp != null)
                {
                    MethodInfo closeM = winComp.GetType().GetMethods(Nc.All)
                        .FirstOrDefault(m => m.Name == "Close" && m.GetParameters().Length == 0);
                    if (closeM != null) closeM.Invoke(winComp, null);
                    else if (winComp.gameObject != null) winComp.gameObject.SetActive(false);
                }
                if (!origVisible)
                {
                    qf.GetMethod("Close", Nc.All)?.Invoke(null, null);
                    visF.SetValue(null, false);
                }
            }
        }
    }
}
