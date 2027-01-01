using BepInEx.Configuration;

namespace DarkFogWorkshop
{
    /// <summary>
    /// 全部数值都可在 BepInEx\config\TTenYX.DSP.DarkFogWorkshop.cfg 中调整。
    /// 除兑换系数 X 外，其余均为正整数（X 允许小数）。
    /// </summary>
    internal static class ModConfig
    {
        /// <summary>兑换系数 X：材料单价 = X × 黑雾材料基础算力，允许小数，&gt;0。</summary>
        internal static ConfigEntry<double> ExchangeFactor;
        /// <summary>矩阵转化算力速度 U（**每分钟**算力口径）。</summary>
        internal static ConfigEntry<int> MatrixPointPerMinute;
        /// <summary>矩阵转化算力速度 Y 的默认值（百分比，100 = 100%）。</summary>
        internal static ConfigEntry<int> TechSpeedPercent;
        /// <summary>true：Y 取存档的矩阵转化算力速度；false：用 TechSpeedPercent。</summary>
        internal static ConfigEntry<bool> UseGameTechSpeed;
        /// <summary>调试倍率，默认 1；&gt;1 会成倍放大每分钟算力。</summary>
        internal static ConfigEntry<double> SpeedMultiplier;
        /// <summary>每帧算力买不起 1 个矩阵时，是否攒零头凑够 1 个。</summary>
        internal static ConfigEntry<bool> AccumulatePartialPoints;
        /// <summary>元数据自动兑换科学矩阵的速率（个/分钟），默认 600。</summary>
        internal static ConfigEntry<int> MetadataMatrixPerMinute;
        /// <summary>详细诊断日志（逐槽位）。</summary>
        internal static ConfigEntry<bool> VerboseLog;

        /* ---- 科学矩阵算力 ---- */
        internal static ConfigEntry<int> ElectromagneticMatrixPoints;
        internal static ConfigEntry<int> EnergyMatrixPoints;
        internal static ConfigEntry<int> StructureMatrixPoints;
        internal static ConfigEntry<int> InformationMatrixPoints;
        internal static ConfigEntry<int> GravityMatrixPoints;
        internal static ConfigEntry<int> UniverseMatrixPoints;

        /* ---- 黑雾材料算力 ---- */
        internal static ConfigEntry<int> EnergyFragmentPoints;
        internal static ConfigEntry<int> DarkFogMatrixPoints;
        internal static ConfigEntry<int> SiliconNeuronPoints;
        internal static ConfigEntry<int> NegentropySingularityPoints;
        internal static ConfigEntry<int> MatterReassemblerPoints;
        internal static ConfigEntry<int> CoreElementPoints;

        /* ---- 其它 ---- */
        /// <summary>参与兑换的材料槽位上限（格号，2 = 只到第 2 格）。</summary>
        internal static ConfigEntry<int> OutputSlotLimit;
        internal static ConfigEntry<bool> DiagnosticLog;

        internal const string SectionGeneral = "1. 通用";
        internal const string SectionMatrices = "2. 科学矩阵算力";
        internal const string SectionMaterials = "3. 黑雾材料算力";
        internal const string SectionUi = "4. 界面";

