using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SorterReverser.Tests;

// Run only in the isolated live fixture's own new sandbox. No loading, saving,
// terrain changes, or direct mutation of reversal targets. Cargo enters and exits
// only at the test boundaries; the sorter and belt carry it in real game ticks.
internal sealed class LiveBeltFixture
{
    private const int Iron = 1001;
    private const int BeltSlot = 4;
    private readonly PlanetFactory factory;
    private readonly Player player;
    private readonly Action<string> log;
    private readonly string request;
    private readonly int[] main = new int[3], neighbor = new int[3];
    private readonly List<(int Id, int Slot, int Value)> untouched = new List<(int, int, int)>();
    private Lane target, decoy;
    private int box, boxSlot, sorter, sorterSlot, consumer, sample, decoyCargo;
    private short beltOffset;
    private Vector3 originalSamplePosition;
    private Quaternion originalSampleRotation;
    private EntityData originalEntity;
    private InserterPose originalPose;
    private InserterComponent originalSorter;
    private UIMessageBox? dialog;
    private enum Phase { Build, Power, FirstOut, SecondOut, Open, Confirm, Reversed, FirstIn, SecondIn, ConfirmRestore, Restored, Done }
    private Phase phase;
    private float deadline;
    internal int Passed { get; private set; }

    internal LiveBeltFixture(PlanetFactory f, Player player, Action<string> log, string request)
    {
        factory = f ?? throw new ArgumentNullException(nameof(f));
        this.player = player ?? throw new ArgumentNullException(nameof(player));
        this.log = log ?? throw new ArgumentNullException(nameof(log));
        this.request = request ?? throw new ArgumentNullException(nameof(request));
        Enter(Phase.Build);
    }

    internal bool Step()
    {
        if (phase == Phase.Done) return true;
        Require(GameMain.isRunning && !GameMain.errored && !DSPGame.IsMenuDemo && GameMain.data != null &&
                GameMain.data.gameDesc.isSandboxMode && ReferenceEquals(GameMain.mainPlayer, player) &&
                ReferenceEquals(player.factory, factory) && ReferenceEquals(GameMain.data.localLoadedPlanetFactory, factory),
            "original fixture world is no longer current");
        if (Time.realtimeSinceStartup > deadline)
            throw Error($"timeout at tick {GameMain.gameTick}; {Diagnostics()}");
        switch (phase)
        {
            case Phase.Build:
                Construct();
                Enter(Phase.Power);
                return false;
            case Phase.Power:
                AssertRoute(false);
                if (Power() < 0.99f) return false;
                Require(Empty(target.Path) && Empty(decoy.Path), "new fixture paths are not empty");
                Require(decoy.Path.TryInsertItem(decoy.Path.pathLength - 6, Iron, 1, 4), "cannot stock independent neighbor tail");
                decoyCargo = decoy.Path.GetCargoIdAtRear();
                AssertDecoy();
                Record("BELT_NATIVE_FIXTURE", $"A={box}:{boxSlot} S={sorter} B={main[1]}:{BeltSlot} path={target.Path.id} center={sample} offset={beltOffset} neighborPath={decoy.Path.id}");
                StockBox(1);
                Enter(Phase.FirstOut);
                return false;
            case Phase.FirstOut:
                if (!TakeTargetTail(1)) return false;
                Record("BELT_BOX_TO_BELT_1", "box→original belt, count=1 inc=1");
                StockBox(2);
                Enter(Phase.SecondOut);
                return false;
            case Phase.SecondOut:
                if (!TakeTargetTail(2)) return false;
                Record("BELT_BOX_TO_BELT_2", "box→original belt, count=1 inc=2; neighbor same-item untouched");
                player.controller.actionInspect.SetInspectee(EObjectType.None, sorter);
                Require(player.controller.actionInspect.inspectId == sorter, "native sorter inspection is out of reach");
                Enter(Phase.Open);
                return false;
            case Phase.Open:
                AssertRoute(false);
                if (FindButton() is not { } first || UIMessageBox.TopMessage() != null) return false;
                Open(first);
                Enter(Phase.Confirm);
                return false;
            case Phase.Confirm:
                AssertRoute(false);
                Confirm();
                Enter(Phase.Reversed);
                return false;
            case Phase.Reversed:
                if (Current().pickTarget != main[1]) return false;
                AssertRoute(true);
                Require(Empty(target.Path) && BoxContains(0, 0), "unexpected cargo during reverse");
                if (!ReadyToPick()) return false;
                StockPath(2, 4);
                Enter(Phase.FirstIn);
                return false;
            case Phase.FirstIn:
                if (!Received(2, 4)) return false;
                Record("BELT_BELT_TO_BOX_1", "native head→sorter center→box, count=2 inc=4");
                StockPath(3, 9);
                Enter(Phase.SecondIn);
                return false;
            case Phase.SecondIn:
                if (!Received(5, 13) || FindButton() is not { } second || UIMessageBox.TopMessage() != null) return false;
                Record("BELT_BELT_TO_BOX_2", "original belt→box, additional count=3 inc=9; neighbor same-item untouched");
                Open(second);
                Enter(Phase.ConfirmRestore);
                return false;
            case Phase.ConfirmRestore:
                AssertRoute(true);
                Confirm();
                Enter(Phase.Restored);
                return false;
            case Phase.Restored:
                if (Current().pickTarget != box) return false;
                AssertRoute(false);
                Record("BELT_TWO_REVERSALS", "original connected belt segment, slot, center, directed topology, and both poses restored");
                Enter(Phase.Done);
                return true;
            default:
                throw Error("unexpected phase");
        }
    }

