using System;
using System.IO;
using System.Linq;
using AutoMiner;
using Mono.Cecil;
using UnityEngine;

internal static partial class Program
{
    private static void CheckDepositMap()
    {
        var planet = Record<PlanetData>();
        planet.radius = 200f;
        planet.scale = 1f;
        var factory = Record<PlanetFactory>();
        planet.factory = factory;
        typeof(PlanetFactory).GetProperty(nameof(PlanetFactory.planet))!.GetSetMethod(true)!.Invoke(factory, new object[] { planet });
        factory.veinPool = new VeinData[16];
        factory.veinCursor = 10;
        factory.entityPool = new EntityData[10];
        factory.entityCursor = 10;
        factory.factorySystem = Record<FactorySystem>();
        factory.factorySystem.minerPool = new MinerComponent[10];
        factory.factorySystem.minerCursor = 10;
        factory.prebuildPool = new PrebuildData[6];
        factory.prebuildCursor = 6;

        var up = new Vector3(1f, 0f, 0f);
        var north = new Vector3(0f, 1f, 0f);
        var east = Vector3.Cross(north, up);
        Vector3 At(float x, float y) => (up * 200f + east * x + north * y).normalized * 200f;

        void Put(int id, EVeinType type, short group, float x, float y) => factory.veinPool[id] = new VeinData
        {
            id = id, type = type, groupIndex = group, amount = 15, minerCount = 4, colliderId = id, pos = At(x, y)
        };
        void Built(int id, EMinerType type, int proto, int[] veins, float x, float y)
        {
            factory.entityPool[id] = new EntityData { id = id, minerId = id, protoId = (short)proto, pos = At(x, y) };
            factory.factorySystem.minerPool[id] = new MinerComponent
            {
                id = id, entityId = id, type = type, veinCount = veins.Length, veins = veins,
                period = 1200000, speed = proto == WorldOps.Large ? 30000 : 10000, speedDamper = 0.02f
            };
        }
        void Pending(int slot, int proto, int[] veins, float x, float y, bool funded)
        {
            var offset = WorldOps.MineralParameterOffset(proto);
            var parameters = new int[offset + veins.Length];
            Array.Copy(veins, 0, parameters, offset, veins.Length);
            factory.prebuildPool[slot] = new PrebuildData
            {
                id = slot, protoId = (short)proto, paramCount = parameters.Length, parameters = parameters,
                pos = At(x, y), itemRequired = funded ? 0 : 1
            };
        }

        // Iron group 11: six nodes; four built, one pending-only, one uncovered.
        Put(1, EVeinType.Iron, 11, 0f, 0f);
        Put(2, EVeinType.Iron, 11, 4f, 0f);
        Put(3, EVeinType.Iron, 11, 0f, 4f);
        Put(4, EVeinType.Iron, 11, 8f, 2f);
        Put(5, EVeinType.Iron, 11, 2f, -5f);
        Put(6, EVeinType.Iron, 11, -6f, -4f);
        // A second iron group with its own built small miners.
        Put(7, EVeinType.Iron, 12, 20f, 0f);
        Put(8, EVeinType.Iron, 12, 24f, 0f);
        Put(9, EVeinType.Oil, 20, 30f, 0f);
        Built(1, EMinerType.Vein, WorldOps.Large, new[] { 1, 2, 3 }, -1f, 1f);
        Built(2, EMinerType.Vein, WorldOps.Small, new[] { 4 }, 7f, 2f);
        Built(3, EMinerType.Oil, WorldOps.Oil, new[] { 9 }, 30f, 1f);
        Built(4, EMinerType.Vein, WorldOps.Small, new[] { 7 }, 20f, 0f);
        Built(5, EMinerType.Vein, WorldOps.Small, new[] { 8 }, 24f, 0f);
        // Pending: one funded large (binds P4 already built + P5 pending-only), one
        // unfunded small (binds P1 already built), one funded small (binds P5 again).
        Pending(1, WorldOps.Large, new[] { 4, 5 }, 2f, -4f, funded: true);
        Pending(2, WorldOps.Small, new[] { 1 }, 0f, 0f, funded: false);
        Pending(3, WorldOps.Small, new[] { 5 }, 2f, -5f, funded: true);
        // A large ghost with only its 2048 station slots and a ghost without
        // parameters must not invent deposit bindings.
        factory.prebuildPool[4] = new PrebuildData { id = 4, protoId = (short)WorldOps.Large, paramCount = 2048, parameters = new int[2048], pos = At(0f, 0f) };
        factory.prebuildPool[5] = new PrebuildData { id = 5, protoId = (short)WorldOps.Small, paramCount = 0, parameters = null, pos = At(0f, 0f) };

        var rows = DepositCensus.Read(factory, 2.0);
        var iron = rows.Single(r => r.Type == EVeinType.Iron && r.Group == 11);
        Expect(iron.Total == 6 && iron.Covered == 4 && iron.Bindings == 4 && iron.PendingCovered == 1 && iron.Uncovered == 1,
            "Built, pending-only and uncovered nodes are counted as mutually exclusive states without changing built bindings");
        Expect(iron.Nodes.Length == 6 && iron.Nodes.Select(n => n.VeinId).SequenceEqual(new[] { 1, 2, 3, 4, 5, 6 }) &&
            iron.Nodes.Select(n => n.State).SequenceEqual(new[]
            {
                DepositNodeState.Built, DepositNodeState.Built, DepositNodeState.Built, DepositNodeState.Built,
                DepositNodeState.Pending, DepositNodeState.Uncovered
            }),
            "A built miner wins over pending references; duplicate pending references and built-only nodes keep one state per vein");
        var origin = iron.Nodes[0].Local;
        var eastNode = iron.Nodes[1].Local - origin;
        var northNode = iron.Nodes[2].Local - origin;
        Expect(eastNode.x > 3.8f && eastNode.x < 4.2f && Mathf.Abs(eastNode.y) < 0.2f &&
            northNode.y > 3.8f && northNode.y < 4.2f && Mathf.Abs(northNode.x) < 0.2f,
            "Node projection keeps east on +X and north on +Y in metres");
        Expect(iron.Mining.Large == 1 && iron.Mining.Small == 1 && iron.PendingCovered == 1,
            "Pending miners never enter built machine counts or built coverage");
        var builtLarge = iron.Miners.Single(m => m.Built && m.Kind == DepositMinerKind.Large);
        var builtSmall = iron.Miners.Single(m => m.Built && m.Kind == DepositMinerKind.Small);
        var pendingLarge = iron.Miners.Single(m => !m.Built && m.Kind == DepositMinerKind.Large);
        var pendingSmall = iron.Miners.Where(m => !m.Built && m.Kind == DepositMinerKind.Small).ToArray();
        Expect(builtLarge.BoundNodes == 3 && builtSmall.BoundNodes == 1 && pendingLarge.BoundNodes == 2 &&
            pendingLarge.Funded && pendingSmall.Length == 2 && pendingSmall.Count(m => m.Funded) == 1 &&
            pendingSmall.All(m => m.BoundNodes == 1),
            "Built and pending miners carry per-deposit binding counts, with green and white ghosts distinguished");
        var builtOffset = builtLarge.Local - origin;
        var pendingOffset = pendingLarge.Local - origin;
        Expect(Mathf.Abs(builtOffset.x - (-1f)) < 0.2f && Mathf.Abs(builtOffset.y - 1f) < 0.2f &&
            Mathf.Abs(pendingOffset.x - 2f) < 0.2f && Mathf.Abs(pendingOffset.y - (-4f)) < 0.2f,
            "Miner icons are projected into the same local tangent plane as the veins");
        Expect(iron.Miners.Length == 5, "A 2048-slot ghost and a parameterless ghost cannot create phantom map markers");

        var second = rows.Single(r => r.Type == EVeinType.Iron && r.Group == 12);
        Expect(second.Total == 2 && second.Covered == 2 && second.PendingCovered == 0 && second.Uncovered == 0 &&
            second.Miners.Count(m => m.Built && m.Kind == DepositMinerKind.Small) == 2,
            "Each deposit receives only the miners that bind its own veins");
        var oil = rows.Single(r => r.Type == EVeinType.Oil);
        Expect(oil.Total == 1 && oil.Covered == 1 && oil.Miners.Length == 1 && oil.Miners[0].Kind == DepositMinerKind.Oil &&
            oil.Miners[0].Built && oil.Miners[0].BoundNodes == 1,
            "Oil wells use the same marker data with the oil-extractor kind");
        Expect(rows.Select(r => ((int)r.Type, r.Group)).SequenceEqual(rows.Select(r => ((int)r.Type, r.Group)).OrderBy(p => p)),
            "Rows with map data keep the native mineral and group order");

        var wide = new BatchPanelLayout(BatchPanelLayout.WideWidth, 16, 20);
        Expect(wide.ListWidth == 760 && wide.RightPaneWidth == 744 && wide.RightPaneHeight == 556 && wide.WindowHeight == 775 &&
            wide.RightPaneX + wide.RightPaneWidth == wide.InnerWidth,
            "Design width keeps all columns in a 760-wide table and a separated 744-wide right pane");
        var narrowed = new BatchPanelLayout(BatchPanelLayout.WidthForScreen(1600), 16, 20);
        Expect(narrowed.ListWidth == 760 && narrowed.RightPaneWidth == 718 && narrowed.WindowHeight == wide.WindowHeight,
            "A 1600-wide canvas narrows the right pane without changing list widths");
        Expect(BatchPanelLayout.WidthForScreen(1920) == 1570 && BatchPanelLayout.WidthForScreen(1280) == 808 &&
            BatchPanelLayout.WidthForScreen(0) == 1570 && BatchPanelLayout.HasRightPane(1246) && !BatchPanelLayout.HasRightPane(1245),
            "The window caps expanded width and falls back below the detail minimum");
        Expect(BatchPanelLayout.WidthForScreen(1600, 658) == 808 && BatchPanelLayout.WidthForScreen(1600, 659) == 1544,
            "A short canvas cannot expand a pane below its minimum plot-and-readout height");
        var compact = new BatchPanelLayout(BatchPanelLayout.StandardWidth, 16, 12);
        var giant = new BatchPanelLayout(BatchPanelLayout.GasWidth, 16, 12, isGas: true);
        Expect(compact.RightPaneWidth == 0 && compact.RightPaneHeight == 0 && compact.ListWidth == 760 &&
            giant.ListWidth == 870 && giant.RightPaneWidth == 0, "Collapsed and gas widths cannot acquire phantom detail panes");
        var shortWide = new BatchPanelLayout(BatchPanelLayout.WideWidth, 16, 4);
        Expect(shortWide.RightPaneHeight == 416 && shortWide.DepositViewportHeight == 96,
            "A short list keeps the minimum detail height but does not add extra rows");
        var tallWide = new BatchPanelLayout(BatchPanelLayout.WideWidth, 16, 32);
        Expect(tallWide.RightPaneHeight == 844 && tallWide.SummaryTop == tallWide.DepositTop + 794 + 8 &&
            tallWide.WindowHeight - BatchPanelLayout.Header - tallWide.DepositTop - tallWide.RightPaneHeight == 32,
            "The pane uses the unoccupied right half of the task-footer zone, retaining a 32-unit frame inset");
        Expect(BatchPanelLayout.FooterWidth == 760 && BatchPanelLayout.FooterStopX == 650 && BatchPanelLayout.FooterStatusWidth == 640,
            "Task status and stop button remain separated under the narrow solid table");
        CheckDepositMapPaneLayout();
        CheckDepositNodeMarkers();
        CheckDepositPreference();
    }

