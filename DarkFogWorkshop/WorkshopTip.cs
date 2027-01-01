using System;
using System.Globalization;
using System.Text;
using UnityEngine;
using static DarkFogWorkshop.DarkFogWorkshop;
using static DarkFogWorkshop.DarkFogWorkshopPatch;

namespace DarkFogWorkshop
{
    /// <summary>站窗只读快照。与结算共用批次判定，库存仅在影响显示时触发文案重建。</summary>
    internal sealed class WorkshopTip
    {
        internal const int Width = 400;
        // 提示框用原版 UI Ex/Text Alpha 材质：高亮不透明文字会触发泛光，把字糊成一团。
        // 统一保留约 75% 透明度（原版提示约 50%），既清楚又不越过泛光阈值。
        private const string Blue = "#61D8FFBF", Orange = "#FFAC72BF", Green = "#8CE196BF";
        private const string Light = "#B0CAD9BF", Dim = "#859FAFBF";
        private static readonly int[] Materials =
        {
            EnergyFragmentId, DarkFogMatrixId, SiliconNeuronId, NegentropySingularityId, MatterReassemblerId, CoreElementId
        };

        private enum Mode { Setup, Off, Supply, NoOutput, Full, Empty, NoCredit, Strict, Waste, Running, Inbound, WaitSpace, Capacity }
        private struct Output
        {
            internal int Index, Id;
            internal double Cost;
            internal Block Reason;
            internal long Needed;
            internal int Limit, TickOutput;
            internal string Text;
            internal bool Working;
        }

        private Output[] _outputs = Array.Empty<Output>();
        private SlotPreview[] _plan = Array.Empty<SlotPreview>();
        private int _count, _roomy, _working, _language = -1;
        private bool _unavailable, _matrixFull, _matrixInbound, _accumulate;
        private double _credit, _research, _bonus, _consume;
        private Mode _mode;
        private string _title, _summary, _priceList;
        private readonly double[] _prices = new double[12];
        private readonly string[] _priceText = new string[12];
        private readonly Func<int, string> _itemName;

        internal WorkshopTip(Func<int, string> itemName = null) => _itemName = itemName ?? ItemName;

        internal string Status { get; private set; } = string.Empty;
        internal Color StatusColor { get; private set; }
        internal int MatrixId { get; private set; }
        internal int RefillRate { get; private set; }
        internal bool Eligible { get; private set; }
        internal bool Enabled { get; private set; }

        // 布局层与原生纯文字回退共用 Body() 的一次格式化结果，不各自重新计算速率。
        internal int LayoutRevision { get; private set; }
        internal bool HasTable => _count != 0 && _mode != Mode.Off && _mode != Mode.Supply;
        internal int RowCount => _count;
        internal int RowId(int i) => _outputs[i].Id;
        internal int RowSlot(int i) => _outputs[i].Index + 1;
        internal string RowResult(int i) => _outputs[i].Text;
        internal bool RowWorking(int i) => _outputs[i].Working;
        internal static int PriceId(int i) => i < 6 ? 6001 + i : Materials[i - 6];
        internal string PriceText(int i) => _priceText[i];
        internal string ConsumptionText { get; private set; }
        internal string RefillStateText { get; private set; }
        internal string RefillLimitText { get; private set; }
        internal bool RefillPaused => Enabled && (_matrixFull || _matrixInbound || _unavailable);
        internal string CreditText { get; private set; }
        internal string ResearchText { get; private set; }
        internal string BonusText { get; private set; }
        internal string ProductionText { get; private set; }
        internal string FooterNote { get; private set; } = string.Empty;

