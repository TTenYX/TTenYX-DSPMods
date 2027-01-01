using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace BlueprintTweaks
{
    [HarmonyPatch]
    public static class BuildingParameters_Patch
    {
        [HarmonyPatch(typeof(BuildingParameters), "CanPasteToFactoryObject")]
        [HarmonyPatch(typeof(BuildingParameters), "PasteToFactoryObject")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> AllowPastingLockedRecipes(IEnumerable<CodeInstruction> instructions)
        {
            return ForceUnlockChecks(instructions);
        }

        [HarmonyPatch(typeof(BuildingParameters), "ApplyPrebuildParametersToEntity")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> AllowBuildingWithLockedRecipes(IEnumerable<CodeInstruction> instructions)
        {
            return ForceUnlockChecks(instructions);
        }

        private static IEnumerable<CodeInstruction> ForceUnlockChecks(IEnumerable<CodeInstruction> instructions)
        {
            var patched = new List<CodeInstruction>();

            foreach (CodeInstruction instruction in instructions)
            {
                patched.Add(instruction);

                if (!IsUnlockCheck(instruction))
                    continue;

                // The original call already consumed its receiver and arguments.
                // Preserve its unlock result when the setting is off; only allow
                // locked recipes when PasteLockedRecipes is enabled and allowed.
                patched.Add(new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(BuildingParameters_Patch), nameof(KeepOrAllowUnlock))));
            }

            return patched;
        }

        public static bool KeepOrAllowUnlock(bool unlocked)
        {
            return unlocked ||
                (BlueprintPlus.Core.RuntimeState.WorldEditsAllowed &&
                 BlueprintPlus.Config.ModConfig.PasteLockedRecipes != null &&
                 BlueprintPlus.Config.ModConfig.PasteLockedRecipes.Value);
        }

        private static bool IsUnlockCheck(CodeInstruction instruction)
        {
            if (instruction.opcode != OpCodes.Call && instruction.opcode != OpCodes.Callvirt)
                return false;

            MethodInfo method = instruction.operand as MethodInfo;
            if (method == null || method.DeclaringType == null)
                return false;

            if (method.DeclaringType != typeof(GameHistoryData) &&
                !method.DeclaringType.IsAssignableFrom(typeof(GameHistoryData)))
                return false;

            return method.Name == "RecipeUnlocked" || method.Name == "ItemUnlocked";
        }
    }
}
