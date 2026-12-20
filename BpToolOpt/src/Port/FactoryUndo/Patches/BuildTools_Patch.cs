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
            if (UndoManager.IgnoreAllEvents.Value)
            {
                return;
            }

            List<int> objectIds = new List<int>(__instance.bpCursor);
            PlanetFactory factory = __instance.factory;
            for (int i = 0; i < __instance.bpCursor; i++)
            {
                int objId = __instance.bpPool[i].objId;
                if (objId < 0 && factory != null && factory.prebuildPool != null &&
                    -objId < factory.prebuildPool.Length && factory.prebuildPool[-objId].id != -objId)
                {
                    // The prebuild is already gone, e.g. an instant-build mod turned
                    // it into an entity during CreatePrebuilds: track the entity.
                    objId = InstantBuildMap.Resolve(objId);
                }
                objectIds.Add(objId);
            }
            InstantBuildMap.Clear();

            Vector3[] dots = new Vector3[__instance.dotsCursor];
            Array.Copy(__instance.dotsSnapped, dots, __instance.dotsCursor);

            PlayerUndo data = UndoManager.GetCurrentPlayerData();
            UndoBlueprint undo = new UndoBlueprint(data, objectIds, __instance.blueprint, dots, __instance.yaw);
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
