using System;
using UnityEngine;

namespace DashboardWeb;

/// <summary>Capture the whole game viewport, not the bounding box of its occupied slots.</summary>
internal sealed class DashboardCanvas
{
    private float _left, _top, _right, _bottom;
    private bool _measured;
    private string _source = string.Empty;
    private string _last = string.Empty;

    public string Capture(int occupiedX, int occupiedY)
    {
        try
        {
            var root = UIRoot.instance;
            var game = root != null ? root.uiGame : null;
            var dashboard = game != null ? game.dashboard : null;
            int height = UICanvasScalerHandler.uiLayoutHeight;
            float width = Screen.height > 0 ? (float)Screen.width * height / Screen.height : 0;
            if (dashboard != null && dashboard.rectTrans != null && dashboard.gridRawImage != null)
            {
                // DashboardOverhaul reparents both children and reserves a header and left gutter.
                // Read the effective insets; do not assume that the other mod is installed.
                RectTransform parent = dashboard.rectTrans;
                RectTransform grid = dashboard.gridRawImage.rectTransform;
                Rect full = parent.rect;
                Rect rect = grid.rect;
                Vector2Int count = dashboard.CalculateMaxMiniGridCount();
                if (count.x > 0 && count.y > 0 && full.width > 0 && full.height > 0)
                {
                    Vector3 corner = parent.InverseTransformPoint(grid.TransformPoint(new Vector3(rect.xMin, rect.yMax)));
                    _left = Mathf.Max(0, corner.x - full.xMin);
                    _top = Mathf.Max(0, full.yMax - corner.y);
                    _right = Mathf.Max(0, full.width - rect.width - _left);
                    _bottom = Mathf.Max(0, full.height - rect.height - _top);
                    _measured = true;
                    // Disabled canvases may retain their previous RectTransform across an options change.
                    if (dashboard.gameObject.activeInHierarchy || width <= 0 || height <= 0 ||
                        (Math.Abs(full.height - height) < 2 && Math.Abs(full.width - width) < 2))
                        return Publish("game", rect.width, rect.height, _left, _top, _right, _bottom,
                            count.x, count.y, height);
                }
            }

            if (_measured && width - _left - _right >= 116 && height - _top - _bottom >= 116)
            {
                return Scaled(width, height, _left, _top, _right, _bottom);
            }
        }
        catch (Exception ex)
        {
            if (_source != "bounds" && _last.Length == 0) DashboardWebPlugin.Log?.LogWarning("DashboardWeb: grid unavailable: " + ex.GetType().Name);
        }

        if (_measured && _last.Length > 0) return _last;
        // Early loading only. Never extend a measured canvas to accommodate off-screen cards.
        int x = Math.Max(8, (occupiedX + 7) / 8 * 8), y = Math.Max(8, (occupiedY + 7) / 8 * 8);
        return Publish("bounds", x * 14.5f, y * 14.5f, 0, 0, 0, 0, x, y, 0);
    }

    internal string Scaled(float screenWidth, int uiHeight, float left, float top, float right, float bottom)
    {
        float w = screenWidth - left - right, h = uiHeight - top - bottom;
        return Publish("scaled", w, h, left, top, right, bottom, (int)(w / 116) * 8, (int)(h / 116) * 8, uiHeight);
    }

    private string Publish(string source, float width, float height, float left, float top, float right,
        float bottom, int x, int y, int uiHeight)
    {
        string next = Geometry(source, width, height, left, top, right, bottom, x, y, uiHeight);
        if (next != _last)
        {
            DashboardWebPlugin.Log?.LogInfo($"DashboardWeb: canvas source={source}; grid={x}x{y}; uiHeight={uiHeight}");
            _source = source;
            _last = next;
        }
        return next;
    }

    private static string Geometry(string source, float width, float height, float left, float top, float right,
        float bottom, int x, int y, int uiHeight)
    {
        // UIChart.GridPos2AnchoredPos rounds the unused strips independently, in UI units.
        return new Json(224).BeginObject().Prop("x", x).Prop("y", y)
            .Prop("width", Math.Round(width, 3)).Prop("height", Math.Round(height, 3))
            .Prop("originX", (int)((width - x * 14.5f) * .5f + .5f))
            .Prop("originY", (int)((height - y * 14.5f) * .5f + .5f))
            .Prop("left", Math.Round(left, 2)).Prop("top", Math.Round(top, 2))
            .Prop("right", Math.Round(right, 2)).Prop("bottom", Math.Round(bottom, 2))
            .Prop("uiHeight", uiHeight).Prop("source", source).EndObject().ToString();
    }
}
