using UnityEngine;
using UnityEngine.EventSystems;

namespace ItemExchanger;

/// <summary>
/// Hover help for the MOD-owned monitor header. Uses the game's native
/// UIButtonTip prefab: black panel, cyan notched border and orange bold title,
/// the same framed helper-tip style shown by the native sandbox mode switch.
/// </summary>
public sealed class ExchangeHoverTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    // UIButtonTip adds 24 logical pixels of horizontal padding to this value.
    private const int TipWidth = 316;
    private const float Gap = 7f, RightInset = 2f, ScreenMargin = 8f;

    private readonly Vector3[] _ownerCorners = new Vector3[4];
    private UIButtonTip _tip;
    private string _title = string.Empty;
    private string _body = string.Empty;

    public void Configure(string title, string body)
    {
        title = title ?? string.Empty;
        body = body ?? string.Empty;
        if (_title == title && _body == body)
        {
            return;
        }
        bool wasVisible = _tip != null && _tip.gameObject.activeSelf;
        _title = title;
        _body = body;
        CloseTip();
        if (wasVisible) ShowTip();
    }

    public void OnPointerEnter(PointerEventData eventData) => ShowTip();

    private void ShowTip()
    {
        if (string.IsNullOrEmpty(_title) || !isActiveAndEnabled)
        {
            return;
        }

        try
        {
            if (_tip == null)
            {
                _tip = UIButtonTip.Create(false, _title, _body, 8, Vector2.zero, TipWidth,
                                          transform, string.Empty, string.Empty);
                if (_tip == null) return;
                _tip.trans.pivot = new Vector2(0f, 1f);
            }
            _tip.gameObject.SetActive(PlaceTip());
        }
        catch (System.Exception e)
        {
            CloseTip();
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: hover tip failed: " + e.Message);
        }
    }

    private bool PlaceTip()
    {
        var tipRect = _tip.trans;
        if (tipRect == null || !(tipRect.parent is RectTransform layer) || !(transform is RectTransform owner))
            return false;

        // Both nodes share the overlay canvas, but UIButtonTip moves its node
        // to the full-canvas Button Tips layer. Use that layer's coordinate
        // space for the anchor and viewport instead of caching world position.
        owner.GetWorldCorners(_ownerCorners);
        var first = layer.InverseTransformPoint(_ownerCorners[0]);
        float left = first.x, right = first.x, bottom = first.y, top = first.y;
        for (int i = 1; i < _ownerCorners.Length; ++i)
        {
            var corner = layer.InverseTransformPoint(_ownerCorners[i]);
            left = Mathf.Min(left, corner.x); right = Mathf.Max(right, corner.x);
            bottom = Mathf.Min(bottom, corner.y); top = Mathf.Max(top, corner.y);
        }

        Rect viewport = layer.rect, box = tipRect.rect;
        if (right < viewport.xMin || left > viewport.xMax || top < viewport.yMin || bottom > viewport.yMax ||
            viewport.width <= 2f * ScreenMargin || viewport.height <= 2f * ScreenMargin ||
            box.width <= 0f || box.height <= 0f)
            return false;

        float minX = viewport.xMin + ScreenMargin, maxX = viewport.xMax - ScreenMargin;
        float minY = viewport.yMin + ScreenMargin, maxY = viewport.yMax - ScreenMargin;
        float scale = Mathf.Min(1f, Mathf.Min((maxX - minX) / box.width, (maxY - minY) / box.height));
        Vector3 targetScale = new Vector3(scale, scale, 1f);
        if (tipRect.localScale != targetScale) tipRect.localScale = targetScale;

        float width = box.width * scale, height = box.height * scale;
        float y = bottom - Gap;
        // Prefer below-and-left, as in the preview; flip above at the bottom edge.
        if (y - height < minY && maxY - top > bottom - minY)
            y = top + Gap + height;
        var position = tipRect.localPosition;
        var placed = new Vector3(
            Mathf.Clamp(right + RightInset - width, minX, Mathf.Max(minX, maxX - width)),
            Mathf.Clamp(y, Mathf.Min(maxY, minY + height), maxY), position.z);
        if (position != placed) tipRect.localPosition = placed;
        return true;
    }

    private void LateUpdate()
    {
        if (_tip != null && _tip.gameObject.activeSelf && !PlaceTip()) HideTip();
    }

    public void OnPointerExit(PointerEventData eventData) => HideTip();

    private void OnDisable() => HideTip();

    private void HideTip()
    {
        if (_tip != null) _tip.gameObject.SetActive(false);
    }

    private void OnDestroy() => CloseTip();

    private void CloseTip()
    {
        if (_tip != null)
        {
            _tip.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(_tip.gameObject);
            _tip = null;
        }
    }
}
