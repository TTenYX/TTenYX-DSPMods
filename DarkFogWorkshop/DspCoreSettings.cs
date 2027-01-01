using System;
using System.Runtime.CompilerServices;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using DSPCore;

namespace DarkFogWorkshop
{
    /// <summary>
    /// 可选的 DSPCore 设置页接入。装了 DSPCore 时，把 DarkFogWorkshopConfig 里既有的
    /// 22 个 ConfigEntry 原样托管进原版设置窗口的「模组设置」页（四组分区 + 简短说明）；
    /// 没装 DSPCore 或接口不兼容时只记日志，黑雾工坊照常按 cfg 运行。
    /// </summary>
    internal static class DspCoreSettings
    {
        internal const string DspCoreGuid = "org.dspmodding.dspcore";
        private const string ModGuid = DarkFogWorkshop.PLUGIN_GUID;
        private const string KeyPrefix = "TTenYX.DarkFogWorkshop.settings.";

        private const string DisplayNameKey = KeyPrefix + "title";
        private const string MatricesGroupKey = KeyPrefix + "group.matrices";
        private const string MaterialsGroupKey = KeyPrefix + "group.materials";
        private const string InterfaceGroupKey = KeyPrefix + "group.interface";

        private const string GeneralPageId = ModGuid + ".settings.general";
        private const string MatricesPageId = ModGuid + ".settings.matrices";
        private const string MaterialsPageId = ModGuid + ".settings.materials";
        private const string InterfacePageId = ModGuid + ".settings.interface";

        private readonly struct TextRow
        {
            internal TextRow(string key, string zhName, string enName, string zhTip, string enTip)
            {
                Key = key;
                ZhName = zhName;
                EnName = enName;
                ZhTip = zhTip;
                EnTip = enTip;
            }

            internal string Key { get; }
            internal string ZhName { get; }
            internal string EnName { get; }
            internal string ZhTip { get; }
            internal string EnTip { get; }
        }