        internal bool Read(StationComponent station, StationStore[] storage)
        {
            int language = Localization.CurrentLanguageLCID;
            int rate = ModConfig.MetadataMatrixPerMinute.Value;
            bool accumulate = ModConfig.AccumulatePartialPoints.Value;
            double credit = CreditPerMinute(), research = TechSpeedScale();
            bool changed = false, eligible, enabled, unavailable;
            int count = 0, roomy = 0, strictTake = 0;
            bool capacity = false, waiting = false, inbound = false;
            double matrixPrice, bonus;
            StationStore matrix;
            lock (storage)
            {
                if (!ReferenceEquals(station.storage, storage)) return false;
                matrix = storage[MatrixSlot];
                matrixPrice = MatrixPointsOf(matrix.itemId);
                eligible = IsMetadataExchangeEligible(station);
                enabled = eligible && IsMetadataExchangeEnabled(station);
                unavailable = enabled && MetadataUnavailable(station);
                bonus = 1;
                if (matrixPrice > 0)
                {
                    int last = OutputSlotLastIndex(storage);
                    if (_outputs.Length < last) _outputs = new Output[last];
                    if (_plan.Length <= last) _plan = new SlotPreview[last + 1];
                    int previewTake = PreviewSlots(station, storage, _plan);
                    if (!accumulate) strictTake = previewTake;
                    bonus = strictTake > 0 ? PaidMatrixPoints(in matrix, strictTake) / (strictTake * matrixPrice)
                                           : IncOutputMultiplier(station);
                    for (int i = OutputSlotFirst; i <= last; i++)
                    {
                        ref StationStore slot = ref storage[i];
                        double cost = MaterialPointsOf(slot.itemId);
                        if (cost <= 0) continue;
                        Block reason = _plan[i].Reason;
                        if (reason == Block.Open) ++roomy;
                        if (reason == Block.Capacity) capacity = true;
                        if (reason == Block.WaitSpace) waiting = true;
                        if (reason == Block.Inbound) inbound = true;
                        long needed = reason == Block.WaitSpace || reason == Block.Capacity ? _plan[i].Needed : 0;
                        int limit = reason == Block.WaitSpace ? FreeSpace(in slot) : reason == Block.Capacity ? slot.max : 0;
                        int tickOutput = accumulate ? 0 : _plan[i].Produced;
                        ref Output row = ref _outputs[count++];
                        if (row.Index == i && row.Id == slot.itemId && row.Reason == reason && row.Cost == cost &&
                            row.Needed == needed && row.Limit == limit && row.TickOutput == tickOutput) continue;
                        row = new Output { Index = i, Id = slot.itemId, Reason = reason, Cost = cost, Needed = needed, Limit = limit, TickOutput = tickOutput };
                        changed = true;
                    }
                }
            }

            // 只有合资格并能接收本批的槽位才参与分摊。补仓是独立状态，不覆盖生产结论。
            Mode mode = matrixPrice <= 0 ? Mode.Setup :
                !enabled && matrix.localLogic != ELogisticStorage.Demand ? (eligible ? Mode.Off : Mode.Supply) :
                count == 0 ? Mode.NoOutput :
                roomy == 0 ? (capacity ? Mode.Capacity : waiting ? Mode.WaitSpace : inbound ? Mode.Inbound : Mode.Full) :
                matrix.count <= 0 ? Mode.Empty :
                credit <= 0 ? Mode.NoCredit : Mode.Running;
            int working = 0;
            double consume = 0;
            if (mode == Mode.Running)
            {
                consume = credit * roomy / matrixPrice;
                if (accumulate) working = roomy;
                else
                {
                    // 严格逐帧按本帧试算结果显示，不能对已分段的多槽付款再做一次均摊。
                    consume = (double)strictTake * TicksPerMinute;
                    for (int i = 0; i < count; i++)
                        if (_outputs[i].TickOutput > 0) ++working;
                    if (working == 0) mode = strictTake == 0 ? Mode.Strict : Mode.Waste;
                }
            }

            bool matrixFull = matrix.count >= matrix.max;
            bool matrixInbound = !matrixFull && FreeSpace(in matrix) == 0;
            bool header = language != _language || mode != _mode || _count != count || _working != working ||
                          _unavailable != unavailable || Eligible != eligible || Enabled != enabled ||
                          (enabled && (matrixFull != _matrixFull || matrixInbound != _matrixInbound)) ||
                          RefillRate != rate || MatrixId != matrix.itemId;
            if (changed || header || _roomy != roomy || _consume != consume || _credit != credit || _bonus != bonus ||
                _research != research || _accumulate != accumulate)
            {
                _summary = null;
                LayoutRevision++;
            }
            if (_language != language) _priceList = null;
            _mode = mode;
            _count = count;
            _roomy = roomy;
            _working = working;
            _unavailable = unavailable;
            _matrixFull = matrixFull;
            _matrixInbound = matrixInbound;
            _accumulate = accumulate;
            _credit = credit;
            _research = research;
            _bonus = bonus;
            _consume = consume;
            _language = language;
            MatrixId = matrix.itemId;
            RefillRate = rate;
            Eligible = eligible;
            Enabled = enabled;
            if (header) UpdateHeader();
            return header;
        }

