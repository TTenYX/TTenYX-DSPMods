using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BlueprintPlus.Config;
using BlueprintPlus.Core;
using BlueprintPlus.Data;
using UnityEngine;
using UnityEngine.UI;

namespace BlueprintPlus.UI;

internal sealed partial class InspectorView
{
    private const float SizeBodyHeight = InspectorLayout.SizeHeight;
    private const float TileHeight = InspectorLayout.Cell;

    private static readonly byte[] AnchorData = { 3, 13, 1, 23, 2, 20, 4, 10, 0 };
    private static readonly string[] AnchorGlyphs = { "↖", "↑", "↗", "←", "●", "→", "↙", "↓", "↘" };

    private RectTransform _sizeRoot;
    private RectTransform _sizeBody;
    private FoldHeader _sizeHeader;
    private InputField _widthInput;
    private InputField _heightInput;
    private Button[] _anchorButtons;
    private Image[] _anchorImages;
    private Text[] _anchorTexts;

    private RectTransform _logisticsRoot;
    private RectTransform _logisticsBody;
    private FoldHeader _logisticsHeader;
    private readonly List<LogisticsTile> _logisticsTiles = new List<LogisticsTile>();

    private RectTransform _hintsRoot;
    private RectTransform _hintsBody;
    private FoldHeader _hintsHeader;
    private readonly List<HintTile> _hintTiles = new List<HintTile>();
    private RectTransform _keyHintsRoot;
    private RectTransform _keyHintsBody;
    private FoldHeader _keyHintsHeader;
    private float _keyHintsHeight;
    private readonly Text[] _keyHintDescs = new Text[15];
    private readonly Text[] _keyHintKeys = new Text[15];
    private readonly RectTransform[] _keyHintDividers = new RectTransform[15];
    private Text _keyHintFooter;
    private string _keyHintSignature;
    private RectTransform _recipeRoot;
    private RectTransform _recipeBody;
    private FoldHeader _recipeHeader;
    private readonly List<RecipeTile> _recipeTiles = new List<RecipeTile>();
    private Sprite _selectRecipeSprite;

    private static readonly string[][] KeyHintRowsZh =
    {
        new[] { "J", "切换蓝图上帝视角" },
        new[] { "Ctrl+T", "锁定经度" },
        new[] { "Ctrl+G", "锁定纬度" },
        new[] { "Ctrl+B", "设定网格捕捉偏移" },
        new[] { "Shift+T", "经向镜像" },
        new[] { "Shift+G", "纬向镜像" },
        new[] { "Ctrl+Z", "撤销" },
        new[] { "Shift+Z", "重做" },
        new[] { "F3", "切换框选拆除（先进入拆除模式）" },
        new[] { "Ctrl+X", "删除蓝图选区内的建筑与植被" },
        new[] { "Alt+A", "全选蓝图建筑、装饰物与植被" },
        new[] { "Ctrl+H", "选区建筑批量设置" },
        new[] { "Alt+R", "手植 90° 步进（植被/矿脉）" },
        new[] { "Ctrl+O", "开关快速蓝图库" },
        new[] { "Shift+左键", "复制装饰/植被保留原大小与朝向" },
    };

    private static readonly string[][] KeyHintRowsEn =
    {
        new[] { "J", "Toggle blueprint god view" },
        new[] { "Ctrl+T", "Lock longitude" },
        new[] { "Ctrl+G", "Lock latitude" },
        new[] { "Ctrl+B", "Set grid snap offset" },
        new[] { "Shift+T", "Mirror along longitude" },
        new[] { "Shift+G", "Mirror along latitude" },
        new[] { "Ctrl+Z", "Undo" },
        new[] { "Shift+Z", "Redo" },
        new[] { "F3", "Toggle drag remove (enter dismantle mode first)" },
        new[] { "Ctrl+X", "Dismantle selected blueprint buildings & vegetation" },
        new[] { "Alt+A", "Select all blueprint buildings, decorations & vegetation" },
        new[] { "Ctrl+H", "Batch settings for selection" },
        new[] { "Alt+R", "Step-rotate hand-planted vegetation/veins by 90°" },
        new[] { "Ctrl+O", "Toggle quick blueprint library" },
        new[] { "Shift+LMB", "Copy decoration/vegetation with original scale & yaw" },
    };

    private sealed class LogisticsTile
    {
        internal RectTransform Root;
        internal Image Icon;
        internal Text LocalText;
        internal Text RemoteText;
        internal Text LimitText;
        internal Text LimitCaption;
        internal Button Button;
        internal TileTip Tip;
        internal int BuildingIndex;
        internal int SlotId;
        internal int ItemId;
    }

    private sealed class HintTile
    {
        internal RectTransform Root;
        internal Image Icon;
        internal Text CountText;
        internal Button Button;
        internal TileTip Tip;
        internal int SignalId;
        internal int Count;
    }

    private sealed class RecipeTile
    {
        internal RectTransform Root;
        internal Image Icon;
        internal Button Button;
        internal TileTip Tip;
        internal int RecipeId;
        internal ERecipeType Filter;
    }

    private struct LogisticsRecord
    {
        internal int BuildingIndex;
        internal int SlotId;
        internal int ItemId;
        internal int ItemCountMax;
        internal ELogisticStorage Local;
        internal ELogisticStorage Remote;
        internal bool IsStellar;
    }

    private struct HintRecord
    {
        internal int SignalId;
        internal int Count;
    }

    private void BuildExtraPanels()
    {
        BuildSizePanel();
        BuildDecorPanel();
        BuildRecipePanel();
        BuildLogisticsPanel();
        BuildHintsPanel();
        BuildKeyHintsPanel();
    }

