using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BlueprintPlus.Config;

namespace BlueprintPlus.Decoration
{
    /// <summary>
    /// All Harmony patches of the decoration feature. No attribute patches: every
    /// target is registered manually on the feature's own Harmony instance so it can
    /// be installed/uninstalled independently of the rest of BlueprintPlus.
    /// Every handler is fail-soft (try/catch, log once) and every behaviour-changing
    /// handler checks DecorationGate.Active before touching selection, previews or
    /// the world.
    /// </summary>
    internal static class DecorationPatches
    {
        private static int _installed;
        private static int _failed;
        private static bool _addInstReverseReady;
        private static FieldInfo _scalePoolField;
        private static FieldInfo _scaleBufferField;
        private static bool _scaleFieldsLookedUp;
        private static HashSet<int> _hiddenRendererModels;
        private static BuildTool_BlueprintPaste _pendingPasteTool;
        private static List<int> _pendingPasteEntries = new List<int>();

        internal static int InstalledCount => _installed;

        // ------------------------------------------------------------------
        // Registration
        // ------------------------------------------------------------------

        internal static void Install(Harmony harmony)
        {
            if (harmony == null) throw new ArgumentNullException("harmony");
            _installed = 0;
            _failed = 0;

            // --- copy tool ---
            Patch(harmony, AccessTools.Method(typeof(BuildTool_BlueprintCopy), "ClearPreSelection"), prefix: nameof(BeforeClearPreSelection));
            Patch(harmony, AccessTools.Method(typeof(BuildTool_BlueprintCopy), "ClearSelection"), postfix: nameof(AfterClearSelection));
            Patch(harmony, AccessTools.Method(typeof(BuildTool_BlueprintCopy), "RefreshBlueprintData"), prefix: nameof(BeforeRefreshBlueprintData));
            Patch(harmony, AccessTools.Method(typeof(BuildTool_BlueprintCopy), "Operating"), postfix: nameof(AfterOperating));
            Patch(harmony, AccessTools.Method(typeof(BlueprintUtils), "GetBoundingRange"), postfix: nameof(AfterGetBoundingRange));
            Patch(harmony, AccessTools.Method(typeof(BuildTool_BlueprintCopy), "GenerateGratBox"), prefix: nameof(BeforeGenerateGratBox));
            Patch(harmony, AccessTools.Method(typeof(BuildTool_BlueprintCopy), "GenerateBlueprintData"), prefix: nameof(BeforeGenerateBlueprintData), postfix: nameof(AfterGenerateBlueprintData));
            Patch(harmony, AccessTools.Method(typeof(BuildTool_BlueprintCopy), "DeterminePreviews"), postfix: nameof(AfterDeterminePreviews));
            Patch(harmony, AccessTools.Method(typeof(BuildTool_BlueprintCopy), "_OnOpen"), prefix: nameof(BeforeBlueprintCopyOpenOrClose));
            Patch(harmony, AccessTools.Method(typeof(BuildTool_BlueprintCopy), "_OnClose"), prefix: nameof(BeforeBlueprintCopyOpenOrClose));

            // --- stock F1/F2 dismantle: decorations and vegetation too ---
            Patch(harmony, AccessTools.Method(typeof(BuildTool_Dismantle), "DeterminePreviews"), postfix: nameof(AfterDismantleDeterminePreviews));
            Patch(harmony, AccessTools.Method(typeof(BuildTool_Dismantle), "DismantleAction"), postfix: nameof(AfterDismantleAction));

            // --- blueprint paste ---
            Patch(harmony, AccessTools.Method(typeof(BlueprintUtils), "InitBuildPreviewByBPData"), postfix: nameof(AfterInitBuildPreviewByBPData));
            Patch(harmony, AccessTools.Method(typeof(BuildPreviewModel), "SetCollider"), prefix: nameof(BeforeSetCollider));
            Patch(harmony, AccessTools.Method(typeof(BuildTool_BlueprintPaste), "CheckBuildConditions"), prefix: nameof(BeforeCheckBuildConditions), postfix: nameof(AfterCheckBuildConditions));
            Patch(harmony, AccessTools.Method(typeof(BuildTool_BlueprintPaste), "CreatePrebuilds"), prefix: nameof(BeforeCreatePrebuilds), postfix: nameof(AfterCreatePrebuilds));

            // --- preview rendering (needs a reverse patch of ObjectRenderer.AddInst) ---
            InstallVegeAddInst(harmony);

            // --- vegetation visibility in blueprint white mode ---
            Patch(harmony, AccessTools.Method(typeof(FactoryModel), "SetGlobalRenderState"), postfix: nameof(AfterSetGlobalRenderState));
            Patch(harmony, AccessTools.Method(typeof(VegeRenderer), "Render"), prefix: nameof(BeforeVegeRender));

            if (_failed > 0)
                DecorationLog.Warn("Decoration patches installed with " + _failed + " failure(s); " + _installed + " registered.");
            else
                DecorationLog.Info("Decoration patches installed: " + _installed);
        }

