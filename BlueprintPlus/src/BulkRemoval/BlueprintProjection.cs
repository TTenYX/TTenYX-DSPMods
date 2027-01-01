using System;
using System.Collections.Generic;

namespace BlueprintPlus.BulkRemoval
{
    /// <summary>
    /// Projects a dismantle blueprint onto the subset of buildings that were
    /// REALLY deleted (partial success must never recreate objects that are
    /// still in the world).
    ///
    /// Capture order contract: the undo blueprint is generated from the same
    /// ordered id list that the executor walks, and BlueprintData.buildings[k]
    /// is the blueprint of orderedIds[k] (the copy tool fills its selection
    /// from that list in insertion order without removals). The executor
    /// verifies the count before trusting the mapping and refuses the building
    /// undo payload if it does not hold.
    /// </summary>
    public static class BlueprintProjection
    {
        public static bool TryProject(BlueprintData blueprint, IReadOnlyList<int> captureOrder, ICollection<int> deletedIds,
            out BlueprintData projected, out int keptCount, out string error)
        {
            projected = null;
            keptCount = 0;
            error = null;

            if (blueprint == null) { error = "blueprint is null"; return false; }
            if (captureOrder == null) { error = "capture order is null"; return false; }
            if (blueprint.buildings == null) { error = "blueprint.buildings is null"; return false; }
            if (blueprint.buildings.Length != captureOrder.Count)
            {
                error = "capture order count " + captureOrder.Count + " != blueprint buildings " + blueprint.buildings.Length;
                return false;
            }
            if (blueprint.areas == null || blueprint.areas.Length == 0)
            {
                error = "blueprint has no areas";
                return false;
            }

            var deleted = new HashSet<int>();
            if (deletedIds != null) foreach (int id in deletedIds) deleted.Add(id);

            BlueprintData copy;
            try
            {
                copy = blueprint.Clone();
            }
            catch (Exception e)
            {
                error = "blueprint clone failed: " + e.Message;
                return false;
            }
            if (copy == null || copy.buildings == null || copy.buildings.Length != captureOrder.Count)
            {
                error = "blueprint clone is invalid or changed size";
                return false;
            }

            var keptBuildings = new List<BlueprintBuilding>(copy.buildings.Length);
            var keptSet = new HashSet<BlueprintBuilding>();
            for (int i = 0; i < captureOrder.Count; i++)
            {
                if (!deleted.Contains(captureOrder[i])) continue;
                BlueprintBuilding building = copy.buildings[i];
                if (building == null) continue;
                keptBuildings.Add(building);
                keptSet.Add(building);
            }

            // Drop connections to buildings that were not deleted. They stay
            // in the world; the paste path resolves remaining neighbours from
            // geometry/slots. The alternative (keeping the entry) would
            // recreate an object that was never removed.
            for (int i = 0; i < keptBuildings.Count; i++)
            {
                BlueprintBuilding building = keptBuildings[i];
                building.index = i;
                if (building.outputObj != null && !keptSet.Contains(building.outputObj)) building.outputObj = null;
                if (building.inputObj != null && !keptSet.Contains(building.inputObj)) building.inputObj = null;
            }
            for (int i = 0; i < copy.buildings.Length; i++)
            {
                BlueprintBuilding building = copy.buildings[i];
                if (building != null && !keptSet.Contains(building)) building.index = -1;
            }

            copy.buildings = keptBuildings.ToArray();
            projected = copy;
            keptCount = keptBuildings.Count;
            return true;
        }
    }
}
