using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using static DarkFogWorkshop.DarkFogWorkshop;

namespace DarkFogWorkshop
{
    // 仅挂在自己的问号上。原版 UIButton.LateUpdate 会懒建、复用和重设顶层提示的矩形。
    // 在画布重建前补一次布局，避免第一次悬停或重新进入时原生正文闪一帧。
    internal sealed class WorkshopTipLayout : MonoBehaviour
    {
        private static readonly FieldInfo TipField = AccessTools.Field(typeof(UIButton), "tip");
        private static readonly Color32 White = new Color32(227, 242, 250, 191);
        private static readonly Color32 Light = new Color32(182, 206, 221, 191);
        private static readonly Color32 Muted = new Color32(140, 168, 186, 191);
        private static readonly Color32 Blue = new Color32(113, 220, 252, 191);
        private static readonly Color32 Orange = new Color32(255, 187, 130, 191);
        private static readonly Color32 Green = new Color32(164, 228, 178, 191);
        private static readonly Color32 Rule = new Color32(102, 151, 180, 85);
        private const float Gap = 12f, Edge = 6f;
        private const int Pitch = 28;

        private readonly Dictionary<string, Graphic> _cells = new Dictionary<string, Graphic>();
        private readonly Vector3[] _corners = new Vector3[4];
        private UIButton _help;
        private RectTransform _window, _root;
        private WorkshopTip _view;
        private UISimpleGeneralTip _tip;
        private Vector2 _size;
        private int _revision;
        private bool _prices, _shift, _failed;

        internal void Bind(UIButton help, RectTransform window, WorkshopTip view)
        {
            _help = help;
            _window = window;
            _view = view;
            _failed = false;
        }

        private void OnEnable() => Canvas.preWillRenderCanvases += BeforeRender;
        private void OnDisable() => Canvas.preWillRenderCanvases -= BeforeRender;

        internal void Refresh(bool shift)
        {
            _shift = shift;
            BeforeRender();
        }

        private void BeforeRender()
        {
            if (_failed || _view == null || _window == null || _help == null || !_help._isPointerEnter || !_help.tipShowing) return;
            try
            {
                if (_tip == null || !_tip.gameObject.activeSelf)
                {
                    if (TipField == null) throw new MissingFieldException(typeof(UIButton).Name, "tip");
                    _tip = TipField.GetValue(_help) as UISimpleGeneralTip;
                    if (_tip == null) return; // 旧版 UI 仍用 UIButtonTip。
                    _root = null;
                    _cells.Clear();
                }
                if (_shift || _view.HasTable)
                {
                    if (_root == null || !_root.gameObject.activeSelf || _prices != _shift || _revision != _view.LayoutRevision)
                        Rebuild();
                    if (_tip.trans.sizeDelta != _size) _tip.trans.sizeDelta = _size;
                }
                else RestoreNative();
                Dock();
            }
            catch (Exception ex)
            {
                _failed = true;
                Log?.LogWarning($"[Workshop UI] Table unavailable; using the native tip: {ex}");
                _help.CloseTip(); // 下一次由原版重建，避免留下半套控件。
            }
        }

        private void RestoreNative()
        {
            if (_root == null || !_root.gameObject.activeSelf) return;
            _root.gameObject.SetActive(false);
            _tip.titleComp.enabled = _tip.subTextComp.enabled = true;
            _help.UpdateTip(); // 恢复原版字号、自动测高和边距。
        }

        private void Rebuild()
        {
            if (_root == null) _root = Node(_tip.trans, "dfw-layout");
            foreach (var cell in _cells.Values) cell.gameObject.SetActive(false);
            _root.gameObject.SetActive(true);
            _prices = _shift;
            _revision = _view.LayoutRevision;
            _size = _prices ? Prices() : Summary();
            _root.sizeDelta = _size;
            _tip.titleComp.enabled = _tip.subTextComp.enabled = false;
        }

