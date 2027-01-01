using System;
using System.IO;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintPlus.UI;
using UnityEngine;
using UnityEngine.UI;

namespace BlueprintPlus.Features;

/// <summary>
/// Drags a blueprint file or folder onto another folder or address breadcrumb
/// in the blueprint browser. Uses the same grid hit areas as the game's file
/// items; the actual move is a normal filesystem move followed by a reload.
///
/// While dragging, a 0.8x clone of the real file card (icon + name, built from
/// browser.fileItemPrefab like BlueprintTweaks' UIDragBlueprint) follows the
/// mouse; hovering a valid target highlights its folder cell and shows a
/// "移动到 /path" hint.
/// </summary>
internal sealed class BlueprintDragController : MonoBehaviour
{
    private const float DragThreshold = 4f;

    private UIBlueprintBrowser _browser;
    private UIBlueprintFileItem _pressedItem;
    private UIBlueprintFileItem _sourceItem;
    private Vector3 _pressPoint;
    private bool _dragging;
    private string _sourcePath;
    private bool _sourceIsDirectory;
    private string _sourceName;

    // Drag feedback: root follows the cursor; a 0.8x clone of the file card is its child.
    private RectTransform _ghostRoot;
    private CanvasGroup _ghostGroup;
    private UIBlueprintFileItem _ghostItem;
    private RectTransform _hintRoot;
    private Text _hintText;
    // Fallback text strip (used only when cloning the file card fails).
    private Text _ghostText;

    // Target highlight state.
    private UIBlueprintFileItem _hoverItem;
    private UIBlueprintFileItem _highlightedItem;
    private Color _highlightColor;

    private void Awake()
    {
        _browser = GetComponent<UIBlueprintBrowser>();
    }

    private void OnDisable()
    {
        if (_dragging) EndDrag(false);
        _pressedItem = null;
    }

    private void Update()
    {
        if (_browser == null) return;
        // A UIMessageBox is modal for the game UI, but this controller reads the raw
        // mouse (bypassing EventSystem raycasts). While any notice is open (e.g. the
        // "蓝图已移动" confirmation), freeze dragging so clicks on the dimmed browser
        // behind the dialog cannot start / continue a drag.
        if (UIMessageBox.TopMessage() != null)
        {
            if (_dragging) EndDrag(false);
            _pressedItem = null;
            return;
        }
        // Linking a shortcut is independent of the optional file-moving feature.
        if (!RuntimeState.WorldEditsAllowed || (!ModConfig.MoveBlueprintsByDrag.Value && !QuickBlueprintFeature.Active))
        {
            if (_dragging) EndDrag(false);
            _pressedItem = null;
            return;
        }

        Vector3 mouse = Input.mousePosition;
        if (_dragging)
        {
            if (!Input.GetMouseButton(0))
            {
                EndDrag(true);
                return;
            }
            UpdateGhost(mouse);
            return;
        }

        if (Input.GetMouseButtonDown(0))
        {
            _pressedItem = BlueprintLibraryQuickMenu.Hit(mouse) || QuickBlueprintFeature.Hit(mouse, out _) ? null : FindFileAt(mouse);
            if (_pressedItem != null && _pressedItem.isDirectory && !ModConfig.MoveBlueprintsByDrag.Value) _pressedItem = null;
            _pressPoint = mouse;
        }

        if (_pressedItem == null) return;
        if (!Input.GetMouseButton(0))
        {
            _pressedItem = null;
            return;
        }

        Vector2 delta = (Vector2)mouse - (Vector2)_pressPoint;
        if (delta.sqrMagnitude >= DragThreshold * DragThreshold)
            BeginDrag(_pressedItem);
    }

    private UIBlueprintFileItem FindFileAt(Vector3 screenPoint)
    {
        if (_browser.fileItems == null) return null;
        for (int i = 0; i < _browser.fileItems.Count; i++)
        {
            UIBlueprintFileItem item = _browser.fileItems[i];
            if (item == null || !item.inited || !item.gameObject.activeInHierarchy || string.IsNullOrEmpty(item.fullPath))
                continue;
            if (PointerInside(item.rectTrans, screenPoint)) return item;
        }
        return null;
    }

