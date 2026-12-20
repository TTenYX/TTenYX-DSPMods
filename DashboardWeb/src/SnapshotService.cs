using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using UnityEngine;

namespace DashboardWeb;

/// <summary>
/// Main-thread sampling + per-page JSON snapshots. HTTP threads only read the published strings.
/// </summary>
internal sealed class SnapshotService
{
    private sealed class PageEntry
    {
        public string Json = string.Empty;
        public long BuiltAtMs;
    }

    private readonly object _gate = new();
    private readonly Dictionary<(string Page, bool History), PageEntry> _pages = new();
    private readonly Dictionary<(string Page, bool History), long> _watchUntilMs = new();
    private readonly Dictionary<(string Page, bool History), long> _wantAtMs = new();
    private readonly List<(string Page, bool History)> _due = new();
    private readonly List<(string Page, bool History)> _expired = new();
    private readonly Dictionary<int, long> _refEnqueueAtMs = new();
    private readonly HashSet<int> _refPending = new();
    private readonly Dictionary<int, long> _refConfirmedAtMs = new();
    private readonly ProductionHistory _history = new();
    private readonly DetailSampler _details = new();
    private DashboardCanvas _canvas = new();
    private bool _overhaul;

    private volatile string _state = "menu";
    private volatile string _sessionId = string.Empty;
    private volatile string _catalogJson = "[]";
    private volatile string _gridJson = "{\"x\":8,\"y\":8}";
    private volatile string _gameVersion = string.Empty;
    private volatile string _simpleSnapshot = string.Empty;
    private volatile string _aliveWarning = string.Empty;
    private volatile string _defaultPage = "p1";

    private long _sequence;
    private object? _sessionData;
    private bool _calcWasActive;
    private long _lastCalcEndMs;
    private bool _loggedFirstSnapshot;
    private long _lastSessionCheckMs;
    private long _lastTickMs;
    private long _lastHistoryMs;
    private long _lastSampleMs;
    private long _maxSampleMs;
    private long _buildCount;
    private volatile int _refPendingCount;
    private volatile int _refConfirmedCount;

    private static readonly long StartTimestamp = Stopwatch.GetTimestamp();

    private static long NowMs() => (long)((Stopwatch.GetTimestamp() - StartTimestamp) * 1000.0 / Stopwatch.Frequency);

    private static string IsoNowUtc() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- HTTP side

    public string GetSnapshot(string requestedPage, bool history, int waitMs, out bool stale)
    {
        stale = false;
        long startMs = NowMs();
        // Resolve an omitted page before taking the watch key: otherwise "auto" and "p1"
        // would both be built for the first five seconds, duplicating every page build.
        var key = (string.IsNullOrEmpty(requestedPage) ? _defaultPage : requestedPage, history);
        lock (_gate)
        {
            string session = _sessionId;
            if (session.Length == 0 || _state == "waiting")
            {
                stale = true;
                return _simpleSnapshot.Length > 0 ? _simpleSnapshot : SimpleJson();
            }
            _watchUntilMs[key] = startMs + 5000;
            _wantAtMs[key] = startMs;

            PageEntry? entry = null;
            long deadline = startMs + waitMs;
            while (session == _sessionId)
            {
                if (_pages.TryGetValue(key, out entry) && entry.BuiltAtMs >= startMs) break;
                long remaining = deadline - NowMs();
                if (remaining <= 0) break;
                Monitor.Wait(_gate, (int)Math.Min(remaining, 200));
            }

            // A slow page must never borrow a different tab's geometry or statistics.
            if (session == _sessionId && entry != null)
            {
                stale = NowMs() - entry.BuiltAtMs > 3000;
                return entry.Json;
            }
        }

        stale = true;
        return SimpleJson();
    }

    public string GetHealthJson()
    {
        var json = new Json(256);
        json.BeginObject();
        json.Prop("ok", true);
        json.Prop("mod", "DashboardWeb");
        json.Prop("version", DashboardWebPlugin.PluginVersion);
        json.Prop("build", DashboardWebPlugin.BuildTag);
        json.Prop("state", _state);
        json.Prop("sessionId", _sessionId);
        json.Prop("gameVersion", _gameVersion);
        json.Prop("sequence", Interlocked.Read(ref _sequence));
        json.Key("grid").Raw(_gridJson);
        json.Prop("calcActive", _calcWasActive);
        json.Prop("lastCalcEndMs", _lastCalcEndMs);
        json.Prop("refPending", _refPendingCount);
        json.Prop("refConfirmed", _refConfirmedCount);
        json.Prop("lastHistoryMs", _lastHistoryMs);
        json.Prop("historySamples", _history.SampleCount);
        json.Prop("builds", _buildCount);
        json.Prop("lastSampleMs", _lastSampleMs);
        json.Prop("maxSampleMs", _maxSampleMs);
        lock (_gate) json.Prop("watched", _watchUntilMs.Count);
        json.Prop("warning", _aliveWarning);
        json.EndObject();
        return json.ToString();
    }

    private string SimpleJson()
    {
        var json = new Json(256);
        json.BeginObject();
        json.Prop("schemaVersion", 1);
        json.Prop("sessionId", _sessionId);
        json.Prop("sequence", Interlocked.Increment(ref _sequence));
        json.Prop("state", _state);
        json.Prop("sampledAt", IsoNowUtc());
        json.Prop("gameVersion", _gameVersion);
        json.Prop("modVersion", DashboardWebPlugin.PluginVersion);
        json.Key("grid").Raw(_gridJson);
        json.Key("pages").Raw(_catalogJson);
        json.NullProp("page");
        json.Key("cards").BeginArray().EndArray();
        json.EndObject();
        return json.ToString();
    }

    // ---------------------------------------------------------------- main thread

    public void Tick()
    {
        long now = NowMs();
        if (now - _lastTickMs < 50) return; // 20 Hz is plenty for a web dashboard
        _lastTickMs = now;

        try
        {
            TickCore(now);
        }
        catch (Exception ex)
        {
            _aliveWarning = ex.GetType().Name + ": " + ex.Message;
            DashboardWebPlugin.Log?.LogWarning($"DashboardWeb sampling failed: {_aliveWarning}");
        }
    }

    private void TickCore(long now)
    {
        GameData? data = GameMain.data;
        if (data != null && SafeBool(() => DSPGame.IsMenuDemo))
        {
            // The title-screen demo also loads a GameData; it must not look like a player save.
            data = null;
        }
        if (data == null)
        {
            if (_sessionData != null || _state != "menu")
            {
                ResetSession();
                _state = "menu";
                RebuildSimple(now);
            }
            else if (now - _lastSessionCheckMs > 1000)
            {
                RebuildSimple(now);
            }
            _lastSessionCheckMs = now;
            return;
        }

        var charts = data.statistics?.charts;
        if (charts == null || charts.statPlans?.buffer == null || charts.dashboardLayout?.pages == null)
        {
            if (_sessionData != null) ResetSession();
            _state = "waiting";
            RebuildSimple(now);
            return;
        }

        if (!ReferenceEquals(data, _sessionData))
        {
            ResetSession();
            _sessionData = data;
            _overhaul = BepInEx.Bootstrap.Chainloader.PluginInfos?.ContainsKey("org.fyyy.dashboardoverhaul") == true;
            _sessionId = "s-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + (Interlocked.Increment(ref _sequence) % 1000);
            _gameVersion = SafeGameVersion();
        }

        _state = GameMain.isPaused ? "paused" : "running";
        bool paused = _state == "paused";

        if (_lastSessionCheckMs == 0 || now - _lastSessionCheckMs >= 500)
        {
            RebuildCatalog(charts);
            _lastSessionCheckMs = now;
        }

        ObserveCalculator(data);

        _due.Clear();
        _expired.Clear();
        bool wantsHistory = false;
        int refresh = RefreshMs();
        lock (_gate)
        {
            foreach (var pair in _watchUntilMs)
            {
                if (pair.Value < now) { _expired.Add(pair.Key); continue; }
                wantsHistory |= pair.Key.History;
                // Build only for a page that does not exist yet or for a request that arrived
                // after the last build. This turns the old fixed 600 ms rebuild loop into
                // demand-driven work (one build per browser poll instead of ~1.7).
                bool due = !_pages.TryGetValue(pair.Key, out var entry);
                if (!due && _wantAtMs.TryGetValue(pair.Key, out long wantAt) && wantAt > entry!.BuiltAtMs)
                    due = now - entry.BuiltAtMs >= refresh;
                if (due) _due.Add(pair.Key);
            }
            foreach (var key in _expired) { _watchUntilMs.Remove(key); _pages.Remove(key); _wantAtMs.Remove(key); }
            if (_due.Count > 2) _due.Sort((a, b) =>
                (_pages.TryGetValue(a, out var x) ? x.BuiltAtMs : 0).CompareTo(_pages.TryGetValue(b, out var y) ? y.BuiltAtMs : 0));
        }

        bool enabled = DashboardWebPlugin.CfgHistory?.Value ?? true;
        if (paused && wantsHistory && enabled)
        {
            // Values do not change while paused. Keep the last payload without rescanning.
            _lastHistoryMs = 0;
        }
        else
        {
            long started = Stopwatch.GetTimestamp();
            _history.Tick(now, wantsHistory && enabled ? HistoryRefreshMs() : 0);
            _lastHistoryMs = (Stopwatch.GetTimestamp() - started) * 1000 / Stopwatch.Frequency;
        }
        // One page per tick bounds the longest main-thread slice. A second page (another
        // device or tab) waits one 50 ms tick; no page borrows another page's data.
        if (_due.Count > 0)
            BuildPage(data, charts, _due[0], now, enabled && _due[0].History, paused ? 600000 : DetailRefreshMs());
    }

