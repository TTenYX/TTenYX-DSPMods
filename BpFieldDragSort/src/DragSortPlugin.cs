using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BpFieldDragSort;

[BepInPlugin("TTenYX.BpFieldDragSort", "BpFieldDragSort", "0.1.2")]
public sealed class BpFieldDragSortPlugin : BaseUnityPlugin
{
    internal static ManualLogSource Log;
    private static ConfigEntry<bool> _enabled;
    private static Harmony _harmony;
    private static readonly Dictionary<string, float> WarnSlots = new Dictionary<string, float>();

    public void Awake()
    {
        Log = Logger;
        _enabled = Config.Bind("General", "Enabled", true, "Enable drag-sort of blueprint properties in the Blueprint Browser.\n在蓝图库中启用蓝图属性拖动排序。");
        _enabled.SettingChanged += (_, __) =>
        {
            if (_enabled.Value) Enable();
            else Disable();
        };
        if (_enabled.Value) Enable();
        else Log.LogInfo("disabled by config");
    }

    private static void Enable()
    {
        if (_harmony != null) return;
        var harmony = new Harmony("TTenYX.BpFieldDragSort");
        try
        {
            harmony.PatchAll(typeof(Patches));
        }
        catch (Exception e)
        {
            harmony.UnpatchSelf();
            Log.LogError($"Harmony install failed, mod disabled: {e}");
            return;
        }
        _harmony = harmony;
        string mvid = typeof(BpFieldDragSortPlugin).Assembly.ManifestModule.ModuleVersionId.ToString("N");
        Log.LogInfo($"BpFieldDragSort 0.1.2 build={mvid.Substring(0, 8)} hooks installed");
    }

    private static void Disable()
    {
        if (_harmony == null) return;
        try { DragSession.Shutdown(); } catch (Exception e) { Log.LogWarning("drag shutdown failed: " + e.Message); }
        try { _harmony.UnpatchSelf(); } catch (Exception e) { Log.LogWarning("unpatch failed: " + e.Message); }
        _harmony = null;
        Log.LogInfo("disabled by config");
    }

    public void Update()
    {
        if (_enabled != null && _enabled.Value) DragSession.Tick();
    }

    internal static void WarnOncePer(string key, string message)
    {
        float now = Time.unscaledTime;
        if (WarnSlots.TryGetValue(key, out float t) && now - t < 10f)
        {
            return;
        }
        WarnSlots[key] = now;
        Log.LogWarning(message);
    }
}

[HarmonyPatch]
internal static class Patches
{
    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIBlueprintInspector), "Refresh")]
    public static void AfterRefresh(UIBlueprintInspector __instance)
    {
        DragSession.OnInspectorRefresh(__instance);
    }
}

internal static class DragSession
{
    private const float SlotY0 = -160f;
    private const float Pitch = 50f;
    private const float EdgeZone = 44f;
    private const float ScrollSpeed = 260f;
    private const string HandleName = "bpt-drag-handle";

    private static readonly FieldInfo FiRows = AccessTools.Field(typeof(UIBlueprintInspector), "fieldEntryList");
    private static readonly FieldInfo FiCount = AccessTools.Field(typeof(UIBlueprintInspector), "fieldEntryActiveCount");

    private static readonly Dictionary<UIBpFieldEntry, GameObject> Handles = new Dictionary<UIBpFieldEntry, GameObject>();

    private static bool _dragging;
    private static UIBlueprintInspector _insp;
    private static List<UIBpFieldEntry> _order;
    private static readonly List<float> _xs = new List<float>();
    private static UIBpFieldEntry _row;
    private static object _blueprint;
    private static int _dragIdx = -1;
    private static int _target = -1;
    private static float _grabDY;
    private static RectTransform _parent;
    private static RectTransform _viewport;
    private static ScrollRect _scroll;
    private static RectTransform _content;
    private static Camera _uiCam;
    private static bool _layoutMode;
    private static CanvasGroup _dragGroup;
    private static readonly HashSet<int> DiagLogged = new HashSet<int>();
    private static readonly List<UIBpFieldEntry> StaleRows = new List<UIBpFieldEntry>();

    public static void OnInspectorRefresh(UIBlueprintInspector insp)
    {
        try
        {
            EnsureHandles(insp);
        }
        catch (Exception e)
        {
            BpFieldDragSortPlugin.WarnOncePer("ensure", $"ensure drag handles failed: {e}");
        }
    }

