using HarmonyLib;
using UnityEngine;

namespace ItemExchanger;

[HarmonyPatch]
internal static class ReplicatorShopPatches
{
    [HarmonyPatch(typeof(UIReplicatorWindow), "_OnOpen")]
    [HarmonyPostfix]
    private static void OnOpen(UIReplicatorWindow __instance) => ReplicatorShopUi.Open(__instance);

    [HarmonyPatch(typeof(UIReplicatorWindow), "_OnClose")]
    [HarmonyPrefix]
    private static void OnClose(UIReplicatorWindow __instance) => ReplicatorShopUi.Close(__instance);

    [HarmonyPatch(typeof(UIReplicatorWindow), "_OnUpdate")]
    [HarmonyPostfix]
    private static void OnUpdate(UIReplicatorWindow __instance) => ReplicatorShopUi.Tick(__instance);

    [HarmonyPatch(typeof(UIReplicatorWindow), "OnOkButtonClick")]
    [HarmonyPrefix]
    private static bool OnOkButtonClick(UIReplicatorWindow __instance)
    {
        if (!ReplicatorShopUi.ExchangeActive(__instance))
        {
            ReplicatorShopUi.NativeCraft(__instance);
            return false;
        }
        // Typing a number and pressing Enter commits the field instead of exchanging.
        if ((VFInput.inputing || ReplicatorShopUi.QuantityInputFocused) &&
            (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
            return false;
        ReplicatorShopUi.TryExchange(__instance);
        return false;
    }

    [HarmonyPatch(typeof(UIReplicatorWindow), "OnPlusButtonClick")]
    [HarmonyPrefix]
    private static bool OnPlusButtonClick(UIReplicatorWindow __instance)
    {
        if (!ReplicatorShopUi.ExchangeActive(__instance))
        {
            ReplicatorShopUi.AdjustNativeQuantity(__instance, 1);
            return false;
        }
        if (!VFInput.inputing && !ReplicatorShopUi.QuantityInputFocused)
            ReplicatorShopUi.AdjustQuantity(__instance, 1);
        return false;
    }

    [HarmonyPatch(typeof(UIReplicatorWindow), "OnMinusButtonClick")]
    [HarmonyPrefix]
    private static bool OnMinusButtonClick(UIReplicatorWindow __instance)
    {
        if (!ReplicatorShopUi.ExchangeActive(__instance))
        {
            ReplicatorShopUi.AdjustNativeQuantity(__instance, -1);
            return false;
        }
        if (!VFInput.inputing && !ReplicatorShopUi.QuantityInputFocused)
            ReplicatorShopUi.AdjustQuantity(__instance, -1);
        return false;
    }

    [HarmonyPatch(typeof(UIReplicatorWindow), "RefreshRecipeIcons")]
    [HarmonyPostfix]
    private static void RefreshRecipeIcons(UIReplicatorWindow __instance) => ReplicatorShopUi.ApplyGridStates(__instance);
}
