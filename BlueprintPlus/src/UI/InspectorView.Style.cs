using UnityEngine;
using UnityEngine.UI;

namespace BlueprintPlus.UI;

internal sealed partial class InspectorView
{
    private static readonly Color Ink = new Color(1f, 1f, 1f, .94f);
    private static readonly Color Caption = new Color(1f, 1f, 1f, .84f);
    private static readonly Color Hint = new Color(1f, 1f, 1f, .62f);
    private static readonly Color LimitCaption = new Color(1f, 1f, 1f, .76f);
    private static readonly Color KeyInk = new Color(.42f, .85f, .92f, .95f);
    // UIStationStorage prefab: supplyColor / demandColor / noneSpColor.
    private static readonly Color Supplied = new Color32(0x3C, 0x8B, 0xA6, 255);
    private static readonly Color Requested = new Color32(0xE0, 0x8C, 0x5E, 255);
    private static readonly Color Stored = new Color32(0xB2, 0xB2, 0xB2, 255);

    private static Color ModeColor(ELogisticStorage mode) => mode switch
    {
        ELogisticStorage.Supply => Supplied,
        ELogisticStorage.Demand => Requested,
        ELogisticStorage.None => Stored,
        _ => Caption
    };

    private static void FitOneLine(Text text, int minSize)
    {
        text.resizeTextMaxSize = text.fontSize;
        text.resizeTextMinSize = minSize;
        text.resizeTextForBestFit = true;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
    }

    // Never cover the browser blur or the tool sidebar. Only the native
    // controls themselves and the pointer-over transition paint a background.
    private static RectTransform Divider(Transform parent, float x, float y, float width, float height)
    {
        RectTransform rt = UiKit.Rect("bpto-style-divider", parent, x, y, width, height);
        Image line = rt.gameObject.AddComponent<Image>();
        line.raycastTarget = false;
        line.color = new Color32(167, 233, 255, 20);
        return rt;
    }

    private void AlignInspectorSections()
    {
        // Keep the short-text and author gutters. Use the original inputs,
        // images, colours, masks and focus transitions for every field.
        var version = _inspector.customVersionTextInput?.transform as RectTransform;
        if (version != null) UiKit.PlaceTopLeft(version, 188f, -132f, 70f, 24f);
        var layout = _inspector.thumbLayoutCombo?.transform as RectTransform;
        if (layout != null) layout.sizeDelta = new Vector2(70f, layout.sizeDelta.y);

        // The native dividers sit 10 or 13 units outside their groups. Centre
        // them in the smaller gap instead of drawing over the next title.
        const float y = -InspectorLayout.Gap * .5f;
        foreach (RectTransform group in new[] { _g1, _g2Content, _g4 })
        {
            if (group.Find("div") is RectTransform line)
                line.anchoredPosition = new Vector2(line.anchoredPosition.x, y);
        }
        foreach (RectTransform group in new[] { _sizeRoot, _decorRoot, _recipeRoot, _logisticsRoot, _hintsRoot })
        {
            RectTransform line = Divider(group, 0f, y, -16f, 1f);
            line.anchorMin = Vector2.zero;
            line.anchorMax = Vector2.right;
            line.pivot = new Vector2(.5f, 1f);
        }
    }
}
