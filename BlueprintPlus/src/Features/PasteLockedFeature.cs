using BlueprintPlus.Core;
using BlueprintPlus.UI;
using HarmonyLib;

namespace BlueprintPlus.Features;

/// <summary>
/// Lets blueprint data carry recipes that the player has not unlocked yet.
/// The building exists but stays idle until the recipe unlocks. We compute
/// unlock state directly instead of adding fields to game component classes.
/// </summary>
[HarmonyPatch]
internal static class PasteLockedFeature
{
    private static bool Allowed()
    {
        return RuntimeState.WorldEditsAllowed && BlueprintPlus.Config.ModConfig.PasteLockedRecipes.Value;
    }

    [HarmonyPatch(typeof(AssemblerComponent), "InternalUpdate")]
    [HarmonyPrefix]
    private static bool GateAssembler(AssemblerComponent __instance)
    {
        if (!Allowed() || __instance.recipeId <= 0) return true;
        return GameMain.history != null && GameMain.history.RecipeUnlocked(__instance.recipeId);
    }

    [HarmonyPatch(typeof(LabComponent), "InternalUpdateAssemble")]
    [HarmonyPrefix]
    private static bool GateLab(LabComponent __instance)
    {
        if (!Allowed() || __instance.recipeId <= 0) return true;
        return GameMain.history != null && GameMain.history.RecipeUnlocked(__instance.recipeId);
    }

    [HarmonyPatch(typeof(UIAssemblerWindow), "_OnUpdate")]
    [HarmonyPostfix]
    private static void AssemblerWarning(UIAssemblerWindow __instance)
    {
        if (__instance.factory == null || __instance.assemblerId == 0) return;
        AssemblerComponent comp = __instance.factory.factorySystem.assemblerPool[__instance.assemblerId];
        if (comp.recipeId > 0 && !GameMain.history.RecipeUnlocked(comp.recipeId))
        {
            __instance.stateText.text = Loc.L("配方尚未解锁", "Recipe locked");
            __instance.stateText.color = __instance.workStoppedColor;
        }
    }

    // UILabWindow.factory is a PRIVATE field (UIAssemblerWindow.factory is public).
    // GameLibs' publicized reference lets this compile, but at runtime the game
    // assembly is not publicized -> read it through reflection (FieldAccessException
    // report 2026-12-19).
    private static readonly System.Reflection.FieldInfo LabFactoryField = AccessTools.Field(typeof(UILabWindow), "factory");

    [HarmonyPatch(typeof(UILabWindow), "_OnUpdate")]
    [HarmonyPostfix]
    private static void LabWarning(UILabWindow __instance)
    {
        PlanetFactory factory = LabFactoryField != null ? LabFactoryField.GetValue(__instance) as PlanetFactory : null;
        if (factory == null || __instance.labId == 0) return;
        LabComponent comp = factory.factorySystem.labPool[__instance.labId];
        if (comp.recipeId > 0 && !GameMain.history.RecipeUnlocked(comp.recipeId))
        {
            __instance.stateText.text = Loc.L("配方尚未解锁", "Recipe locked");
            __instance.stateText.color = __instance.workStoppedColor;
        }
    }
}
