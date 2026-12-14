using System;
using HarmonyLib;
using UnityEngine;

namespace AutoMiner;

// Local RTS movement and the globe's blue destination are separate native systems.
internal sealed class DepositNavigation : IDisposable
{
    private const string ObserverId = "TTenYX.AutoMiner.DepositNavigation";
    private static DepositNavigation observer;
    private Harmony patches;
    private Route route;
    private bool observerUnavailable;
    private bool disposed;

    internal bool IsActive(PlanetData planet, EVeinType type, int group)
    {
        var current = route;
        return current != null && current.Matches(planet, type, group) && current.IsLocal && current.OwnsOrder;
    }

    internal bool Toggle(PlanetData planet, EVeinType type, int group, Vector3 target)
    {
        if (disposed) return false;
        Tick();
        var previous = route;
        if (previous != null && previous.Matches(planet, type, group))
        {
            Stop(abort: true);
            return false;
        }

        var world = GameMain.data;
        var player = world?.mainPlayer;
        var factory = planet?.factory;
        var uiGame = UIRoot.instance?.uiGame;
        var globemap = uiGame?.globemap;
        var warnings = world?.warningSystem;
        var orders = player?.orders;
        var magnitude = target.sqrMagnitude;
        if (!GameMain.isRunning || GameMain.isPaused || GameMain.isFullscreenPaused || DSPGame.IsMenuDemo ||
            world == null || world.guideRunning || world.disableController || !MatchesLocalPlanet(world, player, planet, factory) ||
            type == EVeinType.None || group <= 0 || !(magnitude >= 1f) || float.IsInfinity(magnitude) ||
            uiGame == null || !uiGame.inited || uiGame.gameData != world || globemap == null ||
            warnings?.warningPool == null || orders == null || player.gizmo == null)
            return Refuse("当前矿点不可导航，请在本地星球加载完成后重试", "Deposit navigation is unavailable. Try again once the local planet is ready.");

        // The native setter clears all 519 entries; do not invoke it over the user's blue destination.
        if (FindLocation(warnings, otherThan: previous?.OwnedMarkerId ?? 0) != 0)
            return Refuse("请先右键清除原版蓝色目的地指引，再导航到矿点", "Right-click the native blue destination indicator to clear it before navigating to a deposit.");
        // Native non-queued Order clears the queue. Only replace our own route when there is nothing behind it.
        if (orders.orderCount != 0 || (orders.currentOrder != null && (previous == null || !previous.OwnsOrder)) ||
            player.navigation?.navigating == true)
            return Refuse("请先结束当前移动或航行指令，再导航到矿点", "Finish or cancel the current movement or flight command before navigating to a deposit.");

        var order = OrderNode.MoveTo(target);
        orders.ReachTest(order);
        if (order.targetReached)
            return Refuse("已在这个矿点附近", "You are already at this deposit.");
        if (!ObserveNativeMarkerRemoval())
            return Refuse("无法安全启用原版目的地指引", "The native destination indicator cannot be safely enabled.");

        var proto = LDB.veins.Select((int)type);
        var detailId = proto == null ? WarningData.LOCATION_SIGNALID : SignalProtoSet.SignalId(ESignalType.Vein, proto.ID);
        if (detailId <= 0) detailId = WarningData.LOCATION_SIGNALID;
        Stop(abort: true);
        var current = new Route(world, player, factory, planet, type, group, orders, order, warnings, detailId, target);
        try
        {
            // UIGlobemap.LocateLogic: same blue locator and MoveTo order as Shift + right-click (default key).
            globemap.SetLocationTracking(planet.id, target, detailId);
            var markerId = FindLocation(warnings, otherThan: 0);
            if (!current.IsNativeMarker(markerId))
                return Refuse("原版矿点指引未能创建", "The native deposit indicator could not be created.");
            current.MarkerId = markerId;
            route = current;
            player.Order(order, multiple: false);
            if (current.OwnsOrder)
            {
                AutoMinerPlugin.Trace($"deposit navigation started: planet={planet.id} type={type} group={group}");
                return true;
            }
        }
        catch (Exception ex)
        {
            AutoMinerPlugin.Warn("Could not start native deposit navigation: " + ex);
        }
        Stop(abort: true);
        return false;
    }

