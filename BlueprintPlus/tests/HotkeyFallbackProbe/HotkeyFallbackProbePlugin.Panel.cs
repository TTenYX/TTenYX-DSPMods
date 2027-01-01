using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace BlueprintPlus.HotkeyFallbackProbe
{
    public sealed partial class HotkeyFallbackProbePlugin
    {
        private readonly Dictionary<string, List<RegionBox>> _shotRegions = new Dictionary<string, List<RegionBox>>();

        private sealed class RegionBox
        {
            public string Name;
            public int X, Y, Width, Height;
        }

        private IEnumerator RunPanelSuite()
        {
            if (_sampleBlueprint == null)
            {
                Check("inspector shortcut guide has a real sample blueprint", false, "sample blueprint null");
                yield break;
            }

            string bpDir = Path.GetFullPath(GameConfig.blueprintFolder);
            string expectedDocs = Path.GetFullPath(_expectedDocsRoot);
            string bpPath = Path.Combine(bpDir, "BptoHotkeyGuide-" + _request + ".txt");
            Check("panel blueprint fixture path is inside private documents sandbox",
                bpPath.StartsWith(expectedDocs, StringComparison.OrdinalIgnoreCase), "bpPath=" + bpPath);
            if (!bpPath.StartsWith(expectedDocs, StringComparison.OrdinalIgnoreCase)) yield break;

            int origLayoutHeight = UICanvasScalerHandler.uiLayoutHeight;
            string origUndo = HotkeyValue(6), origSelectAll = HotkeyValue(10), origCam = HotkeyValue(0);
            UIGame game = UIRoot.instance.uiGame;
            UIBlueprintBrowser browser = null;
            UIBlueprintInspector inspector = null;

            try
            {
                SaveBlueprintSafe(_sampleBlueprint, bpPath);

                UICanvasScalerHandler.uiLayoutHeight = 1200;
                SetConfigBool("ShowKeyHints", true);
                SetConfigBool("CollapseKeyHints", false);
                SetConfigBool("EnableFolding", true);
                RefreshInspectorFromSettings();

                game.OpenBlueprintBrowser();
                for (int i = 0; i < 12; i++) yield return null;
                browser = game.blueprintBrowser;
                if (browser == null) { Check("blueprint browser opened for shortcut guide", false, "browser null"); yield break; }
                if (browser.boolInspector != null) browser.boolInspector._Close();
                inspector = browser.inspector;
                BlueprintData bpData = BlueprintData.CreateFromFile(bpPath);
                inspector.SetBlueprint(bpData, bpPath);
                inspector._Open();
                for (int i = 0; i < 10; i++) yield return null;

                ScrollRect scroll = inspector.inspectorScroll;
                RectTransform body = scroll != null && scroll.content != null
                    ? scroll.content.Find("BpKeyHintsPanel/body") as RectTransform : null;
                RectTransform keysPanelRoot = body != null ? body.parent as RectTransform : null;
                Check("shortcut guide panel and body exist in blueprint inspector",
                    browser.active && inspector.gameObject.activeInHierarchy && body != null && body.gameObject.activeInHierarchy,
                    $"browserActive={browser.active} inspectorHierarchy={inspector.gameObject.activeInHierarchy} bodyActive={body != null && body.gameObject.activeInHierarchy}");
                if (body == null || keysPanelRoot == null) yield break;

                string cfgFooter = "快捷键可在配置文件 Hotkeys 节修改。";
                string dspFooter = "以上快捷键可在 DSPCore 按键页重绑。";
                string mixFooter = "回退键在 cfg Hotkeys 节改，其余在按键页改。";

                // State A: baseline per scenario
                string[] expectedA = DefaultLabels.ToArray();
                string footerA = IsNoDspCore ? cfgFooter : dspFooter;
                RefreshInspectorFromSettings();
                ScrollToPanel(inspector, keysPanelRoot);
                for (int i = 0; i < 12; i++) yield return null;
                EvaluateGuidePanel(body, scroll, "baseline", expectedA, footerA, checkVisibility: true);

                // Capture default screenshot and keep state unchanged >= 20 frames
                string shotA = Path.Combine(_dir, "hotkey-guide-default.png");
                _shotRegions["hotkey-guide-default.png"] = RecordVisibleTextRegions(body, scroll);
                ScreenCapture.CaptureScreenshot(shotA);
                for (int i = 0; i < 20; i++) yield return null;

                // State B: rebound local label updates live; fixed Shift+LMB row never changes
                string[] expectedB;
                string footerB;
                if (IsNoDspCore)
                {
                    SetHotkey(6, "F5");
                    SetHotkey(10, "Ctrl+Shift+A");
                    expectedB = DefaultLabels.ToArray();
                    expectedB[6] = "F5";
                    expectedB[10] = "Ctrl+Shift+A";
                    footerB = cfgFooter;
                    RefreshInspectorFromSettings();
                    ScrollToPanel(inspector, keysPanelRoot);
                    for (int i = 0; i < 10; i++) yield return null;
                    EvaluateGuidePanel(body, scroll, "rebound local keys", expectedB, footerB, checkVisibility: true);

                    // Verify automatic refresh via Config.SettingChanged -> BlueprintPlusPlugin.Update (no manual rebuild call)
                    string[] autoExpected = expectedB.ToArray();
                    autoExpected[6] = "F6";
                    SetHotkey(6, "F6");
                    for (int i = 0; i < 24; i++) yield return null;
                    ScrollToPanel(inspector, keysPanelRoot);
                    yield return null;
                    EvaluateGuidePanel(body, scroll, "automatic SettingChanged refresh (no manual rebuild)", autoExpected, footerB, checkVisibility: true);
                    SetHotkey(6, "F5");
                    RefreshInspectorFromSettings();
                    for (int i = 0; i < 4; i++) yield return null;

                    string shotB = Path.Combine(_dir, "hotkey-guide-rebound.png");
                    _shotRegions["hotkey-guide-rebound.png"] = RecordVisibleTextRegions(body, scroll);
                    ScreenCapture.CaptureScreenshot(shotB);
                    for (int i = 0; i < 20; i++) yield return null;
                }
                else
                {
                    // Simulate DSPCore missing only Undo (index 6) while DSPCore still owns Camera (index 0)
                    _keyRegistered[6] = false;
                    SetHotkey(6, "F5");
                    SetHotkey(0, "F7"); // DSPCore still owns Camera -> label must stay default J, cfg ignored
                    try
                    {
                        expectedB = DefaultLabels.ToArray();
                        expectedB[6] = "F5";
                        footerB = mixFooter;
                        RefreshInspectorFromSettings();
                        ScrollToPanel(inspector, keysPanelRoot);
                        for (int i = 0; i < 10; i++) yield return null;
                        EvaluateGuidePanel(body, scroll, "mixed DSPCore + local fallback", expectedB, footerB, checkVisibility: true);

                        string shotB = Path.Combine(_dir, "hotkey-guide-rebound.png");
                        _shotRegions["hotkey-guide-rebound.png"] = RecordVisibleTextRegions(body, scroll);
                        ScreenCapture.CaptureScreenshot(shotB);
                        for (int i = 0; i < 20; i++) yield return null;
                    }
                    finally
                    {
                        _keyRegistered[6] = true;
                        SetHotkey(6, origUndo);
                        SetHotkey(0, origCam);
                    }
                    // After restoring registration, labels & footer return to DSPCore-only
                    RefreshInspectorFromSettings();
                    for (int i = 0; i < 6; i++) yield return null;
                    EvaluateGuidePanel(body, scroll, "restored DSPCore ownership", DefaultLabels.ToArray(), dspFooter, checkVisibility: false);
                }

                // Verify Shift+左键 label is invariant across all states (already checked in arrays above)
            }
            finally
            {
                try
                {
                    _keyRegistered[6] = IsNoDspCore ? false : true;
                    SetHotkey(6, origUndo);
                    SetHotkey(10, origSelectAll);
                    SetHotkey(0, origCam);
                    RefreshInspectorFromSettings();
                    UICanvasScalerHandler.uiLayoutHeight = origLayoutHeight;
                    if (inspector != null) inspector._Close();
                    if (game != null && browser != null) game.ShutBlueprintBrowser();
                    if (File.Exists(bpPath)) File.Delete(bpPath);
                }
                catch (Exception e) { Log("panel cleanup note: " + e.Message); }
            }

            try { WriteRegionsJson(); } catch (Exception e) { Log("regions json write note: " + e.Message); }
            Check("two panel screenshots exist on disk and differ after state change", ScreenshotsDistinctAndNonEmpty(),
                ScreenshotDetail());
        }

        private static void SaveBlueprintSafe(BlueprintData bp, string path)
        {
            bool ok = bp.SaveBlueprintData(path, out Exception err);
            if (!ok || err != null) throw new Exception("SaveBlueprintData failed: " + (err != null ? err.Message : "returned false"));
        }

        private static void RefreshInspectorFromSettings()
        {
            Type enh = ModAssembly().GetType("BlueprintPlus.UI.InspectorEnhancer", true);
            StaticCall(enh, "OnSettingsChanged");
        }

        private static void ScrollToPanel(UIBlueprintInspector inspector, RectTransform keysPanelRoot)
        {
            ScrollRect scroll = inspector.inspectorScroll;
            if (scroll == null || scroll.content == null || keysPanelRoot == null) return;
            float target = -keysPanelRoot.anchoredPosition.y - 2f;
            float max = Mathf.Max(0f, scroll.content.rect.height - (scroll.viewport != null ? scroll.viewport.rect.height : 0f));
            scroll.StopMovement();
            scroll.content.anchoredPosition = new Vector2(0f, Mathf.Clamp(target, 0f, max));
        }

        private void EvaluateGuidePanel(RectTransform body, ScrollRect scroll, string stage, string[] expectedKeys, string expectedFooter, bool checkVisibility)
        {
            var keys = body.GetComponentsInChildren<RectTransform>(false).Where(t => t.name == "key")
                .OrderByDescending(LocalCenterY).ToArray();
            var descs = body.GetComponentsInChildren<RectTransform>(false).Where(t => t.name == "desc")
                .OrderByDescending(LocalCenterY).ToArray();
            var dividers = body.GetComponentsInChildren<RectTransform>(false).Where(t => t.name == "bpto-style-divider")
                .OrderByDescending(LocalCenterY).ToArray();

            bool countOk = keys.Length == 15 && descs.Length == 15 && dividers.Length == 2;
            bool textOk = false, alignOk = false, divOk = false, footerOk = false;
            string detail = $"stage={stage} keys={keys.Length} descs={descs.Length} dividers={dividers.Length}";
            if (countOk)
            {
                var mismatches = new List<string>();
                for (int i = 0; i < 15; i++)
                {
                    string kt = keys[i].GetComponent<Text>().text;
                    if (kt != expectedKeys[i]) mismatches.Add($"r{i}:{kt}!={expectedKeys[i]}");
                }
                textOk = mismatches.Count == 0;

                var misAlign = new List<string>();
                for (int i = 0; i < 15; i++)
                {
                    Rect kr = ScreenRectOf(keys[i]), dr = ScreenRectOf(descs[i]);
                    bool yClose = Mathf.Abs(kr.center.y - dr.center.y) <= 1.5f;
                    bool leftOf = kr.xMax < dr.xMin;
                    if (!yClose || !leftOf) misAlign.Add($"r{i}(dy={(kr.center.y - dr.center.y):F2})");
                }
                alignOk = misAlign.Count == 0;

                divOk = LocalCenterY(dividers[0]) < LocalCenterY(keys[5]) && LocalCenterY(dividers[0]) > LocalCenterY(keys[6]) &&
                        LocalCenterY(dividers[1]) < LocalCenterY(keys[11]) && LocalCenterY(dividers[1]) > LocalCenterY(keys[12]);

                RectTransform footerRt = body.Find("footer") as RectTransform;
                Text footer = footerRt != null ? footerRt.GetComponent<Text>() : null;
                bool belowLast = footerRt != null && footerRt.anchoredPosition.y < keys[14].anchoredPosition.y;
                footerOk = footer != null && footer.text == expectedFooter && belowLast;

                Check($"shortcut guide 15 rows labels match {stage}", textOk,
                    textOk ? "all 15 key labels exact" : string.Join(", ", mismatches) + " footer=" + (footer != null ? footer.text : "null"));
                Check($"shortcut guide rows align with descriptions and two dividers at correct boundaries ({stage})",
                    alignOk && divOk, (alignOk ? "align ok" : string.Join(",", misAlign)) + " divOk=" + divOk);
                Check($"shortcut guide footer text and position match {stage}", footerOk,
                    "footer=[" + (footer != null ? footer.text : "null") + "] expected=[" + expectedFooter + "] belowLast=" + belowLast);

                if (checkVisibility)
                {
                    Rect vp = ScreenRectOf(scroll.viewport);
                    Rect foot = ScreenRectOf(footerRt);
                    int fullyInView = keys.Count(k => { Rect r = ScreenRectOf(k); return r.yMin >= vp.yMin - 2f && r.yMax <= vp.yMax + 2f; });
                    bool footerVisible = foot.yMin >= vp.yMin - 2f && foot.yMax <= vp.yMax + 2f;
                    Check($"shortcut guide viewport shows rows and footer on screen ({stage})", fullyInView >= 10 && footerVisible,
                        $"rowsInViewport={fullyInView}/15 footerInView={footerVisible} vp={vp}");
                }
            }
            else
            {
                Check($"shortcut guide 15 rows labels match {stage}", false, detail);
            }
        }

        private float LocalCenterY(RectTransform rt)
        {
            Vector3 worldCenter = rt.TransformPoint(rt.rect.center);
            return rt.parent != null ? rt.parent.InverseTransformPoint(worldCenter).y : worldCenter.y;
        }

        private static Rect ScreenRectOf(RectTransform rt)
        {
            Vector3[] corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            Canvas canvas = rt.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 p0 = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 p2 = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            return new Rect(Mathf.Min(p0.x, p2.x), Mathf.Min(p0.y, p2.y), Mathf.Abs(p2.x - p0.x), Mathf.Abs(p2.y - p0.y));
        }

        private List<RegionBox> RecordVisibleTextRegions(RectTransform body, ScrollRect scroll)
        {
            var list = new List<RegionBox>();
            Rect vp = ScreenRectOf(scroll.viewport);
            float sh = Screen.height;
            int idx = 0;
            foreach (RectTransform rt in body.GetComponentsInChildren<RectTransform>(false)
                .Where(t => t.name == "key" || t.name == "footer").OrderByDescending(LocalCenterY))
            {
                Rect r = ScreenRectOf(rt);
                bool inside = r.yMin >= vp.yMin + 1f && r.yMax <= vp.yMax - 1f && r.width >= 8f && r.height >= 6f;
                Log($"SCREEN_BOUNDS {rt.name}[{idx}] screen={Screen.width}x{Screen.height} x={r.xMin:F1} yBottom={r.yMin:F1} w={r.width:F1} h={r.height:F1} insideViewport={inside}");
                if (inside)
                {
                    int x = Mathf.RoundToInt(r.xMin) + 2;
                    int yTop = Mathf.RoundToInt(sh - r.yMax) + 1;
                    int w = Mathf.Max(4, Mathf.RoundToInt(r.width) - 4);
                    int h = Mathf.Max(4, Mathf.RoundToInt(r.height) - 2);
                    list.Add(new RegionBox { Name = $"{rt.name}_{idx}", X = x, Y = yTop, Width = w, Height = h });
                }
                idx++;
            }
            return list;
        }

        private void WriteRegionsJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\"screenshots\":{");
            bool firstShot = true;
            foreach (var kv in _shotRegions)
            {
                if (!firstShot) sb.Append(',');
                firstShot = false;
                sb.Append('"').Append(kv.Key).Append("\":[");
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    RegionBox b = kv.Value[i];
                    sb.Append("{\"name\":\"").Append(b.Name).Append("\",\"x\":").Append(b.X)
                      .Append(",\"y\":").Append(b.Y).Append(",\"width\":").Append(b.Width)
                      .Append(",\"height\":").Append(b.Height).Append('}');
                }
                sb.Append(']');
            }
            sb.Append("}}");
            File.WriteAllText(Path.Combine(_dir, "panel-regions.json"), sb.ToString(), new UTF8Encoding(false));
        }

        private bool ScreenshotsDistinctAndNonEmpty()
        {
            string a = Path.Combine(_dir, "hotkey-guide-default.png");
            string b = Path.Combine(_dir, "hotkey-guide-rebound.png");
            if (!File.Exists(a) || !File.Exists(b)) return false;
            byte[] ba = File.ReadAllBytes(a), bb = File.ReadAllBytes(b);
            if (ba.Length < 10240 || bb.Length < 10240) return false;
            return !Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(ba))
                .Equals(Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(bb)), StringComparison.Ordinal);
        }

        private string ScreenshotDetail()
        {
            string a = Path.Combine(_dir, "hotkey-guide-default.png");
            string b = Path.Combine(_dir, "hotkey-guide-rebound.png");
            long la = File.Exists(a) ? new FileInfo(a).Length : -1;
            long lb = File.Exists(b) ? new FileInfo(b).Length : -1;
            return $"aBytes={la} bBytes={lb}";
        }
    }
}
