using System;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static BlueprintPlus.UI.Loc;
using static BlueprintPlus.UI.QuickBlueprintLayout;
using static BlueprintPlus.UI.QuickBlueprintWindow;
using Quick = BlueprintPlus.Features.QuickBlueprintFeature;
using Shelf = BlueprintPlus.Features.QuickBlueprintShelf;

namespace BlueprintPlus.UI;

internal sealed class QuickBlueprintSlot : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler,
    IBeginDragHandler, IDragHandler, IDropHandler, IEndDragHandler
{
    internal int Index { get; private set; }
    private QuickBlueprintWindow _owner;
    private UIBlueprintFileItem _prefab, _picture;
    private Text _name, _symbol;
    private Image _rim, _useRim;
    private GameObject _useBadge;
    private Text _useBadgeText;
    private CanvasGroup _group;
    private UIButton _hint;
    private bool _hover, _error, _inUse;

    internal void Init(QuickBlueprintWindow owner, int index, UIBlueprintFileItem prefab)
    {
        _owner = owner;
        _prefab = prefab;
        Index = index;
        _group = gameObject.AddComponent<CanvasGroup>();
        _hint = Hint(gameObject);
        _hint.tips.width = 320;
        _useRim = Fill(transform, "in-use-rim", -3, -3, SlotW + 6, SlotH + 6, InUseRim);
        _useRim.rectTransform.SetAsFirstSibling();
        _useRim.gameObject.SetActive(false);
        _rim = Fill(transform, "outline", -1, -1, SlotW + 2, SlotH + 2, Sky);
        Fill(transform, "well", 0, 0, SlotW, SlotH, Inset);
        _symbol = owner.Label(transform, "empty", 0, 0, SlotW, SlotH, 22, Sky);
        // Fallback for missing files only. A valid card uses its own stock shortText.
        _name = owner.Label(transform, "missing-name", 4, SlotH - 33, SlotW - 8, 29, 12, Gold);
        var shadow = _name.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0,0,0,.8f);
        shadow.effectDistance = new Vector2(1,-1);
        var badge = Fill(transform, "in-use-badge", 4, 4, 46, 17, InUseBadge);
        _useBadge = badge.gameObject;
        _useBadgeText = owner.Label(badge.transform, "label", 0, 0, 46, 17, 11, Color.white, true);
        _useBadge.SetActive(false);
    }

    private void MakeThumbnail()
    {
        // Stock card layout already understands every icon arrangement. It only loads
        // the header. Do not call _Init/_Open: those register the library click handlers.
        var holder = UiKit.Rect("thumbnail", transform, 0, 0, SlotW, SlotH);
        holder.SetSiblingIndex(_name.transform.GetSiblingIndex());
        holder.gameObject.SetActive(false);
        _picture = Instantiate(_prefab, holder, false);
        _picture.button.onClick = new Button.ButtonClickedEvent();
        _picture.button.enabled = false;
        _picture.uibutton.enabled = false;
        _picture.enabled = false;
        foreach (var graphic in _picture.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        foreach (var handler in _picture.GetComponentsInChildren<EventTrigger>(true)) handler.enabled = false;
        _picture.gameObject.SetActive(true);
    }

    internal void Display(string relative, bool invalid)
    {
        _hint.CloseTip();
        _hover = false;
        _error = invalid;
        bool empty = string.IsNullOrEmpty(relative);
        string title = empty ? "" : Path.GetFileNameWithoutExtension(relative);
        if (!empty && !invalid)
        {
            try
            {
                if (!Shelf.TryFullPath(GameConfig.blueprintFolder, relative, out var path) || !File.Exists(path)) _error = true;
                else
                {
                    if (!_picture) MakeThumbnail();
                    _picture.SetItemLayout(0, false, path, title);
                    UiKit.PlaceTopLeft(_picture.rectTrans, 0, 0, SlotW, SlotH);
                    _error = _picture.bgImage.sprite == _picture.fileSpriteGrey;
                    if (!_error && !string.IsNullOrWhiteSpace(_picture.shortName)) title = _picture.shortName;
                }
            }
            catch (Exception e)
            {
                _error = true;
                BlueprintPlusPlugin.Log?.LogWarning($"Quick blueprint thumbnail {Index+1}: {e.Message}");
            }
        }
        if (_picture) _picture.transform.parent.gameObject.SetActive(!empty && !_error);
        _symbol.text = empty ? "+" : _error ? "!" : "";
        _symbol.color = _error ? Gold : Sky;
        _symbol.rectTransform.anchoredPosition = new Vector2(0, _error ? 8 : 0);
        _name.gameObject.SetActive(_error);
        if (_error) Shorten(_name, title);
        _hint.tips.tipTitle = empty ? L("添加蓝图", "Add blueprint") : _error ? L("蓝图不可用", "Blueprint unavailable") :
            L($"快速蓝图库 · {Index + 1}", $"Quick Blueprint Library · {Index + 1}");
        _hint.tips.tipText = empty ? L("点击选图，或把蓝图库中的蓝图拖到这里。", "Click to select or drag a blueprint here from the library.") :
            title.Replace('<', '＜').Replace('>', '＞') + "\n" + relative + "\n" +
            (_error ? L("请检查原图，或右键重新绑定。", "Check the original or right-click to rebind.") :
                L("双击使用 · 拖动换位 · 右键管理", "Double-click to use · Drag to swap · Right-click to manage"));
        UpdateRim();
    }

    internal void SetInUse(bool inUse)
    {
        _inUse = inUse;
        if (_useRim) _useRim.gameObject.SetActive(inUse);
        if (_useBadge) _useBadge.SetActive(inUse);
        if (inUse && _useBadgeText) _useBadgeText.text = L("使用中", "IN USE");
        UpdateRim();
    }

    // Keep the original thin hover/pick rim distinct; the 3-unit in-use ring stays outside it.
    private void UpdateRim() => _rim.color = _hover || Quick.Picking == Index ? Sky :
        _error ? Gold : _inUse ? InUseRim : new Color32(76,105,125,255);
    internal void Fade(bool dragging)
    {
        _group.alpha = dragging ? .54f : 1;
        if (dragging) _hint.CloseTip();
    }

    public void OnPointerEnter(PointerEventData e)
    {
        _hover = true;
        UpdateRim();
        var rt = (RectTransform)transform;
        var pos = UIRoot.WorldToScreenPoint(rt.TransformPoint(rt.rect.center));
        _hint.tips.corner = pos.x < Screen.width * .5f ? 6 : 4;
        // Shift away from the top and bottom edges for the long, wrapped relative path.
        float y = pos.y / Mathf.Max(1, Screen.height);
        _hint.tips.offset = new Vector2(_hint.tips.corner == 6 ? 6 : -6,
            (Mathf.Clamp(y, .24f, .76f) - y) * UICanvasScalerHandler.uiLayoutHeight);
    }

    public void OnPointerExit(PointerEventData e) { _hover = false; UpdateRim(); }
    public void OnPointerClick(PointerEventData e)
    {
        if (e.dragging || e.button == PointerEventData.InputButton.Middle) return;
        _hint.CloseTip();
        Quick.Click(Index, e.button == PointerEventData.InputButton.Right);
    }
    public void OnBeginDrag(PointerEventData e)
    {
        e.eligibleForClick = false;
        if (e.button == PointerEventData.InputButton.Left) _owner.BeginDrag(Index);
    }
    public void OnDrag(PointerEventData e) { } // Capture the drag instead of passing it up to the window.
    public void OnDrop(PointerEventData e) => _owner.Drop(Index, e.pointerDrag);
    public void OnEndDrag(PointerEventData e) => _owner.EndDrag();
}
