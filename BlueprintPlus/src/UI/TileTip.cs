using System;
using BlueprintPlus.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BlueprintPlus.UI;

/// <summary>
/// Hover tooltip for the inspector's custom recipe, logistics and belt-marker
/// tiles. The native facility tiles use UIButton.tips, which can show an item
/// or a recipe but cannot pass UIItemTip's isRecipe flag; this component calls
/// the same native UIItemTip / UIButtonTip prefabs directly so the recipe tile
/// matches the native recipe picker (including its proliferation note).
/// </summary>
internal sealed class TileTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    private enum Kind
    {
        None,
        Item,
        Recipe,
        Simple,
    }

    private Kind _kind;
    private int _id;
    private string _title = "";
    private string _body = "";
    private RectTransform _anchor;
    private float _delay = 0.2f;
    private int _corner = 2;
    private Vector2 _offset;
    private bool _topLevel;
    private int _level;

    private bool _inside;
    private float _elapsed;
    private MonoBehaviour _tip;
    private bool _warned;

    internal void Configure(RectTransform anchor, float delay, int corner, Vector2 offset, bool topLevel, int level)
    {
        _anchor = anchor;
        _delay = Mathf.Max(0f, delay);
        _corner = corner == 0 ? 8 : corner;
        _offset = offset;
        _topLevel = topLevel;
        _level = level;
    }

    internal void SetItem(int itemId)
    {
        if (itemId <= 0)
        {
            Clear();
            return;
        }
        _kind = Kind.Item;
        _id = itemId;
        OnContentChanged();
    }

    internal void SetRecipe(int recipeId)
    {
        if (recipeId <= 0)
        {
            Clear();
            return;
        }
        _kind = Kind.Recipe;
        _id = recipeId;
        OnContentChanged();
    }

    internal void SetSimple(string title, string body)
    {
        if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(body))
        {
            Clear();
            return;
        }
        _kind = Kind.Simple;
        _id = 0;
        _title = title ?? "";
        _body = body ?? "";
        OnContentChanged();
    }

    internal void Clear()
    {
        _kind = Kind.None;
        _id = 0;
        _title = "";
        _body = "";
        HideTip();
    }

    internal void HideNow()
    {
        _inside = false;
        _elapsed = 0f;
        HideTip();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        _inside = true;
        _elapsed = 0f;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        _inside = false;
        _elapsed = 0f;
        HideTip();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        // The picker opens on the same click; never leave the tip over it.
        _inside = false;
        _elapsed = 0f;
        HideTip();
    }

    private void OnDisable()
    {
        _inside = false;
        _elapsed = 0f;
        HideTip();
    }

    private void OnDestroy()
    {
        HideTip();
    }

    private void Update()
    {
        if (!_inside || _kind == Kind.None || _tip != null) return;
        _elapsed += Time.unscaledDeltaTime;
        if (_elapsed >= _delay) Show();
    }

    private void OnContentChanged()
    {
        if (_kind == Kind.None)
        {
            HideTip();
            return;
        }
        if (!_inside) return;
        if (_tip != null) Show();
    }

    private void Show()
    {
        if (!_inside || _kind == Kind.None || _anchor == null || UIRoot.instance == null) return;
        if (UIRoot.tipLevel < _level) return;
        HideTip();
        try
        {
            switch (_kind)
            {
                case Kind.Item:
                    ShowItem();
                    break;
                case Kind.Recipe:
                    ShowRecipe();
                    break;
                case Kind.Simple:
                    ShowSimple(_title, _body);
                    break;
            }
        }
        catch (Exception e)
        {
            if (!_warned)
            {
                _warned = true;
                BlueprintPlusPlugin.Log.LogWarning("Inspector tile tooltip failed: " + e.Message);
            }
            HideTip();
        }
    }

    private void ShowItem()
    {
        ItemProto item = LDB.items != null ? LDB.items.Select(_id) : null;
        if (item == null)
        {
            return;
        }
        // UIItemTip dereferences GameMain.history; keep the inspector safe even
        // if a caller reaches it before a history exists.
        if (GameMain.history == null)
        {
            ShowSimple(item.name, item.description);
            return;
        }
        UIItemTip tip = UIItemTip.Create(_id, _corner, _offset, _anchor, 0, 0, UIButton.ItemTipType.Other);
        _tip = tip;
    }

    private void ShowRecipe()
    {
        RecipeProto recipe = LDB.recipes != null ? LDB.recipes.Select(_id) : null;
        if (recipe == null)
        {
            return;
        }
        if (GameMain.history == null)
        {
            ShowSimple(recipe.name, recipe.description);
            return;
        }
        UIItemTip tip = UIItemTip.Create(-_id, _corner, _offset, _anchor, 0, 0,
            UIButton.ItemTipType.Recipe, cannothand: false, cannotInc: false, isRecipe: true, isSign: false);
        _tip = tip;
    }

    private void ShowSimple(string title, string body)
    {
        if (UIRoot.instance == null) return;
        // Zero width lets UIButtonTip size a short one-liner; a fixed content
        // width makes long signal/tech descriptions wrap instead of running off
        // the screen (same approach as the decoration tiles).
        int width = string.IsNullOrEmpty(body) || body.Length <= 18 ? 0 : 320;
        UIButtonTip tip = UIButtonTip.Create(_topLevel, title ?? "", body ?? "", _corner, _offset, width, _anchor, "", "");
        _tip = tip;
        ClampTip(tip.trans);
    }

    private static void ClampTip(RectTransform trans)
    {
        if (trans == null || trans.parent == null) return;
        var parent = trans.parent as RectTransform;
        if (parent == null) return;
        trans.anchoredPosition = InspectorTipRules.ClampTipPosition(
            trans.anchoredPosition, trans.anchorMin, parent.rect, trans.rect);
    }

    private void HideTip()
    {
        if (_tip != null)
        {
            UnityEngine.Object.Destroy(_tip.gameObject);
            _tip = null;
        }
    }
}
