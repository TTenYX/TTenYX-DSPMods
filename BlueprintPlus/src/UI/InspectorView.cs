using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using UnityEngine;
using UnityEngine.UI;

namespace BlueprintPlus.UI;

internal sealed class FoldHeader
{
    internal RectTransform Root;
    internal Image Arrow;
    internal Text Label;
    internal ConfigEntry<bool> State;

    internal void SetVisible(bool visible)
    {
        if (Root != null && Root.gameObject.activeSelf != visible) Root.gameObject.SetActive(visible);
    }

    internal void SetCollapsed(bool collapsed)
    {
        if (Arrow != null) Arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, collapsed ? 0f : -90f);
    }

    internal void SetArrowVisible(bool visible)
    {
        if (Arrow != null && Arrow.gameObject.activeSelf != visible) Arrow.gameObject.SetActive(visible);
    }
}

/// <summary>
/// Owns the scrollable inspector body, the five collapsible headers and the
/// BlueprintPlus-only panels. One instance lives on each UIBlueprintInspector.
/// </summary>
internal sealed partial class InspectorView : MonoBehaviour
{
    internal const float HeaderHeight = 26f;
    private const float ArrowBox = 11f;
    // Native confirm-button blue sampled from UIBlueprintInspector's save/add
    // buttons; the fold arrows use it so they read as part of the same UI.
    private static readonly Color ArrowColor = new Color(0.297f, 0.689f, 1f, 0.95f);
    private static Sprite _arrowSprite;
    private const float DescHeaderHeight = InspectorLayout.DescriptionRow;
    private const float DescHeaderHitWidth = InspectorLayout.DescriptionHit;
    private const float PaneGap = InspectorLayout.Gap;

    private UIBlueprintInspector _inspector;
    private ScrollRect _scroll;
    private RectTransform _pane;
    private Text _textTemplate;
    private InputField _inputTemplate;
    private Button _buttonTemplate;
    private bool _built;
    private Sprite _nativeTileHoverSprite;
    private Image.Type _nativeTileHoverType = Image.Type.Simple;
    private bool _nativeTileHoverResolved;
    private Text _nativeCountTemplate;
    private bool _nativeTipResolved;
    private float _nativeTipDelay = 0.2f;
    private int _nativeTipCorner = 2;
    private Vector2 _nativeTipOffset = Vector2.zero;
    private bool _nativeTipTopLevel;
    private int _nativeTipLevel;

    private RectTransform _g1;
    private RectTransform _g2;
    private RectTransform _g3;
    private RectTransform _g4;
    private RectTransform _descGroup;
    private RectTransform _g2Content;

    private float _vanillaDescX;
    private float _vanillaDescTop = -160f;
    private float _vanillaDescHeight = 42f;
    private float _vanillaG2Height;
    private float _vanillaG3Height;
    private bool _vanillaG4Active;

    private FoldHeader _descHeader;
    private FoldHeader _facilitiesHeader;
    private GameObject _descOriginalTitle;

    internal static InspectorView Ensure(UIBlueprintInspector inspector)
    {
        InspectorView view = inspector.GetComponent<InspectorView>();
        if (view == null) view = inspector.gameObject.AddComponent<InspectorView>();
        return view;
    }

    internal void AfterOpen()
    {
        if (_scroll != null)
        {
            try { _scroll.verticalNormalizedPosition = 1f; } catch { }
        }
    }

    internal void AfterVanillaRefresh()
    {
        if (!_built) Build();
        if (_inspector == null || _g1 == null) return;

        // Every native Refresh recomputes these values. Our own postfix then
        // re-applies folding and the BlueprintPlus layout on top of the fresh data.
        _vanillaDescX = _descGroup.anchoredPosition.x;
        _vanillaDescTop = _descGroup.anchoredPosition.y;
        _vanillaDescHeight = _descGroup.sizeDelta.y;
        _vanillaG2Height = _g2.sizeDelta.y;
        _vanillaG3Height = _g3.sizeDelta.y;
        _vanillaG4Active = _g4.gameObject.activeSelf;

        RefreshAll();
    }