        private static void Patch(Harmony harmony, MethodBase original, string prefix = null, string postfix = null)
        {
            if (original == null)
            {
                _failed++;
                DecorationLog.Warn("Decoration patch target not found; skipped.");
                return;
            }
            try
            {
                HarmonyMethod pre = prefix != null ? new HarmonyMethod(typeof(DecorationPatches), prefix) : null;
                HarmonyMethod post = postfix != null ? new HarmonyMethod(typeof(DecorationPatches), postfix) : null;
                harmony.Patch(original, prefix: pre, postfix: post);
                _installed++;
            }
            catch (Exception e)
            {
                _failed++;
                DecorationLog.Error("Decoration patch failed for " + original.DeclaringType.Name + "." + original.Name, e);
            }
        }

        // ------------------------------------------------------------------
        // Copy tool handlers
        // ------------------------------------------------------------------

        private static void BeforeClearPreSelection(BuildTool_BlueprintCopy __instance)
        {
            try
            {
                if (__instance == null) return;
                if (!DecorationGate.Active)
                {
                    DecorationRuntime.DropSessionSelection(__instance);
                    return;
                }
                DecorationCopySession session = DecorationRuntime.GetSession(__instance, true);
                if (session == null) return;
                session.RememberPreselect(__instance);
            }
            catch (Exception e) { DecorationLog.ErrorOnce("patch-save-preselect", "Copy selection preselect capture failed", e); }
        }

        private static void AfterClearSelection(BuildTool_BlueprintCopy __instance)
        {
            try { DecorationRuntime.DropSessionSelection(__instance); }
            catch (Exception e) { DecorationLog.ErrorOnce("patch-clear-selection", "Copy selection reset failed", e); }
        }

        private static void BeforeRefreshBlueprintData(BuildTool_BlueprintCopy __instance)
        {
            try
            {
                if (__instance == null) return;
                if (!DecorationGate.Active)
                {
                    DecorationRuntime.DropSessionSelection(__instance);
                    return;
                }
                DecorationCopySession session = DecorationRuntime.PeekSession(__instance);
                if (session != null) session.CommitPending(__instance);
            }
            catch (Exception e) { DecorationLog.ErrorOnce("patch-refresh-data", "Decoration selection commit failed", e); }
        }