        private void UpdateHeader()
        {
            string prefix = Tr("黑雾工坊  ·  ", "Dark Fog Workshop  ·  ");
            string state;
            switch (_mode)
            {
                case Mode.Running: state = Tr("生产 ", "Active ") + _working + "/" + _count; break;
                case Mode.Full: state = Tr("材料已满", "Outputs full"); break;
                case Mode.Capacity: state = Tr("容量不足", "Limit too low"); break;
                case Mode.WaitSpace: state = Tr("待腾位", "Need space"); break;
                case Mode.Inbound: state = Tr("在途已足", "Inbound full"); break;
                case Mode.Supply when _count > 0: state = Tr("待设置", "Check slot 1"); break;
                case Mode.Empty: state = Tr("缺矩阵", "No matrices"); break;
                case Mode.Strict: state = Tr("本帧不扣料", "Low credit"); break;
                case Mode.Waste: state = Tr("只耗不产", "Input wasted"); break;
                case Mode.NoCredit: state = Tr("算力为零", "Zero credit"); break;
                case Mode.NoOutput when Enabled:
                    state = _matrixFull ? Tr("矩阵已满", "Slot 1 full") : _matrixInbound ? Tr("在途已足", "Inbound full") : _unavailable
                        ? Tr("无可用元数据", "No metadata") : Tr("仅补仓", "Refill only");
                    break;
                default: state = Tr("设置方法", "Setup"); break;
            }
            ProductionText = state;
            _title = prefix + state;
            Status = HasTable || Enabled || (_mode == Mode.Supply && _count > 0)
                ? (Eligible ? state : _title) : string.Empty;
            StatusColor = _mode == Mode.Running ? new Color32(140, 225, 150, 191) :
                _mode == Mode.NoOutput && !RefillPaused ? new Color32(97, 216, 255, 191) : new Color32(255, 172, 114, 191);
            RefillStateText = !Enabled ? Tr("未开启", "Off") : _matrixFull ? Tr("暂停 · 已满", "Paused: full") :
                _matrixInbound ? Tr("暂停 · 在途已足", "Paused: inbound") :
                _unavailable ? Tr("暂停 · 无可用元数据", "Paused: no metadata") : Tr("已开启", "On");
            RefillLimitText = Tr("本塔上限 ", "Limit ") + Rate(RefillRate);
        }

        internal void UpdateMetadataTip(UIButton button)
        {
            if (!Eligible) return;
            button.tips.tipTitle = Tr("元数据补仓", "Metadata refill");
            button.tips.tipText = RefillLine() + "\n" + Tr(
                "先给在途矩阵留位，只补第 1 格的缺口。\n所有已开启的塔跟随全局速率，停产时仍会补仓。\n实际扣费不可撤销，可能限制本存档未解锁的成就。\n开启前可在确认框查看，取消勾选立即停止。",
                "Reserves space for incoming matrices in slot 1. All enabled stations follow the global rate, even if production stops.\nSpending is irreversible and may block locked achievements in this save. Check the list before enabling. Uncheck to stop.");
            if (button.tipShowing) button.UpdateTip();
        }

