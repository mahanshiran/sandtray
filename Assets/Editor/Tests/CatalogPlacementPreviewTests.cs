using NUnit.Framework;
using UnityEngine;
using Sandplay.Core;
using Sandplay.Data;
using Sandplay.Objects;
using Sandplay.UI;
using Sandplay.Sand;

namespace Sandplay.Tests
{
    public class CatalogPlacementPreviewTests
    {
        [Test]
        public void PreviewPreservesSourceMaterialAndClearsGuidanceOnDestruction()
        {
            var model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var ground = new GameObject("Sand", typeof(SandMesh));
            var source = new Material(Shader.Find("Standard"));
            Material previewMaterial = null;
            try
            {
                source.color = Color.blue;
                var renderer = model.GetComponent<Renderer>(); renderer.sharedMaterial = source;
                var preview = model.AddComponent<CatalogPlacementPreview>(); preview.Initialize();
                previewMaterial = renderer.sharedMaterial;
                Assert.AreNotSame(source, previewMaterial);
                Assert.AreEqual(Color.blue, source.color);
                Assert.AreEqual(.65f, previewMaterial.color.a, .001f);
                preview.ShowFeedback(ground.GetComponent<SandMesh>(), false, new Vector2(200, 200));
                Assert.IsFalse(renderer.enabled);
                preview.ShowFeedback(ground.GetComponent<SandMesh>(), true, new Vector2(200, 200));
                Assert.IsTrue(renderer.enabled);
                var outline = GameObject.Find("Placement footprint").GetComponent<LineRenderer>();
                Assert.AreEqual(32, outline.positionCount);
                var flatColor = outline.sharedMaterial.color;
                preview.ShowFeedback(ground.GetComponent<SandMesh>(), true, new Vector2(200, 200), uneven: true);
                Assert.IsTrue(outline.enabled);
                Assert.IsTrue(renderer.enabled);
                Assert.AreNotEqual(flatColor, outline.sharedMaterial.color);
                // Edit-mode components do not receive the play-mode destruction callback.
                typeof(CatalogPlacementPreview).GetMethod("OnDestroy",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(preview, null);
                Object.DestroyImmediate(model);
                Assert.IsTrue(previewMaterial == null);
                Assert.IsNull(GameObject.Find("Placement footprint"));
                Assert.IsNull(GameObject.Find("Placement guidance"));
                Assert.AreEqual(Color.blue, source.color);
            }
            finally
            {
                if (model != null) Object.DestroyImmediate(model);
                Object.DestroyImmediate(ground); Object.DestroyImmediate(source);
            }
        }

        [TestCase(0f)]
        [TestCase(45f)]
        public void BuildingFootprintSitsAboveSlopeAndWarnsOfLowSide(float yaw)
        {
            var fixture = new SmartLinearObjectTests();
            fixture.SetUp();
            var sandRoot = new GameObject("Sloped sand", typeof(SandMesh));
            var model = new GameObject("Offset building pivot");
            var baseMesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
            baseMesh.transform.SetParent(model.transform, false);
            baseMesh.transform.localPosition = new Vector3(.75f, .5f, 0);
            baseMesh.transform.localScale = new Vector3(3, 1, .8f);
            model.transform.rotation = Quaternion.Euler(0, yaw, 0);
            try
            {
                var config = GameManager.Instance.Config;
                config.HeightmapResolution = 41;
                var sand = sandRoot.GetComponent<SandMesh>();
                sand.Initialize(config);
                var heights = new float[41 * 41];
                for (int row = 0; row < 41; row++)
                    for (int column = 0; column < 41; column++)
                        heights[row * 41 + column] = column * .075f;
                sand.SetHeightmap(heights);

                var placer = Object.FindAnyObjectByType<ObjectPlacer>();
                var resolve = typeof(ObjectPlacer).GetMethod("ResolveSandPlacement",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var point = new Vector3(1, 0, 1);
                point.y = sand.SampleWorldHeight(point);
                var args = new object[] { point, model, sand, true, false, true };
                model.transform.position = (Vector3)resolve.Invoke(placer, args);
                var bounds = baseMesh.GetComponent<Renderer>().bounds;
                Assert.That(bounds.min.y, Is.EqualTo(sand.SampleWorldHeight(new Vector3(bounds.max.x, 0, 0))).Within(.001f));
                Assert.That(bounds.min.y, Is.GreaterThan(point.y));
                Assert.IsTrue((bool)args[4]);

                var placed = model.AddComponent<PlacedObject>();
                placed.NetworkItem = new NetworkCatalogItem { category = "buildings" };
                typeof(ObjectPlacer).GetField("_sandMesh",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(placer, sand);
                Vector3 grounded = model.transform.position;
                model.transform.position += Vector3.up;
                placer.SnapToGround(placed);
                Assert.That(Vector3.Distance(grounded, model.transform.position), Is.LessThan(.001f));

                sand.SetAllHeights(.35f);
                model.transform.position = (Vector3)resolve.Invoke(placer, args);
                Assert.That(baseMesh.GetComponent<Renderer>().bounds.min.y, Is.EqualTo(.35f).Within(.001f));
                Assert.IsFalse((bool)args[4]);
            }
            finally
            {
                Object.DestroyImmediate(model);
                Object.DestroyImmediate(sandRoot);
                fixture.TearDown();
            }
        }

        [Test]
        public void FoundationUsesLowerMeshOutlineAndRestoresOnlyUntouchedSand()
        {
            var fixture = new SmartLinearObjectTests();
            fixture.SetUp();
            var terrain = new GameObject("Foundation sand", typeof(SandMesh));
            var model = new GameObject("L-shaped foundation");
            var data = ScriptableObject.CreateInstance<SandplayObject>();
            data.Prefab = model;
            data.Category = ObjectCategory.Buildings;
            try
            {
                AddPart(new Vector3(-1, .5f, 0), new Vector3(1, 1, 3));
                AddPart(new Vector3(.5f, .5f, -1), new Vector3(2, 1, 1));
                AddPart(new Vector3(0, 2, 0), new Vector3(3, .2f, 3));
                var config = GameManager.Instance.Config;
                config.HeightmapResolution = 81;
                var sand = terrain.GetComponent<SandMesh>();
                sand.Initialize(config);
                var heights = new float[81 * 81];
                for (int z = 0; z < 81; z++)
                    for (int x = 0; x < 81; x++) heights[z * 81 + x] = .1f + .01f * x + .003f * z;
                sand.SetHeightmap(heights);

                var placer = Object.FindAnyObjectByType<ObjectPlacer>();
                const System.Reflection.BindingFlags privateInstance =
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(ObjectPlacer).GetField("_sandMesh", privateInstance).SetValue(placer, sand);
                var resolve = typeof(ObjectPlacer).GetMethod("ResolveFoundationPlacement", privateInstance);
                var call = new object[] { Vector3.zero, model, sand, true, true, false, null, null, true };
                var pos = (Vector3)resolve.Invoke(placer, call);
                var foundation = (SandFoundation)call[6];
                Assert.IsNotNull(foundation);
                var left = sand.WorldToGrid(new Vector3(-1, 0, 1));
                var right = sand.WorldToGrid(new Vector3(1, 0, -1));
                var notch = sand.WorldToGrid(new Vector3(1, 0, 1));
                float originalLeft = sand.GetHeight(left.x, left.y);
                float originalRight = sand.GetHeight(right.x, right.y);
                float originalNotch = sand.GetHeight(notch.x, notch.y);
                typeof(SandMesh).GetMethod("ShowFoundationPreview", privateInstance).Invoke(sand, new object[] { foundation, null });
                Assert.AreNotSame(terrain.GetComponent<MeshCollider>().sharedMesh, terrain.GetComponent<MeshFilter>().sharedMesh);
                Assert.AreEqual(originalLeft, sand.GetHeight(left.x, left.y));
                typeof(SandMesh).GetMethod("ClearFoundationPreview", privateInstance).Invoke(sand, null);

                var command = new PlaceObjectCommand(placer, data, pos, Quaternion.identity, 1, skipOffset: true, foundation: foundation);
                command.Execute();
                Assert.That(sand.GetHeight(left.x, left.y), Is.EqualTo(pos.y).Within(.001f));
                Assert.That(sand.GetHeight(right.x, right.y), Is.EqualTo(pos.y).Within(.001f));
                Assert.AreEqual(originalNotch, sand.GetHeight(notch.x, notch.y));
                Assert.IsNotNull(JsonUtility.FromJson<PlacedObjectData>(JsonUtility.ToJson(command.PlacedObject.Serialize())).Foundation);

                sand.SetHeight(left.x, left.y, .9f);
                command.Undo();
                Assert.AreEqual(.9f, sand.GetHeight(left.x, left.y));
                Assert.AreEqual(originalRight, sand.GetHeight(right.x, right.y));
                command.Execute();
                Assert.AreEqual(.9f, sand.GetHeight(left.x, left.y));
                Assert.That(sand.GetHeight(right.x, right.y), Is.EqualTo(pos.y).Within(.001f));

                var placed = command.PlacedObject;
                call = new object[] { Vector3.right * 4, placed.gameObject, sand, true, true, false, null, placed, true };
                var moved = (Vector3)resolve.Invoke(placer, call);
                var move = new MoveObjectCommand(placed, pos, Quaternion.identity, moved, Quaternion.identity,
                    placer, foundation, (SandFoundation)call[6]);
                move.Execute();
                Assert.AreEqual(.9f, sand.GetHeight(left.x, left.y));
                Assert.AreEqual(originalRight, sand.GetHeight(right.x, right.y));
                move.Undo();
                Assert.AreEqual(pos, placed.transform.position);
                Assert.That(sand.GetHeight(right.x, right.y), Is.EqualTo(pos.y).Within(.001f));
                Assert.AreEqual(.9f, sand.GetHeight(left.x, left.y));
            }
            finally
            {
                Object.DestroyImmediate(data);
                Object.DestroyImmediate(model);
                Object.DestroyImmediate(terrain);
                fixture.TearDown();
            }

            void AddPart(Vector3 position, Vector3 size)
            {
                var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
                part.transform.SetParent(model.transform, false);
                part.transform.localPosition = position;
                part.transform.localScale = size;
            }
        }

        [TestCase(201, 0f, 0f)]
        [TestCase(128, .025f, .06f)]
        public void SmartFenceFoundationLeavesSandBetweenThePostsUnchanged(int resolution, float x, float z)
        {
            var fixture = new SmartLinearObjectTests();
            fixture.SetUp();
            var terrain = new GameObject("Fence sand", typeof(SandMesh));
            var item = SmartLinearCatalog.Item("smart.fence.v1");
            SmartLinearCatalog.EnsureTemplate(item);
            var model = Object.Instantiate(item.LoadedPrefab);
            model.SetActive(true);
            try
            {
                var config = GameManager.Instance.Config;
                config.HeightmapResolution = resolution;
                var sand = terrain.GetComponent<SandMesh>();
                sand.Initialize(config);
                sand.SetAllHeights(.3f);
                var contact = new Vector3(x, 0, z);
                var a = sand.WorldToGrid(contact);
                var b = sand.WorldToGrid(contact + Vector3.right * SmartLinearObject.SectionLength);
                var gap = sand.WorldToGrid(contact + Vector3.right * .3f);
                sand.SetHeight(a.x, a.y, .7f);
                sand.SetHeight(b.x, b.y, .4f);

                var placer = Object.FindAnyObjectByType<ObjectPlacer>();
                const System.Reflection.BindingFlags privateInstance =
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(ObjectPlacer).GetField("_sandMesh", privateInstance).SetValue(placer, sand);
                var resolve = typeof(ObjectPlacer).GetMethod("ResolveFoundationPlacement", privateInstance);
                var call = new object[] { contact, model, sand, true, true, false, null, null, true };
                var pos = (Vector3)resolve.Invoke(placer, call);
                var foundation = (SandFoundation)call[6];
                Assert.IsNotNull(foundation);
                var command = new PlaceNetworkObjectCommand(placer, item, pos, Quaternion.identity, 1,
                    skipOffset: true, foundation: foundation);
                command.Execute();
                Assert.AreEqual(.55f, sand.GetHeight(a.x, a.y), .001f);
                Assert.AreEqual(.55f, sand.GetHeight(b.x, b.y), .001f);
                Assert.AreEqual(.3f, sand.GetHeight(gap.x, gap.y), .001f);
            }
            finally
            {
                Object.DestroyImmediate(model);
                Object.DestroyImmediate(terrain);
                fixture.TearDown();
            }
        }
    }
}
