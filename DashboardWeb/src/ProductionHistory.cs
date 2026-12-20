using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace DashboardWeb;

/// <summary>Main-thread only. Page builds register demand; the sampling budget belongs to the whole session.</summary>
internal sealed class ProductionHistory
{
    private const int Columns = 60, SamplesPerColumn = 10, Half = Columns * SamplesPerColumn;
    private const int DemandMs = 5000;
    private readonly Dictionary<int, Entry> _entries = new();
    private readonly Queue<int> _rotation = new();
    private GameData? _session;
    [ThreadStatic] private static long[]? _values;
    public long SampleCount { get; private set; }

    private sealed class Entry
    {
        private readonly WeakReference<AstroItemProductionStatPlan> _owner;
        private readonly (int, int, int, int, int, int) _scope;
        public long RequestedAt;
        public long SampledAt = -1;
        public string? Payload;

        public Entry(AstroItemProductionStatPlan plan, long tick)
        {
            _owner = new WeakReference<AstroItemProductionStatPlan>(plan);
            _scope = Scope(plan, tick);
        }

        public bool Matches(AstroItemProductionStatPlan plan, long tick) =>
            _owner.TryGetTarget(out var owner) && ReferenceEquals(owner, plan) && _scope == Scope(plan, tick);

        private static (int, int, int, int, int, int) Scope(AstroItemProductionStatPlan plan, long tick)
        {
            var data = plan.gameData;
            int filter = plan.astroFilter;
            var planet = filter == 0 ? data.localPlanet :
                filter > 0 && filter % 100 != 0 ? data.galaxy?.PlanetById(filter) : null;
            // In flight the local filter resolves to the local star, or the whole galaxy in deep space.
            int astro = filter == 0 ? planet?.astroId ?? data.localStar?.astroId ?? -1 : filter;
            return (plan.itemId, plan.timeLevel, filter, astro, planet?.factoryIndex ?? data.factoryCount,
                LevelTicks(plan.timeLevel, tick));
        }
    }

    public void Reset()
    {
        _session = null;
        _entries.Clear();
        _rotation.Clear();
        SampleCount = 0;
    }

    private static AstroItemProductionStatPlan? LivePlan(GameData? data, int id)
    {
        var pool = data?.statistics?.charts?.statPlans?.buffer;
        if (pool == null || id <= 0 || id >= pool.Length || pool[id] is not AstroItemProductionStatPlan plan ||
            plan.id != id || !ReferenceEquals(plan.gameData, data) || plan.itemId <= 0 ||
            plan.timeLevel < 0 || plan.timeLevel > 5 || plan.astroFilter < -1) return null;
        return plan;
    }

    public void Write(Json json, AstroItemProductionStatPlan plan, long now, bool wanted)
    {
        // A different card sharing this plan may still need history. Do not cancel its request.
        if (!wanted)
        {
            json.NullProp("history").Prop("historyState", "disabled");
            return;
        }
        var data = GameMain.data;
        int id = plan.id;
        if (!ReferenceEquals(plan, LivePlan(data, id)))
        {
            json.NullProp("history").Prop("historyState", "unavailable");
            return;
        }
        if (!ReferenceEquals(data, _session))
        {
            Reset();
            _session = data;
        }

        long tick = GameMain.gameTick;
        if (!_entries.TryGetValue(id, out var entry) || !entry.Matches(plan, tick))
        {
            bool added = entry == null;
            _entries[id] = entry = new Entry(plan, tick);
            if (added) _rotation.Enqueue(id);
        }
        entry.RequestedAt = now;
        json.Key("history").Raw(entry.Payload ?? "null");
        json.Prop("historyState", entry.Payload != null ? "ready" : entry.SampledAt < 0 ? "pending" : "unavailable");
    }

