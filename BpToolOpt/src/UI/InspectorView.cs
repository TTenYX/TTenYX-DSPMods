using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BpToolOpt.Config;
using BpToolOpt.Core;
using UnityEngine;
using UnityEngine.UI;

namespace BpToolOpt.UI;

internal sealed class FoldHeader
{
    internal RectTransform Root;
    internal Text Arrow;
    internal Text Label;
    internal ConfigEntry<bool> State;

    internal void SetVisible(bool visible)
    {
        if (Root != null && Root.gameObject.activeSelf != visible) Root.gameObject.SetActive(visible);
    }

    internal void SetCollapsed(bool collapsed)
    {
        if (Arrow != null) Arrow.text = collapsed ? "▶" : "▼";
    }
}

/// <summary>
/// Owns the scrollable inspector body, the five collapsible headers and the
/// BpToolOpt-only panels. One instance lives on each UIBlueprintInspector.
/// </summary>
internal sealed partial class InspectorView : MonoBehaviour
{
    internal const float HeaderHeight = 26f;
    // The native description title row is 22px high (label 30px, input starts at -22).
    private const float DescHeaderHeight = 22f;
    private const float DescHeaderHitWidth = 60f;
    private const float PaneGap = 18f;

    private UIBlueprintInspector _inspector;
    private ScrollRect _scroll;
    private RectTransform _pane;
    private Text _textTemplate;
    private InputField _inputTemplate;
    private Button _buttonTemplate;
    private bool _built;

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
        // re-applies folding and the BpToolOpt layout on top of the fresh data.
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

        if (_textTemplate == null || _inputTemplate == null || _buttonTemplate == null ||
            _g1 == null || _g2 == null || _g3 == null || _g4 == null || _descGroup == null)
        {
            BpToolOptPlugin.Log.LogWarning("Inspector UI template references are missing; fold view not built.");
            _built = false;
            enabled = false;
            return;
        }

