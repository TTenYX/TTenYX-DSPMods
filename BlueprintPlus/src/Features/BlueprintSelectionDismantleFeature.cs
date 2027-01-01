using System;
using System.Collections.Generic;
using System.Reflection;
using BlueprintPlus.BulkRemoval;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintPlus.Decoration;
using BlueprintTweaks;
using BlueprintTweaks.FactoryUndo;

namespace BlueprintPlus.Features
{
    /// <summary>
    /// Ctrl+X: dismantles exactly the COMMITTED blueprint-copy selection
    /// (blueprintCopyTool.selectedObjIds + committed decoration vegetation).
    /// Hover previews (bpPool) and preSelectObjIds never authorize a delete.
    /// </summary>
    internal static class BlueprintSelectionDismantleFeature
    {
        private static bool _running;
        private static bool _uxAssistWarned;

        private enum UxAssistConflict
        {
            None = 0,
            Conflict = 1,
            Unknown = 2
        }

        internal static void Trigger() { Trigger(false); }

        private static void Trigger(bool confirmedAfterQuery)
        {
            if (_running) return;
            if (GameMain.mainPlayer == null || GameMain.localPlanet == null) return;
            PlayerAction_Build actionBuild = GameMain.mainPlayer.controller?.actionBuild;
            if (actionBuild == null) return;
            BuildTool_BlueprintCopy copy = actionBuild.blueprintCopyTool;
            if (copy == null) return;

            // The blueprint copy tool must be the active tool, in its copy
            // phase, and the player must not be typing or in a modal dialog.
            if (!copy.active || actionBuild.blueprintMode != EBlueprintMode.Copy) return;
            if (VFInput.inputing || VFInput.onGUI) return;
            if (UIMessageBox.TopMessage() != null) return;
            if (!RuntimeState.WorldEditsAllowed) return;
            // Never start a user edit while an undo/redo replay is in flight.
            if (UndoManager.IgnoreAllEvents.Value) return;

            PlanetFactory factory = actionBuild.factory ?? GameMain.localPlanet.factory;
            if (factory == null) return;

            UxAssistConflict conflict = CheckUxAssistConflict(out string conflictDetail);
            if (conflict != UxAssistConflict.None)
            {
                string message = conflict == UxAssistConflict.Conflict
                    ? "未执行：UXAssist 的「蓝图批量拆除」(DismantleBlueprintSelection) 已开启。请关闭它或本 MOD 的 Ctrl+X，避免重复删除。"
                    : "未执行：无法确认 UXAssist 的「蓝图批量拆除」开关状态。为避免重复删除，请在 UXAssist 中关闭该选项后重试。";
                string en = conflict == UxAssistConflict.Conflict
                    ? "Not executed: UXAssist DismantleBlueprintSelection is enabled. Disable one of the two Ctrl+X features to avoid double deletion."
                    : "Not executed: the UXAssist DismantleBlueprintSelection switch could not be verified. Disable it in UXAssist and retry.";
                BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("BlueprintSelectionDismantle: yielded to UXAssist (" + conflict + "): " + conflictDetail);
                if (!_uxAssistWarned)
                {
                    _uxAssistWarned = true;
                    try { UIRealtimeTip.Popup(BlueprintPlus.UI.Loc.L(message, en), false); } catch (Exception) { }
                }
                return;
            }

            // Only committed selection roots: never bpPool hover previews and
            // never preSelectObjIds.
            var roots = new List<int>();
            try
            {
                foreach (int id in copy.selectedObjIds)
                    if (id != 0) roots.Add(id);
            }
            catch (Exception e)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("BlueprintSelectionDismantle: cannot read selectedObjIds: " + e.Message);
                return;
            }
            List<DecorationVegetationSnapshot> vegetation = DecorationSnapshotUtil.CaptureCommittedSelection();
            if (roots.Count == 0 && vegetation.Count == 0) return;

