using System;
using System.IO;
using BlueprintPlus.Core;
using BlueprintPlus.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BlueprintPlus.Features;

[HarmonyPatch]
internal static class BlueprintLibraryQuickMenu
{
    private const string MenuName = "BlueprintPlus.QuickLibraryContext";
    private const string AddName = "quick-library-add";
    private const float MinWidth = 205f, Height = 38f, FrameInset = 3f, LabelInset = 12f;
    private const float PointerOffset = 14f, Edge = 2f, FileCheckInterval = 0.25f;
    private static Popup _open;
    private static bool _warned;

    internal static bool IsOpen => _open != null && _open.isActiveAndEnabled;

    // The existing browser drag controller bypasses UGUI and needs this same hit area.
    internal static bool Hit(Vector2 screenPoint) => IsOpen && _open.Contains(screenPoint);

    [HarmonyPatch(typeof(UIBlueprintFileItem), "_OnRegEvent")]
    [HarmonyPostfix]
    private static void ObserveFileItem(UIBlueprintFileItem __instance)
    {
        // Native pooled cards register before SetItemLayout. Thumbnail/drag clones are
        // not children of the browser's view and must not acquire this handler.
        if (!InBrowserView(__instance) || __instance.button == null) return;
        try
        {
            var go = __instance.button.gameObject;
            if (!go.TryGetComponent<CardPointer>(out var pointer)) pointer = go.AddComponent<CardPointer>();
            pointer.Item = __instance;
        }
        catch (Exception e) { WarnOnce(e.Message); }
    }

    [HarmonyPatch(typeof(UIBlueprintBrowser), nameof(UIBlueprintBrowser.SetCurrentDirectory))]
    [HarmonyPrefix]
    private static void BeforeDirectoryReload(UIBlueprintBrowser __instance)
    {
        if (_open != null && _open.Target.Browser == __instance) _open.Close();
    }

    [HarmonyPatch(typeof(UIBlueprintFileItem), nameof(UIBlueprintFileItem.SetItemLayout))]
    [HarmonyPrefix]
    private static void BeforeCardRebind(UIBlueprintFileItem __instance)
    {
        if (__instance.button != null && __instance.button.TryGetComponent<CardPointer>(out var pointer))
            pointer.ClearPress();
        CloseFor(__instance);
    }

    private static bool InBrowserView(UIBlueprintFileItem item) => item != null && item.browser != null &&
        item.browser.contentTrans != null && item.transform.IsChildOf(item.browser.contentTrans);

    private static void CloseFor(UIBlueprintFileItem item)
    {
        if (_open != null && _open.Target.Item == item) _open.Close();
    }

    private static bool CanUse(UIBlueprintBrowser browser)
    {
        if (!RuntimeState.WorldEditsAllowed || BlueprintPlusPlugin.Instance == null || !BlueprintPlusPlugin.Instance.isActiveAndEnabled ||
            browser == null || !browser.active || !browser.isActiveAndEnabled || browser.browserScroll == null ||
            !browser.browserScroll.isActiveAndEnabled || !GameMain.isRunning || GameMain.isLoading || GameMain.loadErrored ||
            GameMain.isPaused || GameMain.isFullscreenPaused || DSPGame.IsMenuDemo || DSPGame.IsCombatCutscene ||
            VFInput.inFullscreenGUI || VFInput.inCombatScreenGUI || VFInput.inScreenshotMode ||
            UIMessageBox.activeCount != 0 || UIDialogGroup.HasDialog) return false;

        var root = UIRoot.instance;
        var ui = root != null ? root.uiGame : null;
        return ui != null && ui.active && !ui.hideAllUI0 && !ui.hideAllUI1 && ui.blueprintBrowser == browser &&
            !(ui.escMenu?.active ?? false) && !(root.optionWindow?.active ?? false) && !(root.loadGameWindow?.active ?? false) &&
            !(root.saveGameWindow?.active ?? false) && !(ui.itemPicker?.active ?? false) && !(ui.recipePicker?.active ?? false) &&
            !(ui.signalPicker?.active ?? false) && !(ui.signalTagPicker?.active ?? false) && !(ui.color256Picker?.active ?? false) &&
            !(ui.color249Picker?.active ?? false) && !(ui.simpleColorPicker?.active ?? false) && !(ui.lootFilter?.active ?? false);
    }

    private readonly struct CardTarget
    {
        internal readonly UIBlueprintFileItem Item;
        internal readonly UIBlueprintBrowser Browser;
        internal readonly string Path;
        private readonly DirectoryInfo _directory;
        private readonly GameData _world;

        internal CardTarget(UIBlueprintFileItem item)
        {
            Item = item;
            Browser = item.browser;
            Path = item.fullPath;
            _directory = Browser.currentDirectoryInfo;
            _world = GameMain.data;
        }

        internal bool IsCurrent() => Item != null && Item.active && Item.inited && Item.isActiveAndEnabled &&
            !Item.isDirectory && !string.IsNullOrEmpty(Path) && string.Equals(Item.fullPath, Path, StringComparison.Ordinal) &&
            Item.button != null && Item.button.isActiveAndEnabled && Item.button.IsInteractable() &&
            _world != null && ReferenceEquals(_world, GameMain.data) && ReferenceEquals(_world, Item.data) &&
            CanUse(Browser) && Item.browser == Browser && _directory != null &&
            ReferenceEquals(Browser.currentDirectoryInfo, _directory) && InBrowserView(Item);

        internal bool IsListed() => Browser.fileItems?.Contains(Item) == true;
    }

