using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using BlueprintPlus.Decoration;

namespace BlueprintTweaks.FactoryUndo
{
    [HarmonyPatch]
    public static class BuildTool_Dismantle_Patch
    {
        private static readonly HashSet<int> collectedIds = new HashSet<int>();

        private static List<int> FindConnectedBeltIds(BuildTool_Dismantle tool, int objectId)
        {
            List<int> linkedIds = new List<int>(4);
            var prefab = tool.GetPrefabDesc(objectId);
            if (prefab == null || !prefab.isBelt)
            {
                return linkedIds;
            }

            for (int port = 0; port < 4; port++)
            {
                tool.factory.ReadObjectConn(objectId, port, out _, out int linkedId, out _);
                if (linkedId > 0)
                {
                    linkedIds.Add(linkedId);
                }
            }

            return linkedIds;
        }

        [HarmonyPatch(typeof(BuildTool_Dismantle), nameof(BuildTool_Dismantle.DismantleAction))]
        [HarmonyPrefix]
        public static void OnDismantle(BuildTool_Dismantle __instance)
        {
            if (UndoManager.IgnoreAllEvents.Value)
            {
                return;
            }

            List<int> results = DetermineDismantle(__instance).ToList();
            List<DecorationVegetationSnapshot> vegetation = DecorationDismantleSupport.CapturePendingSnapshots(__instance);
            if (results.Count == 0 && vegetation.Count == 0)
            {
                return;
            }

            BlueprintData blueprint = BlueprintData.CreateNew();
            Vector3 position = Vector3.zero;
            bool buildingUndo = false;
            if (results.Count > 0)
            {
                int originalCount = results.Count;
                for (int i = 0; i < originalCount; i++)
                {
                    List<int> linkedIds = FindConnectedBeltIds(__instance, results[i]);
                    foreach (int linkedId in linkedIds)
                    {
                        if (!results.Contains(linkedId))
                        {
                            results.Add(linkedId);
                        }
                    }
                }

                BlueprintData generated = UndoUtils.GenerateBlueprint(results, out position);
                buildingUndo = generated != null && generated.buildings != null &&
                    generated.buildings.Length > 0 && !position.Equals(Vector3.zero);
                if (buildingUndo)
                {
                    blueprint = generated;
                }
                else if (vegetation.Count == 0)
                {
                    return;
                }
                else
                {
                    // Buildings are not undoable in this call; still record the
                    // vegetation in its own UndoDismantle without stale building ids.
                    results.Clear();
                }
            }

            PlayerUndo data = UndoManager.GetCurrentPlayerData();
            if (data == null) return;
            UndoDismantle action = new UndoDismantle(data, results, blueprint,
                buildingUndo ? new[] { position } : new[] { Vector3.zero }, 0f, vegetation);
            data.AddUndoItem(action);
            // The native DismantleAction deletes these very ids right after
            // this prefix. AddUndoItem registers the action as a dismantle
            // listener, so without detaching it the first NotifyDismantled
            // would erase trackedIds before Undo can use them. This action
            // owns its frozen ids and must not react to its own batch (or to
            // later unrelated dismantles).
            data.notifyBuildListeners.Remove(action);
            data.notifyDismantleListeners.Remove(action);
        }

        private static HashSet<int> GetCollectedIds()
        {
            return collectedIds;
        }

        private static void ClearCollectedIds()
        {
            collectedIds.Clear();
        }

        private static void AddQuerySelection(BuildTool_Dismantle tool)
        {
            if (tool.dismantleQueryObjectIds.Count <= 0)
            {
                return;
            }

            if (GameMain.localPlanet == null)
            {
                return;
            }

            foreach (int objectId in tool.dismantleQueryObjectIds)
            {
                collectedIds.Add(objectId);
            }
        }

        private static bool CaptureDismantleTarget(PlayerAction_Build build, int objectId)
        {
            collectedIds.Add(objectId);
            return false;
        }

        [HarmonyPatch(typeof(BuildTool_Dismantle), nameof(BuildTool_Dismantle.DismantleAction))]
        [HarmonyReversePatch]
        public static HashSet<int> DetermineDismantle(BuildTool_Dismantle tool)
        {
            // HarmonyX locates a reverse-patch transpiler as the local function whose
            // compiler-generated name starts with "<DetermineDismantle>".
            IEnumerable<CodeInstruction> RewriteInstructions(IEnumerable<CodeInstruction> instructions)
            {
                CodeMatch[] queryBranch =
                {
                    new CodeMatch(OpCodes.Ldarg_0),
                    new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(BuildTool_Dismantle), nameof(BuildTool_Dismantle.cursorType))),
                    new CodeMatch(instruction => instruction.Branches(out Label? _)),
                    new CodeMatch(OpCodes.Ldarg_0),
                    new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(BuildTool_Dismantle), nameof(BuildTool_Dismantle.dismantleQueryObjectIds)))
                };

                CodeMatcher matcher = new CodeMatcher(instructions)
                    .Start()
                    .InsertAndAdvance(Transpilers.EmitDelegate<Action>(ClearCollectedIds));

                matcher
                    .Start()
                    .MatchForward(false, queryBranch)
                    .Repeat(match =>
                    {
                        match.Advance(4)
                            .InsertAndAdvance(new CodeInstruction(OpCodes.Pop))
                            .InsertAndAdvance(Transpilers.EmitDelegate<Func<HashSet<int>>>(GetCollectedIds))
                            .InsertAndAdvance(new CodeInstruction(OpCodes.Ret))
                            .InsertAndAdvance(new CodeInstruction(OpCodes.Ldarg_0));
                    });

                matcher
                    .Start()
                    .MatchForward(false, new CodeMatch(OpCodes.Call, AccessTools.Method(typeof(BuildTool_Dismantle), nameof(BuildTool_Dismantle.DismantleQueryConfirm))))
                    .Repeat(match =>
                    {
                        match.SetInstructionAndAdvance(Transpilers.EmitDelegate<Action<BuildTool_Dismantle>>(AddQuerySelection));
                    });

                matcher
                    .Start()
                    .MatchForward(false, new CodeMatch(OpCodes.Callvirt, AccessTools.Method(typeof(PlayerAction_Build), nameof(PlayerAction_Build.DoDismantleObject))))
                    .Repeat(match =>
                    {
                        match.SetInstructionAndAdvance(Transpilers.EmitDelegate<Func<PlayerAction_Build, int, bool>>(CaptureDismantleTarget));
                    });

                matcher
                    .Start()
                    .MatchForward(false,
                        new CodeMatch(OpCodes.Ldarg_0),
                        new CodeMatch(OpCodes.Call, AccessTools.PropertyGetter(typeof(BuildTool), nameof(BuildTool.buildPreviews))),
                        new CodeMatch(OpCodes.Callvirt, AccessTools.Method(typeof(List<BuildPreview>), nameof(List<BuildPreview>.Clear))))
                    .Advance(1)
                    .InsertAndAdvance(new CodeInstruction(OpCodes.Pop))
                    .RemoveInstructions(2)
                    .InsertAndAdvance(Transpilers.EmitDelegate<Func<HashSet<int>>>(GetCollectedIds))
                    .Advance(1);

                matcher
                    .MatchForward(false, new CodeMatch(OpCodes.Ret))
                    .Repeat(match =>
                    {
                        match.InsertAndAdvance(Transpilers.EmitDelegate<Func<HashSet<int>>>(GetCollectedIds))
                            .Advance(1);
                    });

                return matcher.InstructionEnumeration();
            }

            _ = RewriteInstructions(null);
            return new HashSet<int>();
        }
    }
}
