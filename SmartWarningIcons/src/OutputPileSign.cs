using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;

namespace SmartWarningIcons
{
    /// <summary>
    /// 原版在每个工厂逻辑帧把所有“不工作/缺料”设备写成通用 sign（0/6），
    /// 我们的 25/31 会被下一帧覆盖，所以旧实现必须每帧全量遍历所有设备重写。
    /// 这里改成两段式：
    ///   1) 增量发现：每个逻辑帧只检查一个固定切片（assembler/lab/miner 各一段），
    ///      把“当前应显示自定义图标”的 entityId 收进缓存；
    ///   2) 缓存重写：原版写完后，只把缓存里那些仍处于 6/7/25/31 的实体重新写回，
    ///      不再遍历整个工厂。
    /// 这样单帧成本从 O(全部设备) 降到 O(切片 + 自定义图标数量)，图标最多延迟一遍切片。
    /// </summary>
    internal static class OutputPileSign
    {
        private const int AssemblerSlice = 4096;
        private const int LabSlice = 512;

        private static ConfigEntry<bool> _enable;

        // entityId -> 自定义 sign（25/31，或矿机的 7）
        private static readonly Dictionary<int, uint> Cached = new Dictionary<int, uint>();
        private static readonly HashSet<int> MutedMiners = new HashSet<int>();
        private static readonly List<int> RemoveList = new List<int>();
        private static FactorySystem _scanFactory;
        private static int _assemblerCursor = 1;
        private static int _labCursor = 1;

        internal static void Init(ConfigFile config)
        {
            _enable = config.Bind(
                "OutputPile",
                "Enable",
                true,
                "Show the yellow warning only when production stalls because a finished batch cannot fit in the output buffer.\n" +
                "产物缓冲区装不下已完成的一批产物，导致建筑停工时，才显示黄色「产物堆砌」图标。");
        }

        private static bool CustomEnabled(bool red, bool yellow) =>
            (red || yellow) && SignIcons.HealAtlas();

        private static void ScanAssemblers(FactorySystem fs, int currentTech, bool red, bool yellow)
        {
            if (fs.assemblerPool == null) return;
            var signPool = fs.factory.entitySignPool;
            if (signPool == null) return;
            var limit = Math.Min(fs.assemblerCursor, fs.assemblerPool.Length);
            if (limit <= 1)
            {
                _assemblerCursor = 1;
                return;
            }

            var cursor = _assemblerCursor;
            if (cursor < 1 || cursor >= limit) cursor = 1;
            var end = Math.Min(limit, cursor + AssemblerSlice);
            for (; cursor < end; cursor++)
            {
                ref var machine = ref fs.assemblerPool[cursor];
                if (machine.id != cursor) continue;
                var entityId = machine.entityId;
                if (entityId <= 0 || entityId >= signPool.Length)
                {
                    Cached.Remove(entityId);
                    continue;
                }

                var current = signPool[entityId].signType;
                var desired = machine.recipeId > 0
                    ? EvaluateProductionSign(current, machine.recipeExecuteData, machine.time, machine.replicating,
                        machine.served, red, yellow)
                    : 0u;
                Apply(entityId, desired, signPool);
            }

            _assemblerCursor = end >= limit ? 1 : end;
        }

        private static void ScanLabs(FactorySystem fs, int currentTech, bool red, bool yellow)
        {
            if (fs.labPool == null) return;
            var signPool = fs.factory.entitySignPool;
            if (signPool == null) return;
            var limit = Math.Min(fs.labCursor, fs.labPool.Length);
            if (limit <= 1)
            {
                _labCursor = 1;
                return;
            }

            var cursor = _labCursor;
            if (cursor < 1 || cursor >= limit) cursor = 1;
            var end = Math.Min(limit, cursor + LabSlice);
            for (; cursor < end; cursor++)
            {
                ref var lab = ref fs.labPool[cursor];
                if (lab.id != cursor) continue;
                var entityId = lab.entityId;
                if (entityId <= 0 || entityId >= signPool.Length)
                {
                    Cached.Remove(entityId);
                    continue;
                }

                var current = signPool[entityId].signType;
                uint desired;
                if (lab.researchMode)
                {
                    desired = red && currentTech > 0 && lab.techId == currentTech && !lab.replicating &&
                              CanEvaluate(current) && HasShortage(lab.matrixServed, LabComponent.matrixPoints)
                        ? SignIcons.SignTypeInsufficientInput
                        : 0u;
                }
                else if (lab.recipeId > 0)
                {
                    desired = EvaluateProductionSign(current, lab.recipeExecuteData, lab.time, lab.replicating,
                        lab.served, red, yellow);
                }
                else
                {
                    desired = 0u;
                }

                Apply(entityId, desired, signPool);
            }

            _labCursor = end >= limit ? 1 : end;
        }

