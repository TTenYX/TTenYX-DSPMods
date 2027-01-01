using System;
using UnityEngine;
using UnityEngine.UI;

namespace BlueprintPlus.UI;

/// <summary>
/// Small helpers for building BlueprintPlus's panels from the native UI vocabulary.
/// Every cloned control has its runtime listeners cleared and its geometry set explicitly.
/// </summary>
internal static class UiKit
{
    internal static RectTransform Rect(string name, Transform parent, float x, float y, float w, float h)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        PlaceTopLeft(rt, x, y, w, h);
        return rt;
    }

    internal static void PlaceTopLeft(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(w, h);
    }

    internal static void PlaceTopStretch(RectTransform rt, float y, float h)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, y);
        rt.sizeDelta = new Vector2(0f, h);
    }

    internal static void ClearListeners(Selectable selectable)
    {
        if (selectable is Button button) button.onClick.RemoveAllListeners();
        if (selectable is InputField input)
        {
            input.onEndEdit.RemoveAllListeners();
            input.onValueChanged.RemoveAllListeners();
        }
    }

    internal static Text Label(Text template, Transform parent, string name, string text,
        float x, float y, float w, float h, int fontSize = 13,
        TextAnchor alignment = TextAnchor.MiddleLeft, Color? color = null)
    {
        GameObject go = UnityEngine.Object.Instantiate(template.gameObject, parent, false);
        go.name = name;
        go.SetActive(true);
        var rt = (RectTransform)go.transform;
        PlaceTopLeft(rt, x, y, w, h);
        StripLocalizers(go);
        Text label = go.GetComponent<Text>();
        label.text = text ?? "";
        label.font = template.font;
        label.fontSize = fontSize;
        label.alignment = alignment;
        label.supportRichText = false;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.raycastTarget = false;
        label.color = color ?? new Color(1f, 1f, 1f, 0.88f);
        return label;
    }

    internal static InputField Input(InputField template, Transform parent, string name,
        float x, float y, float w, float h)
    {
        GameObject go = UnityEngine.Object.Instantiate(template.gameObject, parent, false);
        go.name = name;
        go.SetActive(true);
        var rt = (RectTransform)go.transform;
        PlaceTopLeft(rt, x, y, w, h);
        var input = go.GetComponent<InputField>();
        ClearListeners(input);
        input.targetGraphic = go.GetComponent<Image>();
        input.interactable = true;
        input.characterLimit = 4;
        input.contentType = InputField.ContentType.IntegerNumber;
        input.lineType = InputField.LineType.SingleLine;
        input.caretWidth = Mathf.Max(1, input.caretWidth);
        input.text = "";
        return input;
    }

    internal static Button Button(Button template, Transform parent, string name, string label,
        float x, float y, float w, float h, Action onClick, int fontSize = 13)
    {
        GameObject go = UnityEngine.Object.Instantiate(template.gameObject, parent, false);
        go.name = name;
        go.SetActive(true);
        var rt = (RectTransform)go.transform;
        PlaceTopLeft(rt, x, y, w, h);
        var button = go.GetComponent<Button>();
        ClearListeners(button);
        button.interactable = true;
        Text text = go.GetComponentInChildren<Text>(true);
        if (text != null)
        {
            text.text = label ?? "";
            text.fontSize = fontSize;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
        }
        if (onClick != null) button.onClick.AddListener(() => onClick());
        return button;
    }

    internal static Button ClickArea(GameObject go, Action onClick)
    {
        var image = go.GetComponent<Image>();
        if (image == null) image = go.AddComponent<Image>();
        image.color = new Color(1f, 1f, 1f, 0f);
        image.raycastTarget = true;
        var button = go.GetComponent<Button>();
        if (button == null) button = go.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.targetGraphic = image;
        button.onClick.RemoveAllListeners();
        if (onClick != null) button.onClick.AddListener(() => onClick());
        return button;
    }

    /// <summary>
    /// Transparent click target that reproduces the native facility tile hover:
    /// blue 30/255 on pointer-over, 10/255 while pressed, 0.3s fade. The base
    /// Image keeps the native blue and the ColorBlock only drives its alpha, so
    /// the tile shows exactly the same tint as UIBlueprintComponentItem's hover.
    /// </summary>
    internal static Button HoverArea(GameObject go, Sprite sprite, Image.Type spriteType, Action onClick)
    {
        var image = go.GetComponent<Image>();
        if (image == null) image = go.AddComponent<Image>();
        image.sprite = sprite;
        image.type = sprite != null ? spriteType : Image.Type.Simple;
        image.color = new Color(0.3537736f, 0.8353952f, 1f, 1f);
        image.raycastTarget = true;
        var button = go.GetComponent<Button>();
        if (button == null) button = go.AddComponent<Button>();
        button.transition = Selectable.Transition.ColorTint;
        button.targetGraphic = image;
        ColorBlock colors = button.colors;
        colors.normalColor = new Color(1f, 1f, 1f, 0f);
        colors.highlightedColor = new Color(1f, 1f, 1f, 30f / 255f);
        colors.pressedColor = new Color(1f, 1f, 1f, 10f / 255f);
        colors.selectedColor = new Color(1f, 1f, 1f, 0f);
        colors.disabledColor = new Color(1f, 1f, 1f, 0f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.3f;
        button.colors = colors;
        button.onClick.RemoveAllListeners();
        if (onClick != null) button.onClick.AddListener(() => onClick());
        return button;
    }

    internal static void StripLocalizers(GameObject go)
    {
        MonoBehaviour[] behaviours = go.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < behaviours.Length; i++)
        {
            MonoBehaviour mb = behaviours[i];
            if (mb == null) continue;
            string n = mb.GetType().Name;
            if (n.IndexOf("Localiz", StringComparison.OrdinalIgnoreCase) >= 0)
                UnityEngine.Object.DestroyImmediate(mb);
        }
    }
}