            _running = true;
            bool attempted = false;
            try
            {
                // Main-thread freeze -> pure deterministic minimal closure ->
                // main-thread execution with per-item revalidation.
                RemovalSnapshot snapshot = RemovalSnapshotBuilder.CaptureGraph(factory, actionBuild.noneTool, roots, RemovalMode.BlueprintSelection);
                RemovalPlan plan = RemovalPlanner.Plan(snapshot, RemovalMode.BlueprintSelection, roots);

                // Risk precheck shared by both entry points: ordinary items delete
                // directly; stocked storage/tanks, occupied stations and full battle
                // bases ask first. Confirmation deliberately re-enters this method
                // and rebuilds the snapshot/plan from the then-current selection.
                if (!confirmedAfterQuery && FindRiskQuery(factory, plan, snapshot, BlueprintTweaksPlugin.excludeStations.Value, out string queryTitle, out string queryMessage))
                {
                    try
                    {
                        UIMessageBox.Show(queryTitle.Translate(), queryMessage.Translate(), "否".Translate(), "是".Translate(), 0,
                            OnQueryCancelled, OnQueryConfirmed);
                    }
                    catch (Exception e)
                    {
                        BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("Ctrl+X capacity query could not be shown; nothing deleted: " + e.Message);
                    }
                    return;
                }

                attempted = true;
                DismantleResult result = RemoveHelper.ExecutePlannedRemoval(
                    factory,
                    plan.PlannedIds,
                    BlueprintTweaksPlugin.excludeStations.Value,
                    snapshot,
                    vegetation);

                if (result.FailedIds.Count > 0 || result.StaleIds.Count > 0 || result.FailedVegetationCount > 0)
                {
                    try
                    {
                        UIRealtimeTip.Popup(BlueprintPlus.UI.Loc.L(
                            "Ctrl+X 批量拆除有未完成项，详见日志",
                            "Ctrl+X batch dismantle had incomplete items; see the log"), false);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception e)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogError("BlueprintSelectionDismantle failed: " + e.Message + "\n" + e.StackTrace);
            }
            finally
            {
                if (attempted)
                {
                    try
                    {
                        // The undo capture reused the copy tool's selection to
                        // generate its blueprint; clear what is left of the
                        // committed selection and rebuild the copy previews so no
                        // deleted id lingers in the active tool.
                        copy.ClearSelection();
                        if (copy.active)
                        {
                            copy.RefreshBlueprintData();
                            copy.DeterminePreviews();
                        }
                    }
                    catch (Exception) { }
                    try
                    {
                        if (DecorationRuntime.Active) DecorationRuntime.ClearSelection();
                    }
                    catch (Exception) { }
                }
                _running = false;
            }
        }

        private static void OnQueryCancelled()
        {
            // Nothing was deleted. The committed blueprint selection is left intact.
        }

        private static void OnQueryConfirmed()
        {
            // Rebuild from current committed selection and current live state.
            Trigger(true);
        }

        /// <summary>
        /// Capacity/occupancy precheck for Ctrl+X, using the same native warnings
        /// as F3. Returns false for ordinary targets (delete directly). Planned
        /// stations that the exclusion policy will skip never trigger a query.
        /// </summary>
        private static bool FindRiskQuery(PlanetFactory factory, RemovalPlan plan, RemovalSnapshot snapshot, bool excludeStations,
            out string titleKey, out string messageKey)
        {
            titleKey = null;
            messageKey = null;
            if (plan == null || snapshot == null || factory == null || GameMain.mainPlayer == null) return false;
            bool instant = GameMain.preferences.instantDismantle && GameMain.sandboxToolsEnabled;
            if (!BuildTool_Dismantle.showDemolishContainerQuery || instant) return false;

            for (int i = 0; i < plan.PlannedIds.Length; i++)
            {
                int objId = plan.PlannedIds[i];
                if (objId <= 0 || !snapshot.TryGet(objId, out RemovalNode node) || !node.IsEntity) continue;
                if (objId >= factory.entityPool.Length || factory.entityPool[objId].id != objId) continue;
                if (excludeStations && node.IsStation) continue;
                ItemProto item = LDB.items.Select(node.ProtoId);
                PrefabDesc desc = item == null ? null : item.prefabDesc;
                if (desc == null) continue;
                EntityData entity = factory.entityPool[objId];
                if (desc.isStorage && !desc.isBattleBase &&
                    !factory.factoryStorage.TryTakeBackItems_Storage(GameMain.mainPlayer.package, entity.storageId))
                {
                    titleKey = "拆除储物仓标题"; messageKey = "拆除储物仓文字"; return true;
                }
                if (desc.isTank && !factory.factoryStorage.TryTakeBackItems_Tank(GameMain.mainPlayer.package, entity.tankId))
                {
                    titleKey = "拆除储液罐标题"; messageKey = "拆除储液罐文字"; return true;
                }
                if (desc.isStation)
                {
                    StationComponent station = factory.transport.stationPool[entity.stationId];
                    if (station == null) continue;
                    if (station.isVeinCollector)
                    {
                        if (station.storage != null && station.storage.Length > 0 && station.storage[0].count > 0)
                        {
                            titleKey = "拆除大型采矿机标题"; messageKey = "拆除大型采矿机文字"; return true;
                        }
                        continue;
                    }
                    bool occupied = station.workDroneCount > 0 || station.workShipCount > 0;
                    if (!occupied && station.storage != null)
                    {
                        for (int s = 0; s < station.storage.Length; s++)
                        {
                            ref StationStore store = ref station.storage[s];
                            if (store.count > 0 || store.remoteLogic == ELogisticStorage.Demand ||
                                store.localLogic == ELogisticStorage.Demand || store.localOrder != 0 || store.remoteOrder != 0)
                            { occupied = true; break; }
                        }
                    }
                    if (occupied)
                    {
                        titleKey = "拆除物流站标题"; messageKey = "拆除物流站文字"; return true;
                    }
                }
                if (desc.isBattleBase)
                {
                    bool storageFits = factory.factoryStorage.TryTakeBackItems_Storage(GameMain.mainPlayer.package, entity.storageId);
                    bool fightersFit = factory.defenseSystem.TryTakeBackItems_BattleBase(GameMain.mainPlayer.package, entity.battleBaseId);
                    if (!(storageFits && fightersFit))
                    {
                        titleKey = "拆除战场分析基站标题"; messageKey = "拆除战场分析基站文字"; return true;
                    }
                }
            }
            return false;
        }