        private static uint EvaluateProductionSign(uint sign, RecipeExecuteData recipe, int time, bool replicating,
            int[] served, bool red, bool yellow)
        {
            // 自定义图标可以被下一轮增量扫描重新评估；电力(1-3)和其它原版专用图标不覆盖。
            if (!CanEvaluate(sign) || replicating || recipe == null || recipe.timeSpend <= 0)
                return 0u;

            // 原版出料失败会停在完成线上；若只是缺下一轮原料，原版会把进度归零。
            // 不重复实现各类设备各自的出料容量判断，也不以存量预测停工。
            if (time >= recipe.timeSpend)
                return yellow ? SignIcons.SignTypeOutputPile : 0u;
            if (red && HasShortage(served, recipe.requireCounts))
                return SignIcons.SignTypeInsufficientInput;
            return 0u;
        }

        private static bool CanEvaluate(uint sign) =>
            sign == SignData.NONE || sign == SignData.NOT_WORKING ||
            sign == SignIcons.SignTypeOutputPile || sign == SignIcons.SignTypeInsufficientInput;

        private static bool HasShortage(int[] served, int[] counts)
        {
            if (served == null || counts == null || served.Length != counts.Length)
                return false;
            for (var i = 0; i < counts.Length; i++)
                if (counts[i] > 0 && served[i] < counts[i])
                    return true;
            return false;
        }

        /// <summary>发现阶段：只缓存/写自定义图标；0 表示让原版继续显示它自己的 sign。</summary>
        private static void Apply(int entityId, uint desired, SignData[] signPool)
        {
            if (entityId <= 0 || signPool == null || entityId >= signPool.Length) return;
            if (desired == 0u)
            {
                Cached.Remove(entityId);
                return;
            }

            Cached[entityId] = desired;
            if (signPool[entityId].signType != desired)
                signPool[entityId].signType = desired;
        }

        internal static void SetCachedSign(int entityId, uint sign, SignData[] signPool)
        {
            if (entityId <= 0 || signPool == null || entityId >= signPool.Length) return;
            Cached[entityId] = sign;
            if (signPool[entityId].signType != sign)
                signPool[entityId].signType = sign;
        }

        internal static void RemoveCachedSign(int entityId)
        {
            if (entityId > 0) Cached.Remove(entityId);
        }

        /// <summary>
        /// 矿机的自定义阈值需要主动压制原版 7：desired=7 缓存重写，desired=0 进入“静音表”，
        /// 每个逻辑帧把原版又写回来的 7 清成 0。否则切片扫描会被下一帧原版覆盖。
        /// </summary>
        internal static void SetMinerSign(int entityId, uint desired, SignData[] signPool)
        {
            if (entityId <= 0 || signPool == null || entityId >= signPool.Length) return;
            if (desired == SignData.CUT_PRODUCTION_SOON)
            {
                MutedMiners.Remove(entityId);
                Cached[entityId] = desired;
                if (signPool[entityId].signType != desired)
                    signPool[entityId].signType = desired;
                return;
            }

            Cached.Remove(entityId);
            MutedMiners.Add(entityId);
            var current = signPool[entityId].signType;
            if (current == SignData.NONE || current == SignData.CUT_PRODUCTION_SOON)
            {
                if (current != SignData.NONE) signPool[entityId].signType = SignData.NONE;
            }
        }

        internal static void ForgetMiner(int entityId)
        {
            if (entityId <= 0) return;
            Cached.Remove(entityId);
            MutedMiners.Remove(entityId);
        }

