using BepInEx.Configuration;

namespace SmartWarningIcons
{
    /// <summary>
    /// 矿脉枯竭警告：矿机所采矿脉量低于阈值时显示「即将减产」。
    /// 支持按矿脉总量（默认）或单矿点最小量判断；只作用于真正的矿脉矿机，抽水机/抽油机不误报。
    /// 矿物利用达到 390 级或资源无限时，可自动不再显示该图标。
    /// 扫描改为固定切片 + 缓存重写，避免每帧遍历整个矿机池。
    /// </summary>
    internal static class VeinDepletionSign
    {
        // 原版矿物利用是 3606 号无限级科技，每级把采矿消耗系数乘小一步（UnlockFunction 20）。
        private const int VeinUtilizationTechId = 3606;
        private const int HideUtilizationLevel = 390;
        private const int MinerSlice = 256;

        private static ConfigEntry<bool> _enable;
        private static ConfigEntry<bool> _useTotal;
        private static ConfigEntry<long> _threshold;
        private static ConfigEntry<bool> _followVanilla;
        private static ConfigEntry<bool> _hideAtHighUtilization;
        private static int _scanCursor = 1;

        internal static void Init(ConfigFile config)
        {
            _enable = config.Bind(
                "VeinDepletion",
                "Enable",
                true,
                "Take over the vein-depletion warning so its threshold and amount mode follow this mod's config.\n" +
                "接管矿脉枯竭警告，使阈值与判断方式按本插件配置生效。");

            _useTotal = config.Bind(
                "VeinDepletion",
                "UseTotalVeinAmount",
                true,
                "true = sum the amount over every vein spot the miner covers; false = use the single smallest vein spot.\n" +
                "true = 按矿机覆盖的所有矿点总量判断；false = 按单个最小矿点的量判断。");

            _followVanilla = config.Bind(
                "VeinDepletion",
                "FollowVanillaThreshold",
                true,
                "Follow the game's own threshold, which scales with the save's resource multiplier and Vein Utilization (default). Turn off to use WarnThreshold as a fixed value.\n" +
                "跟随原版阈值：随存档资源倍率与「矿物利用」等级动态缩放（默认）。关闭后使用 WarnThreshold 固定值。");

            _threshold = config.Bind(
                "VeinDepletion",
                "WarnThreshold",
                1000L,
                "Only used when FollowVanillaThreshold is off: show the cut-production-soon sign when the compared amount is below this value.\n" +
                "仅当 FollowVanillaThreshold 关闭时使用：判断量低于该值时显示「即将减产」警告。");

            _hideAtHighUtilization = config.Bind(
                "VeinDepletion",
                "HideAtHighUtilization",
                true,
                "Hide the vein-depletion sign once Vein Utilization reaches level 390 or resources are infinite.\n" +
                "矿物利用达到 390 级或资源无限时，不再显示「即将减产」图标。");
        }

        internal static bool Enabled => _enable != null && _enable.Value;

        internal static void ResetScan()
        {
            _scanCursor = 1;
        }

        internal static void ScanMinersSlice(FactorySystem fs)
        {
            if (fs.minerPool == null) return;
            var signPool = fs.factory.entitySignPool;
            var veinPool = fs.factory.veinPool;
            if (signPool == null || veinPool == null) return;

            var limit = System.Math.Min(fs.minerCursor, fs.minerPool.Length);
            if (limit <= 1)
            {
                _scanCursor = 1;
                return;
            }

            var useTotal = _useTotal != null && _useTotal.Value;
            var threshold = CurrentThreshold();

            // 满级矿物利用或无限资源下，耗尽警告失去意义；整帧把原版写下的 sign 7 清成正常。
            var hideAll = _hideAtHighUtilization != null && _hideAtHighUtilization.Value && VeinWarningIsMeaningless();

            var cursor = _scanCursor;
            if (cursor < 1 || cursor >= limit) cursor = 1;
            var end = System.Math.Min(limit, cursor + MinerSlice);
            for (; cursor < end; cursor++)
            {
                ref var miner = ref fs.minerPool[cursor];
                if (miner.id != cursor) continue;
                var entityId = miner.entityId;
                if (entityId <= 0 || entityId >= signPool.Length) continue;

                ref var sign = ref signPool[entityId].signType;
                if (miner.type != EMinerType.Vein)
                {
                    OutputPileSign.ForgetMiner(entityId);
                    continue;
                }

                // 原版 1-3 是电力优先；其它专用状态不动，也不缓存。
                if (sign != SignData.NONE && sign != SignData.CUT_PRODUCTION_SOON)
                {
                    OutputPileSign.ForgetMiner(entityId);
                    continue;
                }

                long amount;
                if (useTotal)
                {
                    miner.GetTotalVeinAmount(veinPool);
                    amount = miner.totalVeinAmount;
                }
                else
                {
                    // 另一台矿机也可能挖低共享矿点，不等本机下一次扣矿才刷新缓存。
                    miner.GetMinimumVeinAmount(fs.factory, veinPool);
                    amount = miner.minimumVeinAmount;
                }

                if (!hideAll && amount < threshold)
                {
                    OutputPileSign.SetMinerSign(entityId, SignData.CUT_PRODUCTION_SOON, signPool);
                }
                else
                {
                    // 自定义阈值高于原版时，需要持续压制原版 7；SetMinerSign(0) 会加入静音表。
                    OutputPileSign.SetMinerSign(entityId, SignData.NONE, signPool);
                }
            }

            _scanCursor = end >= limit ? 1 : end;
        }

        private static bool VeinWarningIsMeaningless()
        {
            var data = GameMain.data;
            if (data?.gameDesc?.isInfiniteResource == true)
                return true;
            var history = data?.history;
            // 空历史对象没有 techStates 字典，history.TechState 会空引用，先行保护。
            return history?.techStates != null &&
                history.TechState(VeinUtilizationTechId).curLevel >= HideUtilizationLevel;
        }

        /// <summary>Same formula the vanilla miner warning uses: 1000 × f(resourceMultiplier) × g(miningCostRate).</summary>
        private static long CurrentThreshold()
        {
            if (_followVanilla == null || !_followVanilla.Value)
                return _threshold != null ? _threshold.Value : 1000L;
            try
            {
                var desc = GameMain.data != null ? GameMain.data.gameDesc : null;
                var history = GameMain.history;
                if (desc != null && history != null)
                    return MinerComponent.InsufficientWarningThresAmount(desc.resourceMultiplier, history.miningCostRate);
            }
            catch (System.Exception)
            {
                // Fall back to the fixed value while the save/history is still loading.
            }
            return _threshold != null ? _threshold.Value : 1000L;
        }
    }
}