        /// <summary>
        /// When the new option is on, the copy tool's bounding range is the union of
        /// the native building/foundation range and the selected decoration/vegetation
        /// coordinates. Both GenerateGratBox and BlueprintUtils.GenerateBlueprintData
        /// call this method, so patching it keeps the selection box and the blueprint
        /// width/height in sync. The unextended range is also remembered for
        /// decoration local-offset generation so decorations align with native areas.
        /// </summary>
        private static void AfterGetBoundingRange(PlanetData _planet, PlanetAuxData _auxData, int[] _objIds, int _objCount,
            float _divideLongitude, uint[] _reformIds, ref BPGratBox __result)
        {
            try
            {
                if (!DecorationGate.Active) return;
                BuildTool_BlueprintCopy copy = GameMain.mainPlayer != null && GameMain.mainPlayer.controller != null &&
                    GameMain.mainPlayer.controller.actionBuild != null
                    ? GameMain.mainPlayer.controller.actionBuild.blueprintCopyTool
                    : null;
                if (copy == null || !copy.active) return;
                DecorationCopySession session = DecorationRuntime.PeekSession(copy);
                if (session == null) return;
                BPGratBox merged = __result;
                bool mergedFlag = false;
                // The bounds option applies to ordinary box selections. Explicit
                // planet-wide selection cannot clip plants to the building footprint.
                if (session.SelectedCount > 0 && (session.IsWholePlanetSelection || ModConfig.DecorationVegeBounds?.Value == true))
                {
                    HashSet<int> selected = new HashSet<int>(session.SnapshotSelectedIds());
                    BPGratBox combined;
                    if (DecorationCopyLogic.TryMergeVegeIntoBounding(copy, selected, __result, out combined))
                    {
                        merged = combined;
                        mergedFlag = true;
                    }
                }
                session.RememberBlueprintBounding(merged, mergedFlag);
                __result = merged;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-bounding-range", "Decoration bounding range merge failed", e);
            }
        }

        private static void AfterOperating(BuildTool_BlueprintCopy __instance)
        {
            try
            {
                if (__instance == null) return;
                DecorationCopySession session = DecorationRuntime.PeekSession(__instance);
                if (!DecorationGate.Active)
                {
                    if (session != null) DecorationRuntime.DropSessionSelection(__instance);
                    return;
                }
                if (session == null) return;
                session.DiscardPendingIfIdle(__instance);
                if ((int)__instance.currSelectMethod == 0 && session.SelectedCount > 0 &&
                    __instance.selectedObjIds != null && __instance.selectedObjIds.Count == 0 && !__instance.hasReform &&
                    VFInput.rtsCancel.onDown && __instance.cursorValid)
                {
                    __instance.ClearSelection();
                    __instance.RefreshBlueprintData();
                    __instance.DeterminePreviews();
                }
            }
            catch (Exception e) { DecorationLog.ErrorOnce("patch-operating", "Decoration copy operating hook failed", e); }
        }

        private static bool BeforeGenerateGratBox(BuildTool_BlueprintCopy __instance)
        {
            try
            {
                if (!DecorationGate.Active || __instance == null) return true;
                DecorationCopySession session = DecorationRuntime.PeekSession(__instance);
                if (session == null || !session.HasVegeOnlySelection(__instance)) return true;
                session.BuildVegeOnlyGratBox(__instance);
                return false;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-gratbox", "Decoration-only blueprint area generation failed", e);
                return true;
            }
        }

        private static bool BeforeGenerateBlueprintData(BuildTool_BlueprintCopy __instance, ref bool __result)
        {
            if (!DecorationGate.Active || __instance == null) return true;
            DecorationCopySession session = DecorationRuntime.PeekSession(__instance);
            if (session == null || !session.HasVegeOnlySelection(__instance)) return true;
            try
            {
                __result = session.BuildVegeOnlyBlueprint(__instance);
                return false;
            }
            catch (Exception e)
            {
                // Leave the "vege-only build was attempted" flag set: vanilla then
                // runs its empty-selection path, and our postfix consumes the flag
                // and reports false instead of appending to a half-reset blueprint.
                DecorationLog.ErrorOnce("patch-generate-data", "Decoration-only blueprint generation failed", e);
                return true;
            }
        }

        private static void AfterGenerateBlueprintData(BuildTool_BlueprintCopy __instance, ref bool __result)
        {
            try
            {
                if (__instance == null) return;
                DecorationCopySession session = DecorationRuntime.PeekSession(__instance);
                if (session != null && session.ConsumeBuiltVegeOnly())
                {
                    BlueprintData blueprint = __instance.blueprint;
                    __result = blueprint != null && blueprint.buildings != null && blueprint.buildings.Length != 0;
                    return;
                }
                if (!DecorationGate.Active || session == null) return;
                if (session.AppendSelectedOrAreaVeges(__instance)) __result = true;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-append-veges", "Could not append decorations to blueprint data", e);
            }
        }

