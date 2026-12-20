using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace DashboardWeb;

/// <summary>Main-thread only. Native UI scratch buffers never belong to a web snapshot.</summary>
internal sealed class DetailSampler
{
    private sealed class PowerSample
    {
        public (AstroPowerStatPlan Plan, int Level, int Filter, int Astro, int ObjectId,
            int NetworkId, PowerNetwork? Network, int FactoryCount) Key;
        public long LastStep = -1;
        public long Built = -1;
        public int Next;
        public ProductionStatistics? Work;
        public (string? Rows, string? Total) Generators, Consumers;
    }

    private readonly Dictionary<int, PowerSample> _power = new();
    private readonly Dictionary<int, (TechStatPlan Plan, int Level, int Factories, long Built, string Rows)> _tech = new();
    private readonly StringBuilder _watts = new("         ", 12);
    private GameData? _session;
    private TechStatPlan? _techWork;

    public void Reset()
    {
        _session = null;
        _techWork = null;
        _power.Clear();
        _tech.Clear();
    }

    private void UseSession(GameData data)
    {
        if (ReferenceEquals(data, _session)) return;
        Reset();
        _session = data;
    }

    public void WritePower(Json json, GameData data, AstroPowerStatPlan plan, long now, int refreshMs)
    {
        int id = plan?.id ?? 0;
        PowerSample? sample = null;
        try
        {
            UseSession(data);
            if (data != null && plan != null && ReferenceEquals(plan.gameData, data))
                sample = SamplePower(data, plan, now, refreshMs);
        }
        catch (Exception ex)
        {
            DashboardWebPlugin.Log?.LogDebug($"DashboardWeb: power detail for plan {id} failed: {ex.Message}");
        }
        if (sample == null) _power.Remove(id);

        // Only append complete, already serialized arrays. A scan in progress exposes the last
        // complete result for this exact selection, or null during the first pass.
        json.Key("generators").Raw(sample?.Generators.Rows ?? "null");
        json.Key("consumers").Raw(sample?.Consumers.Rows ?? "null");
        if (sample?.Generators.Total != null) json.Prop("generatorTotalText", sample.Generators.Total);
        if (sample?.Consumers.Total != null) json.Prop("consumerTotalText", sample.Consumers.Total);
    }

    private PowerSample? SamplePower(GameData data, AstroPowerStatPlan plan, long now, int refreshMs)
    {
        int filter = plan.astroFilter;
        if (filter < -1 || data.factoryCount <= 0 || data.factoryCount > data.factories.Length ||
            ItemProto.powerGenIndex2Id == null || ItemProto.powerConIndex2Id == null ||
            ItemProto.powerGenId2Index == null || ItemProto.powerConId2Index == null) return null;

        // Match CalculateFactoryStatGroup, including local travel: planet -> star -> galaxy.
        int astro = filter == 0 ? data.localPlanet?.astroId ?? data.localStar?.astroId ?? -1 : filter;
        PlanetFactory? single = null;
        StarData? star = null;
        PowerNetwork? network = null;
        int netId = 0;
        if (plan.timeLevel < 0)
        {
            if (filter <= 0 || plan.objId <= 0 || filter >= data.galaxy.astrosFactory.Length) return null;
            single = data.galaxy.astrosFactory[filter];
            if (single == null || plan.objId >= single.entityPool.Length || single.entityPool[plan.objId].id != plan.objId)
                return null;
            netId = plan.networkId;
            if (netId <= 0 || netId >= single.powerSystem.netCursor) return null;
            network = single.powerSystem.netPool[netId];
            if (network == null || network.id != netId || network.generators == null || network.consumers == null ||
                network.nodes == null || network.accumulators == null || network.exchangers == null) return null;
        }
        else if (astro % 100 == 0)
        {
            star = filter == 0 ? data.localStar : data.galaxy.StarById(astro / 100);
            if (star == null) return null;
        }
        else if (astro != -1)
        {
            single = (filter == 0 ? data.localPlanet : data.galaxy.PlanetById(astro))?.factory;
            if (single == null) return null;
        }

        var key = (plan, plan.timeLevel, filter, astro, plan.objId, netId, network, data.factoryCount);
        if (!_power.TryGetValue(plan.id, out var sample) || sample.Key != key ||
            now < sample.LastStep || now - sample.LastStep > Math.Max(10000L, 2L * refreshMs))
            _power[plan.id] = sample = new PowerSample { Key = key };
        if (sample.LastStep == now || (sample.Built >= 0 && now - sample.Built < refreshMs)) return sample;
        sample.LastStep = now;

        // Do not call Init: that would also allocate factory statistics and the extra-info calculator.
        var work = sample.Work ??= new ProductionStatistics
        {
            genCapacities = new long[ItemProto.powerGenIndex2Id.Length],
            genCount = new int[ItemProto.powerGenIndex2Id.Length],
            conDemands = new long[ItemProto.powerConIndex2Id.Length],
            conCount = new int[ItemProto.powerConIndex2Id.Length]
        };
        int count = single != null ? 1 : star?.planetCount ?? data.factoryCount;
        int stop = Math.Min(sample.Next + 32, count);
        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 500; // ~2 ms, between factories
        while (sample.Next < stop)
        {
            int index = sample.Next;
            var factory = single ?? (star != null ? star.planets[index].factory : data.factories[index]);
            if (factory == null)
            {
                if (star != null) { sample.Next++; continue; } // uncolonized planet
                // Transient/unexpected state: keep the partial scan; retry this factory
                // on the next page build instead of discarding all completed work.
                sample.Generators = default;
                sample.Consumers = default;
                return sample;
            }
            // The native helpers swallow exceptions; never start them on a freed/incomplete pool.
            var ps = factory.powerSystem;
            if (factory.entityPool == null || ps == null || !Ready(ps.genPool, ps.genCursor) ||
                !Ready(ps.consumerPool, ps.consumerCursor) || !Ready(ps.nodePool, ps.nodeCursor) ||
                !Ready(ps.accPool, ps.accCursor) || !Ready(ps.excPool, ps.excCursor))
            {
                // Publish nothing while this factory is invalid, but keep Next/Work so
                // the next page build retries from here rather than restarting at zero.
                sample.Generators = default;
                sample.Consumers = default;
                return sample;
            }
            if (network != null)
            {
                work.RefreshPowerNetworkGenerationCapacites(factory, netId);
                work.RefreshPowerNetworkConsumptionDemands(factory, netId);
            }
            else
            {
                work.RefreshPowerGenerationCapacitesWithFactory(factory);
                work.RefreshPowerConsumptionDemandsWithFactory(factory);
            }
            sample.Next++;
            if (Stopwatch.GetTimestamp() >= deadline) break;
        }
        if (sample.Next < count) return sample;

        // WithFactory accumulates joules/tick. The network variants already convert to watts.
        int scale = network == null ? 60 : 1;
        sample.Generators = Rows(ItemProto.powerGenIndex2Id, work.genCount, work.genCapacities, work.totalGenCapacity, scale);
        sample.Consumers = Rows(ItemProto.powerConIndex2Id, work.conCount, work.conDemands, work.totalConDemand, scale);
        sample.Work = null;
        sample.Next = 0;
        sample.Built = now;
        return sample;
    }