        private static UxAssistConflict CheckUxAssistConflict(out string detail)
        {
            detail = "";
            Assembly ux = null;
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    string name = asm.GetName().Name ?? "";
                    if (name.IndexOf("UXAssist", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    ux = asm;
                    break;
                }
            }
            catch (Exception e)
            {
                detail = "assembly scan failed: " + e.Message;
                return UxAssistConflict.Unknown;
            }
            if (ux == null)
            {
                detail = "UXAssist assembly not loaded";
                return UxAssistConflict.None;
            }

            try
            {
                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                Type[] types;
                try { types = ux.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types; }
                if (types == null) return UxAssistConflict.Unknown;

                for (int i = 0; i < types.Length; i++)
                {
                    Type type = types[i];
                    if (type == null) continue;
                    string fullName = type.FullName ?? "";
                    bool likelyOwner = fullName.IndexOf("FactoryPatch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       fullName.IndexOf("FactoryFunctions", StringComparison.OrdinalIgnoreCase) >= 0;
                    FieldInfo[] fields = type.GetFields(flags);
                    for (int f = 0; f < fields.Length; f++)
                    {
                        FieldInfo field = fields[f];
                        if (field.Name != "ShortcutKeysForBlueprintCopyEnabled" &&
                            field.Name != "DismantleBlueprintSelection" &&
                            !(likelyOwner && field.Name.IndexOf("DismantleBlueprintSelection", StringComparison.OrdinalIgnoreCase) >= 0) &&
                            !(likelyOwner && field.Name.IndexOf("ShortcutKeysForBlueprintCopy", StringComparison.OrdinalIgnoreCase) >= 0))
                            continue;
                        if (TryReadBool(field.GetValue(null), out bool value))
                        {
                            detail = fullName + "." + field.Name + "=" + value;
                            return value ? UxAssistConflict.Conflict : UxAssistConflict.None;
                        }
                    }
                    PropertyInfo[] props = type.GetProperties(flags);
                    for (int p = 0; p < props.Length; p++)
                    {
                        PropertyInfo prop = props[p];
                        if (prop.Name != "ShortcutKeysForBlueprintCopyEnabled" &&
                            prop.Name != "DismantleBlueprintSelection") continue;
                        if (TryReadBool(prop.GetValue(null, null), out bool value))
                        {
                            detail = fullName + "." + prop.Name + "=" + value;
                            return value ? UxAssistConflict.Conflict : UxAssistConflict.None;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                detail = "UXAssist option reflection failed: " + e.GetType().Name + ": " + e.Message;
                return UxAssistConflict.Unknown;
            }

            detail = "UXAssist loaded (" + ux.GetName().Name + " " + ux.GetName().Version + ") but DismantleBlueprintSelection was not found; yielding conservatively";
            return UxAssistConflict.Unknown;
        }

        private static bool TryReadBool(object value, out bool result)
        {
            result = false;
            if (value == null) return false;
            if (value is bool b)
            {
                result = b;
                return true;
            }
            try
            {
                PropertyInfo valueProp = value.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance);
                if (valueProp != null && valueProp.PropertyType == typeof(bool))
                {
                    result = (bool)valueProp.GetValue(value, null);
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }
    }
}