        private static void AfterDeterminePreviews(BuildTool_BlueprintCopy __instance)
        {
            try
            {
                if (!DecorationGate.Active || __instance == null) return;
                DecorationCopySession session = DecorationRuntime.PeekSession(__instance);
                if (session == null) return;
                session.ShowVeges(__instance);
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-copy-previews", "Decoration copy previews failed", e);
            }
        }

        private static void BeforeBlueprintCopyOpenOrClose(BuildTool_BlueprintCopy __instance)
        {
            try { DecorationRuntime.DropSessionSelection(__instance); }
            catch (Exception e) { DecorationLog.ErrorOnce("patch-open-close", "Decoration copy session reset failed", e); }
        }

        private static void AfterDismantleDeterminePreviews(BuildTool_Dismantle __instance)
        {
            DecorationDismantleSupport.AppendPreviews(__instance);
        }

        private static void AfterDismantleAction(BuildTool_Dismantle __instance)
        {
            DecorationDismantleSupport.DeleteAfterAction(__instance);
        }

        // ------------------------------------------------------------------
        // Paste handlers
        // ------------------------------------------------------------------

        private static void AfterInitBuildPreviewByBPData(BlueprintData _blueprintData, ref BuildPreview[] _bpArray, int __result)
        {
            try
            {
                if (_blueprintData == null || _blueprintData.buildings == null || _bpArray == null) return;
                BlueprintBuilding[] buildings = _blueprintData.buildings;
                int buildingCount = buildings.Length;
                if (buildingCount == 0) return;
                int count = Math.Min(__result, _bpArray.Length);
                for (int i = 0; i < count; i++)
                {
                    BuildPreview bp = _bpArray[i];
                    if (bp == null) continue;
                    BlueprintBuilding building = buildings[i % buildingCount];
                    if (!DecorationCodec.IsPlaceholder(building) && !DecorationCodec.IsPlaceholder(bp)) continue;
                    if (bp.item == null || bp.item.ID != DecorationCodec.SandItemId)
                        bp.item = LDB.items != null ? LDB.items.Select((int)DecorationCodec.SandItemId) : null;
                    bp.isConnNode = false;
                    DecorationCodec.EnsurePreviewDesc(bp.desc);
                }
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-init-preview", "Decoration paste preview initialization failed", e);
            }
        }

        private static bool BeforeSetCollider(BuildPreviewModel __instance, BuildPreview bp)
        {
            try
            {
                if (__instance == null) return true;
                // Mirrors the standalone guard: anything without a collider list
                // (vegetation prefabs, unresolved preview descs) gets its preview
                // colliders disabled and the vanilla body is skipped.
                if (bp != null && bp.desc != null && bp.desc.buildColliders != null) return true;
                BoxCollider[] cols = __instance.cols;
                if (cols != null)
                {
                    for (int i = 0; i < cols.Length; i++)
                    {
                        if (cols[i] != null) cols[i].enabled = false;
                    }
                }
                return false;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-set-collider", "Decoration preview collider guard failed", e);
                return true;
            }
        }

        private static void BeforeCheckBuildConditions(BuildTool_BlueprintPaste __instance)
        {
            try
            {
                if (__instance == null || __instance.bpPool == null) return;
                int count = Math.Min(__instance.bpCursor, __instance.bpPool.Length);
                for (int i = 0; i < count; i++)
                {
                    BuildPreview bp = __instance.bpPool[i];
                    if (bp != null && DecorationCodec.IsPlaceholder(bp)) DecorationCodec.EnsurePreviewDesc(bp.desc);
                }
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-check-prefix", "Decoration build-condition preparation failed", e);
            }
        }