    private static bool IsBrowser(UIBlueprintInspector insp)
    {
        return insp != null && insp.usage == UIBlueprintInspector.EUsage.Browser;
    }

    private static List<UIBpFieldEntry> ActiveRows(UIBlueprintInspector insp)
    {
        var rows = new List<UIBpFieldEntry>();
        var list = (List<UIBpFieldEntry>)FiRows.GetValue(insp);
        int count = (int)FiCount.GetValue(insp);
        for (int i = 0; i < count && list != null && i < list.Count; i++)
        {
            if (list[i] != null && list[i].active)
            {
                rows.Add(list[i]);
            }
        }
        return rows;
    }

    private static void EnsureHandles(UIBlueprintInspector insp)
    {
        bool browser = IsBrowser(insp);
        var list = (List<UIBpFieldEntry>)FiRows.GetValue(insp);
        int count = (int)FiCount.GetValue(insp);
        if (list == null)
        {
            return;
        }
        for (int i = 0; i < list.Count; i++)
        {
            var row = list[i];
            if (row == null)
            {
                continue;
            }
            if (!Handles.TryGetValue(row, out GameObject go) || go == null)
            {
                if (i >= count)
                {
                    continue;
                }
                go = CreateHandle(row);
                Handles[row] = go;
            }
            if (i >= count || !browser)
            {
                go.SetActive(false);
            }
            else if (go.transform is RectTransform grt)
            {
                PositionHandle(row, grt);
            }
        }
    }