    private void Construct()
    {
        PlanetData planet = factory.planet;
        ItemProto belt = Item(2001), bin = Item(2101), inserter = Item(2011), wind = Item(2203), pole = Item(2201);
        Require(belt.prefabDesc.isBelt && bin.prefabDesc.isStorage && inserter.prefabDesc.isInserter &&
                wind.prefabDesc.isPowerGen && wind.prefabDesc.isPowerNode && pole.prefabDesc.isPowerNode && planet.windStrength > 0f,
            "unavailable stock belt/box/sorter/power prototypes");
        var site = FindSite(bin.prefabDesc, inserter.prefabDesc, pole.prefabDesc, wind.prefabDesc);
        int windId = Build(wind, site.Wind), poleId = Build(pole, site.Pole);
        Require(factory.entityPool[windId].powerGenId > 0 && factory.entityPool[poleId].powerNodeId > 0,
            "power buildings missing their native components");
        box = Build(bin, site.Box);
        BuildLine(belt, site.Main, main);
        BuildLine(belt, site.Neighbor, neighbor);
        target = ReadLane(main);
        decoy = ReadLane(neighbor);
        Require(!ReferenceEquals(target.Path, decoy.Path) && target.Path.id != decoy.Path.id,
            "fixture lines are not independent paths");

        BeltComponent liveBelt = Component(main[1]);
        Pose[] slots = bin.prefabDesc.slotPoses;
        if (slots == null || slots.Length == 0) throw Error("storage prefab has no real sorter slots");
        EntityData placedBox = factory.entityPool[box];
        EntityData placedBelt = factory.entityPool[main[1]];
        Pose boxPose = new Pose(placedBox.pos, placedBox.rot);
        float best = float.PositiveInfinity, gridSpan = 0f;
        Pose from = default, to = default;
        // Match the stock builder's box-slot ray to a sample interval of the actual
        // belt, not to a guessed transform or an adjacent segment.
        Vector3 nativeBeltForward = placedBelt.rot * Vector3.forward;
        Vector3 nativeBeltUp = Quaternion.AngleAxis(placedBelt.tilt, nativeBeltForward) * (placedBelt.rot * Vector3.up);
        for (int slot = 0; slot < slots.Length && slot < 14; slot++)
        {
            Pose a = slots[slot].GetTransformedBy(boxPose);
            if (Vector3.Angle(a.forward, placedBelt.pos - placedBox.pos) > 75f) continue;
            Vector3 onRay = a.position + a.forward * Vector3.Dot(placedBelt.pos - a.position, a.forward);
            for (int i = Math.Max(4, liveBelt.segIndex); i < Math.Min(target.Path.pathLength - 6, liveBelt.segIndex + liveBelt.segLength - 1); i++)
            {
                Vector3 p = target.Path.pointPos[i], edge = target.Path.pointPos[i + 1] - p;
                if (edge.sqrMagnitude < 0.000001f) continue;
                float t = Vector3.Dot(onRay - p, edge) / edge.sqrMagnitude;
                if (t < 0f || t > 1f) continue;
                Vector3 end = p + t * edge;
                end -= end.normalized * 0.15f;
                Quaternion track = Quaternion.Slerp(target.Path.pointRot[i], target.Path.pointRot[i + 1], t);
                Vector3 arm = end - a.position;
                float span = planet.aux.mainGrid.CalcSegmentsAcross(site.Box, a.position, end);
                if (arm.sqrMagnitude < 1f || arm.magnitude > 5.5f || span < 0.88f || span > 3.499f ||
                    Vector3.Distance(player.position, a.position) > inserter.prefabDesc.selectDistance - 0.5f ||
                    Vector3.Distance(player.position, end) > inserter.prefabDesc.selectDistance - 0.5f ||
                    Vector3.Distance(site.Pole, a.position) > pole.prefabDesc.powerCoverRadius - 0.4f ||
                    Vector3.Distance(site.Pole, end) > pole.prefabDesc.powerCoverRadius - 0.4f) continue;
                for (int yaw = 0; yaw < 360; yaw += 90)
                {
                    Quaternion q = track * Quaternion.Euler(0f, yaw, 0f);
                    Vector3 forward = q * Vector3.forward;
                    float skew = Mathf.Max(Vector3.Angle(arm, a.forward), Vector3.Angle(-arm, forward));
                    skew = Mathf.Max(skew, 180f - Vector3.Angle(a.forward, forward));
                    if (skew >= 11f) continue;
                    // Match the stock final tilt fix after applying the output role.
                    Vector3 sampleUp = q * Vector3.up;
                    float roll = Vector3.Angle(sampleUp, nativeBeltUp);
                    if (Vector3.Dot(Vector3.Cross(nativeBeltUp, nativeBeltForward), sampleUp) <= 0f) roll = -roll;
                    q = Quaternion.AngleAxis(roll, nativeBeltForward) * q;
                    float score = skew + Mathf.Abs(i - liveBelt.pivotOnPath) * 0.05f;
                    if (score >= best || Quaternion.Angle(a.rotation, q * Quaternion.Euler(0f, 180f, 0f)) > 24.1f) continue;
                    (from, to, boxSlot, sample, gridSpan, best) = (a, new Pose(end, q), slot, i, span, score);
                }
            }
        }
        Require(!float.IsInfinity(best), "no safe in-segment sorter slot pair on the native cargo path");
        beltOffset = checked((short)(sample - liveBelt.pivotOnPath));
        originalSamplePosition = target.Path.pointPos[sample];
        originalSampleRotation = target.Path.pointRot[sample];
        Require(sample == liveBelt.pivotOnPath + beltOffset && sample >= 4 && sample <= target.Path.pathLength - 6 &&
                sample >= liveBelt.segIndex && sample < liveBelt.segIndex + liveBelt.segLength &&
                (originalSamplePosition - to.position).sqrMagnitude < 0.2f &&
                Vector3.Distance(to.position, decoy.Path.pointPos[decoy.Path.pathLength - 6]) > 0.7f,
            "sorter would clamp its sample or target the neighbor");
        factory.ReadObjectConn(main[1], BeltSlot, out _, out int beltOccupier, out _);
        factory.ReadObjectConn(box, boxSlot, out _, out int boxOccupier, out _);
        Require(beltOccupier == 0 && boxOccupier == 0, "fixture slots are occupied");

        var seed = Prebuild(inserter, from.position);
        seed.rot = from.rotation;
        seed.pos2 = to.position;
        seed.rot2 = to.rotation * Quaternion.Euler(0f, 180f, 0f);
        seed.insertOffset = beltOffset;
        seed.filterId = Iron;
        seed.InitParametersArray(1);
        seed.parameters[0] = Mathf.RoundToInt(Mathf.Clamp(gridSpan, 1f, 3f));
        sorter = FinalizeBuild(seed, id =>
        {
            factory.WriteObjectConn(-id, 0, true, main[1], BeltSlot);
            factory.WriteObjectConn(-id, 1, false, box, boxSlot);
        });
        originalEntity = factory.entityPool[sorter];
        sorterSlot = originalEntity.inserterId;
        Require(sorterSlot > 0, "native construction did not make the sorter");
        originalSorter = Current();
        originalPose = factory.factorySystem.inserterPosePool[sorterSlot];
        consumer = originalSorter.pcId;
        Require(originalSorter.filter == Iron && originalSorter.grade == 1 && !originalSorter.bidirectional &&
                consumer > 0 && originalEntity.powerConId == consumer && originalEntity.colliderId > 0,
            "invalid native sorter/filter/collider/power consumer");
        RememberRow(box, boxSlot);
        RememberRow(sorter, 0, 1);
        for (int i = 0; i < 3; i++)
        {
            RememberRow(main[i], i == 1 ? BeltSlot : -1);
            RememberRow(neighbor[i]);
        }
        AssertRoute(false);
        log(FormattableString.Invariant($"BELT built arm={Vector3.Distance(from.position, to.position):F3} m span={gridSpan:F3} skew={best:F3} sample={sample} pathLength={target.Path.pathLength} center-to-neighbor={Vector3.Distance(to.position, site.Neighbor[2]):F3} m"));
    }