        private static readonly TextRow[] Texts =
        {
            new TextRow("ExchangeFactor", "兑换系数 X", "Exchange factor X",
                "每件材料所需点数 = X × 材料基础算力，最低 1 点", "Cost per item = X × base material points, minimum 1"),
            new TextRow("MatrixPointPerMinute", "基础算力 U（每分钟）", "Base rate U (per minute)",
                "Y=100% 时每分钟可用的算力，默认 7200", "Points per minute at Y = 100%; default 7200"),
            new TextRow("TechSpeedPercent", "固定转化速度 Y（%）", "Fixed tech speed Y (%)",
                "不使用存档研究速度时的 Y；100 即 100%", "Fixed Y when not using saved tech speed; 100 = 100%"),
            new TextRow("UseGameTechSpeed", "使用存档研究速度", "Use saved tech speed",
                "Y 取存档的矩阵转化算力速度倍率", "Y follows the saved research speed multiplier"),
            new TextRow("SpeedMultiplier", "产出倍率", "Production multiplier",
                "设为 0 只暂停生产，不会关闭元数据补仓。", "Zero stops production, not metadata refill."),
            new TextRow("AccumulatePartialPoints", "累积零头", "Accumulate partial points",
                "关闭后逐帧取整，可能只消耗矩阵而没有产出。", "Off: rounds down each tick and may waste matrices."),
            new TextRow("MetadataMatrixPerMinute", "每塔补仓上限（个/分钟）", "Refill limit per station (/min)",
                "调高后，所有已开启的塔都可能消耗更多元数据。", "Raising this can increase spending at all enabled stations."),
            new TextRow("VerboseLog", "逐槽位详细日志", "Verbose per-slot log",
                "每次兑换打印物品、数量、单价与产出", "Log item, count, price and output per conversion"),
            new TextRow("OutputSlotLimit", "参与兑换的最后一格", "Last output slot",
                "默认 6 表示第 2 至第 6 格，范围 2–20。", "Default 6 includes slots 2–6. Range: 2–20."),
            new TextRow("ElectromagneticMatrixPoints", "电磁矩阵算力", "Electromagnetic matrix points",
                "原版物品 6001 · 默认 50 点", "Vanilla item 6001 · default 50 points"),
            new TextRow("EnergyMatrixPoints", "能量矩阵算力", "Energy matrix points",
                "原版物品 6002 · 默认 100 点", "Vanilla item 6002 · default 100 points"),
            new TextRow("StructureMatrixPoints", "结构矩阵算力", "Structure matrix points",
                "原版物品 6003 · 默认 250 点", "Vanilla item 6003 · default 250 points"),
            new TextRow("InformationMatrixPoints", "信息矩阵算力", "Information matrix points",
                "原版物品 6004 · 默认 750 点", "Vanilla item 6004 · default 750 points"),
            new TextRow("GravityMatrixPoints", "引力矩阵算力", "Gravity matrix points",
                "原版物品 6005 · 默认 1500 点", "Vanilla item 6005 · default 1500 points"),
            new TextRow("UniverseMatrixPoints", "宇宙矩阵算力", "Universe matrix points",
                "原版物品 6006 · 默认 3000 点", "Vanilla item 6006 · default 3000 points"),
            new TextRow("EnergyFragmentPoints", "能量碎片算力", "Energy fragment points",
                "原版物品 5206 · 默认 50 点", "Vanilla item 5206 · default 50 points"),
            new TextRow("DarkFogMatrixPoints", "黑雾矩阵算力", "Dark Fog matrix points",
                "原版物品 5201 · 默认 150 点", "Vanilla item 5201 · default 150 points"),
            new TextRow("SiliconNeuronPoints", "硅基神经元算力", "Silicon neuron points",
                "原版物品 5202 · 默认 100 点", "Vanilla item 5202 · default 100 points"),
            new TextRow("NegentropySingularityPoints", "负熵奇点算力", "Negentropy singularity points",
                "原版物品 5204 · 默认 100 点", "Vanilla item 5204 · default 100 points"),
            new TextRow("MatterReassemblerPoints", "物质重组器算力", "Matter reassembler points",
                "原版物品 5203 · 默认 100 点", "Vanilla item 5203 · default 100 points"),
            new TextRow("CoreElementPoints", "核心素算力", "Core element points",
                "原版物品 5205 · 默认 300 点", "Vanilla item 5205 · default 300 points"),
            new TextRow("DiagnosticLog", "塔诊断日志", "Station diagnostic log",
                "每座塔每 2 秒写一次兑换判定，排查后关闭", "Station check log every 2 s; disable after diagnosing"),
        };

