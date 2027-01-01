using UnityEngine;

namespace BlueprintPlus.NoDspCoreChecks
{
    public static class NcHooks
    {
        public static int ModMask;
        public static KeyCode DownKey = KeyCode.None;

        public static bool ModMaskPrefix(ref int __result)
        {
            __result = ModMask;
            return false;
        }

        public static bool KeyDownPrefix(KeyCode key, ref bool __result)
        {
            __result = key == DownKey;
            return false;
        }

        public static Vector3 GroundPos;
        public static bool GroundPrefix(out Vector3 pos, ref bool __result)
        {
            pos = GroundPos;
            __result = true;
            return false;
        }

        public static bool ShiftOnly;
        public static bool ShiftKeyPrefix(KeyCode key, ref bool __result)
        {
            if (!ShiftOnly) return true;
            if (key == KeyCode.LeftShift || key == KeyCode.RightShift)
            {
                __result = true;
                return false;
            }
            return true;
        }

        public static int RecipeOverride = -1;
        public static bool RecipeOverrideValue = true;
        public static bool RecipePrefix(int recipeId, ref bool __result)
        {
            if (RecipeOverride >= 0 && recipeId == RecipeOverride)
            {
                __result = RecipeOverrideValue;
                return false;
            }
            return true;
        }

        public static bool PlantDown;
        public static bool PlantHeld;
        public static KeyCode PlantMain = KeyCode.R;

        public static bool PlantDownPrefix(KeyCode key, ref bool __result)
        {
            __result = key == PlantMain && PlantDown;
            return false;
        }

        public static bool PlantHeldPrefix(KeyCode key, ref bool __result)
        {
            __result = key == PlantMain && PlantHeld;
            return false;
        }

        public static int PopupCount;
        public static void PopupPrefix()
        {
            PopupCount++;
        }
    }
}
