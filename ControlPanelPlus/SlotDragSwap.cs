using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ControlPanelPlus
{
    /// <summary>
    /// F9: drag a logistic storage slot onto another slot with the left mouse button (empty hand) to
    /// swap the two slots - works in the station window and in the control panel.
    ///
    /// A slot is more than its item: count, proliferator points, max, supply/demand modes, keep mode
    /// and the pending orders all belong to it. Swapping therefore moves the whole StationStore and
    /// then rewrites every reference to the old slot number: the belt ports (SlotData.storageIdx),
    /// the slot priority locks and the drone/ship orders of this station and of every station that
    /// targets it. The implementation mirrors the interaction model of "Station Slot Swap"
    /// (com.github.jiesiluo.stationslotswap); when that plugin is installed this feature stays inert.
    /// </summary>
    public static class SlotDragSwap
    {
        public static bool FeatureEnabled
        {
            get
            {
                return Cfg.Enabled.Value
                       && Cfg.SlotDragEnabled.Value
                       && !PluginPresence.StationSlotSwapInstalled;
            }
        }

        public static bool CanSwap(StationComponent station)
        {
            return station != null && station.id > 0 && !station.isCollector && !station.isVeinCollector
                   && station.storage != null;
        }

        // ------------------------------------------------------------ attach

        public static void Attach(UIStationStorage row)
        {
            if (row == null || row.itemButton == null) return;
            SlotDragHandler handler = row.itemButton.gameObject.GetComponent<SlotDragHandler>();
            if (handler == null) handler = row.itemButton.gameObject.AddComponent<SlotDragHandler>();
            handler.stationRow = row;
            handler.panelRow = null;
        }

        public static void Attach(UIControlPanelStationStorage row)
        {
            if (row == null || row.itemButton == null) return;
            SlotDragHandler handler = row.itemButton.gameObject.GetComponent<SlotDragHandler>();
            if (handler == null) handler = row.itemButton.gameObject.AddComponent<SlotDragHandler>();
            handler.panelRow = row;
            handler.stationRow = null;
        }

        /// <summary>Resolves the storage row behind a game object (icon, row background, ...).</summary>
        internal static bool Resolve(GameObject go, out PlanetFactory factory, out StationComponent station,
            out int index, out MonoBehaviour row)
        {
            factory = null;
            station = null;
            index = -1;
            row = null;
            if (go == null) return false;

            UIStationStorage stationRow = go.GetComponentInParent<UIStationStorage>();
            if (stationRow != null)
            {
                row = stationRow;
                factory = stationRow.stationWindow != null ? stationRow.stationWindow.factory : null;
                station = stationRow.station;
                index = stationRow.index;
            }
            else
            {
                UIControlPanelStationStorage panelRow = go.GetComponentInParent<UIControlPanelStationStorage>();
                if (panelRow == null) return false;
                row = panelRow;
                factory = panelRow.factory;
                if (factory == null && panelRow.masterInspector != null) factory = panelRow.masterInspector.factory;
                station = panelRow.station;
                index = panelRow.index;
            }

            if (factory == null || !CanSwap(station) || index < 0) return false;
            return index < station.storage.Length;
        }

        // ------------------------------------------------------------ swap

        /// <summary>
        /// Swaps slot a and slot b of one station and rewrites every slot number that pointed at
        /// either of them. Returns false (and changes nothing) when the pair cannot be swapped.
        /// </summary>
        public static bool Swap(PlanetFactory factory, StationComponent station, int a, int b)
        {
            if (factory == null || factory.transport == null || !CanSwap(station)) return false;

            StationStore[] storage = station.storage;
            if (a == b || a < 0 || b < 0 || a >= storage.Length || b >= storage.Length) return false;
            if (factory.transport.stationPool == null || station.id >= factory.transport.stationPool.Length
                || factory.transport.stationPool[station.id] != station)
            {
                return false;
            }

            lock (storage)
            {
                StationStore temp = storage[a];
                storage[a] = storage[b];
                storage[b] = temp;

                StationPriorityLock[] priorityLocks = station.priorityLocks;
                if (priorityLocks != null && a < priorityLocks.Length && b < priorityLocks.Length)
                {
                    StationPriorityLock lockTemp = priorityLocks[a];
                    priorityLocks[a] = priorityLocks[b];
                    priorityLocks[b] = lockTemp;
                }

                // belt ports remember the slot number, not the item
                if (station.slots != null)
                {
                    for (int i = 0; i < station.slots.Length; i++)
                    {
                        int slot = station.slots[i].storageIdx - 1;
                        if (slot == a || slot == b)
                        {
                            station.slots[i].storageIdx = Map(slot, a, b) + 1;
                        }
                    }
                }

                if (station.workDroneOrders != null)
                {
                    for (int i = 0; i < station.workDroneOrders.Length; i++)
                    {
                        if (station.workDroneOrders[i].itemId <= 0) continue;
                        station.workDroneOrders[i].thisIndex = Map(station.workDroneOrders[i].thisIndex, a, b);
                    }
                }

                if (station.workShipOrders != null)
                {
                    for (int i = 0; i < station.workShipOrders.Length; i++)
                    {
                        if (station.workShipOrders[i].itemId <= 0) continue;
                        station.workShipOrders[i].thisIndex = Map(station.workShipOrders[i].thisIndex, a, b);
                    }
                }
            }

            // orders of the other stations of this planet that target this one
            StationComponent[] stationPool = factory.transport.stationPool;
            for (int i = 1; i < factory.transport.stationCursor && i < stationPool.Length; i++)
            {
                StationComponent other = stationPool[i];
                if (other == null || other.id != i || other == station || other.workDroneOrders == null) continue;
                for (int j = 0; j < other.workDroneOrders.Length; j++)
                {
                    if (other.workDroneOrders[j].otherStationId == station.id)
                    {
                        other.workDroneOrders[j].otherIndex = Map(other.workDroneOrders[j].otherIndex, a, b);
                    }
                }
            }

            // and the interstellar ships of every planet that target this one
            GalacticTransport galactic = GameMain.data != null ? GameMain.data.galacticTransport : null;
            if (station.gid > 0 && galactic != null && galactic.stationPool != null)
            {
                StationComponent[] galacticPool = galactic.stationPool;
                for (int i = 1; i < galactic.stationCursor && i < galacticPool.Length; i++)
                {
                    StationComponent other = galacticPool[i];
                    if (other == null || other.gid != i || other == station || other.workShipOrders == null) continue;
                    for (int j = 0; j < other.workShipOrders.Length; j++)
                    {
                        if (other.workShipOrders[j].otherStationGId == station.gid)
                        {
                            other.workShipOrders[j].otherIndex = Map(other.workShipOrders[j].otherIndex, a, b);
                        }
                    }
                }
            }

            station.UpdateNeeds();
            factory.transport.RefreshStationTraffic(station.id);
            if (station.gid > 0 && galactic != null) galactic.RefreshTraffic(station.gid);

            CppLog.Debug($"slot drag swapped station={station.id} a={a} b={b}");
            return true;
        }

        private static int Map(int slot, int a, int b)
        {
            if (slot == a) return b;
            if (slot == b) return a;
            return slot;
        }

        internal static void Refresh(MonoBehaviour row)
        {
            if (row is UIStationStorage stationRow)
            {
                stationRow.ClosePopMenu();
                return;
            }
            if (row is UIControlPanelStationStorage panelRow)
            {
                panelRow.ClosePopMenu();
                panelRow.OnDataChange();
            }
        }
    }

    /// <summary>
    /// Lives on the item button of one storage row; drag handling is inert while F9 is off, the
    /// plugin "Station Slot Swap" is installed or the player carries an item (the vanilla hand
    /// semantics must keep working in that case).
    /// </summary>
    internal class SlotDragHandler : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public UIStationStorage stationRow;
        public UIControlPanelStationStorage panelRow;

        private static SlotDragHandler _dragging;
        private static GameObject _ghost;

        public void OnBeginDrag(PointerEventData e)
        {
            EndGhost();
            if (!SlotDragSwap.FeatureEnabled) return;
            if (e == null || e.button != PointerEventData.InputButton.Left) return;

            Player player = GameMain.mainPlayer;
            if (player == null || player.inhandItemId != 0) return;

            if (!SlotDragSwap.Resolve(gameObject, out PlanetFactory _, out StationComponent station, out int index, out MonoBehaviour _))
            {
                return;
            }
            int itemId = station.storage[index].itemId;
            if (itemId <= 0) return;

            _dragging = this;
            Image icon = stationRow != null ? stationRow.itemImage : (panelRow != null ? panelRow.itemImage : null);
            Canvas rootCanvas = null;
            if (icon != null && icon.canvas != null) rootCanvas = icon.canvas.rootCanvas;
            if (rootCanvas == null) rootCanvas = GetComponentInParent<Canvas>()?.rootCanvas;
            if (rootCanvas == null) return;

            _ghost = new GameObject("ControlPanelPlus-drag", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
            _ghost.layer = icon != null ? icon.gameObject.layer : rootCanvas.gameObject.layer;
            _ghost.transform.SetParent(rootCanvas.transform, false);
            _ghost.transform.SetAsLastSibling();
            _ghost.GetComponent<CanvasGroup>().blocksRaycasts = false;

            Canvas ghostCanvas = _ghost.AddComponent<Canvas>();
            ghostCanvas.overrideSorting = true;
            if (icon != null && icon.canvas != null) ghostCanvas.sortingLayerID = icon.canvas.sortingLayerID;
            ghostCanvas.sortingOrder = 32000;

            Image ghostImage = _ghost.GetComponent<Image>();
            ItemProto proto = LDB.items.Select(itemId);
            ghostImage.sprite = proto != null ? proto.iconSprite : null;
            ghostImage.raycastTarget = false;
            ghostImage.color = new Color(1f, 1f, 1f, 0.85f);

            RectTransform ghostRect = (RectTransform)_ghost.transform;
            Vector2 size = icon != null ? icon.rectTransform.rect.size : new Vector2(40f, 40f);
            ghostRect.sizeDelta = size.x > 1f ? size : new Vector2(40f, 40f);

            MoveGhost(e);
        }

        public void OnDrag(PointerEventData e)
        {
            if (_dragging == this) MoveGhost(e);
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (_dragging != this) return;
            EndGhost();
            if (e == null) return;

            if (!SlotDragSwap.Resolve(gameObject, out PlanetFactory factory, out StationComponent station, out int index, out MonoBehaviour sourceRow))
            {
                return;
            }
            RaycastResult hit = e.pointerCurrentRaycast;
            bool resolved = SlotDragSwap.Resolve(hit.gameObject, out PlanetFactory _, out StationComponent targetStation,
                out int targetIndex, out MonoBehaviour targetRow);
            if (!resolved)
            {
                // the topmost hit may be an overlay (tooltip, split window); fall back to the first
                // storage row under the pointer
                EventSystem eventSystem = EventSystem.current;
                if (eventSystem != null)
                {
                    PointerEventData pointer = new PointerEventData(eventSystem) { position = e.position };
                    System.Collections.Generic.List<RaycastResult> hits = new System.Collections.Generic.List<RaycastResult>();
                    eventSystem.RaycastAll(pointer, hits);
                    for (int i = 0; i < hits.Count && !resolved; i++)
                    {
                        resolved = SlotDragSwap.Resolve(hits[i].gameObject, out _, out targetStation,
                            out targetIndex, out targetRow);
                    }
                }
            }
            if (!resolved) return;
            if (targetStation != station || targetIndex == index) return;

            try
            {
                if (!SlotDragSwap.Swap(factory, station, index, targetIndex)) return;
                SlotDragSwap.Refresh(sourceRow);
                SlotDragSwap.Refresh(targetRow);
                VFAudio.Create("ui-click-0", null, Vector3.zero, true, 1, -1, -1L);
            }
            catch (Exception ex)
            {
                CppLog.Error("slot drag swap failed: " + ex);
            }
        }

        private static void MoveGhost(PointerEventData e)
        {
            if (_ghost == null) return;
            RectTransform parent = (RectTransform)_ghost.transform.parent;
            Canvas canvas = parent.GetComponentInParent<Canvas>();
            Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
            Camera camera = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? rootCanvas.worldCamera
                : null;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, e.position, camera, out Vector2 local))
            {
                _ghost.transform.localPosition = local;
            }
        }

        private static void EndGhost()
        {
            _dragging = null;
            if (_ghost != null) Destroy(_ghost);
            _ghost = null;
        }

        private void OnDisable()
        {
            if (_dragging == this) EndGhost();
        }
    }

    [HarmonyPatch(typeof(UIStationStorage), "_OnOpen")]
    internal static class StationWindowSlotDragPatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIStationStorage __instance)
        {
            try
            {
                SlotDragSwap.Attach(__instance);
            }
            catch (Exception e)
            {
                CppLog.Error("attach station window slot drag failed: " + e);
            }
        }
    }

    [HarmonyPatch(typeof(UIControlPanelStationStorage), "_OnOpen")]
    internal static class ControlPanelSlotDragPatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIControlPanelStationStorage __instance)
        {
            try
            {
                SlotDragSwap.Attach(__instance);
            }
            catch (Exception e)
            {
                CppLog.Error("attach control panel slot drag failed: " + e);
            }
        }
    }
}