    private static bool Ready(Array? pool, int cursor) => cursor > 0 && pool != null && cursor <= pool.Length;

    private (string? Rows, string? Total) Rows(int[] ids, int[] counts, long[] values, long total, int scale)
    {
        if (total <= 0 || values.Length != ids.Length) return default;
        var rows = new List<(int Id, int Count, long Power)>(ids.Length);
        long sum = 0;
        for (int i = 0; i < values.Length; i++)
        {
            long power = values[i];
            if (power == 0) continue;
            // A network helper can return early before applying its final ×60 conversion.
            if (ids[i] <= 0 || counts[i] <= 0 || power < 0 || (scale == 1 && power % 60 != 0)) return default;
            sum = checked(sum + power);
            rows.Add((ids[i], counts[i], power));
        }
        if (sum != total) return default;
        rows.Sort((a, b) => a.Power == b.Power ? a.Id.CompareTo(b.Id) : b.Power.CompareTo(a.Power));
        var json = new Json(2048).BeginArray();
        foreach (var row in rows)
        {
            long watts = checked(row.Power * scale);
            string name = LDB.items.Select(row.Id)?.name ?? ("#" + row.Id);
            StringBuilderUtility.WriteKMG(_watts, 8, row.Count);
            string countText = _watts.ToString().Trim();
            json.BeginObject().Prop("itemId", row.Id).Prop("name", name).Prop("count", row.Count)
                .Prop("countText", countText).Prop("watts", watts).Prop("text", Watts(watts))
                .Prop("share", (double)row.Power / total).EndObject();
        }
        return (json.EndArray().ToString(), Watts(checked(total * scale)));
    }

    private string Watts(long value)
    {
        StringBuilderUtility.WriteKMGPower(_watts, 8, value, blank: true);
        return _watts.ToString().TrimStart();
    }

    public void WriteTech(Json json, TechStatPlan plan, long now, int refreshMs)
    {
        if (plan == null)
        {
            json.NullProp("researchHistory");
            return;
        }
        string? rows = null;
        try
        {
            var data = plan.gameData;
            UseSession(data);
            int level = plan.timeLevel;
            if (data != null && data.factoryCount > 0 && level >= 0 && level < 5)
            {
                if (_tech.TryGetValue(plan.id, out var cache) && cache.Plan == plan && cache.Level == level &&
                    cache.Factories == data.factoryCount &&
                    now >= cache.Built && now - cache.Built < refreshMs) rows = cache.Rows;
                else
                {
                    // CalculateDetail clears/mutates its receiver's buffers. Use a private plan.
                    if (_techWork == null)
                    {
                        _techWork = new TechStatPlan { gameData = data };
                        _techWork.OnInit();
                    }
                    _techWork.timeLevel = level;
                    long[] detail = _techWork.CalculateDetail();
                    // 29659 groups 600 samples by five in slots [0,120). The other 120 slots
                    // are zero padding; max(0, ...rows) is exactly UIChartTech.ComputePeak.
                    if (detail != null && detail.Length == 240)
                    {
                        var history = new Json(1536).BeginArray();
                        for (int i = 0; i < 120; i++) history.Value(Math.Max(0L, detail[i]));
                        rows = history.EndArray().ToString();
                        _tech[plan.id] = (plan, level, data.factoryCount, now, rows);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            DashboardWebPlugin.Log?.LogDebug($"DashboardWeb: research detail for plan {plan.id} failed: {ex.Message}");
        }
        if (rows == null) _tech.Remove(plan.id);
        json.Key("researchHistory").Raw(rows ?? "null");
    }
}
