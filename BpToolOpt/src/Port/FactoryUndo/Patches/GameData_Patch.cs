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
}
