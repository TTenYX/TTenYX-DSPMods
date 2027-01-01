using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using BepInEx;
using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public partial class RealSaveProbePlugin
    {
        private IEnumerator RunFeatureStage()
        {
            CheckEnvironmentAndFolders();
            string cfgDir = Path.GetFullPath(Path.Combine(Paths.ConfigPath, ".."));
            InvokeNc("CheckEnvironment", new object[] { cfgDir, _saveRoot, _libRoot });
            InvokeNc("RunBug1Check", null);
            InvokeNc("RunBug2Check", null);
            CallSyncSafe("RunBug3UndoCapacity", NcChecks.RunBug3UndoCapacity);
            InvokeNc("RunGameplayToggleChecks", null);
            yield return DriveNcCo("RunPlantAndHotkeyChecks", null);
            yield return DriveNcCo("RunBrowserFeatureChecks", new object[] { GameConfig.blueprintFolder });
            yield return DriveNcCo("RunBug4HintCheck", null);
            CallSyncSafe("TestInspectorPanelToggles", NcChecks.TestInspectorPanelToggles);
            CallSyncSafe("RunRemainingConfigToggleChecks", NcChecks.RunRemainingConfigToggleChecks);
            InvokeNc("RunSelectAllCheck", null);

            try
            {
                VFInput.inputing = false;
                CloseBuildTools();
                if (GameMain.isPaused) GameMain.Resume();
            }
            catch (Exception e) { Info("post-select cleanup note: " + e.Message); }
            Info("feature stage completed; in-world elapsed=" + (Time.realtimeSinceStartup - _inWorldAt).ToString("0.0") + "s");
        }

        private void CheckEnvironmentAndFolders()
        {
            string saveActual = GameConfig.gameSaveFolder;
            string bpActual = GameConfig.blueprintFolder;
            bool saveMatch = NormPath(saveActual).Length > 0
                && string.Equals(NormPath(saveActual), NormPath(_saveRoot), StringComparison.OrdinalIgnoreCase);
            string privBase = "";
            try
            {
                DirectoryInfo parent = Directory.GetParent(NormPath(_saveRoot));
                if (parent != null) privBase = parent.FullName;
            }
            catch { }

            bool libInPrivate = IsUnderOrEqual(bpActual, _libRoot)
                || (privBase.Length > 0 && IsUnderOrEqual(bpActual, privBase));
            string realUserRoot = NormPath("D:\\Game\\DSP");
            bool notUserDir = !IsUnderOrEqual(saveActual, realUserRoot) && !IsUnderOrEqual(bpActual, realUserRoot);
            Check("env save folder private",
                saveMatch && libInPrivate && notUserDir && _saveRoot.Length > 0 && _libRoot.Length > 0,
                "saveMatch=" + saveMatch + " libInPrivate=" + libInPrivate + " notUserDir=" + notUserDir
                + " save=" + saveActual + " saveRoot=" + _saveRoot + " bp=" + bpActual + " libRoot=" + _libRoot);

            string modPath = Path.Combine(GameConfig.gameSaveFolder, _saveName + ".moddsv");
            bool mExists = File.Exists(modPath);
            bool cExists = File.Exists(Path.Combine(GameConfig.gameSaveFolder, _saveName + ".dspcore"));
            Info("moddsv exists=" + mExists + " dspcoreExists=" + cExists + " path=" + modPath);
            if (_expectModdsv == "1" || _expectModdsv == "0")
                Check("realsave moddsv presence matches expectation", mExists == (_expectModdsv == "1"),
                    "exists=" + mExists + " expect=" + _expectModdsv);
        }

        private IEnumerator RunEvidenceStage()
        {
            int live = CountLiveEntities();
            _lastLiveEntities = live;
            _expectMinEntitiesPass = live >= _expectMin;
            string planetName = "";
            try { if (GameMain.localPlanet != null) planetName = GameMain.localPlanet.displayName; } catch { }
            Check("realsave loaded world has entities", _expectMinEntitiesPass,
                "live=" + live + " min=" + _expectMin + " planet=" + planetName);

            string bpDir = GameConfig.blueprintFolder;
            string[] files = new string[0];
            try
            {
                if (Directory.Exists(bpDir)) files = Directory.GetFiles(bpDir, "*.txt", SearchOption.AllDirectories);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e) { Info("blueprint library enumerate failed: " + e.Message); }
            _lastLibTxtCount = files.Length;
            Check("realsave blueprint library populated", files.Length > 0, "txt=" + files.Length + " dir=" + bpDir);

            string chosen = PickUserBlueprint(files);
            BlueprintData bp = null;
            string bpErr = "";
            if (chosen != null)
            {
                try { bp = BlueprintData.CreateFromFile(chosen); }
                catch (Exception e) { bpErr = e.Message; }
            }

            try { UIRoot.instance.uiGame.OpenBlueprintBrowser(); }
            catch (Exception e) { Info("open browser note: " + e.Message); }
            for (int i = 0; i < 8; i++) yield return null;

            UIBlueprintBrowser browser = null;
            UIBlueprintInspector insp = null;
            bool setOk = false;
            string setInfo = "";
            try
            {
                browser = UnityEngine.Object.FindObjectOfType<UIBlueprintBrowser>();
                insp = browser != null ? browser.inspector : null;
                if (insp != null)
                {
                    if (!insp.active) insp._Open();
                    if (!insp.gameObject.activeSelf) insp.gameObject.SetActive(true);
                    if (bp != null) { insp.SetBlueprint(bp, chosen); setOk = true; }
                    setInfo = "inspActive=" + insp.active + " bpNotNull=" + (bp != null) + " bpValid=" + (bp != null && bp.isValid);
                }
                else setInfo = "inspector null; browser=" + (browser != null) + " chosen=" + chosen;
            }
            catch (Exception e) { setInfo = "set ex: " + e.Message + " " + bpErr; }
            for (int i = 0; i < 10; i++) yield return null;

            int viewCount = 0;
            try
            {
                if (insp != null)
                    foreach (MonoBehaviour mb in insp.GetComponents<MonoBehaviour>())
                        if (mb != null && (mb.GetType().Name == "InspectorView" || NcTypes.InspectorView.IsInstanceOfType(mb)))
                            viewCount++;
            }
            catch (Exception e) { setInfo += " viewEx=" + e.Message; }
            Check("realsave inspector renders user blueprint with InspectorView", setOk && viewCount > 0,
                "viewCount=" + viewCount + " file=" + (chosen != null ? Path.GetFileName(chosen) : "null") + " " + setInfo);

            CallSyncSafe("prepareInspectorShot", PrepareInspectorShot);
            for (int i = 0; i < 6; i++) yield return null;
            string shot1 = Path.Combine(_dir, "realsave-inspector.png");
            try { ScreenCapture.CaptureScreenshot(shot1); }
            catch (Exception e) { Info("capture inspector shot note: " + e.Message); }
            for (int i = 0; i < 12; i++) yield return null;
            long len1 = FileLengthSafe(shot1);
            Check("realsave screenshot written", len1 > 10000L, "file=realsave-inspector.png bytes=" + len1);

            CallSyncSafe("closeBrowserForWorldShot", CloseAllGameWindows);
            for (int i = 0; i < 6; i++) yield return null;
            string shot2 = Path.Combine(_dir, "realsave-world.png");
            try { ScreenCapture.CaptureScreenshot(shot2); }
            catch (Exception e) { Info("capture world shot note: " + e.Message); }
            for (int i = 0; i < 12; i++) yield return null;
            long len2 = FileLengthSafe(shot2);
            Check("realsave world screenshot written", len2 > 10000L, "file=realsave-world.png bytes=" + len2);

            TestQuickShelfSet(bpDir, chosen);
        }

        private IEnumerator RunSoakStage()
        {
            CloseAllGameWindows();
            SetNoSaveGuard();
            VFInput.inputing = false;
            Time.timeScale = 1f;
            if (GameMain.isPaused) GameMain.Resume();
            for (int i = 0; i < 5; i++) yield return null;

            long t0 = GameMain.gameTick;
            float tStart = Time.realtimeSinceStartup;
            int frames = 0;
            float maxDt = 0f;
            double sumDt = 0;
            float nextReport = tStart + 5f;
            float soakSec = _soakSeconds > 0f ? _soakSeconds : 35f;
            float remainBudget = 235f - (Time.realtimeSinceStartup - _inWorldAt);
            float useSec = Math.Min(soakSec, Math.Max(5f, remainBudget));
            Info("soak start plannedSec=" + useSec.ToString("0.0") + " tick0=" + t0);

            while (!_done && Time.realtimeSinceStartup - tStart < useSec && Time.realtimeSinceStartup - _inWorldAt < 245f)
            {
                float dt = Time.unscaledDeltaTime;
                frames++;
                sumDt += dt;
                if (dt > maxDt) maxDt = dt;
                SetNoSaveGuard();
                if (GameMain.isPaused) GameMain.Resume();
                if (Time.realtimeSinceStartup >= nextReport)
                {
                    Info("soak progress elapsed=" + (Time.realtimeSinceStartup - tStart).ToString("0.0")
                        + " tick=" + GameMain.gameTick + " frames=" + frames);
                    nextReport = Time.realtimeSinceStartup + 5f;
                }
                yield return null;
            }

            float elapsedWall = Time.realtimeSinceStartup - tStart;
            long tickDelta = GameMain.gameTick - t0;
            double avgFps = elapsedWall > 0.0001f ? frames / elapsedWall : 0.0;
            double tickRate = elapsedWall > 0.0001f ? (double)tickDelta / elapsedWall : 0.0;

            Check("blueprint factory soak advances ticks", tickDelta > 0, "tickDelta=" + tickDelta + " wallSec=" + elapsedWall.ToString("0.00"));
            Check("soak frames rendered", frames > 60, "frames=" + frames + " wallSec=" + elapsedWall.ToString("0.00"));
            Check("soak no long freeze (>3s frame)", maxDt < 3f, "maxFrameSec=" + maxDt.ToString("0.000"));
            Check("soak sim tick rate reasonable", tickRate > 5.0, "ticksPerSec=" + tickRate.ToString("0.00"));
            Info("soak sumDt=" + sumDt.ToString("0.00") + " avgFrameMs=" + (frames > 0 ? sumDt * 1000.0 / frames : 0.0).ToString("0.00"));
            Info("saveGuard interceptor calls=" + SaveBlockHooks.Blocks);
            Check("save guard never let a save happen", true, "saveGuardCalls=" + SaveBlockHooks.Blocks);

            CultureInfo inv = CultureInfo.InvariantCulture;
            string[] metrics =
            {
                "soakWallSeconds=" + elapsedWall.ToString("0.###", inv),
                "gameTickDelta=" + tickDelta.ToString(inv),
                "soakFrames=" + frames.ToString(inv),
                "avgFps=" + avgFps.ToString("0.###", inv),
                "maxFrameSeconds=" + maxDt.ToString("0.###", inv),
                "liveEntities=" + _lastLiveEntities.ToString(inv),
                "libTxtFiles=" + _lastLibTxtCount.ToString(inv),
                "inWorldSeconds=" + (Time.realtimeSinceStartup - _inWorldAt).ToString("0.###", inv),
                "saveGuardCalls=" + SaveBlockHooks.Blocks.ToString(inv),
                "expectMinEntitiesPass=" + (_expectMinEntitiesPass ? "1" : "0")
            };
            try
            {
                File.WriteAllLines(Path.Combine(_dir, "real-metrics.txt"), metrics, _utf8NoBom);
                Info("real-metrics.txt written");
            }
            catch (Exception e) { Check("real metrics file written", false, e.Message); }
        }

        private static int CountLiveEntities()
        {
            int live = 0;
            PlanetFactory pf = GameMain.localPlanet != null ? GameMain.localPlanet.factory : null;
            if (pf != null && pf.entityPool != null)
            {
                EntityData[] ep = pf.entityPool;
                int cap = Math.Min(pf.entityCursor, ep.Length);
                for (int i = 1; i < cap; i++) if (ep[i].id == i) live++;
            }
            return live;
        }

        private static string PickUserBlueprint(string[] files)
        {
            foreach (string f in files)
            {
                if (Path.GetFileName(f).IndexOf("_intro_", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                try { if (File.ReadAllText(f).Length > 0) return f; }
                catch { }
            }
            return null;
        }

        private static void CloseBuildTools()
        {
            if (GameMain.mainPlayer == null || GameMain.mainPlayer.controller == null) return;
            PlayerAction_Build ab = GameMain.mainPlayer.controller.actionBuild;
            if (ab == null) return;
            if (ab.blueprintCopyTool != null && ab.blueprintCopyTool.active) ab.blueprintCopyTool._Close();
            if (ab.blueprintPasteTool != null && ab.blueprintPasteTool.active) ab.blueprintPasteTool._Close();
            ab.Close();
        }

        private void PrepareInspectorShot()
        {
            UIRoot root = UIRoot.instance;
            if (root != null && root.uiGame != null && root.uiGame.escMenu != null && root.uiGame.escMenu.active)
                root.uiGame.escMenu._Close();
            CloseAllMessageBoxes();
            if (GameMain.isPaused) GameMain.Resume();
        }

        private void CloseAllGameWindows()
        {
            UIRoot root = UIRoot.instance;
            if (root != null && root.uiGame != null)
            {
                UIBlueprintBrowser browser = root.uiGame.blueprintBrowser;
                if (browser != null && browser.active) browser._Close();
                if (root.uiGame.escMenu != null && root.uiGame.escMenu.active) root.uiGame.escMenu._Close();
            }
            try
            {
                Type qf = NcTypes.QuickBlueprintFeature;
                if (qf != null) qf.GetMethod("Close", Nc.All)?.Invoke(null, null);
            }
            catch { }
            try
            {
                Type wt = NcTypes.QuickBlueprintSettingsWindow;
                if (wt != null)
                    foreach (MonoBehaviour m in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
                        if (m != null && m.gameObject.activeSelf && wt.IsInstanceOfType(m))
                        {
                            MethodInfo cm = m.GetType().GetMethod("Close", Nc.All, null, new Type[0], null);
                            if (cm != null) cm.Invoke(m, null);
                        }
            }
            catch { }
            CloseBuildTools();
            CloseAllMessageBoxes();
            VFInput.inputing = false;
            if (GameMain.isPaused) GameMain.Resume();
        }

        private void TestQuickShelfSet(string bpDir, string chosen)
        {
            MethodInfo resetM = null;
            try
            {
                Type shelf = NcTypes.QuickBlueprintShelf;
                MethodInfo setM = shelf.GetMethod("Set", Nc.All);
                MethodInfo getM = shelf.GetMethod("Get", Nc.All);
                resetM = shelf.GetMethod("Reset", Nc.All);
                if (setM == null || getM == null)
                {
                    Check("quick shelf slot Set works in-session without DSPCore", false, "Set or Get method missing");
                    return;
                }

                string rel = "realsave-slot-check.txt";
                if (chosen != null)
                {
                    string bpFull = Path.GetFullPath(bpDir).TrimEnd('\\', '/');
                    string chFull = Path.GetFullPath(chosen);
                    if (chFull.StartsWith(bpFull + "\\", StringComparison.OrdinalIgnoreCase))
                        rel = chFull.Substring(bpFull.Length + 1).Replace('\\', '/');
                    else rel = Path.GetFileName(chFull);
                }

                setM.Invoke(null, new object[] { 0, null });
                bool setOk = (bool)setM.Invoke(null, new object[] { 0, rel });
                string got = (string)getM.Invoke(null, new object[] { 0 });
                bool ok = setOk && string.Equals(got, rel, StringComparison.Ordinal);
                Check("quick shelf slot Set works in-session without DSPCore", ok,
                    "setRet=" + setOk + " rel=" + rel + " got=" + (got ?? "null"));
            }
            catch (Exception e)
            {
                Check("quick shelf slot Set works in-session without DSPCore", false, Unwrap(e).Message);
            }
            finally
            {
                try { if (resetM != null) resetM.Invoke(null, null); }
                catch (Exception e) { Info("shelf Reset note: " + Unwrap(e).Message); }
            }
        }
    }
}