        // 站窗可能被扩容模组缩放，提示则由原版挂在另一层画布。统一在提示父级计算。
        private void Dock()
        {
            var rect = _tip.trans;
            if (!(rect.parent is RectTransform canvas)) return;
            var bounds = canvas.rect;
            if (bounds.width <= Edge * 2 || bounds.height <= Edge * 2) return;
            _window.GetWorldCorners(_corners);
            float left = float.MaxValue, right = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                float x = canvas.InverseTransformPoint(_corners[i]).x;
                left = Mathf.Min(left, x);
                right = Mathf.Max(right, x);
            }
            var size = rect.rect.size;
            if (size.x <= 0 || size.y <= 0) return;
            float scale = Mathf.Min(1f, Mathf.Min((bounds.width - 2 * Edge) / size.x, (bounds.height - 2 * Edge) / size.y));
            float spaceLeft = left - Gap - bounds.xMin - Edge;
            float spaceRight = bounds.xMax - right - Gap - Edge;
            float room = Mathf.Max(spaceLeft, spaceRight);
            // 两边都不够时先小幅缩放。极窄屏不把字缩到难以阅读，退到更空的一边并贴屏。
            if (room >= size.x * 0.88f) scale = Mathf.Min(scale, room / size.x);
            size *= scale;
            var localScale = new Vector3(scale, scale, 1);
            if (rect.localScale != localScale) rect.localScale = localScale;
            float x0 = spaceRight >= size.x || spaceRight > spaceLeft ? right + Gap : left - Gap - size.x;
            ((RectTransform)_help.transform).GetWorldCorners(_corners);
            float top = canvas.InverseTransformPoint(_corners[0]).y;
            x0 = Mathf.Clamp(x0, bounds.xMin + Edge, bounds.xMax - size.x - Edge);
            top = Mathf.Clamp(top, bounds.yMin + size.y + Edge, bounds.yMax - Edge);
            var pos = new Vector2(x0 + rect.pivot.x * size.x, top - (1 - rect.pivot.y) * size.y);
            pos -= bounds.min + Vector2.Scale(bounds.size, rect.anchorMin);
            pos.x = Mathf.Round(pos.x);
            pos.y = Mathf.Round(pos.y);
            if (rect.anchoredPosition != pos) rect.anchoredPosition = pos;
        }

