using System.Collections.Generic;
using UnityEngine;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        // Shared faceted meshes keep the garden inexpensive on mobile. Each
        // tree and planting has a small number of renderers and no colliders.
        private sealed class GardenMeshBuilder
        {
            private readonly List<Vector3> _vertices = new();
            private readonly List<Vector2> _uvs = new();
            private readonly List<int> _triangles = new();
            private static readonly float Phi = (1f + Mathf.Sqrt(5f)) * .5f;
            private static readonly Vector3[] IcosaVertices =
            {
                new(-1,Phi,0), new(1,Phi,0), new(-1,-Phi,0), new(1,-Phi,0),
                new(0,-1,Phi), new(0,1,Phi), new(0,-1,-Phi), new(0,1,-Phi),
                new(Phi,0,-1), new(Phi,0,1), new(-Phi,0,-1), new(-Phi,0,1)
            };
            private static readonly int[] IcosaTriangles =
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
                1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
                4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
            };

            public void Facet(Vector3 a, Vector3 b, Vector3 c)
            {
                int offset = _vertices.Count;
                _vertices.Add(a); _vertices.Add(b); _vertices.Add(c);
                _uvs.Add(Vector2.zero); _uvs.Add(Vector2.right); _uvs.Add(Vector2.up);
                _triangles.Add(offset); _triangles.Add(offset + 1); _triangles.Add(offset + 2);
            }

            public void Branch(Vector3 start, Vector3 end, float startRadius, float endRadius)
            {
                const int sides = 7;
                Vector3 axis = (end - start).normalized;
                Vector3 right = Vector3.Cross(axis, Mathf.Abs(axis.z) > .9f ? Vector3.right : Vector3.forward).normalized;
                Vector3 forward = Vector3.Cross(axis, right);
                for (int i = 0; i < sides; i++)
                {
                    float angle = i * Mathf.PI * 2f / sides;
                    float next = (i + 1) * Mathf.PI * 2f / sides;
                    Vector3 a = right * Mathf.Cos(angle) + forward * Mathf.Sin(angle);
                    Vector3 b = right * Mathf.Cos(next) + forward * Mathf.Sin(next);
                    Facet(start + startRadius * a, start + startRadius * b, end + endRadius * a);
                    Facet(start + startRadius * b, end + endRadius * b, end + endRadius * a);
                }
            }

            // Organic, low-poly volume with a deliberate flat-shaded silhouette.
            public void Lobe(Vector3 center, Vector3 radii, Quaternion rotation, int seed, bool subdivide = true)
            {
                Vector3 Position(Vector3 point)
                {
                    point.Normalize();
                    float noise = Mathf.Sin(Vector3.Dot(point, new Vector3(12.73f, 78.19f, 34.11f)) + seed);
                    return center + rotation * Vector3.Scale(point * (1f + noise * .085f), radii);
                }
                for (int i = 0; i < IcosaTriangles.Length; i += 3)
                {
                    Vector3 a = IcosaVertices[IcosaTriangles[i]].normalized;
                    Vector3 b = IcosaVertices[IcosaTriangles[i + 1]].normalized;
                    Vector3 c = IcosaVertices[IcosaTriangles[i + 2]].normalized;
                    if (!subdivide)
                    {
                        Facet(Position(a), Position(b), Position(c));
                        continue;
                    }
                    Vector3 ab = (a + b).normalized, bc = (b + c).normalized, ca = (c + a).normalized;
                    Facet(Position(a), Position(ab), Position(ca));
                    Facet(Position(ab), Position(b), Position(bc));
                    Facet(Position(ca), Position(bc), Position(c));
                    Facet(Position(ab), Position(bc), Position(ca));
                }
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                if (_vertices.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(_vertices);
                mesh.SetUVs(0, _uvs);
                mesh.SetTriangles(_triangles, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        private static float GardenRandom(System.Random random, float min, float max) =>
            Mathf.Lerp(min, max, (float)random.NextDouble());

        private Mesh TrackGardenMesh(GardenMeshBuilder builder, string name)
        {
            var mesh = builder.ToMesh(name);
            _gardenMaterials.Add(mesh);
            return mesh;
        }

        private Mesh[] CreateGardenTree(int seed, float spread, float crownHeight)
        {
            var random = new System.Random(seed);
            var wood = new GardenMeshBuilder();
            var leaves = new GardenMeshBuilder();
            var fork = new Vector3(.025f, .41f, -.015f);
            wood.Branch(Vector3.zero, fork, .044f, .027f);
            wood.Branch(fork, new Vector3(-.02f, .77f, .025f), .027f, .008f);
            for (int branch = 0; branch < 6; branch++)
            {
                float angle = branch * Mathf.PI * 2f / 6 + GardenRandom(random, -.24f, .24f);
                var direction = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                var basePoint = Vector3.up * GardenRandom(random, .32f, .48f);
                var joint = direction * spread * .48f + Vector3.up * .54f;
                var tip = direction * spread * GardenRandom(random, .72f, 1.06f) +
                    Vector3.up * GardenRandom(random, .64f, .77f);
                wood.Branch(basePoint, joint, .021f, .012f);
                wood.Branch(joint, tip, .012f, .004f);
                float size = spread * GardenRandom(random, .72f, .91f);
                leaves.Lobe(tip + Vector3.up * .075f, new Vector3(size, crownHeight * .8f, size * .85f),
                    Quaternion.Euler(0, GardenRandom(random, 0, 360), GardenRandom(random, -10, 10)), seed + branch);
            }
            leaves.Lobe(new Vector3(-.025f, .84f, .03f), new Vector3(spread, crownHeight, spread * .94f),
                Quaternion.Euler(0, 31f, -5f), seed + 9);
            return new[] { TrackGardenMesh(wood, "Tree branches"), TrackGardenMesh(leaves, "Faceted canopy") };
        }

        private Mesh CreateGardenShrub()
        {
            var foliage = new GardenMeshBuilder();
            for (int i = 0; i < 5; i++)
            {
                float angle = i * Mathf.PI * 2f / 5;
                var center = new Vector3(Mathf.Cos(angle) * .22f, .25f, Mathf.Sin(angle) * .23f);
                foliage.Lobe(center, new Vector3(.30f, .32f, .29f), Quaternion.Euler(0, i * 70, 0), 36 + i);
            }
            foliage.Lobe(new Vector3(0, .40f, 0), new Vector3(.35f,.35f,.34f), Quaternion.identity, 48);
            return TrackGardenMesh(foliage, "Faceted low shrubs");
        }

        private Mesh CreateGardenRock()
        {
            var stone = new GardenMeshBuilder();
            stone.Lobe(new Vector3(0, .28f, 0), new Vector3(.57f,.35f,.45f), Quaternion.Euler(0,15,5), 91);
            return TrackGardenMesh(stone, "Low-poly river stone");
        }

        private Mesh[] CreateGardenWildflowers()
        {
            var stems = new GardenMeshBuilder();
            var flowers = new GardenMeshBuilder();
            var centers = new GardenMeshBuilder();
            var random = new System.Random(91);
            for (int i = 0; i < 7; i++)
            {
                float angle = i * 2.4f;
                float radius = GardenRandom(random, .06f, .39f);
                float height = GardenRandom(random, .26f, .56f);
                var start = new Vector3(Mathf.Cos(angle) * radius, 0, Mathf.Sin(angle) * radius);
                var top = start + new Vector3(.045f*Mathf.Cos(angle),height,.04f*Mathf.Sin(angle));
                stems.Branch(start, top, .013f, .009f);
                stems.Lobe(Vector3.Lerp(start, top, .46f) + new Vector3(.045f,0,.03f),
                    new Vector3(.078f,.029f,.04f), Quaternion.Euler(0,i*54,32), i, false);
                for (int petal = 0; petal < 5; petal++)
                {
                    float a = petal * Mathf.PI * 2f / 5;
                    flowers.Lobe(top + new Vector3(Mathf.Cos(a)*.055f, .012f, Mathf.Sin(a)*.055f),
                        new Vector3(.055f,.027f,.037f), Quaternion.Euler(0,-a*Mathf.Rad2Deg,0), i+petal, false);
                }
                centers.Lobe(top + Vector3.up * .04f, new Vector3(.035f,.022f,.035f), Quaternion.identity, i, false);
            }
            return new[] { TrackGardenMesh(stems, "Wildflower leaves"), TrackGardenMesh(flowers, "Wildflower petals"),
                TrackGardenMesh(centers, "Wildflower centers") };
        }

        private static GameObject GardenMeshObject(Transform parent, string name, Mesh mesh, Material material)
        {
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            part.transform.SetParent(parent, false);
            part.layer = LayerMask.NameToLayer("Ignore Raycast");
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            part.GetComponent<MeshRenderer>().sharedMaterial = material;
            return part;
        }

        private static void PlaceGardenVegetation(Transform parent, string name, Vector3 position, float scale,
            float yaw, Mesh[] meshes, Material bark, Material foliage)
        {
            var tree = new GameObject(name);
            tree.transform.SetParent(parent, false);
            tree.transform.localPosition = position;
            tree.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            tree.transform.localScale = Vector3.one * scale;
            if (meshes.Length == 2)
                GardenMeshObject(tree.transform, "Branches", meshes[0], bark);
            GardenMeshObject(tree.transform, "Foliage", meshes[meshes.Length - 1], foliage);
        }

        private static void PlaceGardenFlowerPatch(Transform parent, Vector3 position, float scale, float yaw,
            Mesh[] meshes, Material stem, Material petal, Material center)
        {
            var patch = new GameObject("Wildflowers");
            patch.transform.SetParent(parent, false);
            patch.transform.localPosition = position;
            patch.transform.localScale = Vector3.one * scale;
            patch.transform.localRotation = Quaternion.Euler(0,yaw,0);
            GardenMeshObject(patch.transform, "Stems", meshes[0], stem);
            GardenMeshObject(patch.transform, "Petals", meshes[1], petal);
            GardenMeshObject(patch.transform, "Centers", meshes[2], center);
        }

        // A continuous low-poly landscape rises from the flat walkable lawn
        // into gentle hills.
        private void BuildGardenHills(Transform parent, float span, float floorY, Material nearMaterial, Material farMaterial)
        {
            const int cells = 48;
            float extent = span * 1.65f;
            var nearby = new GardenMeshBuilder();
            var distant = new GardenMeshBuilder();
            Vector3 Point(int x, int z)
            {
                float px = Mathf.Lerp(-extent, extent, x / (float)cells);
                float pz = Mathf.Lerp(-extent, extent, z / (float)cells);
                float edge = Mathf.Max(Mathf.Abs(px), Mathf.Abs(pz)) / span;
                float rise = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((edge - .52f) / .34f));
                float noise = Mathf.PerlinNoise(px / span * 2.8f + 7.7f, pz / span * 2.8f + 3.1f);
                float height = span * rise * (.025f + noise * noise * .16f);
                return new Vector3(px, floorY + height, pz);
            }
            for (int z = 0; z < cells; z++)
            for (int x = 0; x < cells; x++)
            {
                Vector3 a = Point(x,z), b = Point(x+1,z), c = Point(x,z+1), d = Point(x+1,z+1);
                var middle = (a + d) * .5f;
                float edge = Mathf.Max(Mathf.Abs(middle.x), Mathf.Abs(middle.z));
                var builder = edge > span * .96f ? distant : nearby;
                builder.Facet(a,c,b);
                builder.Facet(b,c,d);
            }
            var meadowMesh = TrackGardenMesh(nearby,"Near hill facets");
            Vector3[] vertices = meadowMesh.vertices;
            var uvs = new Vector2[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
                uvs[i] = new Vector2(vertices[i].x, vertices[i].z) / span;
            meadowMesh.uv = uvs;
            GardenMeshObject(parent, "Rolling meadow", meadowMesh, nearMaterial);
            GardenMeshObject(parent, "Distant hills", TrackGardenMesh(distant,"Far hill facets"), farMaterial);
        }
    }
}
