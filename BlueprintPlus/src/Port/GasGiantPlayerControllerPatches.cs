using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using BlueprintPlus.Config;
// ReSharper disable InconsistentNaming

namespace BlueprintTweaks
{
    [HarmonyPatch]
    public static class PlayerControllerPatch
    {
        private static readonly FieldInfo GasItemsField =
            AccessTools.Field(typeof(PlanetData), nameof(PlanetData.gasItems));

        private static readonly MethodInfo CastDistanceMethod =
            AccessTools.Method(typeof(PlayerControllerPatch), nameof(GetBlueprintCastDistance));

        private static readonly MethodInfo ToolActiveSetter =
            AccessTools.PropertySetter(typeof(BuildTool), "active");

        public static float GetBlueprintCastDistance()
        {
            return GameCamera.instance.blueprintPoser.planetRadius * 2.4f;
        }

        private static bool IsGasGiant(PlanetData planet)
        {
            return planet != null && planet.gasItems != null && planet.gasItems.Length > 0;
        }

        private static bool GasGiantToolsAllowedOn(PlanetData planet)
        {
            if (!IsGasGiant(planet)) return true;
            return ModConfig.BlueprintOnGasGiants != null && ModConfig.BlueprintOnGasGiants.Value;
        }

        [HarmonyPatch(typeof(PlayerController), "OpenBlueprintCopyMode")]
        [HarmonyPatch(typeof(PlayerController), "OpenBlueprintPasteMode")]
        [HarmonyPrefix]
        public static bool BlockGasGiantOpenWhenDisabled(PlayerController __instance)
        {
            if (__instance == null || __instance.gameData == null) return true;
            PlanetData planet = __instance.gameData.localPlanet;
            if (!IsGasGiant(planet) || GasGiantToolsAllowedOn(planet)) return true;
            UIRealtimeTip.Popup("CantPasteThisInGasGiantWarn".Translate());
            return false;
        }

        [HarmonyPatch(typeof(BuildTool_BlueprintCopy), "DetermineActive")]
        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "DetermineActive")]
        [HarmonyPostfix]
        public static void CloseGasGiantToolWhenDisabled(BuildTool __instance)
        {
            if (__instance == null || !__instance.active || ToolActiveSetter == null) return;
            PlanetData planet = GameMain.data != null ? GameMain.data.localPlanet : null;
            if (IsGasGiant(planet) && !GasGiantToolsAllowedOn(planet))
                ToolActiveSetter.Invoke(__instance, new object[] { false });
        }

        [HarmonyPatch(typeof(PlayerController), "OpenBlueprintCopyMode")]
        [HarmonyPatch(typeof(PlayerController), "OpenBlueprintPasteMode")]
        [HarmonyPatch(typeof(BuildTool_BlueprintCopy), "DetermineActive")]
        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "CheckBuildConditionsPrestage")]
        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "DetermineActive")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> RemoveGasGiantBlocks(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            int firstLoad = FindGasItemsLoad(code, 0);
            int secondLoad = firstLoad < 0 ? -1 : FindGasItemsLoad(code, firstLoad + 1);

            if (firstLoad < 0 || secondLoad < 0)
            {
                throw new InvalidOperationException("Expected two gasItems reads in the patched method.");
            }

            StackFalse(code, secondLoad + 2);
            StackFalse(code, firstLoad + 1);
            return code;
        }

        [HarmonyPatch(typeof(BuildTool_BlueprintCopy), "UpdateRaycast")]
        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "UpdateRaycast")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> ChangeCastDistance(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);

            for (int i = 0; i < code.Count; i++)
            {
                CodeInstruction instruction = code[i];
                if (instruction.opcode != OpCodes.Ldc_R4 || !(instruction.operand is float)) continue;
                if ((float)instruction.operand != 800f) continue;

                instruction.opcode = OpCodes.Call;
                instruction.operand = CastDistanceMethod;
                return code;
            }

            throw new InvalidOperationException("Expected an 800f raycast distance literal in the patched method.");
        }

        [HarmonyPatch(typeof(PlayerController), "OpenBlueprintPasteMode")]
        [HarmonyPrefix]
        public static bool CheckBpForGasGiants(PlayerController __instance, BlueprintData blueprint)
        {
            if (GameMain.history.blueprintLimit == 0)
            {
                return false;
            }

            BlueprintData data = blueprint ?? __instance.actionBuild.blueprintClipboard;
            if (BlueprintData.IsNullOrEmpty(data))
            {
                return false;
            }

            PlanetData planet = __instance.gameData.localPlanet;
            if (planet == null || planet.gasItems == null || planet.gasItems.Length == 0)
            {
                return true;
            }

            if (!GasGiantToolsAllowedOn(planet))
            {
                UIRealtimeTip.Popup("CantPasteThisInGasGiantWarn".Translate());
                return false;
            }

            foreach (BlueprintBuilding building in data.buildings)
            {
                ItemProto item = LDB.items.Select(building.itemId);
                if (item.BuildInGas) continue;

                UIRealtimeTip.Popup("CantPasteThisInGasGiantWarn".Translate());
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(PlayerController), "OpenBlueprintCopyMode")]
        [HarmonyPatch(typeof(PlayerController), "OpenBlueprintPasteMode")]
        [HarmonyPostfix]
        public static void OnBPOpenOnGasGiants(PlayerController __instance)
        {
            GameCamera.instance.blueprintPoser.planetRadius = __instance.gameData.localPlanet.realRadius;
        }

        private static int FindGasItemsLoad(List<CodeInstruction> code, int startIndex)
        {
            for (int i = startIndex; i < code.Count; i++)
            {
                if (code[i].opcode == OpCodes.Ldfld && Equals(code[i].operand, GasItemsField))
                {
                    return i;
                }
            }

            return -1;
        }

        private static void StackFalse(List<CodeInstruction> code, int index)
        {
            code.Insert(index, new CodeInstruction(OpCodes.Pop));
            code.Insert(index + 1, new CodeInstruction(OpCodes.Ldc_I4_0));
        }
    }
}
