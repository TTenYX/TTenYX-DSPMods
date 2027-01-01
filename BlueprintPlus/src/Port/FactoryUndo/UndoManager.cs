using System.Collections.Generic;

namespace BlueprintTweaks.FactoryUndo
{
    /// <summary>
    /// Keeps the undo histories of the local players and exposes the two
    /// history entry points bound to the hotkeys. Single-player builds only
    /// ever have user 1, so the registry simply holds that one history.
    /// </summary>
    public static class UndoManager
    {
        private const ushort LocalUserId = 1;

        public static Dictionary<ushort, PlayerUndo> undos = new Dictionary<ushort, PlayerUndo>();
        public static ToggleSwitch IgnoreAllEvents = new ToggleSwitch();
        public static ToggleSwitch SuppressUI = new ToggleSwitch();

        public static void Init()
        {
            undos.Clear();
            undos[LocalUserId] = new PlayerUndo(LocalUserId);
        }

        /// <summary>
        /// Drops history when the game session ends or a new/loaded session
        /// begins. Unlike LeavePlanet's reset, the lifecycle path is silent.
        /// </summary>
        public static void ClearForSessionBoundary()
        {
            foreach (PlayerUndo history in undos.Values)
            {
                history.ResetUndo(notify: false);
            }
        }

        public static ushort GetLocalUserId()
        {
            return LocalUserId;
        }

        public static PlayerUndo GetPlayerData(int playerId)
        {
            return undos[(ushort)playerId];
        }

        public static PlayerUndo GetCurrentPlayerData()
        {
            PlayerUndo current = GetPlayerData(LocalUserId);
            current?.SyncCapacity(BlueprintTweaksPlugin.undoMaxHistory.Value);
            return current;
        }

        public static void TryUndo()
        {
            RunHistoryStep(false);
        }

        public static void TryRedo()
        {
            RunHistoryStep(true);
        }

        private static void RunHistoryStep(bool redo)
        {
            PlanetFactory factory = GameMain.localPlanet?.factory;
            if (factory == null) return;

            PlayerUndo history = GetCurrentPlayerData();
            string message;
            bool sound;
            bool handled;

            if (redo)
                handled = history.TryRedo(factory, out message, out sound);
            else
                handled = history.TryUndo(factory, out message, out sound);

            if (handled)
                UIRealtimeTip.Popup(message.Translate(), sound);
        }
    }
}