        private static void AfterCheckBuildConditions(BuildTool_BlueprintPaste __instance, ref bool __result)
        {
            try
            {
                if (__instance == null || __instance.bpPool == null) return;
                int count = Math.Min(__instance.bpCursor, __instance.bpPool.Length);
                bool active = DecorationGate.Active;
                bool any = false;
                for (int i = 0; i < count; i++)
                {
                    BuildPreview bp = __instance.bpPool[i];
                    if (bp == null || !DecorationCodec.IsPlaceholder(bp)) continue;
                    any = true;
                    if (!active)
                    {
                        // Feature disabled: a decoration entry must never turn into a real building.
                        bp.condition = EBuildCondition.Failure;
                        continue;
                    }
                    int condition = (int)bp.condition;
                    if (condition != 45 && condition != 46 && condition != 47 && condition != 48)
                        bp.condition = EBuildCondition.Ok;
                }
                if (!any) return;
                if (!active)
                {
                    __result = false;
                    return;
                }
                bool allOk = true;
                for (int i = 0; i < count; i++)
                {
                    BuildPreview bp = __instance.bpPool[i];
                    if (bp == null || bp.bpgpuiModelId <= 0) continue;
                    int condition = (int)bp.condition;
                    if (condition != 0 && condition != 28 && condition != 2)
                    {
                        allOk = false;
                        break;
                    }
                }
                __result = allOk;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-check-postfix", "Decoration build-condition evaluation failed", e);
                __result = false;
            }
        }

        private static void BeforeCreatePrebuilds(BuildTool_BlueprintPaste __instance)
        {
            // Always starts a fresh capture window, even when the feature is disabled,
            // so a caller reading CapturedIds never sees ids from an older paste.
            DecorationPasteRecorder.OpenPasteWindow();
            _pendingPasteTool = __instance;
            _pendingPasteEntries.Clear();
            try
            {
                if (__instance == null || __instance.bpPool == null || __instance.factory == null) return;
                bool active = DecorationGate.Active;
                int count = Math.Min(__instance.bpCursor, __instance.bpPool.Length);
                for (int i = 0; i < count; i++)
                {
                    BuildPreview bp = __instance.bpPool[i];
                    if (bp == null || !DecorationCodec.IsPlaceholder(bp)) continue;

                    if (!active)
                    {
                        // Never let a decoration placeholder reach the vanilla prebuild
                        // path as a sand building while the feature is off.
                        bp.bpgpuiModelId = 0;
                        bp.condition = EBuildCondition.Failure;
                        continue;
                    }

                    if (bp.condition != EBuildCondition.Ok && bp.condition != EBuildCondition.NotEnoughItem)
                    {
                        bp.bpgpuiModelId = 0;
                        continue;
                    }

                    // Defer planting until the native CreatePrebuilds has finished.
                    // The native method runs blueprint foundation reform near its end
                    // and removes vegetation on modified cells when keepVeges is off
                    // (BuildTool_BlueprintPaste.cs, RemoveVegeWithComponents loop).
                    // Planting in this prefix let the reform delete the blueprint's own
                    // railings right after they were planted (the real 97→15/16 loss).
                    _pendingPasteEntries.Add(i);
                    bp.bpgpuiModelId = 0;
                    bp.condition = EBuildCondition.Failure;
                }
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-create-prebuilds", "Decoration paste preparation failed", e);
            }
        }

