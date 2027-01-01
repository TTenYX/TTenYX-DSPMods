using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutoMiner;

// Supplies unfunded mining prebuilds on the local planet from nearby storage and
// walks the mecha toward funded ones. Nothing is instant-built: the ghost turns
// green and vanilla construction finishes it.
internal static class PrebuildSupply
{
    private const float SupplyInterval = 5f, FlightInterval = 1f, FlyDistance = 12f;
    private const int SupplyPerPass = 32;
    private static float nextSupply, nextFlight;
    private static int warnedPlanet = -1;
    private static string lastShortfall;
    private static float lastShortfallAt = -100f;
    private static float shortfallSince = -1f;
    private static int missingCount;
    private static string missingNames;
    private static bool stallNotified;
    private static int lastPlanet = -1;
    private static Vector3 lastOrderTarget;
    private static int lastOrderPlanet = -1;
    private static bool blockedByPlayer;

    internal static void Tick(Player player, PlanetData planet, bool busy)
    {
        if (!AutoMinerPlugin.AutoSupplyEnabled)
        {
            stallNotified = false;
            shortfallSince = -1f;
            return;
        }
        if (player == null || planet?.factory == null || !planet.factoryLoaded) return;
        if (GameMain.mainPlayer != player || GameMain.localPlanet != planet) return;
        if (planet.id != lastPlanet)
        {
            lastPlanet = planet.id;
            stallNotified = false;
            shortfallSince = -1f;
        }
        var factory = planet.factory;
        EnableGreenWarning(factory, planet);
        if (busy) return; // Placement and searches own the mecha while they run.
        // Issuing a move order cancels whatever build tool the player is using,
        // which would abort a placement job and drop the held item.
        if (player.inhandItemId != 0 || player.controller.actionBuild.active) return;
        var now = Time.unscaledTime;
        // Supply first so freshly funded ghosts can be walked to in the same pass;
        // only walk while green ghosts exist, otherwise keep retrying white ones.
        if (now >= nextSupply)
        {
            nextSupply = now + SupplyInterval;
            Supply(player, planet, factory);
        }
        if (now >= nextFlight)
        {
            nextFlight = now + FlightInterval;
            if (Fly(player, planet, factory)) shortfallSince = -1f;
            else if (!blockedByPlayer) Shortfall(player, factory, now);
        }
    }

