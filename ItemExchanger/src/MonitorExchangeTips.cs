using UnityEngine;

namespace ItemExchanger;

/// <summary>Retitles the monitor's three existing hover surfaces while its exchange layout is active.</summary>
internal sealed class MonitorExchangeTips
{
    private const int TipWidth = 316;
    private readonly UIButton _auto, _period, _amount;
    private UIButton.TipSettings _nativeAuto, _nativePeriod, _nativeAmount;
    private bool? _zh;

    internal MonitorExchangeTips(UIButton auto, UIButton period, UIButton amount)
    {
        _auto = auto;
        _period = period;
        _amount = amount;
    }

    internal void Sync(bool zh, float modeWidth)
    {
        if (_zh == zh) return;
        if (!_zh.HasValue)
        {
            if (_auto != null) _nativeAuto = _auto.tips;
            if (_period != null) _nativePeriod = _period.tips;
            if (_amount != null) _nativeAmount = _amount.tips;
        }
        _zh = zh;

        Apply(_auto, _nativeAuto, zh ? "物品兑换与回收" : "Exchange and recycling", zh
            ? "勾选后自动处理传送带上的物品。\n回收按实际移除件数入账；\n兑换按实际输出消耗点数。\n通过物品过滤器选择要处理的物品。"
            : "Check to process items on the belt automatically.\nRecycle items to earn points;\nexchange points for items actually output.\nSelect the item using the filter.",
            3, new Vector2(12f - modeWidth, 15f));
        Apply(_period, _nativePeriod, zh ? "兑换周期" : "Exchange cycle", zh
            ? "开启自动兑换时，周期固定为 60 秒；\n关闭自动兑换后可调整。\n兑换与回收持续进行，不等满 60 秒。"
            : "During automatic exchange, the cycle is fixed at 60 seconds.\nTurn off automatic exchange to adjust it.\nExchange and recycling do not wait for the cycle to finish.",
            8, new Vector2(-10f, 12f));
        Apply(_amount, _nativeAmount, zh ? "目标件数" : "Target amount", zh
            ? "每个周期计划兑换或回收的件数上限。\n实际件数取决于传送带与供电；\n兑换还受可用点数限制。"
            : "Maximum planned items to exchange or recycle per cycle.\nActual amounts depend on the belt and power supply;\nexchange also depends on available points.",
            8, new Vector2(36f, 17f));
    }

    private static void Apply(UIButton button, UIButton.TipSettings style, string title, string text, int corner, Vector2 offset)
    {
        if (button == null) return;
        style.tipTitle = title;
        style.tipText = text;
        style.corner = corner;
        style.offset = offset;
        style.width = TipWidth;
        Restore(button, style);
    }

    internal void Restore()
    {
        if (!_zh.HasValue) return;
        _zh = null;
        Restore(_auto, _nativeAuto);
        Restore(_period, _nativePeriod);
        Restore(_amount, _nativeAmount);
    }

    private static void Restore(UIButton button, UIButton.TipSettings style)
    {
        if (button == null) return;
        // Cached native tips otherwise keep the settings from the preceding mode until re-entry.
        button.CloseTip();
        button.tips = style;
    }
}