        internal void UpdateHelpTip(UIButton button, bool shift)
        {
            string title = shift ? Tr("黑雾工坊  ·  算力表", "Dark Fog Workshop  ·  Point values") : _title;
            string body = Body(shift);
            if (button.tips.tipTitle == title && button.tips.tipText == body) return;
            button.tips.tipTitle = title;
            button.tips.tipText = body;
            if (button.tipShowing) button.UpdateTip();
        }

        internal string Body(bool shift) => shift ? Prices() : (_summary ??= Summary());

        private string RefillLine()
        {
            string condition = Paint(!Enabled ? Dim : RefillPaused ? Orange : Green, RefillStateText);
            return Paint(Light, Tr("元数据补仓  ", "Refill  ")) + condition +
                   Paint(Light, "    " + RefillLimitText);
        }

        private static string BlockedText(in Output row) => row.Reason switch
        {
            Block.Full => Tr("已满，不扣矩阵", "Full; no matrices used"),
            Block.Inbound => Tr("在途已足 · 不扣矩阵", "Inbound covers demand"),
            Block.Capacity => Tr("容量不足 · 需 ", "Too large · need ") + Number(row.Needed) + Tr(" / 上限 ", " / max ") + Number(row.Limit),
            Block.WaitSpace => Tr("待腾位 · 需 ", "Waiting · need ") + Number(row.Needed) + Tr(" / 余 ", " / free ") + Number(row.Limit),
            _ => string.Empty
        };

        private string Note()
        {
            if (_mode == Mode.Waste) return Tr("正在消耗矩阵但没有产出。建议开启累积零头。", "Matrices are being spent without output. Enable accumulation.");
            if (_mode == Mode.Strict) return Tr("单帧算力不足，不扣矩阵。建议开启累积零头。", "Not enough points per tick. No matrices used. Enable accumulation.");
            for (int i = 0; i < _count; ++i)
                if (_outputs[i].Reason == Block.Capacity) return Tr("请调高槽位上限，或换低算力矩阵。", "Raise the slot limit or use a lower-value matrix.");
            if (Enabled && (_mode == Mode.Full || _mode == Mode.NoCredit || _mode == Mode.NoOutput) && !RefillPaused)
                return Tr("补仓独立运行，先为在途矩阵留位。", "Refill runs independently, reserving space for inbound matrices.");
            if (!_accumulate) return Tr("按单帧结算，不累积零头。", "Whole units per tick; no carryover.");
            if ((Enabled && _matrixInbound) || _mode == Mode.Inbound) return Tr("已为在途货物留位，有新缺口时恢复。", "Space reserved for inbound cargo. Resumes when demand returns.");
            if (Enabled && _unavailable && !_matrixFull && _mode == Mode.Running) return Tr("仍可使用塔内剩余的矩阵生产。", "Production continues with the remaining matrices.");
            return string.Empty;
        }