        private static RectTransform Node(RectTransform parent, string name)
        {
            var obj = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)obj.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = Vector2.zero;
            return rect;
        }

        private T Cell<T>(string name, float x, float y, float w, float h) where T : Graphic
        {
            if (!_cells.TryGetValue(name, out var cell))
            {
                cell = Node(_root, "dfw-" + name).gameObject.AddComponent<T>();
                cell.raycastTarget = false;
                _cells.Add(name, cell);
            }
            cell.rectTransform.sizeDelta = new Vector2(w, h);
            cell.rectTransform.anchoredPosition = new Vector2(x, -y + h / 2);
            cell.gameObject.SetActive(true);
            return (T)cell;
        }

        // 只借原生字体和材质；不复制本地化、指针事件和原生控制器。行高不足不能吞掉英文。
        private Text Label(string name, float x, float y, float w, string value, Color32 color,
            int size = 14, TextAnchor anchor = TextAnchor.MiddleLeft, bool wrap = false)
        {
            var text = Cell<Text>(name, x, y, w, 24);
            var sample = name == "title" ? _tip.titleComp : _tip.subTextComp;
            text.font = sample.font;
            text.material = sample.material;
            text.fontStyle = FontStyle.Normal;
            text.color = color;
            text.alignment = anchor;
            text.supportRichText = false;
            text.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.text = value;
            text.fontSize = size;
            if (!wrap)
                while (text.fontSize > 11 && text.preferredWidth > w) --text.fontSize;
            return text;
        }

        private void Bar(string name, float x, float y, float width, float height = 1) =>
            Cell<Image>(name, x, y, width, height).color = Rule;

        private void Icon(string name, float x, float y, int id, int size = 21)
        {
            var icon = Cell<Image>(name, x, y, size, size);
            icon.sprite = LDB.items.Select(id)?.iconSprite;
            icon.preserveAspect = true;
            icon.enabled = icon.sprite != null;
        }

        private Vector2 Summary()
        {
            const TextAnchor right = TextAnchor.MiddleRight;
            bool zh = Localization.isZHCN;
            int w = zh ? 392 : 510, end = w - 18, second = zh ? 140 : 214;
            int priceX = zh ? 180 : 258;
            Label("title", 17, 23, w / 2, Tr("黑雾工坊", "Dark Fog Workshop"), White, 17);
            var status = Label("status", w / 2, 23, w / 2 - 18, _view.ProductionText, _view.StatusColor, 15, right);
            var tint = _view.StatusColor;
            tint.a = 191f / 255;
            status.color = tint;
            Label("indicator", Mathf.Max(w / 2 - 15, end - status.preferredWidth - 18), 23, 14, "●", tint, 10);
            Bar("top-line", 17, 44, w - 34);
            Icon("matrix-icon", 16, 65, _view.MatrixId, 23);
            Label("matrix-name", 47, 65, second - 52, ItemName(_view.MatrixId), White, 15);
            Label("consume-label", second, 65, 90, Tr("预计消耗", "Est. use"), Light);
            Label("consume-value", second + 90, 65, end - second - 90, _view.ConsumptionText, White, 15, right);
            if (_view.Eligible)
            {
                Label("refill-label", 17, 94, 107, Tr("元数据补仓", "Metadata refill"), Light);
                Label("refill-state", 128, 94, w - 274, _view.RefillStateText, !_view.Enabled ? Muted : _view.RefillPaused ? Orange : Green);
                Label("refill-limit", end - 125, 94, 125, _view.RefillLimitText, Light, 14, right);
            }
            int delta = _view.Eligible ? 0 : -Pitch;
            Bar("output-line", 17, 114 + delta, w - 34);
            Label("slot-label", 17, 132 + delta, 37, Tr("槽位", "Slot"), Muted, 13);
            Label("out-label", 78, 132 + delta, priceX - 80, Tr("黑雾材料", "Dark Fog materials"), Muted, 13);
            Label("yield-label", priceX, 132 + delta, end - priceX, Tr("预计产出", "Estimated output"), Muted, 13, right);
            for (int i = 0; i < _view.RowCount; ++i)
            {
                int y = 158 + delta + i * Pitch, id = _view.RowId(i);
                string key = "out-" + i + "-";
                Label(key + "slot", 16, y, 28, _view.RowSlot(i).ToString(), Light, 15, TextAnchor.MiddleCenter);
                Icon(key + "icon", 52, y, id);
                Label(key + "name", 78, y, priceX - 82, ItemName(id), White);
                Label(key + "value", priceX, y, end - priceX, _view.RowResult(i), _view.RowWorking(i) ? Blue : Orange, 14, right);
            }
            int bottom = 151 + delta + Pitch * _view.RowCount;
            Bar("footer-line", 17, bottom, w - 34);
            int middle = zh ? 184 : 218;
            Label("credit", 17, bottom + 17, middle - 22, _view.CreditText, Light, 13);
            Label("research", middle, bottom + 17, end - middle - 88, _view.ResearchText, Light, 13);
            Label("bonus", end - 86, bottom + 17, 86, _view.BonusText, Light, 13, right);
            if (!string.IsNullOrEmpty(_view.FooterNote))
            {
                var note = Label("note", 17, bottom + 32, w - 34, _view.FooterNote, Orange, 13, TextAnchor.UpperLeft, true);
                int height = Mathf.Max(22, Mathf.CeilToInt(note.preferredHeight));
                note.rectTransform.sizeDelta = new Vector2(w - 34, height);
                note.rectTransform.anchoredPosition = new Vector2(17, -bottom - 32);
                bottom += height + 4;
            }
            Cell<Image>("shift-bg", 17, bottom + 44, 44, 22).color = new Color32(69, 128, 159, 85);
            Label("shift-key", 17, bottom + 44, 44, "Shift", White, 13, TextAnchor.MiddleCenter);
            Label("shift-action", 70, bottom + 44, end - 70, Tr("按住查看算力表", "Hold for point values"), Muted, 13);
            return new Vector2(w, bottom + 65);
        }

        private Vector2 Prices()
        {
            int half = Localization.isZHCN ? 212 : 272;
            int w = 2 * half;
            Label("title", 18, 22, half + 45, Tr("黑雾工坊  ·  算力表", "Dark Fog Workshop  ·  Point values"), White, 16);
            Label("release", half + 48, 22, half - 66, Tr("松开 Shift 返回", "Release Shift to return"), Muted, 13, TextAnchor.MiddleRight);
            Bar("top-line", 16, 42, w - 32);
            Bar("column-line", half, 141, 1, 174);
            for (int col = 0; col < 2; ++col)
            {
                int x = 18 + col * half;
                bool input = col == 0;
                var color = input ? Blue : Orange;
                Label("price-label-" + col, x, 63, half - 112, input ? Tr("科学矩阵", "Science matrices") : Tr("黑雾材料", "Dark Fog materials"), color);
                Label("price-unit-" + col, x + half - 110, 63, 74, input ? Tr("提供点数", "Provided") : Tr("所需点数", "Required"), color, 13, TextAnchor.MiddleRight);
                for (int j = 0; j < 6; ++j)
                {
                    int i = j + col * 6, y = 89 + 25 * j;
                    string key = "price-" + i + "-";
                    var value = Label(key + "value", x + half - 126, y, 90, _view.PriceText(i), Light, 15, TextAnchor.MiddleRight);
                    Label(key + "name", x, y, half - 42 - Mathf.Ceil(value.preferredWidth), ItemName(WorkshopTip.PriceId(i)), White);
                }
            }
            return new Vector2(w, 244);
        }
    }
}
