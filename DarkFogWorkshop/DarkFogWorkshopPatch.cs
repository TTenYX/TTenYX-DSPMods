using System;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;

namespace DarkFogWorkshop
{
    // PlanetTransport.GameTick 可在多个工作线程上并行执行。这里只操作当前塔和所属工厂的统计。
    [HarmonyPatch]
    public static partial class DarkFogWorkshopPatch
    {
        internal const int MatrixSlot = 0, OutputSlotFirst = 1;
        internal const int DarkFogMatrixId = 5201, SiliconNeuronId = 5202, MatterReassemblerId = 5203,
            NegentropySingularityId = 5204, CoreElementId = 5205, EnergyFragmentId = 5206;
        internal const int TicksPerMinute = 3600;
        private const int SlotLimit = 20; // 含第 1 格，和配置的格号上限一致

        private sealed class State
        {
            internal Refill Authorization;
            internal StationStore[] Storage;
            internal int MatrixId, LastOutput;
            internal double Fraction, MatrixPrice;
            internal long LastLog;
            internal SlotPreview[] Outputs;
        }

        private static ConditionalWeakTable<StationComponent, State> states = new ConditionalWeakTable<StationComponent, State>();
        private static readonly ConditionalWeakTable<StationComponent, State>.CreateValueCallback NewState = _ => new State();

        internal static int OutputSlotLastIndex(StationStore[] storage) =>
            Math.Min(Math.Min(ModConfig.OutputSlotLimit.Value, SlotLimit), storage.Length) - 1;

        internal static bool IsScienceMatrix(int id) => id >= 6001 && id <= 6006;
        internal static bool IsDarkFogMaterial(int id) => id >= DarkFogMatrixId && id <= EnergyFragmentId;

        internal static double MatrixPointsOf(int id) => id switch
        {
            6001 => ModConfig.ElectromagneticMatrixPoints.Value,
            6002 => ModConfig.EnergyMatrixPoints.Value,
            6003 => ModConfig.StructureMatrixPoints.Value,
            6004 => ModConfig.InformationMatrixPoints.Value,
            6005 => ModConfig.GravityMatrixPoints.Value,
            6006 => ModConfig.UniverseMatrixPoints.Value,
            _ => 0
        };

        internal static double MaterialPointsOf(int id)
        {
            int price = id switch
            {
                DarkFogMatrixId => ModConfig.DarkFogMatrixPoints.Value,
                SiliconNeuronId => ModConfig.SiliconNeuronPoints.Value,
                MatterReassemblerId => ModConfig.MatterReassemblerPoints.Value,
                NegentropySingularityId => ModConfig.NegentropySingularityPoints.Value,
                CoreElementId => ModConfig.CoreElementPoints.Value,
                EnergyFragmentId => ModConfig.EnergyFragmentPoints.Value,
                _ => 0
            };
            double cost = price * ModConfig.ExchangeFactor.Value;
            return cost > 0 && !double.IsInfinity(cost) ? Math.Max(1, cost) : 0;
        }

        internal static double TechSpeedScale()
        {
            // history.techSpeed 本身就是倍率（15 = 1500%）；只有手填值需要除以 100。
            int speed = ModConfig.UseGameTechSpeed.Value ? GameMain.history?.techSpeed ?? 0 : 0;
            return speed > 0 ? speed : Math.Max(1, ModConfig.TechSpeedPercent.Value) / 100.0;
        }

        internal static double CreditPerMinute()
        {
            double rate = ModConfig.MatrixPointPerMinute.Value * TechSpeedScale() * ModConfig.SpeedMultiplier.Value;
            return rate > 0 && !double.IsInfinity(rate) ? rate : 0;
        }

        internal static int IncLevelOf(in StationStore slot) =>
            slot.count > 0 && slot.inc > 0 ? Math.Min(10, slot.inc / slot.count) : 0;

        internal static double IncOutputMultiplier(StationComponent station)
        {
            var slots = station?.storage;
            if (slots == null || slots.Length == 0 || slots[0].count <= 0) return 1;
            // 仅用于满供预估；实际结算按本次扣走的那一段矩阵计算。
            return new MatrixValues(in slots[0], 1).Sum(0, slots[0].count) / slots[0].count;
        }

        // StationStore.inc 是总点数。与原生 split_inc_level 相同，优先从低等级的那部分取。
        internal static void ConsumeMatrixWithInc(ref StationStore slot, int take)
        {
            if (take <= 0 || slot.count <= 0) return;
            int left = Math.Max(0, slot.count - take);
            int level = Math.Max(0, slot.inc) / slot.count;
            int extra = slot.inc - level * slot.count;
            slot.inc = level * left + Math.Min(left, Math.Max(0, extra));
            slot.count = left;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(PlanetTransport), nameof(PlanetTransport.GameTick))]
        public static void PlanetTransport_GameTick_Postfix(PlanetTransport __instance, long time)
        {
            var stations = __instance.stationPool;
            var factory = __instance.factory;
            if (stations == null || factory == null || __instance.stationCursor <= 1) return;
            var pool = GameMain.statistics?.production?.factoryStatPool;
            if (pool == null || (uint)factory.index >= (uint)pool.Length) return;
            var stat = pool[factory.index];
            if (stat == null) return;
            int end = Math.Min(__instance.stationCursor, stations.Length);
            double rate = -1;
            bool diagnostic = ModConfig.DiagnosticLog.Value;
            for (int i = 1; i < end; i++)
            {
                var station = stations[i];
                if (station == null || station.id != i || station.isCollector || station.isVeinCollector) continue;
                try
                {
                    var slots = station.storage;
                    if (slots == null || slots.Length <= OutputSlotFirst) continue;
                    // 常规塔不查弱表、不取研究速度，不申请数组，也不进入库存锁。
                    if (!IsScienceMatrix(slots[0].itemId) || slots[0].localLogic == ELogisticStorage.Supply)
                    {
                        if (diagnostic && time % 120 == i % 120) Diagnose(station, "第 1 格不是矩阵或设为供应");
                        continue;
                    }
                    if (slots[0].localLogic != ELogisticStorage.Demand && !IsMetadataExchangeEnabled(station))
                    {
                        if (diagnostic && time % 120 == i % 120) Diagnose(station, "未设本地需求或未开启元数据补仓");
                        continue;
                    }
                    if (rate < 0) rate = CreditPerMinute();
                    if (rate > 0) Settle(station, slots, rate, stat.productRegister, stat.consumeRegister, time, diagnostic);
                    else if (diagnostic && time % 120 == i % 120) Diagnose(station, "算力为 0");
                }
                catch (Exception e)
                {
                    DarkFogWorkshop.Log.LogError($"黑雾工坊处理运输塔 {i} 时出错：{e}");
                }
            }
        }