    private int RefreshMs()
    {
        int value = DashboardWebPlugin.CfgRefreshMs?.Value ?? 600;
        return Mathf.Clamp(value, 200, 5000);
    }

    private int HistoryRefreshMs()
    {
        int value = DashboardWebPlugin.CfgHistoryMs?.Value ?? 3000;
        return Mathf.Clamp(value, 1000, 20000);
    }

    private int DetailRefreshMs() => Math.Max(HistoryRefreshMs(), 5000);

    private int ReferenceRefreshMs()
    {
        int value = DashboardWebPlugin.CfgReferenceMs?.Value ?? 30000;
        return Mathf.Clamp(value, 5000, 300000);
    }

    private void ResetSession()
    {
        _sessionData = null;
        _sessionId = string.Empty;
        _simpleSnapshot = string.Empty;
        _loggedFirstSnapshot = false;
        _lastSessionCheckMs = 0;
        _calcWasActive = false;
        _lastCalcEndMs = 0;
        _lastHistoryMs = _lastSampleMs = _maxSampleMs = 0;
        _aliveWarning = _gameVersion = string.Empty;
        _canvas = new DashboardCanvas();
        _catalogJson = "[]";
        _gridJson = "{\"x\":8,\"y\":8}";
        _refPending.Clear();
        _refPendingCount = 0;
        _refEnqueueAtMs.Clear();
        _refConfirmedAtMs.Clear();
        _refConfirmedCount = 0;
        _wantAtMs.Clear();
        _defaultPage = "p1";
        _buildCount = 0;
        _history.Reset();
        _details.Reset();
        lock (_gate)
        {
            _pages.Clear();
            _watchUntilMs.Clear();
            Monitor.PulseAll(_gate);
        }
    }

    private static string SafeGameVersion()
    {
        try { return GameConfig.gameVersion.ToFullString(); }
        catch { return string.Empty; }
    }

    private void ObserveCalculator(GameData data)
    {
        bool active;
        try
        {
            active = data.statistics.production.extraInfoCalculator.calculating;
        }
        catch
        {
            return;
        }

        if (active && !_calcWasActive)
        {
            // A new native batch started. Anything already queued will be included in it.
            _calcWasActive = true;
            return;
        }

        if (!active && _calcWasActive)
        {
            long now = NowMs();
            _lastCalcEndMs = now;
            foreach (int planId in _refPending) _refConfirmedAtMs[planId] = now;
            _refPending.Clear();
            _refPendingCount = 0;
            _refConfirmedCount = _refConfirmedAtMs.Count;
            _calcWasActive = false;
        }
    }

