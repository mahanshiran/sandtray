using NUnit.Framework;
using Sandplay.Core;
using Sandplay.Data;
using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.TestTools;
namespace Sandplay.Tests
{
    public class ScheduleTests
    {
        [Test]
        public void LivePreviewHighlightsOnlyNewMiniaturesAfterTheFirstFrame()
        {
            var first = new SessionData();
            first.PlacedObjects.Add(new Sandplay.Objects.PlacedObjectData { InstanceId = "tree" });
            var next = new SessionData();
            next.PlacedObjects.Add(new Sandplay.Objects.PlacedObjectData { InstanceId = "tree", Position = Vector3.right });
            var latest = typeof(SceneBootstrapper).GetMethod("LatestPreviewPlacement", BindingFlags.NonPublic | BindingFlags.Static);
            object Added(SessionData before, SessionData after) => latest.Invoke(null, new object[] { before, after });
            Assert.IsNull(Added(null, first));
            Assert.IsNull(Added(first, next));
            var fox = new Sandplay.Objects.PlacedObjectData { InstanceId = "fox" };
            next.PlacedObjects.Add(fox);
            Assert.AreSame(fox, Added(first, next));
            Assert.IsNull(Added(next, first));
        }

        [TestCase(null)]
        [TestCase("Mira")]
        public void PlacementHighlightLabelsOnlyNamedGroupPlacements(string editor)
        {
            var root = new GameObject("Placement view", typeof(RectTransform));
            var cameraObject = new GameObject("Placement camera", typeof(UnityEngine.Camera));
            try
            {
                var scene = root.AddComponent<SceneBootstrapper>();
                var method = typeof(SceneBootstrapper).GetMethod("PlacementHighlight", BindingFlags.NonPublic | BindingFlags.Instance);
                var routine = (System.Collections.IEnumerator)method.Invoke(scene, new object[] {
                    Vector3.forward * 2, root.transform, cameraObject.GetComponent<UnityEngine.Camera>(), editor });
                Assert.IsTrue(routine.MoveNext());
                var marker = root.transform.Find("PlacementHighlight");
                Assert.IsFalse(marker.GetComponent<CanvasGroup>().blocksRaycasts);
                var label = marker.GetComponentInChildren<TMPro.TMP_Text>();
                if (editor == null) Assert.IsNull(label);
                else Assert.AreEqual(Localization.Get("session.placed_by", editor), label.text);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void SchedulingOnlyRetriesMissingProfilesAndChecksRecipientChangesAfterSync()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var needsSync = typeof(SceneBootstrapper).GetMethod("ScheduleRequiresClientSync", flags);
            bool ShouldRetry(string error) => (bool)needsSync.Invoke(null, new object[] { error });
            Assert.IsTrue(ShouldRetry("Refresh your client directory before scheduling."));
            Assert.IsTrue(ShouldRetry("The client profile is unavailable. Refresh the client directory."));
            Assert.IsFalse(ShouldRetry("HTTP 403"));
            Assert.IsFalse(ShouldRetry("The request timed out."));

            var backend = (string)typeof(BackendClient).GetProperty("BaseUrl", flags).GetValue(null);
            ClientRecord Client(string email, string receiver) => new ClientRecord
            {
                Email = email,
                Account = new ClientAccountLink { UserId = 42, Backend = backend },
                ReportReceiver = new ClientReportReceiver { ClientSelf = false, Email = receiver }
            };
            var before = Client("client@example.test", "receiver@example.test");
            var compare = typeof(PersonalClientSyncClient).GetMethod("MatchesSchedulingDetails", flags);
            bool Matches(ClientRecord after, bool notifyReceiver) => (bool)compare.Invoke(null,
                new object[] { before, after, notifyReceiver });

            Assert.IsTrue(Matches(Client("client@example.test", "receiver@example.test"), true));
            Assert.IsFalse(Matches(Client("updated@example.test", "receiver@example.test"), false));
            Assert.IsFalse(Matches(Client("client@example.test", "updated@example.test"), true));
            Assert.IsTrue(Matches(Client("client@example.test", "updated@example.test"), false));
            Assert.IsFalse(Matches(null, false));
        }

        [Test]
        public void ScheduleAvatarUsesTheMatchingClientPhotoWhenTheApiHasNoAvatar()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var root = new GameObject("Schedule avatar test", typeof(RectTransform), typeof(Canvas));
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var image = new Texture2D(4, 4);
            var backendClient = BackendClient.Instance;
            var accessToken = typeof(BackendClient).GetProperty(nameof(BackendClient.AccessToken));
            string originalToken = backendClient.AccessToken;
            try
            {
                var scene = root.AddComponent<SceneBootstrapper>();
                var store = new ClientRecordStore(directory);
                var backend = (string)typeof(BackendClient).GetProperty("BaseUrl", BindingFlags.Static | BindingFlags.NonPublic)
                    .GetValue(null);
                var record = store.Save(new ClientRecord
                {
                    Name = "Client",
                    Account = new ClientAccountLink { Backend = backend, UserId = 42, AccountCode = "ABCDEF" }
                }, image.EncodeToPNG(), replacePhoto: true);
                typeof(SceneBootstrapper).GetField("_clientStore", flags).SetValue(scene, store);
                var item = new ScheduledSession
                {
                    kind = "test", test_client_id = record.Id, therapist_id = 10, client_id = 42, client_name = "Client"
                };
                var render = typeof(SceneBootstrapper).GetMethod("AddScheduledParticipantAvatar", flags);
                Transform Render(int viewerId) => (Transform)render.Invoke(scene,
                    new object[] { root.transform, item, viewerId, new[] { record }, 0f, 1f, 40f });

                var photo = Render(10).GetComponentInChildren<UnityEngine.UI.RawImage>();
                Assert.IsTrue(photo.enabled);
                Assert.AreSame(Sandplay.UI.SessionAvatars.Circle(), photo.transform.parent.GetComponent<UnityEngine.UI.Image>().sprite);
                Assert.IsFalse(Render(42).GetComponentInChildren<UnityEngine.UI.RawImage>().enabled);
                item.test_client_id = "another-record";
                Assert.IsFalse(Render(10).GetComponentInChildren<UnityEngine.UI.RawImage>().enabled);

                accessToken.SetValue(backendClient, "schedule-avatar-test");
                item.test_client_id = record.Id;
                item.client_avatar_url = "https://example.test/scheduled-client.png";
                ProfileImageCache.Shared.Get(ProfileImageCache.AccountScope, "public:" + item.client_avatar_url,
                    done => done(image.EncodeToPNG(), 300), _ => { });
                record.PhotoFile = null;
                Assert.IsTrue(Render(10).GetComponentInChildren<UnityEngine.UI.RawImage>().enabled);
                record.AccountPhotoSuppressed = true;
                Assert.IsFalse(Render(10).GetComponentInChildren<UnityEngine.UI.RawImage>().enabled);
            }
            finally
            {
                ProfileImageCache.Shared.Clear();
                accessToken.SetValue(backendClient, originalToken);
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(root);
                if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true);
            }
        }

