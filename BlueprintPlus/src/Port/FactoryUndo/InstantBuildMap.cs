using System.Collections.Generic;

namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// When a mod (instant-build sandbox helpers etc.) turns the prebuilds of a
    /// blueprint paste into real entities inside CreatePrebuilds, the previews
    /// still carry the negative prebuild ids. NotifyBuilt reports the mapping
    /// (-prebuildId -> entityId) while the undo entry does not exist yet, so it
    /// is collected here for the paste postfix to translate the recorded ids.
    /// </summary>
    internal static class InstantBuildMap
    {
        private static readonly Dictionary<int, int> BuiltEntities = new Dictionary<int, int>();

        internal static void Clear()
        {
            BuiltEntities.Clear();
        }

        internal static void Record(int preObjId, int postObjId)
        {
            if (preObjId < 0 && postObjId > 0)
                BuiltEntities[preObjId] = postObjId;
        }

        /// <summary>Resolves a recorded prebuild id to the entity built from it.</summary>
        internal static int Resolve(int prebuildObjId)
        {
            return BuiltEntities.TryGetValue(prebuildObjId, out int entityId) ? entityId : prebuildObjId;
        }
    }
}