        /// <summary>
        /// Plants the decoration entries that BeforeCreatePrebuilds deferred. Runs
        /// after native CreatePrebuilds (via this postfix and again, idempotently,
        /// from the undo postfix before it reads CapturedIds). Calling it twice is
        /// safe: the pending list is cleared before the first plant.
        /// </summary>
        internal static void FlushPendingDecorations(BuildTool_BlueprintPaste tool)
        {
            if (tool == null || !ReferenceEquals(tool, _pendingPasteTool) || _pendingPasteEntries.Count == 0) return;
            List<int> entries = new List<int>(_pendingPasteEntries);
            _pendingPasteEntries.Clear();
            try
            {
                if (tool.bpPool == null || tool.factory == null) return;
                bool active = DecorationGate.Active;
                int planted = 0;
                for (int e = 0; e < entries.Count; e++)
                {
                    int i = entries[e];
                    if (i < 0 || i >= tool.bpPool.Length) continue;
                    BuildPreview bp = tool.bpPool[i];
                    if (bp == null || !DecorationCodec.IsPlaceholder(bp)) continue;
                    if (!active)
                    {
                        bp.bpgpuiModelId = 0;
                        bp.condition = EBuildCondition.Failure;
                        continue;
                    }
                    int modelIndex = bp.desc != null ? bp.desc.modelIndex : 0;
                    VegeProto proto = DecorationCodec.ResolveProto(modelIndex, bp.parameters);
                    if (proto != null)
                    {
                        Vector3 scale = DecorationCodec.UnpackScale(bp.parameters);
                        if (DecorationCodec.IsFinite(bp.lpos) && DecorationCodec.IsFinite(bp.lrot) && DecorationCodec.IsFinite(scale))
                        {
                            int newId = DecorationRuntime.PlantCore(tool.factory, proto, proto.ModelIndex, bp.lpos, bp.lrot, scale, 0, 0u, true, "paste");
                            if (newId > 0)
                            {
                                planted++;
                                DecorationPasteRecorder.RecordEntry(i);
                            }
                        }
                        else
                        {
                            DecorationLog.WarnOnce("paste-invalid-transform", "Skipped a decoration with a non-finite position, rotation or scale.");
                        }
                    }
                    else
                    {
                        int protoId = bp.parameters != null && bp.parameters.Length > 0 ? bp.parameters[0] : 0;
                        DecorationLog.WarnOnce("paste-unresolved-" + protoId, "Skipped a decoration entry whose proto could not be resolved (protoId=" + protoId + ", modelIndex=" + modelIndex + ").");
                    }
                    bp.bpgpuiModelId = 0;
                    bp.condition = EBuildCondition.Failure;
                }
                if (planted > 0) DecorationLog.Info("Planted decorations: " + planted);
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-create-prebuilds", "Decoration planting failed", e);
            }
        }

        private static void AfterCreatePrebuilds(BuildTool_BlueprintPaste __instance)
        {
            try
            {
                FlushPendingDecorations(__instance);
                DecorationPasteRecorder.ClosePasteWindow();
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-create-postfix", "Decoration paste post-plant failed", e);
            }
        }

        // ------------------------------------------------------------------
        // Preview model scaling (white mode)
        // ------------------------------------------------------------------

        private static void InstallVegeAddInst(Harmony harmony)
        {
            Type[] signature = new[] { typeof(int), typeof(Vector3), typeof(Quaternion), typeof(bool) };
            // The stand-in carries the *base* ObjectRenderer.AddInst implementation: it
            // does not touch manager and can therefore instance a preview renderer.
            MethodInfo baseOriginal = AccessTools.Method(typeof(ObjectRenderer), "AddInst", signature);
            MethodInfo vegeOriginal = AccessTools.Method(typeof(VegeRenderer), "AddInst", signature);
            MethodInfo stub = AccessTools.Method(typeof(DecorationPatches), nameof(ObjectRendererAddInstStub));
            if (baseOriginal == null || vegeOriginal == null || stub == null)
            {
                _failed++;
                DecorationLog.Warn("VegeRenderer.AddInst patch target not found; preview scaling skipped.");
                return;
            }
            try
            {
                MethodInfo reverse = harmony.CreateReversePatcher(baseOriginal, new HarmonyMethod(stub)).Patch(HarmonyReversePatchType.Original);
                if (reverse == null)
                {
                    _failed++;
                    DecorationLog.Warn("ObjectRenderer.AddInst reverse patch returned no method; preview scaling skipped.");
                    return;
                }
                _addInstReverseReady = true;
                _scaleFieldsLookedUp = false;
                Patch(harmony, vegeOriginal, prefix: nameof(BeforeVegeRendererAddInst));
            }
            catch (Exception e)
            {
                _failed++;
                _addInstReverseReady = false;
                DecorationLog.Warn("VegeRenderer.AddInst reverse patch unavailable; preview scaling skipped: " + e.Message);
            }
        }