        private string Summary()
        {
            var sb = new StringBuilder(512);
            FooterNote = Note();
            if (Eligible) Row(sb, RefillLine());
            if (_mode == Mode.Setup || _mode == Mode.Supply || _mode == Mode.Off || (_mode == Mode.NoOutput && !Enabled))
            {
                if (_mode == Mode.Supply && _count > 0)
                    Row(sb, Paint(Orange, Tr("待设置：第 1 格为本地供应，请改为本地需求。", "Slot 1 is on Local Supply. Switch it to Local Demand.")));
                Row(sb, Tr("第 1 格选择科学矩阵，第 2 格起选择黑雾材料。",
                    "Select a science matrix in slot 1 and Dark Fog materials in slots 2 and up."));
                Row(sb, Paint(Blue, Tr("本地需求", "Local Demand")) + Paint(Light, Tr("    用物流送来的矩阵生产。", "    Use delivered matrices.")));
                Row(sb, Paint(Blue, Tr("本地仓储", "Local Storage")) + Paint(Light, Tr("    可勾选元数据补仓，单独兑换矩阵。", "    Enable metadata refill for matrices.")));
            }
            else
            {
                ConsumptionText = Rate(_consume);
                Row(sb, Paint(Orange, Tr("预计消耗  ", "Est. use  ")) + _itemName(MatrixId) + "    " + ConsumptionText);
                if (FooterNote.Length > 0) Row(sb, Paint(Orange, FooterNote));
                if (_mode == Mode.NoOutput)
                    Row(sb, Tr("第 2 格起选择黑雾材料即可生产。", "Select Dark Fog materials in slots 2 and up to produce."));
                else
                {
                    CreditText = Tr("每格 ", "Per slot ") + Number(_credit) + Tr(" 点/分钟", " pts/min");
                    ResearchText = Tr("研究 ", "Research ") + Number(_research * 100) + "%";
                    BonusText = Tr("增产 +", "Bonus +") + Number((_bonus - 1) * 100) + "%";
                    Row(sb, Paint(Light, CreditText + "    " + ResearchText + "    " + BonusText));
                    Row(sb, "");
                    Row(sb, Paint(Blue, Tr("预计产出", "Estimated output")));
                    for (int i = 0; i < _count; i++)
                    {
                        ref Output row = ref _outputs[i];
                        double output = row.Reason == Block.Open && _mode == Mode.Running
                            ? (_accumulate ? _credit * _bonus / row.Cost : (double)row.TickOutput * TicksPerMinute) : 0;
                        row.Working = output > 0;
                        row.Text = row.Reason == Block.Open ? Rate(output) : BlockedText(in row);
                        string result = Paint(row.Working ? Blue : Orange, row.Text);
                        Row(sb, string.Format(Tr("第 {0} 格    ", "Slot {0}    "), row.Index + 1) + _itemName(row.Id) + "    " + result);
                    }
                }
                Row(sb, "");
            }
            Row(sb, Paint(Dim, Tr("按住 Shift 查看算力表", "Hold Shift for point values")));
            return sb.ToString();
        }

        private string Prices()
        {
            bool changed = _priceList == null;
            for (int i = 0; i < _prices.Length; i++)
            {
                double points = i < 6 ? MatrixPointsOf(PriceId(i)) : MaterialPointsOf(PriceId(i));
                if (_prices[i] == points) continue;
                _prices[i] = points;
                changed = true;
            }
            if (!changed) return _priceList;
            LayoutRevision++;
            var sb = new StringBuilder(768);
            for (int i = 0; i < _prices.Length; i++)
            {
                if (i == 0) Row(sb, Paint(Blue, Tr("科学矩阵    每个提供的算力", "Science matrices    Points supplied per item")));
                if (i == 6)
                {
                    Row(sb, "");
                    Row(sb, Paint(Orange, Tr("黑雾材料    每个所需的算力", "Dark Fog materials    Points required per item")));
                }
                _priceText[i] = Number(_prices[i]);
                Row(sb, _itemName(PriceId(i)) + "    " + Paint(Light, _priceText[i]));
            }
            Row(sb, Paint(Dim, Tr("松开 Shift 返回", "Release Shift to return")));
            return _priceList = sb.ToString();
        }

        private static string Paint(string hex, string value) => "<color=" + hex + ">" + value + "</color>";
        private static string Rate(double value) => Number(value) + Tr("/分钟", "/min");
        internal static string Number(double value) => value.ToString(value >= 1e9 || (value > 0 && value < 0.001)
            ? "0.###E+0" : "#,0.###", CultureInfo.InvariantCulture);

        private static void Row(StringBuilder text, string row)
        {
            if (text.Length != 0) text.Append('\n');
            // 仅撑开本行，避免改其它原生按钮的提示样式。
            text.Append("<size=21>\u2009</size>").Append(row);
        }
    }
}
