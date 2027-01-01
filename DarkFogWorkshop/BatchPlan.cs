using System;

namespace DarkFogWorkshop
{
    public static partial class DarkFogWorkshopPatch
    {
        // 两个方向分别预留：待发的负订单尚未离塔，不能抵消正向在途或提前腾出空位。
        internal static int FreeSpace(in StationStore slot)
        {
            if (slot.count < 0 || slot.count >= slot.max) return 0;
            long room = (long)slot.max - slot.count - Math.Max(0, slot.localOrder) - Math.Max(0, slot.remoteOrder);
            return room > 0 ? (int)room : 0;
        }

        // 原版 split_inc 将总增产点拆为相邻两档，先扣低档。任意一段只需两次乘法，
        // 不逐颗循环，也不能用整槽平均等级给跨档的一批定价。
        private readonly struct MatrixValues
        {
            private readonly int _lowCount;
            private readonly double _lowValue, _highValue;

            internal MatrixValues(in StationStore matrix, double price)
            {
                int n = matrix.count, inc = Math.Max(0, matrix.inc), level = IncLevelOf(in matrix);
                _lowCount = n > 0 ? n - inc % n : 1;
                _lowValue = Value(price, level);
                _highValue = n <= 0 || _lowCount == n || level >= 10 ? _lowValue : Value(price, level + 1);
            }

            private static double Value(double price, int level)
            {
                if (level == 0) return price;
                var table = Cargo.incTableMilli;
                return table != null && table.Length > level && table[level] > 0 ? price * (1 + table[level]) : price;
            }

            internal double Sum(int offset, int count)
            {
                int low = Math.Min(count, Math.Max(0, _lowCount - offset));
                return low * _lowValue + (count - low) * _highValue;
            }
        }

        internal static double PaidMatrixPoints(in StationStore matrix, int take) =>
            take <= 0 || matrix.count <= 0 ? 0 : new MatrixValues(in matrix, MatrixPointsOf(matrix.itemId))
                .Sum(0, Math.Min(take, matrix.count));

        internal enum Block { Open, Full, Inbound, WaitSpace, Capacity }

        internal struct SlotPreview
        {
            internal Block Reason;
            internal long Needed; // 收下下一颗在该格分得的整件，需要的总空位，不是缺口。
            internal int Produced;
            internal double Paid;
            internal int Item, Space;
            internal double Cost, Balance; // 只有 Item、Balance 跨帧保留；增产在付款时已计入。
        }

        private struct Batch
        {
            internal int Take, Configured, Open;
            internal bool Prepaid;
            internal double Fraction;
        }

        // 调用方持有 slots 锁。只写调用方提供的缓冲，不创建塔状态，不推进时间和账本。
        internal static int PreviewSlots(StationComponent station, StationStore[] slots, SlotPreview[] result)
        {
            if (station == null || slots == null || slots.Length < 2 || station.storage != slots) return 0;
            int last = OutputSlotLastIndex(slots);
            if (result == null || result.Length <= last) throw new ArgumentException("Slot preview buffer too small", nameof(result));
            double price = MatrixPointsOf(slots[0].itemId);
            bool carry = ModConfig.AccumulatePartialPoints.Value;
            SlotPreview[] prior = null;
            double fraction = 0;
            if (carry && states.TryGetValue(station, out var state) && state.Storage == slots && state.MatrixId == slots[0].itemId)
            {
                prior = state.Outputs;
                if (state.MatrixPrice == price) fraction = state.Fraction;
            }
            return PlanBatches(slots, last, price, CreditPerMinute(), carry, fraction, prior, result).Take;
        }

        // 等分、试算与提交必须用同一取整规则，防止边界上试算放行、提交时多一件。
        private static long Whole(double points, double cost) => (long)Math.Floor(points / cost + 1e-12);

        // 初始按所有可用格等分。任一格装不下就剔除，剩下格子的份额变大，必须再检查。
        // 每轮至少去掉一个格子；循环上界是实际材料格数，不是矩阵颗数。
        private static int SelectSlots(StationStore[] slots, SlotPreview[] rows, int last, double next,
            bool first, ref int mask, int active)
        {
            while (active > 0)
            {
                int before = active;
                double share = next / active;
                for (int i = OutputSlotFirst; i <= last; ++i)
                {
                    if ((mask & (1 << i)) == 0) continue;
                    ref var row = ref rows[i];
                    long needed = Whole(row.Balance + (row.Paid + share), row.Cost);
                    if (first) row.Needed = needed;
                    if (needed <= row.Space && (first || Whole(row.Balance + row.Paid, row.Cost) < row.Space)) continue;
                    if (first && row.Produced == 0)
                        row.Reason = needed > slots[i].max ? Block.Capacity : Block.WaitSpace;
                    mask &= ~(1 << i);
                    --active;
                }
                if (active == before) break;
            }
            return active;
        }

