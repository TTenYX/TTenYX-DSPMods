using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ItemExchanger;

/// <summary>
/// Hover help for the MOD-owned top checkbox. Uses the game's native
/// UIButtonTip prefab: black panel, cyan notched border and orange bold title,
/// the same framed helper-tip style shown by the native sandbox mode switch.
/// </summary>
public sealed class ExchangeHoverTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    // UIButtonTip adds 24 logical pixels of horizontal padding to this value.
    private const int TipWidth = 316;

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
        _title = title;
        _body = body;
        CloseTip();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (string.IsNullOrEmpty(_title) || !isActiveAndEnabled)
        {
            return;
        }
        if (_tip != null)
        {
            _tip.gameObject.SetActive(true);
            return;
        }

        try
        {
            _tip = UIButtonTip.Create(false, _title, _body, 8, Vector2.zero, TipWidth,
                                      transform, string.Empty, string.Empty);
            if (_tip == null)
            {
                return;
            }
            RectTransform tipRect = _tip.trans != null ? _tip.trans : _tip.transform as RectTransform;
            RectTransform ownerRect = transform as RectTransform;
            if (tipRect != null && ownerRect != null)
            {
                // Position under the checkbox, aligned a little to its left like
                // the approved preview. Convert logical offsets using the
                // checkbox's own canvas scale so this also works on scaled UI.
                var corners = new Vector3[4];
                ownerRect.GetWorldCorners(corners);
                float left = corners[0].x, bottom = corners[0].y, right = corners[0].x, top = corners[0].y;
                for (int i = 1; i < 4; i++)
                {
                    left = Mathf.Min(left, corners[i].x);
                    right = Mathf.Max(right, corners[i].x);
                    bottom = Mathf.Min(bottom, corners[i].y);
                    top = Mathf.Max(top, corners[i].y);
                }
                float logicalWidth = Mathf.Max(1f, ownerRect.rect.width);
                float scale = (right - left) / logicalWidth;
                tipRect.pivot = new Vector2(0f, 1f);
                tipRect.position = new Vector3(left - 50f * scale, bottom - 12f * scale, tipRect.position.z);
            }
            _tip.gameObject.SetActive(true);
        }
        catch (System.Exception e)
        {
            ItemExchangerPlugin.Log?.LogWarning("ItemExchanger: hover tip failed: " + e.Message);
            _tip = null;
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (_tip != null)
        {
            _tip.gameObject.SetActive(false);
        }
    }

    private void OnDisable()
    {
        if (_tip != null)
        {
            _tip.gameObject.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        CloseTip();
    }

    private void CloseTip()
    {
        if (_tip != null)
        {
            UnityEngine.Object.Destroy(_tip.gameObject);
            _tip = null;
        }
    }
}
