using System;
using SorterReverser.Core;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SorterReverser.UI;

internal sealed class InserterPanel : IDisposable
{
    private readonly Action<UIInserterWindow> _click;
    private UIInserterWindow? _window;
    private GameObject? _buttonRoot;
    private Button? _button;
    private Text? _label;
    private Image? _icon;
    private bool _iconOnly;
    private UIMessageBox? _confirmation;
    private bool _dispatchingConfirmation;
    private bool _disposed;

    internal InserterPanel(Action<UIInserterWindow> click)
    {
        _click = click ?? throw new ArgumentNullException(nameof(click));
    }

    internal void Refresh(UIInserterWindow window)
    {
        if (_disposed || window is null)
            return;

        // The original _OnUpdate can close this very window before its postfix runs.
        if (!window || !window.active || !window.gameObject.activeInHierarchy || window.windowTrans == null)
        {
            Hide(window);
            return;
        }

        if (_window is not null && !ReferenceEquals(_window, window))
        {
            DestroyButton();
            CloseConfirmation();
            if (_disposed)
                return;
        }

        var label = _label;
        // An icon-only button has no caption, so the label is not a creation signal.
        if (_button == null || _buttonRoot == null || _buttonRoot.transform.parent != window.windowTrans)
        {
            DestroyButton();
            label = CreateButton(window);
        }

        if (label != null && !_iconOnly)
        {
            string caption = T("反转", "Flip");
            if (label.text != caption)
                label.text = caption;
        }
    }

    internal void Hide(UIInserterWindow window)
    {
        if (_window != null && !ReferenceEquals(_window, window))
            return;

        DestroyButton();
        CloseConfirmation();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        DestroyButton();
        CloseConfirmation();
    }

