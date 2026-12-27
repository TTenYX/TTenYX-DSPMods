using System;
using System.Linq;
using AutoMiner;
using AutoMiner.Planning;
using Mono.Cecil;
using UnityEngine;

internal static partial class Program
{
    private static void CheckNebulaPlacement()
    {
        Expect(!NebulaPlacement.Active && NebulaPlacement.MayStart(), "No Nebula dependency in single player");
        var original = new PlacementRules(6, true, true, true, true, true, true);
        foreach (var batch in new[] { false, true })
        {
            var rules = original.ForMultiplayer(batch);
            Expect(!rules.ReplaceExistingMiners && !rules.AllowDistantRemoval && !rules.ReuseLarge && !rules.RestoreBuried,
                "Multiplayer cannot remove, restore or rearrange miners");
            Expect(rules.SmallMinimum == 6 && rules.AllowOutsideRange == batch && rules.DenseSmallMiners != batch,
                "Only the planet batch may place beyond mecha reach");
        }
        Expect(original.ReuseLarge && original.RestoreBuried && original.ReplaceExistingMiners, "Keep single-player preferences");
        Expect(!NebulaPlacement.Authored(false, -1, 7, false), "Outgoing client calls do not confirm requests");
        Expect(!NebulaPlacement.Authored(true, 8, 7, false), "Another player cannot advance the batch");
        Expect(!NebulaPlacement.Authored(true, 8, 7, true), "Hosting cannot confirm another player's request");
        Expect(NebulaPlacement.Authored(true, 7, 7, false) && NebulaPlacement.Authored(false, -1, 7, true),
            "Recognize client replay and synchronous local host placement");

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

        var queue = new NebulaPlacement.RequestQueue();
        var session = new object();
        NebulaPlacement.Request Next() => new() { Session = session, Stock = 5, Expected = new PrebuildData[2] };
        var first = Next();
        Expect(!queue.Begin(first) && queue.ChangeSession(session), "Reject dispatch before entering the session");
        Expect(queue.Begin(first) && !queue.Begin(Next()), "Only one cluster can be in flight");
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

        using var module = ModuleDefinition.ReadModule(typeof(NebulaPlacement).Assembly.Location);
        Expect(!module.AssemblyReferences.Any(a => a.Name.StartsWith("Nebula")), "No linked Nebula assembly");
        var methods = module.GetType("AutoMiner.NebulaPlacement").Methods.Where(m => m.HasBody);
        var calls = methods.SelectMany(m => m.Body.Instructions).Select(i => i.Operand).OfType<MethodReference>().ToList();
        Expect(calls.Count(m => m.Name == "CreatePrebuilds" && m.DeclaringType.Name == "BuildTool_Click") == 1 &&
            !calls.Any(m => m.Name.StartsWith("SendPacket") || m.Name.StartsWith("AddPrebuild") ||
                m.Name is "ApplyReplacement" or "SpawnPrebuild" or "BuildFinally" or "DoDismantleObject" or
                    "TakeOne" or "TakeTailItems" or "UseHandItems" or "TopUp" or "TryAddItemToPackage"),
            "Submit only via the native click tool, with no manual debit, refund or world mutation");
    }
}