        private static bool Fits(SlotPreview[] rows, int last, int mask, int active, in MatrixValues values,
            int offset, int count)
        {
            double all = values.Sum(offset, count) / active;
            double exceptLast = values.Sum(offset, count - 1) / active;
            for (int i = OutputSlotFirst; i <= last; ++i)
            {
                if ((mask & (1 << i)) == 0) continue;
                ref var row = ref rows[i];
                if (Whole(row.Balance + (row.Paid + all), row.Cost) > row.Space) return false;
                // 例如只剩一个核心素空位，应在第 6 颗电磁矩阵填满时停，不能再扣 5 颗攒零头。
                if (Whole(row.Balance + (row.Paid + exceptLast), row.Cost) >= row.Space) return false;
            }
            return true;
        }

        private static Batch PlanBatches(StationStore[] slots, int last, double price, double rate,
            bool carry, double fraction, SlotPreview[] prior, SlotPreview[] rows)
        {
            var batch = new Batch { Fraction = fraction };
            int mask = 0, active = 0;
            for (int i = OutputSlotFirst; i <= last; ++i)
            {
                ref var slot = ref slots[i];
                // 结算时 prior 和 rows 是同一数组，先读出上一帧的余额再覆盖本行。
                double balance = carry && prior != null && prior[i].Item == slot.itemId ? prior[i].Balance : 0;
                ref var row = ref rows[i];
                row = new SlotPreview { Item = slot.itemId, Cost = MaterialPointsOf(slot.itemId), Balance = balance };
                if (row.Cost <= 0) continue;
                ++batch.Configured;
                row.Space = FreeSpace(in slot);
                if (row.Space == 0)
                {
                    row.Reason = slot.count < 0 || slot.count >= slot.max ? Block.Full : Block.Inbound;
                    continue;
                }
                // 改价后可能已有余额够交货。先给旧款预留位置，即使没有新矩阵也能兑现。
                if (balance > 0)
                {
                    row.Produced = (int)Math.Min(row.Space, Whole(balance, row.Cost));
                    row.Balance = Math.Max(0, balance - row.Produced * row.Cost);
                    row.Space -= row.Produced;
                    if (row.Produced > 0) batch.Prepaid = true;
                    if (row.Space == 0) continue;
                }
                mask |= 1 << i;
                ++active;
            }
            if (active == 0 || price <= 0) return batch;
            ref var matrix = ref slots[MatrixSlot];
            var values = new MatrixValues(in matrix, price);
            // 分段结算。某格中途满仓或不够装下一颗时，只把剩余时间给仍工作的格子。
            for (int segment = 0; segment < last && active > 0; ++segment)
            {
                active = SelectSlots(slots, rows, last, values.Sum(batch.Take, 1), segment == 0, ref mask, active);
                if (segment == 0) batch.Open = active;
                if (active == 0 || matrix.count <= batch.Take || !(rate > 0)) break;
                double rest = batch.Fraction;
                int due = TakeMatrices(ref rest, rate * active, price, matrix.count - batch.Take, carry);
                if (due == 0) { batch.Fraction = rest; break; }
                // 第 1 颗已通过 SelectSlots。大批量先试整批，放不下时按单调边界二分。
                int lo = 1, hi = due;
                if (due > 1 && Fits(rows, last, mask, active, in values, batch.Take, due)) lo = due;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo + 1) / 2;
                    if (Fits(rows, last, mask, active, in values, batch.Take, mid)) lo = mid;
                    else hi = mid - 1;
                }
                double share = values.Sum(batch.Take, lo) / active;
                for (int i = OutputSlotFirst; i <= last; ++i)
                    if ((mask & (1 << i)) != 0) rows[i].Paid += share;
                batch.Take += lo;
                if (lo == due)
                {
                    batch.Fraction = rest;
                    break;
                }
                rate -= (lo * price * TicksPerMinute - batch.Fraction) / active;
                batch.Fraction = 0;
            }
            if (batch.Take == 0) return batch;
            for (int i = OutputSlotFirst; i <= last; ++i)
            {
                ref var row = ref rows[i];
                if (row.Paid <= 0) continue;
                double points = row.Balance + row.Paid;
                int add = (int)Whole(points, row.Cost);
                row.Produced += add;
                row.Balance = carry ? Math.Max(0, points - add * row.Cost) : 0;
            }
            return batch;
        }
    }
}