        private static void ReassertCached(FactorySystem fs, bool red, bool yellow, bool vein, bool customAllowed)
        {
            if (Cached.Count == 0 && MutedMiners.Count == 0) return;
            var signPool = fs.factory.entitySignPool;
            if (signPool == null)
            {
                Cached.Clear();
                MutedMiners.Clear();
                return;
            }

            RemoveList.Clear();
            foreach (var pair in Cached)
            {
                var entityId = pair.Key;
                var desired = pair.Value;
                if (entityId <= 0 || entityId >= signPool.Length)
                {
                    RemoveList.Add(entityId);
                    continue;
                }
                // A demolished entity goes through SetEmpty, which clears signType and w.
                // Without this check the cached 25/31 keeps being written and the icon
                // appears on whatever entity reuses the id (belt, pole, ...).
                if (signPool[entityId].w <= 0f)
                {
                    RemoveList.Add(entityId);
                    continue;
                }

                var custom = desired == SignIcons.SignTypeOutputPile || desired == SignIcons.SignTypeInsufficientInput;
                if (custom && (!customAllowed ||
                               (desired == SignIcons.SignTypeOutputPile && !yellow) ||
                               (desired == SignIcons.SignTypeInsufficientInput && !red)))
                {
                    RemoveList.Add(entityId);
                    continue;
                }
                if (desired == SignData.CUT_PRODUCTION_SOON && !vein)
                {
                    RemoveList.Add(entityId);
                    continue;
                }

                var current = signPool[entityId].signType;
                if (desired == SignData.CUT_PRODUCTION_SOON)
                {
                    // 矿机的 7 是原版值；矿量恢复时由增量扫描/原版写 0。
                    if (current == SignData.NONE || current == SignData.CUT_PRODUCTION_SOON)
                    {
                        if (current != desired) signPool[entityId].signType = desired;
                    }
                    else
                        RemoveList.Add(entityId);
                    continue;
                }

                // 自定义 25/31 可覆盖原版“不工作”6，也容忍原版短暂写 0（避免自定义图标闪回），
                // 但电力 1-3、无配方 4、无设置 5 等专用状态必须立即交还原版。
                if (current == SignData.NONE ||
                    current == SignData.NOT_WORKING ||
                    current == SignIcons.SignTypeOutputPile ||
                    current == SignIcons.SignTypeInsufficientInput)
                {
                    if (current != desired) signPool[entityId].signType = desired;
                }
                else
                    RemoveList.Add(entityId);
            }

            for (var i = 0; i < RemoveList.Count; i++) Cached.Remove(RemoveList[i]);

            if (!vein)
            {
                MutedMiners.Clear();
                return;
            }

            // 原版每帧把矿量足够的矿机重新写成 7；静音表必须在原版之后再次清 0。
            if (MutedMiners.Count > 0)
            {
                RemoveList.Clear();
                foreach (var entityId in MutedMiners)
                {
                    if (entityId <= 0 || entityId >= signPool.Length)
                    {
                        RemoveList.Add(entityId);
                        continue;
                    }
                    if (signPool[entityId].w <= 0f)
                    {
                        RemoveList.Add(entityId);
                        continue;
                    }
                    var current = signPool[entityId].signType;
                    if (current == SignData.NONE || current == SignData.CUT_PRODUCTION_SOON)
                    {
                        if (current != SignData.NONE) signPool[entityId].signType = SignData.NONE;
                    }
                    else
                    {
                        // 电力/其它专用状态优先，停止压制。
                        RemoveList.Add(entityId);
                    }
                }
                for (var i = 0; i < RemoveList.Count; i++) MutedMiners.Remove(RemoveList[i]);
            }
        }

        private static void ClearAll()
        {
            Cached.Clear();
            MutedMiners.Clear();
            _scanFactory = null;
            _assemblerCursor = 1;
            _labCursor = 1;
            VeinDepletionSign.ResetScan();
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameMain), nameof(GameMain.Begin))]
        private static void OnGameBegin()
        {
            // 新游戏/读档后 entityId 可能复用；不能把上一局的缓存带到新工厂。
            ClearAll();
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameLogic), nameof(GameLogic.OnFactoryFrameEnd))]
        private static void OnFactoryFrameEnd()
        {
            SignIcons.Tick();
            var redEnabled = InsufficientInputSign.Enabled;
            var yellowEnabled = _enable != null && _enable.Value;
            var veinEnabled = VeinDepletionSign.Enabled;
            if (!redEnabled && !yellowEnabled && !veinEnabled)
            {
                ClearAll();
                return;
            }

            var data = GameMain.data;
            var factory = data?.localLoadedPlanetFactory;
            var fs = factory?.factorySystem;
            if (fs == null)
            {
                ClearAll();
                return;
            }

            if (!ReferenceEquals(fs, _scanFactory))
            {
                ClearAll();
                _scanFactory = fs;
            }

            var customAllowed = CustomEnabled(redEnabled, yellowEnabled);
            if (customAllowed)
            {
                ScanAssemblers(fs, data.history?.currentTech ?? 0, redEnabled, yellowEnabled);
                ScanLabs(fs, data.history?.currentTech ?? 0, redEnabled, yellowEnabled);
            }
            if (veinEnabled)
                VeinDepletionSign.ScanMinersSlice(fs);

            ReassertCached(fs, redEnabled, yellowEnabled, veinEnabled, customAllowed);
        }
    }
}