    private static void CheckDepositNodeMarkers()
    {
        Expect(DepositMapLayout.NodeDiscDiameter == 32f &&
            Math.Abs(DepositMapLayout.NodeRim - 2f) < 0.001f &&
            Math.Abs(DepositMapLayout.NodeVisualDiameter - 36f) < 0.001f &&
            Math.Abs(DepositMapLayout.NodeHitDiameter - 40f) < 0.001f &&
            Math.Abs(DepositMapLayout.NodeLegendDiameter - 14f) < 0.001f,
            "Approved 32px node discs derive a 2px rim, 36px outer body, 40px hit circle and 14px legend mark");
        foreach (var w in new[] { 420f, 608f, 744f })
        {
            var p = new DepositMapLayout(w, DepositMapLayout.MinPaneHeight);
            Expect(p.StatusWidth - DepositMapLayout.CountWidth - DepositMapLayout.NodeLegendDiameter - DepositMapLayout.NodeLegendGap >= 60,
                $"pane {w}: 14px state marks leave room for labels and counts");
        }
        using var module = ModuleDefinition.ReadModule(typeof(AutoMinerPlugin).Assembly.Location);
        var window = module.GetType("AutoMiner.NativePanel").NestedTypes.Single(t => t.Name == "Window");
        Expect(window.Fields.All(f => f.Name != "diamondSprite"),
            "Uncovered nodes no longer use a diamond sprite");
        var stateSprite = window.Methods.Single(m => m.Name == "StateSprite");
        var sprites = stateSprite.Body.Instructions.Select(i => i.Operand).OfType<FieldReference>()
            .Select(f => f.Name).Distinct().ToArray();
        Expect(sprites.Length == 2 && sprites.Contains("dotSprite") && sprites.Contains("ringSprite"),
            "Built and uncovered share the solid disc; pending only uses the hollow ring");
        Expect(window.NestedTypes.Any(t => t.Name == "MapPointHitFilter"),
            "Node hover uses a circular hit filter rather than square transparent corners");
    }

