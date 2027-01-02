using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace AutoMiner;

// Soft dependency on Nebula. Multiplayer placement only becomes authoritative
// by going through the original BuildTool_Click.CreatePrebuilds path: Nebula
// turns that call into a server request and replays the accepted result.
// AutoMiner never sends its own packets, never debits storage/inventory
// directly in multiplayer and never retries a timed-out request.
internal static class NebulaPlacement
{
    internal const string ModId = "dsp.nebula-multiplayer";
    internal const float TimeoutSeconds = 15f;
    internal const int PowerBatchSize = 16;
    private static readonly object unavailable = new();
    private static Func<object> readSession;
    private static Func<bool> leaving;
    private static MethodInfo create;
    private static Harmony owner;
    private static GameData onlineGame;
    private static readonly RequestQueue queue = new();

    // The connection may be gone before its game world has been unloaded.
    internal static object Session => (readSession ?? EnsureSessionReader())?.Invoke() ??
        (onlineGame != null && onlineGame == GameMain.data ? unavailable : null);
    internal static bool Active => Session != null;
    internal static bool Waiting => queue.Pending != null;
    internal static bool Halted => queue.Halted;

    internal static void Initialize(Harmony harmony)
    {
        owner = harmony;
        Setup();
    }

    private static Func<object> EnsureSessionReader()
    {
        if (readSession == null && owner != null && Chainloader.PluginInfos.ContainsKey(ModId)) Setup();
        return readSession;
    }

    private static void Setup()
    {
        readSession = null;
        leaving = null;
        create = null;
        onlineGame = null;
        queue.Reset();
        if (!Chainloader.PluginInfos.TryGetValue(ModId, out var plugin)) return;
        // An unreadable session must never silently select local placement.
        readSession = () => unavailable;
        try
        {
            var multiplayer = AccessTools.TypeByName("NebulaWorld.Multiplayer");
            readSession = (Func<object>)multiplayer.GetProperty("Session").GetMethod.CreateDelegate(typeof(Func<object>));
            leaving = (Func<bool>)multiplayer.GetProperty("IsLeavingGame").GetMethod.CreateDelegate(typeof(Func<bool>));
            var method = AccessTools.Method(typeof(BuildTool_Click), nameof(BuildTool_Click.CreatePrebuilds));
            owner.Patch(method, postfix: new HarmonyMethod(typeof(NebulaPlacement), nameof(Observe)));
            create = method;
            AutoMinerPlugin.Note($"Nebula {plugin.Metadata.Version}: observing native placement requests.");
        }
        catch (Exception ex)
        {
            readSession = () => unavailable;
            AutoMinerPlugin.Warn("Nebula placement unavailable: " + ex);
        }
    }

    internal static void Reset()
    {
        queue.Reset();
        onlineGame = null;
    }

    // These are properties of IMultiplayerSession and its public interfaces.
    // Resolve them only at submission/replay, never in the survey loop.
    private static T Read<T>(object target, string property) =>
        (T)target.GetType().GetProperty(property).GetValue(target);

    private static bool NativeHooksInstalled()
    {
        if (create == null) return false;
        var patches = Harmony.GetPatchInfo(create);
        return patches != null && patches.Prefixes.Any(p =>
            p.PatchMethod.DeclaringType?.FullName == "NebulaPatcher.Patches.Dynamic.BuildTool_Common_Patch" &&
            p.PatchMethod.Name == "CreatePrebuilds_Prefix") && patches.Transpilers.Any(p =>
            p.PatchMethod.DeclaringType?.FullName == "NebulaPatcher.Patches.Transpilers.BuildTool_Common_Transpiler" &&
            p.PatchMethod.Name == "CreatePrebuilds_Transpiler");
    }

