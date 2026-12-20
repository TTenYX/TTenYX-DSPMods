using System.Collections.Generic;
using UnityEngine;

namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// A dismantle is the mirror image of a blueprint paste: undo rebuilds the
    /// saved blueprint, redo removes the rebuilt objects again.
    /// </summary>
    public class UndoDismantle : UndoBlueprint
    {
        public UndoDismantle(PlayerUndo undoData, IEnumerable<int> objectIds, BlueprintData blueprint, Vector3[] dotsSnapped, float yaw)
            : base(undoData, objectIds, blueprint, dotsSnapped, yaw)
        {
        }

        public override bool Undo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            return RebuildFromBlueprint(actionBuild);
        }

        public override bool Redo(PlanetFactory factory, PlayerAction_Build actionBuild)
        {
            return EraseTrackedObjects(factory);
        }
    }
}
