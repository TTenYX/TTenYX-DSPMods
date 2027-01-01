using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.HotkeyFallbackProbe
{
    public sealed partial class HotkeyFallbackProbePlugin
    {
        private int _fixtureEntityId;
        private readonly List<int> _fixturePreIds = new List<int>();
        private readonly int[] _fixtureProtoIds = new int[4]; // entity, white, green, ruin
        private BlueprintData _sampleBlueprint;

        private IEnumerator RunSelectAllSuite()
        {
            PlanetFactory factory = GameMain.localPlanet.factory;
            PlayerAction_Build action = GameMain.mainPlayer.controller.actionBuild;
            BuildTool_BlueprintCopy copy = action.blueprintCopyTool;
            HashSet<int> usedProtos = new HashSet<int>();
            int protoE = PickItemProto(2101, usedProtos); usedProtos.Add(protoE);
            int protoW = PickItemProto(2201, usedProtos); usedProtos.Add(protoW);
            int protoG = PickItemProto(2202, usedProtos); usedProtos.Add(protoG);
            int protoR = PickItemProto(2203, usedProtos); usedProtos.Add(protoR);
            _fixtureProtoIds[0] = protoE; _fixtureProtoIds[1] = protoW; _fixtureProtoIds[2] = protoG; _fixtureProtoIds[3] = protoR;

            UIMessageBox.CloseAllMessage();
            if (GameMain.isPaused) GameMain.Resume();
            VFInput.inputing = false;
            VFInput.inFullscreenGUI = false;
            VFInput.inCombatScreenGUI = false;
            VFInput.inScreenshotMode = false;
            VFInput.onGUI = false;

            bool fixtureOk = false;
            string fixtureDetail = "";
            try
            {
                Vector3 up = GameMain.mainPlayer.position.normalized;
                Vector3 center = GameMain.mainPlayer.position;
                if (Physics.Raycast(center + up * 40f, -up, out RaycastHit hit, 120f)) center = hit.point;
                Vector3 t1 = Vector3.ProjectOnPlane(Vector3.right, up);
                if (t1.sqrMagnitude < 1e-4f) t1 = Vector3.ProjectOnPlane(Vector3.forward, up);
                t1.Normalize();
                Vector3 t2 = Vector3.Cross(up, t1).normalized;
                Vector3[] offsets =
                {
                    center + t1 * -16f,
                    center + t1 * -2f + t2 * 2f,
                    center + t1 * 12f + t2 * 2f,
                    center + t1 * 26f,
                };

                EntityData ed = new EntityData
                {
                    protoId = (short)protoE,
                    pos = offsets[0],
                    rot = Maths.SphericalRotation(offsets[0], 0f),
                    tilt = 0f,
                };
                _fixtureEntityId = factory.AddEntityDataWithComponents(ed, 0);
                int[] itemReq = { 1, 0, 1 };
                bool[] ruin = { false, false, true };
                for (int k = 0; k < 3; k++)
                {
                    Vector3 p = offsets[k + 1];
                    Quaternion rot = Maths.SphericalRotation(p, 0f);
                    ItemProto ip = LDB.items.Select(k == 0 ? protoW : k == 1 ? protoG : protoR);
                    PrebuildData pd = new PrebuildData
                    {
                        protoId = (short)ip.ID,
                        modelIndex = (short)ip.prefabDesc.modelIndex,
                        pos = p,
                        pos2 = p,
                        rot = rot,
                        rot2 = rot,
                        tilt = 0f,
                        itemRequired = itemReq[k],
                        isDestroyed = ruin[k],
                        recipeId = 0,
                        filterId = 0,
                        paramCount = 0,
                    };
                    pd.InitParametersArray(0);
                    int pid = factory.AddPrebuildDataWithComponents(pd);
                    if (pid > 0) _fixturePreIds.Add(pid);
                }

                fixtureOk = _fixtureEntityId > 0 && factory.entityPool[_fixtureEntityId].id == _fixtureEntityId &&
                    _fixturePreIds.Count == 3 &&
                    factory.prebuildPool[_fixturePreIds[0]].id == _fixturePreIds[0] && factory.prebuildPool[_fixturePreIds[0]].itemRequired > 0 &&
                    factory.prebuildPool[_fixturePreIds[1]].id == _fixturePreIds[1] && factory.prebuildPool[_fixturePreIds[1]].itemRequired == 0 &&
                    factory.prebuildPool[_fixturePreIds[2]].id == _fixturePreIds[2] && factory.prebuildPool[_fixturePreIds[2]].isDestroyed;
                fixtureDetail = $"ent={_fixtureEntityId} preIds=[{string.Join(",", _fixturePreIds)}] protos=[{string.Join(",", _fixtureProtoIds)}]";
                Check("select-all fixture created 1 built entity, 1 white prebuild, 1 green prebuild and 1 ruin prebuild",
                    fixtureOk, fixtureDetail);

                buildModeEnter(action, copy);
                yield return 4;

                ExpectedCounts(factory, out int expBuilt, out int expPre);
                int[] mapBeforePre = _fixturePreIds.ToArray();

                // 1) IncludeUnbuilt = true (default): via real local Alt+A on local-fallback scenarios
                SetConfigBool("BlueprintSelectAll", true);
                SetConfigBool("BlueprintSelectAllIncludeUnbuilt", true);
                SetConfigBool("DecorationBlueprint", true);
                yield return 2;
                ResetCopySelection(copy);
                TriggerSelectAllForScenario();
                int selCountOn = copy.selectedObjIds.Count;
                bool onHasAllNeg = mapBeforePre.All(pid => copy.selectedObjIds.Contains(-pid));
                bool onHasEntity = copy.selectedObjIds.Contains(_fixtureEntityId);
                int negCountOn = copy.selectedObjIds.Count(v => v < 0);
                BlueprintData clipOn = action.blueprintClipboard;
                bool clipOnOk = clipOn != null && clipOn.buildings != null && clipOn.buildings.Length > 0;
                _sampleBlueprint = clipOn != null ? clipOn.Clone() : null;
                Check("SelectAll with include-unbuilt ON selects built, white, green and ruin prebuilds",
                    selCountOn == expBuilt + expPre && onHasAllNeg && onHasEntity && negCountOn == expPre && clipOnOk,
                    $"sel={selCountOn} exp={expBuilt}+{expPre} neg={negCountOn} hasAllNeg={onHasAllNeg} hasEnt={onHasEntity} clip={clipOn?.buildings?.Length ?? -1}");

                // 2) IncludeUnbuilt = false -> ONLY built entities, zero negative prebuild IDs
                SetConfigBool("BlueprintSelectAllIncludeUnbuilt", false);
                yield return 2;
                ResetCopySelection(copy);
                TriggerSelectAllForScenario();
                int selCountOff = copy.selectedObjIds.Count;
                bool offOnlyPositive = copy.selectedObjIds.All(v => v > 0);
                bool offHasEntity = copy.selectedObjIds.Contains(_fixtureEntityId);
                bool offNoFixturePre = mapBeforePre.All(pid => !copy.selectedObjIds.Contains(-pid));
                Check("SelectAll with include-unbuilt OFF selects only built entities and zero prebuilds",
                    selCountOff == expBuilt && offOnlyPositive && offHasEntity && offNoFixturePre,
                    $"sel={selCountOff} expBuilt={expBuilt} allPos={offOnlyPositive} hasEnt={offHasEntity} hasEntCountPos={copy.selectedObjIds.Count(v => v > 0)}");

                // 3) Master switch off -> local Trigger does nothing
                SetConfigBool("BlueprintSelectAllIncludeUnbuilt", true);
                SetConfigBool("BlueprintSelectAll", false);
                yield return 2;
                ResetCopySelection(copy);
                StaticCall(_selectAllType, "Trigger");
                Check("master BlueprintSelectAll=false disables select-all entry", copy.selectedObjIds.Count == 0,
                    "count=" + copy.selectedObjIds.Count);
                SetConfigBool("BlueprintSelectAll", true);

                // 4) UXA bridge matrix (when UXA present)
                if (HasUxa)
                {
                    Check("UXAssist optional bridge patch is installed", UxaBridgeInstalled(out string bridgeDetail), bridgeDetail);

                    SetConfigBool("BlueprintSelectAll", true);
                    SetConfigBool("DecorationBlueprint", true);
                    SetConfigBool("BlueprintSelectAllIncludeUnbuilt", true);
                    yield return 2;
                    ResetCopySelection(copy);
                    int logBeforeUxa = _logCapture.CountMessage("source=UXAssist action");
                    InvokeUxaSelectAll();
                    int bridgeHitsOn = _logCapture.CountMessage("source=UXAssist action") - logBeforeUxa;
                    Check("UXA bridge with include-unbuilt ON intercepts and includes all prebuilds",
                        bridgeHitsOn == 1 && copy.selectedObjIds.Count == expBuilt + expPre &&
                        mapBeforePre.All(pid => copy.selectedObjIds.Contains(-pid)),
                        $"bridgeHits={bridgeHitsOn} sel={copy.selectedObjIds.Count} exp={expBuilt + expPre}");

                    SetConfigBool("BlueprintSelectAllIncludeUnbuilt", false);
                    yield return 2;
                    ResetCopySelection(copy);
                    int logBeforeUxa2 = _logCapture.CountMessage("source=UXAssist action");
                    InvokeUxaSelectAll();
                    int bridgeHitsOff = _logCapture.CountMessage("source=UXAssist action") - logBeforeUxa2;
                    Check("UXA bridge with include-unbuilt OFF intercepts and selects only built entities",
                        bridgeHitsOff == 1 && copy.selectedObjIds.Count == expBuilt &&
                        copy.selectedObjIds.All(v => v > 0) && copy.selectedObjIds.Contains(_fixtureEntityId),
                        $"bridgeHits={bridgeHitsOff} sel={copy.selectedObjIds.Count} expBuilt={expBuilt}");

                    SetConfigBool("BlueprintSelectAll", false);
                    yield return 2;
                    ResetCopySelection(copy);
                    int logBeforeUxa3 = _logCapture.CountMessage("source=UXAssist action");
                    InvokeUxaSelectAll();
                    int bridgeHitsDisabled = _logCapture.CountMessage("source=UXAssist action") - logBeforeUxa3;
                    Check("UXA bridge yields to native UXA unchanged when BlueprintSelectAll is off",
                        bridgeHitsDisabled == 0, "bpToolOptBridgeCalls=" + bridgeHitsDisabled);
                    SetConfigBool("BlueprintSelectAll", true);
                }
            }
            finally
            {
                try
                {
                    CloseWindowsAndModes();
                    CleanupSelectAllFixture();
                }
                catch (Exception e) { Log("select-all fixture cleanup error: " + e); }
            }

            bool allGone = true;
            if (_fixtureEntityId > 0 && _fixtureEntityId < factory.entityPool.Length && factory.entityPool[_fixtureEntityId].id == _fixtureEntityId) allGone = false;
            foreach (int pid in _fixturePreIds)
                if (pid > 0 && pid < factory.prebuildPool.Length && factory.prebuildPool[pid].id == pid) allGone = false;
            Check("select-all fixture cleanup removed every temporary entity and prebuild from pools", allGone);
            yield return 2;
        }

        private void buildModeEnter(PlayerAction_Build action, BuildTool_BlueprintCopy copy)
        {
            action.blueprintMode = EBlueprintMode.Copy;
            if (!copy.active) copy._Open();
            copy.DetermineSegment();
            copy.currSelectMethod = BuildTool_BlueprintCopy.SelectMethod.None;
            if (GameMain.isPaused) GameMain.Resume();
        }

        private static void ResetCopySelection(BuildTool_BlueprintCopy copy)
        {
            copy.ClearSelection();
            copy.ClearPreSelection();
            copy.RefreshBlueprintData();
            copy.DeterminePreviews();
        }

        private void TriggerSelectAllForScenario()
        {
            if (IsNoDspCore) FireLocalTickOnce(KeyCode.A, false, false, true);
            else StaticCall(_selectAllType, "Trigger");
        }

        private static void ExpectedCounts(PlanetFactory factory, out int built, out int pre)
        {
            built = 0; pre = 0;
            var ep = factory.entityPool;
            if (ep != null)
                for (int i = 1, c = Math.Min(factory.entityCursor, ep.Length); i < c; i++)
                    if (ep[i].id == i) built++;
            var pp = factory.prebuildPool;
            if (pp != null)
                for (int i = 1, c = Math.Min(factory.prebuildCursor, pp.Length); i < c; i++)
                    if (pp[i].id == i) pre++;
        }

        private static int PickItemProto(int preferredId, HashSet<int> used)
        {
            ItemProto p = LDB.items.Select(preferredId);
            if (IsGoodFixtureItem(p, used)) return p.ID;
            foreach (ItemProto cand in LDB.items.dataArray)
                if (IsGoodFixtureItem(cand, used)) return cand.ID;
            throw new Exception("no valid entity ItemProto for fixture");
        }

        private static bool IsGoodFixtureItem(ItemProto p, HashSet<int> used)
        {
            return p != null && !used.Contains(p.ID) && p.IsEntity && p.prefabDesc != null &&
                !p.prefabDesc.isBelt && !p.prefabDesc.isInserter;
        }

        private bool UxaBridgeInstalled(out string detail)
        {
            detail = "";
            Assembly uxaAsm = FindAssembly("UXAssist");
            if (uxaAsm == null) { detail = "UXAssist assembly missing"; return false; }
            Type ff = uxaAsm.GetType("UXAssist.Functions.FactoryFunctions", false);
            MethodInfo m = ff?.GetMethod("SelectAllBuildingsInBlueprintCopy", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (m == null) { detail = "UXA SelectAll method missing"; return false; }
            var info = Harmony.GetPatchInfo(m);
            int prefixes = info?.Prefixes?.Count() ?? 0;
            detail = "prefixes=" + prefixes;
            return prefixes >= 1;
        }

        private void InvokeUxaSelectAll()
        {
            Assembly uxaAsm = FindAssembly("UXAssist");
            Type ff = uxaAsm.GetType("UXAssist.Functions.FactoryFunctions", true);
            StaticCall(ff, "SelectAllBuildingsInBlueprintCopy");
        }

        private void CleanupSelectAllFixture()
        {
            if (GameMain.localPlanet == null || GameMain.localPlanet.factory == null) return;
            PlanetFactory factory = GameMain.localPlanet.factory;
            foreach (int pid in _fixturePreIds.ToArray())
            {
                try
                {
                    if (pid > 0 && pid < factory.prebuildPool.Length && factory.prebuildPool[pid].id == pid)
                        factory.RemovePrebuildWithComponents(pid);
                }
                catch { }
            }
            _fixturePreIds.Clear();
            if (_fixtureEntityId > 0 && _fixtureEntityId < factory.entityPool.Length && factory.entityPool[_fixtureEntityId].id == _fixtureEntityId)
            {
                try { factory.RemoveEntityWithComponents(_fixtureEntityId, false); } catch { }
            }
            _fixtureEntityId = 0;
        }
    }
}