    private static void CheckDepositPreference()
    {
        var directory = Path.Combine(Path.GetTempPath(), "autominer-details-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "details.txt");
            var initial = new DepositDetailPreference(path);
            Expect(!initial.Expanded && !File.Exists(path), "First use is collapsed and does not create a file");
            initial.SetExpanded(true);
            Expect(initial.Expanded && File.ReadAllText(path) == "expanded" && new DepositDetailPreference(path).Expanded,
                "An explicit expand survives a new preference instance");
            initial.SetExpanded(false);
            Expect(!initial.Expanded && File.ReadAllText(path) == "collapsed" && !new DepositDetailPreference(path).Expanded &&
                Directory.GetFiles(directory).Length == 1, "Collapsing replaces the value without stray temporary files");
            File.WriteAllText(path, new string('x', 100));
            Expect(!new DepositDetailPreference(path).Expanded && new FileInfo(path).Length == 100,
                "Malformed preference falls back to the compact panel without rewriting the file on read");
            var unavailable = Path.Combine(directory, "missing-parent", "details.txt");
            var inMemory = new DepositDetailPreference(unavailable);
            inMemory.SetExpanded(true);
            Expect(inMemory.Expanded && !File.Exists(unavailable), "A write failure preserves the user's choice for the current session");
        }
        finally { Directory.Delete(directory, true); }
    }

