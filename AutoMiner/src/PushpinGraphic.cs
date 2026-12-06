using UnityEngine;
using UnityEngine.UI;

namespace AutoMiner;

// A small vector thumbtack, not a font glyph or an asset from PlanetFinder.
internal sealed class PushpinGraphic : MaskableGraphic
{
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        var bounds = rectTransform.rect;
        var center = bounds.center;
        var size = Mathf.Min(bounds.width, bounds.height);
        Quad(-0.30f, 0.23f, 0.30f, 0.36f);
        Quad(-0.15f, -0.01f, 0.15f, 0.25f);
        Quad(-0.25f, -0.13f, 0.25f, 0.01f);
        int tip = mesh.currentVertCount;
        Vertex(-0.055f, -0.12f);
        Vertex(0, -0.42f);
        Vertex(0.055f, -0.12f);
        mesh.AddTriangle(tip, tip + 2, tip + 1);

        void Quad(float left, float bottom, float right, float top)
        {
            var i = mesh.currentVertCount;
            Vertex(left, bottom); Vertex(left, top); Vertex(right, top); Vertex(right, bottom);
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }

        void Vertex(float x, float y) => mesh.AddVert(center + size * new Vector2(x, y), color, Vector2.zero);
    }
}
