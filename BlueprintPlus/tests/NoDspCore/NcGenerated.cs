using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static class NcTypes
    {
        public static readonly Assembly ModAsm = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "BlueprintPlus");
        public static Type T(string full) { Type t = ModAsm.GetType(full, false); if (t == null) throw new Exception("Missing type " + full); return t; }
        public static Type AxisGridFeature { get { return T("BlueprintPlus.Features.AxisGridFeature"); } }
        public static Type BlueprintBatchSettingsFeature { get { return T("BlueprintPlus.Features.BlueprintBatchSettingsFeature"); } }
        public static Type BlueprintDragController { get { return T("BlueprintPlus.Features.BlueprintDragController"); } }
        public static Type BlueprintSelectAllFeature { get { return T("BlueprintPlus.Features.BlueprintSelectAllFeature"); } }
        public static Type BlueprintSelectionDismantleFeature { get { return T("BlueprintPlus.Features.BlueprintSelectionDismantleFeature"); } }
        public static Type BrowserTweaks { get { return T("BlueprintPlus.Features.BrowserTweaks"); } }
        public static Type CameraFeature { get { return T("BlueprintPlus.Features.CameraFeature"); } }
        public static Type DragRemoveFeature { get { return T("BlueprintPlus.Features.DragRemoveFeature"); } }
        public static Type DspCoreBridge { get { return T("BlueprintPlus.Core.DspCoreBridge"); } }
        public static Type FieldDragSortFeature { get { return T("BlueprintPlus.Features.FieldDragSortFeature"); } }
        public static Type HotkeyPlan { get { return T("BlueprintPlus.Core.HotkeyPlan"); } }
        public static Type InspectorView { get { return T("BlueprintPlus.UI.InspectorView"); } }
        public static Type LocalHotkeyFallback { get { return T("BlueprintPlus.Core.LocalHotkeyFallback"); } }
        public static Type MirrorFeature { get { return T("BlueprintPlus.Features.MirrorFeature"); } }
        public static Type PasteLockedFeature { get { return T("BlueprintPlus.Features.PasteLockedFeature"); } }
        public static Type PlantRotationFeature { get { return T("BlueprintPlus.Features.PlantRotationFeature"); } }
        public static Type PlayerUndo { get { return T("BlueprintTweaks.FactoryUndo.PlayerUndo"); } }
        public static Type QuickBlueprintFeature { get { return T("BlueprintPlus.Features.QuickBlueprintFeature"); } }
        public static Type QuickBlueprintSettingsWindow { get { return T("BlueprintPlus.UI.QuickBlueprintSettingsWindow"); } }
        public static Type QuickBlueprintShelf { get { return T("BlueprintPlus.Features.QuickBlueprintShelf"); } }
        public static Type RemoveHelper { get { return T("BlueprintTweaks.RemoveHelper"); } }
        public static Type RuntimeState { get { return T("BlueprintPlus.Core.RuntimeState"); } }
        public static Type UndoManager { get { return T("BlueprintTweaks.FactoryUndo.UndoManager"); } }
    }

    public static class NcCfg
    {
        public static readonly string[] AllKeys = new string[] { "AutoFoundationBuryVeins", "AxisLock", "BatchSafeStationReplacement", "BeltHintEditing", "BlueprintBatchSettings", "BlueprintOnGasGiants", "BlueprintSelectAll", "BlueprintSelectAllIncludeUnbuilt", "CameraToggle", "CollapseBeltHints", "CollapseDecorations", "CollapseDescription", "CollapseFacilities", "CollapseKeyHints", "CollapseLogistics", "CollapseRecipe", "CollapseSizeAnchor", "DecorationBlueprint", "DecorationVegeBounds", "DragRemove", "DragRemoveExcludeStations", "DragSortProperties", "EnableFolding", "FactoryUndo", "GridControl", "KeepBlueprintDescription", "LogisticsEditing", "MirrorBlueprints", "MoveBlueprintsByDrag", "PasteLockedRecipes", "PlantRotationStep", "PreserveHandCopyTransform", "ProtectPlacedDecorationsOnBuild", "RecipeEditing", "RememberBrowserFolder", "ResetOnBuildModeExit", "ShowKeyHints", "ShowUndoClearedMessage", "SizeAnchorEditing", "TierEditing", "UndoExcludeStations", "UndoMaxHistory" };
        public static ConfigEntryBase Entry(string key)
        {
            Type mc = NcTypes.T("BlueprintPlus.Config.ModConfig");
            IEnumerable all = (IEnumerable)mc.GetField("All", Nc.All).GetValue(null);
            foreach (object def in all)
            {
                string k = (string)def.GetType().GetProperty("Key", Nc.All).GetValue(def, null);
                if (k == key) return (ConfigEntryBase)def.GetType().GetProperty("Entry", Nc.All).GetValue(def, null);
            }
            throw new Exception("Config key not found: " + key);
        }
        public static bool B(string key) { return ((ConfigEntry<bool>)Entry(key)).Value; }
        public static void SB(string key, bool v) { ((ConfigEntry<bool>)Entry(key)).Value = v; }
        public static int I(string key) { return ((ConfigEntry<int>)Entry(key)).Value; }
        public static void SI(string key, int v) { ((ConfigEntry<int>)Entry(key)).Value = v; }
        public static ConfigFile File { get { return (ConfigFile)NcTypes.T("BlueprintPlus.Config.ModConfig").GetField("File", Nc.All).GetValue(null); } }
        public static ConfigEntry<string> Hot(int i) { return (ConfigEntry<string>)((Array)NcTypes.LocalHotkeyFallback.GetField("Entries", Nc.All).GetValue(null)).GetValue(i); }
        public static string[] HotKeys { get { return (string[])NcTypes.HotkeyPlan.GetField("Keys", Nc.All).GetValue(null); } }
        public const string Sec_AutoFoundationBuryVeins = "Editor";
        public static bool Get_AutoFoundationBuryVeins() { return B("AutoFoundationBuryVeins"); }
        public static void Set_AutoFoundationBuryVeins(bool v) { SB("AutoFoundationBuryVeins", v); }
        public const string Sec_AxisLock = "Editor";
        public static bool Get_AxisLock() { return B("AxisLock"); }
        public static void Set_AxisLock(bool v) { SB("AxisLock", v); }
        public const string Sec_BatchSafeStationReplacement = "Editor";
        public static bool Get_BatchSafeStationReplacement() { return B("BatchSafeStationReplacement"); }
        public static void Set_BatchSafeStationReplacement(bool v) { SB("BatchSafeStationReplacement", v); }
        public const string Sec_BeltHintEditing = "Editor";
        public static bool Get_BeltHintEditing() { return B("BeltHintEditing"); }
        public static void Set_BeltHintEditing(bool v) { SB("BeltHintEditing", v); }
        public const string Sec_BlueprintBatchSettings = "Editor";
        public static bool Get_BlueprintBatchSettings() { return B("BlueprintBatchSettings"); }
        public static void Set_BlueprintBatchSettings(bool v) { SB("BlueprintBatchSettings", v); }
        public const string Sec_BlueprintOnGasGiants = "Editor";
        public static bool Get_BlueprintOnGasGiants() { return B("BlueprintOnGasGiants"); }
        public static void Set_BlueprintOnGasGiants(bool v) { SB("BlueprintOnGasGiants", v); }
        public const string Sec_BlueprintSelectAll = "Editor";
        public static bool Get_BlueprintSelectAll() { return B("BlueprintSelectAll"); }
        public static void Set_BlueprintSelectAll(bool v) { SB("BlueprintSelectAll", v); }
        public const string Sec_BlueprintSelectAllIncludeUnbuilt = "Editor";
        public static bool Get_BlueprintSelectAllIncludeUnbuilt() { return B("BlueprintSelectAllIncludeUnbuilt"); }
        public static void Set_BlueprintSelectAllIncludeUnbuilt(bool v) { SB("BlueprintSelectAllIncludeUnbuilt", v); }
        public const string Sec_CameraToggle = "Interface";
        public static bool Get_CameraToggle() { return B("CameraToggle"); }
        public static void Set_CameraToggle(bool v) { SB("CameraToggle", v); }
        public const string Sec_CollapseBeltHints = "Interface";
        public static bool Get_CollapseBeltHints() { return B("CollapseBeltHints"); }
        public static void Set_CollapseBeltHints(bool v) { SB("CollapseBeltHints", v); }
        public const string Sec_CollapseDecorations = "Interface";
        public static bool Get_CollapseDecorations() { return B("CollapseDecorations"); }
        public static void Set_CollapseDecorations(bool v) { SB("CollapseDecorations", v); }
        public const string Sec_CollapseDescription = "Interface";
        public static bool Get_CollapseDescription() { return B("CollapseDescription"); }
        public static void Set_CollapseDescription(bool v) { SB("CollapseDescription", v); }
        public const string Sec_CollapseFacilities = "Interface";
        public static bool Get_CollapseFacilities() { return B("CollapseFacilities"); }
        public static void Set_CollapseFacilities(bool v) { SB("CollapseFacilities", v); }
        public const string Sec_CollapseKeyHints = "Interface";
        public static bool Get_CollapseKeyHints() { return B("CollapseKeyHints"); }
        public static void Set_CollapseKeyHints(bool v) { SB("CollapseKeyHints", v); }
        public const string Sec_CollapseLogistics = "Interface";
        public static bool Get_CollapseLogistics() { return B("CollapseLogistics"); }
        public static void Set_CollapseLogistics(bool v) { SB("CollapseLogistics", v); }
        public const string Sec_CollapseRecipe = "Interface";
        public static bool Get_CollapseRecipe() { return B("CollapseRecipe"); }
        public static void Set_CollapseRecipe(bool v) { SB("CollapseRecipe", v); }
        public const string Sec_CollapseSizeAnchor = "Interface";
        public static bool Get_CollapseSizeAnchor() { return B("CollapseSizeAnchor"); }
        public static void Set_CollapseSizeAnchor(bool v) { SB("CollapseSizeAnchor", v); }
        public const string Sec_DecorationBlueprint = "Editor";
        public static bool Get_DecorationBlueprint() { return B("DecorationBlueprint"); }
        public static void Set_DecorationBlueprint(bool v) { SB("DecorationBlueprint", v); }
        public const string Sec_DecorationVegeBounds = "Editor";
        public static bool Get_DecorationVegeBounds() { return B("DecorationVegeBounds"); }
        public static void Set_DecorationVegeBounds(bool v) { SB("DecorationVegeBounds", v); }
        public const string Sec_DragRemove = "Editor";
        public static bool Get_DragRemove() { return B("DragRemove"); }
        public static void Set_DragRemove(bool v) { SB("DragRemove", v); }
        public const string Sec_DragRemoveExcludeStations = "Editor";
        public static bool Get_DragRemoveExcludeStations() { return B("DragRemoveExcludeStations"); }
        public static void Set_DragRemoveExcludeStations(bool v) { SB("DragRemoveExcludeStations", v); }
        public const string Sec_DragSortProperties = "Interface";
        public static bool Get_DragSortProperties() { return B("DragSortProperties"); }
        public static void Set_DragSortProperties(bool v) { SB("DragSortProperties", v); }
        public const string Sec_EnableFolding = "Interface";
        public static bool Get_EnableFolding() { return B("EnableFolding"); }
        public static void Set_EnableFolding(bool v) { SB("EnableFolding", v); }
        public const string Sec_FactoryUndo = "Editor";
        public static bool Get_FactoryUndo() { return B("FactoryUndo"); }
        public static void Set_FactoryUndo(bool v) { SB("FactoryUndo", v); }
        public const string Sec_GridControl = "Editor";
        public static bool Get_GridControl() { return B("GridControl"); }
        public static void Set_GridControl(bool v) { SB("GridControl", v); }
        public const string Sec_KeepBlueprintDescription = "Interface";
        public static bool Get_KeepBlueprintDescription() { return B("KeepBlueprintDescription"); }
        public static void Set_KeepBlueprintDescription(bool v) { SB("KeepBlueprintDescription", v); }
        public const string Sec_LogisticsEditing = "Editor";
        public static bool Get_LogisticsEditing() { return B("LogisticsEditing"); }
        public static void Set_LogisticsEditing(bool v) { SB("LogisticsEditing", v); }
        public const string Sec_MirrorBlueprints = "Editor";
        public static bool Get_MirrorBlueprints() { return B("MirrorBlueprints"); }
        public static void Set_MirrorBlueprints(bool v) { SB("MirrorBlueprints", v); }
        public const string Sec_MoveBlueprintsByDrag = "Interface";
        public static bool Get_MoveBlueprintsByDrag() { return B("MoveBlueprintsByDrag"); }
        public static void Set_MoveBlueprintsByDrag(bool v) { SB("MoveBlueprintsByDrag", v); }
        public const string Sec_PasteLockedRecipes = "Editor";
        public static bool Get_PasteLockedRecipes() { return B("PasteLockedRecipes"); }
        public static void Set_PasteLockedRecipes(bool v) { SB("PasteLockedRecipes", v); }
        public const string Sec_PlantRotationStep = "Editor";
        public static bool Get_PlantRotationStep() { return B("PlantRotationStep"); }
        public static void Set_PlantRotationStep(bool v) { SB("PlantRotationStep", v); }
        public const string Sec_PreserveHandCopyTransform = "Editor";
        public static bool Get_PreserveHandCopyTransform() { return B("PreserveHandCopyTransform"); }
        public static void Set_PreserveHandCopyTransform(bool v) { SB("PreserveHandCopyTransform", v); }
        public const string Sec_ProtectPlacedDecorationsOnBuild = "Editor";
        public static bool Get_ProtectPlacedDecorationsOnBuild() { return B("ProtectPlacedDecorationsOnBuild"); }
        public static void Set_ProtectPlacedDecorationsOnBuild(bool v) { SB("ProtectPlacedDecorationsOnBuild", v); }
        public const string Sec_RecipeEditing = "Editor";
        public static bool Get_RecipeEditing() { return B("RecipeEditing"); }
        public static void Set_RecipeEditing(bool v) { SB("RecipeEditing", v); }
        public const string Sec_RememberBrowserFolder = "Interface";
        public static bool Get_RememberBrowserFolder() { return B("RememberBrowserFolder"); }
        public static void Set_RememberBrowserFolder(bool v) { SB("RememberBrowserFolder", v); }
        public const string Sec_ResetOnBuildModeExit = "Editor";
        public static bool Get_ResetOnBuildModeExit() { return B("ResetOnBuildModeExit"); }
        public static void Set_ResetOnBuildModeExit(bool v) { SB("ResetOnBuildModeExit", v); }
        public const string Sec_ShowKeyHints = "Interface";
        public static bool Get_ShowKeyHints() { return B("ShowKeyHints"); }
        public static void Set_ShowKeyHints(bool v) { SB("ShowKeyHints", v); }
        public const string Sec_ShowUndoClearedMessage = "Editor";
        public static bool Get_ShowUndoClearedMessage() { return B("ShowUndoClearedMessage"); }
        public static void Set_ShowUndoClearedMessage(bool v) { SB("ShowUndoClearedMessage", v); }
        public const string Sec_SizeAnchorEditing = "Editor";
        public static bool Get_SizeAnchorEditing() { return B("SizeAnchorEditing"); }
        public static void Set_SizeAnchorEditing(bool v) { SB("SizeAnchorEditing", v); }
        public const string Sec_TierEditing = "Editor";
        public static bool Get_TierEditing() { return B("TierEditing"); }
        public static void Set_TierEditing(bool v) { SB("TierEditing", v); }
        public const string Sec_UndoExcludeStations = "Editor";
        public static bool Get_UndoExcludeStations() { return B("UndoExcludeStations"); }
        public static void Set_UndoExcludeStations(bool v) { SB("UndoExcludeStations", v); }
        public const string Sec_UndoMaxHistory = "Editor";
        public static int Get_UndoMaxHistory() { return I("UndoMaxHistory"); }
        public static void Set_UndoMaxHistory(int v) { SI("UndoMaxHistory", v); }
    }
}