    private static void CheckDepositMapPaneLayout()
    {
        var extents = new (float X0, float X1, float Y0, float Y1)[]
        {
            (-13.5f, 12.2f, -14.8f, 29.4f), // machine icons plus offset contours
            (-120f, 120f, -2f, 2f), (-1.5f, 1.5f, -90f, 90f),
            (0f, 0f, 0f, 0f), (-500f, 500f, -500f, 500f),
        };
        foreach (var w in new[] { 420f, 448f, 559f, 560f, 608f, 718f, 744f })
        foreach (var h in new[] { DepositMapLayout.MinPaneHeight, 556f, 844f })
        {
            var p = new DepositMapLayout(w, h);
            var tag = $"pane {w}x{h}: ";
            var countX = DepositMapLayout.HeaderCountLeft(w);
            Expect(DepositMapLayout.HeaderTitleRight(w, true) + DepositMapLayout.HeaderTextGap == countX &&
                DepositMapLayout.HeaderTitleRight(w, false) == w - DepositMapLayout.Side &&
                countX + DepositMapLayout.HeaderCountWidth + DepositMapLayout.Side == w,
                tag + "title and count leave an explicit gap, while the empty title uses the full header");
            Expect(p.PlotWidth >= 300 && p.PlotHeight >= 150 &&
                (p.Stacked ? p.ReadoutX == DepositMapLayout.Side && p.ReadoutTop >= p.LegendY + 18 :
                    p.ReadoutX == DepositMapLayout.Side + p.PlotWidth + DepositMapLayout.Gap), tag + "separate the plot and readout");
            Expect(p.ReadoutX + p.ReadoutWidth + DepositMapLayout.Side == w &&
                p.HintY + DepositMapLayout.HintHeight <= h - 8 && p.RateY + DepositMapLayout.RowHeight <= h - 8,
                tag + "right and bottom insets remain inside the pane");
            Expect(p.StatusWidth - DepositMapLayout.CountWidth - DepositMapLayout.NodeLegendDiameter - DepositMapLayout.NodeLegendGap >= 60 &&
                (p.Stacked ? p.StatusX(0) + p.StatusWidth < p.StatusX(1) && p.StatusX(1) + p.StatusWidth < p.StatusX(2) :
                    p.StatusY(0) + DepositMapLayout.RowHeight <= p.StatusY(1) && p.StatusY(1) + DepositMapLayout.RowHeight <= p.StatusY(2)),
                tag + "the three coverage counts are separate from labels and neighbouring states");
            Expect(p.ReadoutNoteY >= p.StatusY(2) + DepositMapLayout.RowHeight && p.BuiltY >= p.ReadoutNoteY + 22 &&
                p.PendingY >= p.BuiltY + DepositMapLayout.RowHeight, tag + "binding note and miner rows do not collide");
            Expect(DepositMapLayout.CompactMinerWidth - 3 * DepositMapLayout.SlotPitch > 70 &&
                (!p.Stacked || p.ReadoutWidth - DepositMapLayout.CompactMinerWidth - 16 >= 160), tag + "three nonzero miner types leave a separate output column");
            foreach (var shape in extents)
            {
                var fit = DepositMapLayout.Fit(shape.X0, shape.X1, shape.Y0, shape.Y1, p.PlotWidth, p.PlotHeight);
                Expect(fit.Scale > 0 && fit.Scale <= DepositMapLayout.MaxScale, tag + "one positive metric scale for both axes");
                var (left, bottom) = fit.Project(shape.X0, shape.Y0);
                var (right, top) = fit.Project(shape.X1, shape.Y1);
                const float r = DepositMapLayout.LargestBadgeRadius;
                Expect(left >= r && top >= r && right + r < p.PlotWidth - DepositMapLayout.NorthLeftFromRight &&
                    bottom + r < p.PlotHeight - DepositMapLayout.RulerHeight,
                    tag + "both extremes fit while avoiding labels and keeping the largest miner badge inside");
                var barWidth = DepositMapLayout.NiceBarMeters(fit.Scale) * fit.Scale;
                Expect(barWidth >= 33.99f && barWidth + 75f < p.PlotWidth && DepositMapLayout.NiceGridStep(fit.Scale) * fit.Scale >= 37.99f,
                    tag + "scale bar and quiet grid remain readable without fake fixed zoom");
            }
        }
    }
}