    private (Vector3 Box, Vector3[] Main, Vector3[] Neighbor, Vector3 Pole, Vector3 Wind) FindSite(
        PrefabDesc boxDesc, PrefabDesc sorterDesc, PrefabDesc pole, PrefabDesc wind)
    {
        PlanetData planet = factory.planet;
        var aux = planet.aux;
        Vector3 origin = aux.Snap(player.position, true);
        Quaternion rot = Rotation(origin);
        Vector3 north = rot * Vector3.forward, east = rot * Vector3.right;
        var occupied = new List<(Vector3 Position, float Radius, bool Wind, bool Node)>();
        float searchDistance = sorterDesc.selectDistance + 18f;
        float searchDistance2 = searchDistance * searchDistance;
        float buildReach = player.mecha.buildArea - 0.5f;
        float buildReachSquared = buildReach * buildReach;
        for (int i = 1; i < factory.entityCursor; i++)
        {
            EntityData e = factory.entityPool[i];
            if (e.id != i || (e.pos - origin).sqrMagnitude > searchDistance2) continue;
            PrefabDesc? prefab = LDB.items.Select(e.protoId)?.prefabDesc;
            Vector3 p = e.pos;
            float radius = prefab == null ? 2.5f : Mathf.Max(0.55f, Radius(prefab));
            if (e.inserterId > 0)
            {
                InserterPose s = factory.factorySystem.inserterPosePool[e.inserterId];
                p = (p + s.pos2) * 0.5f;
                radius = Mathf.Max(radius, Vector3.Distance(p, s.pos2) + 0.75f);
            }
            occupied.Add((p, radius, prefab?.windForcedPower ?? false, e.powerNodeId > 0));
        }
        for (int i = 1; i < factory.prebuildCursor; i++)
        {
            PrebuildData p = factory.prebuildPool[i];
            if (p.id == i && (p.pos - origin).sqrMagnitude <= searchDistance2)
                occupied.Add((p.pos, 3f, true, true));
        }
        for (int i = 1; i < factory.ruinCursor; i++)
        {
            RuinData r = factory.ruinPool[i];
            if (r.id == i && (r.pos - origin).sqrMagnitude <= searchDistance2) occupied.Add((r.pos, 3f, false, false));
        }
        for (int i = 1; i < factory.veinCursor; i++)
        {
            VeinData v = factory.veinPool[i];
            if (v.id == i && (v.pos - origin).sqrMagnitude <= searchDistance2) occupied.Add((v.pos, 0.8f, false, false));
        }

        bool Clear(Vector3 pos, float radius, bool power = false, bool turbine = false)
        {
            float fromPlayer = (pos - player.position).sqrMagnitude;
            if (fromPlayer < (radius + 1.5f) * (radius + 1.5f) || fromPlayer > buildReachSquared) return false;
            foreach (var o in occupied)
            {
                float limit = radius + o.Radius + 0.35f;
                if (power && o.Node) limit = Mathf.Max(limit, 3.6f);
                if (turbine && o.Wind) limit = Mathf.Max(limit, 10.6f);
                if ((pos - o.Position).sqrMagnitude < limit * limit) return false;
            }
            return true;
        }
        bool Ground(Vector3 p)
        {
            float h = planet.data.QueryModifiedHeight(p);
            return h >= planet.radius + planet.waterHeight + 0.08f && h <= p.magnitude + 0.55f;
        }
        bool ValidLane(Vector3[] lane)
        {
            for (int i = 0; i < lane.Length; i++)
                if (!Ground(lane[i]) || !Clear(lane[i], 0.55f)) return false;
            for (int i = 1; i < lane.Length; i++)
            {
                float distance = Vector3.Distance(lane[i - 1], lane[i]);
                Vector3 midpoint = (lane[i - 1] + lane[i]).normalized * lane[i].magnitude;
                if (distance < 0.65f || distance > 2.15f || !Ground(midpoint) || !Clear(midpoint, 0.5f)) return false;
            }
            return Vector3.Angle(lane[1] - lane[0], lane[2] - lane[1]) < 5f;
        }
        for (int reach = 10; reach <= Math.Min(31, sorterDesc.selectDistance - 4); reach += 3)
        for (int heading = 0; heading < 4; heading++)
        for (int side = -10; side <= 10; side += 5)
        {
            Vector3 direction = heading == 0 ? north : heading == 1 ? east : heading == 2 ? -north : -east;
            Vector3 lateral = heading % 2 == 0 ? east : north;
            Vector3 center = aux.Snap(origin + direction * reach + lateral * side, true);
            Quaternion face = Rotation(center);
            Vector3 along = face * Vector3.forward, across = face * Vector3.right;
            for (int turn = 0; turn < 2; turn++)
            for (int sign = -1; sign <= 1; sign += 2)
            for (float gap = 1.2f; gap <= 2.1f; gap += 0.4f)
            {
                Vector3 line = turn == 0 ? along : across;
                Vector3 sideDir = (turn == 0 ? across : along) * sign;
                Vector3[] a = { aux.Snap(center - gap * line, true), center, aux.Snap(center + gap * line, true) };
                if (!ValidLane(a)) continue;
                Vector3 nEnd = aux.Snap(center - sideDir * 1.4f, true);
                Vector3[] b = { aux.Snap(nEnd - 2f * gap * line, true), aux.Snap(nEnd - gap * line, true), nEnd };
                if (!ValidLane(b)) continue;
                float closest = float.PositiveInfinity;
                foreach (Vector3 p in a) foreach (Vector3 q in b) closest = Mathf.Min(closest, Vector3.Distance(p, q));
                if (closest < 0.85f || Vector3.Distance(center, nEnd) > 2.4f) continue;
                for (float d = 3.3f; d <= 5.3f; d += 0.5f)
                {
                    Vector3 warehouse = aux.Snap(center + d * sideDir, true);
                    Vector3 mid = (warehouse + center).normalized * center.magnitude;
                    if (!Clear(warehouse, Radius(boxDesc)) || !Ground(warehouse) || !Ground(mid) || !Clear(mid, 0.8f) ||
                        Vector3.Distance(warehouse, center) < Radius(boxDesc) + 1.15f || Vector3.Distance(warehouse, center) > 5.8f) continue;
                    Pose warehousePose = new Pose(warehouse, Rotation(warehouse));
                    bool hasFacingSlot = false;
                    foreach (Pose local in boxDesc.slotPoses)
                    {
                        Pose world = local.GetTransformedBy(warehousePose);
                        Vector3 reachArm = center - world.position;
                        float span = aux.mainGrid.CalcSegmentsAcross(warehouse, world.position, center);
                        if (Vector3.Angle(reachArm, world.forward) < 9f && span >= 0.95f && span <= 3.4f &&
                            reachArm.sqrMagnitude >= 1.1f && reachArm.magnitude < 5.2f)
                        { hasFacingSlot = true; break; }
                    }
                    if (!hasFacingSlot) continue;
                    for (int sidePower = -1; sidePower <= 1; sidePower += 2)
                    {
                        Vector3 node = aux.Snap(center + line * (4.2f * sidePower) + sideDir * 0.8f, true);
                        Vector3 turbine = aux.Snap(center + line * (11.2f * sidePower) + sideDir * 0.8f, true);
                        float connection = Vector3.Distance(node, turbine);
                        if (connection < 3.6f || connection > Mathf.Max(pole.powerConnectDistance, wind.powerConnectDistance) - 0.4f ||
                            !Clear(node, Radius(pole), power: true) || !Clear(turbine, Radius(wind), power: true, turbine: true) ||
                            !Ground(node) || !Ground(turbine) || Vector3.Distance(node, center) > pole.powerCoverRadius - 0.8f ||
                            Vector3.Distance(node, warehouse) < Radius(pole) + Radius(boxDesc) + 0.6f) continue;
                        bool noOverlap = true;
                        foreach (Vector3 p in a) if (Vector3.Distance(node, p) < Radius(pole) + 0.7f) noOverlap = false;
                        foreach (Vector3 p in b) if (Vector3.Distance(node, p) < Radius(pole) + 0.7f) noOverlap = false;
                        if (noOverlap) return (warehouse, a, b, node, turbine);
                    }
                }
            }
        }
        throw Error("no dry, clear, in-reach two-lane site with native grid spacing and isolated power");
    }

