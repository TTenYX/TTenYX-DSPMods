using System;
using System.Reflection;
using UnityEngine;

namespace AutoMiner;

// Foundation is a terrain reform, not a building. Reuse the game's own snap,
// cost and flatten routines so water, sand and cell accounting stay vanilla.
internal static class FoundationWork
{
    internal const int ItemId = ItemProto.kTerrainId;
    private const int MaximumCells = 100;
    private delegate void LegacyFlatten(PlanetFactory factory, Vector3 center, float radius, int size, bool bury, float fade);
    private delegate void CurrentFlatten(PlanetFactory factory, Vector3 center, float radius, int size, bool bury, bool keepPlants, out int planters, float fade);
    // 0.10.35.29659 (Steam build 27202173) dropped the planter count and kept the fade default.
    private delegate void ModernFlatten(PlanetFactory factory, Vector3 center, float radius, int size, bool bury, bool keepPlants, float fade);
    private static readonly Action<PlanetFactory, Vector3, float, int> Flatten = BindFlatten();
    internal static bool FlattenAvailable => Flatten != null;
    // In multiplayer foundation only runs through the original reform tool
    // state + Nebula patches; otherwise placement requiring ground is refused.
    internal static bool Available => Flatten != null && (!NebulaPlacement.Active || NebulaPlacement.FoundationHooksInstalled());
    private static readonly FieldInfo RemoveBasePitRuinId = typeof(BuildTool_Reform).GetField("removeBasePitRuinId",
        BindingFlags.Instance | BindingFlags.NonPublic);

    private static Action<PlanetFactory, Vector3, float, int> BindFlatten()
    {
        const string name = "FlattenTerrainReform";
        var factory = typeof(PlanetFactory);
        var modern = factory.GetMethod(name, new[] { typeof(Vector3), typeof(float), typeof(int), typeof(bool),
            typeof(bool), typeof(int).MakeByRefType(), typeof(float) });
        if (modern?.ReturnType == typeof(void))
        {
            var invoke = (CurrentFlatten)modern.CreateDelegate(typeof(CurrentFlatten));
            return (f, p, r, s) => invoke(f, p, r, s, false, false, out _, 3f);
        }
        var compact = factory.GetMethod(name, new[] { typeof(Vector3), typeof(float), typeof(int), typeof(bool),
            typeof(bool), typeof(float) });
        if (compact?.ReturnType == typeof(void))
        {
            var invoke = (ModernFlatten)compact.CreateDelegate(typeof(ModernFlatten));
            return (f, p, r, s) => invoke(f, p, r, s, false, false, 3f);
        }
        var legacy = factory.GetMethod(name, new[] { typeof(Vector3), typeof(float), typeof(int), typeof(bool), typeof(float) });
        if (legacy?.ReturnType != typeof(void)) return null;
        var old = (LegacyFlatten)legacy.CreateDelegate(typeof(LegacyFlatten));
        return (f, p, r, s) => old(f, p, r, s, false, 3f);
    }

    // Only the feet matter: foundation beyond the land points burns soil for
    // nothing, and soil is exactly what the player runs out of first.
    internal static int BrushFor(PrefabDesc desc)
    {
        var reach = 0f;
        foreach (var point in desc?.landPoints ?? Array.Empty<Vector3>())
            reach = Mathf.Max(reach, new Vector2(point.x, point.z).magnitude);
        if (reach <= 0.01f)
            foreach (var shape in desc?.buildColliders ?? Array.Empty<ColliderData>())
                reach = Mathf.Max(reach,
                    new Vector2(shape.pos.x, shape.pos.z).magnitude + new Vector2(shape.ext.x, shape.ext.z).magnitude);
        var cells = Mathf.CeilToInt(reach * 2f / CellMetres) + 1;
        return Mathf.Clamp(cells, 3, 8);
    }

    private const float CellMetres = 4f;

    // Last measured cost of the site we tried, for user-facing shortfall text.
    internal static int LastCells { get; private set; }
    internal static int LastSand { get; private set; }
    private static bool warned;

    internal static void ResetWarn() => warned = false;

    // One notice per batch keeps the toast honest without spamming per site.
    internal static bool TakeWarn() => warned ? false : warned = true;