    private static bool PointerInside(RectTransform rect, Vector3 screenPoint)
    {
        if (rect == null) return false;
        Camera cam = UIRoot.instance.overlayCanvas != null ? UIRoot.instance.overlayCanvas.worldCamera : null;
        return RectTransformUtility.RectangleContainsScreenPoint(rect, screenPoint, cam);
    }

    private void BeginDrag(UIBlueprintFileItem item)
    {
        if (item == null || string.IsNullOrEmpty(item.fullPath)) return;
        if (!item.isDirectory) QuickBlueprintFeature.RaiseForDrop();
        _dragging = true;
        _sourceItem = item;
        _sourcePath = item.fullPath;
        _sourceIsDirectory = item.isDirectory;
        _sourceName = item.shortName;
        _pressedItem = null;

        // Build the ghost from the live tile BEFORE the source is hidden: the clone then
        // carries the browser's exact look (blueprint paper bg, thumbnail, caption).
        DestroyGhost();
        EnsureGhost();
        if (_ghostRoot != null && _ghostItem != null)
        {
            _ghostItem.rectTrans.anchoredPosition = Vector2.zero;
            _ghostItem.rectTrans.localScale = new Vector3(0.8f, 0.8f, 1f);
            _ghostRoot.gameObject.SetActive(true);
        }

        try
        {
            if (_browser.browserScroll != null) _browser.browserScroll.enabled = false;
            item.gameObject.SetActive(false);
        }
        catch { }

        UpdateGhost(Input.mousePosition);
    }

    /// <summary>Tear down the per-drag ghost so the next drag clones its own source tile.</summary>
    private void DestroyGhost()
    {
        if (_ghostRoot != null)
        {
            try { _ghostRoot.gameObject.SetActive(false); Destroy(_ghostRoot.gameObject); } catch { }
        }
        _ghostRoot = null;
        _ghostGroup = null;
        _ghostItem = null;
        _hintRoot = null;
        _hintText = null;
        _ghostText = null;
    }

    private void EndDrag(bool attemptMove)
    {
        if (!_dragging) return;
        string source = _sourcePath;
        bool sourceIsDirectory = _sourceIsDirectory;
        int slot = -1;
        bool overShelf = attemptMove && QuickBlueprintFeature.Hit(Input.mousePosition, out slot);
        string target = attemptMove && !overShelf && ModConfig.MoveBlueprintsByDrag.Value ? FindTarget(Input.mousePosition) : "";
        bool moved = false;

        _hoverItem = null;
        UpdateHighlight();

        if (attemptMove && !string.IsNullOrEmpty(target))
            moved = TryMove(source, sourceIsDirectory, target);

        _dragging = false;
        if (_sourceItem != null)
        {
            try { _sourceItem.gameObject.SetActive(true); } catch { }
        }
        _sourceItem = null;
        _sourcePath = null;
        _sourceName = null;
        if (_browser != null && _browser.browserScroll != null)
            _browser.browserScroll.enabled = true;
        if (_ghostRoot != null) _ghostRoot.gameObject.SetActive(false);

        // Restore the source and scroll state before binding can open a replacement prompt.
        if (overShelf && !sourceIsDirectory && slot >= 0)
            QuickBlueprintFeature.BindFromBrowser(slot, source);

        if (moved)
        {
            try
            {
                if (_browser.currentDirectoryInfo != null)
                    _browser.SetCurrentDirectory(_browser.currentDirectoryInfo.FullName);
            }
            catch (Exception e)
            {
                BlueprintPlusPlugin.Log.LogWarning("Could not refresh browser after move: " + e.Message);
            }
            ShowMovedMessage(source, target, sourceIsDirectory);
        }
    }

    private string FindTarget(Vector3 screenPoint)
    {
        _hoverItem = null;
        if (_browser.fileItems != null)
        {
            for (int i = 0; i < _browser.fileItems.Count; i++)
            {
                UIBlueprintFileItem item = _browser.fileItems[i];
                if (item == null || !item.inited || !item.gameObject.activeInHierarchy || !item.isDirectory) continue;
                if (string.IsNullOrEmpty(item.fullPath)) continue;
                if (PointerInside(item.rectTrans, screenPoint))
                {
                    _hoverItem = item;
                    return item.fullPath;
                }
            }
        }
        if (_browser.addrItems != null)
        {
            for (int i = 0; i < _browser.addrItems.Count; i++)
            {
                UIBlueprintAddrItem addr = _browser.addrItems[i];
                if (addr == null || addr.rectTrans == null || string.IsNullOrEmpty(addr.fullPath)) continue;
                if (PointerInside(addr.rectTrans, screenPoint)) return addr.fullPath;
            }
        }
        return "";
    }

