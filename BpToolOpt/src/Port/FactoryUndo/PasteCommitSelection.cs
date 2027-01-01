using System.Collections.Generic;

namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// Records which blueprint entries were actually committed by a paste.
    /// A forced paste may commit only its valid entries; undo captures exactly
    /// those entries, and redo must replay that subset rather than the full
    /// original blueprint.
    /// </summary>
    public static class PasteCommitSelection
    {
        public static bool[] Build(int entryCount, IEnumerable<int> committedEntries)
        {
            bool[] selected = entryCount > 0 ? new bool[entryCount] : new bool[0];
            if (committedEntries == null) return selected;
            foreach (int entry in committedEntries)
            {
                if (entry < 0 || entry >= selected.Length) continue;
                selected[entry] = true;
            }
            return selected;
        }

        public static int Count(bool[] selected)
        {
            if (selected == null) return 0;
            int count = 0;
            for (int i = 0; i < selected.Length; i++)
                if (selected[i]) count++;
            return count;
        }
    }
}
