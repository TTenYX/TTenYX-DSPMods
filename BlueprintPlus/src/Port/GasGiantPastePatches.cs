using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace BlueprintTweaks
{
    [HarmonyPatch]
    public static class BuildTool_BlueprintPastePatch
    {
        private static readonly FieldInfo CursorTargetField =
            AccessTools.Field(typeof(BuildTool_BlueprintPaste), nameof(BuildTool_BlueprintPaste.cursorTarget));

        private static readonly FieldInfo ConditionField =
            AccessTools.Field(typeof(BuildPreview), nameof(BuildPreview.condition));

        private static readonly MethodInfo PreviewPositionMethod =
            AccessTools.Method(typeof(BuildTool_BlueprintPastePatch), nameof(GetPreviewPosition));

        public static Vector3 GetPreviewPosition(BuildTool_BlueprintPaste tool, BuildPreview preview)
        {
            return preview.lpos.normalized * Mathf.Min(tool.planet.realRadius * 0.025f, 20f);
        }

        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "CheckBuildConditions")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);

            int anchor = FindCursorTargetLoad(code);
            if (anchor < 0)
            {
                throw new InvalidOperationException("Could not locate the cursorTarget address load.");
            }

            int previewLoad = FindPreviewVariableLoad(code, anchor + 1);
            if (previewLoad < 0)
            {
                throw new InvalidOperationException("Could not locate the preview condition assignment.");
            }

            int storeIndex = FindNextStoreLocal(code, anchor + 1);
            if (storeIndex < 0)
            {
                throw new InvalidOperationException("Could not locate the preview position store.");
            }

            object previewVariable = code[previewLoad].operand;
            code.RemoveRange(anchor + 1, storeIndex - anchor - 1);
            code.Insert(anchor + 1, new CodeInstruction(OpCodes.Ldloc_S, previewVariable));
            code.Insert(anchor + 2, new CodeInstruction(OpCodes.Call, PreviewPositionMethod));

            return code;
        }

        private static int FindCursorTargetLoad(List<CodeInstruction> code)
        {
            for (int i = code.Count - 2; i >= 0; i--)
            {
                if (code[i].opcode == OpCodes.Ldarg_0 &&
                    code[i + 1].opcode == OpCodes.Ldflda &&
                    Equals(code[i + 1].operand, CursorTargetField))
                {
                    return i;
                }
            }

            return -1;
        }

        private static int FindPreviewVariableLoad(List<CodeInstruction> code, int startIndex)
        {
            for (int i = startIndex; i + 2 < code.Count; i++)
            {
                if (code[i].opcode == OpCodes.Ldloc_S &&
                    code[i + 1].opcode == OpCodes.Ldc_I4_S &&
                    code[i + 2].opcode == OpCodes.Stfld &&
                    Equals(code[i + 2].operand, ConditionField))
                {
                    return i;
                }
            }

            return -1;
        }

        private static int FindNextStoreLocal(List<CodeInstruction> code, int startIndex)
        {
            for (int i = startIndex; i < code.Count; i++)
            {
                if (code[i].IsStloc())
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
