using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;
using BlueprintPlus.Config;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.Features;

/// <summary>
/// Vanilla blueprint paste buries veins only when the terrain cell reaches level 3
/// in tmpModLevel. The Space auto-foundation path builds a smaller, irregular set
/// of cells, so a vein inside a cell actually touched by the auto foundation can
/// land at level 1 or 2 and miss that threshold. Mark those vein cells for the
/// native vein loop only; terrain height has already been applied by the time this
/// helper runs.
/// </summary>
[HarmonyPatch(typeof(BuildTool_BlueprintPaste), "DetermineReforms")]
internal static class AutoFoundationVeinBuryPatch
{
    private static readonly FieldInfo ReformGridIdsField =
        AccessTools.Field(typeof(BuildTool_BlueprintPaste), "reformGridIds");
    private static readonly FieldInfo TmpModLevelField =
        AccessTools.Field(typeof(BuildTool_BlueprintPaste), "tmpModLevel");
    private static readonly FieldInfo ColliderObjectsField =
        AccessTools.Field(typeof(NearColliderLogic), "colliderObjs");
    private static readonly HashSet<int> PendingColliderIds = new HashSet<int>();
    private static bool _warned;

    internal static bool Installed { get; private set; }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var matcher = new CodeMatcher(instructions);
        try
        {
            FieldInfo buryVeins = AccessTools.Field(typeof(BuildTool_Reform), nameof(BuildTool_Reform.buryVeins));
            matcher.MatchForward(false, new CodeMatch(OpCodes.Ldfld, buryVeins));
            if (matcher.IsInvalid || matcher.Instruction == null)
            {
                WarnOnce("DetermineReforms burial load not found; Space auto-foundation keeps vanilla vein behaviour.");
                return instructions;
            }

            CodeInstruction loadReformTool = matcher.InstructionAt(-1);
            if (loadReformTool == null || (loadReformTool.opcode != OpCodes.Ldloc_0 &&
                loadReformTool.opcode != OpCodes.Ldloc_S && loadReformTool.opcode != OpCodes.Ldloc))
            {
                WarnOnce("DetermineReforms burial load has an unexpected receiver; Space auto-foundation keeps vanilla vein behaviour.");
                return instructions;
            }

            // Insert before the local load that pushes reformTool so the stack stays
            // balanced and the helper runs after terrain application but before the
            // native vein loop reads tmpModLevel and buryVeins.
            matcher.Advance(-1).Insert(
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(AutoFoundationVeinBuryPatch), nameof(EnsureMarked))));
            Installed = true;
            return matcher.InstructionEnumeration();
        }
        catch (Exception e)
        {
            WarnOnce("DetermineReforms transpiler failed; Space auto-foundation keeps vanilla vein behaviour: " + e.Message);
            return instructions;
        }
    }

    internal static void EnsureMarked(BuildTool_BlueprintPaste tool)
    {
        try
        {
            PendingColliderIds.Clear();
            if (tool == null) return;
            if (ModConfig.AutoFoundationBuryVeins == null || !ModConfig.AutoFoundationBuryVeins.Value) return;
            if ((tool.result & EBlueprintPasteResult.BuildingNeedReform) == 0) return;
            if ((tool.result & EBlueprintPasteResult.HasReform) != 0) return;

            PlayerAction_Build actionBuild = tool.player != null && tool.player.controller != null
                ? tool.player.controller.actionBuild
                : GameMain.mainPlayer?.controller?.actionBuild;
            BuildTool_Reform reformTool = actionBuild != null ? actionBuild.reformTool : null;
            if (reformTool == null || !reformTool.buryVeins) return;

            var gridIds = ReformGridIdsField != null ? ReformGridIdsField.GetValue(tool) as HashSet<int> : null;
            var modLevels = TmpModLevelField != null ? TmpModLevelField.GetValue(tool) as Dictionary<int, int> : null;
            PlanetData planet = tool.planet;
            PlanetFactory factory = tool.factory;
            if (gridIds == null || gridIds.Count == 0 || modLevels == null ||
                planet == null || planet.data == null || factory == null || factory.veinPool == null) return;

            int segment = tool.segment;
            int latitudeCount = PlanetGrid.DetermineLongitudeSegmentCount(0, segment) * 5 / 2;
            if (segment <= 0 || latitudeCount <= 0) return;
            Func<int, int> longitudeCount = lat => PlanetGrid.DetermineLongitudeSegmentCount(lat, segment);

            int marked = 0;
            int cursor = Math.Min(factory.veinCursor, factory.veinPool.Length);
            for (int id = 1; id < cursor; id++)
            {
                ref VeinData vein = ref factory.veinPool[id];
                if (vein.id != id) continue;
                int key = planet.data.QueryIndex(vein.pos);
                bool hasLevel = modLevels.TryGetValue(key, out int existing);
                if (hasLevel && existing >= 3)
                {
                    // Native will bury this one. Its old physics collider must
                    // be removed after the loop or the building preview keeps
                    // reporting a collision for the rest of this frame.
                    PendingColliderIds.Add(vein.colliderId);
                    continue;
                }
                // tmpModLevel is the native record of cells touched by this auto
                // foundation (including slope edges at level 1/2). Also cover a
                // vein in an actual foundation grid cell if the native dictionary
                // did not retain its key.
                if (!hasLevel && !AutoFoundationGridMap.IsUnderAnyGrid(vein.pos, gridIds, segment, latitudeCount, longitudeCount)) continue;
                modLevels[key] = 3;
                PendingColliderIds.Add(vein.colliderId);
                marked++;
            }
            if (marked > 0)
                BlueprintPlusPlugin.Log?.LogInfo("Auto foundation burial: marked " + marked + " vein cell(s) in actual foundation cells.");
        }
        catch (Exception e)
        {
            WarnOnce("Space auto-foundation vein marking failed; vanilla vein behaviour kept: " + e.Message);
        }
    }

    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "DetermineReforms")]
    [HarmonyPostfix]
    private static void AfterDetermineReforms(BuildTool_BlueprintPaste __instance, bool __result)
    {
        if (PendingColliderIds.Count == 0) return;
        try
        {
            if (!__result || __instance == null || __instance.planet == null ||
                __instance.planet.physics == null || __instance.planet.physics.nearColliderLogic == null)
                return;
            var colliderObjects = ColliderObjectsField != null
                ? ColliderObjectsField.GetValue(__instance.planet.physics.nearColliderLogic) as Dictionary<int, ColliderObject>
                : null;
            if (colliderObjects != null)
            {
                foreach (int colliderId in PendingColliderIds)
                {
                    if (!colliderObjects.TryGetValue(colliderId, out ColliderObject obj)) continue;
                    colliderObjects.Remove(colliderId);
                    if (obj != null && obj.collider != null) ColliderPool.PutCollider(obj.collider);
                }
                __instance.planet.physics.SetPlanetPhysicsColliderDirty();
            }
        }
        catch (Exception e)
        {
            WarnOnce("buried vein collider refresh failed; vanilla collision check kept: " + e.Message);
        }
        finally
        {
            PendingColliderIds.Clear();
        }
    }

    private static void WarnOnce(string message)
    {
        if (_warned) return;
        _warned = true;
        BlueprintPlusPlugin.Log?.LogWarning("[AutoFoundationBuryVeins] " + message);
    }
}