    internal static bool Shortfall(Player player, out string zh, out string en)
    {
        zh = en = null;
        if (player == null) return false;
        var cells = LastCells;
        var sand = LastSand;
        var stock = Stock(player);
        if (sand > player.sandCount)
        {
            zh = $"沙土不足：这个位置需要 {sand}，当前只有 {player.sandCount}。补足沙土后再试。";
            en = $"Not enough soil: this site needs {sand}, you have {player.sandCount}.";
            return true;
        }
        if (cells > stock)
        {
            zh = $"地基不足：这个位置需要 {cells} 个地基，当前只有 {stock} 个。补足地基后再试。";
            en = $"Not enough foundation items: this site needs {cells}, you have {stock}.";
            return true;
        }
        return false;
    }

    internal static int Stock(Player player) =>
        player.package.GetItemCount(ItemId) + (player.inhandItemId == ItemId ? player.inhandItemCount : 0);

    // Cost without touching the world or the inventory.
    internal static bool Estimate(Player player, PlanetData planet, Vector3 center, int size,
        out int cells, out int sand)
    {
        cells = sand = 0;
        var factory = planet?.factory;
        var aux = planet?.aux;
        var platform = factory?.platformSystem;
        if (aux == null || platform == null || platform.reformData == null) return false;
        var (type, color) = FoundationStyle.Read(player);
        size = Mathf.Clamp(size, 3, 10);
        var points = new Vector3[size * size];
        var indices = new int[size * size];
        cells = aux.ReformSnap(center, 0, size, type, color, points, indices, platform, out var centerPoint);
        if (cells <= 0 || cells > MaximumCells) return false;
        int cost = 0, gain = 0;
        factory.ComputeFlattenTerrainReform(points, centerPoint, 0.990946f * size, cells, ref cost, ref gain);
        sand = cost - Math.Max(0, gain);
        LastCells = cells;
        LastSand = Math.Max(0, sand);
        return true;
    }

    internal static bool Affordable(Player player, PlanetData planet, Vector3 center, int size,
        out int cells, out int sand)
    {
        if (!Estimate(player, planet, center, size, out cells, out sand)) return false;
        return Stock(player) >= cells && player.sandCount >= sand;
    }

    // Read-only preflight: exactly the cells and resources the real call would use.
    internal static bool CanLay(Player player, PlanetData planet, Vector3 center, int size,
        out int cells, out int sand)
    {
        cells = sand = 0;
        var factory = planet?.factory;
        var aux = planet?.aux;
        var platform = factory?.platformSystem;
        if (player == null || aux == null || platform == null || platform.reformData == null) return false;
        var (type, color) = FoundationStyle.Read(player);
        size = Mathf.Clamp(size, 3, 10);
        var points = new Vector3[size * size];
        var indices = new int[size * size];
        cells = aux.ReformSnap(center, 0, size, type, color, points, indices, platform, out var reformCenter);
        if (cells <= 0 || cells > MaximumCells || Stock(player) < cells) return false;
        int cost = 0, gain = 0;
        factory.ComputeFlattenTerrainReform(points, reformCenter, 0.990946f * size, cells, ref cost, ref gain);
        sand = cost - Math.Max(0, gain);
        return player.sandCount - sand >= 0;
    }

    internal static bool TryLay(Player player, PlanetData planet, Vector3 center, int size,
        out string failure)
    {
        if (NebulaPlacement.Active) return TryLayMultiplayer(player, planet, center, size, out failure);
        failure = null;
        if (Flatten == null) { failure = "terrain-api"; return false; }
        var factory = planet?.factory;
        var aux = planet?.aux;
        var platform = factory?.platformSystem;
        if (player == null || aux == null || platform == null || factory.planet != planet)
        {
            failure = "world";
            return false;
        }
        size = Mathf.Clamp(size, 3, 10);
        var (type, color) = FoundationStyle.Read(player);
        platform.EnsureReformData();
        var points = new Vector3[size * size];
        var indices = new int[size * size];
        var cells = aux.ReformSnap(center, 0, size, type, color, points, indices, platform, out var reformCenter);
        if (cells <= 0 || cells > MaximumCells)
        {
            failure = "area";
            return false;
        }
        if (Stock(player) < cells)
        {
            failure = "items";
            return false;
        }
        int cost = 0, gain = 0;
        factory.ComputeFlattenTerrainReform(points, reformCenter, 0.990946f * size, cells, ref cost, ref gain);
        var sand = cost - Math.Max(0, gain);
        if (player.sandCount - sand < 0)
        {
            failure = "sand";
            return false;
        }

        // veinBuried:false keeps every vein above the new platform, so the
        // miner can still bind the same nodes after the terrain change.
        Flatten(factory, reformCenter, 0.990946f * size, size);
        if (sand != 0) player.SetSandCount(player.sandCount - sand, ESandSource.Reform);
        for (var i = 0; i < size * size; ++i)
        {
            var index = indices[i];
            if (index < 0) continue;
            platform.SetReformType(index, type);
            platform.SetReformColor(index, color);
        }
        Pay(player, factory, cells);
        planet.physics?.RefreshColliders();
        AutoMinerPlugin.Trace($"foundation brush used: type={type}, color={color}, cells={cells}, sand={sand}");
        return true;
    }