        CreateScrollView();
        CreateDescriptionHeader();
        CreateFacilitiesWrapperAndHeader();
        _descOriginalTitle = FindLabelObject(_descGroup, true);
        BuildExtraPanels();
    }

    private void CreateScrollView()
    {
        ScrollRect original = _inspector.inspectorScroll;
        if (original == null)
        {
            BpToolOptPlugin.Log.LogWarning("inspectorScroll is missing; fold view not built.");
            throw new InvalidOperationException("inspectorScroll is missing");
        }

        GameObject oldGo = original.gameObject;
        GameObject cloneGo = Instantiate(oldGo, _inspector.rectTrans, false);
        cloneGo.name = "BpToolOpt-panel-scroll";
        var cloneRt = (RectTransform)cloneGo.transform;
        cloneRt.SetAsLastSibling();
        cloneRt.anchorMin = Vector2.zero;
        cloneRt.anchorMax = Vector2.one;
        cloneRt.pivot = new Vector2(0.5f, 0.5f);
        cloneRt.offsetMin = new Vector2(6f, 30f);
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
        // Same 22px row as the vanilla title; title font 12 keeps the text inside
        // the 60px hit area so UXA's "自动填写…" button (placed at x=61 by UXA) is
        // not covered and stays on the same line as "蓝图介绍".
        _descHeader = CreateFoldHeader(_g1, "BpDescHeader", "蓝图介绍", "Blueprint description", ModConfig.CollapseDescription,
            DescHeaderHeight, 12, DescHeaderHitWidth);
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
        header.Arrow = UiKit.Label(_textTemplate, root, "arrow", "▼",
            0f, 0f, 12f, rowHeight, 12, TextAnchor.MiddleCenter,
            new Color(0.42f, 0.85f, 0.92f, 0.95f));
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
        header.Arrow = UiKit.Label(_textTemplate, root, "arrow", "▼",
            0f, 0f, 12f, height, 12, TextAnchor.MiddleCenter,
            new Color(0.42f, 0.85f, 0.92f, 0.95f));
        header.Label = UiKit.Label(_textTemplate, root, "title", Loc.L(zh, en),
            12f, 0f, 360f, height, fontSize, TextAnchor.MiddleLeft,
            new Color(1f, 1f, 1f, 0.94f));
        // ConfigFile.SettingChanged marks the view pending; the next update
        // calls InspectorEnhancer.OnSettingsChanged. This also avoids relying
        // on a specific DSPCore settings-page implementation.
        if (hitWidth > 0f)
        {
            // Only the arrow + title are clickable: other mods (UXA's "自动填写…"
            // button, x=61) share this row, so a full-width hit area would cover it.
            RectTransform hit = UiKit.Rect("hit", root, 0f, 0f, hitWidth, height);
            UiKit.ClickArea(hit.gameObject, () => { state.Value = !state.Value; });
        }
        else
        {
            UiKit.ClickArea(root.gameObject, () => { state.Value = !state.Value; });
        }
        return header;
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
    }

    private void ApplyDescriptionFold()
    {
        bool foldEnabled = ModConfig.EnableFolding.Value;
        _descHeader.SetVisible(foldEnabled);
        if (_descOriginalTitle != null) _descOriginalTitle.SetActive(!foldEnabled);
        if (!foldEnabled)
        {
            _descGroup.gameObject.SetActive(true);
            _descGroup.anchoredPosition = new Vector2(_vanillaDescX, _vanillaDescTop);
            _g1.sizeDelta = new Vector2(_g1.sizeDelta.x, -_vanillaDescTop + _vanillaDescHeight);
            return;
        }

        bool collapsed = ModConfig.CollapseDescription.Value;
        _descHeader.SetCollapsed(collapsed);
        _descHeader.Root.anchoredPosition = new Vector2(0f, _vanillaDescTop);
        if (collapsed)
        {
            _descGroup.gameObject.SetActive(false);
            _g1.sizeDelta = new Vector2(_g1.sizeDelta.x, -_vanillaDescTop + DescHeaderHeight);
        }
        else
        {
            // Do NOT push descGroup down: the header shares the native 22px title
            // row, so UXA's "自动填写…" button (a child of descGroup at the old
            // title row) lands on the same line as 蓝图介绍, exactly like vanilla.
            _descGroup.gameObject.SetActive(true);
            _descGroup.anchoredPosition = new Vector2(_vanillaDescX, _vanillaDescTop);
            _g1.sizeDelta = new Vector2(_g1.sizeDelta.x, -_vanillaDescTop + _vanillaDescHeight);
        }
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
        AppendLayoutBlock(_g1, _g1.sizeDelta.y, ref cursor, ref first);

        LayoutExtraPanels(ref cursor, ref first);

        if (_vanillaG4Active && _g4.sizeDelta.y > 0.5f)
            AppendLayoutBlock(_g4, _g4.sizeDelta.y, ref cursor, ref first);
        AppendLayoutBlock(_g2, _g2.sizeDelta.y, ref cursor, ref first);

        LayoutExtraPanelsAfterFacilities(ref cursor, ref first);

        // group3 has sizeDelta.y == 0 in current builds, but its children
        // overflow below it. Place the footer after the panels and reserve
        // enough room for those visible children to remain reachable.
        AppendLayoutBlock(_g3, _g3.sizeDelta.y, ref cursor, ref first);
        cursor += 120f;

        float height = cursor + 24f;
        _pane.sizeDelta = new Vector2(0f, height);

        // Folding changes the content height; keep the scroll offset instead of
        // snapping back to the top after every layout pass.
        float viewportHeight = _scroll != null && _scroll.viewport != null ? _scroll.viewport.rect.height : 0f;
        float maxOffset = Mathf.Max(0f, height - viewportHeight);
        _pane.anchoredPosition = new Vector2(0f, Mathf.Clamp(scrollOffset, 0f, maxOffset));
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
