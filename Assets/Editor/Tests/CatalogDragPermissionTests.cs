using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using Sandplay.Core;
using Sandplay.Data;
using Sandplay.Objects;
using Sandplay.Sand;
using Sandplay.UI;

namespace Sandplay.Tests
{
    public class CatalogDragPermissionTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void CatalogTapPlacesAtClosestClearSpotAndSupportsUndo(bool circular)
        {
            var fixture = new SmartLinearObjectTests();
            fixture.SetUp();
            var root = new GameObject("Tap placement test");
            var tile = root.AddComponent<CatalogDragHandler>();
            var sand = root.AddComponent<SandMesh>();
            var undo = root.AddComponent<UndoManager>();
            var placer = Object.FindAnyObjectByType<ObjectPlacer>();
            try
            {
                typeof(SandMesh).GetProperty(nameof(SandMesh.Instance)).SetValue(null, sand);
                typeof(UndoManager).GetProperty(nameof(UndoManager.Instance)).SetValue(null, undo);
                typeof(ObjectPlacer).GetField("_sandMesh", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(placer, sand);
                var config = GameManager.Instance.Config;
                config.HeightmapResolution = 16;
                config.SandboxWidth = .7f;
                config.SandboxDepth = circular ? .7f : .2f;
                config.CircularTray = circular;
                sand.Initialize(config);
                sand.SetAllHeights(.5f);
                tile.NetworkItem = SmartLinearCatalog.Item("smart.wall.v1");
                tile.NetworkItem.objectSize = 1;
                var tap = new PointerEventData(null) { eligibleForClick = true };

                ExecuteEvents.Execute(tile.gameObject, tap, ExecuteEvents.pointerClickHandler);
                Assert.AreEqual(1, placer.PlacedObjects.Count);
                var first = ObjectPlacer.ObjectBounds(placer.PlacedObjects[0]);
                Assert.AreEqual(0f, first.center.x, .001f);
                Assert.AreEqual(0f, first.center.z, .001f);
                Assert.AreEqual(.5f, first.min.y, .001f);

                tile.OnBeginDrag(tap);
                tile.OnEndDrag(tap);
                ExecuteEvents.Execute(tile.gameObject, tap, ExecuteEvents.pointerClickHandler);
                Assert.AreEqual(1, placer.PlacedObjects.Count);

                tap.eligibleForClick = true;
                ExecuteEvents.Execute(tile.gameObject, tap, ExecuteEvents.pointerClickHandler);
                Assert.AreEqual(1, placer.PlacedObjects.Count, "The smaller tray has no clear spot for a second wall.");

                config.SandboxWidth = config.SandboxDepth = 8f;
                sand.Reinitialize(8f, 8f);
                sand.SetAllHeights(.5f);
                ExecuteEvents.Execute(tile.gameObject, tap, ExecuteEvents.pointerClickHandler);
                Assert.AreEqual(2, placer.PlacedObjects.Count);
                var second = ObjectPlacer.ObjectBounds(placer.PlacedObjects[1]);
                Assert.IsFalse(first.Intersects(second));
                Assert.AreEqual(.135f, new Vector2(second.center.x, second.center.z).magnitude, .001f);
                undo.UndoLast();
                Assert.AreEqual(1, placer.PlacedObjects.Count);
                undo.RedoLast();
                Assert.AreEqual(2, placer.PlacedObjects.Count);
                Assert.AreEqual(second.center, ObjectPlacer.ObjectBounds(placer.PlacedObjects[1]).center);

                ExecuteEvents.Execute(tile.gameObject, tap, ExecuteEvents.pointerClickHandler);
                Assert.AreEqual(3, placer.PlacedObjects.Count);
                var third = ObjectPlacer.ObjectBounds(placer.PlacedObjects[2]);
                Assert.AreEqual(-second.center.z, third.center.z, .001f);
                Assert.IsFalse(second.Intersects(third));

                GameManager.Instance.NetworkRole = PlayerRole.Observer;
                ExecuteEvents.Execute(tile.gameObject, tap, ExecuteEvents.pointerClickHandler);
                Assert.AreEqual(3, placer.PlacedObjects.Count);
            }
            finally
            {
                Object.DestroyImmediate(root);
                fixture.TearDown();
            }
        }

        [Test]
        public void RevocationClearsDragAndUnrelatedRowDoesNotCancelOwner()
        {
            var a = new GameObject("Owner").AddComponent<CatalogDragHandler>();
            var b = new GameObject("Other").AddComponent<CatalogDragHandler>();
            const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
            const BindingFlags shared = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                typeof(CatalogDragHandler).GetField("_dragOwner", shared).SetValue(null, a);
                typeof(CatalogDragHandler).GetProperty("IsDragging").GetSetMethod(true).Invoke(null, new object[] { true });
                typeof(CatalogDragHandler).GetField("_objectDragStarted", instance).SetValue(a, true);
                typeof(CatalogDragHandler).GetField("_canPlace", instance).SetValue(a, true);
                b.CancelDrag();
                Assert.IsTrue(CatalogDragHandler.IsDragging);
                typeof(CatalogDragHandler).GetMethod("OnRoleChanged", instance).Invoke(a,
                    new object[] { new NetworkRoleAssignedEvent { Role = PlayerRole.Observer } });
                Assert.IsFalse(CatalogDragHandler.IsDragging);
                Assert.IsFalse((bool)typeof(CatalogDragHandler).GetField("_canPlace", instance).GetValue(a));
                Assert.IsFalse((bool)typeof(CatalogDragHandler).GetField("_objectDragStarted", instance).GetValue(a));
                Assert.Greater((int)typeof(CatalogDragHandler).GetField("_dragGeneration", instance).GetValue(a), 0);
            }
            finally
            {
                a.CancelDrag();
                Object.DestroyImmediate(a.gameObject);
                Object.DestroyImmediate(b.gameObject);
            }
        }
    }
}
