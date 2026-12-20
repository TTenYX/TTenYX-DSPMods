namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// Shared base for concrete undo actions. Subclasses decide how their data is
    /// captured and replayed, while this type centralises listener bookkeeping.
    /// </summary>
    public abstract class UndoAction : IUndoAction
    {
        protected readonly PlayerUndo undoData;

        protected UndoAction(PlayerUndo undoData)
        {
            this.undoData = undoData;
        }

        public abstract void NotifyBuild(int preObjId, int postObjId);
        public abstract void NotifyDismantled(int objId);
        public abstract bool Undo(PlanetFactory factory, PlayerAction_Build actionBuild);
        public abstract bool Redo(PlanetFactory factory, PlayerAction_Build actionBuild);
        public abstract bool HasAnyPrebuilds();
        public abstract bool IsEmpty();

        /// <summary>Adds this action to both change-notification lists.</summary>
        protected void StartTrackingChanges()
        {
            if (!undoData.notifyBuildListeners.Contains(this))
                undoData.notifyBuildListeners.Add(this);
            if (!undoData.notifyDismantleListeners.Contains(this))
                undoData.notifyDismantleListeners.Add(this);
        }

        /// <summary>Stops receiving both build and dismantle notifications.</summary>
        protected void StopTrackingChanges()
        {
            undoData.notifyBuildListeners.Remove(this);
            undoData.notifyDismantleListeners.Remove(this);
        }

        /// <summary>Stops receiving build notifications while keeping dismantle tracking.</summary>
        protected void StopTrackingBuilds()
        {
            undoData.notifyBuildListeners.Remove(this);
        }
    }
}