    internal void RefreshFromSettings()
    {
        if (!_built || _inspector == null || !isActiveAndEnabled) return;
        RefreshAll();
    }

    private void Build()
    {
        if (_built) return;
        if (_inspector == null) _inspector = GetComponent<UIBlueprintInspector>();
        if (_inspector == null) return;
        _built = true;
        _g1 = _inspector.group1;
        _g2 = _inspector.group2;
        _g3 = _inspector.group3;
        _g4 = _inspector.group4;
        _descGroup = _inspector.descGroupTrans;
        Transform originalDescLabel = _descGroup.Find("label");
        _textTemplate = originalDescLabel != null
            ? originalDescLabel.GetComponent<Text>()
            : (_inspector.buildingCountText != null ? _inspector.buildingCountText : _inspector.reformCountText);
        _inputTemplate = _inspector.savePathInput;
        _buttonTemplate = _inspector.copyButton;

        if (_textTemplate == null || _inputTemplate == null || _buttonTemplate == null || _inspector.descTextInput == null ||
            _g1 == null || _g2 == null || _g3 == null || _g4 == null || _descGroup == null)
        {
            BlueprintPlusPlugin.Log.LogWarning("Inspector UI template references are missing; fold view not built.");
            _built = false;
            enabled = false;
            return;
        }

        CreateScrollView();
        CreateDescriptionHeader();
        CreateFacilitiesWrapperAndHeader();
        _descOriginalTitle = FindLabelObject(_descGroup, true);
        ResolveNativeTipSettings();
        BuildExtraPanels();
        AlignInspectorSections();
    }

    private void CreateScrollView()
    {
        ScrollRect original = _inspector.inspectorScroll;
        if (original == null)
        {
            BlueprintPlusPlugin.Log.LogWarning("inspectorScroll is missing; fold view not built.");
            throw new InvalidOperationException("inspectorScroll is missing");
        }

        GameObject oldGo = original.gameObject;
        GameObject cloneGo = Instantiate(oldGo, _inspector.rectTrans, false);
        cloneGo.name = "BlueprintPlus-panel-scroll";
        var cloneRt = (RectTransform)cloneGo.transform;
        cloneRt.SetAsLastSibling();
        cloneRt.anchorMin = Vector2.zero;
        cloneRt.anchorMax = Vector2.one;
        cloneRt.pivot = new Vector2(0.5f, 0.5f);
        // Match the native viewport bottom (55 UI units). The fixed delete/save
        // buttons occupy y=20..50; a 30-unit inset lets scrolled rows draw over
        // their top 20 units and (before the geometry fix) intercept their clicks.
        cloneRt.offsetMin = new Vector2(6f, 55f);
        cloneRt.offsetMax = new Vector2(-6f, -30f);

        _scroll = cloneGo.GetComponent<ScrollRect>();
        if (_scroll == null) _scroll = cloneGo.AddComponent<ScrollRect>();
        Transform viewportT = cloneRt.Find("Viewport");
        if (viewportT == null)
        {
            for (int i = 0; i < cloneRt.childCount; i++)
            {
                if (cloneRt.GetChild(i).name == "Viewport") { viewportT = cloneRt.GetChild(i); break; }
            }
        }
        if (viewportT == null)
            throw new InvalidOperationException("cloned ScrollRect has no Viewport");

        var viewportRt = (RectTransform)viewportT;
        viewportRt.anchorMin = Vector2.zero;
        viewportRt.anchorMax = Vector2.one;
        viewportRt.pivot = new Vector2(0f, 1f);
        viewportRt.offsetMin = Vector2.zero;
        viewportRt.offsetMax = Vector2.zero;

        for (int i = viewportT.childCount - 1; i >= 0; i--)
            DestroyImmediate(viewportT.GetChild(i).gameObject);

        _pane = UiKit.Rect("pane", viewportT, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_pane, 0f, 0f);
        _pane.anchoredPosition = Vector2.zero;

        _scroll.viewport = viewportRt;
        _scroll.content = _pane;
        _scroll.horizontal = false;
        _scroll.vertical = true;
        _scroll.movementType = ScrollRect.MovementType.Clamped;
        Scrollbar bar = cloneGo.GetComponentInChildren<Scrollbar>(true);
        if (bar != null && bar.transform.parent != null && bar.transform.parent != viewportT)
        {
            _scroll.verticalScrollbar = bar;
            _scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        }

        ReparentBlock(_g1);
        ReparentBlock(_g2);
        ReparentBlock(_g3);
        ReparentBlock(_g4);

        // Keep the old scroll object out of the draw/raycast path. Its content
        // objects (group1..4) have already moved into the new pane.
        oldGo.SetActive(false);
        _inspector.inspectorScroll = _scroll;
    }

