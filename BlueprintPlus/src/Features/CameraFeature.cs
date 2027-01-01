using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using HarmonyLib;

namespace BlueprintPlus.Features;

/// <summary>
/// Implements BlueprintTweaks' optional third-person blueprint camera. The
/// vanilla blueprint camera index 4 is switched to the build camera index 1
/// while the feature is enabled and third-person mode is active. Vanilla
/// movement checks that depend on blueprintMode stay enabled only in god view.
/// </summary>
[HarmonyPatch]
internal static class CameraFeature
{
    private static bool _thirdPerson = true;

    internal static void Toggle()
    {
        if (!ModConfig.CameraToggle.Value || !RuntimeState.WorldEditsAllowed) return;
        _thirdPerson = !_thirdPerson;
    }

    private static bool Active => ModConfig.CameraToggle.Value && RuntimeState.WorldEditsAllowed;

    [HarmonyPatch(typeof(GameCamera), "Logic")]
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> CameraLogic(IEnumerable<CodeInstruction> instructions)
    {
        var matcher = new CodeMatcher(instructions)
            .MatchForward(true,
                new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(PlayerController), nameof(PlayerController.actionBuild))),
                new CodeMatch(OpCodes.Callvirt, AccessTools.Method(typeof(PlayerAction_Build), "get_blueprintMode")))
            .MatchForward(true,
                new CodeMatch(OpCodes.Ldarg_0),
                new CodeMatch(OpCodes.Ldfld),
                new CodeMatch(OpCodes.Ldc_I4_4));

        if (matcher.IsInvalid)
        {
            BlueprintPlusPlugin.Log.LogWarning("Camera camera-index hook did not match; vanilla blueprint camera kept.");
            return instructions;
        }

        matcher.SetInstructionAndAdvance(
            Transpilers.EmitDelegate<Func<int>>(() => Active ? (_thirdPerson ? 1 : 4) : 4));
        return matcher.InstructionEnumeration();
    }

    [HarmonyPatch(typeof(PlayerMove_Drift), "GameTick")]
    [HarmonyPatch(typeof(PlayerMove_Fly), "GameTick")]
    [HarmonyPatch(typeof(PlayerMove_Walk), "GameTick")]
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> MovementLogic(IEnumerable<CodeInstruction> instructions)
    {
        var list = new List<CodeInstruction>(instructions);
        for (int i = 0; i + 3 < list.Count; i++)
        {
            if (list[i].opcode != OpCodes.Ldfld || !(list[i].operand is System.Reflection.FieldInfo fld) ||
                fld.Name != nameof(PlayerController.actionBuild))
                continue;
            if (list[i + 1].opcode != OpCodes.Callvirt || !(list[i + 1].operand is System.Reflection.MethodInfo method) ||
                method.Name != "get_blueprintMode")
                continue;
            // Other installed mods can add a ModeReplace call between the property
            // getter and the != 0 comparison. Accept that optional call before the
            // boolean comparison instead of depending on an exact old IL layout.
            for (int j = i + 2; j <= i + 7 && j + 1 < list.Count; j++)
            {
                if (list[j].opcode != OpCodes.Ldc_I4_0 || list[j + 1].opcode != OpCodes.Cgt_Un) continue;
                list.Insert(j + 2, Transpilers.EmitDelegate<Func<bool, bool>>(isBlueprint =>
                    !Active ? isBlueprint : (isBlueprint && !_thirdPerson)));
                return list;
            }
        }

        BlueprintPlusPlugin.Log.LogWarning("Camera movement hook did not match; vanilla movement kept. instructions=" + list.Count);
        return instructions;
    }
}