        [Test]
        public void TestStartPickerOffersEveryMinuteAndKeepsTheSelectedTime()
        {
            var root = new GameObject("Schedule picker test", typeof(RectTransform), typeof(Canvas));
            try
            {
                var scene = root.AddComponent<SceneBootstrapper>();
                var picker = typeof(SceneBootstrapper).GetMethod("ShowScheduleTimePicker",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var selected = new DateTime(2026, 2, 5, 21, 21, 0);
                var cutoff = new DateTimeOffset(selected.Date.AddDays(-1));
                picker.Invoke(scene, new object[] { root.transform, selected,
                    (Action<DateTime>)(_ => { }), (Func<DateTimeOffset>)(() => cutoff), 2 });

                var card = root.transform.Find("TimePicker/Time");
                var minuteScroll = card.Find("Minutes").GetComponent<UnityEngine.UI.ScrollRect>();
                Assert.AreEqual(60, minuteScroll.content.childCount);
                Assert.AreEqual("59", minuteScroll.content.GetChild(59).GetComponentInChildren<TMPro.TMP_Text>().text);
                Assert.That(card.Find("Hours").GetComponent<UnityEngine.UI.ScrollRect>().content.childCount, Is.EqualTo(24));
                Assert.IsTrue(minuteScroll.content.GetChild(0).GetComponentInChildren<UnityEngine.UI.Button>().interactable);
                CollectionAssert.Contains(System.Array.ConvertAll(card.GetComponentsInChildren<TMPro.TMP_Text>(),
                    label => label.text), "21:21");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void ScheduleTimePickerHidesPastHoursAndDisablesMinutesInsideTheLeadTime()
        {
            var root = new GameObject("Schedule picker test", typeof(RectTransform), typeof(Canvas));
            try
            {
                var scene = root.AddComponent<SceneBootstrapper>();
                var picker = typeof(SceneBootstrapper).GetMethod("ShowScheduleTimePicker",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var now = new DateTimeOffset(new DateTime(2026, 2, 5, 11, 4, 30));
                DateTime? result = null;
                picker.Invoke(scene, new object[] { root.transform, now.LocalDateTime.Date.AddHours(10),
                    (Action<DateTime>)(value => result = value), (Func<DateTimeOffset>)(() => now.AddMinutes(2)), 2 });

                var card = root.transform.Find("TimePicker/Time");
                var hours = card.Find("Hours").GetComponent<UnityEngine.UI.ScrollRect>().content;
                var minutes = card.Find("Minutes").GetComponent<UnityEngine.UI.ScrollRect>().content;
                UnityEngine.UI.Button Choice(Transform column, int index) => column.GetChild(index).GetComponentInChildren<UnityEngine.UI.Button>();
                Assert.That(hours.childCount, Is.EqualTo(13));
                Assert.That(Choice(hours, 0).name, Is.EqualTo("11"));
                Assert.IsTrue(Choice(hours, 0).interactable);
                for (int minute = 0; minute < 7; minute++) Assert.IsFalse(Choice(minutes, minute).interactable);
                Assert.IsTrue(Choice(minutes, 7).interactable);
                CollectionAssert.Contains(Array.ConvertAll(card.GetComponentsInChildren<TMPro.TMP_Text>(), label => label.text), "11:07");

                var done = card.Find("clients.done").GetComponent<UnityEngine.UI.Button>();
                now = now.AddMinutes(1);
                done.onClick.Invoke();
                Assert.IsNull(result);
                Assert.IsFalse(Choice(minutes, 7).interactable);
                Assert.IsTrue(Choice(minutes, 8).interactable);

                Choice(hours, 1).onClick.Invoke();
                Assert.IsTrue(Choice(minutes, 0).interactable);
                done.onClick.Invoke();
                Assert.That(result, Is.EqualTo(now.LocalDateTime.Date.AddHours(12)));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void ScheduleDefaultUsesTheNextWholeMinuteAndRollsOverAtMidnight()
        {
            var first = typeof(SceneBootstrapper).GetMethod("FirstScheduleMinute", BindingFlags.Static | BindingFlags.NonPublic);
            var day = new DateTime(2026, 2, 5);
            DateTime? Earliest(DateTime date, DateTime now) => (DateTime?)first.Invoke(null,
                new object[] { date, new DateTimeOffset(now.AddMinutes(2), TimeSpan.Zero), TimeZoneInfo.Utc });

            Assert.That(Earliest(day, day.AddHours(11).AddMinutes(58)), Is.EqualTo(day.AddHours(12)));
            Assert.That(Earliest(day, day.AddHours(11).AddMinutes(58).AddSeconds(1)), Is.EqualTo(day.AddHours(12).AddMinutes(1)));
            var late = day.AddHours(23).AddMinutes(58).AddSeconds(1);
            Assert.That(Earliest(day, late), Is.Null);
            Assert.That(Earliest(day.AddDays(1), late), Is.EqualTo(day.AddDays(1).AddMinutes(1)));
            Assert.That(Earliest(day.AddDays(3), late), Is.EqualTo(day.AddDays(3)));
        }

        [Test]
        public void ReportSnipClipsToTrayAndScalesInEitherDragDirection()
        {
            var cropPixels=typeof(Sandplay.UI.ReportTraySnip).GetMethod("CropPixels",BindingFlags.Static|BindingFlags.NonPublic);
            var viewport=new Rect(120,40,1920,2160);
            var a=new Vector2(2400,55);
            var b=new Vector2(420,1040);
            RectInt Crop(Vector2 start,Vector2 end)=>(RectInt)cropPixels.Invoke(null,new object[]{viewport,start,end});
            Assert.AreEqual(new RectInt(200,10,1080,657),Crop(a,b));
            Assert.AreEqual(Crop(a,b),Crop(b,a));
            Assert.AreEqual(0,Crop(new Vector2(2180,50),new Vector2(2380,500)).width);
        }

        [Test]
        public void IosSplitCameraFillsEdgesWhileDividerUsesSafeArea()
        {
            var screen=new Vector2(2796,1290);
            var safe=Rect.MinMaxRect(176,60,2618,1230);
            var result=Sandplay.UI.ResizableReportDock.SceneViewport(safe,screen,.64f,1,new Rect(0,0,1,1));
            Assert.AreEqual(0,result.xMin);Assert.AreEqual(0,result.yMin);Assert.AreEqual(1,result.yMax);
            Assert.AreEqual((176+2442*.64f-3)/2796,result.xMax,.00001f);
            var rotatedSafe=Rect.MinMaxRect(100,60,2542,1230);
            var rotated=Sandplay.UI.ResizableReportDock.SceneViewport(rotatedSafe,screen,.64f,1,new Rect(0,0,1,1));
            Assert.AreNotEqual(result.xMax,rotated.xMax);
        }

        [Test] public void SwitchingGameSidePanesClosesThePreviousTool()
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var root=new GameObject("SidePaneSwitching");
            try
            {
                var scene=root.AddComponent<SceneBootstrapper>();
                var settings=new GameObject("Settings");settings.transform.SetParent(root.transform);
                var analysis=new GameObject("Analysis");analysis.transform.SetParent(root.transform);analysis.SetActive(false);
                typeof(SceneBootstrapper).GetField("_settingsPanel",flags).SetValue(scene,settings);
                typeof(SceneBootstrapper).GetField("_gameAnalysisPanel",flags).SetValue(scene,analysis);
                var register=typeof(SceneBootstrapper).GetMethod("RegisterGameSidePane",flags);
                register.Invoke(scene,new object[]{settings,"settings"});
                Action open=()=>{analysis.SetActive(true);register.Invoke(scene,new object[]{analysis,"analysis"});};
                typeof(SceneBootstrapper).GetMethod("RequestGameSidePane",flags).Invoke(scene,new object[]{"analysis",open});
                Assert.IsFalse(settings.activeSelf);
                Assert.IsTrue(analysis.activeSelf);
                Assert.AreSame(analysis,typeof(SceneBootstrapper).GetField("_activeGameSidePane",flags).GetValue(scene));
            }
            finally {UnityEngine.Object.DestroyImmediate(root);}
        }

        [Test] public void SwitchingFromAReportWaitsForTheUnsavedEditGuard()
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var root=new GameObject("GuardedSidePaneSwitching");
            try
            {
                var scene=root.AddComponent<SceneBootstrapper>();
                var report=new GameObject("Report",typeof(RectTransform),typeof(Sandplay.UI.ResizableReportDock));report.transform.SetParent(root.transform);
                var settings=new GameObject("Settings");settings.transform.SetParent(root.transform);settings.SetActive(false);
                typeof(SceneBootstrapper).GetField("_clientDialog",flags).SetValue(scene,report);
                typeof(SceneBootstrapper).GetField("_settingsPanel",flags).SetValue(scene,settings);
                Action continuation=null;
                Action<Action> guard=next=>continuation=next;
                typeof(SceneBootstrapper).GetField("_requestTestReportNavigation",flags).SetValue(scene,guard);
                Action open=()=>settings.SetActive(true);
                typeof(SceneBootstrapper).GetMethod("RequestGameSidePane",flags).Invoke(scene,new object[]{"settings",open});
                Assert.IsTrue(report.activeSelf);
                Assert.IsFalse(settings.activeSelf);
                Assert.IsNotNull(continuation);
                continuation();
                Assert.IsTrue(report==null);
                Assert.IsTrue(settings.activeSelf);
            }
            finally {UnityEngine.Object.DestroyImmediate(root);}
        }

        [UnityTest] public System.Collections.IEnumerator CatalogDockUsesFullHeightAndRepeatedOpeningRetainsOriginalViewport()
        {
            yield return new EnterPlayMode();
            var surface=new GameObject("CatalogSurface",typeof(RectTransform));
            var pane=new GameObject("CatalogPanel",typeof(RectTransform));
            var cameraObject=new GameObject("CatalogCamera",typeof(UnityEngine.Camera));
            try
            {
                var root=surface.GetComponent<RectTransform>();root.sizeDelta=new Vector2(1200,800);
                pane.transform.SetParent(root,false);
                var rect=pane.GetComponent<RectTransform>();
                var camera=cameraObject.GetComponent<UnityEngine.Camera>();var original=camera.rect;
                var dock=pane.AddComponent<Sandplay.UI.ResizableReportDock>();
                dock.Initialize(root,rect,camera,.30f,1f,.30f);
                Assert.AreEqual(new Vector2(.70f,0),rect.anchorMin);
                Assert.AreEqual(Vector2.one,rect.anchorMax);
                dock.Initialize(root,rect,camera,.40f,1f,.30f);
                dock.ResetSplit();Assert.AreEqual(.30f,dock.ReportFraction,.001f);
                pane.SetActive(false);Assert.AreEqual(original,camera.rect);
            }
            finally {UnityEngine.Object.DestroyImmediate(surface);UnityEngine.Object.DestroyImmediate(cameraObject);}
            yield return new ExitPlayMode();
        }

        [TestCase(.25f, 1200f, .25f)]
        [TestCase(.01f, 1200f, 280f/1200f)]
        [TestCase(.99f, 1200f, 1f-320f/1200f)]
        public void ReportSplitKeepsBothPanesUsable(float fraction,float width,float expected)
        {
            Assert.AreEqual(expected,Sandplay.UI.ResizableReportDock.ClampReportFraction(fraction,width),.0001f);
        }

        [UnityTest] public System.Collections.IEnumerator DockResizesTheReportAndRestoresTheCameraViewportWhenClosed()
        {
            yield return new EnterPlayMode();
            var surface=new GameObject("Available",typeof(RectTransform));
            var pane=new GameObject("Report",typeof(RectTransform));
            var card=new GameObject("Card",typeof(RectTransform));
            var cameraObject=new GameObject("ReviewCamera",typeof(UnityEngine.Camera));
            try
            {
                var available=surface.GetComponent<RectTransform>();available.sizeDelta=new Vector2(1200,800);
                pane.transform.SetParent(surface.transform,false);card.transform.SetParent(pane.transform,false);
                var camera=cameraObject.GetComponent<UnityEngine.Camera>();
                var original=new Rect(.05f,.05f,.9f,.9f);camera.rect=original;
                var dock=pane.AddComponent<Sandplay.UI.ResizableReportDock>();
                dock.Initialize(available,card.GetComponent<RectTransform>(),camera,Sandplay.UI.ResizableReportDock.DefaultReportFraction);
                Assert.AreEqual(new Vector2(.5f,0),pane.GetComponent<RectTransform>().anchorMin);
                Assert.AreEqual(new Vector2(1,.92f),pane.GetComponent<RectTransform>().anchorMax);
                dock.ResizeFromScreen(Vector2.zero,null);
                Assert.AreEqual(.5f,dock.ReportFraction,.001f);
                Assert.AreEqual(.5f,pane.GetComponent<RectTransform>().anchorMin.x,.001f);
                dock.ResetSplit();Assert.AreEqual(.5f,dock.ReportFraction,.001f);
                pane.SetActive(false);Assert.AreEqual(original,camera.rect);
            }
            finally {UnityEngine.Object.DestroyImmediate(surface);UnityEngine.Object.DestroyImmediate(cameraObject);}
            yield return new ExitPlayMode();
        }

        [Test] public void SubmittedTestReviewDisablesEditingAndRestoresBehavioursOnExit()
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var root=new GameObject("TestReview",typeof(RectTransform));
            var sandboxUI=new GameObject("SandboxUI",typeof(RectTransform));
            sandboxUI.transform.SetParent(root.transform);
            var editor=new GameObject("TestEditing");
            try
            {
                var scene=root.AddComponent<SceneBootstrapper>();
                root.GetComponent<RectTransform>().sizeDelta=new Vector2(1200,900);
                typeof(SceneBootstrapper).GetField("_safeArea",flags).SetValue(scene,root);
                typeof(SceneBootstrapper).GetField("_sandboxUI",flags).SetValue(scene,sandboxUI);
                var sand=editor.AddComponent<Sandplay.Sand.SandToolController>();
                var placer=editor.AddComponent<Sandplay.Objects.ObjectPlacer>();
                var undo=editor.AddComponent<UndoManager>();
                typeof(SceneBootstrapper).GetMethod("BeginTestTableReview",flags).Invoke(scene,new object[]{"Review board",Guid.NewGuid().ToString(),false});
                Assert.IsFalse(sandboxUI.activeSelf);
                Assert.IsFalse(sand.enabled);Assert.IsFalse(placer.enabled);Assert.IsFalse(undo.enabled);
                Assert.IsNotNull(root.transform.Find("TestReviewChrome"));
                typeof(SceneBootstrapper).GetMethod("EndTestTableReview",flags).Invoke(scene,null);
                Assert.IsTrue(sand.enabled);Assert.IsTrue(placer.enabled);Assert.IsTrue(undo.enabled);
            }
            finally {UnityEngine.Object.DestroyImmediate(editor);UnityEngine.Object.DestroyImmediate(root);}
        }

        [TestCase(1200, false)]
        [TestCase(390, true)]
        [TestCase(320, true)]
        public void TherapistReportsAreAFullSidebarPageWithPendingAndDoneTabs(int width, bool mobile)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var root=new GameObject("ReportWork",typeof(RectTransform),typeof(Canvas));
            try
            {
                root.GetComponent<RectTransform>().sizeDelta=new Vector2(width,900);
                var scene=root.AddComponent<SceneBootstrapper>();
                typeof(SceneBootstrapper).GetField("_mainMenuPanel",flags).SetValue(scene,root);
                root.SetActive(false);
                typeof(SceneBootstrapper).GetMethod("BuildTherapistReportsPage",flags).Invoke(scene,new object[]{root.transform});
                root.SetActive(true);
                var page=(GameObject)typeof(SceneBootstrapper).GetField("_therapistReportsPage",flags).GetValue(scene);
                var pending = (RectTransform)page.transform.Find("PendingReportsTab");
                var underline = (RectTransform)pending.Find("TabIndicator");
                Assert.That(underline.gameObject.activeSelf, Is.True);
                Assert.That(underline.rect.width, Is.GreaterThan(0).And.LessThan(pending.rect.width));
                Assert.That(page.transform.Find("DoneReportsTab/TabBaseline"), Is.Not.Null);
                var filters = (RectTransform)page.transform.Find("ReportKindFilters");
                var heading = (RectTransform)page.transform.Find("Title");
                var refresh = (RectTransform)page.transform.Find("ReportWorkRefresh");
                var clear = (RectTransform)page.transform.Find("ClearReportWorkClient");
                var list = (RectTransform)page.transform.Find("ReportWorkList");
                Assert.AreEqual(0, heading.offsetMax.y);
                Assert.AreEqual(1, -refresh.offsetMax.y);
                Assert.That(filters.offsetMax.y, Is.LessThan(pending.offsetMin.y));
                Assert.That(list.offsetMax.y, Is.LessThan(filters.offsetMin.y));
                Assert.AreEqual(0, list.offsetMin.y);
                Assert.AreEqual(0, list.offsetMin.x);
                Assert.AreEqual(0, list.offsetMax.x);
                Assert.That(list.rect.height, Is.EqualTo(900 - 148).Within(.1f));
                clear.gameObject.SetActive(true);
                Assert.That(clear.TransformPoint(clear.rect.min).x, Is.GreaterThanOrEqualTo(heading.TransformPoint(heading.rect.max).x));
                if (!mobile)
                    Assert.That(clear.TransformPoint(clear.rect.max).x, Is.LessThan(refresh.TransformPoint(refresh.rect.min).x));
                var next = page.transform.Find("ReportWorkNext");
                next.gameObject.SetActive(true);
                typeof(SceneBootstrapper).GetMethod("FitReportWorkFooter", flags).Invoke(scene, null);
                Assert.That(list.offsetMin.y, Is.GreaterThan(((RectTransform)next).rect.height));
                next.gameObject.SetActive(false);
                var status = (TMPro.TMP_Text)typeof(SceneBootstrapper).GetField("_therapistReportStatus", flags).GetValue(scene);
                status.text = "Loading reports…";
                Assert.AreEqual(46, list.offsetMin.y);
                status.text = "";
                Assert.AreEqual(0, list.offsetMin.y);
                LayoutRebuilder.ForceRebuildLayoutImmediate(filters);
                var selectedFill = filters.Find("ReportKindAll").GetComponent<Image>().color;
                foreach (var kind in new[] { "All", "Live", "Sandtray", "Local" })
                {
                    var chip = (RectTransform)filters.Find("ReportKind" + kind);
                    Assert.That(chip.Find("TabBaseline"), Is.Null);
                    Assert.That(chip.GetComponent<Button>(), Is.Not.Null);
                    Assert.That(chip.GetComponent<Image>().color == selectedFill, Is.EqualTo(kind == "All"));
                    Assert.That(chip.offsetMax.x, Is.LessThanOrEqualTo(filters.rect.width + .01f));
                    var label = chip.GetComponentInChildren<TMPro.TMP_Text>();
                    label.ForceMeshUpdate();
                    Assert.That(chip.rect.width, Is.LessThanOrEqualTo(Mathf.Max(44, label.preferredWidth + 8) + 1));
                    Assert.IsFalse(label.isTextTruncated, label.text);
                    Assert.That(label.textInfo.characterCount, Is.EqualTo(label.text.Length), label.text);
                }
                Assert.That(page.transform.Find("ReportWorkRefresh").gameObject.activeSelf, Is.EqualTo(!mobile));
                Assert.That(page.transform.Find("ReportWorkList").GetComponent("MobileListGestures"), Is.Not.Null);
                Assert.IsTrue((bool)typeof(SceneBootstrapper).GetMethod("IsPrimaryHomeSection",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{"reports"}));
            }
            finally {UnityEngine.Object.DestroyImmediate(root);}
        }

        [Test]
        public void WatchRequiresAnActiveTestAndItsAssignedTherapist()
        {
            var canWatch = typeof(SceneBootstrapper).GetMethod("CanWatchSchedule", BindingFlags.Static | BindingFlags.NonPublic);
            var item = new ScheduledSession { kind = "test", therapist_id = 10, client_id = 20, status = "accepted" };
            bool Available(int viewer) => (bool)canWatch.Invoke(null, new object[] { item, viewer });
            Assert.IsFalse(Available(10));
            item.test_live = true;
            Assert.IsTrue(Available(10));
            Assert.IsFalse(Available(20));
            Assert.IsFalse(Available(30));
            item.status = "completed";
            Assert.IsFalse(Available(10));
            item.kind = "online";
            item.status = "in_progress";
            Assert.IsFalse(Available(10));
            item.room_code = "ABC123";
            Assert.IsTrue(Available(10));
            Assert.IsTrue(Available(20));
            Assert.IsFalse(Available(30));
            item.ended_at = "2026-12-01T12:31:00+08:00";
            Assert.IsFalse(Available(10));
            Assert.IsFalse(Available(20));
            item.kind = "test";
            Assert.IsFalse(Available(10));
        }

        [Test]
        public void ScheduleRowReplacesLiveStatusAndHidesWatchWhenRoomCloses()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var root = new GameObject("Schedule Watch row test", typeof(RectTransform));
            var backend = BackendClient.Instance;
            var userId = typeof(BackendClient).GetProperty(nameof(BackendClient.UserId));
            int formerUserId = backend.UserId;
            try
            {
                userId.SetValue(backend, 10);
                var scene = root.AddComponent<SceneBootstrapper>();
                var button = new GameObject("Schedule action", typeof(RectTransform), typeof(UnityEngine.UI.Button))
                    .GetComponent<UnityEngine.UI.Button>();
                button.transform.SetParent(root.transform, false);
                new GameObject("Label", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI))
                    .transform.SetParent(button.transform, false);
                var status = new GameObject("Status", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI))
                    .GetComponent<TMPro.TextMeshProUGUI>();
                status.transform.SetParent(root.transform, false);
                var row = typeof(SceneBootstrapper).GetMethod("UpdateScheduleRowAction", flags);
                var item = new ScheduledSession { kind = "online", status = "in_progress", therapist_id = 10, room_code = "ABC123" };
                void Update(bool fresh) => row.Invoke(scene, new object[] { button, status, item, backend, DateTimeOffset.Now, fresh });

                Update(true);
                string liveStatus = status.text;
                Assert.IsTrue(button.gameObject.activeSelf);
                Update(false);
                Assert.IsFalse(button.gameObject.activeSelf);
                Assert.AreNotEqual(liveStatus, status.text);

                Update(true);
                Assert.IsTrue(button.gameObject.activeSelf);
                item.room_code = "";
                Update(true);
                Assert.IsTrue(button.gameObject.activeSelf);
                Assert.AreEqual(Localization.Get("recovery.resume_short"), button.GetComponentInChildren<TMPro.TMP_Text>().text);
                // The host can resume an interrupted room. The other participant cannot watch it.
                item.client_id = 20;
                userId.SetValue(backend, 20);
                Update(true);
                Assert.IsFalse(button.gameObject.activeSelf);
                Assert.AreNotEqual(liveStatus, status.text);
                string pausedStatus = status.text;
                var category = typeof(SceneBootstrapper).GetMethod("ScheduleCategory", flags);
                Assert.AreEqual(1, category.Invoke(scene, new object[] { item }));

                item.ended_at = "2026-12-01T12:31:00+08:00";
                Update(true);
                Assert.IsFalse(button.gameObject.activeSelf);
                Assert.AreEqual(2, category.Invoke(scene, new object[] { item }));
                Assert.AreNotEqual(pausedStatus, status.text);
            }
            finally
            {
                userId.SetValue(backend, formerUserId);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void EndedSessionAndExpiredTestOfferNoLiveActions()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var canEnd = typeof(SceneBootstrapper).GetMethod("CanEndScheduledSession", flags);
            var canWatch = typeof(SceneBootstrapper).GetMethod("CanWatchSchedule", flags);
            var hasEnded = typeof(SceneBootstrapper).GetMethod("ScheduleHasEnded", flags);
            var now = DateTimeOffset.Now;
            var item = new ScheduledSession
            {
                kind = "online", status = "in_progress", room_code = "XYZ123", therapist_id = 1, client_id = 2
            };
            Assert.IsTrue((bool)canEnd.Invoke(null, new object[] { item, 1 }));
            Assert.IsFalse((bool)canEnd.Invoke(null, new object[] { item, 2 }));
            item.room_code = "";
            Assert.IsTrue((bool)canEnd.Invoke(null, new object[] { item, 1 }));
            item.status = "completed";
            Assert.IsTrue((bool)hasEnded.Invoke(null, new object[] { item, now }));
            Assert.IsFalse((bool)canEnd.Invoke(null, new object[] { item, 1 }));
            Assert.IsFalse((bool)canWatch.Invoke(null, new object[] { item, 2 }));

            item.kind = "test";
            item.status = "in_progress";
            item.test_live = true;
            item.deadline = now.AddMinutes(-1).ToString("o");
            Assert.IsTrue((bool)hasEnded.Invoke(null, new object[] { item, now }));
            Assert.IsFalse((bool)canEnd.Invoke(null, new object[] { item, 1 }));
            Assert.IsFalse((bool)canWatch.Invoke(null, new object[] { item, 1 }));
        }