    private static float Radius(PrefabDesc p) => Mathf.Max(0.5f,
        new Vector2(p.buildCollider.ext.x, p.buildCollider.ext.z).magnitude +
        new Vector2(p.buildCollider.pos.x, p.buildCollider.pos.z).magnitude);
    private static Quaternion Rotation(Vector3 p) => Maths.SphericalRotation(p, 0f);

    private ItemProto Item(int id)
    {
        var item = LDB.items.Select(id);
        if (item == null || !item.IsEntity || item.prefabDesc == null) throw Error($"missing prefab {id}");
        return item;
    }

    private static PrebuildData Prebuild(ItemProto item, Vector3 p) => new PrebuildData
    {
        protoId = checked((short)item.ID), modelIndex = checked((short)item.prefabDesc.modelIndex),
        pos = p, pos2 = p, rot = Rotation(p), rot2 = Rotation(p)
    };

    private int Build(ItemProto item, Vector3 p, Action<int>? connect = null) => FinalizeBuild(Prebuild(item, p), connect);

    private int FinalizeBuild(PrebuildData seed, Action<int>? connect)
    {
        int pre = factory.AddPrebuildDataWithComponents(seed);
        Require(pre > 0, $"prebuild was rejected for {seed.protoId}");
        int entity = 0;
        void Built(PlanetFactory f, int id, int old)
        {
            if (ReferenceEquals(f, factory) && old == pre) entity = id;
        }
        PlanetFactory.onFactoryBuildEntity += Built;
        try
        {
            connect?.Invoke(pre);
            factory.BuildFinally(player, pre, true, false);
        }
        finally { PlanetFactory.onFactoryBuildEntity -= Built; }
        Require(entity > 0 && entity < factory.entityCursor && factory.entityPool[entity].id == entity &&
                factory.entityPool[entity].protoId == seed.protoId, $"no successful native build event for {seed.protoId}/{pre}");
        return entity;
    }