        private static void Diagnose(StationComponent station, string message) =>
            DarkFogWorkshop.Log.LogInfo($"[诊断] 塔{station.id} {message}");

        // 使用「点 × 3600」保存未满整颗的进度。不先把每分钟值除成循环小数，
        // 也不在够扣一颗时清空余数。断供或满仓只冻结已有进度，不积累欠款。
        internal static int TakeMatrices(ref double fraction, double rate, double price, int available, bool accumulate)
        {
            if (!accumulate) fraction = 0;
            if (available <= 0 || !(rate > 0) || !(price > 0)) return 0;
            double unit = price * TicksPerMinute;
            double budget = rate + fraction;
            double whole = Math.Floor(budget / unit);
            // 供应不足时丢掉整颗欠款；实际支付的最后一颗仍可留下未满一颗的时间进度。
            fraction = accumulate && whole <= available ? Math.Max(0, budget - whole * unit) : 0;
            return (int)Math.Min(available, whole);
        }

        // 已付额度只属于当前物品。原版重用 StationComponent 时重建 storage；不继承旧塔进度。
        private static void BindSlots(State state, StationStore[] slots, int last)
        {
            if (state.Outputs == null || state.Storage != slots || state.MatrixId != slots[0].itemId)
            {
                state.Storage = slots;
                state.MatrixId = slots[0].itemId;
                state.Fraction = 0;
                state.Outputs = new SlotPreview[Math.Min(SlotLimit, slots.Length)];
            }
            else if (last < state.LastOutput)
            {
                Array.Clear(state.Outputs, last + 1, state.LastOutput - last);
            }
            state.LastOutput = last;
        }

        internal static void Settle(StationComponent station, StationStore[] slots, double rate,
            int[] products, int[] consumed, long time, bool diagnostic)
        {
            lock (slots)
            {
                if (station.storage != slots || slots.Length < 2 || !(rate > 0)) return;
                ref var matrix = ref slots[0];
                if (matrix.localLogic != ELogisticStorage.Demand && !IsMetadataExchangeEnabled(station)) return;
                double price = MatrixPointsOf(matrix.itemId);
                if (price <= 0) return;
                int last = OutputSlotLastIndex(slots);
                State state = states.GetValue(station, NewState);
                BindSlots(state, slots, last);
                bool trace = diagnostic && time - state.LastLog >= 120;
                if (trace) state.LastLog = time;
                bool carry = ModConfig.AccumulatePartialPoints.Value;
                // 设置页可热改单价，旧的高价进度不能瞬间变成大量低价矩阵消费。
                if (!carry || state.MatrixPrice != price) state.Fraction = 0;
                state.MatrixPrice = price;
                // 先预留物流订单，再做整批试算。只有每格都能接收其全部整件时才提交。
                var outputs = state.Outputs;
                var plan = PlanBatches(slots, last, price, rate, carry, state.Fraction, outputs, outputs);
                state.Fraction = plan.Fraction;
                if (plan.Configured == 0)
                {
                    if (trace) Diagnose(station, $"第 2–{last + 1} 格没有黑雾材料");
                    return;
                }
                int take = plan.Take;
                if (take == 0 && !plan.Prepaid && !trace) return;
                if (take > 0)
                {
                    ConsumeMatrixWithInc(ref matrix, take);
                    Register(consumed, matrix.itemId, take);
                }
                long produced = 0;
                bool verbose = ModConfig.VerboseLog.Value;
                StringBuilder detail = null;
                for (int s = OutputSlotFirst; s <= last; s++)
                {
                    ref var output = ref outputs[s];
                    if (output.Paid <= 0 && output.Produced <= 0) continue;
                    ref var slot = ref slots[s];
                    int add = output.Produced;
                    if (add > 0)
                    {
                        slot.count += add;
                        produced += add;
                        Register(products, slot.itemId, add);
                    }
                    if (verbose)
                    {
                        detail ??= new StringBuilder();
                        detail.Append($" 第{s + 1}格 itemId={slot.itemId} 库存={slot.count}/{slot.max} 单价={output.Cost:0.##} 余额={output.Balance:0.##} 产出={add}");
                    }
                }
                if (trace) Diagnose(station, $"材料槽={plan.Configured} 计费槽={plan.Open} 每格算力/分钟={rate:0.##} 消耗={take} 产出={produced}");
                if (detail != null) DarkFogWorkshop.Log.LogInfo($"[槽位明细] 塔{station.id} 消耗={take} 产出={produced}{detail}");
            }
        }

        private static void Register(int[] register, int id, int count)
        {
            if (register == null || (uint)id >= (uint)register.Length) return;
            lock (register) register[id] += count;
        }
    }
}