        [Test]
        public void ScheduleRowsDistinguishTestAndLiveSessionWithDifferentIcons()
        {
            var root = new GameObject("Schedule types", typeof(RectTransform));
            try
            {
                var scene = root.AddComponent<SceneBootstrapper>();
                var addType = typeof(SceneBootstrapper).GetMethod("AddScheduleType",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                addType.Invoke(scene, new object[] { root.transform, true });
                addType.Invoke(scene, new object[] { root.transform, false });
                Assert.AreEqual(Sandplay.UI.RecordSearchGlyph.Kind.Tray,
                    root.transform.Find("TestIcon").GetComponent<Sandplay.UI.RecordSearchGlyph>().Icon);
                Assert.AreEqual(Sandplay.UI.MeetingHudGlyph.Kind.Camera,
                    root.transform.Find("LiveSessionIcon").GetComponent<Sandplay.UI.MeetingHudGlyph>().Icon);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase("accepted", true, false)]
        [TestCase("completed", false, false)]
        [TestCase("completed", true, true)]
        public void SavedTestTableRequiresAFinalSubmission(string status, bool hasSubmission, bool expected)
        {
            var method = typeof(SceneBootstrapper).GetMethod("HasFinalTestTable", BindingFlags.Static | BindingFlags.NonPublic);
            var item = new ScheduledSession { status = status, has_submission = hasSubmission };
            Assert.AreEqual(expected, method.Invoke(null, new object[] { item }));
        }

        [Test]
        public void FinalUploadQueueKeepsTheExactSnapshotAndRotatesPastDamagedFiles()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var queue = new TestSubmissionOutbox(root, 7, "test-backend");
                const string damaged = "00000000-0000-0000-0000-000000000001";
                const string first = "00000000-0000-0000-0000-000000000002";
                const string second = "00000000-0000-0000-0000-000000000003";
                queue.Enqueue(first, "First", "{\"Objects\":[]}");
                queue.Enqueue(second, "Second", "{\"Objects\":[1]}");
                System.IO.File.WriteAllText(System.IO.Path.Combine(root, "TestSubmissions", damaged+".json"), "incomplete");
                Assert.AreEqual(first, queue.First().Id);
                Assert.AreEqual(second, queue.First(first).Id);
                Assert.AreEqual(first, queue.First(second).Id);
                Assert.Throws<System.IO.InvalidDataException>(()=>queue.ConfirmDigest(first, queue.Read(second).Checksum));
                Assert.IsNotNull(queue.Read(first));
                queue.ConfirmDigest(first, queue.Read(first).Checksum.ToLowerInvariant());
                Assert.IsTrue(queue.Confirmed(first));
                Assert.AreEqual(second, queue.First(first).Id);
            }
            finally { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); }
        }

        [TestCase(390)]
        [TestCase(1280)]
        public void TestWatchBadgeHasTheTherapistIdentityAndOnlyAMicrophone(int width)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var root = new GameObject("Test watch HUD", typeof(RectTransform), typeof(Canvas));
            try
            {
                ((RectTransform)root.transform).sizeDelta = new Vector2(width, 760);
                var scene = root.AddComponent<SceneBootstrapper>();
                typeof(SceneBootstrapper).GetField("_sandboxUI", flags).SetValue(scene, root);
                var item = new ScheduledSession { id = Guid.NewGuid().ToString(), therapist_id = 42,
                    therapist_name = "Test Therapist", therapist_avatar_url = "https://example.test/photo.png" };
                var badge = (GameObject)typeof(SceneBootstrapper).GetMethod("CreateTestWatchBadge", flags)
                    .Invoke(scene, new object[] { item });
                Assert.IsFalse(badge.activeSelf);
                var dock = (RectTransform)badge.transform;
                Assert.AreEqual(new Vector2(.5f, 0), dock.anchorMin);
                Assert.AreEqual(dock.anchorMin, dock.anchorMax);
                Assert.AreEqual(12, dock.anchoredPosition.y);
                Assert.That(badge.GetComponent<Sandplay.UI.MeetingDock>(), Is.Not.Null);
                Assert.IsNotNull(badge.GetComponentInChildren<Sandplay.UI.AccountAvatar>(true));
                Assert.IsTrue(Array.Exists(badge.GetComponentsInChildren<TMPro.TMP_Text>(true), label => label.text == item.therapist_name));
                var buttons = badge.GetComponentsInChildren<UnityEngine.UI.Button>(true);
                Assert.AreEqual(1, buttons.Length);
                Assert.IsNotNull(buttons[0].GetComponent<Sandplay.UI.ScheduledTestVoiceControls>());
                Assert.IsFalse(buttons[0].interactable);
                badge.SetActive(true);
                var controls = (RectTransform)dock.Find("Controls");
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(controls);
                typeof(Sandplay.UI.MeetingDock).GetMethod("LateUpdate", flags).Invoke(badge.GetComponent<Sandplay.UI.MeetingDock>(), null);
                Assert.That(dock.rect.width, Is.GreaterThanOrEqualTo(UnityEngine.UI.LayoutUtility.GetPreferredWidth(controls)));
                Assert.That(((RectTransform)buttons[0].transform).rect.height, Is.GreaterThanOrEqualTo(48));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test] public void FinalTestUploadSurvivesRestartAndNeedsExactCloudConfirmation()
        {
            string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            string id=Guid.NewGuid().ToString("D");
            try
            {
                var first=new TestSubmissionOutbox(root,7,"test-backend");
                first.Enqueue(id,"Final test","{\"Objects\":[]}");
                var restarted=new TestSubmissionOutbox(root,7,"test-backend");
                Assert.AreEqual("{\"Objects\":[]}",restarted.First().Snapshot);
                Assert.Throws<InvalidOperationException>(()=>restarted.Enqueue(id,"Final test","{}"));
                Assert.Throws<System.IO.InvalidDataException>(()=>restarted.Confirm(id,"{}"));
                Assert.IsNotNull(restarted.Read(id));
                restarted.Confirm(id,"{\"Objects\":[]}");
                var confirmed=new TestSubmissionOutbox(root,7,"test-backend");
                Assert.IsTrue(confirmed.Confirmed(id));
                Assert.IsNull(confirmed.First());
            }
            finally {if(System.IO.Directory.Exists(root))System.IO.Directory.Delete(root,true);}
        }

        [Test] public void PendingFinalUploadRejectsOtherAccountsAndPreservesDamagedFiles()
        {
            string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            string id=Guid.NewGuid().ToString("D");
            try
            {
                var outbox=new TestSubmissionOutbox(root,7,"test-backend");
                outbox.Enqueue(id,"Final test","{}");
                Assert.Throws<System.IO.InvalidDataException>(()=>new TestSubmissionOutbox(root,8,"test-backend").First());
                Assert.Throws<System.IO.InvalidDataException>(()=>new TestSubmissionOutbox(root,7,"other-backend").First());
                string path=System.IO.Path.Combine(root,"TestSubmissions",id+".json");
                System.IO.File.Copy(path,path+".bak");
                System.IO.File.WriteAllText(path,"damaged");
                Assert.AreEqual("{}",outbox.Read(id).Snapshot);
                System.IO.File.WriteAllText(path+".bak","damaged");
                Assert.Throws<System.IO.InvalidDataException>(()=>outbox.First());
                Assert.IsTrue(System.IO.File.Exists(path));
            }
            finally {if(System.IO.Directory.Exists(root))System.IO.Directory.Delete(root,true);}
        }

        [TestCase(300.0, "00:05:00", false)]
        [TestCase(60.0, "00:01:00", false)]
        [TestCase(59.0, "00:00:59", true)]
        [TestCase(0.0, "00:00:00", true)]
        public void ScheduledTestTimerCountsDownAndTurnsRedBelowOneMinute(double seconds, string expected, bool urgent)
        {
            Assert.AreEqual(expected, Sandplay.UI.LiveSessionTimer.FormatRemaining(seconds));
            Assert.AreEqual(urgent, Sandplay.UI.LiveSessionTimer.CountdownIsUrgent(seconds));
        }

        [Test] public void DeepLinkAcceptsOnlyScheduleUUID()
        {
            string id=Guid.NewGuid().ToString();
            Assert.IsTrue(ScheduleDeepLinks.TryParse("sandtray://schedule/"+id,out var result));Assert.AreEqual(id,result);
            foreach(var value in new[]{"https://evil.test/"+id,"sandtray://other/"+id,"sandtray://schedule/not-an-id","sandtray://schedule/"+id+"?token=x","sandtray://schedule/"+id+"/extra"})
                Assert.IsFalse(ScheduleDeepLinks.TryParse(value,out _));
        }
        [Test] public void ProposalSendsPlannedDurationAndLocalOffset()
        {
            var body=new ScheduleProposal{id=Guid.NewGuid().ToString(),client_code=Guid.NewGuid().ToString(),starts_at="2026-12-01T10:00:00+08:00",utc_offset_minutes=480};
            string json=JsonUtility.ToJson(body);
            StringAssert.Contains("\"duration_minutes\":60",json);StringAssert.Contains("+08:00",json);
        }

        [Test]
        public void PlannedEndControlUpdatesWhenDurationOrStartChanges()
        {
            var root = new GameObject("Schedule duration", typeof(RectTransform));
            try
            {
                var scene = root.AddComponent<SceneBootstrapper>();
                var start = new DateTime(2026, 12, 18, 10, 0, 0);
                int minutes = 60;
                object[] args = { root.transform, (Func<DateTime>)(() => start), minutes,
                    (Action<int>)(value => minutes = value), null };
                var method = typeof(SceneBootstrapper).GetMethod("LiveScheduleDuration", BindingFlags.Instance | BindingFlags.NonPublic);
                var row = (RectTransform)method.Invoke(scene, args);
                var label = row.GetComponentInChildren<TMPro.TMP_Text>();
                StringAssert.Contains("11:00", label.text);
                foreach (var button in row.GetComponentsInChildren<Button>())
                    if (button.GetComponentInChildren<TMPro.TMP_Text>().text == "+") button.onClick.Invoke();
                Assert.AreEqual(65, minutes);
                StringAssert.Contains("11:05", label.text);
                start = start.AddHours(1);
                ((Action)args[4])();
                StringAssert.Contains("12:05", label.text);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test] public void ScheduledRoomActionContainsOnlyActionAndRoomCode()
        {
            var body=new ScheduleAction{action="start",room_code="ABC123"};
            string json=JsonUtility.ToJson(body);
            StringAssert.Contains("\"action\":\"start\"",json);
            StringAssert.Contains("\"room_code\":\"ABC123\"",json);
            StringAssert.DoesNotContain("client",json);
        }

        [Test] public void TherapistCanStartFifteenMinutesBeforeAppointment()
        {
            var method=typeof(SceneBootstrapper).GetMethod("ScheduleCanStart",
                BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
            const string start="2026-12-01T10:00:00+08:00";
            Assert.IsFalse((bool)method.Invoke(null,new object[]{start,
                DateTimeOffset.Parse("2026-12-01T09:44:59+08:00")}));
            Assert.IsTrue((bool)method.Invoke(null,new object[]{start,
                DateTimeOffset.Parse("2026-12-01T09:45:00+08:00")}));
        }

        [Test] public void ScheduleRowStartRequiresTheHostingTherapistAndAReadyOnlineSession()
        {
            var method = typeof(SceneBootstrapper).GetMethod("CanStartScheduleFromList",
                BindingFlags.Static | BindingFlags.NonPublic);
            var start = DateTimeOffset.Parse("2026-12-01T10:00:00+08:00");
            var item = new ScheduledSession { kind = "online", status = "accepted",
                therapist_id = 1, client_id = 2, starts_at = start.ToString("o") };
            bool CanStart(int viewer, DateTimeOffset now) => (bool)method.Invoke(null, new object[] { item, viewer, now });

            Assert.IsFalse(CanStart(1, start.AddMinutes(-16)));
            Assert.IsTrue(CanStart(1, start.AddMinutes(-15)));
            Assert.IsFalse(CanStart(2, start));
            item.status = "in_progress";
            Assert.IsFalse(CanStart(1, start));
            item.status = "accepted";
            item.kind = "test";
            Assert.IsFalse(CanStart(1, start));
        }

        [Test] public void ScheduledBoardPickerNeverOffersAnotherClientsBoard()
        {
            var method=typeof(SceneBootstrapper).GetMethod("BoardMatchesSchedule",
                BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
            var personal=new ScheduledSession{client_id=7};
            Assert.IsTrue((bool)method.Invoke(null,new object[]{new SessionListEntry{ClientId="mine"},personal,"mine"}));
            Assert.IsFalse((bool)method.Invoke(null,new object[]{new SessionListEntry{ClientId="other"},personal,"mine"}));
            var organization=new ScheduledSession{organization_id="org",organization_client_id="client"};
            Assert.IsTrue((bool)method.Invoke(null,new object[]{new SessionListEntry{OrganizationId="org",OrganizationClientId="client"},organization,null}));
            Assert.IsFalse((bool)method.Invoke(null,new object[]{new SessionListEntry{OrganizationId="org",OrganizationClientId="other"},organization,null}));
        }

        [Test] public void SchedulesBelongToPrimarySidebarNavigation()
        {
            var method=typeof(SceneBootstrapper).GetMethod("IsPrimaryHomeSection",BindingFlags.Static|BindingFlags.NonPublic);
            Assert.IsTrue((bool)method.Invoke(null,new object[]{"schedules"}));
            Assert.IsFalse((bool)method.Invoke(null,new object[]{"boards"}));
            Assert.IsFalse((bool)method.Invoke(null,new object[]{"replays"}));
        }

        [Test] public void ScheduleListIsAFullSidebarPageWithoutDialogSubtitle()
        {
            var root=new GameObject("ScheduleNavigation",typeof(RectTransform));
            try
            {
                var scene=root.AddComponent<SceneBootstrapper>();
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                typeof(SceneBootstrapper).GetField("_mainMenuPanel",flags).SetValue(scene,root);
                typeof(SceneBootstrapper).GetMethod("BuildSchedulesPage",flags).Invoke(scene,null);
                var page=(GameObject)typeof(SceneBootstrapper).GetField("_schedulesPage",flags).GetValue(scene);
                Assert.Greater(page.GetComponent<RectTransform>().anchorMin.x,0f);
                Assert.IsNotNull(page.transform.Find("ScheduleList"));
                foreach(var text in page.GetComponentsInChildren<TMPro.TMP_Text>(true))
                    StringAssert.DoesNotContain("Upcoming sessions and requests",text.text);
                Assert.IsNull(root.transform.Find("ClientDialog"));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
    }
}
