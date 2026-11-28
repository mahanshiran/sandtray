using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using Sandplay.Objects;

namespace Sandplay.Sand
{
    /// <summary>A reversible height patch for the lower collision surfaces of a placed model.</summary>
    [Serializable]
    public sealed class SandFoundation
    {
        [SerializeField] private int resolution;
        [SerializeField] private float width, depth;
        [SerializeField] private int[] cells;
        [SerializeField] private float[] previous;
        [SerializeField] private float level;

        private static readonly ConditionalWeakTable<Mesh, Geometry> GeometryCache = new();

        private sealed class Geometry
        {
            public readonly Vector3[] Vertices;
            public readonly int[] Triangles;
            public Geometry(Mesh mesh) { Vertices = mesh.vertices; Triangles = mesh.triangles; }
        }

        internal bool Fits(SandMesh sand) => sand != null && sand.Heightmap != null &&
            resolution == sand.Resolution && width == sand.Width && depth == sand.Depth &&
            cells != null && previous != null && cells.Length == previous.Length;

        internal float WorldHeight(SandMesh sand) => sand.transform.TransformPoint(Vector3.up * level).y;

        internal void WritePreview(Vector3[] vertices)
        {
            foreach (int i in cells) vertices[i].y = level;
        }

        internal void WriteRestoredPreview(SandMesh sand, Vector3[] vertices)
        {
            if (!Fits(sand)) return;
            for (int i = 0; i < cells.Length; i++)
                if (cells[i] >= 0 && cells[i] < vertices.Length && sand.Heightmap[cells[i]] == level)
                    vertices[cells[i]].y = previous[i];
        }

        internal bool SameSurface(SandFoundation other)
        {
            if (other == null || level != other.level || cells.Length != other.cells.Length) return false;
            for (int i = 0; i < cells.Length; i++)
                if (cells[i] != other.cells[i]) return false;
            return true;
        }

        internal void Apply(SandMesh sand, bool restore)
        {
            if (!Fits(sand) || float.IsNaN(level) || float.IsInfinity(level)) return;
            for (int j = 0; j < cells.Length; j++)
            {
                int i = cells[j];
                float original = previous[j];
                if (i < 0 || i >= sand.Heightmap.Length || float.IsNaN(original) || float.IsInfinity(original)) continue;
                float expected = restore ? level : original;
                // A later sculpt or another terrain operation owns any changed cell.
                if (sand.Heightmap[i] == expected && original != level)
                    sand.SetHeight(i % resolution, i / resolution, restore ? original : level);
            }
        }

        internal void ProtectCells(SandMesh sand, HashSet<int> protectedCells)
        {
            if (!Fits(sand)) return;
            for (int j = 0; j < cells.Length; j++)
                if (cells[j] >= 0 && cells[j] < sand.Heightmap.Length && previous[j] != level &&
                    sand.Heightmap[cells[j]] == level)
                    protectedCells.Add(cells[j]);
        }

