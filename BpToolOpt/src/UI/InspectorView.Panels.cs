using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BpToolOpt.Config;
using BpToolOpt.Core;
using BpToolOpt.Data;
using UnityEngine;
using UnityEngine.UI;

namespace BpToolOpt.UI;

internal sealed partial class InspectorView
{
    private const float SizeBodyHeight = 122f;
    private const float TileHeight = 46f;
    private const float TileGap = 0f;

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
    private Text _keyHintsFooter;
    private readonly List<Text> _keyHintKeys = new List<Text>();
    private readonly List<Text> _keyHintDescs = new List<Text>();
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
    };

    private sealed class LogisticsTile
    {
        internal RectTransform Root;
        internal Image Icon;
        internal Text LocalText;
        internal Text RemoteText;
        internal Button Button;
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
        internal int SignalId;
        internal int Count;
    }

    private sealed class RecipeTile
    {
        internal RectTransform Root;
        internal Image Icon;
        internal Button Button;
        internal int RecipeId;
        internal ERecipeType Filter;
    }

    private struct LogisticsRecord
    {
        internal int BuildingIndex;
        internal int SlotId;
        internal int ItemId;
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

        UiKit.Label(_textTemplate, _sizeBody, "width-label", Loc.L("宽度", "Width"),
            12f, -1f, 110f, 20f, 13);
        _widthInput = UiKit.Input(_inputTemplate, _sizeBody, "width-input", 12f, -21f, 120f, 26f);
        _widthInput.onEndEdit.AddListener(OnWidthEdited);

        UiKit.Label(_textTemplate, _sizeBody, "height-label", Loc.L("高度", "Height"),
            12f, -53f, 110f, 20f, 13);
        _heightInput = UiKit.Input(_inputTemplate, _sizeBody, "height-input", 12f, -73f, 120f, 26f);
        _heightInput.onEndEdit.AddListener(OnHeightEdited);

        UiKit.Label(_textTemplate, _sizeBody, "anchor-label", Loc.L("锚点", "Anchor"),
            156f, -1f, 120f, 20f, 13);

        _anchorButtons = new Button[9];
        _anchorImages = new Image[9];
        _anchorTexts = new Text[9];
        for (int i = 0; i < 9; i++)
        {
            int index = i;
            Button button = UiKit.Button(_buttonTemplate, _sizeBody, "anchor-" + i, AnchorGlyphs[i],
                156f + (i % 3) * 31f, -23f - (i / 3) * 31f, 26f, 26f, null, 15);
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
            160f, 0f, 214f, HeaderHeight, 13, TextAnchor.MiddleRight, new Color(1f, 1f, 1f, 0.5f));
        _recipeBody = UiKit.Rect("body", _recipeRoot, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_recipeBody, -HeaderHeight, 0f);
        _selectRecipeSprite = Resources.Load<Sprite>("ui/textures/sprites/icons/select-recipe");
    }

    private void BuildHintsPanel()
    {
        _hintsRoot = UiKit.Rect("BpHintsPanel", _pane, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_hintsRoot, 0f, 0f);
        _hintsHeader = CreateFoldHeader(_hintsRoot, "BpHintsHeader", "腰带提示", "Belt hints", ModConfig.CollapseBeltHints);
        _hintsHeader.Root.SetAsFirstSibling();
        _hintsBody = UiKit.Rect("body", _hintsRoot, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_hintsBody, -HeaderHeight, 0f);
    }

    private void BuildKeyHintsPanel()
    {
        _keyHintsRoot = UiKit.Rect("BpKeyHintsPanel", _pane, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_keyHintsRoot, 0f, 0f);
        _keyHintsHeader = CreateFoldHeader(_keyHintsRoot, "BpKeyHintsHeader", "按键绑定提示", "Key binding hints", ModConfig.CollapseKeyHints);
        _keyHintsHeader.Root.SetAsFirstSibling();
        _keyHintsBody = UiKit.Rect("body", _keyHintsRoot, 0f, 0f, 0f, 0f);
        UiKit.PlaceTopStretch(_keyHintsBody, -HeaderHeight, 0f);
        BuildKeyHintRows();
    }

    private void BuildKeyHintRows()
    {
        string[][] rows = Loc.Chinese ? KeyHintRowsZh : KeyHintRowsEn;
        for (int i = 0; i < rows.Length; i++)
        {
            float y = -2f - i * 18f;
            Text key = UiKit.Label(_textTemplate, _keyHintsBody, "key", rows[i][0], 12f, y, 62f, 18f, 13,
                TextAnchor.MiddleLeft, new Color(0.42f, 0.85f, 0.92f, 0.95f));
            Text desc = UiKit.Label(_textTemplate, _keyHintsBody, "desc", rows[i][1], 78f, y, 300f, 18f, 13,
                TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.88f));
            _keyHintKeys.Add(key);
            _keyHintDescs.Add(desc);
        }
        _keyHintsFooter = UiKit.Label(_textTemplate, _keyHintsBody, "footer",
            Loc.L("以上快捷键可在 DSPCore 按键页重绑。", "Rebind these keys on the DSPCore key page."),
            12f, -2f - rows.Length * 18f - 4f, 360f, 18f, 13, TextAnchor.MiddleLeft,
            new Color(1f, 1f, 1f, 0.55f));
    }

    private void LayoutExtraPanels(ref float cursor, ref bool first)
    {
        if (_sizeRoot != null && _sizeRoot.gameObject.activeSelf)
            AppendLayoutBlock(_sizeRoot, _sizeRoot.sizeDelta.y, ref cursor, ref first);
    }

    private void LayoutExtraPanelsAfterFacilities(ref float cursor, ref bool first)
    {
        if (_recipeRoot != null && _recipeRoot.gameObject.activeSelf)
            AppendLayoutBlock(_recipeRoot, _recipeRoot.sizeDelta.y, ref cursor, ref first);
        if (_logisticsRoot != null && _logisticsRoot.gameObject.activeSelf)
            AppendLayoutBlock(_logisticsRoot, _logisticsRoot.sizeDelta.y, ref cursor, ref first);
        if (_hintsRoot != null && _hintsRoot.gameObject.activeSelf)
            AppendLayoutBlock(_hintsRoot, _hintsRoot.sizeDelta.y, ref cursor, ref first);
        if (_keyHintsRoot != null && _keyHintsRoot.gameObject.activeSelf)
            AppendLayoutBlock(_keyHintsRoot, _keyHintsRoot.sizeDelta.y, ref cursor, ref first);
    }

    private void RefreshExtraPanels(BlueprintData blueprint)
    {
        RefreshSizePanel(blueprint);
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
            UiKit.PlaceTopLeft(tile.Root, 12f + (i % 8) * TileHeight, -(i / 8) * TileHeight, TileHeight, TileHeight);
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
        }
        for (int i = count; i < _recipeTiles.Count; i++)
        {
            if (_recipeTiles[i].Root.gameObject.activeSelf) _recipeTiles[i].Root.gameObject.SetActive(false);
        }

        int rows = (count + 7) / 8;
        float bodyHeight = rows * TileHeight;
        ApplyRecipeFold(bodyHeight);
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
        _recipeHeader.SetCollapsed(false);
        _recipeHeader.Arrow.text = "";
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
        tile.Button = UiKit.ClickArea(tile.Root.gameObject, () => OnRecipeTileClicked(tile));
        var iconGo = new GameObject("icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(tile.Root, false);
        var iconRt = (RectTransform)iconGo.transform;
        UiKit.PlaceTopLeft(iconRt, 3f, -3f, 40f, 40f);
        tile.Icon = iconGo.GetComponent<Image>();
        tile.Icon.raycastTarget = false;
        tile.Icon.preserveAspect = true;
        _recipeTiles.Add(tile);
        return tile;
    }

    private void OnRecipeTileClicked(RecipeTile tile)
    {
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
                if (building == null || building.recipeId != 0) continue;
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
                if (building != null && building.recipeId == oldRecipe) building.recipeId = newRecipe.ID;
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

        _widthInput.interactable = RuntimeState.WorldEditsAllowed;
        _heightInput.interactable = RuntimeState.WorldEditsAllowed;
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

            bool interactable = enabledByShape && RuntimeState.WorldEditsAllowed;
            bool selected = interactable && currentAnchor == actual;
            _anchorButtons[i].interactable = interactable;
            Color bg;
            Color fg;
            if (!interactable)
            {
                bg = new Color(1f, 1f, 1f, 0.035f);
                fg = new Color(1f, 1f, 1f, 0.22f);
            }
            else if (selected)
            {
                bg = new Color(0.275f, 0.67f, 0.95f, 0.86f);
                fg = Color.white;
            }
            else
            {
                bg = new Color(0.42f, 0.68f, 0.78f, 0.14f);
                fg = new Color(1f, 1f, 1f, 0.8f);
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
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.SizeAnchorEditing.Value)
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
        if (!RuntimeState.WorldEditsAllowed || !ModConfig.SizeAnchorEditing.Value)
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
            UiKit.PlaceTopLeft(tile.Root, 12f + (i % 2) * 184f, -(i / 2) * TileHeight, 184f, TileHeight);
            ItemProto item = LDB.items.Select(rec.ItemId);
            if (item != null)
            {
                tile.Icon.sprite = item.iconSprite;
                tile.Icon.color = tile.Icon.sprite != null ? Color.white : new Color(1f, 1f, 1f, 0f);
            }
            else
            {
                tile.Icon.sprite = null;
                tile.Icon.color = new Color(1f, 1f, 1f, 0f);
            }
            tile.LocalText.text = LocalLogisticText(rec.Local, rec.IsStellar);
            tile.RemoteText.text = rec.IsStellar ? RemoteLogisticText(rec.Remote) : "";
            tile.Button.interactable = RuntimeState.WorldEditsAllowed;
        }
        for (int i = count; i < _logisticsTiles.Count; i++)
        {
            if (_logisticsTiles[i].Root.gameObject.activeSelf) _logisticsTiles[i].Root.gameObject.SetActive(false);
        }

        int rows = (count + 1) / 2;
        float bodyHeight = rows * TileHeight;
        ApplyPanelFold(_logisticsRoot, _logisticsHeader, _logisticsBody, ModConfig.CollapseLogistics, bodyHeight);
    }

    private LogisticsTile CreateLogisticsTile()
    {
        var tile = new LogisticsTile();
        tile.Root = UiKit.Rect("logistics-tile", _logisticsBody, 0f, 0f, 184f, TileHeight);
        tile.Button = UiKit.ClickArea(tile.Root.gameObject, () => OnLogisticsTileClicked(tile));

        var iconGo = new GameObject("icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(tile.Root, false);
        var iconRt = (RectTransform)iconGo.transform;
        UiKit.PlaceTopLeft(iconRt, 3f, -3f, 40f, 40f);
        tile.Icon = iconGo.GetComponent<Image>();
        tile.Icon.raycastTarget = false;
        tile.Icon.preserveAspect = true;

        tile.LocalText = UiKit.Label(_textTemplate, tile.Root, "local-setting", "",
            48f, -1f, 132f, 22f, 12, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.88f));
        tile.RemoteText = UiKit.Label(_textTemplate, tile.Root, "remote-setting", "",
            48f, -22f, 132f, 22f, 12, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.88f));
        _logisticsTiles.Add(tile);
        return tile;
    }

    private void OnLogisticsTileClicked(LogisticsTile tile)
    {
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
            UiKit.PlaceTopLeft(tile.Root, 12f + (i % 8) * TileHeight, -(i / 8) * TileHeight, TileHeight, TileHeight);
            Sprite sprite = LDB.signals.IconSprite(rec.SignalId);
            tile.Icon.sprite = sprite;
            tile.Icon.color = sprite != null ? Color.white : new Color(1f, 1f, 1f, 0f);
            tile.CountText.text = rec.Count != 0 ? rec.Count.ToString() : "";
            tile.Button.interactable = RuntimeState.WorldEditsAllowed;
        }
        for (int i = countItems; i < _hintTiles.Count; i++)
        {
            if (_hintTiles[i].Root.gameObject.activeSelf) _hintTiles[i].Root.gameObject.SetActive(false);
        }

        int rows = (countItems + 7) / 8;
        float bodyHeight = rows * TileHeight;
        ApplyPanelFold(_hintsRoot, _hintsHeader, _hintsBody, ModConfig.CollapseBeltHints, bodyHeight);
    }

    private HintTile CreateHintTile()
    {
        var tile = new HintTile();
        tile.Root = UiKit.Rect("hint-tile", _hintsBody, 0f, 0f, TileHeight, TileHeight);
        tile.Button = UiKit.ClickArea(tile.Root.gameObject, () => OnHintTileClicked(tile));

        var iconGo = new GameObject("icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(tile.Root, false);
        var iconRt = (RectTransform)iconGo.transform;
        UiKit.PlaceTopLeft(iconRt, 3f, -3f, 40f, 40f);
        tile.Icon = iconGo.GetComponent<Image>();
        tile.Icon.raycastTarget = false;
        tile.Icon.preserveAspect = true;

        tile.CountText = UiKit.Label(_textTemplate, tile.Root, "item-count", "",
            0f, -23f, 42f, 18f, 12, TextAnchor.LowerRight, new Color(0.64f, 0.86f, 1f, 0.9f));
        _hintTiles.Add(tile);
        return tile;
    }

    private void OnHintTileClicked(HintTile tile)
    {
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

    private float ApplyPanelFold(RectTransform root, FoldHeader header, RectTransform body,
        ConfigEntry<bool> collapseEntry, float bodyHeight)
    {
        bool foldEnabled = ModConfig.EnableFolding.Value;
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

        int rowCount = Loc.Chinese ? KeyHintRowsZh.Length : KeyHintRowsEn.Length;
        float height = 2f + rowCount * 18f + 4f + 18f + 8f;
        ApplyPanelFold(_keyHintsRoot, _keyHintsHeader, _keyHintsBody, ModConfig.CollapseKeyHints, height);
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
        if (oldItemId <= 0 || oldItemId == 1131 || !RuntimeState.WorldEditsAllowed || !ModConfig.TierEditing.Value) return;
        if (_inspector == null || _inspector.blueprint == null) return;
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
                if (building == null || building.itemId != oldItemId) continue;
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