    private void UpdateGhost(Vector3 screenPoint)
    {
        if (_ghostRoot == null) return;
        _hoverItem = null;
        bool overShelf = QuickBlueprintFeature.Hit(screenPoint, out int slot);
        bool link = overShelf && slot >= 0 && !_sourceIsDirectory;
        string target = !overShelf && ModConfig.MoveBlueprintsByDrag.Value ? FindTarget(screenPoint) : "";
        UpdateHighlight();

        if (_hintRoot != null)
        {
            bool show = link || !string.IsNullOrEmpty(target);
            if (_hintRoot.gameObject.activeSelf != show) _hintRoot.gameObject.SetActive(show);
            if (show && _hintText != null)
            {
                _hintText.text = link ? Loc.L($"绑定到第 {slot+1} 格", $"Link to slot {slot+1}") :
                    Loc.L("移动到  ", "Move to  ") + RelativeFolderPath(target);
                float w = Mathf.Clamp(_hintText.preferredWidth + 24f, 140f, 660f);
                _hintRoot.sizeDelta = new Vector2(w, 32f);
            }
        }
        else if (_ghostText != null)
        {
            _ghostText.text = string.IsNullOrEmpty(target)
                ? (_sourceName ?? "")
                : (_sourceName ?? "") + "  →  " + RelativeFolderPath(target);
        }

        // Screen point -> world point on the ghost's parent rect. (UIRoot.ScreenPointIntoRect
        // returns local coordinates that only line up when the parent's pivot matches the
        // ghost's anchors, which made the ghost stick far away from the cursor.)
        Transform parent = _ghostRoot.parent;
        if (parent is RectTransform parentRt)
        {
            Canvas canvas = parentRt.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            if (RectTransformUtility.ScreenPointToWorldPointInRectangle(parentRt, new Vector2(screenPoint.x, screenPoint.y), cam, out Vector3 world))
                _ghostRoot.position = world;
        }
    }

    /// <summary>Green-tints the hovered destination folder cell; restores the old one.</summary>
    private void UpdateHighlight()
    {
        if (_highlightedItem != null && _highlightedItem != _hoverItem)
        {
            try
            {
                if (_highlightedItem.bgImage != null) _highlightedItem.bgImage.color = _highlightColor;
            }
            catch { }
            _highlightedItem = null;
        }

        if (_hoverItem != null && _hoverItem != _highlightedItem)
        {
            try
            {
                if (_hoverItem.bgImage != null)
                {
                    _highlightedItem = _hoverItem;
                    _highlightColor = _hoverItem.bgImage.color;
                    _hoverItem.bgImage.color = new Color(0.55f, 0.95f, 0.66f, 1f);
                }
            }
            catch { _highlightedItem = null; }
        }
    }

    /// <summary>Path below the blueprint root, shown as "/folder/sub" (root itself = "/").</summary>
    private static string RelativeFolderPath(string fullPath)
    {
        try
        {
            string root = Path.GetFullPath(GameConfig.blueprintFolder)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string path = Path.GetFullPath(fullPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase)) return "/";
            if (path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return "/" + path.Substring(root.Length + 1).Replace('\\', '/');
            return path.Replace('\\', '/');
        }
        catch
        {
            return fullPath;
        }
    }