    internal UIMessageBox ShowConfirmation(string body, int heldItems, Action cancel, Action confirm)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(InserterPanel));
        if (_dispatchingConfirmation)
            throw new InvalidOperationException("The current sorter confirmation is closing.");

        // Show creates a new instance each time. Keep the existing one and its callbacks
        // until it is answered or explicitly closed; do not cancel it inside Show.
        var current = _confirmation;
        if (current != null)
            return current;
        _confirmation = null;

        var group = UIDialogGroup.Instance;
        if (group == null || !group.gameObject.activeInHierarchy)
            throw new InvalidOperationException("The game dialog group is not available.");

        string details = heldItems > 0
            ? T($"反转成功时，这台分拣器手持的 {heldItems} 件物品及其增产点数将永久丢弃。\n筛选条件不会改变。",
                $"On success, the {heldItems} held item(s) and their proliferation points are permanently discarded.\nThe filter stays unchanged.")
            : T("筛选条件不会改变。", "The filter stays unchanged.");

        UIMessageBox? box = null;
        box = UIMessageBox.Show(
            T("反转这台分拣器的方向？", "Reverse this sorter's direction?"),
            body + "\n\n" + details,
            T("取消", "Cancel"), T("确认反转", "Reverse"),
            heldItems > 0 ? UIMessageBox.WARNING : UIMessageBox.QUESTION,
            () => CompleteConfirmation(box, cancel),
            () => CompleteConfirmation(box, confirm));
        if (box == null)
            throw new InvalidOperationException("The game did not create a message box.");
        _confirmation = box;
        return box;
    }

    internal void CloseConfirmation()
    {
        var box = _confirmation;
        if (box == null)
        {
            _confirmation = null;
            return;
        }

        // Close this exact instance (even if another mod's dialog is above it).
        // Button 1 dispatches cancellation and performs the original stack removal.
        try
        {
            box.OnButton1Click();
        }
        finally
        {
            _confirmation = null;
            // Programmatic cleanup must release the owned mask even during UI teardown.
            if (box != null)
            {
                box.gameObject.SetActive(false);
                Object.Destroy(box.gameObject);
            }
        }
    }

    internal static string T(string zh, string en) => Localization.isZHCN ? zh : en;

    internal static void Toast(string zh, string en)
    {
        var root = UIRoot.instance;
        if (root == null)
            return;
        var game = root.uiGame;
        if (game == null || !game.active)
            return;
        var tips = game.generalTips;
        if (tips == null || !tips.inited || !tips.active || tips.tipPanelRect == null || tips.realtimeTipPrefab == null)
            return;

        UIRealtimeTip.Popup(T(zh, en), sound: false);
    }

    private void CompleteConfirmation(UIMessageBox? box, Action response)
    {
        if (box == null || !ReferenceEquals(_confirmation, box))
            return;

        // Original button handlers call us before popping/fading. Consume ownership first
        // so cleanup inside response cannot re-enter the original handler on this box.
        _confirmation = null;
        _dispatchingConfirmation = true;
        try
        {
            response();
        }
        catch (Exception ex)
        {
            // Do not let extension callback failures skip the original PopMessage/FadeOut.
            Debug.LogException(ex);
        }
        finally
        {
            _dispatchingConfirmation = false;
        }
    }

    private Text? CreateButton(UIInserterWindow window)
    {
        var style = window.filterText;
        if (style == null || style.font == null)
            style = window.titleText;
        if (style == null || style.font == null)
        {
            Debug.LogWarning("[SorterReverser] Cannot create the reverse button: the stock panel exposes no usable font.");
            return null;
        }

        var windowTrans = window.windowTrans;
        var windowRect = windowTrans.rect;
        const float height = 24f;

        var root = new GameObject("SorterReverser Reverse Button", typeof(RectTransform));
        root.SetActive(false);
        var rect = (RectTransform)root.transform;
        rect.SetParent(windowTrans, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 0.5f);

        // Sit immediately right of the sorter name, but stay inside the panel and
        // clear of the stock close button at the top-right corner. Long localized
        // titles fall back to an icon-only tag so the label can never collide.
        float left = 0f;
        float centerY = -20f;
        float titleRight = float.NaN;
        string titleInfo = "none";
        var title = window.titleText;
        if (title != null)
        {
            var corners = new Vector3[4];
            var titleRect = (RectTransform)title.transform;
            titleRect.GetWorldCorners(corners);
            var topRight = windowTrans.InverseTransformPoint(corners[2]);
            var bottomLeft = windowTrans.InverseTransformPoint(corners[0]);
            float glyph = title.preferredWidth;
            titleRight = bottomLeft.x + glyph;
            left = titleRight + 10f;
            centerY = (topRight.y + bottomLeft.y) * 0.5f;
            titleInfo = $"title left={bottomLeft.x:F0} glyph={glyph:F0} rect={titleRect.rect.width:F0} " +
                $"cornerRight={topRight.x:F0} pivot={titleRect.pivot.x:F2} ap=({titleRect.anchoredPosition.x:F0},{titleRect.anchoredPosition.y:F0})";
        }
        // left is a window-local x (the window pivot is usually centered), so clamp
        // in that same space instead of treating it as a distance from the left edge.
        float anchorLeft = -windowRect.width * windowTrans.pivot.x;
        var placement = PanelLayout.ReverseButton(anchorLeft, windowRect.width, titleRight);
        left = placement.Left;
        float width = placement.Width;
        bool iconOnly = placement.IconOnly;
        bool clamped = placement.Clamped;
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(left + windowRect.width * windowTrans.pivot.x,
            centerY - windowRect.height * (1f - windowTrans.pivot.y));

        // Copy the "set filter" tag shape so both controls read as the same kind of
        // action, then tint it ourselves for contrast and hover feedback.
        var tagParent = style == window.filterText ? style.transform.parent : null;
        var tag = tagParent == null ? null : tagParent.GetComponent<Image>();
        var tagSprite = tag == null ? null : tag.sprite;
        var background = root.AddComponent<Image>();
        if (tagSprite != null)
        {
            background.sprite = tagSprite;
            background.type = tagSprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
        }
        // Reuse the stock "set filter" background's own tint so the tag matches the
        // original button exactly instead of a hand-picked blue. Fall back to the old
        // vivid blue only when the stock Image is missing.
        Color baseColor = tag != null ? tag.color : new Color(0.13f, 0.56f, 1f, 0.96f);
        background.color = baseColor;

        var button = root.AddComponent<Button>();
        button.targetGraphic = background;
        button.transition = Selectable.Transition.ColorTint;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        var colors = ColorBlock.defaultColorBlock;
        colors.normalColor = Color.white;
        // Stock DSP buttons brighten on hover and settle slightly darker on press; keep
        // the copied rest tint and only scale luminance so the hue never shifts.
        colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
        colors.pressedColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        colors.selectedColor = colors.normalColor;
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        button.onClick.AddListener(OnClick);

        var iconSprite = ReverseIcon();
        if (iconSprite != null)
        {
            var iconObject = new GameObject("Icon", typeof(RectTransform));
            var iconRect = (RectTransform)iconObject.transform;
            iconRect.SetParent(rect, false);
            iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, 0.5f);
            iconRect.pivot = new Vector2(0f, 0.5f);
            iconRect.anchoredPosition = new Vector2(6f, 0f);
            iconRect.sizeDelta = new Vector2(14f, 14f);
            var icon = iconObject.AddComponent<Image>();
            icon.sprite = iconSprite;
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            icon.color = Color.white;
            _icon = icon;
        }

        var labelObject = new GameObject("Label", typeof(RectTransform));
        var labelRect = (RectTransform)labelObject.transform;
        labelRect.SetParent(rect, false);
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(iconSprite == null ? 4f : 23f, 0f);
        labelRect.offsetMax = new Vector2(-3f, 0f);
        var label = labelObject.AddComponent<Text>();
        label.font = style.font;
        label.fontStyle = style.fontStyle;
        label.fontSize = 11;
        label.color = Color.white;
        label.alignment = iconSprite == null ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
        label.supportRichText = false;
        label.raycastTarget = false;
        label.text = T("反转", "Flip");
        if (iconOnly)
            labelObject.SetActive(false);

        _window = window;
        _buttonRoot = root;
        _button = button;
        _label = label;
        _iconOnly = iconOnly;
        root.SetActive(true);
        Debug.Log($"[SorterReverser] Reverse button placed next to the title at x={left:F0}, y={centerY:F0}, size {width:F0}x{height:F0}" +
            $"{(iconOnly ? " (icon only for a long title)" : "")}{(clamped ? " (clamped inside the panel)" : "")}; " +
            $"window={windowRect.width:F0}x{windowRect.height:F0}, " +
            $"tag={(tagSprite == null ? "plain" : tagSprite.name)}, tagColor=({baseColor.r:F3},{baseColor.g:F3},{baseColor.b:F3},{baseColor.a:F3}), " +
            $"icon={(iconSprite == null ? "text only" : iconSprite.name)}, {titleInfo}.");
        return label;
    }

    private static Sprite? ReverseIcon()
    {
        // The stock sign picker exposes SIGNAL-703 as circular arrows, a fitting
        // reverse glyph. Use it only when the data really carries it.
        var direct = LDB.signals?.Select(703);
        if (direct?.iconSprite != null)
            return direct.iconSprite;
        var array = LDB.signals?.dataArray;
        if (array == null)
            return null;
        foreach (var proto in array)
        {
            if (proto?.iconSprite == null)
                continue;
            string path = proto.IconPath ?? string.Empty;
            if (path.IndexOf("703", StringComparison.Ordinal) >= 0)
                return proto.iconSprite;
        }
        return null;
    }

    private void OnClick()
    {
        var window = _window;
        if (!_disposed && !_dispatchingConfirmation && _confirmation == null &&
            window != null && window.active && _button != null && _button.IsActive())
        {
            _click(window);
        }
    }

    private void DestroyButton()
    {
        var button = _button;
        var root = _buttonRoot;
        _window = null;
        _buttonRoot = null;
        _button = null;
        _label = null;
        _icon = null;
        _iconOnly = false;
        if (button != null)
            button.onClick.RemoveListener(OnClick);
        if (root != null)
        {
            // Unity defers Destroy; prevent an old raycast target from surviving this frame.
            root.SetActive(false);
            Object.Destroy(root);
        }
    }
}
