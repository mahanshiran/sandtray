using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Sandplay.Core;
using Sandplay.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Tests
{
    public class SandboxExitConfirmationTests
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        GameObject root;
        SceneBootstrapper scene;
        int exits;
        [SetUp] public void SetUp()
        {
            root = new GameObject("ExitConfirmationTest", typeof(RectTransform), typeof(Canvas));
            root.GetComponent<RectTransform>().sizeDelta = new Vector2(1000, 800);
            scene = root.AddComponent<SceneBootstrapper>();
            typeof(SceneBootstrapper).GetField("_safeArea", Flags).SetValue(scene, root);
            exits = 0;
        }
        [TearDown] public void TearDown() => UnityEngine.Object.DestroyImmediate(root);
        void Open() => typeof(SceneBootstrapper).GetMethod("ShowSandboxExitConfirmation", Flags)
            .Invoke(scene, new object[] { (Action)(() => exits++) });
        Button Find(string label) => root.GetComponentsInChildren<Button>()
            .Single(b => b.GetComponentInChildren<TMP_Text>()?.text == label);
        [Test] public void CancelAndCloseKeepTableOpen()
        {
            Open(); Assert.AreEqual(0, exits);
            Find(Localization.Get("dialog.cancel")).onClick.Invoke();
            Assert.AreEqual(0, exits);
            Assert.AreEqual(0, root.GetComponentsInChildren<Button>().Length);
            Open(); Find("×").onClick.Invoke();
            Assert.AreEqual(0, exits);
            Assert.AreEqual(0, root.GetComponentsInChildren<Button>().Length);
        }
        [Test] public void ConfirmExitsOnceAndBackdropIsAboveToolbar()
        {
            Open();
            var modal = root.GetComponentsInChildren<Canvas>().Single(c => c.overrideSorting);
            Assert.Greater(modal.sortingOrder, 50);
            Assert.IsNotNull(modal.GetComponent<GraphicRaycaster>());
            var callback = Find(Localization.Get("tool.exit")).onClick;
            callback.Invoke(); callback.Invoke();
            Assert.AreEqual(1, exits);
        }
        [Test] public void ChangedBoardRejectsOldConfirmation()
        {
            Open();
            typeof(SceneBootstrapper).GetField("_currentBoardName", Flags).SetValue(scene, "Another table");
            Find(Localization.Get("tool.exit")).onClick.Invoke();
            Assert.AreEqual(0, exits);
        }

        [TestCase(800, 132)]
        [TestCase(210, 100)]
        public void SandToolDockCentersAboveTheViewCubeAndScrollsInAShortViewport(int height, int expectedHeight)
        {
            var area = (RectTransform)root.transform;
            area.sizeDelta = new Vector2(1000, height);
            var cube = (RectTransform)new GameObject("ViewCube", typeof(RectTransform)).transform;
            cube.SetParent(area, false);
            cube.anchorMin = cube.anchorMax = cube.pivot = Vector2.zero;
            cube.anchoredPosition = new Vector2(4, 30);
            cube.sizeDelta = new Vector2(80, 80);
            cube.localScale = Vector3.one * .8f;
            var toolbar = new GameObject("Tools", typeof(RectTransform));
            toolbar.transform.SetParent(area, false);
            RectTransform AddTool(string name, float y)
            {
                var tool = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
                tool.SetParent(toolbar.transform, false);
                tool.anchoredPosition = new Vector2(0, y);
                tool.sizeDelta = new Vector2(60, 50);
                return tool;
            }
            var settings = AddTool("Settings", 61);
            var walk = AddTool("Walk", 3);
            var dock = toolbar.AddComponent<ContentSizedToolDock>();
            dock.Initialize(70, 120, cube);
            var scroll = toolbar.GetComponent<ScrollRect>();
            Assert.AreSame(scroll.content, settings.parent);
            Assert.AreSame(scroll.content, walk.parent);
            AssertCentered(expectedHeight);
            Assert.That(scroll.content.rect.height, Is.EqualTo(132));
            Assert.IsTrue(scroll.vertical);

            float Top(RectTransform control) => area.InverseTransformPoint(control.TransformPoint(
                new Vector3(0, control.rect.yMax, 0))).y;
            void AssertCentered(float expected)
            {
                Assert.That(scroll.viewport.rect.height, Is.EqualTo(expected).Within(.01f));
                float top = Top(scroll.viewport);
                Assert.That(area.rect.yMax - top,
                    Is.EqualTo(top - scroll.viewport.rect.height - Top(cube)).Within(.01f));
            }

            var flyout = (RectTransform)new GameObject("SandMaterialPanel", typeof(RectTransform)).transform;
            flyout.SetParent(area, false);
            flyout.anchorMin = flyout.anchorMax = new Vector2(0, 1);
            flyout.pivot = new Vector2(0, 1);
            flyout.sizeDelta = new Vector2(228, 70);
            dock.AttachFlyout(walk, flyout);
            area.sizeDelta = new Vector2(1000, 640);
            typeof(ContentSizedToolDock).GetMethod("LateUpdate", Flags).Invoke(dock, null);
            AssertCentered(132);
            Assert.That(Top(flyout), Is.EqualTo(Top(walk)).Within(.01f));
        }

        [Test] public void TimedTestExitShowsItsOwnModalAboveTheToolbar()
        {
            var running = typeof(SceneBootstrapper).GetField("_runningTestId", Flags);
            var requested = typeof(SceneBootstrapper).GetField("_finishTestRequested", Flags);
            running.SetValue(scene, Guid.NewGuid().ToString());
            var open = typeof(SceneBootstrapper).GetMethod("OpenSandboxExit", Flags);
            open.Invoke(scene, null);
            var modal = root.GetComponentsInChildren<Canvas>().Single(c => c.overrideSorting);
            Assert.Greater(modal.sortingOrder, 50);
            Assert.IsNotNull(modal.GetComponent<GraphicRaycaster>());
            Find(FriendsClient.Text("Continue test", "继续测试")).onClick.Invoke();
            Assert.IsFalse((bool)requested.GetValue(scene));
            open.Invoke(scene, null);
            Find(FriendsClient.Text("Submit and exit", "提交并退出")).onClick.Invoke();
            Assert.IsTrue((bool)requested.GetValue(scene));
        }

        [Test] public void DirectSubmitRemainsBesideHistoryAfterTheHudIsReparented()
        {
            var hud = new GameObject("SandboxUI", typeof(RectTransform));
            hud.transform.SetParent(root.transform, false);
            typeof(SceneBootstrapper).GetField("_sandboxUI", Flags).SetValue(scene, hud);
            var history = (RectTransform)new GameObject("UndoRedoBar", typeof(RectTransform)).transform;
            history.SetParent(hud.transform, false);
            history.anchorMin = history.anchorMax = history.pivot = new Vector2(0, 1);
            history.anchoredPosition = new Vector2(150, -4);
            history.sizeDelta = new Vector2(90, 36);

            typeof(SceneBootstrapper).GetMethod("CreateScheduledTestSubmitButton", Flags)
                .Invoke(scene, new object[] { history });
            var submit = hud.GetComponentInChildren<Button>(true);
            Assert.IsFalse(submit.gameObject.activeSelf, "Normal sandtrays must not show Submit.");
            typeof(SceneBootstrapper).GetMethod("EnsureGameViewHud", Flags).Invoke(scene, null);
            Assert.AreSame(history.parent, submit.transform.parent);
            var rect = (RectTransform)submit.transform;
            Assert.GreaterOrEqual(rect.anchoredPosition.x, history.anchoredPosition.x + history.sizeDelta.x);
            Assert.That(rect.sizeDelta.y, Is.EqualTo(history.sizeDelta.y));
            Assert.AreEqual(50, submit.GetComponent<Canvas>().sortingOrder);

            typeof(SceneBootstrapper).GetField("_runningTestId", Flags).SetValue(scene, Guid.NewGuid().ToString());
            submit.gameObject.SetActive(true);
            submit.onClick.Invoke();
            Assert.IsTrue((bool)typeof(SceneBootstrapper).GetField("_finishTestRequested", Flags).GetValue(scene));
            Assert.IsFalse(submit.interactable);
            Assert.IsNull(root.transform.Find("ClientDialog"), "The direct action does not open an exit confirmation.");
        }

        [TestCase(960)]
        [TestCase(1280)]
        public void HostedExitShowsItsTranslationAndKeepsToolbarControlsBesideIt(int width)
        {
            ((RectTransform)root.transform).sizeDelta = new Vector2(width, 720);
            var hud = new GameObject("SandboxUI", typeof(RectTransform));
            hud.transform.SetParent(root.transform, false);
            RectTransform Append(string name, float horizontal, float size)
            {
                var control = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
                control.SetParent(hud.transform, false);
                control.anchorMin = control.anchorMax = control.pivot = new Vector2(0, 1);
                control.anchoredPosition = new Vector2(horizontal, -4);
                control.sizeDelta = new Vector2(size, 36);
                return control;
            }

            var exit = Append("Btn_Exit", 94, 50);
            var history = Append("UndoRedoBar", 148, 90);
            var label = new GameObject("Label", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.transform.SetParent(exit, false);
            label.font = (TMP_FontAsset)typeof(SceneBootstrapper).GetMethod("GetUIFont", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, null);
            label.fontSize = 14;
            typeof(SceneBootstrapper).GetField("_sandboxUI", Flags).SetValue(scene, hud);
            typeof(SceneBootstrapper).GetField("_sandboxExitLabel", Flags).SetValue(scene, label);
            typeof(SceneBootstrapper).GetField("_sandboxHistoryToolbar", Flags).SetValue(scene, history);
            var hosted = typeof(SceneBootstrapper).GetField("_hostingRecovery", Flags);
            object hostedEntry = Activator.CreateInstance(hosted.FieldType, nonPublic: true);
            typeof(SceneBootstrapper).GetMethod("CreateScheduledTestSubmitButton", Flags).Invoke(scene, new object[] { history });
            typeof(SceneBootstrapper).GetMethod("EnsureGameViewHud", Flags).Invoke(scene, null);
            var submit = (RectTransform)history.parent.Find("SubmitScheduledTest");
            var update = typeof(SceneBootstrapper).GetMethod("UpdateHostingExitButton", Flags);

            hosted.SetValue(scene, hostedEntry);
            update.Invoke(scene, null);
            Assert.That(label.text, Is.EqualTo(Localization.Get("recovery.end")).And.Not.EqualTo("recovery.end"));
            Assert.That(exit.rect.width, Is.GreaterThanOrEqualTo(label.GetPreferredValues(label.text).x + 16));
            Assert.That(history.anchoredPosition.x, Is.EqualTo(exit.anchoredPosition.x + exit.rect.width + 4));
            Assert.That(submit.anchoredPosition.x, Is.EqualTo(history.anchoredPosition.x + history.rect.width + 6));
            float hostedWidth = exit.rect.width;
            typeof(SceneBootstrapper).GetMethod("OpenSandboxExit", Flags).Invoke(scene, null);
            Assert.That(Find(label.text), Is.Not.Null);
            Find(Localization.Get("dialog.cancel")).onClick.Invoke();
            Assert.That(hosted.GetValue(scene), Is.SameAs(hostedEntry));

            hosted.SetValue(scene, null);
            update.Invoke(scene, null);
            Assert.That(label.text, Is.EqualTo(Localization.Get("tool.exit")));
            Assert.That(exit.rect.width, Is.LessThan(hostedWidth));
            Assert.That(history.anchoredPosition.x, Is.EqualTo(exit.anchoredPosition.x + exit.rect.width + 4));
            Assert.That(submit.anchoredPosition.x, Is.EqualTo(history.anchoredPosition.x + history.rect.width + 6));
        }
    }
}