    private static bool HasNebulaPrefix(Type target, string methodName, string typeName, string prefixName)
    {
        foreach (var method in target.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
        {
            if (method.Name != methodName) continue;
            var patches = Harmony.GetPatchInfo(method);
            if (patches != null && patches.Prefixes.Any(p =>
                p.PatchMethod.DeclaringType?.FullName == typeName && p.PatchMethod.Name == prefixName)) return true;
        }
        return false;
    }

    // Foundation is a terrain reform rather than a building. Its multiplayer
    // path runs through the original BuildTool_Reform execution; require both
    // Nebula patches that make that path synchronise terrain and soil.
    internal static bool FoundationHooksInstalled() => Active &&
        HasNebulaPrefix(typeof(PlanetFactory), "FlattenTerrainReform",
            "NebulaPatcher.Patches.Dynamic.PlanetFactory_patch", "FlattenTerrainReform_Prefix") &&
        HasNebulaPrefix(typeof(Player), "SetSandCount",
            "NebulaPatcher.Patches.Dynamic.Player_Patch", "SetSandCount_Prefix");

    internal static bool MayStart()
    {
        var session = Session;
        if (session == null) return true;
        if (session == unavailable || queue.Halted || !NativeHooksInstalled() || (leaving != null && leaving()))
            AutoMinerPlugin.Notify("联机铺矿已暂停，请核对现场及日志后重新连接。", "Multiplayer placement paused. Check the site and log before reconnecting.");
        else if (Waiting)
            AutoMinerPlugin.Notify("正在等待上一簇的服务器回播。", "Waiting for the previous batch to sync.");
        else return true;
        return false;
    }

    // A session transition cancels even a search that has not submitted yet.
    internal static bool Tick()
    {
        var session = Session;
        var changed = queue.ChangeSession(session);
        if (session == null) onlineGame = null;
        else if (session != unavailable && GameMain.isRunning) onlineGame = GameMain.data;
        var pending = queue.Pending;
        if (pending != null && (!pending.Local || (leaving != null && leaving()) || pending.Expired(Time.realtimeSinceStartup)))
            Halt("World changed or native replay timed out.");
        return changed;
    }

    private static void Halt(string reason)
    {
        queue.Stop();
        AutoMinerPlugin.Warn(reason);
        if (GameMain.isRunning)
            AutoMinerPlugin.Notify("铺矿回播未能核对，已暂停。请检查现场后重新连接，勿重复下单。",
                "Placement could not be confirmed. Check the site before reconnecting. Do not retry.");
    }

    // At most one batch can be outstanding. A cancelled queue leaves its
    // already-sent request here, so a second hotkey cannot submit it again.
    internal sealed class RequestQueue
    {
        private object current;
        internal Request Pending { get; private set; }
        internal bool Halted { get; private set; }

        internal bool ChangeSession(object session)
        {
            if (current == session) return false;
            Stop();
            current = session;
            Halted = false;
            return true;
        }

        internal bool Begin(Request request)
        {
            if (current == null || current != request.Session || Halted || Pending != null || request.Outcome.HasValue)
                return false;
            Pending = request;
            return true;
        }

        internal bool Confirm(Request request, int stock, float now)
        {
            if (Pending != request || request.Expired(now) || request.Stock - stock != request.Expected.Length) return false;
            request.Outcome = BatchResult.Placed;
            Pending = null;
            return true;
        }

        internal void Stop()
        {
            Halted = true;
            if (Pending != null) Pending.Outcome = BatchResult.Interrupted;
            Pending = null;
        }

        internal void Reset()
        {
            current = null;
            Pending = null;
            Halted = false;
        }
    }

    internal sealed class Request
    {
        internal object Session;
        internal Player Player;
        internal PlanetFactory Factory;
        internal int Item, Stock;
        internal bool Batch, Power;
        internal float SentAt;
        internal PrebuildData[] Expected;
        internal BatchResult? Outcome;
        internal bool Local => GameMain.isRunning && GameMain.mainPlayer == Player && Player?.factory == Factory &&
            GameMain.localPlanet?.factoryLoaded == true && GameMain.localPlanet.factory == Factory;
        internal bool Expired(float now) => now - SentAt >= TimeoutSeconds;

        internal bool Matches(IReadOnlyList<BuildPreview> actual)
        {
            if (actual == null || actual.Count != Expected.Length) return false;
            for (var i = 0; i < actual.Count; ++i)
            {
                var preview = actual[i];
                ref var data = ref Expected[i];
                if (preview?.item?.ID != Item || preview.lpos != data.pos || preview.filterId != data.filterId ||
                    preview.paramCount != data.paramCount) return false;
                if (!WorldOps.MatchesPrebuild(Factory, -preview.objId, data)) return false;
            }
            return true;
        }
    }

    internal static Request SubmitMiner(Player player, PlanetFactory factory, ItemProto item,
        List<VerifiedSite> sites, bool batch) => Submit(player, factory, item, sites, batch, power: false);

    internal static Request SubmitPower(Player player, PlanetFactory factory, ItemProto item,
        List<VerifiedSite> sites) => Submit(player, factory, item, sites, batch: true, power: true);

    private static Request Submit(Player player, PlanetFactory factory, ItemProto item,
        List<VerifiedSite> sites, bool batch, bool power)
    {
        var session = Session;
        if (session == null || session != Session || !MayStart()) return null;
        var request = new Request
        {
            Player = player, Factory = factory, Session = session, Item = item.ID,
            Batch = batch, Power = power, Stock = WorldOps.Stock(player, item.ID),
            Expected = sites.ConvertAll(site => site.Data).ToArray()
        };
        var build = player.controller?.actionBuild;
        var tool = build?.clickTool;
        var factories = Read<object>(session, "Factories");
        var localPlayer = Read<object>(session, "LocalPlayer");
        var isHost = Read<bool>(localPlayer, "IsHost");
        var isPowerNode = item.ID == PowerWork.Tesla || item.ID == PowerWork.Substation;
        var toolMatches = tool?.GetType() == typeof(BuildTool_Click) && tool.buildPreviews != null && !tool.waitForConfirm &&
            (!isHost || tool.factory == factory);
        var itemMatches = power ? isPowerNode : WorldOps.IsSolidMiner(item.ID) && (!batch || item.ID == WorldOps.Large);
        var sitesValid = sites.Count > 0 && request.Stock >= sites.Count &&
            !sites.Exists(site => site.NeedsGround || site.Data.protoId != item.ID || site.Data.itemRequired != 0 ||
                (!power && !batch && !WorldOps.InReach(player, site.Data.pos)));
        if (!request.Local || !GameMain.isRunning || GameMain.isPaused || !Read<bool>(session, "IsGameLoaded") ||
            Read<object>(session, "Network") == null || Read<bool>(Read<object>(factories, "IsIncomingRequest"), "Value") ||
            Read<int>(factories, "PacketAuthor") != -1 || Read<object>(factories, "EventFactory") != null ||
            !toolMatches || !itemMatches || !sitesValid)
        {
            AutoMinerPlugin.Notify("联机状态、建造工具或库存已变化，已停止铺矿。", "Multiplayer, build tool or inventory changed. Placement stopped.");
            return null;
        }

        var previews = tool.buildPreviews;
        var saved = previews.ToArray();
        try
        {
            previews.Clear();
            foreach (var data in request.Expected) previews.Add(Preview(item, data));
            request.SentAt = Time.realtimeSinceStartup;
            if (!queue.Begin(request)) return null; // The host can confirm synchronously inside this call.
            AutoMinerPlugin.Note($"Request kind={(power ? "power" : batch ? "miner-batch" : "miner")} item={item.ID} count={sites.Count} stock={request.Stock}");
            tool.CreatePrebuilds();
            if (queue.Pending == request && !batch && !power)
                AutoMinerPlugin.Notify($"已请求铺设 {sites.Count} 台矿机，等待服务器回播。", $"Requested {sites.Count} miner(s). Waiting for server replay.");
        }
        catch (Exception ex)
        {
            request.Outcome = BatchResult.Interrupted;
            Halt("Native placement request failed: " + ex);
        }
        finally
        {
            previews.Clear();
            previews.AddRange(saved);
        }
        return request;
    }

    // Keep the verified data independent of the mutable click tool previews.
    internal static BuildPreview Preview(ItemProto item, PrebuildData data) => new()
    {
        item = item, desc = item.prefabDesc, condition = EBuildCondition.Ok,
        lpos = data.pos, lrot = data.rot, lpos2 = data.pos2, lrot2 = data.rot2,
        tilt = data.tilt, filterId = data.filterId, recipeId = data.recipeId, content = data.content,
        parameters = data.parameters.AsSpan(0, data.paramCount).ToArray(), paramCount = data.paramCount
    };

    internal static bool Authored(bool incoming, int author, int localId, bool host) =>
        incoming ? author == localId : host && author == -1;

    internal static bool HaltsOnOutcome(bool submitted, BatchResult outcome) =>
        submitted && outcome == BatchResult.Interrupted;

    // Postfix only. The outgoing client call is not an acknowledgement.
    private static void Observe(BuildTool_Click __instance)
    {
        var request = queue.Pending;
        if (request == null || request.Session != Session || __instance.factory != request.Factory) return;
        try
        {
            var local = Read<object>(request.Session, "LocalPlayer");
            var factories = Read<object>(request.Session, "Factories");
            var incoming = Read<bool>(Read<object>(factories, "IsIncomingRequest"), "Value");
            if (!Authored(incoming, Read<int>(factories, "PacketAuthor"), Read<ushort>(local, "Id"), Read<bool>(local, "IsHost")) ||
                !request.Local || !request.Matches(__instance.buildPreviews)) return;

            var count = request.Expected.Length;
            var stock = WorldOps.Stock(request.Player, request.Item);
            if (!queue.Confirm(request, stock, Time.realtimeSinceStartup))
            {
                Halt("Late replay or inventory changed during placement.");
                return;
            }
            AutoMinerPlugin.Note($"Confirmed kind={(request.Power ? "power" : request.Batch ? "miner-batch" : "miner")} item={request.Item} count={count} stock={stock} incoming={incoming}");
            if (!request.Batch && !request.Power)
                AutoMinerPlugin.Notify($"已同步 {count} 台矿机预建。", $"Synced {count} miner prebuild(s).");
        }
        catch (Exception ex) { Halt("Native replay failed: " + ex); }
    }
}
