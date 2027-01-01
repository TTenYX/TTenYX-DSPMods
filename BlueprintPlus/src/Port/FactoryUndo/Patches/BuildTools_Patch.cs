using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace BlueprintTweaks.FactoryUndo
{
    [HarmonyPatch]
    public static class BuildTools_Patch
    {
        private static IEnumerable<int> ReadBuiltIds(BuildTool tool)
        {
            return tool.buildPreviews.Select(preview => preview.objId);
        }

        private static void RecordInserterBuild(BuildTool_Inserter tool)
        {
            if (UndoManager.IgnoreAllEvents.Value)
            {
                return;
            }

            IEnumerable<int> objectIds = ReadBuiltIds(tool);
            PlayerUndo data = UndoManager.GetCurrentPlayerData();
            data.AddUndoItem(new UndoBuild(data, objectIds));
        }

        [HarmonyPatch(typeof(BuildTool_Addon), nameof(BuildTool_Addon.CreatePrebuilds))]
        [HarmonyPostfix]
        public static void OnPathAddonBuilt(BuildTool_Addon __instance)
        {
            if (UndoManager.IgnoreAllEvents.Value)
            {
                return;
            }

            IEnumerable<int> objectIds = ReadBuiltIds(__instance);
            PlayerUndo data = UndoManager.GetCurrentPlayerData();
            data.AddUndoItem(new UndoAddon(data, objectIds));
        }

        [HarmonyPatch(typeof(BuildTool_Click), nameof(BuildTool_Click.CreatePrebuilds))]
        [HarmonyPostfix]
        public static void OnClickBuilt(BuildTool_Click __instance)
        {
            if (UndoManager.IgnoreAllEvents.Value)
            {
                return;
            }

            IEnumerable<int> objectIds = ReadBuiltIds(__instance);
            PlayerUndo data = UndoManager.GetCurrentPlayerData();
            data.AddUndoItem(new UndoBuild(data, objectIds));
        }

        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), nameof(BuildTool_BlueprintPaste.CreatePrebuilds))]
        [HarmonyPrefix]
        public static void BeforePasteCreatePrebuilds()
        {
            // Collect (-prebuildId -> entityId) reported while this paste creates
            // its prebuilds; instant-build mods may convert them in the same call.
            InstantBuildMap.Clear();
        }

        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), nameof(BuildTool_BlueprintPaste.CreatePrebuilds))]
        [HarmonyPostfix]
        public static void OnPaste(BuildTool_BlueprintPaste __instance)
        {
            // Decoration entries are planted after native CreatePrebuilds (so the
            // native foundation reform cannot delete them). Flush them before
            // reading the recorder, regardless of which postfix Harmony runs first
            // or whether undo/redo is suppressing new history entries.
            try { BlueprintPlus.Decoration.DecorationPatches.FlushPendingDecorations(__instance); }
            catch (Exception e) { BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("Decoration flush before paste undo capture failed: " + e.Message); }
            if (UndoManager.IgnoreAllEvents.Value)
            {
                return;
            }

            List<int> objectIds = new List<int>(__instance.bpCursor);
            List<int> committedEntries = new List<int>(__instance.bpCursor);
            PlanetFactory factory = __instance.factory;
            for (int i = 0; i < __instance.bpCursor; i++)
            {
                int objId = __instance.bpPool[i].objId;
                // Decoration placeholders keep objId == 0: they are not factory
                // objects and must never enter trackedIds. Their real
                // vegetation ids are captured from the paste recorder below.
                if (objId == 0) continue;
                if (objId < 0 && factory != null && factory.prebuildPool != null &&
                    -objId < factory.prebuildPool.Length && factory.prebuildPool[-objId].id != -objId)
                {
                    // The prebuild is already gone, e.g. an instant-build mod turned
                    // it into an entity during CreatePrebuilds: track the entity.
                    objId = InstantBuildMap.Resolve(objId);
                }
                objectIds.Add(objId);
                committedEntries.Add(i);
            }
            InstantBuildMap.Clear();

            Vector3[] dots = new Vector3[__instance.dotsCursor];
            Array.Copy(__instance.dotsSnapped, dots, __instance.dotsCursor);

            PlayerUndo data = UndoManager.GetCurrentPlayerData();
            System.Collections.Generic.IReadOnlyList<int> plantedDecorationIds = null;
            System.Collections.Generic.IReadOnlyList<int> plantedDecorationEntries = null;
            try
            {
                plantedDecorationIds = BlueprintPlus.Decoration.DecorationPasteRecorder.CapturedIds;
                plantedDecorationEntries = BlueprintPlus.Decoration.DecorationPasteRecorder.CapturedEntryIndices;
            }
            catch (System.Exception e)
            {
                BlueprintPlus.BlueprintPlusPlugin.Log.LogWarning("Could not read planted decoration ids for undo: " + e.Message);
            }
            if (plantedDecorationEntries != null) committedEntries.AddRange(plantedDecorationEntries);
            bool[] committedMask = PasteCommitSelection.Build(__instance.bpCursor, committedEntries);
            if (PasteCommitSelection.Count(committedMask) == 0)
            {
                // A rejected or disabled force-paste is a real no-op. Do not
                // push an empty action that would consume a later Undo press.
                BlueprintPlus.BlueprintPlusPlugin.Log.LogInfo("Paste committed nothing; no undo record added.");
                return;
            }
            UndoBlueprint undo = new UndoBlueprint(data, objectIds, __instance.blueprint, dots, __instance.yaw,
                plantedDecorationIds, committedMask);
            data.AddUndoItem(undo);
        }

        [HarmonyPatch(typeof(BuildTool_Inserter), nameof(BuildTool_Inserter.CreatePrebuilds))]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            CodeMatch[] tailSequence =
            {
                new CodeMatch(OpCodes.Ldarg_0),
                new CodeMatch(OpCodes.Call, AccessTools.PropertyGetter(typeof(BuildTool), nameof(BuildTool.buildPreviews))),
                new CodeMatch(OpCodes.Callvirt)
            };

            CodeMatcher matcher = new CodeMatcher(instructions)
                .End()
                .MatchBack(false, tailSequence)
                .Advance(1)
                .InsertAndAdvance(Transpilers.EmitDelegate<Action<BuildTool_Inserter>>(RecordInserterBuild))
                .InsertAndAdvance(new CodeInstruction(OpCodes.Ldarg_0));

            return matcher.InstructionEnumeration();
        }

        [HarmonyPatch(typeof(BuildTool_Path), nameof(BuildTool_Path.CreatePrebuilds))]
        [HarmonyPostfix]
        public static void OnClickBuildPath(BuildTool __instance)
        {
            if (UndoManager.IgnoreAllEvents.Value)
            {
                return;
            }

            IEnumerable<int> objectIds = ReadBuiltIds(__instance);
            PlayerUndo data = UndoManager.GetCurrentPlayerData();
            data.AddUndoItem(new UndoBuild(data, objectIds));
        }

        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), nameof(BuildTool_BlueprintPaste.RefreshBlueprintUI))]
        [HarmonyPrefix]
        public static bool OnPasteRefreshUI()
        {
            return !UndoManager.SuppressUI.Value;
        }
    }
}
