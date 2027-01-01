using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.LiveProbe
{
    public sealed partial class LiveProbePlugin
    {
        private sealed class AutoFoundationCandidate
        {
            public int VeinId;
            public int OutsideVeinId = -1;
            public Vector3 Anchor;
            public int GridId;
            public int GridCount;
            public int LevelBefore = -1;
            public int SimLevelBefore = -1;
            public bool UnderGrid;
            public Vector3 VeinPosBefore;
            public int AmountBefore;
            public Vector3 ColliderPosBefore;
            public Vector3 OutsidePosBefore;
            public int OutsideAmountBefore;
            public float RealRadius;
            public int Segment;
        }

        private bool _actionBuildActiveChanged;
        private bool _actionBuildActiveOriginal;

        private void RunAutoFoundationChecks()
        {
            Assembly mod = ModAssembly();
            Type cfgType = ModType(mod, "BlueprintPlus.Config.ModConfig");
            Type patchType = ModType(mod, "BlueprintPlus.Features.AutoFoundationVeinBuryPatch");
            FieldInfo cfgField = cfgType.GetField("AutoFoundationBuryVeins", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            object cfgEntry = cfgField != null ? cfgField.GetValue(null) : null;
            PropertyInfo cfgValue = cfgEntry != null ? cfgEntry.GetType().GetProperty("Value") : null;
            bool cfgOriginal = cfgValue != null && (bool)cfgValue.GetValue(cfgEntry, null);
            BuildTool_BlueprintPaste paste = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            BuildTool_Reform reform = GameMain.mainPlayer.controller.actionBuild.reformTool;
            bool buryOriginal = reform.buryVeins;
            PlanetData planet = GameMain.localPlanet;
            PlanetFactory factory = planet.factory;
            string samplePath = Path.Combine(_dir, "sample-pole.txt");
            BlueprintData bp = File.Exists(samplePath) ? BlueprintData.CreateFromFile(samplePath) : null;
            string windPath = Path.Combine(_dir, "sample-wind.txt");
            BlueprintData wind = File.Exists(windPath) ? BlueprintData.CreateFromFile(windPath) : null;
            Log("auto-foundation wind fixture: valid=" + (wind != null && wind.isValid) +
                " buildings=" + (wind == null || wind.buildings == null ? -1 : wind.buildings.Length) +
                " reformRects=" + (wind == null || wind.reformData == null || wind.reformData.rects == null ? -1 : wind.reformData.rects.Length));
            if (wind != null && wind.isValid && wind.buildings != null && wind.buildings.Length > 0 && wind.areas != null && wind.areas.Length > 0)
            {
                BlueprintData single = BlueprintData.CreateNew();
                single.buildings = new[] { wind.buildings[0] };
                single.areas = new[] { wind.areas[0] };
                single.primaryAreaIdx = 0;
                single.dragBoxSize_x = wind.dragBoxSize_x;
                single.dragBoxSize_y = wind.dragBoxSize_y;
                single.reformData = new BPReformData();
                bp = single;
                Log("auto-foundation single-wind fixture: valid=" + bp.isValid + " item=" + bp.buildings[0].itemId +
                    " model=" + bp.buildings[0].modelIndex + " area=" + bp.areas[0].width + "x" + bp.areas[0].height);
            }
            bool installed = (bool)patchType.GetProperty("Installed", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null, null);
            try
            {
                UIBlueprintInspector inspector = UIRoot.instance.uiGame.blueprintPasteInspector;
                UIBlueprintSettingPanel panel = inspector.settingPanel;
                string chain = "";
                Transform t = panel.veinBuryBtn.transform;
                for (int i = 0; i < 6 && t != null; i++, t = t.parent)
                    chain += t.name + "(self=" + t.gameObject.activeSelf + ")>";
                Log("auto-foundation UI: inspectorActive=" + inspector.gameObject.activeInHierarchy +
                    " panelActive=" + panel.gameObject.activeInHierarchy +
                    " veinActiveSelf=" + panel.veinBuryBtn.gameObject.activeSelf +
                    " chain=" + chain + " bury=" + reform.buryVeins);
            }
            catch (Exception e) { Log("auto-foundation UI probe failed: " + e.Message); }
            Check("auto-foundation: transpiler installed", installed);
            Check("auto-foundation: fixture blueprint has no foundation data",
                bp != null && bp.isValid && bp.buildings != null && bp.buildings.Length == 1 &&
                (bp.reformData == null || bp.reformData.rects == null || bp.reformData.rects.Length == 0),
                bp == null ? "blueprint null" : "buildings=" + (bp.buildings == null ? -1 : bp.buildings.Length) +
                " reforms=" + (bp.reformData == null || bp.reformData.rects == null ? -1 : bp.reformData.rects.Length));
            if (bp == null || !bp.isValid || cfgValue == null || !installed)
            {
                Check("auto-foundation: positive fixture available", false, "prerequisites missing");
                Check("auto-foundation: second fixture available", false, "prerequisites missing");
                Check("auto-foundation: helper ignores a HasReform-only path", false, "prerequisites missing");
                Check("auto-foundation: helper requires both switches", false, "prerequisites missing");
                Check("auto-foundation: helper marks only the in-cell vein", false, "prerequisites missing");
                Check("auto-foundation: helper promotes a level-2 foundation-edge vein to 3", false, "prerequisites missing");
                Check("auto-foundation: both switches on lays the native foundation", false, "prerequisites missing");
                Check("auto-foundation: both switches on buries the in-cell vein", false, "prerequisites missing");
                Check("auto-foundation: burial preserves amount and updates collider", false, "prerequisites missing");
                Check("auto-foundation: outside witness vein stays unchanged", false, "prerequisites missing");
                Check("auto-foundation: config off lays foundation without burial", false, "prerequisites missing");
                Check("auto-foundation: config off preserves vein amount and position", false, "prerequisites missing");
                return;
            }

            try
            {
                GameMain.history.blueprintLimit = 1000;
                GameMain.history.bpReformLimit = 1000;
                int remain;
                GameMain.mainPlayer.package.AddItem(1131, 5000, 0, out remain);
                if (GameMain.mainPlayer.sandCount < 1000000L)
                    GameMain.mainPlayer.SetSandCount(1000000L, ESandSource.Reform);
                SetCfg(cfgValue, cfgEntry, true);
                reform.buryVeins = true;

                List<AutoFoundationCandidate> candidates = FindAutoFoundationCandidates(bp, 2);
                AutoFoundationCandidate first = null, second = null;
                for (int c = 0; c < candidates.Count; c++)
                {
                    if (candidates[c].UnderGrid && first == null) first = candidates[c];
                }
                if (first == null && candidates.Count > 0) first = candidates[0];
                for (int c = 0; c < candidates.Count; c++)
                {
                    if (candidates[c] != first && !candidates[c].UnderGrid) { second = candidates[c]; break; }
                }
                if (second == null)
                {
                    for (int c = 0; c < candidates.Count; c++)
                        if (candidates[c] != first) { second = candidates[c]; break; }
                }
                Check("auto-foundation: probe found a vein in an auto-foundation cell with vanilla level below 3",
                    first != null, first == null ? "none" : CandidateInfo(first));
                Check("auto-foundation: probe found a second vein for the disabled-config run",
                    second != null, second == null ? "none" : CandidateInfo(second));
                if (first == null)
                {
                    Check("auto-foundation: helper ignores a HasReform-only path", false, "no fixture");
                    Check("auto-foundation: helper requires both switches", false, "no fixture");
                    Check("auto-foundation: helper marks only the in-cell vein", false, "no fixture");
                    Check("auto-foundation: helper promotes a level-2 foundation-edge vein to 3", false, "no fixture");
                    Check("auto-foundation: both switches on lays the native foundation", false, "no fixture");
                    Check("auto-foundation: both switches on buries the in-cell vein", false, "no fixture");
                    Check("auto-foundation: burial preserves amount and updates collider", false, "no fixture");
                    Check("auto-foundation: outside witness vein stays unchanged", false, "no fixture");
                    Check("auto-foundation: config off lays foundation without burial", false, "no fixture");
                    Check("auto-foundation: config off preserves vein amount and position", false, "no fixture");
                    return;
                }

                // Direct gate checks on the first candidate without touching terrain.
                if (!PrepareAutoFoundation(bp, first.Anchor, out _, out _, out string prepInfo))
                {
                    Check("auto-foundation: helper ignores a HasReform-only path", false, prepInfo);
                    Check("auto-foundation: helper requires both switches", false, prepInfo);
                    Check("auto-foundation: helper marks only the in-cell vein", false, prepInfo);
                    Check("auto-foundation: helper promotes a level-2 foundation-edge vein to 3", false, prepInfo);
                }
                else
                {
                    Dictionary<int, int> levels = GetTmpModLevels(paste);
                    int key = planet.data.QueryIndex(first.VeinPosBefore);
                    int original = levels.TryGetValue(key, out int value) ? value : -1;
                    EBlueprintPasteResult originalResult = paste.result;
                    MethodInfo ensure = patchType.GetMethod("EnsureMarked", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    try
                    {
                        paste.result = originalResult | EBlueprintPasteResult.HasReform;
                        SetCfg(cfgValue, cfgEntry, true);
                        reform.buryVeins = true;
                        ensure.Invoke(null, new object[] { paste });
                        bool hasReformIgnored = !levels.TryGetValue(key, out int hasReformLevel) || hasReformLevel == original;
                        paste.result = originalResult;
                        Check("auto-foundation: helper ignores a HasReform-only path", hasReformIgnored,
                            "level=" + (levels.TryGetValue(key, out int afterHasReform) ? afterHasReform : -1) + " original=" + original);

                        SetCfg(cfgValue, cfgEntry, false);
                        reform.buryVeins = true;
                        ensure.Invoke(null, new object[] { paste });
                        bool cfgOff = !levels.TryGetValue(key, out int cfgOffLevel) || cfgOffLevel == original;
                        SetCfg(cfgValue, cfgEntry, true);
                        reform.buryVeins = false;
                        ensure.Invoke(null, new object[] { paste });
                        bool buryOff = !levels.TryGetValue(key, out int buryOffLevel) || buryOffLevel == original;
                        Check("auto-foundation: helper requires both switches", cfgOff && buryOff,
                            "cfgOff=" + cfgOff + " buryOff=" + buryOff + " original=" + original);

                        reform.buryVeins = true;
                        ensure.Invoke(null, new object[] { paste });
                        int markedLevel = levels.TryGetValue(key, out int marked) ? marked : -1;
                        bool witnessUntouched = first.OutsideVeinId < 0 ||
                            !levels.TryGetValue(planet.data.QueryIndex(factory.veinPool[first.OutsideVeinId].pos), out int witnessLevel) ||
                            witnessLevel < 3;
                        Check("auto-foundation: helper marks only the in-cell vein", markedLevel >= 3 && witnessUntouched,
                            "markedLevel=" + markedLevel + " witnessUntouched=" + witnessUntouched);
                    }
                    finally
                    {
                        paste.result = originalResult;
                        if (original < 0) levels.Remove(key); else levels[key] = original;
                        paste.ResetStatesOnClose();
                    }
                }

                // The second fixture is a vein the native path leaves at level 2
                // (outside reformGridIds). Populate the same tmpModLevel value and
                // prove the helper promotes it for the native vein loop.
                if (second != null && PrepareAutoFoundation(bp, second.Anchor, out _, out _, out string edgePrep))
                {
                    Dictionary<int, int> edgeLevels = GetTmpModLevels(paste);
                    int edgeKey = planet.data.QueryIndex(second.VeinPosBefore);
                    try
                    {
                        edgeLevels[edgeKey] = 2;
                        SetCfg(cfgValue, cfgEntry, true);
                        reform.buryVeins = true;
                        patchType.GetMethod("EnsureMarked", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                            .Invoke(null, new object[] { paste });
                        int promoted = edgeLevels.TryGetValue(edgeKey, out int value) ? value : -1;
                        Check("auto-foundation: helper promotes a level-2 foundation-edge vein to 3", promoted >= 3,
                            "level=2->" + promoted + " " + edgePrep);
                    }
                    finally
                    {
                        edgeLevels.Remove(edgeKey);
                        paste.ResetStatesOnClose();
                    }
                }
                else
                {
                    Check("auto-foundation: helper promotes a level-2 foundation-edge vein to 3", false,
                        second == null ? "no second fixture" : "prepare failed");
                }

                // Positive live path: both switches on, Space-equivalent native entry.
                SetCfg(cfgValue, cfgEntry, true);
                reform.buryVeins = true;
                bool positivePrepared = PrepareAutoFoundation(bp, first.Anchor, out _, out _, out string positivePrep);
                bool positiveFoundation = false;
                if (positivePrepared)
                {
                    try
                    {
                        paste.MoveToNextStage();
                        positiveFoundation = FoundationLaid(planet, first.GridId);
                    }
                    catch (Exception e) { Log("auto-foundation positive MoveToNextStage failed: " + e); }
                }
                Check("auto-foundation: both switches on lays the native foundation", positivePrepared && positiveFoundation,
                    "prepared=" + positivePrepared + " foundation=" + positiveFoundation + " " + positivePrep);
                VeinData veinAfter = first.VeinId < factory.veinCursor && factory.veinPool[first.VeinId].id == first.VeinId
                    ? factory.veinPool[first.VeinId] : default(VeinData);
                float afterMag = veinAfter.pos.magnitude;
                bool veinLive = first.VeinId < factory.veinCursor && factory.veinPool[first.VeinId].id == first.VeinId;
                bool buried = veinLive && afterMag < first.RealRadius - 49f;
                Check("auto-foundation: both switches on buries the in-cell vein", buried,
                    "beforeMag=" + first.VeinPosBefore.magnitude.ToString("F3") + " afterMag=" + afterMag.ToString("F3") +
                    " target=" + (first.RealRadius - 50f).ToString("F3"));
                bool colliderMoved = false;
                if (veinLive)
                {
                    ColliderData cd = planet.physics.GetColliderData(veinAfter.colliderId);
                    colliderMoved = cd.pos.magnitude < first.RealRadius - 49f;
                }
                Check("auto-foundation: burial preserves amount and updates collider",
                    veinLive && veinAfter.amount == first.AmountBefore && colliderMoved,
                    "amount=" + (veinLive ? veinAfter.amount : -1) + "/" + first.AmountBefore + " colliderMoved=" + colliderMoved);
                bool witnessSame = first.OutsideVeinId > 0 && first.OutsideVeinId < factory.veinCursor &&
                    factory.veinPool[first.OutsideVeinId].id == first.OutsideVeinId &&
                    Dist(factory.veinPool[first.OutsideVeinId].pos, first.OutsidePosBefore) < 0.02f &&
                    factory.veinPool[first.OutsideVeinId].amount == first.OutsideAmountBefore;
                Check("auto-foundation: outside witness vein stays unchanged", witnessSame,
                    "id=" + first.OutsideVeinId + " same=" + witnessSame);
                try { paste.ResetStatesOnClose(); } catch { }

                // Negative live path: BlueprintPlus config off, game Bury veins on.
                bool negativeFoundation = false, negativePrepared = false;
                if (second != null)
                {
                    SetCfg(cfgValue, cfgEntry, false);
                    reform.buryVeins = true;
                    negativePrepared = PrepareAutoFoundation(bp, second.Anchor, out _, out _, out string negativePrep);
                    if (negativePrepared)
                    {
                        try
                        {
                            paste.MoveToNextStage();
                            negativeFoundation = FoundationLaid(planet, second.GridId);
                        }
                        catch (Exception e) { Log("auto-foundation negative MoveToNextStage failed: " + e); }
                    }
                    Check("auto-foundation: config off lays foundation without burial", negativePrepared && negativeFoundation,
                        "prepared=" + negativePrepared + " foundation=" + negativeFoundation + " " + (negativePrepared ? "" : "prepare failed"));
                    bool negLive = second.VeinId < factory.veinCursor && factory.veinPool[second.VeinId].id == second.VeinId;
                    bool notBuried = negLive && factory.veinPool[second.VeinId].pos.magnitude > second.RealRadius - 49f &&
                        factory.veinPool[second.VeinId].amount == second.AmountBefore;
                    Check("auto-foundation: config off keeps vein above ground with amount preserved", notBuried,
                        "beforeMag=" + second.VeinPosBefore.magnitude.ToString("F3") +
                        " afterMag=" + (negLive ? factory.veinPool[second.VeinId].pos.magnitude.ToString("F3") : "missing") +
                        " live=" + negLive);
                }
                else
                {
                    Check("auto-foundation: config off lays foundation without burial", false, "no second fixture");
                    Check("auto-foundation: config off keeps vein above ground with amount preserved", false, "no second fixture");
                }
            }
            catch (Exception e)
            {
                Check("auto-foundation: suite completed without exception", false, e.ToString());
            }
            finally
            {
                try { paste.ResetStatesOnClose(); } catch { }
                try { SetCfg(cfgValue, cfgEntry, cfgOriginal); } catch { }
                try { reform.buryVeins = buryOriginal; } catch { }
            }
        }

        private void RunAutoFoundationCollisionChecks()
        {
            Assembly mod = ModAssembly();
            Type cfgType = ModType(mod, "BlueprintPlus.Config.ModConfig");
            FieldInfo cfgField = cfgType.GetField("AutoFoundationBuryVeins", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            object cfgEntry = cfgField != null ? cfgField.GetValue(null) : null;
            PropertyInfo cfgValue = cfgEntry != null ? cfgEntry.GetType().GetProperty("Value") : null;
            bool cfgOriginal = cfgValue != null && (bool)cfgValue.GetValue(cfgEntry, null);
            BuildTool_BlueprintPaste paste = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            BuildTool_Reform reform = GameMain.mainPlayer.controller.actionBuild.reformTool;
            bool buryOriginal = reform.buryVeins;
            bool quickOriginal = paste.quickPaste;
            PlanetData planet = GameMain.localPlanet;
            PlanetFactory factory = planet.factory;
            string sourcePath = Path.Combine(_dir, "sample-receiver.txt");
            BlueprintData source = File.Exists(sourcePath) ? BlueprintData.CreateFromFile(sourcePath) : null;
            BlueprintData bp = source != null && source.isValid ? CreateSingleBuildingBlueprint(source) : null;
            Check("collision: fixture blueprint has no foundation data",
                bp != null && bp.isValid && bp.buildings != null && bp.buildings.Length == 1 &&
                (bp.reformData == null || bp.reformData.rects == null || bp.reformData.rects.Length == 0));
            if (bp == null || !bp.isValid || cfgValue == null)
            {
                for (int i = 0; i < 7; i++) Check("collision: prerequisite fixture " + i, false, "missing blueprint/config");
                return;
            }

            AutoFoundationCandidate candidate = null;
            string scan = "";
            try
            {
                GameMain.history.blueprintLimit = 1000;
                GameMain.history.bpReformLimit = 1000;
                int remain;
                GameMain.mainPlayer.package.AddItem(1131, 5000, 0, out remain);
                if (GameMain.mainPlayer.sandCount < 1000000L)
                    GameMain.mainPlayer.SetSandCount(1000000L, ESandSource.Reform);
                SetCfg(cfgValue, cfgEntry, false);
                reform.buryVeins = true;
                candidate = FindFlatVeinCollision(bp, planet, factory, paste, out scan);
            }
            catch (Exception e)
            {
                scan = e.GetType().Name + ": " + e.Message;
            }
            Check("collision: probe found a flat building-vein collision", candidate != null,
                candidate == null ? scan : CandidateInfo(candidate) + " " + scan);
            if (candidate == null)
            {
                for (int i = 0; i < 6; i++) Check("collision: flat collision check " + i, false, "no fixture");
                try { SetCfg(cfgValue, cfgEntry, cfgOriginal); reform.buryVeins = buryOriginal; paste.quickPaste = quickOriginal; } catch { }
                return;
            }

            try
            {
                // Baseline: config off -> collision stays, no reform flag.
                SetCfg(cfgValue, cfgEntry, false);
                reform.buryVeins = true;
                planet.physics.nearColliderLogic.ActiveCollidersInArea(candidate.Anchor, 10f);
                ActivateCursorNear(planet, candidate.Anchor);
                bool baselinePrepared = PrepareAutoFoundation(bp, candidate.Anchor, out _, out _, out string baselineInfo);
                bool baselineCollide = paste.bpPool != null && paste.bpCursor > 0 && paste.bpPool[0].condition == EBuildCondition.Collide;
                bool baselineNoReform = (paste.result & EBlueprintPasteResult.BuildingNeedReform) == 0;
                Check("collision: config off does not offer BuildingNeedReform",
                    !baselinePrepared && baselineCollide && baselineNoReform,
                    "prepared=" + baselinePrepared + " collide=" + baselineCollide + " result=" + paste.result + " " + baselineInfo);

                // Game Bury veins off -> no reform flag either.
                SetCfg(cfgValue, cfgEntry, true);
                reform.buryVeins = false;
                planet.physics.nearColliderLogic.ActiveCollidersInArea(candidate.Anchor, 10f);
                ActivateCursorNear(planet, candidate.Anchor);
                bool buryOffPrepared = PrepareAutoFoundation(bp, candidate.Anchor, out _, out _, out string buryOffInfo);
                bool buryOffCollide = paste.bpPool != null && paste.bpCursor > 0 && paste.bpPool[0].condition == EBuildCondition.Collide;
                Check("collision: buryVeins off does not offer BuildingNeedReform",
                    !buryOffPrepared && buryOffCollide && (paste.result & EBlueprintPasteResult.BuildingNeedReform) == 0,
                    "prepared=" + buryOffPrepared + " collide=" + buryOffCollide + " result=" + paste.result + " " + buryOffInfo);

                // Both switches on -> native reform is offered for the collision.
                reform.buryVeins = true;
                planet.physics.nearColliderLogic.ActiveCollidersInArea(candidate.Anchor, 10f);
                ActivateCursorNear(planet, candidate.Anchor);
                bool positivePrepared = PrepareAutoFoundation(bp, candidate.Anchor, out _, out _, out string positiveInfo);
                HashSet<int> grids = GetReformGridIds(paste);
                int gridCount = grids != null ? grids.Count : -1;
                Check("collision: both switches on turns vein collision into BuildingNeedReform",
                    positivePrepared && gridCount > 0 && (paste.result & EBlueprintPasteResult.BuildingNeedReform) != 0,
                    "prepared=" + positivePrepared + " grids=" + gridCount + " result=" + paste.result + " " + positiveInfo);
                int[] gridSnapshot = grids != null ? new int[grids.Count] : new int[0];
                if (grids != null) grids.CopyTo(gridSnapshot);

                paste.quickPaste = false;
                paste.MoveToNextStage();
                bool foundation = false;
                for (int i = 0; i < gridSnapshot.Length; i++)
                    if (FoundationLaid(planet, gridSnapshot[i])) { foundation = true; break; }
                Check("collision: Space lays foundation for forced cells", foundation,
                    "grids=" + gridSnapshot.Length + " result=" + paste.result);

                bool veinLive = candidate.VeinId < factory.veinCursor && factory.veinPool[candidate.VeinId].id == candidate.VeinId;
                VeinData veinAfter = veinLive ? factory.veinPool[candidate.VeinId] : default(VeinData);
                bool buried = veinLive && veinAfter.pos.magnitude < candidate.RealRadius - 49f;
                ColliderData cd = veinLive ? planet.physics.GetColliderData(veinAfter.colliderId) : default(ColliderData);
                bool colliderMoved = veinLive && cd.pos.magnitude < candidate.RealRadius - 49f;
                Check("collision: colliding vein is buried with amount and collider preserved",
                    buried && veinAfter.amount == candidate.AmountBefore && colliderMoved,
                    "beforeMag=" + candidate.VeinPosBefore.magnitude.ToString("F3") +
                    " afterMag=" + (veinLive ? veinAfter.pos.magnitude.ToString("F3") : "missing") +
                    " amount=" + (veinLive ? veinAfter.amount : -1) + "/" + candidate.AmountBefore +
                    " colliderMoved=" + colliderMoved);
                bool previewOk = paste.bpPool != null && paste.bpCursor > 0 && paste.bpPool[0].condition == EBuildCondition.Ok;
                Check("collision: building preview no longer collides after Space", previewOk,
                    "condition=" + (paste.bpPool != null && paste.bpCursor > 0 ? paste.bpPool[0].condition.ToString() : "none") +
                    " result=" + paste.result);
            }
            catch (Exception e)
            {
                Log("collision suite exception: " + e);
            }
            finally
            {
                try { paste.ResetStatesOnClose(); } catch { }
                try { SetCfg(cfgValue, cfgEntry, cfgOriginal); } catch { }
                try { reform.buryVeins = buryOriginal; } catch { }
                try { paste.quickPaste = quickOriginal; } catch { }
                if (_actionBuildActiveChanged)
                {
                    try
                    {
                        PropertyInfo active = typeof(PlayerAction_Build).GetProperty("active",
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (active != null) active.SetValue(GameMain.mainPlayer.controller.actionBuild, _actionBuildActiveOriginal, null);
                    }
                    catch { }
                    _actionBuildActiveChanged = false;
                }
            }
        }

        private AutoFoundationCandidate FindFlatVeinCollision(BlueprintData bp, PlanetData planet, PlanetFactory factory,
            BuildTool_BlueprintPaste paste, out string info)
        {
            info = "";
            float realRadius = planet.realRadius;
            int scanned = 0;
            int attempts = 0;
            // Earlier checks deliberately depressed the first few dozen veins;
            // scan untouched surface veins for a genuinely flat collision.
            for (int id = 16; id < factory.veinCursor && id < factory.veinPool.Length; id++)
            {
                VeinData vein = factory.veinPool[id];
                if (vein.id != id || vein.pos.magnitude < realRadius - 0.15f) continue;
                if (_buildingAnchor.sqrMagnitude > 1f && Dist(vein.pos, _buildingAnchor) < 60f) continue;
                bool isolated = true;
                for (int other = 1; other < factory.veinCursor && other < factory.veinPool.Length; other++)
                {
                    if (other == id || factory.veinPool[other].id != other) continue;
                    if (Dist(vein.pos, factory.veinPool[other].pos) < 6f) { isolated = false; break; }
                }
                if (!isolated) continue;
                scanned++;
                if (scanned > 120) break;
                for (int pass = 0; pass < 2; pass++)
                {
                    if (pass == 1)
                    {
                        if (scanned > 40) break;
                        RaiseVein(planet, factory, id, 0.6f);
                        vein = factory.veinPool[id];
                    }
                    Vector3 normal = vein.pos.normalized;
                    Vector3 tangent = Vector3.Cross(normal, Vector3.up);
                    if (tangent.sqrMagnitude < 0.01f) tangent = Vector3.Cross(normal, Vector3.forward);
                    tangent.Normalize();
                    Vector3[] anchors = { vein.pos, vein.pos + tangent * 0.4f, vein.pos - tangent * 0.4f };
                    foreach (Vector3 anchor in anchors)
                    {
                        planet.physics.nearColliderLogic.ActiveCollidersInArea(anchor, 10f);
                        ActivateCursorNear(planet, anchor);
                        bool prepared = PrepareAutoFoundation(bp, anchor, out _, out _, out string prep);
                    if (attempts++ < 30)
                    {
                        BuildPreview firstPreview = paste.bpPool != null && paste.bpCursor > 0 ? paste.bpPool[0] : null;
                        var probeCols = new Collider[32];
                        var actionBuild = GameMain.mainPlayer.controller.actionBuild;
                        paste.ActiveColliders(actionBuild.model);
                        int probeCount = Physics.OverlapSphereNonAlloc(vein.pos, 2f, probeCols, ~0, QueryTriggerInteraction.Collide);
                        string hits = "";
                        for (int pi = 0; pi < probeCount; pi++)
                        {
                            if (planet.physics.GetColliderData(probeCols[pi], out ColliderData pcd))
                                hits += pcd.objType + ":" + pcd.objId + "L" + probeCols[pi].gameObject.layer + "@" + pcd.pos.magnitude.ToString("F2") + " ";
                        }
                        paste.DeactiveColliders(actionBuild.model);
                        string bcInfo = "none";
                        if (firstPreview != null && firstPreview.desc.buildColliders != null && firstPreview.desc.buildColliders.Length > 0)
                        {
                            ColliderData bc = firstPreview.desc.buildColliders[0];
                            Vector3 bpos = firstPreview.lpos + firstPreview.lrot * bc.pos;
                            bcInfo = "p=" + bpos.magnitude.ToString("F2") + " e=" + bc.ext.ToString("F2");
                        }
                        Log("collision scan: vein=" + id + " anchorD=" + Dist(anchor, vein.pos).ToString("F3") +
                            " lposD=" + (firstPreview != null ? Dist(firstPreview.lpos, vein.pos).ToString("F3") : "none") +
                            " item=" + (firstPreview != null ? firstPreview.item.ID.ToString() : "none") +
                            " model=" + (firstPreview != null ? firstPreview.desc.modelIndex.ToString() : "none") +
                            " cond=" + (firstPreview != null ? firstPreview.condition.ToString() : "none") +
                            " hasCol=" + (firstPreview != null ? firstPreview.desc.hasBuildCollider.ToString() : "none") +
                            " cols=" + (firstPreview != null && firstPreview.desc.buildColliders != null ? firstPreview.desc.buildColliders.Length : -1) +
                            " bc=" + bcInfo + " nearHits=[" + hits.Trim() + "]" +
                            " result=" + paste.result + " " + prep);
                    }
                        bool collide = paste.bpPool != null && paste.bpCursor > 0 && paste.bpPool[0].condition == EBuildCondition.Collide;
                        bool noReform = (paste.result & EBlueprintPasteResult.BuildingNeedReform) == 0;
                        if (!prepared && collide && noReform)
                        {
                            info = "prep=" + prep;
                            return new AutoFoundationCandidate
                            {
                                VeinId = id, Anchor = anchor, VeinPosBefore = vein.pos, AmountBefore = vein.amount,
                                ColliderPosBefore = planet.physics.GetColliderData(vein.colliderId).pos,
                                RealRadius = realRadius, Segment = paste.segment
                            };
                        }
                    }
                }
            }
            info = "scanned=" + scanned;
            try { paste.ResetStatesOnClose(); } catch { }
            return null;
        }

        private void ActivateCursorNear(PlanetData planet, Vector3 target)
        {
            if (GameMain.mainPlayer != null && GameMain.mainPlayer.controller != null)
            {
                GameMain.mainPlayer.controller.cmd.target = target;
                PlayerAction_Build actionBuild = GameMain.mainPlayer.controller.actionBuild;
                if (actionBuild != null && !actionBuild.active)
                {
                    _actionBuildActiveOriginal = actionBuild.active;
                    _actionBuildActiveChanged = true;
                    PropertyInfo active = typeof(PlayerAction_Build).GetProperty("active",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (active != null && active.CanWrite) active.SetValue(actionBuild, true, null);
                }
            }
            planet.physics.UpdateCollidersForCursor();
            planet.physics.RefreshColliders();
        }

        private void RaiseVein(PlanetData planet, PlanetFactory factory, int veinId, float amount)
        {
            ref VeinData vein = ref factory.veinPool[veinId];
            Vector3 next = vein.pos.normalized * (vein.pos.magnitude + amount);
            vein.pos = next;
            planet.physics.GetColliderDataRef(vein.colliderId).pos = next.normalized * (next.magnitude + 0.4f);
            if (vein.modelId > 0)
                GameMain.gpuiManager.AlterModel(vein.modelIndex, vein.modelId, veinId, next,
                    Maths.SphericalRotation(next, UnityEngine.Random.value * 360f), setBuffer: false);
            planet.physics.SetPlanetPhysicsColliderDirty();
            Log("collision fixture: raised vein " + veinId + " by " + amount.ToString("F2") + "m");
        }

        private static BlueprintData CreateSingleBuildingBlueprint(BlueprintData source)
        {
            if (source == null || source.buildings == null || source.buildings.Length == 0 ||
                source.areas == null || source.areas.Length == 0) return null;
            BlueprintData single = BlueprintData.CreateNew();
            BlueprintBuilding building = source.buildings[0];
            for (int i = 0; i < source.buildings.Length; i++)
            {
                if (source.buildings[i] != null && source.buildings[i].itemId > 2019)
                {
                    building = source.buildings[i];
                    break;
                }
            }
            building.index = 0;
            building.areaIndex = 0;
            building.localOffset_x = 0f;
            building.localOffset_y = 0f;
            building.localOffset_z = 0f;
            building.localOffset_x2 = 0f;
            building.localOffset_y2 = 0f;
            building.localOffset_z2 = 0f;
            building.outputObj = null;
            building.inputObj = null;
            building.tempOutputObjIdx = -1;
            building.tempInputObjIdx = -1;
            BlueprintArea area = source.areas[0];
            area.index = 0;
            area.parentIndex = -1;
            area.width = 1;
            area.height = 1;
            area.anchorLocalOffsetX = 0;
            area.anchorLocalOffsetY = 0;
            single.buildings = new[] { building };
            single.areas = new[] { area };
            single.primaryAreaIdx = 0;
            single.dragBoxSize_x = 1;
            single.dragBoxSize_y = 1;
            single.reformData = new BPReformData();
            return single;
        }

        private static void SetCfg(PropertyInfo value, object entry, bool enabled)
        {
            if (value != null && entry != null) value.SetValue(entry, enabled, null);
        }

        private static string CandidateInfo(AutoFoundationCandidate c)
        {
            return "vein=" + c.VeinId + " anchor=" + c.Anchor.ToString("F2") + " grid=" + c.GridCount +
                " levelBefore=" + c.LevelBefore + " simLevel=" + c.SimLevelBefore +
                " underGrid=" + c.UnderGrid + " mag=" + c.VeinPosBefore.magnitude.ToString("F3") +
                " witness=" + c.OutsideVeinId;
        }

        private static bool FoundationLaid(PlanetData planet, int gridId)
        {
            if (planet == null || planet.factory == null || planet.factory.platformSystem == null) return false;
            PlatformSystem platform = planet.factory.platformSystem;
            int index = platform.GetReformIndex(gridId >> 16, gridId & 0xFFFF);
            return index >= 0 && platform.GetReformType(index) != 0;
        }

        private Dictionary<int, int> GetTmpModLevels(BuildTool_BlueprintPaste paste)
        {
            FieldInfo field = typeof(BuildTool_BlueprintPaste).GetField("tmpModLevel", BindingFlags.Instance | BindingFlags.NonPublic);
            return field != null ? field.GetValue(paste) as Dictionary<int, int> : null;
        }

        /// <summary>Reproduce the native auto-foundation tmpModLevel without applying it.</summary>
        private Dictionary<int, int> SimulateAutoFoundationLevels(BuildTool_BlueprintPaste paste, PlanetData planet)
        {
            var result = new Dictionary<int, int>();
            HashSet<int> gridIds = GetReformGridIds(paste);
            if (gridIds == null || gridIds.Count == 0 || planet == null || planet.data == null) return result;
            float coef = gridIds.Count < 100 ? 1f : (gridIds.Count >= 1000 ? 0.3f : 0.6f);
            MethodInfo getLatLon = AccessTools.Method(typeof(BuildTool_BlueprintPaste), "GetLatAndLngRadByGridId");
            MethodInfo tryCompute = AccessTools.Method(typeof(BuildTool_BlueprintPaste), "TryComputeFlattenTerrainReform");
            if (getLatLon == null || tryCompute == null) return result;
            foreach (int gridId in gridIds)
            {
                object[] ll = { gridId, 0f, 0f };
                getLatLon.Invoke(paste, ll);
                var test = new Dictionary<int, int>();
                object[] args = { (float)ll[1], (float)ll[2], 0, 0, test, false, coef };
                tryCompute.Invoke(paste, args);
                if (!(bool)args[5]) continue;
                foreach (KeyValuePair<int, int> pair in test) result[pair.Key] = pair.Value;
            }
            return result;
        }

        private HashSet<int> GetReformGridIds(BuildTool_BlueprintPaste paste)
        {
            FieldInfo field = typeof(BuildTool_BlueprintPaste).GetField("reformGridIds", BindingFlags.Instance | BindingFlags.NonPublic);
            return field != null ? field.GetValue(paste) as HashSet<int> : null;
        }

        private bool PrepareAutoFoundation(BlueprintData bp, Vector3 anchor, out bool prestage, out bool valid, out string info)
        {
            BuildTool_BlueprintPaste paste = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            Type utils = ModType(ModAssembly(), "BlueprintTweaks.FactoryUndo.UndoUtils");
            prestage = false; valid = false; info = "";
            try
            {
                paste.ResetStatesOnClose();
                HashSet<int> oldGrids = GetReformGridIds(paste);
                if (oldGrids != null) oldGrids.Clear();
                Dictionary<int, int> oldLevels = GetTmpModLevels(paste);
                if (oldLevels != null) oldLevels.Clear();
                paste.result = EBlueprintPasteResult.None;
                paste.hasPastedReform = false;
                paste.skipAutoReform = false;
                paste.useReforms = true;
                paste.reformPartialPaste = false;
                paste.reformFillOnly = false;
                paste.autoBuryBase = false;
                StaticCall(utils, "InitTool", paste);
                MethodInfo open = AccessTools.Method(typeof(BuildTool_BlueprintPaste), "_OnOpen");
                if (open == null) { info = "_OnOpen missing"; return false; }
                open.Invoke(paste, null);
                paste.yaw = 0f;
                Array.Clear(paste.dotsSnapped, 0, paste.dotsSnapped.Length);
                paste.dotsSnapped[0] = anchor;
                paste.dotsCursor = 1;
                paste.blueprint = bp;
                paste.cursorValid = true;
                paste.GenerateBlueprintGratBoxes();
                paste.DeterminePreviewsPrestage(true);
                prestage = paste.CheckBuildConditionsPrestage();
                if (!prestage) { PasteConditions(paste, out info); return false; }
                PlayerAction_Build ab = GameMain.mainPlayer.controller.actionBuild;
                paste.ActiveColliders(ab.model);
                valid = paste.CheckBuildConditions();
                paste.DeterminePreviews();
                paste.DeactiveColliders(ab.model);
                MethodInfo calculate = AccessTools.Method(typeof(BuildTool_BlueprintPaste), "CalculateReformData");
                calculate.Invoke(paste, null);
                PasteConditions(paste, out info);
                info += " result=" + paste.result + " grids=" + (GetReformGridIds(paste)?.Count ?? -1);
                return (paste.result & EBlueprintPasteResult.BuildingNeedReform) != 0;
            }
            catch (Exception e)
            {
                info = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        private List<AutoFoundationCandidate> FindAutoFoundationCandidates(BlueprintData bp, int max)
        {
            var result = new List<AutoFoundationCandidate>();
            PlanetData planet = GameMain.localPlanet;
            PlanetFactory factory = planet.factory;
            BuildTool_BlueprintPaste paste = GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            int segment = paste.segment;
            int latitudeCount = PlanetGrid.DetermineLongitudeSegmentCount(0, segment) * 5 / 2;
            Type mapType = ModType(ModAssembly(), "BlueprintPlus.Features.AutoFoundationGridMap");
            MethodInfo map = mapType.GetMethod("IsUnderAnyGrid", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Func<int, int> longitudeCount = lat => PlanetGrid.DetermineLongitudeSegmentCount(lat, segment);
            float realRadius = planet.realRadius;
            int scanned = 0;
            int needReform = 0, underCount = 0, levelLow = 0;
            int attempts = 0;
            for (int id = 1; id < factory.veinCursor && id < factory.veinPool.Length && result.Count < max; id++)
            {
                VeinData vein = factory.veinPool[id];
                if (vein.id != id || vein.pos.magnitude < realRadius - 45f) continue;
                if (_buildingAnchor.sqrMagnitude > 1f && Dist(vein.pos, _buildingAnchor) < 45f) continue;
                scanned++;
                if (scanned > 80) break;
                for (int phase = 0; phase < 2 && result.Count < max; phase++)
                {
                    if (phase == 1)
                    {
                        if (scanned > 40) break;
                        if (!DepressTerrainAndVein(planet, factory, id, vein.pos, 250, 3f)) break;
                        vein = factory.veinPool[id];
                    }
                    Vector3 normal = vein.pos.normalized;
                    Vector3 tangent = Vector3.Cross(normal, Vector3.up);
                    if (tangent.sqrMagnitude < 0.01f) tangent = Vector3.Cross(normal, Vector3.forward);
                    tangent.Normalize();
                    Vector3 bitangent = Vector3.Cross(normal, tangent).normalized;
                    Vector3[] anchors =
                    {
                        vein.pos,
                        vein.pos + tangent * 0.8f, vein.pos - tangent * 0.8f,
                        vein.pos + bitangent * 0.8f, vein.pos - bitangent * 0.8f,
                        vein.pos + tangent * 1.6f, vein.pos - tangent * 1.6f,
                        vein.pos + bitangent * 1.6f, vein.pos - bitangent * 1.6f,
                    };
                    foreach (Vector3 anchor in anchors)
                    {
                        bool prepared = PrepareAutoFoundation(bp, anchor, out bool prestage, out bool valid, out string info);
                        if (attempts++ < 12)
                            Log("auto-foundation attempt: vein=" + id + " phase=" + phase + " prestage=" + prestage +
                                " valid=" + valid + " info=" + info);
                        if (!prepared) continue;
                        needReform++;
                        HashSet<int> gridIds = GetReformGridIds(paste);
                        Dictionary<int, int> levels = GetTmpModLevels(paste);
                        if (gridIds == null || gridIds.Count == 0 || levels == null) continue;
                        Dictionary<int, int> simLevels = SimulateAutoFoundationLevels(paste, planet);
                        if (simLevels.Count == 0) continue;
                        for (int other = 1; other < factory.veinCursor && other < factory.veinPool.Length; other++)
                        {
                            VeinData target = factory.veinPool[other];
                            if (target.id != other || target.pos.magnitude < realRadius - 45f) continue;
                            int targetKey = planet.data.QueryIndex(target.pos);
                            if (!simLevels.TryGetValue(targetKey, out int simLevel) || simLevel < 1 || simLevel >= 3) continue;
                            bool under = (bool)map.Invoke(null, new object[] { target.pos, gridIds, segment, latitudeCount, longitudeCount });
                            if (under) underCount++;
                            levelLow++;
                            bool tooClose = false;
                            for (int c = 0; c < result.Count; c++)
                            {
                                if (Dist(factory.veinPool[result[c].VeinId].pos, target.pos) < 30f) { tooClose = true; break; }
                            }
                            if (tooClose) continue;

                            var candidate = new AutoFoundationCandidate
                            {
                                VeinId = other, Anchor = anchor, GridId = FirstGridId(gridIds), GridCount = gridIds.Count,
                                LevelBefore = levels.TryGetValue(targetKey, out int nativeLevel) ? nativeLevel : -1,
                                SimLevelBefore = simLevel, UnderGrid = under, VeinPosBefore = target.pos, AmountBefore = target.amount,
                                ColliderPosBefore = planet.physics.GetColliderData(target.colliderId).pos,
                                RealRadius = realRadius, Segment = segment
                            };
                            for (int witness = 1; witness < factory.veinCursor && witness < factory.veinPool.Length; witness++)
                            {
                                VeinData w = factory.veinPool[witness];
                                if (w.id != witness || w.pos.magnitude < realRadius - 45f || Dist(w.pos, target.pos) < 25f) continue;
                                if (simLevels.ContainsKey(planet.data.QueryIndex(w.pos))) continue;
                                bool wUnder = (bool)map.Invoke(null, new object[] { w.pos, gridIds, segment, latitudeCount, longitudeCount });
                                if (wUnder) continue;
                                candidate.OutsideVeinId = witness;
                                candidate.OutsideAmountBefore = w.amount;
                                candidate.OutsidePosBefore = w.pos;
                                break;
                            }
                            Log("auto-foundation candidate: " + CandidateInfo(candidate) + " underGrid=" + under + " prep=" + info);
                            result.Add(candidate);
                            break;
                        }
                        if (result.Count >= max) break;
                    }
                    if (result.Count >= max) break;
                }
            }
            try { paste.ResetStatesOnClose(); } catch { }
            Log("auto-foundation scan: veins=" + factory.veinCursor + " scannedSurface=" + scanned +
                " needReform=" + needReform + " underGrid=" + underCount + " levelLow=" + levelLow + " candidates=" + result.Count);
            return result;
        }

        private bool DepressTerrainAndVein(PlanetData planet, PlanetFactory factory, int veinId,
            Vector3 center, int amount, float radius)
        {
            if (planet == null || planet.data == null || factory == null) return false;
            PlanetRawData data = planet.data;
            float r2 = radius * radius;
            float realRadius = planet.realRadius;
            int changed = 0;
            int length = Math.Min(data.dataLength, data.heightData.Length);
            for (int i = 0; i < length && i < data.vertices.Length; i++)
            {
                if ((data.vertices[i] * realRadius - center).sqrMagnitude > r2) continue;
                if (data.heightData[i] <= amount + 100) continue;
                data.heightData[i] = (ushort)(data.heightData[i] - amount);
                changed++;
            }
            if (changed == 0) return false;
            for (int d = 0; d < planet.dirtyFlags.Length; d++) planet.dirtyFlags[d] = true;
            planet.UpdateDirtyMeshes();
            planet.physics.RefreshColliders();
            Physics.SyncTransforms();
            factory.RenderLocalPlanetHeightmap();
            ref VeinData vein = ref factory.veinPool[veinId];
            Vector3 old = vein.pos;
            Vector3 next = old.normalized * (old.magnitude - amount * 0.01f);
            vein.pos = next;
            planet.physics.GetColliderDataRef(vein.colliderId).pos = next.normalized * (next.magnitude + 0.4f);
            if (vein.modelId > 0)
                GameMain.gpuiManager.AlterModel(vein.modelIndex, vein.modelId, veinId, next,
                    Maths.SphericalRotation(next, UnityEngine.Random.value * 360f), setBuffer: false);
            planet.physics.SetPlanetPhysicsColliderDirty();
            bool hit = Physics.Raycast(next.normalized * (realRadius + 5f), -next.normalized, out RaycastHit hitInfo,
                20f, 8704, QueryTriggerInteraction.Collide);
            Log("auto-foundation fixture: depressed " + changed + " terrain cells and vein " + veinId +
                " by " + (amount * 0.01f).ToString("F2") + "m; probeRaycast=" + hit +
                " hitMag=" + (hit ? hitInfo.point.magnitude.ToString("F3") : "-") +
                " radius=" + realRadius.ToString("F3"));
            return true;
        }

        private static int FirstGridId(HashSet<int> gridIds)
        {
            foreach (int id in gridIds) return id;
            return -1;
        }

    }
}