    private void BuildLine(ItemProto item, Vector3[] positions, int[] entities)
    {
        for (int i = 0; i < positions.Length; i++)
        {
            int prev = i == 0 ? 0 : entities[i - 1];
            if (prev != 0)
            {
                factory.ReadObjectConn(prev, 0, out _, out int occupier, out _);
                Require(occupier == 0, "fixture attempted to overwrite an occupied belt output");
            }
            entities[i] = Build(item, positions[i], prev == 0 ? null : id => factory.WriteObjectConn(-id, 1, false, prev, 0));
        }
    }

    private BeltComponent Component(int id)
    {
        int c = factory.entityPool[id].beltId;
        Require(c > 0 && c < factory.cargoTraffic.beltPool.Length, $"no native belt component at {id}");
        BeltComponent result = factory.cargoTraffic.beltPool[c];
        Require(result.id == c && result.entityId == id, $"invalid belt component owner at {id}");
        return result;
    }

    private Lane ReadLane(int[] ids)
    {
        BeltComponent a = Component(ids[0]), b = Component(ids[1]), c = Component(ids[2]);
        Require(a.backInputId == 0 && a.outputId == b.id && b.backInputId == a.id && b.outputId == c.id &&
                c.backInputId == b.id && c.outputId == 0 && a.leftInputId == 0 && a.rightInputId == 0 &&
                b.leftInputId == 0 && b.rightInputId == 0 && c.leftInputId == 0 && c.rightInputId == 0,
            "native lane is not a single directed head-to-tail chain");
        Edge(ids[0], 0, true, ids[1], 1);
        Edge(ids[1], 1, false, ids[0], 0);
        Edge(ids[1], 0, true, ids[2], 1);
        Edge(ids[2], 1, false, ids[1], 0);
        int p = b.segPathId;
        Require(p > 0 && p < factory.cargoTraffic.pathCursor && p < factory.cargoTraffic.pathPool.Length &&
                a.segPathId == p && c.segPathId == p, "native segments disagree on their CargoPath");
        var path = factory.cargoTraffic.GetCargoPath(p);
        if (path == null || path.closed || path.outputPath != null || path.inputPaths.Count != 0 || path.pathLength < 24 ||
            path.belts.Count != 3 || !path.belts.Contains(a.id) || !path.belts.Contains(b.id) || !path.belts.Contains(c.id) ||
            a.segIndex != 0 || b.segIndex != a.segLength || c.segIndex != b.segIndex + b.segLength ||
            c.segIndex + c.segLength != path.pathLength || !ReferenceEquals(path.cargoContainer, factory.cargoContainer))
            throw Error("native path has unexpected segments, direction, or an external connection");
        return new Lane(path, a, b, c);
    }

