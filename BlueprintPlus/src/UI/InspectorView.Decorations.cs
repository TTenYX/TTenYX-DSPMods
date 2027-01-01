using System;
using System.Collections;
using System.Collections.Generic;
using BlueprintPlus.Config;
using UnityEngine;
using UnityEngine.UI;

namespace BlueprintPlus.UI;

internal sealed class DecorationInspectorEntry
{
    internal string Name;
    internal int ProtoId;
    internal int CountValue;
}

/// <summary>
/// Read-only classification used by BlueprintPlus's inspector additions. A
/// decoration placeholder is deliberately identified by the item-1099 + a
/// four-int parameter vector written by the compatible blueprint format; a
/// normal sand building has no such vector. Unknown decoration prototypes are
/// counted but never offered to a building editor.
/// </summary>
internal static class DecorationInspectorRules
{
    internal static bool IsDecoration(BlueprintBuilding b)
    {
        return b != null && b.itemId == 1099 && b.parameters != null && b.parameters.Length >= 4;
    }

    internal static bool ContainsDecorations(BlueprintBuilding[] buildings)
    {
        if (buildings == null) return false;
        for (int i = 0; i < buildings.Length; i++) if (IsDecoration(buildings[i])) return true;
        return false;
    }

    internal static string DisplayName(BlueprintBuilding b)
    {
        if (b == null) return Loc.L("未知装饰", "Unknown decoration");
        int protoId = b.parameters != null && b.parameters.Length > 0 ? b.parameters[0] : 0;
        try
        {
            if (protoId > 0)
            {
                VegeProto proto = LDB.veges.Select(protoId);
                if (proto != null && !string.IsNullOrEmpty(proto.name)) return proto.name;
            }
        }
        catch { }
        return protoId > 0
            ? Loc.L("装饰 #" + protoId, "Decoration #" + protoId)
            : Loc.L("未知装饰", "Unknown decoration");
    }

    internal static List<DecorationInspectorEntry> Summarize(BlueprintBuilding[] buildings, out int kinds, out int total)
    {
        kinds = 0;
        total = 0;
        var map = new Dictionary<int, DecorationInspectorEntry>();
        if (buildings != null)
        {
            for (int i = 0; i < buildings.Length; i++)
            {
                BlueprintBuilding b = buildings[i];
                if (!IsDecoration(b)) continue;
                int protoId = b.parameters != null && b.parameters.Length > 0 ? b.parameters[0] : 0;
                if (!map.TryGetValue(protoId, out DecorationInspectorEntry entry))
                {
                    entry = new DecorationInspectorEntry { ProtoId = protoId, Name = DisplayName(b), CountValue = 0 };
                    map[protoId] = entry;
                }
                entry.CountValue++;
                total++;
            }
        }
        var tmp = new List<DecorationInspectorEntry>(map.Values);
        tmp.Sort((a, b) =>
        {
            int c = b.CountValue.CompareTo(a.CountValue);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.Name, b.Name);
            return c != 0 ? c : a.ProtoId.CompareTo(b.ProtoId);
        });
        var result = new List<DecorationInspectorEntry>(tmp.Count);
        for (int i = 0; i < tmp.Count; i++)
        {
            result.Add(tmp[i]);
        }
        kinds = result.Count;
        return result;
    }
}

/// <summary>
/// Hover text for the read-only decoration section. Mirrors the existing
/// CheatEnabler sandbox-vegetation tooltip: title is the prototype name,
/// body is the acquisition source (decoration doodad, or planet themes for
/// natural vegetation) followed by the prototype description.
/// </summary>
internal static class DecorationTooltipRules
{
    internal static VegeProto Proto(int protoId)
    {
        try { return protoId > 0 && LDB.veges != null ? LDB.veges.Select(protoId) : null; }
        catch { return null; }
    }

    internal static string Title(VegeProto proto, string fallback)
    {
        try
        {
            if (proto != null && !string.IsNullOrEmpty(proto.name)) return proto.name;
        }
        catch { }
        return fallback;
    }

    internal static string Body(VegeProto proto, int protoId)
    {
        string source = Loc.L("未标注", "Unmarked");
        try
        {
            if (proto != null && proto.Type == EVegeType.Decoration) source = DecorationSource(protoId);
            else if (proto != null) source = PlanetSource(protoId);
        }
        catch { }
        string text = string.Format(Loc.L("来源：{0}", "Source: {0}"), source);
        try
        {
            string description = proto != null && !string.IsNullOrEmpty(proto.Description) ? proto.Description.Translate() : null;
            if (!string.IsNullOrEmpty(description)) text += "\n" + description;
        }
        catch { }
        return text;
    }

