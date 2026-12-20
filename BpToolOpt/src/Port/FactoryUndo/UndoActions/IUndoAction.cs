namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// A reversible factory edit that can participate in build/dismantle tracking
    /// and be replayed through the undo and redo stacks.
    /// </summary>
    public interface IUndoAction
    {
        void NotifyBuild(int preObjId, int postObjId);
        void NotifyDismantled(int objId);
        bool Undo(PlanetFactory factory, PlayerAction_Build actionBuild);
        bool Redo(PlanetFactory factory, PlayerAction_Build actionBuild);
        bool HasAnyPrebuilds();
        bool IsEmpty();
    }
}
