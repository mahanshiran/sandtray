using System;
using NUnit.Framework;
using Sandplay.Core;
using Sandplay.Data;
using UnityEngine;

namespace Sandplay.Tests
{
    public class BoardEnvironmentTests
    {
        [TestCase(BoardEnvironment.QuietGarden)]
        [TestCase(BoardEnvironment.Desert)]
        [TestCase(BoardEnvironment.HawaiianIsland)]
        [TestCase(BoardEnvironment.SkyIsland)]
        [TestCase(BoardEnvironment.WinterForest)]
        public void OlderSavedBoardsDefaultToRoomAndEnvironmentRoundTrips(BoardEnvironment choice)
        {
            Assert.AreEqual(BoardEnvironment.TherapyRoom, JsonUtility.FromJson<SessionData>("{}").Environment);
            var board = new SessionData { Environment = choice, CircularTray = true };
            var loaded = JsonUtility.FromJson<SessionData>(JsonUtility.ToJson(board));
            Assert.AreEqual(choice, loaded.Environment);
            Assert.IsTrue(loaded.CircularTray);
        }

        [TestCase(BoardEnvironment.QuietGarden)]
        [TestCase(BoardEnvironment.Desert)]
        [TestCase(BoardEnvironment.HawaiianIsland)]
        [TestCase(BoardEnvironment.SkyIsland)]
        [TestCase(BoardEnvironment.WinterForest)]
        public void SnapshotCarriesEnvironmentAndAcceptsBothLegacyFormats(BoardEnvironment choice)
        {
            var garden = NetSerializer.WriteFullState(10, 12, 65, new byte[] { 1, 2, 3, 4 },
                Array.Empty<SpawnObjectData>(), Array.Empty<ColorSyncData>(), true, choice);
            NetSerializer.ReadFullState(garden, out var width, out var depth, out _, out var heights,
                out _, out _, out var circular, out var environment);
            Assert.AreEqual(choice, environment);
            Assert.AreEqual(10, width);
            Assert.AreEqual(12, depth);
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, heights);
            Assert.IsTrue(circular);

            garden[garden.Length - 1] = 255;
            NetSerializer.ReadFullState(garden, out _, out _, out _, out _, out _, out _, out _, out environment);
            Assert.AreEqual(BoardEnvironment.TherapyRoom, environment);

            Array.Resize(ref garden, garden.Length - 1);
            NetSerializer.ReadFullState(garden, out _, out _, out _, out _, out _, out _, out circular, out environment);
            Assert.AreEqual(BoardEnvironment.TherapyRoom, environment);
            Assert.IsTrue(circular);

            Array.Resize(ref garden, garden.Length - 1);
            NetSerializer.ReadFullState(garden, out _, out _, out _, out _, out _, out _, out circular, out environment);
            Assert.AreEqual(BoardEnvironment.TherapyRoom, environment);
            Assert.IsFalse(circular);
        }

