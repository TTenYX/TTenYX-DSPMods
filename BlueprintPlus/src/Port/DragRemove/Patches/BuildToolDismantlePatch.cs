using HarmonyLib;

namespace BlueprintTweaks
{
    // cursorType 2 means the dismantle tool is only acting as a mode switch for
    // drag remove. The stock tool must not run in that state, and the selected
    // mode has to survive _OnClose(), which normally resets cursorType to 0.
    [HarmonyPatch]
    public static class BuildToolDismantlePatch
    {
        private const int DragRemoveCursorType = 2;

        [HarmonyPatch(typeof(BuildTool_Dismantle), "DetermineActive")]
        [HarmonyPrefix]
        public static bool CheckActive(BuildTool_Dismantle __instance, ref bool __result)
        {
            if (__instance.cursorType == DragRemoveCursorType)
            {
                __result = false;
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(BuildTool_Dismantle), "_OnClose")]
        [HarmonyPrefix]
        public static void OnCloseBefore(BuildTool_Dismantle __instance, ref int __state)
        {
            // Only the fact that drag remove was selected matters afterwards.
            __state = __instance.cursorType == DragRemoveCursorType ? 1 : 0;
        }

        [HarmonyPatch(typeof(BuildTool_Dismantle), "_OnClose")]
        [HarmonyPostfix]
        public static void OnCloseAfter(BuildTool_Dismantle __instance, int __state)
        {
            if (__state != 0)
            {
                __instance.cursorType = DragRemoveCursorType;
            }
        }
    }
}