    private static string DecorationSource(int protoId)
    {
        DoodadProto[] doodads = LDB.doodads != null ? LDB.doodads.dataArray : null;
        if (doodads != null)
        {
            var names = new List<string>();
            for (int i = 0; i < doodads.Length; i++)
            {
                DoodadProto doodad = doodads[i];
                if (doodad == null || doodad.DecorationVegeIds == null || doodad.DecorationCounts == null) continue;
                int count = Math.Min(doodad.DecorationVegeIds.Length, doodad.DecorationCounts.Length);
                for (int j = 0; j < count; j++)
                {
                    if (doodad.DecorationVegeIds[j] != protoId || doodad.DecorationCounts[j] <= 0) continue;
                    string name = doodad.Name.Translate();
                    if (!string.IsNullOrEmpty(name) && !names.Contains(name)) names.Add(name);
                    break;
                }
            }
            if (names.Count > 0) return string.Join(Loc.Chinese ? "、" : ", ", names);
        }
        return Loc.L("未标注", "Unmarked");
    }

    private static string PlanetSource(int protoId)
    {
        ThemeProto[] themes = LDB.themes != null ? LDB.themes.dataArray : null;
        if (themes != null)
        {
            var names = new List<string>();
            for (int i = 0; i < themes.Length; i++)
            {
                ThemeProto theme = themes[i];
                if (theme == null) continue;
                if (!Contains(theme.Vegetables0, protoId) && !Contains(theme.Vegetables1, protoId) &&
                    !Contains(theme.Vegetables2, protoId) && !Contains(theme.Vegetables3, protoId) &&
                    !Contains(theme.Vegetables4, protoId) && !Contains(theme.Vegetables5, protoId))
                    continue;
                string name = theme.DisplayName.Translate();
                if (!string.IsNullOrEmpty(name) && !names.Contains(name)) names.Add(name);
            }
            if (names.Count > 0) return string.Join(Loc.Chinese ? "、" : ", ", names);
        }
        return Loc.L("未标注", "Unmarked");
    }

    private static bool Contains(int[] values, int id)
    {
        if (values == null) return false;
        for (int i = 0; i < values.Length; i++) if (values[i] == id) return true;
        return false;
    }
}

internal sealed partial class InspectorView
{
    private sealed class DecorChip
    {
        internal Button Root;
        internal Image Icon;
        internal Text Count;
    }

    private RectTransform _decorRoot;
    private RectTransform _decorBody;
    private FoldHeader _decorHeader;
    private Text _decorCount;
    private readonly List<DecorChip> _decorChips = new List<DecorChip>();
    private Coroutine _decorTipLayout;
    private const float DecorTipWidth = 440f;

    private void BuildDecorPanel()
    {
        _decorRoot = UiKit.Rect("BpDecorationPanel", _pane, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_decorRoot, 0f, 0f);
        _decorHeader = CreateFoldHeader(_decorRoot, "BpDecorationHeader", "装饰物与植被", "Decor & plants", ModConfig.CollapseDecorations);
        _decorHeader.Root.SetAsFirstSibling();
        _decorCount = UiKit.Label(_textTemplate, _decorHeader.Root, "count", "",
            164f, 0f, 160f, HeaderHeight, 13, TextAnchor.MiddleLeft, new Color(0.40f, 0.87f, 0.92f, 0.95f));
        // Read-only cue: deliberately no button, no template click area, no context menu.
        UiKit.Label(_textTemplate, _decorHeader.Root, "readonly",
            Loc.L("只读 · 不参与设施编辑", "Read-only"),
            270f, 0f, 108f, HeaderHeight, 12, TextAnchor.MiddleRight, new Color(1f, 1f, 1f, 0.55f));
        _decorBody = UiKit.Rect("body", _decorRoot, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_decorBody, -HeaderHeight, 0f);
    }

