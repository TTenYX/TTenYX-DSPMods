using System;
using System.Collections.Generic;

namespace DarkFogTarget;

internal enum Phase { Vanilla, NoTarget, Forecast, Incoming }

// Called on the UI thread. Each visible row owns its own reusable result list.
internal static class TargetReader
{
    internal static Phase Read(EnemyDFHiveSystem hive, List<PlanetData> destinations)
    {
        destinations.Clear();
        if (hive?.starData?.planets == null || !hive.realized) return Phase.Vanilla;

        // Commands can outlive the core or a change in hostility. Never substitute a
        // new forecast for an active wave whose last target has already been cleared.
        if (hive.evolve.waveTicks > 0 || hive.hasIncomingAssaultingUnit)
        {
            ReadOrders(hive, destinations);
            return destinations.Count == 0 ? Phase.Vanilla : Phase.Incoming;
        }

        var history = hive.gameData?.history;
        if (history == null || history.dfTruceTimer > 0 ||
            history.combatSettings.aggressiveLevel <= EAggressiveLevel.Passive ||
            hive.isEmpty || hive.evolve.maxThreat <= 0 || !HasReadyCore(hive))
            return Phase.Vanilla;

        PlanetData planet = Forecast(hive.starData, hive.hatredAstros, hive.gameData.localPlanet);
        if (planet == null) return Phase.NoTarget;
        destinations.Add(planet);
        return Phase.Forecast;
    }

    // DecisionAI suppresses threat when the core is absent or its builder has
    // not reached state 3 yet. instId is assigned at builder creation, so the
    // builder state is the part that distinguishes construction from completion.
    private static bool HasReadyCore(EnemyDFHiveSystem hive)
    {
        var pbuilders = hive.pbuilders;
        if (pbuilders == null || pbuilders.Length < 2 || pbuilders[1].instId <= 0) return false;
        var pool = hive.builders;
        int builderId = pbuilders[1].instBuilderId;
        return pool?.buffer != null && builderId > 0 && builderId < pool.buffer.Length &&
               pool.buffer[builderId].state >= 3;
    }

    // Same star/index mapping as GalaxyData.PlanetById, without dereferencing any
    // unrelated system during a world transition.
    private static PlanetData Resolve(StarData star, int astroId)
    {
        if (astroId <= 0 || astroId / 100 != star.id) return null;
        int index = astroId % 100 - 1;
        if ((uint)index >= (uint)star.planets.Length) return null;
        var planet = star.planets[index];
        return planet != null && planet.star == star && planet.astroId == astroId ? planet : null;
    }

    internal static PlanetData Forecast(StarData star, HatredList hatred, PlanetData local)
    {
        // Vanilla uses a stable descending sort, then the first eligible entry.
        // A strict maximum over eligible slots preserves ties without sorting the
        // live list, calling the AI or allocating the array in HatredList.Sort().
        PlanetData best = null;
        int score = int.MinValue;
        Span<HatredTarget> slots = stackalloc HatredTarget[8]
        {
            hatred.max, hatred.h1, hatred.h2, hatred.h3, hatred.h4, hatred.h5, hatred.h6, hatred.min
        };
        foreach (var entry in slots)
        {
            if (entry.isNull || (best != null && entry.value <= score)) continue;
            var planet = Resolve(star, entry.objectId);
            if (planet == null || planet.type == EPlanetType.Gas || !HasPowerTarget(planet.factory?.powerSystem)) continue;
            score = entry.value;
            best = planet;
        }
        if (best != null) return best;
        return local != null && local.star == star && local.type != EPlanetType.Gas ? local : null;
    }

    private static bool HasPowerTarget(PowerSystem power)
    {
        // The first live consumer or node suffices even when disconnected. Power
        // and turret weights choose a strike point *within* the selected planet.
        if (power == null) return false;
        if (power.consumerCount > 0 && power.consumerPool != null)
        {
            int end = Math.Min(power.consumerCursor, power.consumerPool.Length);
            for (int i = 1; i < end; i++)
                if (power.consumerPool[i].id == i) return true;
        }
        if (power.nodeCount > 0 && power.nodePool != null)
        {
            int end = Math.Min(power.nodeCursor, power.nodePool.Length);
            for (int i = 1; i < end; i++)
                if (power.nodePool[i].id == i) return true;
        }
        return false;
    }

    private static void ReadOrders(EnemyDFHiveSystem hive, List<PlanetData> destinations)
    {
        var units = hive.units?.buffer;
        var enemies = hive.sector?.enemyPool;
        if (units == null || enemies == null) return;
        int end = Math.Min(hive.units.cursor, units.Length);
        for (int i = 1; i < end; i++)
        {
            ref readonly var unit = ref units[i];
            int enemyId = unit.enemyId;
            if (unit.id != i || unit.behavior < EEnemyBehavior.SeekTarget ||
                unit.assaults.targetAstroId <= 0 || enemyId <= 0 || enemyId >= enemies.Length) continue;
            ref readonly var enemy = ref enemies[enemyId];
            if (enemy.id != enemyId || enemy.unitId != i || !enemy.isAssaultingUnit ||
                enemy.originAstroId != hive.hiveAstroId) continue;
            var planet = Resolve(hive.starData, unit.assaults.targetAstroId);
            if (planet != null && !destinations.Contains(planet)) destinations.Add(planet);
        }
    }
}
