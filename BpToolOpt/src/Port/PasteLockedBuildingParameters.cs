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
                // Discard its return value and push true in its place instead.
                patched.Add(new CodeInstruction(OpCodes.Pop));
                patched.Add(new CodeInstruction(OpCodes.Ldc_I4_1));
            }

            return patched;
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
