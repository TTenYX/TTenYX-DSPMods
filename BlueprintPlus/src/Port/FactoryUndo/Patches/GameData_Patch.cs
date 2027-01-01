using HarmonyLib;

namespace BlueprintTweaks.FactoryUndo
{
    [HarmonyPatch]
    public static class GameData_Patch
    {
        [HarmonyPatch(typeof(GameData), nameof(GameData.LeavePlanet))]
        [HarmonyPostfix]
        public static void OnDoUpgragePost()
        {
            UndoManager.GetPlayerData(UndoManager.GetLocalUserId()).ResetUndo();
        }
    }

    [HarmonyPatch]
    public static class GameSessionUndo_Patch
    {
        [HarmonyPatch(typeof(GameMain), nameof(GameMain.Begin))]
        [HarmonyPostfix]
        public static void OnGameBegin()
        {
            UndoManager.ClearForSessionBoundary();
        }

        [HarmonyPatch(typeof(GameMain), "OnDestroy")]
        [HarmonyPrefix]
        public static void OnGameDestroy()
        {
            UndoManager.ClearForSessionBoundary();
        }
    }
}