        /// <summary>
        /// 尝试把黑雾工坊的配置接入 DSPCore 设置页。没有 DSPCore / 接口不兼容时静默降级（只记一行日志）。
        /// </summary>
        internal static void TryRegister(DarkFogWorkshop plugin)
        {
            try
            {
                if (!Chainloader.PluginInfos.ContainsKey(DspCoreGuid))
                {
                    DarkFogWorkshop.Log.LogInfo("DSPCore not loaded; in-game settings page skipped (cfg-only mode).");
                    return;
                }

                Register(plugin);
                DarkFogWorkshop.Log.LogInfo("DSPCore settings page registered: 22 options in 4 groups.");
            }
            catch (Exception e)
            {
                DarkFogWorkshop.Log.LogWarning(
                    "DSPCore settings page unavailable (needs the DSPCore 0.3.0 Options API); " +
                    "cfg-only mode continues: " + e.GetType().Name + ": " + e.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Register(DarkFogWorkshop plugin)
        {
            ModContext mod = DspCore.Bind(plugin);
            RegisterTexts(mod);
            mod.SetDisplayName(DisplayNameKey);

            OptionSection general = mod.OptionsSection(ModConfig.SectionGeneral, DisplayNameKey, 0, GeneralPageId).ShowInSettings();
            OptionSection matrices = mod.OptionsSection(ModConfig.SectionMatrices, MatricesGroupKey, 10, MatricesPageId).ShowInSettings();
            OptionSection materials = mod.OptionsSection(ModConfig.SectionMaterials, MaterialsGroupKey, 20, MaterialsPageId).ShowInSettings();
            OptionSection ui = mod.OptionsSection(ModConfig.SectionUi, InterfaceGroupKey, 30, InterfacePageId).ShowInSettings();

            Bind(general, ModConfig.ExchangeFactor, "ExchangeFactor", 10);
            Bind(general, ModConfig.MatrixPointPerMinute, "MatrixPointPerMinute", 20);
            Bind(general, ModConfig.TechSpeedPercent, "TechSpeedPercent", 30);
            Bind(general, ModConfig.UseGameTechSpeed, "UseGameTechSpeed", 40);
            Bind(general, ModConfig.SpeedMultiplier, "SpeedMultiplier", 50);
            Bind(general, ModConfig.AccumulatePartialPoints, "AccumulatePartialPoints", 60);
            Bind(general, ModConfig.MetadataMatrixPerMinute, "MetadataMatrixPerMinute", 70);
            Bind(general, ModConfig.VerboseLog, "VerboseLog", 80);
            Bind(general, ModConfig.OutputSlotLimit, "OutputSlotLimit", 90);

            Bind(matrices, ModConfig.ElectromagneticMatrixPoints, "ElectromagneticMatrixPoints", 10);
            Bind(matrices, ModConfig.EnergyMatrixPoints, "EnergyMatrixPoints", 20);
            Bind(matrices, ModConfig.StructureMatrixPoints, "StructureMatrixPoints", 30);
            Bind(matrices, ModConfig.InformationMatrixPoints, "InformationMatrixPoints", 40);
            Bind(matrices, ModConfig.GravityMatrixPoints, "GravityMatrixPoints", 50);
            Bind(matrices, ModConfig.UniverseMatrixPoints, "UniverseMatrixPoints", 60);

            Bind(materials, ModConfig.EnergyFragmentPoints, "EnergyFragmentPoints", 10);
            Bind(materials, ModConfig.DarkFogMatrixPoints, "DarkFogMatrixPoints", 20);
            Bind(materials, ModConfig.SiliconNeuronPoints, "SiliconNeuronPoints", 30);
            Bind(materials, ModConfig.NegentropySingularityPoints, "NegentropySingularityPoints", 40);
            Bind(materials, ModConfig.MatterReassemblerPoints, "MatterReassemblerPoints", 50);
            Bind(materials, ModConfig.CoreElementPoints, "CoreElementPoints", 60);

            Bind(ui, ModConfig.DiagnosticLog, "DiagnosticLog", 10);
        }

        private static void RegisterTexts(ModContext mod)
        {
            mod.Localization.SetText(DisplayNameKey, "zhCN", "黑雾工坊");
            mod.Localization.SetText(DisplayNameKey, "enUS", "Dark Fog Workshop");
            mod.Localization.SetText(MatricesGroupKey, "zhCN", "科学矩阵算力");
            mod.Localization.SetText(MatricesGroupKey, "enUS", "Science Matrix Points");
            mod.Localization.SetText(MaterialsGroupKey, "zhCN", "黑雾材料算力");
            mod.Localization.SetText(MaterialsGroupKey, "enUS", "Dark Fog Material Points");
            mod.Localization.SetText(InterfaceGroupKey, "zhCN", "界面");
            mod.Localization.SetText(InterfaceGroupKey, "enUS", "Interface");

            foreach (TextRow row in Texts)
            {
                mod.Localization.SetText(NameKey(row.Key), "zhCN", row.ZhName);
                mod.Localization.SetText(NameKey(row.Key), "enUS", row.EnName);
                mod.Localization.SetText(TipKey(row.Key), "zhCN", row.ZhTip);
                mod.Localization.SetText(TipKey(row.Key), "enUS", row.EnTip);
            }
        }

        private static void Bind<T>(OptionSection section, ConfigEntry<T> entry, string configKey, int order)
        {
            // 只改展示元数据；section/key/value/default/range 全部来自既有 ConfigEntry。
            section.BindExisting(entry)
                .DisplayName(NameKey(configKey))
                .Tooltip(TipKey(configKey))
                .Order(order);
        }

        private static string NameKey(string configKey) => KeyPrefix + "option." + configKey + ".name";
        private static string TipKey(string configKey) => KeyPrefix + "option." + configKey + ".tip";
    }
}