    private readonly struct Lane
    {
        internal readonly CargoPath Path;
        private readonly int size;
        private readonly BeltComponent first, middle, last;
        internal Lane(CargoPath p, BeltComponent a, BeltComponent b, BeltComponent c)
            => (Path, size, first, middle, last) = (p, p.pathLength, a, b, c);
        internal bool Same(Lane other) => ReferenceEquals(Path, other.Path) && size == other.size &&
            first.Equals(other.first) && middle.Equals(other.middle) && last.Equals(other.last);
    }

    private void RememberRow(int id, int omit1 = -1, int omit2 = -1)
    {
        for (int i = 0; i < 16; i++)
            if (i != omit1 && i != omit2) untouched.Add((id, i, factory.entityConnPool[id * 16 + i]));
    }

    private void AssertRoute(bool reversed)
    {
        Require(target.Same(ReadLane(main)) && decoy.Same(ReadLane(neighbor)) &&
                Component(main[1]).pivotOnPath + beltOffset == sample && target.Path.pointPos[sample].Equals(originalSamplePosition) &&
                target.Path.pointRot[sample].Equals(originalSampleRotation), "belt route, segment or sample changed");
        foreach (var cell in untouched)
            Require(factory.entityConnPool[cell.Id * 16 + cell.Slot] == cell.Value, $"unrelated connection changed: {cell.Id}:{cell.Slot}");
        int m = main[1];
        InserterComponent s = Current();
        uint tBelt = (uint)EFactoryIOTargetType.Belt | (uint)Component(m).id;
        uint tBox = (uint)EFactoryIOTargetType.Storage | (uint)factory.entityPool[box].storageId;
        Require(s.pickTarget == (reversed ? m : box) && s.insertTarget == (reversed ? box : m) &&
                s.pickTargetTypedId == (reversed ? tBelt : tBox) && s.insertTargetTypedId == (reversed ? tBox : tBelt) &&
                s.pickOffset == (reversed ? beltOffset : 0) && s.insertOffset == (reversed ? 0 : beltOffset) &&
                s.filter == Iron && !s.careNeeds && s.pcId == originalSorter.pcId && s.stt == originalSorter.stt &&
                s.grade == originalSorter.grade && s.bidirectional == originalSorter.bidirectional &&
                s.stackInput == originalSorter.stackInput && s.stackOutput == originalSorter.stackOutput,
            "sorter runtime targets, offsets, filter or capabilities changed unexpectedly");
        Edge(sorter, 1, false, reversed ? m : box, reversed ? BeltSlot : boxSlot);
        Edge(sorter, 0, true, reversed ? box : m, reversed ? boxSlot : BeltSlot);
        Edge(m, BeltSlot, reversed, sorter, reversed ? 1 : 0);
        Edge(box, boxSlot, !reversed, sorter, reversed ? 0 : 1);
        EntityData e = factory.entityPool[sorter];
        InserterPose p = factory.factorySystem.inserterPosePool[sorterSlot];
        Require(e.modelId == originalEntity.modelId && e.colliderId > 0 &&
                (e.pos - (reversed ? originalPose.pos2 : originalEntity.pos)).sqrMagnitude < 0.000001f &&
                (p.pos2 - (reversed ? originalEntity.pos : originalPose.pos2)).sqrMagnitude < 0.000001f &&
                RotationMatches(e.rot, reversed ? originalPose.rot2 * new Quaternion(0f, -1f, 0f, 0f) : originalEntity.rot) &&
                RotationMatches(p.rot2, reversed ? originalEntity.rot * new Quaternion(0f, 1f, 0f, 0f) : originalPose.rot2) &&
                p.t1 == (reversed ? 0 : 1) && p.t2 == (reversed ? 1 : 0), "sorter position, orientation or end type changed unexpectedly");
        if (phase != Phase.Build && phase != Phase.Power) AssertDecoy();
    }

