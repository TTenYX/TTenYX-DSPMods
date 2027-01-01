using System;
using System.Collections.Generic;
using BlueprintPlus.Config;
using UnityEngine;

namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// Undo/redo history of one player. Performed actions move between two
    /// bounded stacks. While an action still waits for its prebuilds to settle
    /// it is also tracked in the two notification lists.
    /// </summary>
    public class PlayerUndo
    {
        public readonly ushort playerId;

        public FixedSizeStack<IUndoAction> undoStack;
        public FixedSizeStack<IUndoAction> redoStack;

        public List<IUndoAction> notifyBuildListeners = new List<IUndoAction>();
        public List<IUndoAction> notifyDismantleListeners = new List<IUndoAction>();

        public PlayerUndo(ushort playerId)
        {
            this.playerId = playerId;

            int capacity = Math.Max(5, Math.Min(200, BlueprintTweaksPlugin.undoMaxHistory.Value));
            undoStack = new FixedSizeStack<IUndoAction>(capacity);
            redoStack = new FixedSizeStack<IUndoAction>(capacity);
        }

        internal void ResetUndo(bool notify = true)
        {
            undoStack.Clear();
            redoStack.Clear();
            notifyBuildListeners.Clear();
            notifyDismantleListeners.Clear();

            if (notify && BlueprintTweaksPlugin.showUndoClearedMessage.Value)
            {
                UIRealtimeTip.Popup("UndoClearedMessage".Translate(), false);
                VFAudio.Create("cancel-0", null, Vector3.zero, true, 4);
            }
        }

        internal void SyncCapacity(int capacity)
        {
            int target = Math.Max(5, Math.Min(200, capacity));
            if (undoStack != null && redoStack != null &&
                undoStack.Size == target && redoStack.Size == target)
                return;

            var dropped = new List<IUndoAction>();
            FixedSizeStack<IUndoAction> newUndo = RebuildStack(undoStack, target, dropped);
            FixedSizeStack<IUndoAction> newRedo = RebuildStack(redoStack, target, dropped);
            undoStack = newUndo;
            redoStack = newRedo;

            foreach (IUndoAction action in dropped)
            {
                if (!undoStack.Contains(action) && !redoStack.Contains(action))
                    StopWatching(action);
            }
        }

        private static FixedSizeStack<IUndoAction> RebuildStack(
            FixedSizeStack<IUndoAction> source, int capacity, List<IUndoAction> dropped)
        {
            var result = new FixedSizeStack<IUndoAction>(capacity);
            if (source == null) return result;

            // Index 0 is the most recently pushed item; keep the newest entries.
            int keep = Math.Min(source.Count, capacity);
            for (int i = keep - 1; i >= 0; i--)
                result.Push(source[i]);
            for (int i = keep; i < source.Count; i++)
                dropped.Add(source[i]);
            return result;
        }

        internal void AddUndoItem(IUndoAction action)
        {
            SyncCapacity(BlueprintTweaksPlugin.undoMaxHistory.Value);
            if (!ModConfig.FactoryUndo.Value) return;

            undoStack.Push(action);
            notifyBuildListeners.Add(action);
            notifyDismantleListeners.Add(action);

            // A fresh edit makes the redo branch unreachable: stop watching
            // its actions before throwing the branch away.
            while (redoStack.Count > 0)
                StopWatching(redoStack.Pop());
        }

        internal bool TryUndo(PlanetFactory factory, out string message, out bool sound)
        {
            return MoveAcrossStacks(undoStack, redoStack, false, factory, out message, out sound);
        }

        internal bool TryRedo(PlanetFactory factory, out string message, out bool sound)
        {
            return MoveAcrossStacks(redoStack, undoStack, true, factory, out message, out sound);
        }

        private void StopWatching(IUndoAction action)
        {
            notifyBuildListeners.Remove(action);
            notifyDismantleListeners.Remove(action);
        }

        private bool MoveAcrossStacks(
            FixedSizeStack<IUndoAction> source,
            FixedSizeStack<IUndoAction> destination,
            bool isRedo,
            PlanetFactory factory,
            out string message,
            out bool sound)
        {
            message = string.Empty;
            sound = false;

            if (source.Count == 0)
            {
                message = isRedo ? "RedoHistoryEmptyMessage" : "UndoHistoryEmptyMessage";
                sound = true;
                return true;
            }

            if (factory == null || GameMain.localPlanet?.factory == null || GameMain.mainPlayer?.controller == null)
                return false;

            PlayerAction_Build actionBuild = GameMain.mainPlayer.controller.actionBuild;
            IUndoAction action = source.Pop();
            bool applied;

            try
            {
                applied = isRedo ? action.Redo(factory, actionBuild) : action.Undo(factory, actionBuild);
            }
            catch (Exception exception)
            {
                BlueprintTweaksPlugin.logger.LogWarning(
                    $"{(isRedo ? "Redo" : "Undo")} failed, the entry was discarded: {exception}");
                applied = false;
            }

            if (applied)
            {
                message = isRedo ? "RedoSuccessText" : "UndoSuccessText";
                destination.Push(action);
            }
            else
            {
                message = isRedo ? "RedoFailureText" : "UndoFailureText";
                sound = true;
                StopWatching(action);
            }

            return true;
        }
    }
}
