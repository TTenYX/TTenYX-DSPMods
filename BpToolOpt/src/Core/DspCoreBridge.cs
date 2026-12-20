using System;
using System.Runtime.CompilerServices;
using BepInEx.Bootstrap;
using BpToolOpt.Config;
using BpToolOpt.Features;
using DSPCore;

namespace BpToolOpt.Core;

/// <summary>
/// Keeps every compile-time mention of DSPCore types in one place. The methods are
/// no-inline so a missing or older DSPCore build cannot fail the whole plugin's type load.
/// </summary>
internal static class DspCoreBridge
{
    internal const string DspCoreGuid = "org.dspmodding.dspcore";
    private const string TextPrefix = "TTenYX.DSP.BpToolOpt.settings.";
    private const string TitleKey = TextPrefix + "title";
    internal static bool OptionsRegistered { get; private set; }

    internal static void TryRegister(BpToolOptPlugin plugin)
    {
        if (!Chainloader.PluginInfos.ContainsKey(DspCoreGuid))
        {
            BpToolOptPlugin.Log.LogInfo("DSPCore is not loaded; settings page integration skipped; cfg mode continues.");
            return;
        }

        try { Register(plugin); }
        catch (Exception e)
        {
            BpToolOptPlugin.Log.LogWarning("DSPCore integration unavailable; cfg mode continues: " + Describe(e));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Register(BpToolOptPlugin plugin)
    {
        ModContext mod;
        try
        {
            mod = Bind(plugin);
        }
        catch (Exception e)
        {
            BpToolOptPlugin.Log.LogWarning("DSPCore binding unavailable (a DSPCore build with ModKind support is required); cfg mode continues: " + Describe(e));
            return;
        }

        try { TryRegisterKeyBinds(mod); }
        catch (Exception e)
        {
            BpToolOptPlugin.Log.LogWarning("DSPCore key-binding integration unavailable: " + Describe(e));
        }

        try { TryRegisterOptions(mod); }
        catch (Exception e)
        {
            BpToolOptPlugin.Log.LogWarning("DSPCore settings page unavailable (a DSPCore build with current Options API is required): " + Describe(e));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ModContext Bind(BpToolOptPlugin plugin)
    {
        return DspCore.Bind(plugin, ModKind.Standard);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TryRegisterKeyBinds(ModContext mod)
    {
        const string prefix = "TTenYX.DSP.BpToolOpt.key.";
        mod.Resources.Text(prefix + "Camera", "zhCN", "切换蓝图上帝视角");
        mod.Resources.Text(prefix + "Camera", "enUS", "Toggle blueprint god view");
        mod.Resources.Text(prefix + "LockLongitude", "zhCN", "锁定经度");
        mod.Resources.Text(prefix + "LockLongitude", "enUS", "Lock longitude axis");
        mod.Resources.Text(prefix + "LockLatitude", "zhCN", "锁定纬度");
        mod.Resources.Text(prefix + "LockLatitude", "enUS", "Lock latitude axis");
        mod.Resources.Text(prefix + "GridOffset", "zhCN", "设定网格捕捉偏移");
        mod.Resources.Text(prefix + "GridOffset", "enUS", "Set grid snap offset");
        mod.Resources.Text(prefix + "MirrorLongitude", "zhCN", "经向镜像");
        mod.Resources.Text(prefix + "MirrorLongitude", "enUS", "Mirror along longitude");
        mod.Resources.Text(prefix + "MirrorLatitude", "zhCN", "纬向镜像");
        mod.Resources.Text(prefix + "MirrorLatitude", "enUS", "Mirror along latitude");
        mod.Resources.Text(prefix + "Undo", "zhCN", "撤销工厂操作");
        mod.Resources.Text(prefix + "Undo", "enUS", "Undo factory action");
        mod.Resources.Text(prefix + "Redo", "zhCN", "重做工厂操作");
        mod.Resources.Text(prefix + "Redo", "enUS", "Redo factory action");
        mod.Resources.Text(prefix + "DragRemove", "zhCN", "切换框选拆除工具");
        mod.Resources.Text(prefix + "DragRemove", "enUS", "Toggle drag remove tool");
        mod.KeyBind("bptoolopt.camera", prefix + "Camera", "J", CameraFeature.Toggle, CoreKeyAction.Press, 2052, true);
        mod.KeyBind("bptoolopt.axis.longitude", prefix + "LockLongitude", "Ctrl+T", AxisGridFeature.ToggleLongitude, CoreKeyAction.Press, 2052, true);
        mod.KeyBind("bptoolopt.axis.latitude", prefix + "LockLatitude", "Ctrl+G", AxisGridFeature.ToggleLatitude, CoreKeyAction.Press, 2052, true);
        mod.KeyBind("bptoolopt.grid.offset", prefix + "GridOffset", "Ctrl+B", AxisGridFeature.ToggleGridOffset, CoreKeyAction.Press, 2052, true);
        mod.KeyBind("bptoolopt.mirror.longitude", prefix + "MirrorLongitude", "Shift+T", MirrorFeature.ToggleLongitude, CoreKeyAction.Press, 2052, true);
        mod.KeyBind("bptoolopt.mirror.latitude", prefix + "MirrorLatitude", "Shift+G", MirrorFeature.ToggleLatitude, CoreKeyAction.Press, 2052, true);
        mod.KeyBind("bptoolopt.undo", prefix + "Undo", "Ctrl+Z", UndoRedoFeature.Undo, CoreKeyAction.Press, 2052, true);
        mod.KeyBind("bptoolopt.redo", prefix + "Redo", "Shift+Z", UndoRedoFeature.Redo, CoreKeyAction.Press, 2052, true);
        mod.KeyBind("bptoolopt.dragremove", prefix + "DragRemove", "F3", DragRemoveFeature.Toggle, CoreKeyAction.Press, 2052, true);
        BpToolOptPlugin.Log.LogInfo("DSPCore key bindings registered: 9 (camera, axis x2, grid, mirror x2, undo, redo, drag remove).");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TryRegisterOptions(ModContext mod)
    {
        mod.SetDisplayName(TitleKey);
        mod.Resources.Text(TitleKey, "zhCN", "BpToolOpt");
        mod.Resources.Text(TitleKey, "enUS", "BpToolOpt");

        RegisterGroupText(mod, "interface", "界面", "Interface");
        RegisterGroupText(mod, "editor", "蓝图编辑", "Blueprint editor");

        for (int i = 0; i < ModConfig.All.Count; i++)
        {
            OptionDef def = ModConfig.All[i];
            mod.Resources.Text(NameKey(def), "zhCN", def.NameZh);
            mod.Resources.Text(NameKey(def), "enUS", def.NameEn);
            mod.Resources.Text(TipKey(def), "zhCN", def.TipZh);
            mod.Resources.Text(TipKey(def), "enUS", def.TipEn);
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

            var uiMeta = new OptionUi(null, NameKey(def))
            {
                Tooltip = TipKey(def),
                Order = def.Order
            };

            if (def.Entry is BepInEx.Configuration.ConfigEntry<bool> boolEntry)
            {
                section.BindExisting(boolEntry, uiMeta);
            }
            else if (def.Entry is BepInEx.Configuration.ConfigEntry<int> intEntry)
            {
                if (def.Max > def.Min)
                    section.BindExisting(intEntry, def.Min, def.Max, ui: uiMeta);
                else
                    section.BindExisting(intEntry, uiMeta);
            }
        }

        OptionsRegistered = true;
        BpToolOptPlugin.Log.LogInfo($"DSPCore settings page registered: {ModConfig.All.Count} options in 2 groups.");
    }

    private static void RegisterGroupText(ModContext mod, string suffix, string zh, string en)
    {
        // DSPCore's settings page is titled by the mod display name; these keys are
        // reserved for a future grouped page and make the intended labels explicit.
        mod.Resources.Text(TextPrefix + "group." + suffix, "zhCN", zh);
        mod.Resources.Text(TextPrefix + "group." + suffix, "enUS", en);
    }

    private static string NameKey(OptionDef def) => TextPrefix + "option." + def.Key + ".name";
    private static string TipKey(OptionDef def) => TextPrefix + "option." + def.Key + ".tip";

    private static string Describe(Exception e)
    {
        return e.GetType().Name + ": " + e.Message;
    }
}
