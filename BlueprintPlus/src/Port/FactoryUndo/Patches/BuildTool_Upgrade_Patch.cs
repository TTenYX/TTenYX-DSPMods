using System.Collections.Generic;
using HarmonyLib;

namespace BlueprintTweaks.FactoryUndo
{
    [HarmonyPatch]
    public static class BuildTool_Upgrade_Patch
    {
        internal static HashSet<int> upgradeIds = new HashSet<int>();
        internal static List<UpgradeData> upgradeList = new List<UpgradeData>();
        internal static bool RecordUpgrades;

        [HarmonyPatch(typeof(BuildTool_Upgrade), nameof(BuildTool_Upgrade.UpgradeAction))]
        [HarmonyPrefix]
        public static void OnUpgradePre(BuildTool_Upgrade __instance)
        {
            if (UndoManager.IgnoreAllEvents.Value)
            {
                return;
            }

            upgradeIds.Clear();
            upgradeList.Clear();
            RecordUpgrades = true;
        }

        [HarmonyPatch(typeof(BuildTool_Upgrade), nameof(BuildTool_Upgrade.UpgradeAction))]
        [HarmonyPostfix]
        public static void OnUpgradePost(BuildTool_Upgrade __instance)
        {
            if (UndoManager.IgnoreAllEvents.Value)
            {
                return;
            }

            RecordUpgrades = false;
            if (upgradeList.Count == 0)
            {
                return;
            }

            PlayerUndo data = UndoManager.GetCurrentPlayerData();
            data.AddUndoItem(new UndoUpgrade(data, upgradeList));
        }

        [HarmonyPatch(typeof(PlayerAction_Build), nameof(PlayerAction_Build.DoUpgradeObject))]
        [HarmonyPrefix]
        public static void OnDoUpgragePre(PlayerAction_Build __instance, int objId, int grade, int upgrade)
        {
            if (UndoManager.IgnoreAllEvents.Value)
            {
                return;
            }

            if (!RecordUpgrades || objId == 0)
            {
                return;
            }

            if (upgradeIds.Contains(objId))
            {
                return;
            }

            upgradeIds.Add(objId);

            ItemProto currentProto = __instance.noneTool.GetItemProto(objId);
            if (currentProto == null || !currentProto.canUpgrade)
            {
                return;
            }

            ItemProto upgradedProto = SelectUpgradeProto(currentProto, grade, upgrade);
            upgradeList.Add(new UpgradeData(objId, currentProto.Grade, upgradedProto.Grade));
        }

        private static ItemProto SelectUpgradeProto(ItemProto currentProto, int grade, int upgrade)
        {
            if (grade > 0)
            {
                return currentProto.GetGradeItem(grade);
            }

            if (upgrade != 0)
            {
                return currentProto.GetUpgradeItem(upgrade);
            }

            return currentProto;
        }

        [HarmonyPatch(typeof(PlayerAction_Build), nameof(PlayerAction_Build.DoUpgradeObject))]
        [HarmonyPostfix]
        public static void OnDoUpgragePost(PlayerAction_Build __instance, int objId, bool __result)
        {
            if (__result)
            {
                return;
            }

            upgradeList.RemoveAll(entry => entry.objId == objId);
        }
    }
}