    // Fill the original BuildTool_Reform state before calling the native
    // terrain/sand methods. Nebula's FoundationBuildUpdatePacket reads this
    // state when FlattenTerrainReform runs, and SetSandCount_Prefix only sends
    // PlayerSandCount while reformTool.drawing is true. The native
    // DoFlattenExecute consumes hand items unconditionally, which would eat a
    // held miner; Pay below applies the same item accounting only to real
    // foundation stock instead.
    private static bool TryLayMultiplayer(Player player, PlanetData planet, Vector3 center, int size,
        out string failure)
    {
        failure = null;
        if (Flatten == null) { failure = "terrain-api"; return false; }
        if (!NebulaPlacement.FoundationHooksInstalled()) { failure = "nebula"; return false; }
        var factory = planet?.factory;
        var aux = planet?.aux;
        var platform = factory?.platformSystem;
        var tool = player?.controller?.actionBuild?.reformTool;
        if (player == null || aux == null || platform == null || factory.planet != planet || tool == null || tool.player != player)
        {
            failure = "world";
            return false;
        }
        size = Mathf.Clamp(size, 3, 10);
        var (type, color) = FoundationStyle.Read(player);
        platform.EnsureReformData();
        var points = new Vector3[size * size];
        var indices = new int[size * size];
        var cells = aux.ReformSnap(center, 0, size, type, color, points, indices, platform, out var reformCenter);
        if (cells <= 0 || cells > MaximumCells) { failure = "area"; return false; }
        if (Stock(player) < cells) { failure = "items"; return false; }
        int cost = 0, gain = 0;
        factory.ComputeFlattenTerrainReform(points, reformCenter, 0.990946f * size, cells, ref cost, ref gain);
        var sand = cost - Math.Max(0, gain);
        if (player.sandCount - sand < 0) { failure = "sand"; return false; }

        var state = new ReformToolState(tool);
        try
        {
            tool.factory = factory;
            tool.planet = planet;
            tool.handItem = LDB.items.Select(ItemId);
            tool.brushSize = size;
            tool.brushType = type;
            tool.brushColor = color;
            tool.reformMode = 0;
            tool.castGround = true;
            tool.castGroundPos = center;
            tool.cursorValid = true;
            tool.cursorTarget = reformCenter;
            tool.cursorPointCount = cells;
            Array.Copy(points, tool.cursorPoints, points.Length);
            Array.Copy(indices, tool.cursorIndices, indices.Length);
            tool.reformCenterPoint = reformCenter;
            tool.disableOrExtra = 0;
            tool.disableOrExtraCenter = Vector3.zero;
            tool.disableOrExtraSqrRadius = 0f;
            tool.circlePointCount = 0;
            RemoveBasePitRuinId?.SetValue(tool, 0);
            tool.buryVeins = false;
            tool.keepVeges = false;
            // The vanilla SetSandCount prefix on a Nebula client sends the soil
            // packet only while the reform tool is drawing.
            tool.drawing = true;
            // veinBuried:false keeps every vein above the new platform.
            Flatten(factory, reformCenter, 0.990946f * size, size);
            if (sand != 0) player.SetSandCount(player.sandCount - sand, ESandSource.Reform);
            for (var i = 0; i < size * size; ++i)
            {
                var index = indices[i];
                if (index < 0) continue;
                platform.SetReformType(index, type);
                platform.SetReformColor(index, color);
            }
            Pay(player, factory, cells);
            planet.physics?.RefreshColliders();
            AutoMinerPlugin.Trace($"multiplayer foundation used vanilla reform state: type={type}, color={color}, cells={cells}, sand={sand}");
            return true;
        }
        catch (Exception ex)
        {
            failure = "nebula";
            AutoMinerPlugin.Warn("Multiplayer foundation failed: " + ex);
            return false;
        }
        finally
        {
            state.Restore(tool);
        }
    }

