using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static partial class NcChecks
    {
        public static void TestInspectorPanelToggles()
        {
            var changed = new Dictionary<string, bool>();
            bool browserWasActive = false;
            UIBlueprintBrowser browser = null;
            UIBlueprintInspector insp = null;
            BlueprintData origBp = null;
            string origPath = "";

            try
            {
                foreach (string k in new[] { "RecipeEditing", "SizeAnchorEditing", "LogisticsEditing", "BeltHintEditing", "ShowKeyHints", "EnableFolding", "CollapseRecipe", "CollapseLogistics" })
                    changed[k] = NcCfg.B(k);

                UIGame game = UIRoot.instance.uiGame;
                game.GetType().GetMethod("OpenBlueprintBrowser", Nc.All).Invoke(game, null);
                browser = UnityEngine.Object.FindObjectOfType<UIBlueprintBrowser>();
                browserWasActive = browser != null && browser.gameObject.activeSelf;
                insp = browser != null ? browser.inspector : null;
                if (insp == null)
                {
                    foreach (var r in changed.ToList()) NcCfg.SB(r.Key, r.Value);
                    Nc.Report("Inspector panel toggles apply live", false, "inspector unavailable");
                    return;
                }
                insp.gameObject.SetActive(true);

                string libFile = Directory.GetFiles(GameConfig.blueprintFolder, "*.txt", SearchOption.AllDirectories)
                    .FirstOrDefault(f => f.IndexOf("_intro_", StringComparison.OrdinalIgnoreCase) < 0);
                BlueprintData bp = libFile != null ? BlueprintData.CreateFromFile(libFile) : null;
                if (bp == null) bp = BlueprintData.CreateNew();
                origBp = insp.blueprint;
                origPath = insp.originalPath ?? "";
                insp.SetBlueprint(bp, libFile ?? "");

                object view = insp.GetComponents<MonoBehaviour>().FirstOrDefault(m => m != null && NcTypes.InspectorView.IsInstanceOfType(m));
                MethodInfo refresh = view.GetType().GetMethod("RefreshFromSettings", Nc.All);

                string[,] panels =
                {
                    { "RecipeEditing", "_recipeRoot" },
                    { "SizeAnchorEditing", "_sizeRoot" },
                    { "LogisticsEditing", "_logisticsRoot" },
                    { "BeltHintEditing", "_hintsRoot" },
                    { "ShowKeyHints", "_keyHintsRoot" }
                };
                bool panelsOk = true;
                for (int i = 0; i < panels.GetLength(0); i++)
                {
                    string key = panels[i, 0];
                    string field = panels[i, 1];
                    NcCfg.SB(key, true);
                    refresh.Invoke(view, null);
                    bool onVis = ((RectTransform)view.GetType().GetField(field, Nc.All).GetValue(view)).gameObject.activeSelf;
                    NcCfg.SB(key, false);
                    refresh.Invoke(view, null);
                    bool offVis = ((RectTransform)view.GetType().GetField(field, Nc.All).GetValue(view)).gameObject.activeSelf;
                    panelsOk &= onVis && !offVis;
                }
                Nc.Report("Recipe/Size/Logistics/BeltHint/KeyHint toggles control panel visibility", panelsOk);

                NcCfg.SB("EnableFolding", true);
                NcCfg.SB("RecipeEditing", true);
                NcCfg.SB("CollapseRecipe", true);
                refresh.Invoke(view, null);
                bool foldedRecipe = !((RectTransform)view.GetType().GetField("_recipeBody", Nc.All).GetValue(view)).gameObject.activeSelf;
                NcCfg.SB("CollapseRecipe", false);
                refresh.Invoke(view, null);
                bool expandedRecipe = ((RectTransform)view.GetType().GetField("_recipeBody", Nc.All).GetValue(view)).gameObject.activeSelf;
                NcCfg.SB("CollapseRecipe", true);
                NcCfg.SB("EnableFolding", false);
                refresh.Invoke(view, null);
                bool masterOffExpanded = ((RectTransform)view.GetType().GetField("_recipeBody", Nc.All).GetValue(view)).gameObject.activeSelf;
                Nc.Report("EnableFolding and CollapseRecipe control fold body state", foldedRecipe && expandedRecipe && masterOffExpanded,
                    "folded=" + foldedRecipe + " expanded=" + expandedRecipe + " masterOffExpanded=" + masterOffExpanded);
            }
            finally
            {
                foreach (var kv in changed) NcCfg.SB(kv.Key, kv.Value);
                try { if (insp != null) insp.SetBlueprint(origBp, origPath); } catch { }
                if (browser != null && !browserWasActive) browser._Close();
            }
        }
    }
}
