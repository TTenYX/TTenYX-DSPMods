using System;
using System.Collections.Generic;
using System.Linq;
using AutoMiner;
using AutoMiner.Planning;
using Mono.Cecil;
using UnityEngine;

internal static partial class Program
{
    private static void CheckNebulaMultiplayer()
    {
        // --- Single-player remains the default and never touches Nebula helpers.
        Expect(!NebulaPlacement.Active && NebulaPlacement.MayStart(), "No Nebula dependency in single player");
        Expect(!NebulaPlacement.Waiting && !NebulaPlacement.Halted, "Nebula request queue starts idle");
        Expect(NebulaPlacement.PowerBatchSize == 16 && NebulaPlacement.TimeoutSeconds == 15f, "Multiplayer batch and replay timeout constants");
        Expect(!NebulaPlacement.FoundationHooksInstalled() && FoundationWork.Available == FoundationWork.FlattenAvailable,
            "Foundation keeps the single-player path and requires Nebula's terrain/soil patches in multiplayer");

        // --- Compatibility policy helpers: saved setting vs session opt-in.
        Expect(NebulaCompat.Effective(false, false, true) && !NebulaCompat.Effective(false, true, false) &&
            NebulaCompat.Effective(true, true, true) && !NebulaCompat.Effective(true, false, true),
            "Unverified settings follow the saved value in single player and the session opt-in in multiplayer");
        Expect(NebulaCompat.Allowed(false, false) && NebulaCompat.Allowed(true, true) && !NebulaCompat.Allowed(true, false),
            "Unverified actions are allowed in single player and only after opt-in in multiplayer");
        foreach (var key in new[]
                 {
                     NebulaCompat.ReplaceExisting, NebulaCompat.PlanetReplace, NebulaCompat.ReuseLarge,
                     NebulaCompat.RestoreBuried, NebulaCompat.MinerSpeed, NebulaCompat.AutoSupply,
                     NebulaCompat.AllowOutside, NebulaCompat.DensePanel, NebulaCompat.Oil, NebulaCompat.Collectors
                 })
            Expect(NebulaCompat.Allowed(key), "No single-player blocking for " + key);

        // --- Which miner rules take the safe Nebula path vs the opt-in legacy path.
        var safeSingle = new PlacementRules(4, allowOutsideRange: false, replaceExistingMiners: false,
            denseSmallMiners: true, restoreBuried: false, reuseLarge: false);
        Expect(OreWork.MultiplayerSafe(true, false, safeSingle, false), "Default multiplayer single placement uses the Nebula path");
        Expect(OreWork.MultiplayerSafe(true, false, PlacementRules.ForPlanet(false, false), true), "Default multiplayer planet batch uses the Nebula path");
        Expect(!OreWork.MultiplayerSafe(false, false, safeSingle, false), "Single player never takes the Nebula path");
        Expect(!OreWork.MultiplayerSafe(true, true, safeSingle, false), "Dense panel is opt-in and takes the legacy path");
        Expect(!OreWork.MultiplayerSafe(true, false, new PlacementRules(4, true, false, false, false, false, false), false),
            "Opt-in planet-wide single placement takes the legacy path");
        Expect(!OreWork.MultiplayerSafe(true, false, new PlacementRules(4, false, true, false, false, false, false), false),
            "Opt-in single replacement takes the legacy path");
        Expect(!OreWork.MultiplayerSafe(true, false, new PlacementRules(4, false, false, false, false, true, false), false),
            "Opt-in buried-vein restoration takes the legacy path");
        Expect(!OreWork.MultiplayerSafe(true, false, new PlacementRules(4, false, false, false, false, false, true), false),
            "Opt-in pair reuse takes the legacy path");
        Expect(!OreWork.MultiplayerSafe(true, false, PlacementRules.ForPlanet(true, false), true),
            "Opt-in batch replacement takes the legacy path");
        Expect(!OreWork.MultiplayerSafe(true, false, PlacementRules.ForPlanet(false, true), true),
            "Opt-in batch pair reuse takes the legacy path");
        Expect(PlacementRules.ForPlanet(false, false).AllowDistantRemoval == false, "Default batch rules do not allow distant removal");

        // --- Power batching is capped by both the batch size and personal stock.
        Expect(PowerWork.PowerAffordableCount(10, 4) == 4 && PowerWork.PowerAffordableCount(3, 10) == 3 &&
            PowerWork.PowerAffordableCount(5, 0) == 0 && PowerWork.PowerAffordableCount(5, -2) == 0 &&
            PowerWork.PowerAffordableCount(0, 5) == 0, "Power nodes are limited to affordable personal stock");
        Expect(NebulaPlacement.PowerBatchSize <= 16, "Power batches stay small enough for one replay");

        // --- Only a request that actually reached Nebula halts the queue.
        Expect(NebulaPlacement.HaltsOnOutcome(true, BatchResult.Interrupted), "Server interruption halts the queue");
        Expect(!NebulaPlacement.HaltsOnOutcome(false, BatchResult.Interrupted), "Pre-submission interruption is skipped");
        Expect(!NebulaPlacement.HaltsOnOutcome(true, BatchResult.Blocked) &&
            !NebulaPlacement.HaltsOnOutcome(true, BatchResult.Existing) &&
            !NebulaPlacement.HaltsOnOutcome(true, BatchResult.Placed), "Only Interrupted halts a submitted job");

        // --- Authorship: outgoing client calls never confirm their own request.
        Expect(!NebulaPlacement.Authored(false, -1, 7, false), "Outgoing client calls do not confirm requests");
        Expect(!NebulaPlacement.Authored(true, 8, 7, false), "Another player cannot advance the batch");
        Expect(!NebulaPlacement.Authored(true, 8, 7, true), "Hosting cannot confirm another player's request");
        Expect(NebulaPlacement.Authored(true, 7, 7, false) && NebulaPlacement.Authored(false, -1, 7, true),
            "Recognize client replay and synchronous local host placement");

        // --- Preview copies and replay matching (miners).
        foreach (var proto in new[] { WorldOps.Small, WorldOps.Large })
        {
            var item = Record<ItemProto>();
            item.ID = proto;
            var offset = WorldOps.MineralParameterOffset(proto);
            var data = new PrebuildData
            {
                protoId = (short)proto, modelIndex = 73, filterId = 1001,
                pos = new Vector3(0, 200, 0), rot = Quaternion.identity
            };
            data.InitParametersArray(offset + 2);
            data.parameters[offset] = 11;
            data.parameters[offset + 1] = 12;
            var other = data;
            other.pos = new Vector3(5, 200, 0);
            var request = new NebulaPlacement.Request
            {
                Factory = Record<PlanetFactory>(), Item = proto, Expected = new[] { data, other }, SentAt = 10f
            };
            var previews = request.Expected.Select(site => NebulaPlacement.Preview(item, site)).ToArray();
            Expect(previews[0].parameters.Length == offset + 2 && previews[0].parameters[offset] == 11 &&
                !ReferenceEquals(previews[0].parameters, data.parameters), "Native previews own a copy of the complete binding list");
            request.Factory.prebuildCursor = 3;
            request.Factory.prebuildPool = new PrebuildData[3];
            for (var i = 0; i < 2; ++i)
            {
                previews[i].objId = -(i + 1);
                ref var ghost = ref request.Factory.prebuildPool[i + 1];
                ghost = request.Expected[i];
                ghost.id = i + 1;
                ghost.parameters = (int[])ghost.parameters.Clone();
            }
            Expect(request.Matches(previews), "A complete native replay matches");
            Expect(!request.Matches(previews[..1]), "A partial replay cannot advance even the last deposit");
            ref var last = ref request.Factory.prebuildPool[2];
            last.parameters[offset] = 42;
            Expect(!request.Matches(previews), "Wrong vein in last prebuild");
            last.parameters[offset] = 11;
            last.itemRequired = 1;
            Expect(!request.Matches(previews), "Unfunded prebuild");
            last.itemRequired = 0;
            last.modelIndex++;
            Expect(!request.Matches(previews), "Wrong model in reused prebuild slot");
            last.modelIndex--;
            last.filterId++;
            Expect(!request.Matches(previews), "The created miner must retain its resource filter");
            last.filterId--;
            last.rot = new Quaternion(0, 0, 1, 0);
            Expect(!request.Matches(previews), "The replay must preserve orientation");
            last.rot = Quaternion.identity;
            previews[1].objId = -1;
            Expect(!request.Matches(previews), "One ghost cannot stand for two placements");
            Expect(!request.Expired(24.9f) && request.Expired(25f), "Replay timeout is measured from submission");
        }

        // --- Power towers use the same preview/replay matching contract.
        {
            var item = Record<ItemProto>();
            item.ID = PowerWork.Tesla;
            var data = new PrebuildData
            {
                protoId = (short)PowerWork.Tesla, modelIndex = 73, filterId = 0,
                pos = new Vector3(0, 200, 0), rot = Quaternion.identity
            };
            data.InitParametersArray(0);
            var request = new NebulaPlacement.Request
            {
                Factory = Record<PlanetFactory>(), Item = PowerWork.Tesla, Power = true, Batch = true,
                Expected = new[] { data }, SentAt = 1f
            };
            var preview = NebulaPlacement.Preview(item, data);
            Expect(preview.item?.ID == PowerWork.Tesla && preview.lpos == data.pos && preview.paramCount == 0,
                "Power preview preserves the tower item and position");
            request.Factory.prebuildCursor = 2;
            request.Factory.prebuildPool = new PrebuildData[2];
            preview.objId = -1;
            request.Factory.prebuildPool[1] = data;
            request.Factory.prebuildPool[1].id = 1;
            Expect(request.Matches(new[] { preview }), "A native power-tower replay matches");
            request.Factory.prebuildPool[1].protoId = (short)PowerWork.Substation;
            Expect(!request.Matches(new[] { preview }), "The wrong power tower type is rejected");
        }

        // --- One request in flight, stock drift, timeout and reconnect rules.
        var queue = new NebulaPlacement.RequestQueue();
        var session = new object();
        NebulaPlacement.Request Next() => new() { Session = session, Stock = 5, Expected = new PrebuildData[2] };
        var first = Next();
        Expect(!queue.Begin(first) && queue.ChangeSession(session), "Reject dispatch before entering the session");
        Expect(queue.Begin(first) && !queue.Begin(Next()), "Only one batch can be in flight");
        Expect(!queue.Confirm(Next(), 3, 2) && queue.Pending == first, "A different request cannot release the queue");
        Expect(queue.Confirm(first, 3, 2) && first.Outcome == BatchResult.Placed, "Only a matching paid replay records success");
        Expect(!queue.Begin(first) && !queue.Confirm(first, 3, 2), "A completed request cannot be sent or confirmed twice");
        var second = Next();
        Expect(queue.Begin(second) && !queue.Confirm(second, 4, 2), "Stock drift cannot confirm a request");
        Expect(!queue.Confirm(second, 3, 15), "A late replay cannot confirm a request");
        queue.Stop();
        Expect(second.Outcome == BatchResult.Interrupted && queue.Halted && !queue.Begin(Next()), "Timeout stops retries");
        Expect(!queue.ChangeSession(session) && !queue.Begin(Next()), "The same session stays halted");
        var stale = Next();
        session = new object();
        var next = Next();
        Expect(queue.ChangeSession(session) && !queue.Begin(stale) && queue.Begin(next), "Reconnect allows only fresh plans");
        Expect(queue.ChangeSession(null) && queue.Pending == null && next.Outcome == BatchResult.Interrupted,
            "Disconnect interrupts the batch rather than resuming it in single player");

        // --- IL wiring: no linked Nebula assembly, no local credit/debit bypass.
        using var module = ModuleDefinition.ReadModule(typeof(NebulaPlacement).Assembly.Location);
        Expect(!module.AssemblyReferences.Any(a => a.Name.StartsWith("Nebula")), "No linked Nebula assembly");
        var placement = module.GetType("AutoMiner.NebulaPlacement");
        var placementMethods = placement.Methods.Where(m => m.HasBody).ToList();
        var placementCalls = placementMethods.SelectMany(m => m.Body.Instructions).Select(i => i.Operand).OfType<MethodReference>().ToList();
        Expect(placementCalls.Count(m => m.Name == "CreatePrebuilds" && m.DeclaringType.Name == "BuildTool_Click") == 1 &&
            !placementCalls.Any(m => m.Name.StartsWith("SendPacket") || m.Name.StartsWith("AddPrebuild") ||
                m.Name is "ApplyReplacement" or "SpawnPrebuild" or "BuildFinally" or "DoDismantleObject" or
                    "TakeOne" or "TakeTailItems" or "TakeItem" or "UseHandItems" or "TopUp" or "TryAddItemToPackage" or "SetSandCount"),
            "Submit only via the native click tool, with no manual debit, refund, storage or world mutation");
        Expect(placementMethods.Any(m => m.Name == "Observe") && placementMethods.Any(m => m.Name == "Tick") &&
            placementMethods.Any(m => m.Name == "SubmitMiner") && placementMethods.Any(m => m.Name == "SubmitPower"),
            "Nebula placement exposes the expected observe/tick/submit wiring");

        // --- Foundation goes through original reform-tool state, never direct-only flatten.
        var foundation = module.GetType("AutoMiner.FoundationWork");
        var foundationCalls = foundation.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Select(i => i.Operand).OfType<MethodReference>().ToList();
        var foundationFields = foundation.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Select(i => i.Operand).OfType<FieldReference>().ToList();
        Expect(foundation.Methods.Any(m => m.Name == "TryLayMultiplayer") &&
            foundation.NestedTypes.Any(t => t.Name == "ReformToolState") &&
            foundationCalls.Any(m => m.Name == "SetSandCount") &&
            foundationFields.Any(f => f.DeclaringType.Name == "BuildTool_Reform" && f.Name == "drawing") &&
            foundationFields.Any(f => f.DeclaringType.Name == "BuildTool_Reform" && f.Name == "castGroundPos") &&
            foundationFields.Any(f => f.DeclaringType.Name == "BuildTool_Reform" && f.Name == "cursorIndices") &&
            foundationFields.Any(f => f.DeclaringType.Name == "BuildTool_Reform" && f.Name == "reformCenterPoint") &&
            !foundationCalls.Any(m => m.Name == "DoFlattenExecute"),
            "Multiplayer foundation fills native BuildTool_Reform state instead of bypassing it");

        // --- Queue/batch/power wiring reaches the new confirmation/observation points.
        var plugin = module.GetType("AutoMiner.AutoMinerPlugin");
        var pluginCalls = plugin.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Select(i => i.Operand).OfType<MethodReference>().Select(m => m.Name).ToList();
        Expect(plugin.Methods.Any(m => m.Name == "ConfirmNebulaFeature") && plugin.Methods.Any(m => m.Name == "HandleNebulaSessionChange") &&
            plugin.Methods.Any(m => m.Name == "ToggleAutoSupply") && pluginCalls.Contains("Tick") &&
            pluginCalls.Contains("HaltMiningQueue"), "Plugin wires Nebula tick/confirmation/halt");
        var dialogStrings = plugin.Methods.Where(m => m.Name == "ConfirmNebulaFeature").SelectMany(m => m.Body.Instructions)
            .Select(i => i.Operand).OfType<string>().ToList();
        Expect(dialogStrings.Any(s => s.Contains("功能可能与联机功能兼容性未验证，请谨慎使用")) &&
            dialogStrings.Contains("仍然启用"), "Compatibility confirmation uses the requested wording and button");
        var queueType = module.GetType("AutoMiner.AutoMinerPlugin");
        var queueStrings = queueType.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Select(i => i.Operand).OfType<string>().ToList();
        Expect(queueStrings.Any(s => s.Contains("等待服务器确认本簇")) &&
            queueStrings.Any(s => s.Contains("联机回播未确认，矿机队列已停止")),
            "Queue exposes the waiting-for-server and halt states");
        var power = module.GetType("AutoMiner.PowerWork");
        IEnumerable<TypeDefinition> WithNested(TypeDefinition t) => new[] { t }.Concat(t.NestedTypes.SelectMany(WithNested));
        var powerCalls = WithNested(power).SelectMany(t => t.Methods)
            .Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Select(i => i.Operand).OfType<MethodReference>().Select(m => m.Name).ToList();
        Expect(power.Methods.Any(m => m.Name == "CommitRoutineMultiplayer") && powerCalls.Contains("SubmitPower") &&
            powerCalls.Contains("PowerAffordableCount"), "PowerWork submits batches through Nebula and caps by personal stock");
        Expect(powerCalls.Contains("TryLay"), "PowerWork uses the shared multiplayer-aware foundation path");
        var panelCalls = WithNested(module.GetType("AutoMiner.NativePanel")).SelectMany(t => t.Methods)
            .Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Select(i => i.Operand).OfType<MethodReference>().Select(m => m.Name).ToList();
        Expect(panelCalls.Contains("ConfirmNebulaFeature") && panelCalls.Contains("ToggleAutoSupply") &&
            panelCalls.Contains("Enabled"), "Settings and the auto-supply switch route through the compatibility prompt");
    }
}