    private static void EnableGreenWarning(PlanetFactory factory, PlanetData planet)
    {
        if (warnedPlanet == planet.id) return;
        warnedPlanet = planet.id;
        // The green-prebuild alert moved between 0.10.35 builds; look it up instead
        // of binding to one signature. White ghosts already warn natively.
        try
        {
            var prefs = GameMain.preferences;
            foreach (var type in new[] { prefs?.GetType(), typeof(PlanetFactory) })
            {
                if (type == null) continue;
                foreach (var method in type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static))
                {
                    if (method.GetParameters().Length != 1 || method.GetParameters()[0].ParameterType != typeof(bool) ||
                        method.Name.IndexOf("GreenPrebuildWarning", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    method.Invoke(method.IsStatic ? null : type == typeof(PlanetFactory) ? factory : (object)prefs,
                        new object[] { true });
                    return;
                }
            }
            AutoMinerPlugin.Trace("green prebuild warning switch not found in this build");
        }
        catch (Exception ex) { AutoMinerPlugin.Trace("green prebuild warning unavailable: " + ex.Message); }
    }

    private static void Supply(Player player, PlanetData planet, PlanetFactory factory)
    {
        var pool = factory.prebuildPool;
        if (pool == null) return;
        var funded = 0;
        for (var id = 1; id < factory.prebuildCursor && funded < SupplyPerPass; ++id)
        {
            ref var ghost = ref pool[id];
            if (ghost.id != id || ghost.isDestroyed || ghost.itemRequired == 0 || !IsMining(ghost.protoId)) continue;
            int proto = ghost.protoId;
            if (!Take(proto, player, planet, factory)) { Remember(proto); continue; }
            ghost.itemRequired = 0;
            Funded(factory, id, proto);
            ++funded;
        }
        if (funded > 0)
        {
            shortfallSince = -1f;
            stallNotified = false;
        }
        if (funded > 0)
            AutoMinerPlugin.Note($"prebuild supply: planet={planet.id}, funded={funded}");
    }

    private static void Funded(PlanetFactory factory, int id, int proto)
    {
        // Same sequence vanilla uses when a construction drone funds a ghost: update the
        // warning, tell listeners, swap the model instance to the funded (green) state, then
        // register it as a build target. Skipping the model step left a funded ghost white
        // until the planet was reloaded.
        try { factory.DeterminePrebuildWarning(id); }
        catch (Exception ex) { AutoMinerPlugin.Trace("funded prebuild warning update failed: " + ex.Message); }
        try { factory.NotifyPrebuildChange(id, 3); }
        catch (Exception ex) { AutoMinerPlugin.Trace("funded prebuild notify failed: " + ex.Message); }
        try
        {
            var planet = factory.planet;
            if (planet != null && (planet.factoryLoaded || planet.factingCompletedStage >= 3))
                factory.AlterPrebuildModelState(id);
        }
        catch (Exception ex) { AutoMinerPlugin.Trace("funded prebuild model refresh failed: " + ex.Message); }
        try { factory.constructionSystem.SetupReferenceOnPrebuildCreate(ref factory.prebuildPool[id]); }
        catch (Exception ex)
        {
            AutoMinerPlugin.Trace("funded prebuild not registered: " + ex.Message);
            // The item was already consumed; put the ghost back into the unfunded state so the
            // next supply pass can retry instead of leaving it funded but without a build target.
            try
            {
                factory.prebuildPool[id].itemRequired = proto;
                factory.DeterminePrebuildWarning(id);
                var planet = factory.planet;
                if (planet != null && (planet.factoryLoaded || planet.factingCompletedStage >= 3))
                    factory.AlterPrebuildModelState(id);
            }
            catch (Exception restore)
            {
                AutoMinerPlugin.Trace("funded prebuild rollback failed: " + restore.Message);
            }
        }
    }

    private static bool Take(int proto, Player player, PlanetData planet, PlanetFactory factory)
    {
        // 1) Mecha inventory.
        if (player.package.GetItemCount(proto) > 0)
        {
            var id = proto;
            var count = 1;
            player.package.TakeTailItems(ref id, ref count, out _);
            if (count == 0) return true;
        }
        // 2) Storage boxes.
        if (FromStorages(proto, factory, productsOnly: false)) return true;
        // 3) Assembler product slots.
        if (FromStorages(proto, factory, productsOnly: true)) return true;
        // 4) Belt cargo.
        if (FromBelts(proto, factory)) return true;
        // 5) Planet logistics stations.
        return FromStations(proto, planet, factory);
    }

    private static bool FromStorages(int proto, PlanetFactory factory, bool productsOnly)
    {
        var storage = factory.factoryStorage?.storagePool;
        var entities = factory.entityPool;
        if (storage == null || entities == null) return false;
        for (var i = 1; i < factory.entityCursor && i < entities.Length; ++i)
        {
            ref var entity = ref entities[i];
            if (entity.id != i || entity.storageId <= 0 || entity.storageId >= storage.Length) continue;
            var hasAssembler = entity.assemblerId > 0;
            if (hasAssembler != productsOnly) continue;
            if (hasAssembler && !Makes(entity.assemblerId, proto, factory)) continue;
            var component = storage[entity.storageId];
            if (component == null || component.id != entity.storageId) continue;
            var taken = component.TakeItem(proto, 1, out _);
            if (taken > 0) return true;
        }
        return false;
    }

    private static bool Makes(int assemblerId, int proto, PlanetFactory factory)
    {
        var assemblers = factory.factorySystem?.assemblerPool;
        if (assemblers == null || assemblerId <= 0 || assemblerId >= assemblers.Length) return false;
        var recipe = assemblers[assemblerId].recipeExecuteData;
        if (recipe?.products == null) return false;
        foreach (var product in recipe.products)
            if (product == proto) return true;
        return false;
    }

    private static bool FromBelts(int proto, PlanetFactory factory)
    {
        var traffic = factory.cargoTraffic;
        var belts = traffic?.beltPool;
        if (belts == null) return false;
        for (var b = 1; b < traffic.beltCursor && b < belts.Length; ++b)
        {
            ref var belt = ref belts[b];
            if (belt.id != b) continue;
            var path = traffic.GetCargoPath(belt.segPathId);
            if (path == null) continue;
            var end = belt.segIndex + belt.segLength;
            for (var i = belt.segIndex; i < end; ++i)
            {
                // Same pickup window vanilla uses when the mecha collects a belt.
                var item = path.TryPickItem(i - 5, 12, out var stack, out var inc);
                if (item != proto || stack <= 0) continue;
                playerPackages(proto, stack, inc);
                return true;
            }
        }
        return false;

        void playerPackages(int item, byte stack, byte inc)
        {
            // The ghost needs exactly one; keep any extra aboard the mecha.
            playerAdd(item, Math.Max(1, stack - 1), inc);
        }
    }

    private static void playerAdd(int item, int count, int inc)
    {
        if (count <= 0) return;
        GameMain.mainPlayer?.TryAddItemToPackage(item, count, inc, false);
    }

    private static bool FromStations(int proto, PlanetData planet, PlanetFactory factory)
    {
        var transport = factory.transport;
        var stations = transport?.stationPool;
        if (stations == null) return false;
        for (var i = 1; i < transport.stationCursor && i < stations.Length; ++i)
        {
            var station = stations[i];
            if (station == null || station.id != i || station.planetId != planet.id || station.storage == null) continue;
            var slots = station.storage;
            for (var s = 0; s < slots.Length; ++s)
            {
                if (slots[s].itemId != proto || slots[s].count <= 0 || slots[s].localOrder != 0 || slots[s].remoteOrder != 0) continue;
                --slots[s].count;
                if (slots[s].count <= 0) slots[s].itemId = 0;
                return true;
            }
        }
        return false;
    }

    // Three seconds without any fundable white ghost means the build plan cannot
    // continue: report what is missing and switch the option off after the
    // player acknowledges the dialog.
    private static void Shortfall(Player player, PlanetFactory factory, float now)
    {
        var pool = factory.prebuildPool;
        if (pool == null) return;
        var counts = new Dictionary<int, int>();
        for (var id = 1; id < factory.prebuildCursor; ++id)
        {
            ref var ghost = ref pool[id];
            if (ghost.id != id || ghost.isDestroyed || ghost.itemRequired == 0 || !IsMining(ghost.protoId)) continue;
            counts.TryGetValue(ghost.protoId, out var count);
            counts[ghost.protoId] = count + 1;
        }
        if (counts.Count == 0) { shortfallSince = -1f; stallNotified = false; return; }
        if (shortfallSince < 0f) { shortfallSince = now; return; }
        if (now - shortfallSince < 3f) return;
        shortfallSince = -1f;
        if (stallNotified) return;
        stallNotified = true;

        var total = 0;
        var names = new List<string>();
        foreach (var pair in counts)
        {
            total += pair.Value;
            names.Add($"{(LDB.items.Select(pair.Key)?.name ?? pair.Key.ToString())}×{pair.Value}");
        }
        missingCount = total;
        missingNames = string.Join("、", names);
        AutoMinerPlugin.Note($"prebuild supply stalled: missing={missingNames}");
        var entry = AutoMinerPlugin.AutoSupplyEntry;
        UIMessageBox.Show(
            AutoMinerPlugin.Local("自动建造暂停", "Automatic building paused"),
            AutoMinerPlugin.Local(
                "缺少 " + missingCount + " 个待建建筑（矿机或电力节点），无法继续补给白模：\n" + missingNames +
                "\n\n确认后关闭「自动前往待建造矿机」。",
                "Missing " + missingCount + " building(s) (miners or power nodes); cannot supply more ghosts:\n" + missingNames +
                "\n\nConfirm to turn off \"Go to unfinished miners\"."),
            AutoMinerPlugin.Local("确认", "Confirm"), UIMessageBox.WARNING,
            () => { if (entry != null) entry.Value = false; });
    }

    private static bool Fly(Player player, PlanetData planet, PlanetFactory factory)
    {
        blockedByPlayer = false;
        var pool = factory.prebuildPool;
        if (pool == null) return false;
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var id = 1; id < factory.prebuildCursor; ++id)
        {
            ref var ghost = ref pool[id];
            if (ghost.id != id || ghost.isDestroyed || ghost.itemRequired != 0 || !IsMining(ghost.protoId)) continue;
            var distance = (ghost.pos - player.position).sqrMagnitude;
            if (distance < bestDistance) { bestDistance = distance; best = id; }
        }
        if (best <= 0 || bestDistance < FlyDistance * FlyDistance) return false;
        var target = pool[best].pos.normalized * planet.realRadius;
        // Never override an order the player gave themselves. Our own previous move order is
        // recognised by its target, so a long flight is not re-issued every second either.
        var current = player.currentOrder;
        if (current != null && current.type != EOrderType.Stop)
        {
            var ours = current.type == EOrderType.Move && lastOrderPlanet == planet.id
                       && (current.target - lastOrderTarget).sqrMagnitude < 4f;
            if (!ours)
            {
                blockedByPlayer = true;
                return false;
            }
            return true;
        }
        player.Order(OrderNode.MoveTo(target), false);
        lastOrderTarget = target;
        lastOrderPlanet = planet.id;
        return true;
    }

    private static bool IsMining(int proto)
    {
        if (proto <= 0) return false;
        // The same auto-supply / walk loop also funds power-node ghosts created by
        // the deposit grid coverage step. They are ordinary native prebuilds.
        if (proto == PowerWork.Tesla || proto == PowerWork.Substation) return true;
        var desc = LDB.items.Select(proto)?.prefabDesc;
        return desc != null && (desc.veinMiner || desc.oilMiner);
    }

    private static void Remember(int proto)
    {
        var now = Time.unscaledTime;
        if (now - lastShortfallAt < 30f || proto == 0) return;
        var name = LDB.items.Select(proto)?.name ?? proto.ToString();
        if (lastShortfall == name) return;
        lastShortfall = name;
        lastShortfallAt = now;
        AutoMinerPlugin.Notify($"自动补料缺少「{name}」，背包、储物箱、制造台、传送带和物流塔都没有存货。",
            $"Auto supply has no {name} in the mecha, storage, assemblers, belts, or stations.");
    }
}