    private void BuildSizePanel()
    {
        _sizeRoot = UiKit.Rect("BpSizePanel", _pane, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_sizeRoot, 0f, 0f);
        _sizeHeader = CreateFoldHeader(_sizeRoot, "BpSizeHeader", "蓝图大小和锚点", "Blueprint size & anchor", ModConfig.CollapseSizeAnchor);
        _sizeHeader.Root.SetAsFirstSibling();

        _sizeBody = UiKit.Rect("body", _sizeRoot, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_sizeBody, -HeaderHeight, SizeBodyHeight);

        Divider(_sizeBody, 202f, -10f, 1f, 72f);
        UiKit.Label(_textTemplate, _sizeBody, "width-label", Loc.L("宽度", "Width"),
            12f, -15f, 44f, 26f, 13, TextAnchor.MiddleLeft, Caption);
        _widthInput = UiKit.Input(_inputTemplate, _sizeBody, "width-input", InspectorLayout.SizeInputX, -15f, InspectorLayout.SizeInputWidth, 26f);
        _widthInput.onEndEdit.AddListener(OnWidthEdited);

        UiKit.Label(_textTemplate, _sizeBody, "height-label", Loc.L("高度", "Height"),
            12f, -51f, 44f, 26f, 13, TextAnchor.MiddleLeft, Caption);
        _heightInput = UiKit.Input(_inputTemplate, _sizeBody, "height-input", InspectorLayout.SizeInputX, -51f, InspectorLayout.SizeInputWidth, 26f);
        _heightInput.onEndEdit.AddListener(OnHeightEdited);

        UiKit.Label(_textTemplate, _sizeBody, "anchor-label", Loc.L("锚点", "Anchor"),
            224f, -33f, 54f, 26f, 13, TextAnchor.MiddleLeft, Caption);

        _anchorButtons = new Button[9];
        _anchorImages = new Image[9];
        _anchorTexts = new Text[9];
        for (int i = 0; i < 9; i++)
        {
            int index = i;
            Button button = UiKit.Button(_buttonTemplate, _sizeBody, "anchor-" + i, AnchorGlyphs[i],
                InspectorLayout.AnchorX + (i % 3) * InspectorLayout.AnchorPitch,
                -InspectorLayout.AnchorY - (i / 3) * InspectorLayout.AnchorPitch,
                InspectorLayout.AnchorSide, InspectorLayout.AnchorSide, null, 15);
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => OnAnchorClicked(index));
            _anchorButtons[i] = button;
            _anchorImages[i] = button.GetComponent<Image>();
            _anchorTexts[i] = button.GetComponentInChildren<Text>(true);
        }
    }

    private void BuildLogisticsPanel()
    {
        _logisticsRoot = UiKit.Rect("BpLogisticsPanel", _pane, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_logisticsRoot, 0f, 0f);
        _logisticsHeader = CreateFoldHeader(_logisticsRoot, "BpLogisticsHeader", "物流", "Logistics", ModConfig.CollapseLogistics);
        _logisticsHeader.Root.SetAsFirstSibling();
        _logisticsBody = UiKit.Rect("body", _logisticsRoot, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_logisticsBody, -HeaderHeight, 0f);
    }

    private void BuildRecipePanel()
    {
        _recipeRoot = UiKit.Rect("BpRecipePanel", _pane, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_recipeRoot, 0f, 0f);
        _recipeHeader = CreateFoldHeader(_recipeRoot, "BpRecipeHeader", "配方", "Recipes", ModConfig.CollapseRecipe);
        _recipeHeader.Root.SetAsFirstSibling();
        UiKit.Label(_textTemplate, _recipeHeader.Root, "hint", Loc.L("左键点击更改配方", "Left-click to change recipe"),
            158f, 0f, 214f, HeaderHeight, 12, TextAnchor.MiddleRight, Hint);
        _recipeBody = UiKit.Rect("body", _recipeRoot, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_recipeBody, -HeaderHeight, 0f);
        _selectRecipeSprite = Resources.Load<Sprite>("ui/textures/sprites/icons/select-recipe");
    }

    private void BuildHintsPanel()
    {
        _hintsRoot = UiKit.Rect("BpHintsPanel", _pane, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_hintsRoot, 0f, 0f);
        _hintsHeader = CreateFoldHeader(_hintsRoot, "BpHintsHeader", "传送带标记", "Belt markers", ModConfig.CollapseBeltHints);
        _hintsHeader.Root.SetAsFirstSibling();
        _hintsBody = UiKit.Rect("body", _hintsRoot, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_hintsBody, -HeaderHeight, 0f);
    }

    private void BuildKeyHintsPanel()
    {
        _keyHintsRoot = UiKit.Rect("BpKeyHintsPanel", _pane, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_keyHintsRoot, 0f, 0f);
        _keyHintsHeader = CreateFoldHeader(_keyHintsRoot, "BpKeyHintsHeader", "快捷键说明", "Shortcut guide", ModConfig.CollapseKeyHints);
        _keyHintsHeader.Root.SetAsFirstSibling();
        _keyHintsBody = UiKit.Rect("body", _keyHintsRoot, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_keyHintsBody, -HeaderHeight, 0f);
        BuildKeyHintRows();
    }

    private void BuildKeyHintRows()
    {
        string[][] rows = Loc.Chinese ? KeyHintRowsZh : KeyHintRowsEn;
        float cursor = 0f;
        for (int i = 0; i < rows.Length; i++)
        {
            float gap = InspectorLayout.GroupGap(i);
            if (gap > 0f)
            {
                _keyHintDividers[i] = Divider(_keyHintsBody, 12f, -cursor - 2f, 358f, 1f);
                cursor += gap;
            }
            Text desc = UiKit.Label(_textTemplate, _keyHintsBody, "desc", rows[i][1],
                InspectorLayout.HelpX, -cursor, InspectorLayout.HelpWidth, 22f, 13, TextAnchor.MiddleLeft, Ink);
            _keyHintDescs[i] = desc;
            float height = InspectorLayout.KeyHeight(desc.preferredHeight);
            desc.rectTransform.sizeDelta = new Vector2(InspectorLayout.HelpWidth, height);
            float keyTop = -cursor - (height - 18f) * .5f;
            Text key = UiKit.Label(_textTemplate, _keyHintsBody, "key", rows[i][0],
                12f, keyTop, InspectorLayout.KeyWidth, 18f, 13, TextAnchor.MiddleCenter, KeyInk);
            _keyHintKeys[i] = key;
            FitOneLine(key, 10);
            cursor += height;
        }
        _keyHintFooter = UiKit.Label(_textTemplate, _keyHintsBody, "footer",
            Loc.L("以上快捷键可在 DSPCore 按键页重绑。", "Rebind these keys on the DSPCore key page."),
            12f, -cursor - 6f, 358f, 20f, 12, TextAnchor.MiddleLeft, Hint);
        _keyHintsHeight = cursor + InspectorLayout.KeyFooterHeight;
        _keyHintSignature = null;
        RefreshKeyHintContents(force: true);
    }

    private static string KeyHintFooterText(int mode)
    {
        switch (mode)
        {
            case HotkeyPlan.FooterAllLocal:
                return Loc.L("快捷键可在配置文件 Hotkeys 节修改。", "Edit these keys in the Hotkeys section of the cfg.");
            case HotkeyPlan.FooterMixed:
                return Loc.L("回退键在 cfg Hotkeys 节改，其余在按键页改。", "Fallback keys: cfg Hotkeys. Others: key page.");
            default:
                return Loc.L("以上快捷键可在 DSPCore 按键页重绑。", "Rebind these keys on the DSPCore key page.");
        }
    }

    private void RefreshKeyHintContents(bool force = false)
    {
        if (_keyHintFooter == null) return;
        string[][] rows = Loc.Chinese ? KeyHintRowsZh : KeyHintRowsEn;
        string footer = KeyHintFooterText(HotkeyPlan.FooterMode(LocalHotkeyFallback.LocalFallbackCount()));
        var labels = new string[rows.Length];
        string signature = (Loc.Chinese ? "zh|" : "en|") + footer + "|";
        for (int r = 0; r < rows.Length; r++)
        {
            int b = InspectorLayout.KeyHintBindingIndices[r];
            string label = b >= 0 && !DspCoreBridge.KeyRegistered[b]
                ? LocalHotkeyFallback.GetEffectiveDisplay(b)
                : rows[r][0];
            labels[r] = label;
            signature += label + "|";
        }
        if (!force && string.Equals(_keyHintSignature, signature, StringComparison.Ordinal)) return;
        _keyHintSignature = signature;

        float cursor = 0f;
        for (int r = 0; r < rows.Length; r++)
        {
            float gap = InspectorLayout.GroupGap(r);
            if (gap > 0f && _keyHintDividers[r] != null)
            {
                UiKit.PlaceTopLeft(_keyHintDividers[r], 12f, -cursor - 2f, 358f, 1f);
                cursor += gap;
            }
            Text desc = _keyHintDescs[r];
            Text key = _keyHintKeys[r];
            if (desc == null || key == null) continue;
            desc.text = rows[r][1];
            UiKit.PlaceTopLeft(desc.rectTransform, InspectorLayout.HelpX, -cursor, InspectorLayout.HelpWidth, 22f);
            float height = InspectorLayout.KeyHeight(desc.preferredHeight);
            desc.rectTransform.sizeDelta = new Vector2(InspectorLayout.HelpWidth, height);
            float keyTop = -cursor - (height - 18f) * .5f;
            key.text = labels[r];
            UiKit.PlaceTopLeft(key.rectTransform, 12f, keyTop, InspectorLayout.KeyWidth, 18f);
            FitOneLine(key, 10);
            cursor += height;
        }
        _keyHintFooter.text = footer;
        UiKit.PlaceTopLeft(_keyHintFooter.rectTransform, 12f, -cursor - 6f, 358f, 20f);
        _keyHintsHeight = cursor + InspectorLayout.KeyFooterHeight;
    }

    private void RefreshExtraPanels(BlueprintData blueprint)
    {
        RefreshSizePanel(blueprint);
        RefreshDecorPanel(blueprint);
        RefreshRecipePanel(blueprint);
        RefreshLogisticsPanel(blueprint);
        RefreshHintsPanel(blueprint);
        RefreshKeyHintsPanel();
        RefreshTierEditing();
    }

    private void RefreshRecipePanel(BlueprintData blueprint)
    {
        bool show = ModConfig.RecipeEditing.Value;
        if (_recipeRoot.gameObject.activeSelf != show) _recipeRoot.gameObject.SetActive(show);
        if (!show) return;

        var ids = new List<int>();
        if (blueprint.buildings != null)
        {
            for (int i = 0; i < blueprint.buildings.Length; i++)
            {
                if (DecorationInspectorRules.IsDecoration(blueprint.buildings[i])) continue;
                int id = EffectiveRecipeId(blueprint.buildings[i]);
                if (id == 0 || ids.Contains(id)) continue;
                ids.Add(id);
                if (ids.Count >= 256) break;
            }
        }

        int count = ids.Count;
        for (int i = 0; i < count; i++)
        {
            RecipeTile tile = i < _recipeTiles.Count ? _recipeTiles[i] : CreateRecipeTile();
            if (!tile.Root.gameObject.activeSelf) tile.Root.gameObject.SetActive(true);
            int id = ids[i];
            tile.RecipeId = id;
            PlaceGridTile(tile.Root, i);
            Sprite sprite = null;
            ERecipeType filter = ERecipeType.None;
            if (id > 0)
            {
                RecipeProto proto = LDB.recipes.Select(id);
                if (proto != null)
                {
                    sprite = proto.iconSprite;
                    filter = proto.Type;
                }
            }
            else
            {
                filter = (ERecipeType)(-id);
                sprite = _selectRecipeSprite;
            }
            tile.Filter = filter;
            tile.Icon.sprite = sprite;
            tile.Icon.color = sprite != null ? Color.white : new Color(1f, 1f, 1f, 0f);
            tile.Button.interactable = RuntimeState.WorldEditsAllowed;
            if (id > 0 && LDB.recipes != null && LDB.recipes.Select(id) != null)
                tile.Tip.SetRecipe(id);
            else if (id > 0)
                tile.Tip.SetSimple(Loc.L("配方不可用", "Recipe unavailable"), "");
            else
                tile.Tip.SetSimple(Loc.L("选择配方", "Select recipe"), Loc.L("左键点击更改配方", "Left-click to change recipe"));
        }
        for (int i = count; i < _recipeTiles.Count; i++)
        {
            if (_recipeTiles[i].Root.gameObject.activeSelf) _recipeTiles[i].Root.gameObject.SetActive(false);
        }

        int rows = InspectorLayout.Rows(count, InspectorLayout.Columns);
        float bodyHeight = rows * TileHeight;
        ApplyRecipeFold(bodyHeight);
    }

    private static void PlaceGridTile(RectTransform tile, int index)
    {
        UiKit.PlaceTopLeft(tile, InspectorLayout.GridX + (index % InspectorLayout.Columns) * TileHeight,
            -(index / InspectorLayout.Columns) * TileHeight, TileHeight, TileHeight);
    }

    private void ApplyRecipeFold(float bodyHeight)
    {
        if (ModConfig.EnableFolding.Value)
        {
            ApplyPanelFold(_recipeRoot, _recipeHeader, _recipeBody, ModConfig.CollapseRecipe, bodyHeight);
            return;
        }

        // With the fold switch off the recipe panel still needs its title; show
        // the header without the arrow and keep the body below it.
        _recipeHeader.SetVisible(true);
        _recipeHeader.SetArrowVisible(false);
        _recipeHeader.SetCollapsed(false);
        _recipeHeader.Root.anchoredPosition = Vector2.zero;
        _recipeBody.anchoredPosition = new Vector2(0f, -HeaderHeight);
        _recipeBody.sizeDelta = new Vector2(0f, bodyHeight);
        _recipeBody.gameObject.SetActive(true);
        _recipeRoot.sizeDelta = new Vector2(_recipeRoot.sizeDelta.x, HeaderHeight + bodyHeight);
    }

    private static int EffectiveRecipeId(BlueprintBuilding building)
    {
        if (building == null) return 0;
        if (building.recipeId != 0) return building.recipeId;
        ItemProto proto = LDB.items.Select(building.itemId);
        if (proto == null || proto.prefabDesc == null) return 0;
        int id = -(int)proto.prefabDesc.assemblerRecipeType;
        if (id == 0 && proto.prefabDesc.isLab && building.parameters != null &&
            building.parameters.Length > 0 && building.parameters[0] != 2)
            id = -(int)ERecipeType.Research;
        return id;
    }

    private RecipeTile CreateRecipeTile()
    {
        var tile = new RecipeTile();
        tile.Root = UiKit.Rect("recipe-tile", _recipeBody, 0f, 0f, TileHeight, TileHeight);
        tile.Button = CreateTileButton(tile.Root, () => OnRecipeTileClicked(tile));
        var iconGo = new GameObject("icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(tile.Root, false);
        var iconRt = (RectTransform)iconGo.transform;
        UiKit.PlaceTopLeft(iconRt, 3f, -3f, 40f, 40f);
        tile.Icon = iconGo.GetComponent<Image>();
        tile.Icon.raycastTarget = false;
        tile.Icon.preserveAspect = true;
        tile.Tip = CreateTileTip(tile.Root, iconRt);
        _recipeTiles.Add(tile);
        return tile;
    }

    private void OnRecipeTileClicked(RecipeTile tile)
    {
        if (tile.Tip != null) tile.Tip.HideNow();
        if (!RuntimeState.WorldEditsAllowed || _inspector == null || _inspector.blueprint == null) return;
        UIRecipePicker.Close();
        UIRecipePicker.Popup(new Vector2(-300f, 238f), proto => OnRecipePicked(tile, proto), tile.Filter);
    }

    private void OnRecipePicked(RecipeTile tile, RecipeProto newRecipe)
    {
        if (newRecipe == null || !RuntimeState.WorldEditsAllowed || _inspector == null || _inspector.blueprint == null) return;
        BlueprintBuilding[] buildings = _inspector.blueprint.buildings;
        if (buildings == null) return;
        int oldRecipe = tile.RecipeId;
        if (oldRecipe < 0)
        {
            ERecipeType kind = (ERecipeType)(-oldRecipe);
            for (int i = 0; i < buildings.Length; i++)
            {
                BlueprintBuilding building = buildings[i];
                if (building == null || building.recipeId != 0 || DecorationInspectorRules.IsDecoration(building)) continue;
                ItemProto item = LDB.items.Select(building.itemId);
                if (item == null || item.prefabDesc == null) continue;
                if (item.prefabDesc.assemblerRecipeType == kind)
                {
                    building.recipeId = newRecipe.ID;
                }
                else if (item.prefabDesc.isLab && kind == ERecipeType.Research &&
                         building.parameters != null && building.parameters.Length > 0 && building.parameters[0] != 2)
                {
                    building.recipeId = newRecipe.ID;
                    building.parameters[0] = 1;
                }
            }
        }
        else
        {
            for (int i = 0; i < buildings.Length; i++)
            {
                BlueprintBuilding building = buildings[i];
                if (building != null && building.recipeId == oldRecipe && !DecorationInspectorRules.IsDecoration(building)) building.recipeId = newRecipe.ID;
            }
        }
        if (_inspector.usage == UIBlueprintInspector.EUsage.Paste && _inspector.pasteBuildTool != null)
            _inspector.pasteBuildTool.ResetStates();
        _inspector.Refresh(true, true, true);
    }

    private void RefreshSizePanel(BlueprintData blueprint)
    {
        bool show = ModConfig.SizeAnchorEditing.Value;
        if (_sizeRoot.gameObject.activeSelf != show) _sizeRoot.gameObject.SetActive(show);
        if (!show) return;

        bool decorationLayoutLocked = DecorationInspectorRules.ContainsDecorations(blueprint.buildings);
        _widthInput.interactable = RuntimeState.WorldEditsAllowed && !decorationLayoutLocked;
        _heightInput.interactable = RuntimeState.WorldEditsAllowed && !decorationLayoutLocked;
        if (!_widthInput.isFocused) _widthInput.text = blueprint.dragBoxSize_x.ToString();
        if (!_heightInput.isFocused) _heightInput.text = blueprint.dragBoxSize_y.ToString();

        byte currentAnchor = BlueprintExtStore.GetAnchor(blueprint);
        bool areasValid = blueprint.areas != null && blueprint.areas.Length > 0;
        bool multiArea = areasValid && blueprint.areas.Length > 1;
        for (int i = 0; i < 9; i++)
        {
            byte data = AnchorData[i];
            int actual = GetCorrectAnchorType(data);
            bool enabledByShape;
            if (!areasValid) enabledByShape = false;
            else if (multiArea) enabledByShape = data < 3;
            else if (blueprint.areas[0].height == 1) enabledByShape = (data > 5 && data < 15) || data == 2;
            else if (blueprint.areas[0].width == 1) enabledByShape = data > 15 || data == 2;
            else enabledByShape = data < 5;

            bool interactable = enabledByShape && RuntimeState.WorldEditsAllowed && !decorationLayoutLocked;
            bool selected = interactable && currentAnchor == actual;
            _anchorButtons[i].interactable = interactable;
            Color bg;
            Color fg;
            if (!interactable)
            {
                bg = new Color(1f, 1f, 1f, .035f);
                fg = new Color(1f, 1f, 1f, .22f);
            }
            else if (selected)
            {
                bg = new Color(.275f, .67f, .95f, .86f);
                fg = Color.white;
            }
            else
            {
                bg = new Color(.42f, .68f, .78f, .14f);
                fg = new Color(1f, 1f, 1f, .8f);
            }
            _anchorImages[i].color = bg;
            _anchorTexts[i].color = fg;
        }

        ApplyPanelFold(_sizeRoot, _sizeHeader, _sizeBody, ModConfig.CollapseSizeAnchor, SizeBodyHeight);
    }

    private static int GetCorrectAnchorType(int value)
    {
        if (value > 15) value -= 20;
        else if (value > 5) value -= 10;
        return value;
    }

    private void OnWidthEdited(string value)
    {
        if (_inspector == null || _inspector.blueprint == null) return;
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.SizeAnchorEditing.Value || DecorationInspectorRules.ContainsDecorations(_inspector.blueprint.buildings))
        {
            _widthInput.text = _inspector.blueprint.dragBoxSize_x.ToString();
            return;
        }
        if (!int.TryParse(value, out int parsed)) parsed = _inspector.blueprint.dragBoxSize_x;
        parsed = Mathf.Clamp(parsed, 1, 999);
        if (parsed == _inspector.blueprint.dragBoxSize_x)
        {
            _widthInput.text = parsed.ToString();
            return;
        }
        _inspector.blueprint.dragBoxSize_x = parsed;
        if (_inspector.usage == UIBlueprintInspector.EUsage.Paste && _inspector.pasteBuildTool != null)
            _inspector.pasteBuildTool.ResetDragboxSize();
        _inspector.Refresh(true, true, true);
    }

    private void OnHeightEdited(string value)
    {
        if (_inspector == null || _inspector.blueprint == null) return;
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.SizeAnchorEditing.Value || DecorationInspectorRules.ContainsDecorations(_inspector.blueprint.buildings))
        {
            _heightInput.text = _inspector.blueprint.dragBoxSize_y.ToString();
            return;
        }
        if (!int.TryParse(value, out int parsed)) parsed = _inspector.blueprint.dragBoxSize_y;
        parsed = Mathf.Clamp(parsed, 1, 999);
        if (parsed == _inspector.blueprint.dragBoxSize_y)
        {
            _heightInput.text = parsed.ToString();
            return;
        }
        _inspector.blueprint.dragBoxSize_y = parsed;
        if (_inspector.usage == UIBlueprintInspector.EUsage.Paste && _inspector.pasteBuildTool != null)
            _inspector.pasteBuildTool.ResetDragboxSize();
        _inspector.Refresh(true, true, true);
    }

    private void OnAnchorClicked(int index)
    {
        if (_inspector == null || _inspector.blueprint == null || !RuntimeState.WorldEditsAllowed) return;
        if (DecorationInspectorRules.ContainsDecorations(_inspector.blueprint.buildings)) return;
        int type = GetCorrectAnchorType(AnchorData[index]);
        BlueprintExtStore.SetAnchor(_inspector.blueprint, (byte)type);
        if (_inspector.usage == UIBlueprintInspector.EUsage.Paste && _inspector.pasteBuildTool != null)
        {
            _inspector.pasteBuildTool.anchorType = type;
            _inspector.pasteBuildTool.ResetStates();
        }
        _inspector.Refresh(true, true, true);
    }

    private void RefreshLogisticsPanel(BlueprintData blueprint)
    {
        bool show = ModConfig.LogisticsEditing.Value;
        if (_logisticsRoot.gameObject.activeSelf != show) _logisticsRoot.gameObject.SetActive(show);
        if (!show) return;

        var records = new List<LogisticsRecord>();
        BlueprintBuilding[] buildings = blueprint.buildings;
        if (buildings != null)
        {
            for (int bi = 0; bi < buildings.Length; bi++)
            {
                BlueprintBuilding building = buildings[bi];
                if (building == null) continue;
                ItemProto proto = LDB.items.Select(building.itemId);
                if (proto == null || proto.prefabDesc == null) continue;
                if (!proto.prefabDesc.isStation || proto.prefabDesc.isCollectStation) continue;
                int[] parameters = building.parameters;
                if (parameters == null || parameters.Length < 2048) continue;
                int max = Mathf.Min(proto.prefabDesc.stationMaxItemKinds, 200);
                for (int slot = 0; slot < max; slot++)
                {
                    int itemId = parameters[slot * 6];
                    if (itemId <= 0) continue;
                    records.Add(new LogisticsRecord
                    {
                        BuildingIndex = bi,
                        SlotId = slot,
                        ItemId = itemId,
                        ItemCountMax = InspectorTipRules.ReadItemCountMax(parameters, slot),
                        Local = (ELogisticStorage)parameters[slot * 6 + 1],
                        Remote = (ELogisticStorage)parameters[slot * 6 + 2],
                        IsStellar = proto.prefabDesc.isStellarStation
                    });
                }
            }
        }

        int count = Mathf.Min(records.Count, 256);
        for (int i = 0; i < count; i++)
        {
            LogisticsTile tile = i < _logisticsTiles.Count ? _logisticsTiles[i] : CreateLogisticsTile();
            if (tile.Root.gameObject.activeSelf != true) tile.Root.gameObject.SetActive(true);
            LogisticsRecord rec = records[i];
            tile.BuildingIndex = rec.BuildingIndex;
            tile.SlotId = rec.SlotId;
            tile.ItemId = rec.ItemId;
            UiKit.PlaceTopLeft(tile.Root, InspectorLayout.GridX + (i % 2) * InspectorLayout.LogisticsWidth,
                -(i / 2) * TileHeight, InspectorLayout.LogisticsWidth, TileHeight);
            ItemProto item = LDB.items.Select(rec.ItemId);
            if (item != null)
            {
                tile.Icon.sprite = item.iconSprite;
                tile.Icon.color = tile.Icon.sprite != null ? Color.white : new Color(1f, 1f, 1f, 0f);
                tile.Tip.SetItem(rec.ItemId);
            }
            else
            {
                tile.Icon.sprite = null;
                tile.Icon.color = new Color(1f, 1f, 1f, 0f);
                tile.Tip.Clear();
            }
            tile.LocalText.text = LocalLogisticText(rec.Local, rec.IsStellar);
            tile.RemoteText.text = rec.IsStellar ? RemoteLogisticText(rec.Remote) : "";
            tile.LocalText.color = ModeColor(rec.Local);
            tile.RemoteText.color = ModeColor(rec.Remote);
            tile.LocalText.rectTransform.anchoredPosition = new Vector2(InspectorLayout.ModeLeft, rec.IsStellar ? -3f : -13f);
            tile.LimitText.text = rec.ItemCountMax.ToString();
            tile.LimitCaption.text = Loc.L("上限", "Limit");
            tile.LimitCaption.rectTransform.anchoredPosition =
                new Vector2(InspectorLayout.LimitCaptionXFor(tile.LimitText.preferredWidth), 0f);
            // Reserve enough space for unusually large modded limits without
            // changing the right-aligned white number or the row's hit area.
            float labelWidth = InspectorLayout.ModeWidthFor(tile.LimitText.preferredWidth);
            tile.LocalText.rectTransform.sizeDelta = tile.RemoteText.rectTransform.sizeDelta = new Vector2(labelWidth, 20f);
            tile.Button.interactable = RuntimeState.WorldEditsAllowed;
        }
        for (int i = count; i < _logisticsTiles.Count; i++)
        {
            if (_logisticsTiles[i].Root.gameObject.activeSelf) _logisticsTiles[i].Root.gameObject.SetActive(false);
        }

        int rows = InspectorLayout.Rows(count, 2);
        float bodyHeight = rows * TileHeight;
        ApplyPanelFold(_logisticsRoot, _logisticsHeader, _logisticsBody, ModConfig.CollapseLogistics, bodyHeight);
    }

    private LogisticsTile CreateLogisticsTile()
    {
        var tile = new LogisticsTile();
        tile.Root = UiKit.Rect("logistics-tile", _logisticsBody, 0f, 0f, InspectorLayout.LogisticsWidth, TileHeight);
        tile.Button = CreateTileButton(tile.Root, () => OnLogisticsTileClicked(tile));

        var iconGo = new GameObject("icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(tile.Root, false);
        var iconRt = (RectTransform)iconGo.transform;
        UiKit.PlaceTopLeft(iconRt, 3f, -3f, 40f, 40f);
        tile.Icon = iconGo.GetComponent<Image>();
        tile.Icon.raycastTarget = false;
        tile.Icon.preserveAspect = true;

        tile.LocalText = UiKit.Label(_textTemplate, tile.Root, "local-setting", "",
            InspectorLayout.ModeLeft, -3f, 94f, 20f, 12, TextAnchor.MiddleLeft, Caption);
        tile.RemoteText = UiKit.Label(_textTemplate, tile.Root, "remote-setting", "",
            InspectorLayout.ModeLeft, -22f, 94f, 20f, 12, TextAnchor.MiddleLeft, Caption);
        FitOneLine(tile.LocalText, 9);
        FitOneLine(tile.RemoteText, 9);
        tile.LocalText.horizontalOverflow = HorizontalWrapMode.Overflow;
        tile.RemoteText.horizontalOverflow = HorizontalWrapMode.Overflow;
        tile.LimitText = UiKit.Label(_textTemplate, tile.Root, "item-limit", "",
            InspectorLayout.LimitRight - InspectorLayout.LimitBoxWidth, 0f, InspectorLayout.LimitBoxWidth, TileHeight,
            InspectorLayout.LimitFontSize, TextAnchor.MiddleRight, new Color(1f, 1f, 1f, 0.88f));
        tile.LimitText.horizontalOverflow = HorizontalWrapMode.Overflow;
        tile.LimitText.verticalOverflow = VerticalWrapMode.Overflow;
        tile.LimitCaption = UiKit.Label(_textTemplate, tile.Root, "item-limit-caption", Loc.L("上限", "Limit"),
            InspectorLayout.LimitCaptionX, 0f, InspectorLayout.LimitCaptionWidth, TileHeight,
            InspectorLayout.LimitCaptionSize, TextAnchor.MiddleRight, LimitCaption);
        tile.LimitCaption.horizontalOverflow = HorizontalWrapMode.Overflow;
        tile.LimitCaption.verticalOverflow = VerticalWrapMode.Overflow;
        tile.Tip = CreateTileTip(tile.Root, iconRt);
        _logisticsTiles.Add(tile);
        return tile;
    }

    private void OnLogisticsTileClicked(LogisticsTile tile)
    {
        if (tile.Tip != null) tile.Tip.HideNow();
        if (!RuntimeState.WorldEditsAllowed || _inspector == null || _inspector.blueprint == null) return;
        UIItemPicker.Close();
        UIItemPicker.Popup(new Vector2(-300f, 238f), proto =>
        {
            if (proto == null || !RuntimeState.WorldEditsAllowed || _inspector == null || _inspector.blueprint == null) return;
            BlueprintBuilding[] buildings = _inspector.blueprint.buildings;
            if (buildings == null || tile.BuildingIndex < 0 || tile.BuildingIndex >= buildings.Length) return;
            BlueprintBuilding building = buildings[tile.BuildingIndex];
            int[] parameters = building.parameters;
            if (parameters == null || parameters.Length < 2048) return;
            int index = tile.SlotId * 6;
            if (index < 0 || index >= parameters.Length || parameters[index] <= 0) return;
            parameters[index] = proto.ID;
            if (_inspector.usage == UIBlueprintInspector.EUsage.Paste && _inspector.pasteBuildTool != null)
                _inspector.pasteBuildTool.ResetStates();
            _inspector.Refresh(true, true, true);
        });
    }

    private static string LocalLogisticText(ELogisticStorage logic, bool isStellar)
    {
        if (isStellar)
        {
            switch (logic)
            {
                case ELogisticStorage.Supply: return Loc.L("本地供应", "Local supply");
                case ELogisticStorage.Demand: return Loc.L("本地需求", "Local demand");
                default: return Loc.L("本地仓储", "Local storage");
            }
        }
        switch (logic)
        {
            case ELogisticStorage.Supply: return Loc.L("供应", "Supply");
            case ELogisticStorage.Demand: return Loc.L("需求", "Demand");
            default: return Loc.L("仓储", "Storage");
        }
    }

    private static string RemoteLogisticText(ELogisticStorage logic)
    {
        switch (logic)
        {
            case ELogisticStorage.Supply: return Loc.L("星际供应", "Interstellar supply");
            case ELogisticStorage.Demand: return Loc.L("星际需求", "Interstellar demand");
            default: return Loc.L("星际仓储", "Interstellar storage");
        }
    }

    private void RefreshHintsPanel(BlueprintData blueprint)
    {
        bool show = ModConfig.BeltHintEditing.Value;
        if (_hintsRoot.gameObject.activeSelf != show) _hintsRoot.gameObject.SetActive(show);
        if (!show) return;

        var records = new List<HintRecord>();
        BlueprintBuilding[] buildings = blueprint.buildings;
        if (buildings != null)
        {
            for (int bi = 0; bi < buildings.Length; bi++)
            {
                BlueprintBuilding building = buildings[bi];
                if (building == null) continue;
                ItemProto proto = LDB.items.Select(building.itemId);
                if (proto == null || proto.prefabDesc == null || !proto.prefabDesc.isBelt) continue;
                int[] p = building.parameters;
                if (p == null || p.Length < 1) continue;
                int signal = p[0];
                if (signal <= 0) continue;
                int count = p.Length >= 2 ? p[1] : 0;
                bool duplicate = false;
                for (int i = 0; i < records.Count; i++)
                {
                    if (records[i].SignalId == signal && records[i].Count == count) { duplicate = true; break; }
                }
                if (!duplicate) records.Add(new HintRecord { SignalId = signal, Count = count });
                if (records.Count >= 256) break;
            }
        }

        int countItems = records.Count;
        for (int i = 0; i < countItems; i++)
        {
            HintTile tile = i < _hintTiles.Count ? _hintTiles[i] : CreateHintTile();
            if (!tile.Root.gameObject.activeSelf) tile.Root.gameObject.SetActive(true);
            HintRecord rec = records[i];
            tile.SignalId = rec.SignalId;
            tile.Count = rec.Count;
            PlaceGridTile(tile.Root, i);
            Sprite sprite = LDB.signals.IconSprite(rec.SignalId);
            tile.Icon.sprite = sprite;
            tile.Icon.color = sprite != null ? Color.white : new Color(1f, 1f, 1f, 0f);
            tile.CountText.text = rec.Count != 0 ? rec.Count.ToString() : "";
            tile.Button.interactable = RuntimeState.WorldEditsAllowed;
            ApplyHintTip(tile, rec.SignalId);
        }
        for (int i = countItems; i < _hintTiles.Count; i++)
        {
            if (_hintTiles[i].Root.gameObject.activeSelf) _hintTiles[i].Root.gameObject.SetActive(false);
        }

        int rows = InspectorLayout.Rows(countItems, InspectorLayout.Columns);
        float bodyHeight = rows * TileHeight;
        ApplyPanelFold(_hintsRoot, _hintsHeader, _hintsBody, ModConfig.CollapseBeltHints, bodyHeight);
    }

    private HintTile CreateHintTile()
    {
        var tile = new HintTile();
        tile.Root = UiKit.Rect("hint-tile", _hintsBody, 0f, 0f, TileHeight, TileHeight);
        tile.Button = CreateTileButton(tile.Root, () => OnHintTileClicked(tile));

        var iconGo = new GameObject("icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(tile.Root, false);
        var iconRt = (RectTransform)iconGo.transform;
        UiKit.PlaceTopLeft(iconRt, 3f, -3f, 40f, 40f);
        tile.Icon = iconGo.GetComponent<Image>();
        tile.Icon.raycastTarget = false;
        tile.Icon.preserveAspect = true;

        Color countColor = new Color(0.382f, 0.8455f, 1f, 0.8f);
        Text countTemplate = ResolveNativeCountTemplate();
        if (countTemplate != null)
        {
            tile.CountText = UiKit.Label(countTemplate, tile.Root, "item-count", "",
                0f, -23f, 42f, 18f, countTemplate.fontSize, countTemplate.alignment, countColor);
            tile.CountText.horizontalOverflow = countTemplate.horizontalOverflow;
            tile.CountText.verticalOverflow = countTemplate.verticalOverflow;
        }
        else
        {
            tile.CountText = UiKit.Label(_textTemplate, tile.Root, "item-count", "",
                0f, -23f, 42f, 18f, 12, TextAnchor.LowerRight, countColor);
        }
        tile.Tip = CreateTileTip(tile.Root, iconRt);
        _hintTiles.Add(tile);
        return tile;
    }

    private void OnHintTileClicked(HintTile tile)
    {
        if (tile.Tip != null) tile.Tip.HideNow();
        if (!RuntimeState.WorldEditsAllowed || _inspector == null || _inspector.blueprint == null) return;
        UISignalPicker.Close();
        UISignalPicker.Popup(new Vector2(-300f, 238f), signalId =>
        {
            if (signalId <= 0 || !RuntimeState.WorldEditsAllowed || _inspector == null || _inspector.blueprint == null) return;
            BlueprintBuilding[] buildings = _inspector.blueprint.buildings;
            if (buildings == null) return;
            int oldSignal = tile.SignalId;
            for (int i = 0; i < buildings.Length; i++)
            {
                BlueprintBuilding building = buildings[i];
                if (building == null) continue;
                ItemProto proto = LDB.items.Select(building.itemId);
                if (proto == null || proto.prefabDesc == null || !proto.prefabDesc.isBelt) continue;
                int[] p = building.parameters;
                if (p == null || p.Length < 1 || p[0] != oldSignal) continue;
                p[0] = signalId;
            }
            if (_inspector.usage == UIBlueprintInspector.EUsage.Paste && _inspector.pasteBuildTool != null)
                _inspector.pasteBuildTool.ResetStates();
            _inspector.Refresh(true, true, true);
        });
    }

    /// <summary>
    /// Belt markers are signal IDs. Mirror SignalProtoSet.IconSprite's ranges:
    /// item signals show the native item tooltip, recipe signals the native
    /// recipe tooltip, and the remaining signal kinds use a simple name +
    /// description tooltip.
    /// </summary>
    private static void ApplyHintTip(HintTile tile, int signalId)
    {
        if (tile == null || tile.Tip == null || signalId <= 0)
        {
            if (tile != null && tile.Tip != null) tile.Tip.Clear();
            return;
        }
        try
        {
            switch (InspectorTipRules.ClassifySignal(signalId))
            {
                case HintSignalKind.General:
                {
                    SignalProto signal = LDB.signals != null ? LDB.signals.Select(signalId) : null;
                    if (signal != null) tile.Tip.SetSimple(signal.name, signal.description);
                    else tile.Tip.Clear();
                    break;
                }
                case HintSignalKind.Item:
                    if (LDB.items != null && LDB.items.Select(signalId) != null) tile.Tip.SetItem(signalId);
                    else tile.Tip.Clear();
                    break;
                case HintSignalKind.Vein:
                {
                    VeinProto vein = LDB.veins != null ? LDB.veins.Select(signalId - 12000) : null;
                    if (vein != null) tile.Tip.SetSimple(vein.name, vein.description);
                    else tile.Tip.Clear();
                    break;
                }
                case HintSignalKind.Recipe:
                {
                    RecipeProto recipe = LDB.recipes != null ? LDB.recipes.Select(signalId - 20000) : null;
                    if (recipe != null) tile.Tip.SetRecipe(recipe.ID);
                    else tile.Tip.Clear();
                    break;
                }
                case HintSignalKind.Tech:
                {
                    TechProto tech = LDB.techs != null ? LDB.techs.Select(signalId - 40000) : null;
                    if (tech != null) tile.Tip.SetSimple(tech.name, tech.description);
                    else tile.Tip.Clear();
                    break;
                }
                default:
                    tile.Tip.Clear();
                    break;
            }
        }
        catch (Exception e)
        {
            tile.Tip.Clear();
            BlueprintPlusPlugin.Log.LogWarning("Belt marker tooltip lookup failed for signal " + signalId + ": " + e.Message);
        }
    }

    private float ApplyPanelFold(RectTransform root, FoldHeader header, RectTransform body,
        ConfigEntry<bool> collapseEntry, float bodyHeight)
    {
        bool foldEnabled = ModConfig.EnableFolding.Value;
        header.SetArrowVisible(foldEnabled);
        header.SetVisible(foldEnabled);
        bool collapsed = foldEnabled && collapseEntry.Value;
        header.SetCollapsed(collapsed);
        header.Root.anchoredPosition = Vector2.zero;
        float offset = foldEnabled ? HeaderHeight : 0f;
        body.anchoredPosition = new Vector2(0f, -offset);
        body.sizeDelta = new Vector2(0f, bodyHeight);
        body.gameObject.SetActive(!collapsed);
        float total = offset + (collapsed ? 0f : bodyHeight);
        root.sizeDelta = new Vector2(root.sizeDelta.x, total);
        return total;
    }

    private void RefreshKeyHintsPanel()
    {
        bool show = ModConfig.ShowKeyHints.Value;
        if (_keyHintsRoot.gameObject.activeSelf != show) _keyHintsRoot.gameObject.SetActive(show);
        if (!show) return;

        RefreshKeyHintContents();
        ApplyPanelFold(_keyHintsRoot, _keyHintsHeader, _keyHintsBody, ModConfig.CollapseKeyHints, _keyHintsHeight);
    }

    private void RefreshTierEditing()
    {
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.TierEditing.Value || _g2Content == null) return;
        UIBlueprintComponentItem[] items = _g2Content.GetComponentsInChildren<UIBlueprintComponentItem>(true);
        for (int i = 0; i < items.Length; i++)
        {
            UIBlueprintComponentItem item = items[i];
            if (item == null || item.button == null || !item.gameObject.activeSelf) continue;
            TierClickProxy proxy = item.GetComponent<TierClickProxy>();
            if (proxy == null) proxy = item.gameObject.AddComponent<TierClickProxy>();
            proxy.View = this;
            proxy.Item = item;
            item.button.onClick -= proxy.HandleClick;
            item.button.onClick += proxy.HandleClick;
        }
    }

    internal void HandleTierClick(int oldItemId)
    {
        if (oldItemId <= 0 || oldItemId == 1131 || oldItemId == 1099 || !RuntimeState.WorldEditsAllowed || !ModConfig.TierEditing.Value) return;
        if (_inspector == null || _inspector.blueprint == null || DecorationInspectorRules.ContainsDecorations(_inspector.blueprint.buildings)) return;
        UIItemPicker.Close();
        UIItemPicker.Popup(new Vector2(-300f, 238f), proto =>
        {
            if (proto == null || proto.ID == oldItemId || !RuntimeState.WorldEditsAllowed) return;
            bool isUpgrade = false;
            if (proto.Upgrades != null)
            {
                for (int i = 0; i < proto.Upgrades.Length; i++)
                    if (proto.Upgrades[i] == oldItemId) { isUpgrade = true; break; }
            }
            if (!isUpgrade) return;
            BlueprintBuilding[] buildings = _inspector.blueprint.buildings;
            if (buildings == null) return;
            for (int i = 0; i < buildings.Length; i++)
            {
                BlueprintBuilding building = buildings[i];
                if (building == null || building.itemId != oldItemId || DecorationInspectorRules.IsDecoration(building)) continue;
                building.itemId = (short)proto.ID;
                building.modelIndex = (short)proto.ModelIndex;
            }
            if (_inspector.usage == UIBlueprintInspector.EUsage.Paste && _inspector.pasteBuildTool != null)
                _inspector.pasteBuildTool.ResetStates();
            _inspector.Refresh(true, true, true);
        });
    }
}

internal sealed class TierClickProxy : MonoBehaviour
{
    internal InspectorView View;
    internal UIBlueprintComponentItem Item;

    internal void HandleClick(int _)
    {
        if (View != null && Item != null) View.HandleTierClick(Item.itemId);
    }
}