    // Observe only. Vanilla can remove the indicator several metres before its MoveTo completes.
    internal void Tick()
    {
        var current = route;
        if (current == null) return;
        if (!current.OwnsOrder) Stop(abort: false);
        else if (!current.IsLocal || current.Player.navigation?.navigating == true) Stop(abort: true);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Stop(abort: true); }
        finally
        {
            if (ReferenceEquals(observer, this)) observer = null;
            patches?.UnpatchSelf();
            patches = null;
        }
    }

    private void Stop(bool abort)
    {
        var current = route;
        route = null;
        // Never touch references from an unloaded save, even if the new planet has the same id.
        if (current == null || GameMain.data != current.World) return;
        var markerId = current.OwnedMarkerId;
        if (markerId != 0) current.Warnings.RemoveWarningData(markerId);
        // Abort only the exact order installed by us. Native Abort dequeues, rather than clearing user orders.
        if (abort && current.OwnsOrder) current.Player.AbortOrder();
        AutoMinerPlugin.Trace($"deposit navigation ended: planet={current.Planet.id} type={current.Type} group={current.Group}");
    }

    private bool ObserveNativeMarkerRemoval()
    {
        if (patches != null) return true;
        if (observerUnavailable || observer != null) return false;
        var harmony = new Harmony(ObserverId);
        try
        {
            harmony.Patch(AccessTools.Method(typeof(WarningSystem), nameof(WarningSystem.RemoveAllLocationTracking)),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(DepositNavigation), nameof(BeforeNativeMarkerRemoval))));
            patches = harmony;
            observer = this;
            return true;
        }
        catch (Exception ex)
        {
            observerUnavailable = true;
            AutoMinerPlugin.Warn("Could not observe native blue destination replacement: " + ex);
            return false;
        }
    }

    private static void BeforeNativeMarkerRemoval(WarningSystem __instance)
    {
        // A manual SetLocationTracking can immediately recycle our slot, even at the same coordinates.
        var current = observer?.route;
        if (current != null && current.Warnings == __instance) current.MarkerId = 0;
    }

    private static int FindLocation(WarningSystem warnings, int otherThan)
    {
        var pool = warnings.warningPool;
        for (var i = 1; i < warnings.warningCursor && i < pool.Length; ++i)
            if (i != otherThan && pool[i].id == i && pool[i].signalId == WarningData.LOCATION_SIGNALID) return i;
        return 0;
    }

    private static bool MatchesLocalPlanet(GameData world, Player player, PlanetData planet, PlanetFactory factory) =>
        planet != null && planet.id > 0 && planet.type != EPlanetType.Gas && planet.loaded && planet.factoryLoaded &&
        world.localPlanet == planet && factory != null && planet.factory == factory && player != null && player.isAlive &&
        !player.sailing && !player.combatState && player.controller != null && player.planetData == planet && player.factory == factory;

    private static bool Refuse(string chinese, string english)
    {
        AutoMinerPlugin.Notify(chinese, english);
        return false;
    }

    private sealed class Route
    {
        internal readonly GameData World;
        internal readonly Player Player;
        internal readonly PlanetData Planet;
        internal readonly EVeinType Type;
        internal readonly int Group;
        internal readonly WarningSystem Warnings;
        internal int MarkerId;
        private readonly PlanetFactory factory;
        private readonly PlayerOrder orders;
        private readonly OrderNode order;
        private readonly int detailId;
        private readonly Vector3 target;

        internal Route(GameData world, Player player, PlanetFactory factory, PlanetData planet, EVeinType type, int group,
            PlayerOrder orders, OrderNode order, WarningSystem warnings, int detailId, Vector3 target)
        {
            World = world;
            Player = player;
            this.factory = factory;
            Planet = planet;
            Type = type;
            Group = group;
            this.orders = orders;
            this.order = order;
            Warnings = warnings;
            this.detailId = detailId;
            this.target = target;
        }

        internal bool Matches(PlanetData planet, EVeinType type, int group) => Planet == planet && Type == type && Group == group;
        internal bool IsLocal => GameMain.data == World && World.mainPlayer == Player &&
            MatchesLocalPlanet(World, Player, Planet, factory);
        internal bool OwnsOrder => GameMain.data == World && Player != null && World.mainPlayer == Player &&
            Player.orders == orders && ReferenceEquals(orders.currentOrder, order);
        internal int OwnedMarkerId => IsNativeMarker(MarkerId) ? MarkerId : 0;

        internal bool IsNativeMarker(int index)
        {
            var pool = Warnings.warningPool;
            if (World.warningSystem != Warnings || pool == null || index <= 0 || index >= Warnings.warningCursor || index >= pool.Length)
                return false;
            ref var marker = ref pool[index];
            return marker.id == index && marker.factoryId == WarningData.LOCATION_TRACKING && marker.objectId == 0 &&
                marker.signalId == WarningData.LOCATION_SIGNALID && marker.state > 0 && marker.astroId == Planet.id &&
                marker.detailId1 == detailId && marker.localPos.Equals(target);
        }
    }
}