    private static bool RotationMatches(Quaternion a, Quaternion b) => 1f - Mathf.Abs(Quaternion.Dot(a, b)) < 0.000001f;

    private void Edge(int id, int slot, bool output, int other, int back)
    {
        factory.ReadObjectConn(id, slot, out bool dir, out int objectId, out int otherSlot);
        Require(output == dir && other == objectId && otherSlot == back, $"native reciprocal edge mismatch at {id}:{slot}");
    }

    private InserterComponent Current()
    {
        InserterComponent s = factory.factorySystem.inserterPool[sorterSlot];
        Require(sorter > 0 && factory.entityPool[sorter].id == sorter && factory.entityPool[sorter].inserterId == sorterSlot &&
                s.id == sorterSlot && s.entityId == sorter, "sorter identity changed");
        return s;
    }

    private float Power()
    {
        var p = factory.powerSystem;
        int network = p.consumerPool[consumer].networkId;
        return network > 0 && network < p.networkServes.Length ? p.networkServes[network] : 0f;
    }

    private bool HandEmpty() => EmptyHand(Current());

    private bool ReadyToPick()
    {
        InserterComponent s = Current();
        return s.stage == EInserterStage.Picking && s.time == 0 && EmptyHand(s);
    }

    private static bool EmptyHand(InserterComponent s) => s.itemId == 0 && s.itemCount == 0 && s.stackCount == 0 && s.itemInc == 0;

