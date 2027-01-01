using System.Collections.Generic;

namespace BlueprintTweaks.FactoryUndo
{
    public struct UpgradeData
    {
        public int objId;
        public int oldGrade;
        public int newGrade;

        public UpgradeData(int objId, int oldGrade, int newGrade)
        {
            this.objId = objId;
            this.oldGrade = oldGrade;
            this.newGrade = newGrade;
        }
    }

    /// <summary>
    /// Replays building grade changes. Undo moves each target back to its old
    /// grade and redo lifts it to the new grade; every target must succeed.
    /// </summary>
    public class UndoUpgrade : UndoAction
    {
        public List<UpgradeData> targets;

        public UndoUpgrade(PlayerUndo undoData, IEnumerable<UpgradeData> targets) : base(undoData)
        {
            this.targets = new List<UpgradeData>(targets);
        }

        public override void NotifyBuild(int preObjId, int postObjId)
        {
            // Upgrade results are tracked through NotifyDismantled, not build ids.
        }

        public override void NotifyDismantled(int objId)
        {
            targets.RemoveAll(target => target.objId == objId);
        }

        public override bool HasAnyPrebuilds()
        {
            return false;
        }

        public override bool IsEmpty()
        {
            return targets != null && targets.Count == 0;
        }

        public override bool Undo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            return ApplyGrade(actionBuild, true);
        }

        public override bool Redo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            return ApplyGrade(actionBuild, false);
        }

        private bool ApplyGrade(PlayerAction_Build actionBuild, bool toOldGrade)
        {
            bool allSucceeded = true;

            using (UndoManager.IgnoreAllEvents.On())
            {
                List<UpgradeData> list = targets;
                for (int i = 0; i < list.Count; i++)
                {
                    UpgradeData item = list[i];
                    int grade = toOldGrade ? item.oldGrade : item.newGrade;

                    if (actionBuild.DoUpgradeObject(item.objId, grade, 0, out int error))
                        continue;

                    allSucceeded = false;
                    if (error == 1)
                    {
                        BlueprintTweaksPlugin.logger.LogDebug(
                            $"Can't upgrade {item.objId} to {grade}, not enough items");
                    }
                }
            }

            return allSucceeded;
        }
    }
}