    // On the same GameObject as the original Unity Button: do not change the routed
    // click/drag target, event flags, inspector selection, or the stock double-click timer.
    private sealed class CardPointer : MonoBehaviour, IPointerDownHandler, IPointerClickHandler
    {
        internal UIBlueprintFileItem Item;
        private CardTarget _press;
        private int _pointerId;

        public void OnPointerDown(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Right) return;
            ClearPress();
            if (!InBrowserView(Item)) return;
            var target = new CardTarget(Item);
            if (!target.IsCurrent()) return;
            _press = target;
            _pointerId = e.pointerId;
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left)
            {
                // The native Button has already run its own click handler. Binding is
                // additive: selection, the inspector and double-click paste stay native.
                if (e.dragging || QuickBlueprintFeature.Picking < 0) return;
                var clicked = new CardTarget(Item);
                if (clicked.IsCurrent() && clicked.IsListed()) QuickBlueprintFeature.BindFromPick(clicked.Path);
                return;
            }
            if (e.button != PointerEventData.InputButton.Right) return;
            var target = _press;
            ClearPress();
            if (!e.dragging && e.pointerId == _pointerId && target.Item == Item) Open(target, e);
        }

        internal void ClearPress() => _press = default;

        private void OnDisable()
        {
            ClearPress();
            CloseFor(Item);
        }
    }

    private static void Open(CardTarget target, PointerEventData e)
    {
        RectTransform frame = null;
        try
        {
            if (!target.IsCurrent() || !target.IsListed() || !File.Exists(target.Path)) return;
            var events = EventSystem.current;
            if (events == null || events.alreadySelecting) return;
            // In 29659 Top Tips/Generic Menus is drawn after Windows (including the pinned shelf),
            // but before Esc Menu and the root's DialogGroup. No sibling fight with the shelf.
            var layer = UIRoot.instance.genericMenuTransform;
            if (layer == null) { WarnOnce("Missing native Generic Menus layer."); return; }
            if (!layer.gameObject.activeInHierarchy) return;

            if (_open != null) _open.Close();
            frame = UiKit.Rect(MenuName, layer, 0, 0, MinWidth, Height);
            frame.gameObject.SetActive(false);
            var popup = frame.gameObject.AddComponent<Popup>();
            popup.Build(target, frame, layer, events, e.position);
            _open = popup;
            frame.SetAsLastSibling();
            frame.gameObject.SetActive(true);
            target.Item.uibutton?.CloseTip();
            popup.Select(e);
        }
        catch (Exception error)
        {
            if (_open != null && _open.transform == frame) _open.Close();
            else if (frame != null) UnityEngine.Object.Destroy(frame.gameObject);
            WarnOnce(error.Message);
        }
    }

    private sealed class Popup : MonoBehaviour
    {
        internal CardTarget Target { get; private set; }
        private RectTransform _frame, _layer;
        private EventSystem _events;
        private Camera _camera;
        private Button _add;
        private Vector2 _layerSize, _contentPosition;
        private int _language;
        private float _checkAt;

        internal void Build(CardTarget target, RectTransform frame, RectTransform layer, EventSystem events, Vector2 position)
        {
            Target = target;
            _frame = frame;
            _layer = layer;
            _events = events;
            _layerSize = layer.rect.size;
            _contentPosition = target.Browser.contentTrans.anchoredPosition;
            _language = Localization.CurrentLanguageLCID;
            _checkAt = Time.unscaledTime + FileCheckInterval;
            var canvas = layer.GetComponentInParent<Canvas>();
            if (canvas == null) throw new InvalidOperationException("Native menu layer has no canvas.");
            _camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

            Fill(frame, new Color32(97, 139, 166, 255));
            var plate = UiKit.Rect("menu-background", frame, 1, -1, 0, 0);
            Fill(plate, new Color32(16, 28, 40, 255));
            var hit = UiKit.Rect(AddName, frame, 0, 0, 0, Height);
            Fill(hit, Color.clear, true);
            var row = UiKit.Rect("row", hit, FrameInset, -FrameInset, 0, Height - 2 * FrameInset);
            var rowGraphic = Fill(row, new Color32(52, 85, 103, 255));
            var label = UiKit.Rect("label", row, LabelInset, 0, 0, row.sizeDelta.y).gameObject.AddComponent<Text>();
            label.raycastTarget = label.supportRichText = false;
            var font = target.Item.shortText?.font;
            label.font = Loc.Chinese ? Resources.Load<Font>("UI/Fonts/FZCDXJW") ?? font : font;
            if (label.font == null) throw new InvalidOperationException("Missing native blueprint card font.");
            label.fontSize = 14;
            label.color = new Color32(234, 243, 249, 255);
            label.alignment = TextAnchor.MiddleLeft;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.text = Loc.L("添加到快速蓝图库", "Add to Quick Blueprint Library");

            float width = Mathf.Max(MinWidth, Mathf.Ceil(label.preferredWidth) + 2 * (LabelInset + FrameInset));
            plate.sizeDelta = new Vector2(width - 2, Height - 2);
            hit.sizeDelta = new Vector2(width, Height);
            row.sizeDelta = new Vector2(width - 2 * FrameInset, row.sizeDelta.y);
            label.rectTransform.sizeDelta = new Vector2(row.sizeDelta.x - 2 * LabelInset, row.sizeDelta.y);
            Place(position, width);

            _add = hit.gameObject.AddComponent<Button>();
            _add.navigation = new Navigation { mode = Navigation.Mode.None };
            _add.targetGraphic = rowGraphic;
            var colors = _add.colors;
            colors.colorMultiplier = 1.12f;
            colors.normalColor = colors.selectedColor = new Color(.893f, .893f, .893f);
            colors.highlightedColor = Color.white;
            colors.pressedColor = new Color(.82f, .82f, .82f);
            colors.fadeDuration = .08f;
            _add.colors = colors;
            _add.onClick.AddListener(Add);
            hit.gameObject.AddComponent<PopupSelection>().Owner = this;
        }

        private void Place(Vector2 point, float width)
        {
            Rect bounds = _layer.rect;
            if (bounds.width <= 2 * Edge || bounds.height <= 2 * Edge ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(_layer, point, _camera, out Vector2 local))
                throw new InvalidOperationException("Could not place the quick library menu on the native canvas.");
            float scale = Mathf.Min(1f, Mathf.Min((bounds.width - 2 * Edge) / width, (bounds.height - 2 * Edge) / Height));
            float w = width * scale, h = Height * scale;
            float left = local.x + PointerOffset, top = local.y - PointerOffset;
            if (left + w > bounds.xMax - Edge) left = local.x - PointerOffset - w;
            if (top - h < bounds.yMin + Edge) top = local.y + PointerOffset + h;
            left = Mathf.Clamp(left, bounds.xMin + Edge, bounds.xMax - Edge - w);
            top = Mathf.Clamp(top, bounds.yMin + Edge + h, bounds.yMax - Edge);
            UiKit.PlaceTopLeft(_frame, left - bounds.xMin, top - bounds.yMax, width, Height);
            _frame.localScale = Vector3.one * scale;
        }

        private static Image Fill(RectTransform rect, Color color, bool raycast = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        internal bool Contains(Vector2 point) => RectTransformUtility.RectangleContainsScreenPoint(_frame, point, _camera);

        // StandaloneInputModule deselects the menu on a press elsewhere, including in the
        // world. This tiny popup does not install an invisible blocker or consume that input.
        internal void Select(PointerEventData e) => _events.SetSelectedGameObject(_add.gameObject, e);

        private bool StillCurrent() => Target.IsCurrent() && _events != null && EventSystem.current == _events &&
            _layer != null && UIRoot.instance.genericMenuTransform == _layer && _layer.rect.size == _layerSize &&
            Target.Browser.contentTrans.anchoredPosition == _contentPosition && _language == Localization.CurrentLanguageLCID;

        private void Add()
        {
            if (_open != this || !isActiveAndEnabled) return;
            try
            {
                bool valid = StillCurrent() && Target.IsListed() && File.Exists(Target.Path);
                string path = Target.Path;
                Close();
                if (valid) QuickBlueprintFeature.AddFromLibrary(path);
            }
            catch (Exception e) { Close(); WarnOnce(e.Message); }
        }

        private void LateUpdate()
        {
            if (!StillCurrent() || VFInput.escape) { Close(); return; }
            if (Time.unscaledTime < _checkAt) return;
            _checkAt = Time.unscaledTime + FileCheckInterval;
            if (!File.Exists(Target.Path)) Close();
        }

        private void OnDisable() => Close();

        internal void Close()
        {
            if (_open != this) return;
            _open = null;
            // Remove the public lookup name before deferred destruction so a second
            // right click in the same frame cannot resolve to the first popup's button.
            gameObject.name = MenuName + " (closing)";
            if (gameObject.activeInHierarchy) gameObject.SetActive(false);
            Destroy(gameObject);
            if (_events != null && !_events.alreadySelecting && _add != null && _events.currentSelectedGameObject == _add.gameObject)
                _events.SetSelectedGameObject(null);
        }
    }

    private sealed class PopupSelection : MonoBehaviour, IDeselectHandler, ICancelHandler
    {
        internal Popup Owner;
        public void OnDeselect(BaseEventData e) => Owner.Close();
        public void OnCancel(BaseEventData e) => Owner.Close();
    }

    private static void WarnOnce(string reason)
    {
        if (_warned) return;
        _warned = true;
        BlueprintPlusPlugin.Log?.LogWarning("Quick library context menu unavailable: " + reason);
    }
}