    private static GameObject CreateHandle(UIBpFieldEntry row)
    {
        // Child of the row itself: the row rect is the only rectangle we can measure reliably
        // (the × button lives in a sibling container, and BlueprintTweaks reparents the groups).
        Transform parent = row.rt != null ? row.rt : row.fieldNameUIInput.transform;
        var go = new GameObject(HandleName, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(1f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(100f, 20f);

        // The zone stays the hit area; the grip is a visual child so it can brighten on hover
        // without changing what the pointer actually grabs.
        var blocker = go.AddComponent<Image>();
        blocker.color = new Color(1f, 1f, 1f, 0f);
        blocker.raycastTarget = true;

        Image plate = AddVisual(go.transform, "plate", new Vector2(22f, 20f), Vector2.zero,
            new Color(0.10f, 0.12f, 0.16f, 0.45f));
        Image[] bars = new Image[3];
        for (int i = 0; i < bars.Length; i++)
        {
            bars[i] = AddVisual(go.transform, "bar" + i, new Vector2(12f, 2f),
                new Vector2(0f, 4f - i * 4f), new Color(0.82f, 0.86f, 0.92f, 0.62f));
        }

        var mono = go.AddComponent<DragHandleMono>();
        mono.Row = row;
        mono.Plate = plate;
        mono.Bars = bars;
        go.SetActive(false);
        PositionHandle(row, rt);
        return go;
    }

    private static Image AddVisual(Transform parent, string name, Vector2 size, Vector2 position, Color color)
    {
        var child = new GameObject(name, typeof(RectTransform), typeof(Image));
        child.transform.SetParent(parent, false);
        var rect = (RectTransform)child.transform;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        var image = child.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    /// <summary>
    /// Places the drag zone beside the vanilla delete (×) button using its measured world
    /// corners, so the zone lands at the real button line even when other mods reflow the row.
    /// </summary>
    private static void PositionHandle(UIBpFieldEntry row, RectTransform zone)
    {
        try
        {
            var rowRt = row.rt;
            if (rowRt == null || zone.parent != rowRt)
            {
                return;
            }
            // Row-local geometry (measured: 374x48 in custom-field-content, pitch 50):
            // right-aligned over the property-name line, clear of the vanilla × / icon buttons.
            float w = Mathf.Clamp(rowRt.rect.width * 0.27f, 60f, 140f);
            float h = 20f;
            float rowH = Mathf.Max(24f, rowRt.rect.height);
            zone.sizeDelta = new Vector2(w, h);
            zone.anchoredPosition = new Vector2(-8f - w * 0.5f, -rowH * 0.25f);
        }
        catch (Exception e)
        {
            BpFieldDragSortPlugin.WarnOncePer("zone", $"position handle failed: {e}");
        }
    }

    public static void BeginDrag(UIBpFieldEntry row)
    {
        if (_dragging || row == null)
        {
            return;
        }
        var insp = row.parent;
        if (insp == null || !insp.active || !IsBrowser(insp))
        {
            return;
        }
        var rows = ActiveRows(insp);
        int idx = rows.IndexOf(row);
        if (idx < 0 || rows.Count < 2)
        {
            return;
        }
        _insp = insp;
        _blueprint = insp.blueprint;
        _order = rows;
        _row = row;
        _dragIdx = idx;
        _target = idx;
        _dragging = true;
        _xs.Clear();
        for (int i = 0; i < rows.Count; i++)
        {
            _xs.Add(rows[i].rt.anchoredPosition.x);
        }
        _parent = (RectTransform)row.rt.parent;
        _scroll = insp.inspectorScroll;
        _viewport = _scroll != null ? _scroll.viewport : null;
        _content = _scroll != null ? _scroll.content : _parent;
        var canvas = _parent.GetComponentInParent<Canvas>();
        _uiCam = canvas != null ? canvas.worldCamera : null;
        // A layout group owns the child positions; writing anchoredPosition there fights the
        // layout and can stack rows on top of each other. In that case reorder siblings only.
        _layoutMode = _parent.GetComponent<LayoutGroup>() != null
                   || (_content != null && _content.GetComponent<LayoutGroup>() != null);
        _grabDY = row.rt.anchoredPosition.y - PointerLocal(Input.mousePosition).y;
        // The lifted row must stay see-through, otherwise it hides every row underneath.
        try
        {
            var group = row.rt.GetComponent<CanvasGroup>();
            if (group == null)
            {
                group = row.rt.gameObject.AddComponent<CanvasGroup>();
            }
            group.alpha = 0.62f;
            _dragGroup = group;
        }
        catch (Exception e)
        {
            BpFieldDragSortPlugin.WarnOncePer("alpha", $"row alpha failed: {e}");
        }
        LogDiagnosticsOnce(insp, row);
        BpFieldDragSortPlugin.Log.LogInfo($"drag start idx={_dragIdx} rows={rows.Count}");
    }

    public static void OnDragged()
    {
        // Row positioning is driven per-frame from Tick().
    }

    public static void EndDrag()
    {
        if (!_dragging)
        {
            return;
        }
        _dragging = false;
        RestoreRowAlpha();
        try
        {
            if (!ContextValid())
            {
                SnapBack();
                return;
            }
            ApplyOrder();
        }
        catch (Exception e)
        {
            BpFieldDragSortPlugin.WarnOncePer("apply", $"apply order failed: {e}");
            SnapBack();
        }
        finally
        {
            ClearSession();
        }
    }

    private static bool ContextValid()
    {
        if (_insp == null || _order == null || _blueprint == null) return false;
        if (!_insp.active || !ReferenceEquals(_insp.blueprint, _blueprint)) return false;
        for (int i = 0; i < _order.Count; i++)
        {
            UIBpFieldEntry row = _order[i];
            if (row == null || row.rt == null || !row.active) return false;
        }
        return true;
    }

    private static void ClearSession()
    {
        _order = null;
        _row = null;
        _insp = null;
        _blueprint = null;
    }

    private static void RestoreRowAlpha()
    {
        if (_dragGroup != null)
        {
            try
            {
                _dragGroup.alpha = 1f;
            }
            catch
            {
                // The row may already be destroyed together with the window.
            }
            _dragGroup = null;
        }
    }

    private static void SnapBack()
    {
        try
        {
            if (_insp != null && _insp.active)
            {
                _insp.Refresh(true, false, true);
            }
        }
        catch
        {
            // The window may be closing; nothing to recover.
        }
    }

    public static void Tick()
    {
        UpdateHandleVisibility();
        if (!_dragging)
        {
            return;
        }
        if (_row == null || _insp == null || !_insp.active || _order == null ||
            !ReferenceEquals(_insp.blueprint, _blueprint))
        {
            Cancel();
            return;
        }
        AutoScroll();
        PositionRows(Input.mousePosition);
    }

    private static void UpdateHandleVisibility()
    {
        PruneHandles();
        foreach (var kv in Handles)
        {
            var row = kv.Key;
            if (row == null || kv.Value == null)
            {
                continue;
            }
            bool want;
            if (_dragging)
            {
                want = ReferenceEquals(row, _row);
            }
            else
            {
                var insp = row.parent;
                want = insp != null && insp.active && IsBrowser(insp) && row.active && row.mouseIn;
            }
            if (kv.Value.activeSelf != want)
            {
                kv.Value.SetActive(want);
            }
        }
    }

    private static void Cancel()
    {
        _dragging = false;
        RestoreRowAlpha();
        ClearSession();
    }

    internal static void Shutdown()
    {
        Cancel();
        foreach (var kv in Handles)
        {
            if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
        }
        Handles.Clear();
        StaleRows.Clear();
    }

    private static void PruneHandles()
    {
        StaleRows.Clear();
        foreach (var kv in Handles)
        {
            if (kv.Key == null || kv.Value == null) StaleRows.Add(kv.Key);
        }
        if (StaleRows.Count == 0) return;
        var keep = new Dictionary<UIBpFieldEntry, GameObject>();
        foreach (var kv in Handles)
        {
            if (kv.Key != null && kv.Value != null) keep[kv.Key] = kv.Value;
        }
        Handles.Clear();
        foreach (var kv in keep) Handles[kv.Key] = kv.Value;
    }

    private static void AutoScroll()
    {
        if (_viewport == null || _scroll == null || _content == null || _content.rect.height <= 1f)
        {
            return;
        }
        var corners = new Vector3[4];
        _viewport.GetWorldCorners(corners);
        float top = corners[1].y;
        float bottom = corners[0].y;
        float py = Input.mousePosition.y;
        float delta = 0f;
        if (py > top - EdgeZone)
        {
            float over = Mathf.Clamp01((py - (top - EdgeZone)) / EdgeZone);
            delta = ScrollSpeed * over * Time.unscaledDeltaTime;
        }
        else if (py < bottom + EdgeZone)
        {
            float over = Mathf.Clamp01(((bottom + EdgeZone) - py) / EdgeZone);
            delta = -ScrollSpeed * over * Time.unscaledDeltaTime;
        }
        if (Mathf.Abs(delta) > 0.0001f)
        {
            _scroll.verticalNormalizedPosition = Mathf.Clamp01(
                _scroll.verticalNormalizedPosition + delta / _content.rect.height);
        }
    }

    private static void PositionRows(Vector2 pointer)
    {
        int n = _order.Count;
        if (_layoutMode)
        {
            int slot = LayoutTargetSlot(pointer);
            if (slot != _target)
            {
                _target = slot;
                _row.rt.SetSiblingIndex(Mathf.Clamp(slot, 0, n - 1));
            }
            return;
        }
        float localY = PointerLocal(pointer).y + _grabDY;
        float minY = SlotY(n - 1);
        float maxY = SlotY(0);
        localY = Mathf.Clamp(localY, minY, maxY);
        _row.rt.anchoredPosition = new Vector2(_xs[_dragIdx], localY);
        int k = Mathf.Clamp(Mathf.RoundToInt((SlotY(0) - localY) / Pitch), 0, n - 1);
        if (k != _target)
        {
            _target = k;
            ShiftOthers();
        }
    }

    private static int LayoutTargetSlot(Vector2 pointer)
    {
        float py = PointerLocal(pointer).y;
        int n = _order.Count;
        for (int i = 0; i < n; i++)
        {
            var rt = _order[i].rt;
            if (rt == null)
            {
                continue;
            }
            float y = _parent.InverseTransformPoint(rt.position).y;
            if (py > y)
            {
                return Mathf.Clamp(i, 0, n - 1);
            }
        }
        return Mathf.Clamp(n - 1, 0, n - 1);
    }

    private static void LogDiagnosticsOnce(UIBlueprintInspector insp, UIBpFieldEntry row)
    {
        try
        {
            if (insp == null || !DiagLogged.Add(insp.GetInstanceID()))
            {
                return;
            }
            var rt = row.rt;
            BpFieldDragSortPlugin.Log.LogInfo(
                $"diag anchors={rt.anchorMin}/{rt.anchorMax} pivot={rt.pivot} size={rt.rect.size} pos={rt.anchoredPosition} " +
                $"parent={_parent.name} parentSize={_parent.rect.size} layout={(_layoutMode ? "yes" : "no")} rows={_order.Count}");
            var btn = row.delBtn != null ? row.delBtn.transform as RectTransform : null;
            var zone = Handles.TryGetValue(row, out var go) && go != null ? (RectTransform)go.transform : null;
            BpFieldDragSortPlugin.Log.LogInfo(
                $"diag delBtn={(btn != null ? btn.name : "null")} " +
                $"delBtnRT={(btn != null ? btn.rect.ToString() : "-")} " +
                $"zone={(zone != null ? zone.anchoredPosition.ToString() + " size=" + zone.sizeDelta.ToString() : "-")} " +
                $"rowsText={string.Join("|", _order.ConvertAll(e => e.rt.anchoredPosition.y.ToString("0")).ToArray())}");
        }
        catch (Exception e)
        {
            BpFieldDragSortPlugin.WarnOncePer("diag", $"diagnostics failed: {e}");
        }
    }

    private static void ShiftOthers()
    {
        int n = _order.Count;
        for (int j = 0; j < n; j++)
        {
            if (j == _dragIdx)
            {
                continue;
            }
            int slot = j;
            if (j < _dragIdx && j >= _target)
            {
                slot = j + 1;
            }
            else if (j > _dragIdx && j <= _target)
            {
                slot = j - 1;
            }
            _order[j].rt.anchoredPosition = new Vector2(_xs[j], SlotY(slot));
        }
    }

    private static void ApplyOrder()
    {
        if (_insp == null || _order == null)
        {
            return;
        }
        // Rows keep their own content; only their visual order changed. Read the order back
        // from the live layout instead of permuting texts (that aliasing overwrote neighbours).
        var visual = new List<UIBpFieldEntry>(_order);
        if (_layoutMode)
        {
            visual.Sort((a, b) => SiblingOf(a).CompareTo(SiblingOf(b)));
        }
        else
        {
            visual.Sort((a, b) => YOf(b).CompareTo(YOf(a)));
        }

        int n = visual.Count;
        var bp = _insp.blueprint;
        if (bp != null)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < n; i++)
            {
                var e = visual[i];
                sb.Append(BlueprintData.Validate(bp.ExternalFieldEscape(e.fieldNameInput.text)));
                sb.Append(':');
                sb.Append(BlueprintData.Validate(bp.ExternalFieldEscape(e.valueInput.text)));
                sb.Append(';');
            }
            bp.externalFields = sb.ToString();
        }
        _insp.Refresh(true, false, true);
        BpFieldDragSortPlugin.Log.LogInfo($"drag done: idx {_dragIdx} -> {_target} of {n} (layout={_layoutMode})");
    }

    private static int SiblingOf(UIBpFieldEntry e)
    {
        return e != null && e.rt != null ? e.rt.GetSiblingIndex() : 0;
    }

    private static float YOf(UIBpFieldEntry e)
    {
        return e != null && e.rt != null ? e.rt.anchoredPosition.y : 0f;
    }

    private static float SlotY(int index)
    {
        return SlotY0 - Pitch * index;
    }

    private static Vector2 PointerLocal(Vector2 pointer)
    {
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(_parent, pointer, _uiCam, out var lp) ? lp : Vector2.zero;
    }

}

public sealed class DragHandleMono : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler,
    IPointerEnterHandler, IPointerExitHandler
{
    public UIBpFieldEntry Row;
    public Image Plate;
    public Image[] Bars;

    private static readonly Color PlateNormal = new Color(0.10f, 0.12f, 0.16f, 0.45f);
    private static readonly Color PlateHot = new Color(0.16f, 0.30f, 0.42f, 0.75f);
    private static readonly Color BarNormal = new Color(0.82f, 0.86f, 0.92f, 0.62f);
    private static readonly Color BarHot = new Color(1f, 1f, 1f, 0.95f);

    public void OnBeginDrag(PointerEventData eventData)
    {
        SetHot(true);
        DragSession.BeginDrag(Row);
    }

    public void OnDrag(PointerEventData eventData)
    {
        DragSession.OnDragged();
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        SetHot(false);
        DragSession.EndDrag();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        SetHot(true);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        SetHot(false);
    }

    private void SetHot(bool hot)
    {
        if (Plate != null) Plate.color = hot ? PlateHot : PlateNormal;
        if (Bars == null) return;
        for (int i = 0; i < Bars.Length; i++)
        {
            if (Bars[i] != null) Bars[i].color = hot ? BarHot : BarNormal;
        }
    }
}