    private void ReparentBlock(RectTransform block)
    {
        block.SetParent(_pane, false);
        block.anchorMin = new Vector2(0f, 1f);
        block.anchorMax = new Vector2(1f, 1f);
        block.pivot = new Vector2(0.5f, 1f);
        block.sizeDelta = new Vector2(0f, block.sizeDelta.y);
    }

    private void CreateDescriptionHeader()
    {
        // The auto-fill button starts at pane x = 12 + 61. Never let the
        // fold listener intercept its left edge, even in the English layout.
        _descHeader = CreateFoldHeader(_g1, "BpDescHeader", "蓝图介绍", "Description", ModConfig.CollapseDescription,
            DescHeaderHeight, Loc.Chinese ? 13 : 11, DescHeaderHitWidth);
        _descHeader.Root.SetAsLastSibling();
        _descHeader.Root.anchorMin = new Vector2(0f, 1f);
        _descHeader.Root.anchorMax = new Vector2(1f, 1f);
        _descHeader.Root.pivot = new Vector2(0.5f, 1f);
        _descHeader.Root.sizeDelta = new Vector2(0f, DescHeaderHeight);
    }

    private void CreateFacilitiesWrapperAndHeader()
    {
        _g2Content = UiKit.Rect("BpFacilitiesContent", _g2, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_g2Content, 0f, 0f);

        // The native title row (label, count, right-click hint) stays in group-2
        // so the fold arrow sits on that same line. Only the rows below it move
        // into the wrapper that the fold hides.
        var children = new List<Transform>();
        for (int i = 0; i < _g2.childCount; i++)
        {
            Transform child = _g2.GetChild(i);
            if (child == _g2Content) continue;
            var rt = child as RectTransform;
            if (rt != null && rt.anchoredPosition.y < -0.5f) children.Add(child);
        }
        for (int i = 0; i < children.Count; i++)
            children[i].SetParent(_g2Content, false);

        _facilitiesHeader = CreateInlineHeader(_g2, "BpFacilitiesHeader", ModConfig.CollapseFacilities);
        _facilitiesHeader.Root.SetAsLastSibling();
    }

    private FoldHeader CreateInlineHeader(Transform parent, string name, ConfigEntry<bool> state)
    {
        const float rowHeight = 24f;
        RectTransform root = UiKit.Rect(name, parent, 0f, 0f, 0f, rowHeight);
        UiKit.PlaceTopStretch(root, 0f, rowHeight);
        var header = new FoldHeader { Root = root, State = state };
        header.Arrow = CreateArrow(root, rowHeight);
        UiKit.ClickArea(root.gameObject, () =>
        {
            state.Value = !state.Value;
        });
        return header;
    }

