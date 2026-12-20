using HarmonyLib;

namespace BlueprintTweaks.FactoryUndo
{
    [HarmonyPatch]
    public static class PlayerActionBuild_Patch
    {
        [HarmonyPatch(typeof(PlayerAction_Build), nameof(PlayerAction_Build.NotifyBuilt))]
        [HarmonyPostfix]
        public static void OnNotifyBuilt(int preObjId, int postObjId)
        {
            // Instant-build mods convert the paste prebuilds before the undo
            // entry has been recorded (and added to the listener lists below).
            // Keep the mapping so the paste postfix can store entity ids.
            InstantBuildMap.Record(preObjId, postObjId);

            foreach (PlayerUndo data in UndoManager.undos.Values)
            {
                foreach (IUndoAction action in data.notifyBuildListeners)
                {
                    action.NotifyBuild(preObjId, postObjId);
                }

                for (int i = 0; i < data.notifyBuildListeners.Count;)
                {
                    IUndoAction action = data.notifyBuildListeners[i];
                    if (action.HasAnyPrebuilds())
                    {
                        i++;
                        continue;
                    }

                    data.notifyBuildListeners.RemoveAt(i);
                    data.notifyDismantleListeners.Add(action);
                }
            }
        }

        [HarmonyPatch(typeof(PlayerAction_Build), nameof(PlayerAction_Build.NotifyDismantled))]
        [HarmonyPostfix]
        public static void OnNotifyDismantled(int objId)
        {
            if (UndoManager.IgnoreAllEvents.Value)
            {
                return;
            }

            foreach (PlayerUndo data in UndoManager.undos.Values)
            {
                foreach (IUndoAction action in data.notifyDismantleListeners)
                {
                    action.NotifyDismantled(objId);
                }

                data.notifyDismantleListeners.RemoveAll(entry => entry.IsEmpty());
            }
        }
    }
}
