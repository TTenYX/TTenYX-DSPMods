using System;
using System.Collections.Generic;
using HarmonyLib;

namespace ControlPanelPlus
{
    /// <summary>
    /// Round 3: allow taking / placing items on the logistics control panel for stations that are not
    /// on the current planet.
    ///
    /// The vanilla code guards the item icon interactions with
    /// <see cref="UIControlPanelStationStorage.isLocal"/> and
    /// <see cref="UIControlPanelVeinCollectorPanel.isLocal"/>. Instead of re-implementing the
    /// transfer logic, the getter result is forced to true for the duration of the guarded methods,
    /// so the vanilla (local) path runs unchanged.
    ///
    /// Priority: if CheatEnabler is installed this feature stays inert - its Architect Mode owns the
    /// behaviour (requirement: "以 CheatEnabler 为准").
    /// </summary>
    public static class RemoteItemAccess
    {
        private static readonly List<object> ScopeStack = new List<object>();

        public static bool FeatureEnabled
        {
            get
            {
                return Cfg.Enabled.Value
                       && Cfg.AllowRemoteItemTransfer.Value
                       && !PluginPresence.CheatEnablerInstalled;
            }
        }

        /// <summary>Only the panel instance that started the guarded action gets isLocal forced.</summary>
        public static bool ForcesLocal(object instance)
        {
            return ScopeStack.Count > 0 && instance != null && ReferenceEquals(ScopeStack[ScopeStack.Count - 1], instance);
        }

        public static void BeginScope(object instance)
        {
            if (!FeatureEnabled) return;
            ScopeStack.Add(instance);
        }

        public static void EndScope()
        {
            if (ScopeStack.Count > 0) ScopeStack.RemoveAt(ScopeStack.Count - 1);
        }

        public static void ResetScope()
        {
            ScopeStack.Clear();
        }
    }

    [HarmonyPatch(typeof(UIControlPanelStationStorage), "OnItemIconMouseDown")]
    internal static class StationStorageMouseDownScopePatch
    {
        [HarmonyPrefix]
        public static void Prefix(UIControlPanelStationStorage __instance)
        {
            RemoteItemAccess.BeginScope(__instance);
        }

        [HarmonyFinalizer]
        public static void Finalizer()
        {
            RemoteItemAccess.EndScope();
        }
    }

    [HarmonyPatch(typeof(UIControlPanelStationStorage), "OnTakeBackButtonClick")]
    internal static class StationStorageTakeBackScopePatch
    {
        [HarmonyPrefix]
        public static void Prefix(UIControlPanelStationStorage __instance)
        {
            RemoteItemAccess.BeginScope(__instance);
        }

        [HarmonyFinalizer]
        public static void Finalizer()
        {
            RemoteItemAccess.EndScope();
        }
    }

    [HarmonyPatch(typeof(UIControlPanelVeinCollectorPanel), "OnProductIconClick")]
    internal static class VeinCollectorProductScopePatch
    {
        [HarmonyPrefix]
        public static void Prefix(UIControlPanelVeinCollectorPanel __instance)
        {
            RemoteItemAccess.BeginScope(__instance);
        }

        [HarmonyFinalizer]
        public static void Finalizer()
        {
            RemoteItemAccess.EndScope();
        }
    }

    [HarmonyPatch(typeof(UIControlPanelStationStorage), "OnTakeBackButtonClick")]
    internal static class StationStorageRemoteClearDestroyPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(UIControlPanelStationStorage __instance)
        {
            if (!Cfg.RemoteClearDestroys.Value) return true;
            if (!Cfg.Enabled.Value || !Cfg.AllowRemoteItemTransfer.Value) return true;
            if (PluginPresence.CheatEnablerInstalled) return true;
            if (__instance == null || !__instance.isStationDataValid) return true;
            if (__instance.index < 0 || __instance.index >= __instance.station.storage.Length) return true;
            PlanetData local = GameMain.localPlanet;
            if (local != null && __instance.factory != null && __instance.factory.planet.id == local.id) return true;
            if (__instance.station.storage[__instance.index].count <= 0) return true;

            StationComponent station = __instance.station;
            PlanetFactory factory = __instance.factory;
            int index = __instance.index;
            int count = station.storage[index].count;
            int itemId = station.storage[index].itemId;
            string itemName = LDB.items.Select(itemId)?.name ?? ("#" + itemId);
            int stationId = station.id;
            UIMessageBox.Show(
                Lang.T("远程清空", "Remote clear"),
                Lang.T($"将销毁 {itemName} × {count}，且无法恢复。确认销毁？",
                       $"Destroy {itemName} x {count}? This cannot be undone."),
                Lang.T("销毁", "Destroy"), Lang.T("取消", "Cancel"), UIMessageBox.WARNING,
                () =>
                {
                    try
                    {
                        // Destroy instead of returning the items (player = null skips the hand-back).
                        factory.transport.SetStationStorage(stationId, index, 0, 0,
                            ELogisticStorage.None, ELogisticStorage.None, null);
                        CppLog.Debug("remote clear destroyed the items after confirmation");
                    }
                    catch (Exception e)
                    {
                        CppLog.Error("remote clear destroy failed: " + e);
                    }
                }, null);
            return false;
        }
    }

    [HarmonyPatch(typeof(UIControlPanelStationStorage), "get_isLocal")]
    internal static class StationStorageIsLocalPatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIControlPanelStationStorage __instance, ref bool __result)
        {
            if (RemoteItemAccess.ForcesLocal(__instance)) __result = true;
        }
    }

    [HarmonyPatch(typeof(UIControlPanelVeinCollectorPanel), "get_isLocal")]
    internal static class VeinCollectorIsLocalPatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIControlPanelVeinCollectorPanel __instance, ref bool __result)
        {
            if (RemoteItemAccess.ForcesLocal(__instance)) __result = true;
        }
    }
}