    private FoldHeader CreateFoldHeader(Transform parent, string name, string zh, string en, ConfigEntry<bool> state,
        float height = HeaderHeight, int fontSize = 13, float hitWidth = 0f)
    {
        RectTransform root = UiKit.Rect(name, parent, 0f, 0f, 0f, height);
        UiKit.PlaceTopStretch(root, 0f, height);

        var header = new FoldHeader { Root = root, State = state };
        header.Arrow = CreateArrow(root, height);
        header.Label = UiKit.Label(_textTemplate, root, "title", Loc.L(zh, en),
            14f, 0f, hitWidth > 0 ? hitWidth - 14f : 360f, height, fontSize, TextAnchor.MiddleLeft, Ink);
        if (hitWidth > 0) FitOneLine(header.Label, 9);
        // ConfigFile.SettingChanged marks the view pending; the next update
        // calls InspectorEnhancer.OnSettingsChanged. This also avoids relying
        // on a specific DSPCore settings-page implementation.
        if (hitWidth > 0f)
        {
            RectTransform hit = UiKit.Rect("hit", root, 0f, 0f, hitWidth, height);
            UiKit.ClickArea(hit.gameObject, () => { state.Value = !state.Value; });
        }
        else
        {
            UiKit.ClickArea(root.gameObject, () => { state.Value = !state.Value; });
        }
        return header;
    }