        [Test]
        public void NewBoardPickerDefaultsToRoomAndSelectsEveryEnvironment()
        {
            var root = new GameObject("Environment picker", typeof(RectTransform));
            try
            {
                var scene = root.AddComponent<SceneBootstrapper>();
                var method = typeof(SceneBootstrapper).GetMethod("CreateEnvironmentChoices",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var args = new object[] { root.transform, null, BoardEnvironment.TherapyRoom, null };
                var picker = (RectTransform)method.Invoke(scene, args);
                var selection = (Func<BoardEnvironment>)args[1];
                Assert.AreEqual(BoardEnvironment.TherapyRoom, selection());
                foreach (BoardEnvironment choice in Enum.GetValues(typeof(BoardEnvironment)))
                {
                    var card = picker.Find("Environment_" + choice);
                    var thumbnail = card.Find("EnvironmentThumbnail").GetComponent<UnityEngine.UI.RawImage>();
                    Assert.IsNotNull(thumbnail.texture);
                    Assert.IsFalse(thumbnail.raycastTarget);
                    card.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
                    Assert.AreEqual(choice, selection());
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void IslandZoomLimitAllowsViewingTheWholeIsland()
        {
            var root = new GameObject("Island camera");
            var config = ScriptableObject.CreateInstance<GameConfig>();
            try
            {
                var camera = root.AddComponent<Sandplay.Camera.SandboxCamera>();
                camera.Initialize(config);
                config.Environment = BoardEnvironment.SkyIsland;
                camera.RefreshEnvironmentZoomLimit();
                Assert.GreaterOrEqual(config.CameraMaxDistance, 60);
                config.Environment = BoardEnvironment.HawaiianIsland;
                camera.RefreshEnvironmentZoomLimit();
                Assert.GreaterOrEqual(config.CameraMaxDistance, 60);
                config.Environment = BoardEnvironment.TherapyRoom;
                camera.RefreshEnvironmentZoomLimit();
                Assert.Less(config.CameraMaxDistance, 30);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(config);
            }
        }

        [TestCase(BoardEnvironment.QuietGarden)]
        [TestCase(BoardEnvironment.Desert)]
        [TestCase(BoardEnvironment.HawaiianIsland)]
        [TestCase(BoardEnvironment.SkyIsland)]
        [TestCase(BoardEnvironment.WinterForest)]
        public void OutdoorIntroStartsWithAWideViewBeforeLoadingVeilLifts(BoardEnvironment environment)
        {
            var root = new GameObject("Outdoor camera");
            var config = ScriptableObject.CreateInstance<GameConfig>();
            bool inputWasBlocked = InputHelper.IsInputBlocked;
            try
            {
                config.Environment = environment;
                var camera = root.AddComponent<Sandplay.Camera.SandboxCamera>();
                camera.Initialize(config);
                camera.SnapToIntroStart();

                Assert.Greater(root.transform.position.magnitude, camera.GetIdealDistance() * 4f);
                Assert.Greater(root.transform.position.y, 5f);
                Assert.IsTrue(camera.IsAnimatingIntro);
                Assert.IsTrue(InputHelper.IsInputBlocked);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(config);
                InputHelper.SetInputBlocked(inputWasBlocked);
            }
        }

        [Test]
        public void EnvironmentChangeUpdatesSharedConfigurationWithoutReplacingBoardDimensions()
        {
            var root = new GameObject("Environment state test");
            var config = ScriptableObject.CreateInstance<GameConfig>();
            try
            {
                config.SandboxWidth = 12;
                config.SandboxDepth = 8;
                config.CircularTray = true;
                var manager = root.AddComponent<GameManager>();
                typeof(GameManager).GetMethod("Awake", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic).Invoke(manager, null);
                manager.Initialize(config);
                var net = root.AddComponent<NetworkBootstrapper>();
                foreach (BoardEnvironment choice in Enum.GetValues(typeof(BoardEnvironment)))
                {
                    net.HandleClientMessage(NetMsgType.EnvironmentChanged, new[] { (byte)choice });
                    Assert.AreEqual(choice, config.Environment);
                }
                Assert.AreEqual(12, config.SandboxWidth);
                Assert.AreEqual(8, config.SandboxDepth);
                Assert.IsTrue(config.CircularTray);

                net.HandleClientMessage(NetMsgType.EnvironmentChanged, Array.Empty<byte>());
                Assert.AreEqual(BoardEnvironment.WinterForest, config.Environment);
                net.HandleClientMessage(NetMsgType.EnvironmentChanged, new[] { (byte)BoardEnvironment.TherapyRoom });
                Assert.AreEqual(BoardEnvironment.TherapyRoom, config.Environment);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(config);
                EventBus.Clear();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TableSupportsFollowEnvironmentWithoutRebuilding(bool circular)
        {
            var root = new GameObject("Environment table");
            var config = ScriptableObject.CreateInstance<GameConfig>();
            try
            {
                config.CircularTray = circular;
                var frame = root.AddComponent<SandboxFrame>();
                frame.Initialize(config);
                frame.Rebuild();
                var material = frame.OuterWallMaterial;
                var legs = new Transform[4];
                for (int i = 0; i < legs.Length; i++)
                    legs[i] = root.transform.Find("TableLeg_" + (i + 1));

                foreach (BoardEnvironment environment in Enum.GetValues(typeof(BoardEnvironment)))
                {
                    config.Environment = environment;
                    frame.RefreshLegHeight();
                    float expectedHeight = environment == BoardEnvironment.TherapyRoom ? 4.8f : 2.4f;
                    foreach (var leg in legs)
                    {
                        Assert.AreSame(leg, root.transform.Find(leg.name));
                        Assert.That(leg.localScale.y, Is.EqualTo(expectedHeight).Within(.001f));
                        Assert.That(leg.localPosition.y + leg.localScale.y * .5f, Is.EqualTo(-.1f).Within(.001f));
                        Assert.That(leg.localPosition.y - leg.localScale.y * .5f,
                            Is.EqualTo(SandboxFrame.FloorYForEnvironment(environment)).Within(.001f));
                    }
                    Assert.AreSame(material, frame.OuterWallMaterial);
                }

                config.Environment = BoardEnvironment.TherapyRoom;
                frame.RefreshLegHeight();
                foreach (var leg in legs)
                    Assert.AreEqual(SandboxFrame.LegHeight, leg.localScale.y);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(config);
            }
        }
    }
}