    private StorageComponent Storage() => factory.factoryStorage.storagePool[factory.entityPool[box].storageId];
    private bool BoxContains(int count, int inc) => Storage().GetItemCount(Iron, out int seen) == count && seen == inc;
    private static bool Empty(CargoPath p) => p.GetCargoIdAtIndex(0, p.pathLength) < 0;

    private void StockBox(int inc)
    {
        Require(BoxContains(0, 0) && Empty(target.Path) && Storage().AddItem(Iron, 1, inc, out int remain, useBan: true) == 1 &&
                remain == 0 && BoxContains(1, inc), "cannot supply one exact batch to the box");
    }

    private bool TakeTargetTail(byte inc)
    {
        AssertRoute(false);
        int id = target.Path.GetCargoIdAtRear();
        if (id < 0 || !HandEmpty()) return false;
        Cargo cargo = factory.cargoContainer.cargoPool[id];
        Require(cargo.item == Iron && cargo.stack == 1 && cargo.inc == inc && BoxContains(0, 0), "box→belt cargo conservation failure");
        target.Path.TryRemoveItemAtRear(id);
        Require(Empty(target.Path), "forward test sink did not remove its exact cargo");
        return true;
    }

    private void StockPath(byte count, byte inc)
    {
        Require(Empty(target.Path) && target.Path.TryInsertItemAtHead(Iron, count, inc), "cannot supply exact input at the original belt head");
    }

    private bool Received(int count, int inc)
    {
        AssertRoute(true);
        return BoxContains(count, inc) && ReadyToPick() && Empty(target.Path);
    }

    private void AssertDecoy()
    {
        int id = decoy.Path.GetCargoIdAtRear();
        Require(id >= 0 && id == decoyCargo, "neighbor cargo was moved or replaced");
        Cargo c = factory.cargoContainer.cargoPool[id];
        Require(c.item == Iron && c.stack == 1 && c.inc == 4 && decoy.Path.GetCargoIdAtIndex(0, decoy.Path.pathLength) == id,
            "same-item neighbor stock changed");
    }

    private Button? FindButton()
    {
        var w = UIRoot.instance?.uiGame?.inserterWindow;
        if (w == null || !w.active || w.inserterId != sorterSlot || !ReferenceEquals(w.factory, factory) || w.windowTrans == null) return null;
        Transform child = w.windowTrans.Find("SorterReverser Reverse Button");
        if (child == null || !child.gameObject.activeInHierarchy) return null;
        Button b = child.GetComponent<Button>();
        return b != null && b.IsInteractable() ? b : null;
    }

    private void Open(Button button)
    {
        Require(UIMessageBox.TopMessage() == null, "unexpected existing dialog");
        button.onClick.Invoke();
        var boxDialog = UIMessageBox.TopMessage();
        if (boxDialog == null || boxDialog.m_TitleText == null ||
            (boxDialog.m_TitleText.text != "反转这台分拣器的方向？" && boxDialog.m_TitleText.text != "Reverse this sorter's direction?"))
            throw Error("configured MOD button did not open its expected dialog");
        dialog = boxDialog;
    }

    private void Confirm()
    {
        var current = dialog;
        if (current == null || !ReferenceEquals(UIMessageBox.TopMessage(), current)) throw Error("our dialog is no longer on top");
        current.OnButton2Click();
        dialog = null;
        Require(!ReferenceEquals(UIMessageBox.TopMessage(), current), "stock handler did not close the confirmation");
    }

    private string Diagnostics()
    {
        if (sorterSlot <= 0 || target.Path == null || decoy.Path == null) return $"sorter={sorter} index={sorterSlot}";
        InserterComponent s = Current();
        int count = Storage().GetItemCount(Iron, out int inc);
        return $"pick={s.pickTarget} place={s.insertTarget} hand={s.itemId}/{s.itemCount}/{s.itemInc}/{s.stackCount} " +
            $"stage={s.stage}:{s.time} power={Power():F3} box={count}/{inc} targetTail={target.Path.GetCargoIdAtRear()} decoyTail={decoy.Path.GetCargoIdAtRear()}";
    }

    private void Enter(Phase next)
    {
        phase = next;
        deadline = Time.realtimeSinceStartup + 25f;
    }

    private void Record(string name, string details)
    {
        Passed++;
        log($"PASS {name} :: {details}; tick={GameMain.gameTick}");
    }

    private void Require(bool valid, string detail)
    {
        if (!valid) throw Error(detail);
    }

    private InvalidOperationException Error(string detail) => new InvalidOperationException($"LIVE BELT {phase} [{request}]: {detail}");
}
