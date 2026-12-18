using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.UI
{
    // Clip the sampled photo in the mesh, with a one-screen-pixel antialiased edge.
    // A stencil mask alone turns partially transparent edge pixels fully opaque.
    public sealed class PortraitPhoto : RawImage
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var rect = GetPixelAdjustedRect();
            float radius = Mathf.Min(rect.width, rect.height) * .5f;
            if (radius <= 0) return;

            float scale = canvas != null ? canvas.scaleFactor : 1;
            float outer = radius * .976f;
            float inner = Mathf.Max(0, outer - 1 / Mathf.Max(.1f, scale));
            int segments = Mathf.Clamp(Mathf.CeilToInt(outer * scale), 32, 160);
            var center = rect.center;
            var uvCenter = uvRect.center;
            mesh.AddVert(center, color, uvCenter);
            var transparent = color;
            transparent.a = 0;
            for (int i = 0; i < segments; i++)
            {
                float angle = 2 * Mathf.PI * i / segments;
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                var uvOffset = Vector2.Scale(direction, uvRect.size) * .5f;
                mesh.AddVert(center + direction * inner, color, uvCenter + uvOffset * (inner / outer));
                mesh.AddVert(center + direction * outer, transparent, uvCenter + uvOffset);
            }
            for (int i = 0; i < segments; i++)
            {
                int a = 1 + 2 * i;
                int b = 1 + 2 * ((i + 1) % segments);
                mesh.AddTriangle(0, b, a);
                mesh.AddTriangle(a, b, b + 1);
                mesh.AddTriangle(a, b + 1, a + 1);
            }
        }
    }
}