    private void RequestReference(GameData data, StatPlan plan, long now)
    {
        if (GameMain.isPaused) return;
        bool calculating = data.statistics.production.extraInfoCalculator.calculating;
        // Never extend a running batch: the calculator would process a factory again and
        // could keep the batch alive indefinitely as page builds keep arriving.
        if (calculating) return;
        // The native calculator processes one factory per game tick. Without a global gate
        // the next page build queues another batch as soon as the previous ends, keeping it
        // busy almost continuously while a page is open.
        if (_lastCalcEndMs > 0 && now - _lastCalcEndMs < ReferenceRefreshMs()) return;
        if (_refEnqueueAtMs.TryGetValue(plan.id, out long last) && now - last < 2500) return;
        _refEnqueueAtMs[plan.id] = now;
        try
        {
            switch (plan)
            {
                case AstroItemProductionStatPlan production:
                    production.CalculateExtraInfo();
                    _refPending.Add(plan.id);
                    _refPendingCount = _refPending.Count;
                    break;
                case AstroStorageStatPlan storage:
                    storage.CalculateExtraInfo();
                    _refPending.Add(plan.id);
                    _refPendingCount = _refPending.Count;
                    break;
            }
        }
        catch (Exception ex)
        {
            DashboardWebPlugin.Log?.LogDebug($"DashboardWeb: reference request for plan {plan.id} failed: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- catalog

    private void RebuildCatalog(CustomCharts charts)
    {
        var pages = charts.dashboardLayout.pages;
        var json = new Json(2048);
        json.BeginArray();
        int maxX = 8, maxY = 8;
        string firstPage = "p1";
        bool haveFirstPage = false;

        for (int slot = 1; slot < DashboardLayout.MAX_PAGE_COUNT && slot < pages.Length; slot++)
        {
            var page = pages[slot];
            if (page == null) continue;
            if (!haveFirstPage) { firstPage = "p" + slot; haveFirstPage = true; }
            json.BeginObject();
            json.Prop("id", "p" + slot);
            json.Prop("name", PageName(page, slot));
            json.Prop("charts", page.chartDatas?.Count ?? 0);
            json.EndObject();

            if (page.chartDatas != null)
            {
                foreach (var chart in page.chartDatas)
                {
                    if (chart == null) continue;
                    maxX = Math.Max(maxX, chart.pos.x + Math.Max(1, chart.size.x));
                    maxY = Math.Max(maxY, chart.pos.y + Math.Max(1, chart.size.y));
                }
            }
        }

        json.EndArray();
        _defaultPage = firstPage;
        string catalog = json.ToString();
        string grid = _canvas.Capture(maxX, maxY);
        if (grid == _gridJson && catalog == _catalogJson) return;
        _catalogJson = catalog;
        _gridJson = grid;
        // Even when paused, immediately resample every watched page on a geometry change.
        lock (_gate) _pages.Clear();
    }

    private static string PageName(DashboardPage page, int slot)
    {
        return string.IsNullOrEmpty(page.name) ? slot.ToString(CultureInfo.InvariantCulture) : page.name;
    }

    private void RebuildSimple(long now)
    {
        _simpleSnapshot = SimpleJson();
    }

    // ---------------------------------------------------------------- page build

    private void BuildPage(GameData data, CustomCharts charts, (string Page, bool History) key, long now, bool history, int detailRefresh)
    {
        long sampleStarted = Stopwatch.GetTimestamp();
        var pages = charts.dashboardLayout.pages;
        int slot = PageSlotOf(key.Page, charts);
        string effectiveId = "p" + slot;
        string pageName = string.Empty;

        var json = new Json(16 * 1024);
        json.BeginObject();
        json.Prop("schemaVersion", 1);
        json.Prop("sessionId", _sessionId);
        json.Prop("sequence", Interlocked.Increment(ref _sequence));
        json.Prop("state", _state);
        json.Prop("sampledAt", IsoNowUtc());
        json.Prop("gameVersion", _gameVersion);
        json.Prop("modVersion", DashboardWebPlugin.PluginVersion);
        json.Key("grid").Raw(_gridJson);
        json.Key("pages").Raw(_catalogJson);

        DashboardPage? page = slot >= 1 && slot < pages.Length ? pages[slot] : null;
        if (page != null) pageName = PageName(page, slot);

        json.Key("page").BeginObject()
            .Prop("id", effectiveId)
            .Prop("name", pageName)
            .Prop("index", slot)
            .EndObject();

        json.Prop("overhaul", _overhaul);
        json.Prop("includeHistory", history);
        json.Key("cards").BeginArray();
        if (page?.chartDatas != null)
        {
            for (int i = 0; i < page.chartDatas.Count; i++)
            {
                ChartData chart = page.chartDatas[i];
                if (chart == null) continue;
                string cardId = effectiveId + "-" + i.ToString(CultureInfo.InvariantCulture);
                try
                {
                    WriteCard(json, data, charts, chart, cardId, now, history, detailRefresh);
                }
                catch (Exception ex)
                {
                    json.BeginObject();
                    json.Prop("id", cardId);
                    json.Prop("planId", chart.statPlanId);
                    json.Prop("type", "unknown");
                    json.Prop("typeId", 0);
                    json.Prop("name", "图表 " + chart.statPlanId);
                    WritePosition(json, chart);
                    json.Prop("state", "error");
                    json.Prop("note", "读取图表失败: " + ex.GetType().Name);
                    json.Key("data").BeginObject().EndObject();
                    json.EndObject();
                    DashboardWebPlugin.Log?.LogDebug($"DashboardWeb: card {cardId} failed: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
        json.EndArray();
        json.EndObject();

        string jsonText = json.ToString();
        long elapsedMs = (long)((Stopwatch.GetTimestamp() - sampleStarted) * 1000.0 / Stopwatch.Frequency);
        _lastSampleMs = elapsedMs;
        _buildCount++;
        if (elapsedMs > _maxSampleMs) _maxSampleMs = elapsedMs;
        if (elapsedMs > 25) DashboardWebPlugin.Log?.LogWarning($"DashboardWeb: page build took {elapsedMs} ms (cards={page?.chartDatas?.Count ?? 0})");

        var entry = new PageEntry
        {
            Json = jsonText,
            BuiltAtMs = now
        };

        lock (_gate)
        {
            _pages[key] = entry;
            Monitor.PulseAll(_gate);
        }

        if (!_loggedFirstSnapshot)
        {
            _loggedFirstSnapshot = true;
            DashboardWebPlugin.Log?.LogInfo($"DashboardWeb: first snapshot ready; page={effectiveId} '{pageName}', cards={(page?.chartDatas?.Count ?? 0)}, grid={_gridJson}, size={entry.Json.Length} bytes");
        }

    }

    private static int PageSlotOf(string pageId, CustomCharts charts)
    {
        var pages = charts.dashboardLayout.pages;
        if (pageId.StartsWith("p", StringComparison.Ordinal) &&
            int.TryParse(pageId.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot) &&
            slot >= 1 && slot < pages.Length && pages[slot] != null)
        {
            return slot;
        }

        for (int i = 1; i < pages.Length; i++)
            if (pages[i] != null) return i;
        return 1;
    }

    // ---------------------------------------------------------------- card

    private static void WritePosition(Json json, ChartData chart)
    {
        json.Prop("presetIndex", chart.presetIndex);
        json.Prop("layout", chart.displayTypeParams != null && chart.displayTypeParams.Length > 0 ? chart.displayTypeParams[0] : 0);
        // The meaning of displayTypeParams depends on the chart type/preset (tech layout,
        // power graph/layout, dyson monitored item/speed mode, resource filter, ...).
        // Send the raw 16-slot array so the page never has to guess from the first slot.
        json.Key("displayParams").BeginArray();
        if (chart.displayTypeParams != null)
            for (int i = 0; i < chart.displayTypeParams.Length; i++) json.Value(chart.displayTypeParams[i]);
        json.EndArray();
        json.Prop("locked", chart.locked);
        json.Prop("depth", chart.depth);
        json.Key("pos").BeginObject()
            .Prop("x", chart.pos.x).Prop("y", chart.pos.y)
            .Prop("w", Math.Max(1, chart.size.x)).Prop("h", Math.Max(1, chart.size.y))
            .EndObject();
    }

    private void WriteCard(Json json, GameData data, CustomCharts charts, ChartData chart, string cardId, long now, bool history, int detailRefresh)
    {
        StatPlan? plan = ResolvePlan(charts, chart.statPlanId);
        if (plan == null)
        {
            json.BeginObject().Prop("id", cardId).Prop("planId", chart.statPlanId);
            WritePosition(json, chart);
            json.Prop("typeId", 0);
            json.Prop("type", "unknown");
            json.Prop("name", "#" + chart.statPlanId);
            json.NullProp("icon");
            json.Prop("state", "empty");
            json.Prop("note", "统计项已被删除或尚未加载");
            json.Key("data").BeginObject().EndObject();
            json.EndObject();
            return;
        }

        string? icon = null;
        string cardState = "ready";
        string? note = null;
        string dataJson = string.Empty;

        switch (plan)
        {
            case AstroItemProductionStatPlan p:
                icon = p.itemId > 0 ? "item:" + p.itemId : null;
                dataJson = BuildItemProduction(data, p, chart, now, history);
                break;
            case AstroPowerStatPlan p:
                dataJson = BuildPower(data, p, chart, now, detailRefresh);
                break;
            case TechStatPlan p:
                dataJson = BuildTech(p, out string? techIcon, chart, now, history, detailRefresh);
                icon = techIcon;
                break;
            case DysonSphereStatPlan p:
                dataJson = BuildDyson(p, chart);
                break;
            case AstroStorageStatPlan p:
                icon = p.itemId > 0 ? "item:" + p.itemId : null;
                dataJson = BuildStorage(p);
                break;
            case AstroTransportStatPlan p:
                dataJson = BuildTransport(p);
                break;
            case AstroResourceStatPlan p:
                dataJson = BuildResource(p, chart);
                break;
            case VeinGroupStatPlan p:
                dataJson = BuildVeinGroup(p);
                break;
            case PlanetATFieldStatPlan p:
                dataJson = BuildAtField(p);
                break;
            case SingleMonitorStatPlan p:
                dataJson = BuildSingleMonitor(p);
                break;
            case SingleProducerStatPlan p:
                icon = p.producerProtoId > 0 ? "item:" + p.producerProtoId : null;
                dataJson = BuildSingleProducer(p);
                break;
            case SingleStorageStatPlan p:
                dataJson = BuildSingleStorage(p, chart);
                break;
            default:
                cardState = "unsupported";
                note = "此统计项类型暂未在网页版支持";
                dataJson = "{\"note\":\"unsupported\"}";
                break;
        }

        // Finish all potentially throwing game reads before starting a card in the shared writer.
        string name = plan.displayName, abbr = plan.abbr;
        json.BeginObject().Prop("id", cardId).Prop("planId", chart.statPlanId);
        WritePosition(json, chart);
        json.Prop("typeId", (int)plan.type);
        json.Prop("type", TypeName(plan.type));
        json.Prop("name", name);
        json.Prop("abbr", abbr);
        json.Prop("icon", icon);
        json.Prop("state", cardState);
        json.Prop("note", note);
        json.Key("data").Raw(dataJson);
        json.EndObject();
    }

    private static StatPlan? ResolvePlan(CustomCharts charts, int id)
    {
        var pool = charts.statPlans;
        if (pool?.buffer == null || id <= 0 || id >= pool.buffer.Length) return null;
        var plan = pool.buffer[id];
        if (plan == null || plan.id != id) return null;
        return plan;
    }

    private static string TypeName(EStatPlanType type) => type switch
    {
        EStatPlanType.AstroItemProduction => "itemProduction",
        EStatPlanType.AstroPower => "power",
        EStatPlanType.DysonSphere => "dyson",
        EStatPlanType.AstroTransport => "transport",
        EStatPlanType.AstroStorage => "storage",
        EStatPlanType.AstroKill => "kill",
        EStatPlanType.AstroResource => "resource",
        EStatPlanType.Tech => "tech",
        EStatPlanType.PlanetATField => "atField",
        EStatPlanType.VeinGroup => "veinGroup",
        EStatPlanType.GroupProducter => "groupProducer",
        EStatPlanType.SingleProducer => "singleProducer",
        EStatPlanType.SingleFractionator => "singleFractionator",
        EStatPlanType.SingleEjector => "singleEjector",
        EStatPlanType.SingleStorage => "singleStorage",
        EStatPlanType.SingleMonitor => "singleMonitor",
        EStatPlanType.SingleInserter => "singleInserter",
        EStatPlanType.SingleSolarPowerGen => "singleSolar",
        EStatPlanType.SingleGammaPowerGen => "singleGamma",
        EStatPlanType.SingleFuelPowerGen => "singleFuel",
        EStatPlanType.SinglePowerCharger => "singleCharger",
        EStatPlanType.SingleBattleBase => "singleBattleBase",
        EStatPlanType.DFGroundBase => "dfGroundBase",
        EStatPlanType.Warning => "warning",
        _ => "unknown"
    };

    // ---------------------------------------------------------------- per type data

    private string BuildItemProduction(GameData data, AstroItemProductionStatPlan plan, ChartData chart, long now, bool history)
    {
        plan.CalculateProductionAndConsumption(out long production, out long consumption);
        plan.CalculateImportAndExport(out long import, out long export);
        plan.GetItemsCyclicRefSpeed(out float refProduction, out float refConsumption);
        plan.GetGalacticTransportStorageCount(out long importStorage, out long exportStorage);
        plan.GetItemsStorageGroupCount(out long storageCount, out long trashCount);
        RequestReference(data, plan, now);

        int level = plan.timeLevel;
        bool total = level == 5;
        double divisor = VanillaFormat.Divisor(level);
        double prod = Math.Abs((double)production) / divisor;
        double cons = Math.Abs((double)consumption) / divisor;
        double imp = Math.Abs((double)import) / divisor;
        double exp = Math.Abs((double)export) / divisor;
        long confirmWindow = Math.Max(60000L, ReferenceRefreshMs() * 2L);
        bool confirmed = _refConfirmedAtMs.TryGetValue(plan.id, out long confirmedAt) && now - confirmedAt < confirmWindow;
        bool ready = refProduction > 0 || refConsumption > 0 || confirmed || plan.astroFilter == -2;
        string refState = !ready ? "pending" : GameMain.isPaused ? "stale" : "ready";
        var json = new Json(2048).BeginObject();
        json.Prop("itemId", plan.itemId).Prop("itemName", ItemName(plan.itemId));
        WriteScope(json, data, plan.astroFilter);
        json.Prop("timeLevel", level).Prop("isTotal", total).Prop("unit", total ? "" : "/min");
        json.Prop("production", prod).Prop("consumption", cons);
        json.Prop("refProduction", refProduction).Prop("refConsumption", refConsumption);
        json.Prop("refState", refState).Prop("refUpdating", _calcWasActive);
        json.Prop("importRate", imp).Prop("exportRate", exp);
        json.Prop("importStorage", importStorage).Prop("exportStorage", exportStorage);
        json.Prop("storage", storageCount).Prop("trash", trashCount);
        int layout = chart.displayTypeParams is { Length: > 0 } ? chart.displayTypeParams[0] : 0;
        ProductionDisplay.Write(json, chart.presetIndex, layout, level, _overhaul, refState, prod, cons,
            refProduction, refConsumption, imp, exp, importStorage, exportStorage, storageCount, trashCount);
        _history.Write(json, plan, now, history && ProductionDisplay.Graph(chart.presetIndex) != "none");
        return json.EndObject().ToString();
    }

    private string BuildPower(GameData data, AstroPowerStatPlan plan, ChartData chart, long now, int detailRefresh)
    {
        var json = new Json(1024).BeginObject().Prop("timeLevel", plan.timeLevel);
        long generation, consumption, discharging, charging, shieldPower, accumulated;
        if (plan.timeLevel < 0)
        {
            // Do not substitute a planet-wide value for a missing/deleted network.
            PowerNetwork? network = null;
            int id = -1;
            try { id = plan.networkId; if (id > 0) network = plan.GetPowerNetwork(); }
            catch (Exception ex) { DashboardWebPlugin.Log?.LogDebug("DashboardWeb: power network unavailable: " + ex.GetType().Name); }
            if (network == null || network.id != id)
                return json.Prop("valid", false).Prop("networkId", -1).NullProp("generation").NullProp("consumption").EndObject().ToString();
            generation = network.energyCapacity * 60L;
            consumption = network.energyRequired * 60L;
            discharging = network.energyDischarge * 60L;
            charging = network.energyCharge * 60L;
            shieldPower = Math.Max(0L, network.energyExport) * 60L;
            accumulated = network.energyStored;
            json.Prop("networkId", id).Prop("capacityW", generation).Prop("requiredW", consumption)
                .Prop("dischargeW", discharging).Prop("chargeW", charging).Prop("storedJ", accumulated)
                .Prop("generatorRatio", network.generaterRatio).Prop("consumerRatio", network.consumerRatio);
        }
        else
        {
            plan.CalculateAstroPowerBaseInfo(out generation, out consumption, out discharging,
                out charging, out shieldPower, out accumulated, out long energyConsumption);
            json.Prop("networkId", -1).Prop("energyConsumption", energyConsumption)
                .Prop("energyConsumptionText", VanillaFormat.Kmg(energyConsumption));
        }
        json.Prop("valid", true).Prop("generation", generation).Prop("consumption", consumption)
            .Prop("charging", charging).Prop("discharging", discharging).Prop("shieldPower", shieldPower)
            .Prop("accumulated", accumulated).Prop("generationText", VanillaFormat.Kmg(generation))
            .Prop("consumptionText", VanillaFormat.Kmg(consumption)).Prop("chargingText", VanillaFormat.Kmg(charging))
            .Prop("dischargingText", VanillaFormat.Kmg(discharging)).Prop("shieldPowerText", VanillaFormat.Kmg(shieldPower))
            .Prop("accumulatedText", VanillaFormat.Kmg(accumulated)).Prop("powerUnit", "W").Prop("energyUnit", "J");
        if (chart.presetIndex == 3) _details.WritePower(json, data, plan, now, detailRefresh);
        return json.EndObject().ToString();
    }

    private string BuildTech(TechStatPlan plan, out string? icon, ChartData chart, long now, bool history, int detailRefresh)
    {
        plan.GetResearchingTechInfo(out int techId, out float progress, out int speed, out long remainSec);
        icon = techId > 0 ? "tech:" + techId : null;
        var json = new Json(512).BeginObject();
        json.Prop("techId", techId).Prop("techName", techId > 0 ? TechName(techId) : string.Empty)
            .Prop("progress", progress).Prop("speed", speed).Prop("speedText", VanillaFormat.Kmg1000(speed))
            .Prop("remainSeconds", remainSec).Prop("remainText", VanillaFormat.TechTime(remainSec))
            .Prop("timeLevel", plan.timeLevel);
        if (history && chart.presetIndex == 2 && techId > 0) _details.WriteTech(json, plan, now, detailRefresh);
        return json.EndObject().ToString();
    }

    /// <summary>UIChartDysonSphere: (long)((float)value / statPeriod + 0.5f).</summary>
    private static long DysonRate(long value, double period)
        => (long)((float)value / (float)(period > 0.0 ? period : 1.0) + 0.5f);

    private static string BuildDyson(DysonSphereStatPlan plan, ChartData chart)
    {
        // preset 3 draws the layer diagram from layersBufferData/swarmBufferData.
        // RefreshDetailData() fills the arrays and refreshes the Sp/Cp sums first.
        if (chart.presetIndex == 3) { try { plan.RefreshDetailData(); } catch { } }
        bool valid = SafeBool(() => plan.valid);
        long sailCount = SafeLong(() => plan.GetSailCount());
        long nodeCount = SafeLong(() => plan.GetNodeCount());
        long frameCount = SafeLong(() => plan.GetFrameCount());
        long shellCount = SafeLong(() => plan.GetShellCount());
        long plannedSp = SafeLong(() => plan.GetPlannedSp());
        long constructedSp = SafeLong(() => plan.GetConstructedSp());
        long plannedCp = SafeLong(() => plan.GetPlannedCp());
        long constructedCp = SafeLong(() => plan.GetConstructedCp());
        long swarmPower = SafeLong(() => plan.GetSwarmPowerGen());
        long cellPower = SafeLong(() => plan.GetCurrentCellPowerGen());
        long structurePower = SafeLong(() => plan.GetCurrentStructurePowerGen());
        long plannedShellPower = SafeLong(() => plan.GetPlannedShellPowerGen());
        long capacity = SafeLong(() => plan.GetPowerCapacity());
        long energyReq = SafeLong(() => plan.GetEnergyReqCurrentTick());
        long dfhRequire = SafeLong(() => plan.GetDFHRequire());
        double luminosity = SafeDouble(() => plan.GetLuminosity());
        double sufficiency = SafeDouble(() => plan.GetSufficiency());

        int timeLevel = -1;
        try { timeLevel = plan.timeLevel; } catch { }
        int detailLevel = 0;
        try { detailLevel = plan.detailLevel; } catch { }
        double period = VanillaFormat.Divisor(timeLevel);
        bool total = timeLevel == 5;

        long sailProd = 0, sailCons = 0, structureProd = 0, cellProd = 0;
        try { plan.CalculateStatSpeed(out sailProd, out sailCons, out structureProd, out cellProd); } catch { }
        long sailProdRate = DysonRate(sailProd, period);
        long sailConsRate = DysonRate(sailCons, period);
        long structureProdRate = DysonRate(structureProd, period);
        long cellProdRate = DysonRate(cellProd, period);

        long totalPower = unchecked(structurePower + cellPower + swarmPower);
        long shellPower = unchecked(structurePower + cellPower);

        var json = new Json(2048);
        json.BeginObject();
        json.Prop("valid", valid);
        json.Prop("timeLevel", timeLevel).Prop("isTotal", total).Prop("detailLevel", detailLevel)
            .Prop("statPeriod", period);
        json.Prop("sailCount", sailCount).Prop("sailCountText", VanillaFormat.KmgCompact(sailCount));
        json.Prop("nodeCount", nodeCount).Prop("nodeCountText", VanillaFormat.KmgCompact(nodeCount));
        json.Prop("frameCount", frameCount).Prop("frameCountText", VanillaFormat.KmgCompact(frameCount));
        json.Prop("shellCount", shellCount).Prop("shellCountText", VanillaFormat.KmgCompact(shellCount));
        json.Prop("plannedSp", plannedSp).Prop("constructedSp", constructedSp);
        json.Prop("plannedCp", plannedCp).Prop("constructedCp", constructedCp);
        json.Prop("remainSp", plannedSp - constructedSp).Prop("remainCp", plannedCp - constructedCp);
        json.Prop("constructedSpText", VanillaFormat.KmgCompact(constructedSp))
            .Prop("remainSpText", VanillaFormat.KmgCompact(plannedSp - constructedSp))
            .Prop("constructedCpText", VanillaFormat.KmgCompact(constructedCp))
            .Prop("remainCpText", VanillaFormat.KmgCompact(plannedCp - constructedCp));
        json.Prop("swarmPower", swarmPower).Prop("cellPower", cellPower)
            .Prop("structurePower", structurePower).Prop("plannedShellPower", plannedShellPower);
        json.Prop("luminosity", luminosity).Prop("luminosityText", luminosity.ToString("F3", CultureInfo.InvariantCulture));
        json.Prop("capacity", capacity).Prop("energyReq", energyReq).Prop("sufficiency", sufficiency);
        json.Prop("sufficiencyText", sufficiency.ToString("f1", CultureInfo.InvariantCulture) + " %");
        json.Prop("dfhRequire", dfhRequire);
        json.Prop("totalPower", totalPower).Prop("shellPower", shellPower);
        json.Prop("swarmPowerText", VanillaFormat.KmgPower(swarmPower))
            .Prop("structurePowerText", VanillaFormat.KmgPower(structurePower))
            .Prop("cellPowerText", VanillaFormat.KmgPower(cellPower))
            .Prop("shellPowerText", VanillaFormat.KmgPower(shellPower))
            .Prop("totalPowerText", VanillaFormat.KmgPower(totalPower))
            .Prop("capacityText", VanillaFormat.KmgPower(capacity))
            .Prop("energyReqText", VanillaFormat.KmgPower(energyReq))
            .Prop("dfhRequireText", VanillaFormat.KmgPower(-dfhRequire));
        json.Prop("sailProduction", sailProd).Prop("sailConsumption", sailCons);
        json.Prop("structureProduction", structureProd).Prop("cellProduction", cellProd);
        json.Prop("sailProdRate", sailProdRate).Prop("sailConsRate", sailConsRate);
        json.Prop("structureProdRate", structureProdRate).Prop("cellProdRate", cellProdRate);
        json.Prop("sailProdText", VanillaFormat.KmgCompact(sailProdRate))
            .Prop("sailConsText", VanillaFormat.KmgCompact(sailConsRate))
            .Prop("structureProdText", VanillaFormat.KmgCompact(structureProdRate))
            .Prop("cellProdText", VanillaFormat.KmgCompact(cellProdRate));
        // UIChartDysonSphere preset 1 uses WriteCommaULong for the two-element layout.
        json.Prop("sailProdComma", VanillaFormat.Thousands(sailProdRate))
            .Prop("sailConsComma", VanillaFormat.Thousands(sailConsRate));
        if (chart.presetIndex == 2) WriteDysonHistory(json, plan, detailLevel);
        if (chart.presetIndex == 3) WriteDysonGraph(json, plan);
        json.EndObject();
        return json.ToString();
    }

    private static void WriteDysonGraph(Json json, DysonSphereStatPlan plan)
    {
        try
        {
            float[] layers = plan.layersBufferData ?? Array.Empty<float>();
            float[] swarm = plan.swarmBufferData ?? Array.Empty<float>();
            int layerCount = 0;
            try
            {
                var sphere = plan.sphere;
                if (sphere?.layersSorted != null)
                    for (int i = 0; i < sphere.layersSorted.Length; i++)
                        if (sphere.layersSorted[i] != null) layerCount++;
            }
            catch { }
            json.Key("graph").BeginObject()
                .Prop("innermostLayerRadiuIndex", SafeLong(() => plan.innermostLayerRadiuIndex))
                .Prop("layerCount", layerCount)
                .Key("layersBufferData").BeginArray();
            for (int i = 0; i < layers.Length; i++) json.Value(layers[i]);
            json.EndArray().Key("swarmBufferData").BeginArray();
            for (int i = 0; i < swarm.Length; i++) json.Value(swarm[i]);
            json.EndArray().EndObject();
        }
        catch { json.NullProp("graph"); }
    }

    private static void WriteDysonHistory(Json json, DysonSphereStatPlan plan, int detailLevel)
    {
        long[] sail = new long[1200], structure = new long[1200], cell = new long[1200];
        bool ok = true;
        try { plan.CalculateStatDetail(out _, out _, out _, out _, sail, structure, cell); }
        catch { ok = false; }
        int detailLevelTick = detailLevel switch { 0 => 6, 1 => 60, 2 => 360, 3 => 3600, 4 => 36000, _ => 1 };
        int firstColumn = 10;
        try
        {
            firstColumn = (int)(GameMain.gameTick % (detailLevelTick * 10)) / detailLevelTick;
            if (firstColumn == 0) firstColumn = 10;
        }
        catch { }
        json.Prop("firstColumnDataCount", firstColumn).Prop("columnDataCount", 10).Prop("columns", 60);
        if (!ok) { json.NullProp("dysonHistory"); return; }
        json.Key("dysonHistory").BeginObject();
        WriteDysonSeries(json, "sail", sail, firstColumn, true);
        WriteDysonSeries(json, "structure", structure, firstColumn, false);
        WriteDysonSeries(json, "cell", cell, firstColumn, false);
        json.EndObject();
    }

    private static void WriteDysonSeries(Json json, string name, long[] detail, int firstColumn, bool twoSided)
    {
        long[] product = DysonColumns(detail, 0, firstColumn);
        long[] consume = twoSided ? DysonColumns(detail, 600, firstColumn) : new long[60];
        long peak = 0;
        for (int i = 0; i < product.Length; i++)
        {
            if (product[i] > peak) peak = product[i];
            if (consume[i] > peak) peak = consume[i];
        }
        json.Key(name).BeginObject().Key("product").BeginArray();
        for (int i = 0; i < product.Length; i++) json.Value(product[i]);
        json.EndArray().Key("consume").BeginArray();
        for (int i = 0; i < consume.Length; i++) json.Value(consume[i]);
        json.EndArray().Prop("peak", peak).EndObject();
    }

    /// <summary>
    /// UIChartDysonSphere.ComputePeak semantics: the newest (right-most) column holds
    /// firstColumnDataCount samples, every older column holds columnDataCount=10 samples,
    /// walking the 600-sample half backwards. Returns the 60 column sums oldest→newest.
    /// </summary>
    private static long[] DysonColumns(long[] detail, int offset, int firstColumn)
    {
        var columns = new long[60];
        if (firstColumn < 1) firstColumn = 1;
        if (firstColumn > 10) firstColumn = 10;
        int cursor = 59;
        long sum = 0;
        for (int i = offset + 600 - firstColumn; i < offset + 600; i++)
            sum = unchecked(sum + detail[i]);
        columns[cursor--] = sum;
        for (int start = offset + 600 - firstColumn - 10; start >= offset && cursor >= 0; start -= 10)
        {
            sum = 0;
            for (int i = start; i < start + 10; i++) sum = unchecked(sum + detail[i]);
            columns[cursor--] = sum;
        }
        return columns;
    }

    private static string BuildStorage(AstroStorageStatPlan plan)
    {
        long[] detailed = plan.GetDetailedStorageCount();
        long total = 0;
        for (int i = 0; i < detailed.Length; i++) total += detailed[i];

        var json = new Json(384);
        json.BeginObject();
        json.Prop("itemId", plan.itemId);
        json.Prop("itemName", ItemName(plan.itemId));
        json.Prop("totalCount", (double)total);
        json.Prop("totalText", VanillaFormat.Thousands(total));
        json.Prop("storage", detailed.Length > 0 ? (double)detailed[0] : 0.0);
        json.Prop("logistics", detailed.Length > 1 ? (double)detailed[1] : 0.0);
        json.Prop("path", detailed.Length > 2 ? (double)detailed[2] : 0.0);
        json.Prop("other", detailed.Length > 3 ? (double)detailed[3] : 0.0);
        json.Prop("player", detailed.Length > 4 ? (double)detailed[4] : 0.0);
        json.EndObject();
        return json.ToString();
    }

    private static string BuildTransport(AstroTransportStatPlan plan)
    {
        plan.CalculateStatData();
        plan.CalculateShipWorkRatio(out int shipWorking, out int shipTotal);
        plan.CalculateDroneWorkRatio(out int droneWorking, out int droneTotal);
        plan.CalculateCarrierWorkRatio(out int carrierWorking, out int carrierTotal);

        var json = new Json(2048);
        json.BeginObject();
        json.Prop("isInterstellar", plan.isInterstellar);
        json.Prop("timeLevel", plan.timeLevel);
        json.Key("rows").BeginArray();
        var rows = AstroTransportStatPlan.statDatas;
        for (int i = 0; i < rows.Count && i < 64; i++)
        {
            var row = rows[i];
            json.BeginObject();
            json.Prop("itemId", row.itemId);
            json.Prop("itemName", ItemName(row.itemId));
            json.Prop("throughput", (double)row.throughput);
            json.Prop("throughputText", VanillaFormat.Kmg(row.throughput));
            json.Prop("icon", "item:" + row.itemId);
            json.EndObject();
        }
        json.EndArray();
        WriteRatio(json, "ships", shipWorking, shipTotal);
        WriteRatio(json, "drones", droneWorking, droneTotal);
        WriteRatio(json, "carriers", carrierWorking, carrierTotal);
        json.EndObject();
        return json.ToString();
    }

    private static void WriteRatio(Json json, string name, int working, int total)
    {
        json.Key(name).BeginObject().Prop("working", working).Prop("total", total).EndObject();
    }

    private static string BuildResource(AstroResourceStatPlan plan, ChartData chart)
    {
        int filter = chart.displayTypeParams != null && chart.displayTypeParams.Length > 0 ? chart.displayTypeParams[0] : 0;
        bool observed = plan.observed;
        int astroFilter = 0;
        try { astroFilter = plan.astroFilter; } catch { }
        bool galaxy = astroFilter <= 0;
        string scope = galaxy ? "galaxy" : (astroFilter % 100 == 0 ? "star" : "planet");
        int preset = chart.presetIndex;
        bool calculated = false;
        if (observed || filter == 1)
        {
            try { calculated = plan.CalculateStatData(filter); } catch { calculated = false; }
        }

        // Snapshot the shared statDatas list before any other static-buffer call can touch it.
        var rows = new List<AstroResourceStatPlan.StatData>();
        if (calculated)
        {
            var source = AstroResourceStatPlan.statDatas;
            for (int i = 0; i < source.Count && i < 128; i++) rows.Add(source[i]);
        }
        int maxCount = 0, maxValue = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.type < AstroResourceStatPlan.EAstroResourceType.Oil && row.count > maxCount) maxCount = row.count;
            if (row.type == AstroResourceStatPlan.EAstroResourceType.Vein && row.value > maxValue)
                maxValue = (int)Math.Min(int.MaxValue, row.value);
        }
        bool detailedValues = preset == 0;

        var json = new Json(2048);
        json.BeginObject();
        json.Prop("observed", observed);
        json.Prop("requiredObservedLV", plan.requiredObservedLV);
        json.Prop("mode", filter);
        json.Prop("scope", scope).Prop("astroFilter", astroFilter);
        json.Prop("calculated", calculated);
        json.Prop("loading", !calculated && galaxy);
        json.Prop("maxCount", maxCount).Prop("maxValue", maxValue);
        try { json.Prop("unscannedStarCount", plan.gameData.galaxy.unscannedStarCount); } catch { json.Prop("unscannedStarCount", 0); }
        json.Key("rows").BeginArray();
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            json.BeginObject();
            json.Prop("type", row.type.ToString());
            json.Prop("protoId", row.protoId);
            json.Prop("name", ResourceName(row.type, row.protoId));
            json.Prop("icon", ResourceIcon(row.type, row.protoId));
            json.Prop("count", row.count);
            json.Prop("value", row.value);
            json.Prop("text", ResourceText(row.type, row.count, row.value, filter, detailedValues));
            json.Prop("unit", ResourceUnit(row.type, filter));
            json.Prop("colorIndex", row.protoId);
            json.EndObject();
        }
        json.EndArray();
        if (preset == 2)
        {
            try
            {
                bool outOfRange;
                plan.CalculateDetailedStatData(out outOfRange, filter);
                json.Key("detail").BeginObject();
                json.Prop("kind", outOfRange ? "bars" : "dots").Prop("outOfRange", outOfRange);
                json.Prop("maxAmount", ResourceMaxAmount(plan));
                if (outOfRange)
                {
                    json.Prop("cursor", 0).Key("groups").BeginArray().EndArray();
                }
                else
                {
                    var detailed = AstroResourceStatPlan.detailedStatDatas;
                    int cursor = Math.Min(AstroResourceStatPlan.detailedStatDataCursor, detailed != null ? detailed.Length : 0);
                    json.Prop("cursor", cursor).Key("groups").BeginArray();
                    for (int i = 0; i < cursor; i++)
                    {
                        var group = detailed![i];
                        if (group == null) { json.BeginObject().Prop("protoId", 0).Key("amounts").BeginArray().EndArray().EndObject(); continue; }
                        int len = Math.Min(group.amountCursor, group.amounts.Length);
                        json.BeginObject().Prop("protoId", group.protoId).Key("amounts").BeginArray();
                        for (int j = 0; j < len; j++) json.Value(group.amounts[j]);
                        json.EndArray().EndObject();
                    }
                    json.EndArray();
                }
                json.EndObject();
            }
            catch { json.NullProp("detail"); }
        }
        json.EndObject();
        return json.ToString();
    }

    private static string ResourceIcon(AstroResourceStatPlan.EAstroResourceType type, int protoId)
    {
        // UIChartAstroResourceGenericEntry / MiscSingleEntry: type <= Oil are vein icons.
        return (type <= AstroResourceStatPlan.EAstroResourceType.Oil ? "vein:" : "item:") + protoId;
    }

    private static string ResourceUnit(AstroResourceStatPlan.EAstroResourceType type, int mode)
    {
        switch (type)
        {
            case AstroResourceStatPlan.EAstroResourceType.Oil: return "/s";
            case AstroResourceStatPlan.EAstroResourceType.Gas: return mode == 1 ? "/min" : "/s";
            case AstroResourceStatPlan.EAstroResourceType.Ocean: return mode == 1 ? "/min" : "";
            default: return "";
        }
    }

    /// <summary>UIChartAstroResourceGenericEntry / MiscSingleEntry desc text.</summary>
    private static string ResourceText(AstroResourceStatPlan.EAstroResourceType type, int count, double value, int mode, bool detailedValues)
    {
        switch (type)
        {
            case AstroResourceStatPlan.EAstroResourceType.InfiniteResource:
                return "无限";
            case AstroResourceStatPlan.EAstroResourceType.Vein:
                if (detailedValues && value + 0.5 >= 1000000000000.0)
                {
                    var sb = new StringBuilder("         ", 16);
                    StringBuilderUtility.WriteKMG(sb, 8, (long)(value + 0.5));
                    return sb.ToString().TrimStart();
                }
                return ((long)(value + 0.5)).ToString("#,##0", CultureInfo.InvariantCulture);
            case AstroResourceStatPlan.EAstroResourceType.Oil:
                return ResourceSpeed(value, "/s");
            case AstroResourceStatPlan.EAstroResourceType.Gas:
                return ResourceSpeed(value, mode == 1 ? "/min" : "/s");
            case AstroResourceStatPlan.EAstroResourceType.Ocean:
                return mode == 1 ? ResourceSpeed(value, "/min") : "海洋";
            default:
                return string.Empty;
        }
    }

    private static string ResourceSpeed(double value, string unit)
    {
        if (value >= 10000.0)
        {
            var sb = new StringBuilder("         ", 16);
            StringBuilderUtility.WriteKMG(sb, 8, (long)(value + 0.5));
            return sb.ToString().TrimStart() + unit;
        }
        if (value >= 1000.0) return value.ToString("0", CultureInfo.InvariantCulture) + unit;
        if (value >= 100.0) return value.ToString("0.0", CultureInfo.InvariantCulture) + unit;
        return value.ToString("0.00", CultureInfo.InvariantCulture) + unit;
    }

    private static int ResourceMaxAmount(AstroResourceStatPlan plan)
    {
        try
        {
            var history = plan.gameData.history;
            int value = (int)(21600f * history.miningSpeedScale * history.miningCostRate + 0.5f);
            return value < 1 ? 1 : value;
        }
        catch { return 1; }
    }

    private static string ResourceName(AstroResourceStatPlan.EAstroResourceType type, int protoId)
    {
        try
        {
            // UIChartAstroResourceGenericEntry: everything up to (and including) Oil is a
            // vein proto; Gas and Ocean use an item proto (waterItemId is an item id).
            if (type <= AstroResourceStatPlan.EAstroResourceType.Oil)
                return LDB.veins.Select(protoId)?.name ?? ("#" + protoId);
            return LDB.items.Select(protoId)?.name ?? ("#" + protoId);
        }
        catch { return "#" + protoId; }
    }

    private static string BuildAtField(PlanetATFieldStatPlan plan)
    {
        long damageBlock = SafeLong(() => plan.damageBlock);
        long resistRecoverRate = SafeLong(() => plan.resistRecoverRate);
        long energy = SafeLong(() => plan.energy);
        long energyMax = SafeLong(() => plan.energyMax);
        long rechargeCurrent = SafeLong(() => plan.rechargeCurrent);
        var json = new Json(768);
        json.BeginObject();
        json.Prop("valid", SafeBool(() => plan.valid));
        json.Prop("damageBlock", damageBlock).Prop("damageBlockText", VanillaFormat.Kmg(damageBlock))
            .Prop("damageBlockCommaText", VanillaFormat.Thousands(damageBlock));
        json.Prop("coveryRatio", plan.coveryRatio);
        json.Prop("fillRatio", plan.fillRatio);
        json.Prop("barFillRatio", plan.barFillRatio);
        json.Prop("energy", energy).Prop("energyText", VanillaFormat.Kmg(energy));
        json.Prop("energyMax", energyMax).Prop("energyMaxText", VanillaFormat.Kmg(energyMax));
        json.Prop("resistRecoverRate", resistRecoverRate).Prop("resistRecoverRateText", VanillaFormat.Kmg(resistRecoverRate));
        json.Prop("rechargeCurrent", rechargeCurrent).Prop("rechargeCurrentText", VanillaFormat.Kmg(rechargeCurrent));
        json.EndObject();
        return json.ToString();
    }

    private static string BuildSingleMonitor(SingleMonitorStatPlan plan)
    {
        int[]? periodArr = null; sbyte[]? cargoArr = null; int ticks = 0; float beltMax = 300f;
        byte op = 0; int target = 0; ushort prewarm = 0; int passId = 0, failId = 0;
        try { plan.GetRawImageData(out periodArr, out cargoArr, out ticks, out beltMax, out op, out target, out prewarm, out passId, out failId); } catch { }
        if (target <= 0) target = (int)SafeLong(() => plan.targetCargoBytes);
        if (ticks <= 0) { try { ticks = (int)Math.Round(plan.periodSecond * 60f); } catch { ticks = 0; } }
        int cargoFlow = (ticks > 0 && periodArr != null && periodArr.Length >= ticks) ? periodArr[ticks - 1] : 0;
        int state = 0;
        if (ticks > 0 && prewarm >= ticks)
        {
            switch (op)
            {
                case 0: state = cargoFlow == target ? 2 : 1; break;
                case 1: state = cargoFlow != target ? 2 : 1; break;
                case 2: state = cargoFlow >= target ? 2 : 1; break;
                case 3: state = cargoFlow > target ? 2 : 1; break;
                case 4: state = cargoFlow <= target ? 2 : 1; break;
                case 5: state = cargoFlow >= target ? 1 : 2; break;
            }
        }
        string flowColor = "#969696";
        string passColor = "#61d8ff", failColor = "#fd965e";
        try { flowColor = HexColor(plan.GetFlowTextColor(), true); } catch { }
        try
        {
            if (Configs.builtin != null && Configs.builtin.colorPalette256 != null)
            {
                if (passId >= 0 && passId < Configs.builtin.colorPalette256.Length) passColor = HexColor(Configs.builtin.colorPalette256[passId], false);
                if (failId >= 0 && failId < Configs.builtin.colorPalette256.Length) failColor = HexColor(Configs.builtin.colorPalette256[failId], false);
            }
        }
        catch { }

        var json = new Json(2048);
        json.BeginObject();
        json.Prop("valid", SafeBool(() => plan.valid));
        json.Prop("flow", plan.curCargoFlow);
        json.Prop("periodSeconds", plan.periodSecond);
        json.Prop("periodTicks", ticks);
        json.Prop("cargoItemId", plan.cargoFilterId);
        json.Prop("cargoItemName", plan.cargoFilterId > 0 ? ItemName(plan.cargoFilterId) : string.Empty);
        json.Prop("targetCargoBytes", target);
        json.Prop("passOperator", op);
        json.Prop("logicState", state);
        json.Prop("prewarmSamples", prewarm);
        json.Prop("flowColor", flowColor).Prop("passColor", passColor).Prop("failColor", failColor);
        json.Prop("beltMaxSpeed", beltMax);
        json.Key("flowSeries").BeginArray();
        if (ticks > 0 && periodArr != null && periodArr.Length >= ticks)
        {
            int points = Math.Min(120, ticks);
            for (int k = 0; k < points; k++)
            {
                int idx = (int)((long)k * ticks / points);
                if (idx >= ticks) idx = ticks - 1;
                if (k == points - 1) idx = ticks - 1;
                json.Value(periodArr[idx]);
            }
        }
        json.EndArray();
        json.Key("flowBars").BeginArray();
        if (ticks > 0 && cargoArr != null && cargoArr.Length >= ticks)
        {
            int points = Math.Min(120, ticks);
            for (int k = 0; k < points; k++)
            {
                int idx = (int)((long)k * ticks / points);
                if (idx >= ticks) idx = ticks - 1;
                json.Value((int)cargoArr[idx]);
            }
        }
        json.EndArray();
        json.EndObject();
        return json.ToString();
    }

    private static string HexColor(Color c, bool withAlpha)
    {
        int r = (int)Math.Round(Mathf.Clamp01(c.r) * 255f);
        int g = (int)Math.Round(Mathf.Clamp01(c.g) * 255f);
        int b = (int)Math.Round(Mathf.Clamp01(c.b) * 255f);
        string hex = "#" + r.ToString("x2") + g.ToString("x2") + b.ToString("x2");
        if (withAlpha) hex += ((int)Math.Round(Mathf.Clamp01(c.a) * 255f)).ToString("x2");
        return hex;
    }

    private static string BuildSingleProducer(SingleProducerStatPlan plan)
    {
        plan.GetPowerInfo(out long powerConsum, out float powerRatio);
        int producerType = (int)SafeLong(() => (int)plan.producerType);
        bool productOverflow = SafeBool(() => plan.productOverflow);
        var json = new Json(1536);
        json.BeginObject();
        json.Prop("valid", SafeBool(() => plan.valid));
        json.Prop("producerProtoId", plan.producerProtoId);
        json.Prop("producerName", plan.producerProtoId > 0 ? ItemName(plan.producerProtoId) : string.Empty);
        json.Prop("producerType", producerType);
        json.Prop("working", SafeBool(() => plan.working));
        json.Prop("productOverflow", productOverflow);
        json.Prop("progress", plan.progress);
        json.Prop("extraProgress", plan.extraProgress);
        json.Prop("averageCycleSpeed", plan.averageCycleSpeed);
        json.Prop("powerConsumption", (double)powerConsum);
        json.Prop("powerRatio", powerRatio);
        json.Key("products").BeginArray();
        var products = SafeArray(() => plan.products);
        var produced = SafeArray(() => plan.produced);
        for (int i = 0; i < products.Length; i++)
        {
            if (products[i] <= 0) continue;
            json.BeginObject();
            json.Prop("itemId", products[i]);
            json.Prop("itemName", ItemName(products[i]));
            json.Prop("count", i < produced.Length ? produced[i] : 0);
            json.EndObject();
        }
        json.EndArray();
        var requires = SafeArray(() => plan.requires);
        var served = SafeArray(() => plan.served);
        var incServed = SafeArray(() => plan.incServed);
        var requireCounts = SafeArray(() => plan.requireCounts);
        bool lack = false;
        json.Key("requires").BeginArray();
        for (int j = 0; j < requires.Length; j++)
        {
            int servedJ = j < served.Length ? served[j] : 0;
            int needJ = j < requireCounts.Length ? requireCounts[j] : 0;
            int incJ = j < incServed.Length ? incServed[j] : 0;
            int ratio = servedJ > 0 ? incJ / servedJ : 0;
            int arrowIdx = ratio > 10 ? 10 : ratio;
            int arrows = arrowIdx >= 0 && arrowIdx < Cargo.fastIncArrowTable.Length ? Cargo.fastIncArrowTable[arrowIdx] : 0;
            if (servedJ < needJ) lack = true;
            json.BeginObject();
            json.Prop("itemId", requires[j]);
            json.Prop("itemName", requires[j] > 0 ? ItemName(requires[j]) : string.Empty);
            json.Prop("served", servedJ).Prop("required", needJ).Prop("incServed", incJ);
            json.Prop("arrowCount", arrows);
            json.Prop("lack", servedJ < needJ);
            json.EndObject();
        }
        json.EndArray();
        int buffMode = (int)SafeLong(() => plan.buffMode);
        double buffValue = SafeDouble(() => plan.buffValue);
        json.Prop("buffMode", buffMode).Prop("buffValue", buffValue)
            .Prop("buffValueText", "+" + buffValue.ToString("0.##", CultureInfo.InvariantCulture) + "%");
        bool powerFull = powerRatio == 1f;
        bool noPower = powerRatio <= 0.1f && producerType != 4;
        string powerText;
        if (noPower) powerText = "未供电";
        else powerText = VanillaFormat.KmgPower(powerConsum) + "  " + ((int)(powerRatio * 100f)).ToString(CultureInfo.InvariantCulture).PadLeft(3) + "%";
        json.Prop("powerText", powerText);
        string stateText;
        string stateTone;
        if (productOverflow) { stateText = "产物堆积"; stateTone = "off"; }
        else if (producerType == 4)
        {
            if (powerFull)
            {
                float strength = 0f;
                try { strength = plan.GetGammaCurrentStrength(); } catch { }
                stateText = strength >= 1f ? "正常运转" : "射线系数 : " + (strength * 100f).ToString("F1", CultureInfo.InvariantCulture) + " %";
                stateTone = "normal";
            }
            else { stateText = "戴森球功率不足"; stateTone = "low"; }
        }
        else if (lack) { stateText = "缺少原材料"; stateTone = "off"; }
        else if (powerFull) { stateText = "正常运转"; stateTone = "normal"; }
        else if (powerRatio > 0.1f) { stateText = "电力不足"; stateTone = "low"; }
        else { stateText = "停止运转"; stateTone = "off"; }
        json.Prop("stateText", stateText).Prop("stateTone", stateTone);
        json.EndObject();
        return json.ToString();
    }

    private static string BuildSingleStorage(SingleStorageStatPlan plan, ChartData chart)
    {
        bool facilityMode = chart.displayTypeParams != null && chart.displayTypeParams.Length > 0 && chart.displayTypeParams[0] == 1;
        plan.CalculateStatData(facilityMode, out int facilityCnt);
        var json = new Json(2048);
        json.BeginObject();
        json.Prop("valid", SafeBool(() => plan.valid));
        json.Prop("storageType", SafeString(() => plan.storageType.ToString()));
        json.Prop("storageItemId", SafeLong(() => plan.storageItemId));
        json.Prop("capacity", plan.capacity);
        json.Prop("facilities", facilityCnt);
        json.Prop("facilityMode", facilityMode);
        json.Key("items").BeginArray();
        long totalCount = 0;
        int kinds = 0;
        try
        {
            var itemFill = plan.itemFill;
            if (itemFill != null)
            {
                var ordered = new List<KeyValuePair<int, SingleStorageStatPlan.ItemStorageData>>(itemFill);
                ordered.Sort((a, b) => b.Value.count != a.Value.count ? b.Value.count.CompareTo(a.Value.count) : b.Key.CompareTo(a.Key));
                foreach (var pair in ordered)
                {
                    totalCount += pair.Value.count;
                    if (pair.Value.count > 0) kinds++;
                    if (kinds > 64) break;
                    json.BeginObject();
                    json.Prop("itemId", pair.Key);
                    json.Prop("itemName", ItemName(pair.Key));
                    json.Prop("count", pair.Value.count);
                    json.Prop("stackSize", pair.Value.stackSize);
                    json.EndObject();
                }
            }
        }
        catch { /* keep partial */ }
        json.EndArray();
        json.Prop("totalCount", totalCount).Prop("itemKinds", kinds);
        json.EndObject();
        return json.ToString();
    }

    private static string BuildVeinGroup(VeinGroupStatPlan plan)
    {
        plan.CalculateStatData();
        var rows = VeinGroupStatPlan.statDatas;
        long all = 0, fin = 0;
        int min = int.MaxValue;
        bool huge = false;
        for (int i = 0; i < rows.Count; i++)
        {
            int amount = rows[i].amount;
            all += amount;
            if (amount >= 900000000) huge = true;
            else { fin += amount; if (amount < min) min = amount; }
        }
        bool infinite = SafeBool(() => plan.gameData.gameDesc.isInfiniteResource);
        int maxAmount = 21600;
        try
        {
            var history = plan.gameData.history;
            maxAmount = (int)(21600f * history.miningSpeedScale * history.miningCostRate + 0.5f);
            if (maxAmount < 1) maxAmount = 1;
        }
        catch { }

        var json = new Json(2048);
        json.BeginObject();
        json.Prop("veinProtoId", plan.veinProtoId);
        json.Prop("veinName", VeinName(plan.veinProtoId));
        json.Prop("valid", SafeBool(() => plan.valid));
        json.Prop("infiniteResource", infinite);
        json.Prop("veinCount", rows.Count);
        json.Prop("totalAmount", all).Prop("finiteAmount", fin);
        json.Prop("minAmount", min).Prop("hasHugeAmount", huge);
        json.Prop("maxAmount", maxAmount);
        json.Key("exhausted").BeginArray();
        try
        {
            var exhausted = plan.exhaustedVeins;
            if (exhausted != null)
            {
                for (int i = 0; i < exhausted.Count && i < 64; i++)
                {
                    var e = exhausted[i];
                    json.BeginObject().Prop("life", e.life)
                        .Prop("x", e.pos.x).Prop("y", e.pos.y).Prop("z", e.pos.z).EndObject();
                }
            }
        }
        catch { }
        json.EndArray();
        json.Key("rows").BeginArray();
        for (int i = 0; i < rows.Count && i < 64; i++)
        {
            var row = rows[i];
            json.BeginObject();
            json.Prop("veinId", row.veinId);
            json.Prop("amount", row.amount);
            json.Prop("collecting", row.collectingCount);
            json.Prop("buried", row.isBuried);
            json.Prop("x", row.pos.x);
            json.Prop("y", row.pos.y);
            json.Prop("z", row.pos.z);
            json.EndObject();
        }
        json.EndArray();
        json.EndObject();
        return json.ToString();
    }

    // ---------------------------------------------------------------- helpers

    private static void WriteScope(Json json, GameData data, int astroFilter)
    {
        string kind;
        string name = string.Empty;
        if (astroFilter == -1)
        {
            kind = "allGalaxy";
        }
        else if (astroFilter == -2)
        {
            kind = "player";
        }
        else if (astroFilter == 0)
        {
            kind = "localPlanet";
            name = SafeString(() => data.localPlanet?.displayName ?? string.Empty);
        }
        else if (astroFilter % 100 == 0)
        {
            kind = "star";
            int starId = astroFilter / 100;
            name = SafeString(() => starId == 0
                ? data.localStar?.displayName ?? string.Empty
                : data.galaxy?.StarById(starId)?.displayName ?? string.Empty);
        }
        else
        {
            kind = "planet";
            name = SafeString(() => data.galaxy?.PlanetById(astroFilter)?.displayName ?? string.Empty);
        }

        json.Key("scope").BeginObject().Prop("kind", kind).Prop("name", name).EndObject();
    }

    private static string ItemName(int itemId)
    {
        if (itemId <= 0) return string.Empty;
        try { return LDB.items.Select(itemId)?.name ?? ("#" + itemId); }
        catch { return "#" + itemId; }
    }

    private static string TechName(int techId)
    {
        if (techId <= 0) return string.Empty;
        try { return LDB.techs.Select(techId)?.name ?? ("#" + techId); }
        catch { return "#" + techId; }
    }

    private static string VeinName(int veinId)
    {
        if (veinId <= 0) return string.Empty;
        try { return LDB.veins.Select(veinId)?.name ?? ("#" + veinId); }
        catch { return "#" + veinId; }
    }

    private static bool SafeBool(Func<bool> func)
    {
        try { return func(); } catch { return false; }
    }

    private static long SafeLong(Func<long> func)
    {
        try { return func(); } catch { return 0; }
    }

    private static double SafeDouble(Func<double> func)
    {
        try { return func(); } catch { return 0; }
    }

    private static string SafeString(Func<string> func)
    {
        try { return func() ?? string.Empty; } catch { return string.Empty; }
    }

    private static T[] SafeArray<T>(Func<T[]?> func)
    {
        try { return func() ?? Array.Empty<T>(); } catch { return Array.Empty<T>(); }
    }
}