    private DecorChip CreateDecorChip()
    {
        var chip = new DecorChip();
        chip.Root = UiKit.Button(_buttonTemplate, _decorBody, "decor-tile", "", 12f, 0f, 46f, 46f, null, 13);
        chip.Root.interactable = false;
        chip.Root.transition = Selectable.Transition.None;
        Image background = chip.Root.GetComponent<Image>();
        if (background != null)
        {
            // Keep an invisible raycast target so the cloned UIButton still
            // receives hover events and can show its tip.
            background.color = new Color(1f, 1f, 1f, 0f);
            background.raycastTarget = true;
        }
        UIButton uiTip = chip.Root.GetComponent<UIButton>();
        if (uiTip == null) uiTip = chip.Root.gameObject.AddComponent<UIButton>();
        uiTip.button = chip.Root;
        uiTip.transitions = new UIButton.Transition[0];
        uiTip.audios = default(UIButton.AudioSettings);
        Transform root = chip.Root.transform;
        for (int i = 0; i < root.childCount; i++) root.GetChild(i).gameObject.SetActive(false);
        var iconGo = new GameObject("icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(root, false);
        var iconRt = (RectTransform)iconGo.transform;
        UiKit.PlaceTopLeft(iconRt, 2f, -2f, 42f, 42f);
        chip.Icon = iconGo.GetComponent<Image>();
        chip.Icon.raycastTarget = false;
        chip.Icon.preserveAspect = true;
        chip.Icon.color = new Color(1f, 1f, 1f, 0f);
        chip.Count = UiKit.Label(_textTemplate, root, "count", "", 20f, -27f, 24f, 16f, 13,
            TextAnchor.LowerRight, new Color(0.382f, 0.8455f, 1f, 0.86f));
        chip.Count.raycastTarget = false;
        UiKit.StripLocalizers(chip.Count.gameObject);
        _decorChips.Add(chip);
        return chip;
    }

    private void RefreshDecorPanel(BlueprintData blueprint)
    {
        if (!ModConfig.DecorationBlueprint.Value || blueprint == null || blueprint.buildings == null)
        {
            if (_decorRoot.gameObject.activeSelf) _decorRoot.gameObject.SetActive(false);
            return;
        }
        List<DecorationInspectorEntry> entries = DecorationInspectorRules.Summarize(blueprint.buildings, out int kindCount, out int totalCount);
        if (entries.Count == 0)
        {
            if (_decorRoot.gameObject.activeSelf) _decorRoot.gameObject.SetActive(false);
            return;
        }
        if (!_decorRoot.gameObject.activeSelf) _decorRoot.gameObject.SetActive(true);
        _decorCount.text = Loc.L(kindCount + " 种 / " + totalCount + " 个", kindCount + " kinds / " + totalCount + " total");
        const float tile = InspectorLayout.Cell;
        const int columns = InspectorLayout.Columns;
        for (int i = 0; i < entries.Count; i++)
        {
            DecorChip chip = i < _decorChips.Count ? _decorChips[i] : CreateDecorChip();
            if (!chip.Root.gameObject.activeSelf) chip.Root.gameObject.SetActive(true);
            int protoId = entries[i].ProtoId;
            VegeProto proto = DecorationTooltipRules.Proto(protoId);
            Sprite sprite = null;
            try { if (proto != null) sprite = proto.iconSprite; }
            catch { }
            chip.Icon.sprite = sprite;
            chip.Icon.color = sprite != null ? Color.white : new Color(1f, 1f, 1f, 0f);
            chip.Count.text = entries[i].CountValue.ToString();
            UiKit.PlaceTopLeft((RectTransform)chip.Root.transform,
                12f + (i % columns) * tile, -4f - (i / columns) * tile, tile, tile);
            ApplyDecorTip(chip.Root, proto, entries[i]);
        }
        for (int i = entries.Count; i < _decorChips.Count; i++)
            if (_decorChips[i].Root.gameObject.activeSelf) _decorChips[i].Root.gameObject.SetActive(false);

        int rows = InspectorLayout.Rows(entries.Count, columns);
        float bodyHeight = rows * tile + 4f;
        // Shared ApplyPanelFold handles EnableFolding=false and collapsed state.
        ApplyPanelFold(_decorRoot, _decorHeader, _decorBody, ModConfig.CollapseDecorations, bodyHeight);
    }

    private static void ApplyDecorTip(Button root, VegeProto proto, DecorationInspectorEntry entry)
    {
        if (root == null) return;
        UIButton tip = root.GetComponent<UIButton>();
        if (tip == null) return;
        UIButton.TipSettings tips = tip.tips;
        tips.topLevel = false;
        tips.simpleGeneralTipPrefab = null;
        tips.itemId = 0;
        tips.itemCount = 0;
        tips.itemInc = 0;
        tips.type = UIButton.ItemTipType.None;
        tips.tipSprite = null;
        tips.tipTitle = DecorationTooltipRules.Title(proto, entry.Name);
        tips.tipText = DecorationTooltipRules.Body(proto, entry.ProtoId);
        tips.corner = 8;
        tips.level = 0;
        tips.delay = 0.25f;
        tips.width = (int)DecorTipWidth;
        tips.offset = Vector2.zero;
        tip.tips = tips;
        tip.tipTitleFormatString = "";
        tip.tipTextFormatString = "";
        tip.CloseTip();
    }

    private void ScheduleDecorTipLayout()
    {
        if (!_built || _inspector == null || !isActiveAndEnabled || _decorChips.Count == 0) return;
        if (_decorTipLayout == null) _decorTipLayout = StartCoroutine(RefreshDecorTipLayoutNextFrame());
    }

    private void OnDisable()
    {
        // Closing the inspector deactivates the GameObject before the coroutine
        // resumes. Release the pending layout so a quick reopen can schedule it again.
        if (_decorTipLayout == null) return;
        StopCoroutine(_decorTipLayout);
        _decorTipLayout = null;
    }

    private IEnumerator RefreshDecorTipLayoutNextFrame()
    {
        yield return null;
        _decorTipLayout = null;
        try { RefreshDecorTipCorners(); }
        catch (Exception e) { BlueprintPlusPlugin.Log.LogWarning("[DecorationBlueprint] Inspector tooltip layout failed: " + e.Message); }
    }

    /// <summary>
    /// Native UIButtonTip auto-sizes a single line when width is zero, so a long
    /// description grows past the right edge of the screen. We use a fixed 440px
    /// content width (the native tip wraps and grows vertically) and pick a corner
    /// anchor from the tile's real screen rectangle: prefer above, flip to the
    /// other horizontal side when near a screen edge, drop below when near the top.
    /// </summary>
    private void RefreshDecorTipCorners()
    {
        if (_inspector == null || _decorChips.Count == 0) return;
        float screenW = Mathf.Max(1f, Screen.width);
        float screenH = Mathf.Max(1f, Screen.height);
        const float margin = 10f;
        float contentWidth = Mathf.Min(DecorTipWidth, Mathf.Max(240f, screenW - 2f * margin - 24f));
        Vector3[] corners = new Vector3[4];
        for (int i = 0; i < _decorChips.Count; i++)
        {
            DecorChip chip = _decorChips[i];
            if (chip == null || chip.Root == null || !chip.Root.gameObject.activeInHierarchy) continue;
            UIButton tip = chip.Root.GetComponent<UIButton>();
            if (tip == null) continue;
            var rt = (RectTransform)chip.Root.transform;
            rt.GetWorldCorners(corners);
            float left = float.MaxValue, right = float.MinValue, top = float.MinValue, bottom = float.MaxValue;
            for (int k = 0; k < 4; k++)
            {
                // Overlay canvas world coordinates are not screen pixels; UIRoot's
                // helper applies the canvas camera (and its scaling) for us.
                Vector2 p = UIRoot.WorldToScreenPoint(corners[k]);
                if (p.x < left) left = p.x;
                if (p.x > right) right = p.x;
                if (p.y < bottom) bottom = p.y;
                if (p.y > top) top = p.y;
            }
            UIButton.TipSettings tips = tip.tips;
            float titleW = string.IsNullOrEmpty(tips.tipTitle) ? 0f : tips.tipTitle.Length * 20f;
            float actualW = Mathf.Max(contentWidth, titleW) + 24f;
            float centerX = (left + right) * 0.5f;
            bool fitsRight = centerX + actualW * 0.5f <= screenW - margin;
            bool fitsLeft = centerX - actualW * 0.5f >= margin;
            int horizontal = 0; // 0 = centred, -1 = tip extends left, +1 = tip extends right
            if (!fitsRight && fitsLeft) horizontal = -1;
            else if (!fitsLeft && fitsRight) horizontal = 1;
            else if (!fitsRight && !fitsLeft) horizontal = centerX > screenW * 0.5f ? -1 : 1;

            string body = tips.tipText ?? "";
            int lines = 0;
            string[] raw = body.Split('\n');
            for (int k = 0; k < raw.Length; k++)
                lines += Mathf.Max(1, Mathf.CeilToInt(raw[k].Length / 25f));
            float estH = Mathf.Clamp(38f + lines * 24f + 20f, 80f, 480f);
            bool fitsAbove = top - margin >= estH;
            bool fitsBelow = screenH - bottom - margin >= estH;

            int corner;
            if (fitsAbove)
                corner = horizontal < 0 ? 7 : (horizontal > 0 ? 9 : 8);
            else if (fitsBelow)
                corner = horizontal < 0 ? 1 : (horizontal > 0 ? 3 : 2);
            else
                corner = horizontal < 0 ? 4 : (horizontal > 0 ? 6 : 5);

            if (Mathf.Abs(tips.width - contentWidth) > 0.01f || tips.corner != corner)
            {
                tips.width = (int)contentWidth;
                tips.corner = corner;
                tip.tips = tips;
                tip.CloseTip();
            }
        }
    }
}