    private void EnsureGhost()
    {
        if (_ghostRoot != null) return;
        Transform parent = UIRoot.instance.uiGame.transform.Find("Common Tools");
        if (parent == null) parent = UIRoot.instance.overlayCanvas.transform;

        var go = new GameObject("BlueprintPlus-drag-ghost", typeof(RectTransform), typeof(CanvasGroup));
        go.transform.SetParent(parent, false);
        _ghostRoot = (RectTransform)go.transform;
        _ghostRoot.anchorMin = _ghostRoot.anchorMax = new Vector2(0.5f, 0.5f);
        _ghostRoot.pivot = new Vector2(0.5f, 0.5f);
        _ghostRoot.sizeDelta = new Vector2(0f, 0f);
        _ghostRoot.SetAsLastSibling();
        _ghostGroup = go.GetComponent<CanvasGroup>();
        _ghostGroup.blocksRaycasts = false;
        _ghostGroup.interactable = false;

        // 0.8x clone of the live blueprint tile (BPT's UIDragBlueprint likewise lifts the
        // browser's file item). Cloning the live item - not the bare prefab template -
        // keeps the BlueprintTweaks-like "hand-held blueprint": paper-grid background,
        // thumbnail icons and the single-line caption. Only make it inert.
        try
        {
            UIBlueprintFileItem template = _sourceItem != null ? _sourceItem : _browser.fileItemPrefab;
            if (template != null)
            {
                _ghostItem = Instantiate(template, _ghostRoot, false);
                if (_ghostItem.button != null)
                {
                    _ghostItem.button.onClick.RemoveAllListeners();
                    _ghostItem.button.enabled = false;
                }
                if (_ghostItem.uibutton != null) _ghostItem.uibutton.enabled = false;
                _ghostItem.gameObject.SetActive(true);
                foreach (Graphic g in _ghostItem.GetComponentsInChildren<Graphic>(true))
                    g.raycastTarget = false;
            }
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Could not clone drag ghost card: " + e.Message);
            _ghostItem = null;
        }

        // "移动到 /xxx" hint (only shown while hovering a valid target).
        if (_ghostItem != null)
        {
            var hintGo = new GameObject("hint", typeof(RectTransform), typeof(Image));
            hintGo.transform.SetParent(_ghostRoot, false);
            _hintRoot = (RectTransform)hintGo.transform;
            _hintRoot.anchorMin = _hintRoot.anchorMax = new Vector2(0f, 1f);
            _hintRoot.pivot = new Vector2(0f, 1f);
            _hintRoot.anchoredPosition = new Vector2(0f, -122f);
            _hintRoot.sizeDelta = new Vector2(300f, 32f);
            Image hbg = hintGo.GetComponent<Image>();
            hbg.color = new Color(0.08f, 0.19f, 0.30f, 0.94f);   // dark blue pill (was green)
            hbg.raycastTarget = false;

            var hintTextGo = new GameObject("label", typeof(RectTransform), typeof(Text));
            hintTextGo.transform.SetParent(hintGo.transform, false);
            var trt = (RectTransform)hintTextGo.transform;
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(10f, 0f);
            trt.offsetMax = new Vector2(-10f, 0f);
            _hintText = hintTextGo.GetComponent<Text>();
            _hintText.alignment = TextAnchor.MiddleLeft;
            _hintText.fontSize = 16;
            _hintText.color = new Color(0.62f, 0.84f, 1.00f, 1f);  // light blue text (was green)
            _hintText.supportRichText = false;
            _hintText.horizontalOverflow = HorizontalWrapMode.Overflow;
            _hintText.verticalOverflow = VerticalWrapMode.Overflow;
            _hintText.raycastTarget = false;
            try
            {
                if (_browser.inspector != null && _browser.inspector.buildingCountText != null)
                    _hintText.font = _browser.inspector.buildingCountText.font;
            }
            catch { }
            _hintRoot.gameObject.SetActive(false);
        }
        else
        {
            // Fallback: the old text strip, if the file-card clone failed.
            Image bg = go.AddComponent<Image>();
            bg.color = new Color(0.12f, 0.24f, 0.29f, 0.94f);
            bg.raycastTarget = false;
            _ghostRoot.sizeDelta = new Vector2(240f, 34f);

            var textGo = new GameObject("label", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(go.transform, false);
            var textRt = (RectTransform)textGo.transform;
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(8f, 0f);
            textRt.offsetMax = new Vector2(-8f, 0f);
            _ghostText = textGo.GetComponent<Text>();
            _ghostText.alignment = TextAnchor.MiddleCenter;
            _ghostText.fontSize = 14;
            _ghostText.color = Color.white;
            _ghostText.supportRichText = false;
            _ghostText.horizontalOverflow = HorizontalWrapMode.Overflow;
            _ghostText.verticalOverflow = VerticalWrapMode.Overflow;
            _ghostText.raycastTarget = false;
            try
            {
                if (_browser.inspector != null && _browser.inspector.buildingCountText != null)
                    _ghostText.font = _browser.inspector.buildingCountText.font;
            }
            catch { }
        }
    }

    private static bool TryMove(string sourcePath, bool isDirectory, string targetDirectory)
    {
        try
        {
            string source = Path.GetFullPath(sourcePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string target = Path.GetFullPath(targetDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!Directory.Exists(target)) return false;

            string sourceParent = Path.GetDirectoryName(source) ?? "";
            if (string.Equals(sourceParent, target, StringComparison.OrdinalIgnoreCase)) return false;

            if (isDirectory)
            {
                string prefix = source + Path.DirectorySeparatorChar;
                string candidate = target + Path.DirectorySeparatorChar;
                if (candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            }

            string destination = Path.Combine(target, Path.GetFileName(source));
            if (File.Exists(destination) || Directory.Exists(destination))
            {
                ShowMoveMessage("目标目录已有同名项目，未移动。",
                    "The target folder already has an item with that name. Nothing was moved.");
                return false;
            }

            if (isDirectory) Directory.Move(source, destination);
            else File.Move(source, destination);
            return true;
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Blueprint drag move failed: " + e.Message);
            ShowMoveMessage("移动失败，原文件保持不动。详情见日志。", "Move failed; the original file was left in place. See the log for details.");
            return false;
        }
    }

    /// <summary>Confirmation dialog after a drag-move succeeded: [撤销] [确定].</summary>
    private void ShowMovedMessage(string sourcePath, string targetPath, bool isDirectory)
    {
        try
        {
            string name = Path.GetFileName(sourcePath);
            string rel = RelativeFolderPath(targetPath);
            if (rel.Length > 1 && rel[0] == '/') rel = rel.Substring(1);
            string body = isDirectory
                ? Loc.L("已将文件夹「" + name + "」移动到「" + rel + "」。", "Moved folder \"" + name + "\" to \"" + rel + "\".")
                : Loc.L("已将「" + name + "」移动到「" + rel + "」。", "Moved \"" + name + "\" to \"" + rel + "\".");
            body += "\n" + Loc.L("可在左侧目录里继续查看或整理；点「撤销」可移回原处。", "Keep browsing from the left pane; press Undo to move it back.");
            string destination = Path.Combine(targetPath, name);
            // DSP convention: btn1 = left (secondary), btn2 = right (primary).
            UIMessageBox.Show(Loc.L("蓝图已移动", "Blueprint moved"), body,
                Loc.L("撤销", "Undo"), Loc.L("确定", "OK"), 0,
                () => UndoMoved(sourcePath, destination, isDirectory), null);
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Could not show move confirmation: " + e.Message);
        }
    }

    /// <summary>Undo button of the move confirmation: move the item back and reload the listing.</summary>
    private void UndoMoved(string sourcePath, string destination, bool isDirectory)
    {
        try
        {
            if (isDirectory)
            {
                if (Directory.Exists(destination)) Directory.Move(destination, sourcePath);
            }
            else
            {
                if (File.Exists(destination)) File.Move(destination, sourcePath);
            }
            BlueprintPlusPlugin.Log.LogInfo("Blueprint drag move undone: " + destination + " -> " + sourcePath);
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Could not undo blueprint drag move: " + e.Message);
            try
            {
                UIMessageBox.Show(Loc.L("撤销失败", "Undo failed"),
                    Loc.L("无法撤销这次移动，文件仍在目标位置。详情见日志。", "Could not undo the move; the item stays in the target folder. See the log for details."),
                    Loc.L("确定", "OK"), 0);
            }
            catch { }
            return;
        }
        try
        {
            if (_browser != null && _browser.currentDirectoryInfo != null)
                _browser.SetCurrentDirectory(_browser.currentDirectoryInfo.FullName);
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Could not refresh browser after undo: " + e.Message);
        }
    }

    private static void ShowMoveMessage(string zh, string en)
    {
        try
        {
            UIMessageBox.Show("BlueprintPlus", Loc.L(zh, en), Loc.L("确定", "OK"), 1);
        }
        catch (Exception e)
        {
            BlueprintPlusPlugin.Log.LogWarning("Could not show drag move message: " + e.Message);
        }
    }
}
