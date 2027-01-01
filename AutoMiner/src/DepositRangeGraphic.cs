using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AutoMiner;

internal readonly struct DepositRangeArt
{
    internal readonly Vector2[] Outline;
    internal readonly bool Built;
    internal DepositRangeArt(Vector2[] outline, bool built) => (Outline, Built) = (outline, built);
}

// Only visual geometry. Each graphics batch has bounded mesh size; instances
// share the read-only sampled contours. The layer cannot consume a UI raycast.
internal sealed class MapRangeGraphic : MaskableGraphic
{
    internal const int BatchSize = 16;
    internal static readonly Color32 BuiltInk = new(117, 223, 205, 219);
    internal static readonly Color32 PendingInk = new(128, 180, 249, 218);
    internal int BuiltCount, PendingCount;
    private IReadOnlyList<DepositRangeArt> contours;
    private DepositMapFit fit;
    private int first, count;

    internal void Assign(IReadOnlyList<DepositRangeArt> value, int from, int length, DepositMapFit projection)
    {
        (contours, first, count, fit) = (value, from, length, projection);
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (contours == null) return;
        var rect = rectTransform.rect;
        for (var i = first; i < first + count; ++i)
            DrawFill(vh, rect, contours[i]);
        for (var i = first; i < first + count; ++i)
            DrawOutline(vh, rect, contours[i]);
    }

    private Vector2 ToLocal(Rect rect, Vector2 point)
    {
        var (x, y) = fit.Project(point.x, point.y);
        return new Vector2(rect.xMin + x, rect.yMax - y);
    }

    private void DrawFill(VertexHelper vh, Rect rect, DepositRangeArt shape)
    {
        var outline = shape.Outline;
        var center = Vector2.zero;
        foreach (var point in outline) center += point;
        center /= outline.Length;
        var color = shape.Built ? BuiltInk : PendingInk;
        color.a = shape.Built ? (byte)35 : (byte)20;
        var index = vh.currentVertCount;
        Vert(vh, ToLocal(rect, center), color);
        foreach (var point in outline) Vert(vh, ToLocal(rect, point), color);
        for (var i = 0; i < outline.Length; ++i)
            vh.AddTriangle(index, index + i + 1, index + (i + 1) % outline.Length + 1);
    }

    private void DrawOutline(VertexHelper vh, Rect rect, DepositRangeArt shape)
    {
        var outline = shape.Outline;
        var previous = ToLocal(rect, outline[outline.Length - 1]);
        var ink = shape.Built ? BuiltInk : PendingInk;
        const float dash = 6f, turn = 10f;
        var phase = 0f;
        foreach (var point in outline)
        {
            var next = ToLocal(rect, point);
            var delta = next - previous;
            var length = delta.magnitude;
            if (length > 0.001f)
            {
                var direction = delta / length;
                var normal = new Vector2(-direction.y, direction.x) * (shape.Built ? 0.68f : 0.75f);
                if (shape.Built) Line(vh, previous, next, normal, ink);
                else
                {
                    var offset = 0f;
                    while (length - offset > 0.001f)
                    {
                        var visible = phase < dash;
                        var end = visible ? dash : turn;
                        var step = Mathf.Min(length - offset, end - phase);
                        if (visible && step > 0.001f)
                            Line(vh, previous + direction * offset, previous + direction * (offset + step), normal, ink);
                        offset += step;
                        phase += step;
                        if (phase >= end - 0.001f) phase = visible ? dash : 0f;
                    }
                }
            }
            previous = next;
        }
    }

    private static void Line(VertexHelper vh, Vector2 a, Vector2 b, Vector2 normal, Color32 color)
    {
        var i = vh.currentVertCount;
        Vert(vh, a + normal, color);
        Vert(vh, b + normal, color);
        Vert(vh, b - normal, color);
        Vert(vh, a - normal, color);
        vh.AddTriangle(i, i + 1, i + 2);
        vh.AddTriangle(i, i + 2, i + 3);
    }

    private static void Vert(VertexHelper vh, Vector2 point, Color32 color)
    {
        var v = UIVertex.simpleVert;
        v.position = point;
        v.color = color;
        vh.AddVert(v);
    }
}