    /// <summary>
    /// Draws a crisp, font-independent triangle centred on the header row. Using
    /// an Image avoids the glyph-baseline drift that made the old ▼/▶ labels sit
    /// lower than the title (worst on the 24px "Included facilities" row).
    /// </summary>
    private Image CreateArrow(Transform parent, float rowHeight)
    {
        var go = new GameObject("arrow", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        // Centre pivot: the expanded arrow is rotated -90°, and a top-left
        // pivot would swing it out of the 11px box and clip it away.
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(6f, -rowHeight * 0.5f);
        rt.sizeDelta = new Vector2(ArrowBox, ArrowBox);
        var image = go.GetComponent<Image>();
        image.sprite = ArrowSprite;
        image.color = ArrowColor;
        image.preserveAspect = true;
        image.raycastTarget = false;
        return image;
    }

    /// <summary>
    /// Recipe, logistics and belt-marker tiles reuse the native facility tile's
    /// hover skin (sprite + type) so the pointer-over tint matches "Included
    /// facilities" instead of being a custom colour.
    /// </summary>
    private Button CreateTileButton(RectTransform root, Action onClick)
    {
        ResolveNativeTileHoverSkin();
        // Configure the new selectable before its first OnEnable. Otherwise a
        // newly allocated tile fades from opaque white to idle for 0.3 s.
        root.gameObject.SetActive(false);
        Button button = UiKit.HoverArea(root.gameObject, _nativeTileHoverSprite, _nativeTileHoverType, onClick);
        root.gameObject.SetActive(true);
        return button;
    }

    private void ResolveNativeTileHoverSkin()
    {
        if (_nativeTileHoverResolved || _g2Content == null) return;
        UIBlueprintComponentItem item = _g2Content.GetComponentInChildren<UIBlueprintComponentItem>(true);
        if (item == null || item.button == null) return;
        UIButton.Transition[] transitions = item.button.transitions;
        if (transitions == null || transitions.Length == 0 || !(transitions[0].target is Image target)) return;
        _nativeTileHoverSprite = target.sprite;
        _nativeTileHoverType = target.type;
        _nativeTileHoverResolved = true;
    }

    /// <summary>
    /// Recipe, logistics and belt-marker tiles reuse the native facility tile's
    /// tooltip delay, corner and offset. If the native tile is not available
    /// yet, the defaults keep the hover working until the next refresh.
    /// </summary>
    private void ResolveNativeTipSettings()
    {
        if (_nativeTipResolved || _g2Content == null) return;
        UIBlueprintComponentItem item = _g2Content.GetComponentInChildren<UIBlueprintComponentItem>(true);
        if (item == null || item.button == null) return;
        UIButton.TipSettings tips = item.button.tips;
        if (tips.corner == 0) return;
        _nativeTipDelay = tips.delay;
        _nativeTipCorner = tips.corner;
        _nativeTipOffset = tips.offset;
        _nativeTipTopLevel = tips.topLevel;
        _nativeTipLevel = tips.level;
        _nativeTipResolved = true;
    }

    private TileTip CreateTileTip(RectTransform root, RectTransform anchor)
    {
        TileTip tip = root.GetComponent<TileTip>();
        if (tip == null) tip = root.gameObject.AddComponent<TileTip>();
        ResolveNativeTipSettings();
        tip.Configure(anchor, _nativeTipDelay, _nativeTipCorner, _nativeTipOffset, _nativeTipTopLevel, _nativeTipLevel);
        return tip;
    }

    /// <summary>
    /// The native facility count Text carries the game's own font, material and
    /// effects. Belt-marker counts clone this template instead of the regular
    /// description label so their numbers render exactly like "Included facilities".
    /// </summary>
    private Text ResolveNativeCountTemplate()
    {
        if (_nativeCountTemplate != null) return _nativeCountTemplate;
        if (_g2Content == null) return null;
        UIBlueprintComponentItem item = _g2Content.GetComponentInChildren<UIBlueprintComponentItem>(true);
        if (item != null && item.countText != null) _nativeCountTemplate = item.countText;
        return _nativeCountTemplate;
    }

    private static Sprite ArrowSprite
    {
        get
        {
            if (_arrowSprite != null) return _arrowSprite;
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "BlueprintPlus-fold-arrow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color[size * size];
            const int samples = 4;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int inside = 0;
                    for (int sy = 0; sy < samples; sy++)
                    {
                        for (int sx = 0; sx < samples; sx++)
                        {
                            float px = x + (sx + 0.5f) / samples;
                            float py = y + (sy + 0.5f) / samples;
                            // Right-pointing isosceles triangle; 4..28 by 2..30 in
                            // texture pixels, so the 11px Image shows an 8.25x9.6
                            // triangle (same footprint as the old glyph).
                            if (px >= 4f && px <= 28f)
                            {
                                float half = 14f * (28f - px) / 24f;
                                if (Mathf.Abs(py - 16f) <= half) inside++;
                            }
                        }
                    }
                    pixels[y * size + x] = new Color(1f, 1f, 1f, inside / (float)(samples * samples));
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            _arrowSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _arrowSprite.name = "BlueprintPlus-fold-arrow";
            _arrowSprite.hideFlags = HideFlags.HideAndDontSave;
            return _arrowSprite;
        }
    }

    private static GameObject FindLabelObject(Transform parent, bool nonNegativeX)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name != "label") continue;
            var rt = child as RectTransform;
            if (rt == null) continue;
            if (!nonNegativeX || rt.anchoredPosition.x >= 0f) return child.gameObject;
        }
        return null;
    }

    private void RefreshAll()
    {
        UIBlueprintInspector inspector = _inspector;
        BlueprintData blueprint = inspector != null ? inspector.blueprint : null;
        if (blueprint == null) return;

        ApplyDescriptionFold();
        ApplyFacilitiesFold();
        RefreshExtraPanels(blueprint);
        LayoutPane();
        ScheduleDecorTipLayout();
    }

    private void ApplyDescriptionFold()
    {
        bool foldEnabled = ModConfig.EnableFolding.Value;
        bool collapsed = foldEnabled && ModConfig.CollapseDescription.Value;
        _descHeader.SetVisible(foldEnabled);
        if (_descOriginalTitle != null) _descOriginalTitle.SetActive(!foldEnabled);
        _descHeader.SetCollapsed(collapsed);
        _descHeader.Root.anchoredPosition = new Vector2(0f, _vanillaDescTop);
        _descGroup.gameObject.SetActive(!collapsed);
        // Centre the stock 22-unit auto-fill control in the new 28-unit band
        // by moving its native parent, without editing a third-party button.
        const float inset = (DescHeaderHeight - 22f) / 2f;
        _descGroup.anchoredPosition = new Vector2(_vanillaDescX, _vanillaDescTop - inset);
        float height = InspectorLayout.DescriptionHeight(_vanillaDescHeight);
        RectTransform input = (RectTransform)_inspector.descTextInput.transform;
        input.anchoredPosition = new Vector2(input.anchoredPosition.x, inset - InspectorLayout.DescriptionInputTop);
        input.sizeDelta = new Vector2(input.sizeDelta.x, height);
        float used = collapsed ? DescHeaderHeight : InspectorLayout.DescriptionInputTop + height;
        _g1.sizeDelta = new Vector2(_g1.sizeDelta.x, -_vanillaDescTop + used);
    }

    private void ApplyFacilitiesFold()
    {
        bool foldEnabled = ModConfig.EnableFolding.Value;
        _facilitiesHeader.SetVisible(foldEnabled);
        if (!foldEnabled)
        {
            _facilitiesHeader.SetCollapsed(false);
            _g2Content.gameObject.SetActive(true);
            _g2Content.anchoredPosition = Vector2.zero;
            _g2Content.sizeDelta = new Vector2(0f, _vanillaG2Height);
            _g2.sizeDelta = new Vector2(_g2.sizeDelta.x, _vanillaG2Height);
            return;
        }

        bool collapsed = ModConfig.CollapseFacilities.Value;
        _facilitiesHeader.SetCollapsed(collapsed);
        _facilitiesHeader.Root.anchoredPosition = Vector2.zero;
        _g2Content.anchoredPosition = Vector2.zero;
        _g2Content.sizeDelta = new Vector2(0f, _vanillaG2Height);
        if (collapsed)
        {
            _g2Content.gameObject.SetActive(false);
            _g2.sizeDelta = new Vector2(_g2.sizeDelta.x, 24f);
        }
        else
        {
            _g2Content.gameObject.SetActive(true);
            _g2.sizeDelta = new Vector2(_g2.sizeDelta.x, _vanillaG2Height);
        }
    }

    private void LayoutPane()
    {
        if (_pane == null) return;

        float scrollOffset = _pane.anchoredPosition.y;
        float cursor = 0f;
        bool first = true;
        foreach (InspectorSection section in InspectorLayout.SectionOrder)
        {
            if (section == InspectorSection.Foundation && (!_vanillaG4Active || _g4.sizeDelta.y <= 0.5f))
                continue;
            RectTransform block = SectionBlock(section);
            if (block != null) AppendLayoutBlock(block, block.sizeDelta.y, ref cursor, ref first);
        }
        cursor += 120f;

        float height = cursor + 24f;
        _pane.sizeDelta = new Vector2(0f, height);

        // Folding changes the content height; keep the scroll offset instead of
        // snapping back to the top after every layout pass.
        float viewportHeight = _scroll != null && _scroll.viewport != null ? _scroll.viewport.rect.height : 0f;
        float maxOffset = Mathf.Max(0f, height - viewportHeight);
        _pane.anchoredPosition = new Vector2(0f, Mathf.Clamp(scrollOffset, 0f, maxOffset));
    }

    private RectTransform SectionBlock(InspectorSection section)
    {
        switch (section)
        {
            case InspectorSection.Description: return _g1;
            case InspectorSection.Facilities: return _g2;
            case InspectorSection.Foundation: return _g4;
            case InspectorSection.Decorations: return _decorRoot;
            case InspectorSection.Recipes: return _recipeRoot;
            case InspectorSection.BeltMarkers: return _hintsRoot;
            case InspectorSection.Logistics: return _logisticsRoot;
            case InspectorSection.SizeAnchor: return _sizeRoot;
            case InspectorSection.Shortcuts: return _keyHintsRoot;
            case InspectorSection.Share: return _g3;
            default: return null;
        }
    }

    private static void AppendLayoutBlock(RectTransform rt, float height, ref float cursor, ref bool first)
    {
        if (rt == null || !rt.gameObject.activeSelf) return;
        if (!first) cursor += PaneGap;
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -cursor);
        rt.sizeDelta = new Vector2(0f, height);
        cursor += height;
        first = false;
    }
}