        internal static void Bind(ConfigFile config)
        {
            const string general = SectionGeneral;
            const string matrices = SectionMatrices;
            const string materials = SectionMaterials;
            const string ui = SectionUi;

            ExchangeFactor = config.Bind(general, "ExchangeFactor", 1.0, new ConfigDescription(
                "材料单价 = X × 基础算力，最低 1 点。X 越大，相同矩阵能换的材料越少。 / Cost = X × base points, minimum 1. Higher X yields fewer items.\n" +
                "默认 1 个宇宙矩阵可换 10 个核心素或 60 个能量碎片。 / By default one Universe Matrix buys 10 cores or 60 fragments.",
                new AcceptableValueRange<double>(0.0001, 1000000.0)));

            MatrixPointPerMinute = config.Bind(general, "MatrixPointPerMinute", 7200, new ConfigDescription(
                "每个未满材料槽每分钟的算力 = U × 研究速度倍率 × 调试倍率。 / Points per open slot per minute = U × research speed × speed multiplier.",
                new AcceptableValueRange<int>(1, 100000000)));

            TechSpeedPercent = config.Bind(general, "TechSpeedPercent", 100, new ConfigDescription(
                "不读取存档研究速度时使用的百分比，100 表示 1 倍。 / Fixed research speed when UseGameTechSpeed is off; 100 means 1×.",
                new AcceptableValueRange<int>(1, 100000000)));

            UseGameTechSpeed = config.Bind(general, "UseGameTechSpeed", true, new ConfigDescription(
                "使用存档的研究速度，关闭则使用固定百分比。 / Use research speed from this save instead of TechSpeedPercent.", null));

            SpeedMultiplier = config.Bind(general, "SpeedMultiplier", 1.0, new ConfigDescription(
                "产出倍率，0 暂停产出，不关闭独立补仓。 / Production multiplier. Zero stops production, not metadata refill.",
                new AcceptableValueRange<double>(0.0, 1000000.0)));

            AccumulatePartialPoints = config.Bind(general, "AccumulatePartialPoints", true, new ConfigDescription(
                "保留不足一颗矩阵的进度和各材料槽已付的余款。关闭后逐帧取整，可能只消耗不产出。 / Carry matrix fractions and paid slot credit. Disabling this rounds down every tick and can waste input.", null));

            MetadataMatrixPerMinute = config.Bind(general, "MetadataMatrixPerMinute", 600, new ConfigDescription(
                "每个已开启的塔每分钟最多补入的矩阵数。调高后所有已开启的塔都可能消耗更多元数据；先为在途矩阵留位。 / Per-station limit per minute. Raising it can increase spending at all enabled stations. Incoming matrices reserve space.",
                new AcceptableValueRange<int>(1, 1000000)));

            VerboseLog = config.Bind(general, "VerboseLog", false, new ConfigDescription(
                "逐槽记录兑换明细，排查后关闭。 / Log per-slot conversions. Disable after troubleshooting.", null));

            ElectromagneticMatrixPoints = BindPoints(config, matrices, "ElectromagneticMatrix", 50, "电磁矩阵 (6001)");
            EnergyMatrixPoints = BindPoints(config, matrices, "EnergyMatrix", 100, "能量矩阵 (6002)");
            StructureMatrixPoints = BindPoints(config, matrices, "StructureMatrix", 250, "结构矩阵 (6003)");
            InformationMatrixPoints = BindPoints(config, matrices, "InformationMatrix", 750, "信息矩阵 (6004)");
            GravityMatrixPoints = BindPoints(config, matrices, "GravityMatrix", 1500, "引力矩阵 (6005)");
            UniverseMatrixPoints = BindPoints(config, matrices, "UniverseMatrix", 3000, "宇宙矩阵 (6006)");

            EnergyFragmentPoints = BindPoints(config, materials, "EnergyFragment", 50, "能量碎片 (5206)");
            DarkFogMatrixPoints = BindPoints(config, materials, "DarkFogMatrix", 150, "黑雾矩阵 (5201)");
            SiliconNeuronPoints = BindPoints(config, materials, "SiliconNeuron", 100, "硅基神经元 (5202)");
            NegentropySingularityPoints = BindPoints(config, materials, "NegentropySingularity", 100, "负熵奇点 (5204)");
            MatterReassemblerPoints = BindPoints(config, materials, "MatterReassembler", 100, "物质重组器 (5203)");
            CoreElementPoints = BindPoints(config, materials, "CoreElement", 300, "核心素 (5205)");

            OutputSlotLimit = config.Bind(general, "OutputSlotLimit", 6, new ConfigDescription(
                "参与兑换的最后一格，含该格；默认第 2 至第 6 格。 / Last output slot (inclusive); default is slots 2–6.",
                new AcceptableValueRange<int>(2, 20)));

            DiagnosticLog = config.Bind(ui, "DiagnosticLog", false, new ConfigDescription(
                "每 2 游戏秒记录各塔的兑换判定。 / Log station checks every two simulation seconds.", null));
        }
        private static ConfigEntry<int> BindPoints(ConfigFile config, string section, string key, int value, string label)
        {
            return config.Bind(section, key, value, new ConfigDescription(
                $"{label} 的算力，必须为正整数。 / {key} point value, positive integers only.",
                new AcceptableValueRange<int>(1, 100000000)));
        }
    }
}
