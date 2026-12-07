using System.Threading;
using BepInEx.Configuration;

namespace SorterReverser;

internal sealed class ReversalSettings
{
    internal const string Section = "General";
    internal const string DiscardKey = "DiscardHeldCargoOnReverse";

    private readonly ConfigEntry<bool> discardHeldCargo;
    private int revision;

    internal ReversalSettings(ConfigFile config)
    {
        discardHeldCargo = config.Bind(Section, DiscardKey, false,
            "开启后，确认反转时会直接丢弃这台分拣器手里的货物及其增产点数，保留筛选条件。反转失败不会丢货。 / " +
            "When enabled, a confirmed reversal immediately discards the selected sorter's held items and their proliferation points, but keeps its filter. A failed reversal keeps the cargo.");
        discardHeldCargo.SettingChanged += (_, _) => Interlocked.Increment(ref revision);
    }

    internal bool DiscardHeldCargoOnReverse => discardHeldCargo.Value;
    internal int Revision => Volatile.Read(ref revision);
}
