using System;
using System.Runtime.CompilerServices;
using BepInEx.Bootstrap;
using BlueprintPlus.Config;
using BlueprintPlus.Features;
using DSPCore;

namespace BlueprintPlus.Core;

/// <summary>
/// Keeps every compile-time mention of DSPCore types in one place. The methods are
/// no-inline so a missing or older DSPCore build cannot fail the whole plugin's type load.
/// </summary>
internal static class DspCoreBridge
{
    internal const string DspCoreGuid = "org.dspmodding.dspcore";
    private const string TextPrefix = "TTenYX.DSP.BlueprintPlus.settings.";
    private const string TitleKey = TextPrefix + "title";
    private static object _plantRotationKeyHandle;
    // Pure bool flags: safe to read from non-DSPCore code paths (never require DSPCore types).
    internal static readonly bool[] KeyRegistered = new bool[14];
    internal static bool BatchSettingsKeyRegistered => KeyRegistered[12];
    internal static bool QuickKeyRegistered => KeyRegistered[13];
    internal static bool QuickSaveRegistered { get; private set; }
    internal static bool DebugForcePlantRotationPressed = false;
    internal static bool DebugForcePlantRotationHeld = false;
    internal static bool OptionsRegistered { get; private set; }

    internal static void TryRegister(BlueprintPlusPlugin plugin)
    {
        if (!Chainloader.PluginInfos.ContainsKey(DspCoreGuid))
        {
            BlueprintPlusPlugin.Log.LogInfo("DSPCore is not loaded; settings page integration skipped; cfg mode and local hotkey fallback continue.");
            return;
        }

        try { Register(plugin); }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("DSPCore integration unavailable; cfg mode continues: " + Describe(e));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Register(BlueprintPlusPlugin plugin)
    {
        ModContext mod;
        try
        {
            mod = Bind(plugin);
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("DSPCore binding unavailable (a DSPCore build with ModKind support is required); cfg mode continues: " + Describe(e));
            return;
        }

        try { TryRegisterKeyBinds(mod); }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("DSPCore key-binding integration unavailable: " + Describe(e));
        }

        if (RuntimeState.WorldEditsAllowed)
        {
            try { RegisterQuickSave(mod); }
            catch (Exception e)
            {
                BlueprintPlusPlugin.Log.LogWarning("Quick blueprints are session-only; DSPCore save integration unavailable: " + Describe(e));
            }
        }

        try { TryRegisterOptions(mod); }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("DSPCore settings page unavailable (a DSPCore build with current Options API is required): " + Describe(e));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ModContext Bind(BlueprintPlusPlugin plugin)
    {
        return DspCore.Bind(plugin);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RegisterQuickSave(ModContext mod)
    {
        // Postload replaces the whole shelf; new games and missing blocks reset it.
        // A save written under the former BpToolOpt GUID is migrated once here.
        mod.Save(QuickBlueprintShelf.Export, QuickBlueprintShelf.Import,
            options => options.IntoOtherSave = () =>
            {
                if (!LegacyMigration.TryImportLegacyQuickShelf(BlueprintPlusPlugin.Log)) QuickBlueprintShelf.Reset();
            });
        QuickBlueprintShelf.ImportWarning = reason =>
            BlueprintPlusPlugin.Log?.LogWarning("Quick blueprints reset; invalid save block: " + reason);
        QuickSaveRegistered = true;
        BlueprintPlusPlugin.Log.LogInfo($"DSPCore quick blueprint save registered (per save, up to {QuickBlueprintShelf.MaxSlots} slots).");
        try { RegisterQuickSnapshot(); }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Quick blueprints will snapshot at export instead of before save: " + Describe(e));
        }
    }

    // DSPCore calls both callbacks on the saving thread, with vanilla export in
    // between. It owns the lifetime of this static handler and clears it on exit.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RegisterQuickSnapshot() => Lifecycle.OnBeforeSave(_ => QuickBlueprintShelf.BeforeSave());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TryRegisterKeyBinds(ModContext mod)
    {
        const string prefix = "TTenYX.DSP.BlueprintPlus.key.";
        TryBindOne(mod, 0, "blueprintplus.camera", prefix + "Camera", "切换蓝图上帝视角", "Toggle blueprint god view", "J", CameraFeature.Toggle);
        TryBindOne(mod, 1, "blueprintplus.axis.longitude", prefix + "LockLongitude", "锁定经度", "Lock longitude axis", "Ctrl+T", AxisGridFeature.ToggleLongitude);
        TryBindOne(mod, 2, "blueprintplus.axis.latitude", prefix + "LockLatitude", "锁定纬度", "Lock latitude axis", "Ctrl+G", AxisGridFeature.ToggleLatitude);
        TryBindOne(mod, 3, "blueprintplus.grid.offset", prefix + "GridOffset", "设定网格捕捉偏移", "Set grid snap offset", "Ctrl+B", AxisGridFeature.ToggleGridOffset);
        TryBindOne(mod, 4, "blueprintplus.mirror.longitude", prefix + "MirrorLongitude", "经向镜像", "Mirror along longitude", "Shift+T", MirrorFeature.ToggleLongitude);
        TryBindOne(mod, 5, "blueprintplus.mirror.latitude", prefix + "MirrorLatitude", "纬向镜像", "Mirror along latitude", "Shift+G", MirrorFeature.ToggleLatitude);
        TryBindOne(mod, 6, "blueprintplus.undo", prefix + "Undo", "撤销工厂操作", "Undo factory action", "Ctrl+Z", UndoRedoFeature.Undo);
        TryBindOne(mod, 7, "blueprintplus.redo", prefix + "Redo", "重做工厂操作", "Redo factory action", "Shift+Z", UndoRedoFeature.Redo);
        TryBindOne(mod, 8, "blueprintplus.dragremove", prefix + "DragRemove", "切换框选拆除工具", "Toggle drag remove tool", "F3", DragRemoveFeature.Toggle);
        TryBindOne(mod, 9, "blueprintplus.blueprint.dismantle", prefix + "DismantleSelected", "删除蓝图选中的建筑与植被", "Dismantle selected blueprint buildings and vegetation", "Ctrl+X", Features.BlueprintSelectionDismantleFeature.Trigger);
        TryBindOne(mod, 10, "blueprintplus.blueprint.selectall", prefix + "SelectAll", "蓝图复制全选（建筑、装饰与植被）", "Select all blueprint buildings, decorations and vegetation", "Alt+A", Features.BlueprintSelectAllFeature.Trigger);
        TryBindPlantRotationKey(mod, prefix + "RotatePlant90");
        TryBindOne(mod, 12, "blueprintplus.blueprint.batchsettings", prefix + "BatchSettings", "蓝图选区批量设置", "Batch settings for blueprint selection", "Ctrl+H", BlueprintBatchSettingsFeature.Trigger);
        if (RuntimeState.WorldEditsAllowed)
        {
            TryBindOne(mod, 13, "blueprintplus.blueprint.quick", prefix + "QuickBlueprints", "开关快速蓝图库", "Toggle Quick Blueprint Library", "Ctrl+O", QuickBlueprintFeature.Toggle);
        }
        BlueprintPlusPlugin.Log.LogInfo($"DSPCore key bindings registered: {CountRegisteredKeys()}/{HotkeyPlan.Count}; quick blueprints={QuickKeyRegistered}; remaining keys use local fallback.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TryBindOne(ModContext mod, int index, string id, string nameKey, string zh, string en, string defaultKey, Action callback)
    {
        try
        {
            mod.Localization.SetText(nameKey, "zhCN", zh);
            mod.Localization.SetText(nameKey, "enUS", en);
            KeyBindHandle handle = mod.BindKey(id, nameKey, defaultKey, callback, options =>
            {
                options.Action = CoreKeyAction.Press;
                options.ConflictGroup = 2052;
                options.CanOverride = true;
            });
            KeyRegistered[index] = handle != null;
        }
        catch (Exception e)
        {
            KeyRegistered[index] = false;
            BlueprintPlusPlugin.Log.LogWarning($"DSPCore key binding {id} failed; this key uses local fallback: {Describe(e)}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TryBindPlantRotationKey(ModContext mod, string nameKey)
    {
        const string id = "blueprintplus.plant.rotate90";
        try
        {
            mod.Localization.SetText(nameKey, "zhCN", "手植 90° 步进（植被与矿脉）");
            mod.Localization.SetText(nameKey, "enUS", "Step-rotate hand-planted vegetation and veins by 90°");
            KeyBindHandle handle = mod.BindKey(id, nameKey, "Alt+R",
                options =>
                {
                    options.Action = CoreKeyAction.Press;
                    options.ConflictGroup = 2052;
                    options.CanOverride = true;
                });
            _plantRotationKeyHandle = handle;
            KeyRegistered[11] = handle != null;
        }
        catch (Exception e)
        {
            _plantRotationKeyHandle = null;
            KeyRegistered[11] = false;
            BlueprintPlusPlugin.Log.LogWarning($"DSPCore key binding {id} failed; this key uses local fallback: {Describe(e)}");
        }
    }

    /// <summary>Pure bool-array count; safe to call without DSPCore loaded.</summary>
    internal static int CountRegisteredKeys()
    {
        int n = 0;
        for (int i = 0; i < KeyRegistered.Length; i++) if (KeyRegistered[i]) n++;
        return n;
    }

    /// <summary>
    /// Polls the Alt+R hand-plant step key. Kept in a NoInlining method so a
    /// missing DSPCore assembly never fails the type load of the polling callers.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool PollPlantRotationKey(out bool pressed, out bool held)
    {
        pressed = false;
        held = false;
        if (DebugForcePlantRotationPressed || DebugForcePlantRotationHeld)
        {
            pressed = DebugForcePlantRotationPressed;
            held = DebugForcePlantRotationHeld;
            return true;
        }
        KeyBindHandle handle = _plantRotationKeyHandle as KeyBindHandle;
        if (handle == null) return false;
        pressed = handle.WasPressed;
        held = handle.IsPressed;
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TryRegisterOptions(ModContext mod)
    {
        mod.SetDisplayName(TitleKey);
        mod.Localization.SetText(TitleKey, "zhCN", "BlueprintPlus");
        mod.Localization.SetText(TitleKey, "enUS", "BlueprintPlus");

        RegisterGroupText(mod, "interface", "界面", "Interface");
        RegisterGroupText(mod, "editor", "蓝图编辑", "Blueprint editor");

        for (int i = 0; i < ModConfig.All.Count; i++)
        {
            OptionDef def = ModConfig.All[i];
            mod.Localization.SetText(NameKey(def), "zhCN", def.NameZh);
            mod.Localization.SetText(NameKey(def), "enUS", def.NameEn);
            mod.Localization.SetText(TipKey(def), "zhCN", def.TipZh);
            mod.Localization.SetText(TipKey(def), "enUS", def.TipEn);
        }

        OptionSection ui = mod.OptionsSection(ModConfig.SectionInterface, TitleKey, 0, ModConfig.PageInterface).ShowInSettings();
        // Both config sections live on the same settings page. Registering two
        // pages with the same title showed the mod heading twice in DSPCore's
        // settings window; one page lists both sections in option Order.
        OptionSection editor = mod.OptionsSection(ModConfig.SectionEditor, TitleKey, 0, ModConfig.PageInterface).ShowInSettings();

        for (int i = 0; i < ModConfig.All.Count; i++)
        {
            OptionDef def = ModConfig.All[i];
            OptionSection section;
            switch (def.Section)
            {
                case ModConfig.SectionInterface: section = ui; break;
                case ModConfig.SectionEditor: section = editor; break;
                default: continue;
            }

            if (def.Entry is BepInEx.Configuration.ConfigEntry<bool> boolEntry)
            {
                section.BindExisting(boolEntry)
                    .DisplayName(NameKey(def))
                    .Tooltip(TipKey(def))
                    .Order(def.Order);
            }
            else if (def.Entry is BepInEx.Configuration.ConfigEntry<int> intEntry)
            {
                var entry = def.Max > def.Min
                    ? section.BindExisting(intEntry, def.Min, def.Max)
                    : section.BindExisting(intEntry);
                entry.DisplayName(NameKey(def))
                    .Tooltip(TipKey(def))
                    .Order(def.Order);
            }
        }

        OptionsRegistered = true;
        BlueprintPlusPlugin.Log.LogInfo($"DSPCore settings page registered: {ModConfig.All.Count} options in 2 groups.");
    }

    private static void RegisterGroupText(ModContext mod, string suffix, string zh, string en)
    {
        // DSPCore's settings page is titled by the mod display name; these keys are
        // reserved for a future grouped page and make the intended labels explicit.
        mod.Localization.SetText(TextPrefix + "group." + suffix, "zhCN", zh);
        mod.Localization.SetText(TextPrefix + "group." + suffix, "enUS", en);
    }

    private static string NameKey(OptionDef def) => TextPrefix + "option." + def.Key + ".name";
    private static string TipKey(OptionDef def) => TextPrefix + "option." + def.Key + ".tip";

    private static string Describe(Exception e)
    {
        return e.GetType().Name + ": " + e.Message;
    }
}
