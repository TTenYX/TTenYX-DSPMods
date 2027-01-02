using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace AutoMiner.SelfTest
{
    public sealed partial class SelfTestPlugin
    {
        // Reproduces the short-bridge planning case from the player report: two
        // planned cover nodes sit 23 m apart (just beyond Tesla's 22.5 m link),
        // so ChainRoutine must insert a middle node. The first old candidate was
        // only 1.85 m from the other cover node and passed planning because the
        // clearance was 0.87 m; commit then rejected it as PowerTooClose.
        // Try patches around already-built towers (known usable ground) so no
        // private planet terrain assumptions are baked into the fixture.
        private void CheckPowerShortBridge(PlanetFactory factory, Player player)
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var workType = ResolveType("AutoMiner.PowerWork");
            var graphType = ResolveType("AutoMiner.Planning.GridTopology");
            var nodeType = graphType.GetNestedType("Node", F);
            var nodeCtor = nodeType.GetConstructor(F, null, new[]
            {
                typeof(UnityEngine.Vector3), typeof(UnityEngine.Vector3), typeof(float), typeof(float),
                typeof(int), typeof(bool), typeof(bool)
            }, null) ?? throw new MissingMethodException(nodeType.FullName, ".ctor");
            var resultType = workType.GetNestedType("ChainResult", F);
            var radius = factory.planet.realRadius + 0.2f;
            const float chord = 23f;
            var halfAngle = Mathf.Asin(chord / (2f * radius)) * Mathf.Rad2Deg;
            var anchors = new List<UnityEngine.Vector3>();
            var ps = factory.powerSystem;
            for (var i = 1; i < ps.nodeCursor && i < ps.nodePool.Length; ++i)
            {
                ref var node = ref ps.nodePool[i];
                if (node.id != i || node.entityId <= 0 || node.entityId >= factory.entityCursor) continue;
                var pos = factory.entityPool[node.entityId].pos;
                if (pos.sqrMagnitude > 1f) anchors.Add(pos.normalized * radius);
            }
            if (anchors.Count == 0)
            {
                Record("power short bridge spacing", false, "no existing tower to anchor the fixture");
                return;
            }
            var attempts = 0;
            var last = "";
            try
            {
                foreach (var anchor in anchors)
                {
                    var up = anchor.normalized;
                    var tangent1 = UnityEngine.Vector3.Cross(up, UnityEngine.Vector3.up);
                    if (tangent1.sqrMagnitude < 1e-6f) tangent1 = UnityEngine.Vector3.right;
                    tangent1.Normalize();
                    var tangent2 = UnityEngine.Vector3.Cross(up, tangent1).normalized;
                    for (var k = 0; k < 8; ++k)
                    {
                        var turn = 2f * Mathf.PI * k / 8f;
                        var offset = (tangent1 * Mathf.Cos(turn) + tangent2 * Mathf.Sin(turn)).normalized;
                        var centerDir = (up + offset * (15f / radius)).normalized;
                        var side = UnityEngine.Vector3.Cross(centerDir, offset);
                        if (side.sqrMagnitude < 1e-6f) continue;
                        side.Normalize();
                        var dirA = Quaternion.AngleAxis(-halfAngle, side) * centerDir;
                        var dirB = Quaternion.AngleAxis(halfAngle, side) * centerDir;
                        var posA = dirA * radius;
                        var posB = dirB * radius;
                        var result = Activator.CreateInstance(resultType, true);
                        var work = Activator.CreateInstance(workType, F, null, new object[]
                        {
                            player, factory.planet, 2201, false, new HashSet<int>(), (Func<bool>)(() => true)
                        }, null);
                        ++attempts;
                        try
                        {
                            var graph = Activator.CreateInstance(graphType, F, null, new object[] { 22.5f }, null);
                            var add = graphType.GetMethod("Add", F);
                            add.Invoke(graph, new[] { nodeCtor.Invoke(new object[] { posA, posA, 10.5f, 22.5f, 0, false, false }) });
                            add.Invoke(graph, new[] { nodeCtor.Invoke(new object[] { posB, posB, 10.5f, 22.5f, 0, false, false }) });
                            SetLiveField(work, "nodes", graph);
                            var routine = (IEnumerable)workType.GetMethod("ChainRoutine", F).Invoke(work, new object[] { 0, 1, result });
                            foreach (var _ in routine) { }
                            var success = (bool)resultType.GetField("Success", F).GetValue(result);
                            var count = (int)LiveProp(graph, "Count");
                            var connected = (bool)LiveCall(graph, "Find", 0).Equals(LiveCall(graph, "Find", 1));
                            var siteCount = ((ICollection)LiveField(work, "sites")).Count;
                            var itemProp = graphType.GetProperty("Item", F) ?? throw new MissingMemberException(graphType.FullName, "Item");
                            UnityEngine.Vector3 NodePos(int index) =>
                                (UnityEngine.Vector3)LiveField(itemProp.GetValue(graph, new object[] { index }), "S");
                            var a = NodePos(0);
                            var b = NodePos(1);
                            var bridge = count > 2 ? NodePos(2) : b;
                            var ab = UnityEngine.Vector3.Distance(a, b);
                            var ac = UnityEngine.Vector3.Distance(a, bridge);
                            var bc = UnityEngine.Vector3.Distance(b, bridge);
                            last = $"attempts={attempts} success={success} nodes={count} sites={siteCount} connected={connected} " +
                                $"ab={ab:F2} ac={ac:F2} bc={bc:F2} anchor={k}";
                            if (success && count == 3 && siteCount == 1 && connected &&
                                ab > 22.5f && ac <= 22.5f && bc <= 22.5f && ac >= 3.6f && bc >= 3.6f)
                            {
                                Record("power short bridge spacing", true, last);
                                return;
                            }
                        }
                        finally
                        {
                            try { workType.GetMethod("Dispose", F).Invoke(work, null); } catch { }
                        }
                    }
                }
                Record("power short bridge spacing", false, last.Length == 0 ? "no candidate patch" : last);
            }
            catch (Exception error)
            {
                Record("power short bridge spacing", false, error.GetType().Name + ": " + error.Message);
            }
        }
    }
}