        internal static SandFoundation Build(SandMesh sand, GameObject model, Vector3 position,
            float bottomOffset, HashSet<int> protectedCells, SandFoundation oldFoundation)
        {
            if (sand == null || sand.Heightmap == null || sand.Resolution < 2) return null;
            // The static colliders use these same meshes. Generated fences retain the
            // lower post faces in their combined meshes; raised rails never enter the mask.
            var meshes = model.GetComponentsInChildren<MeshFilter>();
            var cells = new HashSet<int>();
            int resolution = sand.Resolution;
            float cellWidth = sand.Width / (resolution - 1);
            float cellDepth = sand.Depth / (resolution - 1);
            Vector3 shift = position - model.transform.position;
            var toSand = sand.transform.worldToLocalMatrix;
            // Restrict the projection to the foundation surface, including near-horizontal terrain props.
            float ceiling = sand.transform.InverseTransformPoint(position - Vector3.up * bottomOffset).y + .0075f;
            float radius = Mathf.Min(sand.Width, sand.Depth) * .5f;
            foreach (var filter in meshes)
            {
                var mesh = filter.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                var geometry = GeometryCache.GetValue(mesh, source => new Geometry(source));
                var matrix = toSand * Matrix4x4.Translate(shift) * filter.transform.localToWorldMatrix;
                var points = new Vector3[geometry.Vertices.Length];
                for (int i = 0; i < points.Length; i++) points[i] = matrix.MultiplyPoint3x4(geometry.Vertices[i]);
                for (int i = 0; i < geometry.Triangles.Length; i += 3)
                {
                    Vector3 a = points[geometry.Triangles[i]], b = points[geometry.Triangles[i + 1]], c = points[geometry.Triangles[i + 2]];
                    if (Mathf.Min(a.y, Mathf.Min(b.y, c.y)) > ceiling) continue;
                    float determinant = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                    if (Mathf.Abs(determinant) < 1e-10f) continue;
                    int minX = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.x, Mathf.Min(b.x,c.x)) + sand.Width * .5f) / cellWidth - .0001f));
                    int maxX = Mathf.Min(resolution - 1, Mathf.FloorToInt((Mathf.Max(a.x, Mathf.Max(b.x,c.x)) + sand.Width * .5f) / cellWidth + .0001f));
                    int minZ = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.z, Mathf.Min(b.z,c.z)) + sand.Depth * .5f) / cellDepth - .0001f));
                    int maxZ = Mathf.Min(resolution - 1, Mathf.FloorToInt((Mathf.Max(a.z, Mathf.Max(b.z,c.z)) + sand.Depth * .5f) / cellDepth + .0001f));
                    for (int z = minZ; z <= maxZ; z++)
                    for (int x = minX; x <= maxX; x++)
                    {
                        int index = z * resolution + x;
                        if (cells.Contains(index) || protectedCells.Contains(index)) continue;
                        float px = x * cellWidth - sand.Width * .5f;
                        float pz = z * cellDepth - sand.Depth * .5f;
                        if (sand.IsCircular && px * px + pz * pz > radius * radius) continue;
                        float u = ((b.z - c.z) * (px - c.x) + (c.x - b.x) * (pz - c.z)) / determinant;
                        float v = ((c.z - a.z) * (px - c.x) + (a.x - c.x) * (pz - c.z)) / determinant;
                        float w = 1f - u - v;
                        if (u >= -.0001f && v >= -.0001f && w >= -.0001f && u * a.y + v * b.y + w * c.y <= ceiling)
                            cells.Add(index);
                    }
                }
            }
            // A narrow generated post can fit entirely between heightmap vertices.
            // Use its actual collider's nearest terrain sample in that case.
            if (model.GetComponent<SmartLinearObject>()?.State?.DefinitionId == "smart.fence.v1")
            {
                foreach (var post in model.GetComponentsInChildren<BoxCollider>())
                {
                    if (post.name != "Post") continue;
                    Vector3 baseCenter = post.transform.TransformPoint(post.center - Vector3.up * post.size.y * .5f);
                    var nearest = sand.WorldToGrid(baseCenter + shift);
                    Vector3 half = post.size * .5f;
                    bool hasSample = false;
                    for (int z = Mathf.Max(0, nearest.y - 1); z <= Mathf.Min(resolution - 1, nearest.y + 1) && !hasSample; z++)
                    for (int x = Mathf.Max(0, nearest.x - 1); x <= Mathf.Min(resolution - 1, nearest.x + 1); x++)
                    {
                        int index = z * resolution + x;
                        if (!cells.Contains(index) && !protectedCells.Contains(index)) continue;
                        var point = sand.GridToWorld(x, z) - shift;
                        point.y = baseCenter.y;
                        var local = post.transform.InverseTransformPoint(point) - post.center;
                        if (Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.z) <= half.z)
                        { hasSample = true; break; }
                    }
                    int closest = nearest.y * resolution + nearest.x;
                    var sample = sand.transform.InverseTransformPoint(sand.GridToWorld(nearest.x, nearest.y));
                    if (!hasSample && !protectedCells.Contains(closest) &&
                        (!sand.IsCircular || sample.x * sample.x + sample.z * sample.z <= radius * radius))
                        cells.Add(closest);
                }
            }
            if (cells.Count == 0) return null;
            var indices = new int[cells.Count];
            cells.CopyTo(indices);
            Array.Sort(indices);
            var original = Array.ConvertAll(indices, i =>
            {
                float current = sand.Heightmap[i];
                if (oldFoundation == null || current != oldFoundation.level) return current;
                int oldIndex = Array.BinarySearch(oldFoundation.cells, i);
                return oldIndex < 0 ? current : oldFoundation.previous[oldIndex];
            });
            var heights = (float[])original.Clone();
            Array.Sort(heights);
            float level = (heights[(heights.Length - 1) / 2] + heights[heights.Length / 2]) * .5f;
            return new SandFoundation { resolution = resolution, width = sand.Width, depth = sand.Depth,
                cells = indices, previous = original, level = level };
        }
    }
}
