using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static class NcInputAllowHook
    {
        public static bool Active;

        public static bool Pre(ref bool __result)
        {
            if (!Active) return true;
            __result = true;
            return false;
        }
    }

    public static class NcUndoCountHook
    {
        public static int Count;

        public static bool Prefix()
        {
            Count++;
            return false;
        }
    }

    public static class NcPopCountHook
    {
        public static int Count;

        public static bool Pre()
        {
            Count++;
            return false;
        }
    }

    public static class NcPlantInputHooks
    {
        public static bool Active;
        public static bool Down;
        public static bool Held;
        public static KeyCode Key = KeyCode.R;
        public static bool Shift;
        public static bool Ctrl;
        public static bool Alt;

        public static void ResetState()
        {
            Active = false;
            Down = false;
            Held = false;
            Key = KeyCode.R;
            Shift = false;
            Ctrl = false;
            Alt = false;
        }

        public static bool GetKeyDownPre(KeyCode key, ref bool __result)
        {
            if (!Active) return true;
            if (key == Key)
            {
                __result = Down;
                return false;
            }
            return true;
        }

        public static bool GetKeyPre(KeyCode key, ref bool __result)
        {
            if (!Active) return true;
            if (key == KeyCode.LeftShift || key == KeyCode.RightShift)
            {
                __result = Shift;
                return false;
            }
            if (key == KeyCode.LeftControl || key == KeyCode.RightControl)
            {
                __result = Ctrl;
                return false;
            }
            if (key == KeyCode.LeftAlt || key == KeyCode.RightAlt)
            {
                __result = Alt;
                return false;
            }
            if (key == Key)
            {
                __result = Held;
                return false;
            }
            return true;
        }
    }
}