        /// <summary>Stand-in whose body is replaced with ObjectRenderer.AddInst by the reverse patch.</summary>
        private static int ObjectRendererAddInstStub(ObjectRenderer instance, int objId, Vector3 pos, Quaternion rot, bool setBuffer)
        {
            return 0;
        }

        private static bool BeforeVegeRendererAddInst(VegeRenderer __instance, int objId, Vector3 pos, Quaternion rot, bool setBuffer, ref int __result)
        {
            try
            {
                if (!_addInstReverseReady || __instance == null) return true;
                // The real vegetation renderer has a GPU manager and must run untouched.
                if (__instance.manager != null) return true;

                // Blueprint preview renderer: the vanilla override would dereference
                // manager.activeFactory.vegePool[objId]. Run the base implementation
                // instead and give the preview instance a unit scale.
                __result = ObjectRendererAddInstStub(__instance, objId, pos, rot, setBuffer);
                if (!_scaleFieldsLookedUp)
                {
                    _scaleFieldsLookedUp = true;
                    _scalePoolField = AccessTools.Field(typeof(VegeRenderer), "scalePool");
                    _scaleBufferField = AccessTools.Field(typeof(VegeRenderer), "scaleBuffer");
                    if (_scalePoolField == null || _scaleBufferField == null)
                        DecorationLog.WarnOnce("vege-scale-fields", "VegeRenderer scale fields were not found; preview instances use default scale.");
                }
                Vector3[] scalePool = _scalePoolField != null ? _scalePoolField.GetValue(__instance) as Vector3[] : null;
                if (scalePool != null && __result >= 0 && __result < scalePool.Length)
                {
                    scalePool[__result] = Vector3.one;
                    if (setBuffer)
                    {
                        ComputeBuffer scaleBuffer = _scaleBufferField != null ? _scaleBufferField.GetValue(__instance) as ComputeBuffer : null;
                        if (scaleBuffer != null)
                        {
                            try { scaleBuffer.SetData(scalePool, __result, __result, 1); }
                            catch (Exception e) { DecorationLog.WarnOnce("vege-scale-buffer", "Preview scale buffer upload failed: " + e.Message); }
                        }
                    }
                }
                return false;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-vege-addinst", "Decoration preview instancing guard failed", e);
                __result = -1;
                return false;
            }
        }

        // ------------------------------------------------------------------
        // Vegetation visibility while a blueprint is active
        // ------------------------------------------------------------------

        private static void AfterSetGlobalRenderState(FactoryModel __instance)
        {
            try
            {
                if (!DecorationGate.Active || __instance == null || __instance.gpuiManager == null) return;
                if (FactoryModel.whiteMode0) __instance.gpuiManager.renderVegetable = true;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-renderstate", "Decoration render-state hook failed", e);
            }
        }

        private static bool BeforeVegeRender(VegeRenderer __instance)
        {
            try
            {
                if (!DecorationGate.Active || __instance == null || !FactoryModel.whiteMode0) return true;
                HashSet<int> hidden = GetHiddenRendererModels();
                if (hidden == null) return true;
                return !hidden.Contains(__instance.modelId);
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("patch-vege-render", "Decoration vegetation visibility hook failed", e);
                return true;
            }
        }

        private static HashSet<int> GetHiddenRendererModels()
        {
            if (_hiddenRendererModels != null) return _hiddenRendererModels;
            try
            {
                HashSet<int> set = new HashSet<int>();
                ProtoSet<VegeProto> veges = LDB.veges;
                if (veges == null) return null;
                VegeProto[] all = veges.dataArray;
                if (all == null) return null;
                for (int i = 0; i < all.Length; i++)
                {
                    VegeProto proto = all[i];
                    if (proto == null) continue;
                    int type = (int)proto.Type;
                    // VFX and Detail clutter would stay as fully coloured billboards
                    // in blueprint white mode; hide only those two renderers.
                    if (type == 8 || type == 9) set.Add(proto.ModelIndex);
                }
                _hiddenRendererModels = set;
                return _hiddenRendererModels;
            }
            catch
            {
                return null;
            }
        }
    }
}