    public void Tick(long now, int refreshMs)
    {
        if (_rotation.Count == 0) return;
        var data = GameMain.data;
        if (refreshMs <= 0 || data == null || !ReferenceEquals(data, _session))
        {
            Reset();
            return;
        }

        long started = Stopwatch.GetTimestamp();
        for (int left = _rotation.Count, budget = 1; left > 0 && budget > 0; left--)
        {
            int id = _rotation.Dequeue();
            var entry = _entries[id];
            long idle = now - entry.RequestedAt;
            // Retain the payload for one extra lease so a 5000 ms page interval can tolerate frame jitter.
            if (idle > 2 * DemandMs)
            {
                _entries.Remove(id);
                continue;
            }
            _rotation.Enqueue(id);
            if (idle > DemandMs || entry.SampledAt >= entry.RequestedAt ||
                (entry.SampledAt >= 0 && now - entry.SampledAt < refreshMs)) continue;

            entry.SampledAt = now;
            try
            {
                var plan = LivePlan(data, id);
                long tick = GameMain.gameTick;
                if (plan == null || !entry.Matches(plan, tick)) continue;
                budget--;
                string? built = Build(plan.CalculateProductDetail(), plan.CalculateTrafficDetail(), plan.timeLevel, tick);
                // Keep the last complete payload while a new sample is being built or if it
                // fails. Only a successful sample replaces it; otherwise the card would
                // flicker to pending every HistoryRefreshMs.
                if (built != null)
                {
                    entry.Payload = built;
                    SampleCount++;
                }
            }
            catch (Exception ex)
            {
                DashboardWebPlugin.Log?.LogDebug($"DashboardWeb: history failed for plan {id}: {ex.Message}");
            }
            if (Stopwatch.GetTimestamp() - started >= Stopwatch.Frequency / 500) break;
        }
    }

    private static int LevelTicks(int level, long tick)
    {
        if (level == 5) level = tick <= 3600 ? 0 : tick <= 36000 ? 1 : tick <= 216000 ? 2 : tick <= 2160000 ? 3 : 4;
        return level switch { 0 => 6, 1 => 60, 2 => 360, 3 => 3600, 4 => 36000, _ => 0 };
    }

    // The game's detail arrays are reusable scratch buffers. Serialize during the same tick, never retain them.
    internal static string? Build(long[]? productDetail, long[]? trafficDetail, int timeLevel, long gameTick)
    {
        int step = LevelTicks(timeLevel, gameTick);
        if (productDetail?.Length != 2 * Half || trafficDetail?.Length != 2 * Columns || step == 0 || gameTick < 0)
            return null;

        // UIChartAstroItemProduction.CalculateFirstColumnDataCount counts from the newest (right) end.
        int last = (int)(gameTick / step % SamplesPerColumn);
        if (last == 0) last = SamplesPerColumn;
        long[] values = _values ??= new long[2 * Columns];
        Array.Clear(values, 0, values.Length);
        long peak = 0;
        bool traffic = false;
        for (int i = 0; i < Columns; i++)
        {
            int start = (i + 1) * SamplesPerColumn - last;
            int end = Math.Min(Half, start + SamplesPerColumn);
            for (int j = start; j < end; j++)
            {
                values[i] += productDetail[j];
                values[i + Columns] += productDetail[j + Half];
            }
            long import = trafficDetail[i], export = trafficDetail[i + Columns];
            traffic |= import != 0 || export != 0;
            peak = Math.Max(peak, Math.Max(values[i] + import, values[i + Columns] + export));
        }

        var json = new Json(1024).BeginObject();
        void Series(string key, long[] samples, int offset)
        {
            json.Key(key).BeginArray();
            for (int i = 0; i < Columns; i++) json.Value(samples[offset + i]);
            json.EndArray();
        }
        Series("product", values, 0);
        Series("consume", values, Columns);
        if (traffic)
        {
            Series("import", trafficDetail, 0);
            Series("export", trafficDetail, Columns);
        }
        return json.Prop("peak", peak).EndObject().ToString();
    }
}