    private sealed class ReformToolState
    {
        private readonly PlanetFactory factory;
        private readonly PlanetData planet;
        private readonly ItemProto handItem;
        private readonly bool castGround, cursorValid, buryVeins, keepVeges, drawing;
        private readonly Vector3 castGroundPos, cursorTarget, reformCenterPoint, disableOrExtraCenter;
        private readonly int reformMode, brushSize, brushType, brushColor, cursorPointCount, disableOrExtra, circlePointCount;
        private readonly float disableOrExtraSqrRadius;
        private readonly Vector3[] cursorPoints;
        private readonly int[] cursorIndices;
        private readonly object removeBasePitRuinId;

        internal ReformToolState(BuildTool_Reform tool)
        {
            factory = tool.factory;
            planet = tool.planet;
            handItem = tool.handItem;
            castGround = tool.castGround;
            castGroundPos = tool.castGroundPos;
            cursorValid = tool.cursorValid;
            cursorTarget = tool.cursorTarget;
            reformMode = tool.reformMode;
            brushSize = tool.brushSize;
            brushType = tool.brushType;
            brushColor = tool.brushColor;
            cursorPointCount = tool.cursorPointCount;
            cursorPoints = (Vector3[])tool.cursorPoints.Clone();
            cursorIndices = (int[])tool.cursorIndices.Clone();
            reformCenterPoint = tool.reformCenterPoint;
            disableOrExtra = tool.disableOrExtra;
            disableOrExtraCenter = tool.disableOrExtraCenter;
            disableOrExtraSqrRadius = tool.disableOrExtraSqrRadius;
            circlePointCount = tool.circlePointCount;
            buryVeins = tool.buryVeins;
            keepVeges = tool.keepVeges;
            drawing = tool.drawing;
            removeBasePitRuinId = RemoveBasePitRuinId?.GetValue(tool);
        }

        internal void Restore(BuildTool_Reform tool)
        {
            tool.factory = factory;
            tool.planet = planet;
            tool.handItem = handItem;
            tool.castGround = castGround;
            tool.castGroundPos = castGroundPos;
            tool.cursorValid = cursorValid;
            tool.cursorTarget = cursorTarget;
            tool.reformMode = reformMode;
            tool.brushSize = brushSize;
            tool.brushType = brushType;
            tool.brushColor = brushColor;
            tool.cursorPointCount = cursorPointCount;
            Array.Copy(cursorPoints, tool.cursorPoints, cursorPoints.Length);
            Array.Copy(cursorIndices, tool.cursorIndices, cursorIndices.Length);
            tool.reformCenterPoint = reformCenterPoint;
            tool.disableOrExtra = disableOrExtra;
            tool.disableOrExtraCenter = disableOrExtraCenter;
            tool.disableOrExtraSqrRadius = disableOrExtraSqrRadius;
            tool.circlePointCount = circlePointCount;
            tool.buryVeins = buryVeins;
            tool.keepVeges = keepVeges;
            tool.drawing = drawing;
            if (RemoveBasePitRuinId != null) RemoveBasePitRuinId.SetValue(tool, removeBasePitRuinId);
        }
    }

    // Mirrors BuildTool_Reform.ConsumeItemsAndRegisterStats.
    private static void Pay(Player player, PlanetFactory factory, int cells)
    {
        var count = cells;
        if (player.inhandItemId == ItemId && player.inhandItemCount > 0)
        {
            var used = Math.Min(count, player.inhandItemCount);
            player.UseHandItems(used, out _);
            count -= used;
        }
        var itemId = ItemId;
        if (count > 0) player.package.TakeTailItems(ref itemId, ref count, out _);
        var stats = GameMain.statistics?.production?.factoryStatPool;
        if (stats != null && factory.index >= 0 && factory.index < stats.Length)
            stats[factory.index].consumeRegister[ItemId] += cells;
        GameMain.history?.MarkItemBuilt(ItemId, cells);
    }
}
