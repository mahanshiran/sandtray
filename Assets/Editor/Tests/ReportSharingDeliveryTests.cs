using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sandplay.Core;
using Sandplay.Data;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Sandplay.Tests
{
    public class ReportSharingDeliveryTests
    {
        private BoardAutoSaveTests fixture;
        private GameObject root;
        private ReportDeliveryClient delivery;
        private FriendsClient friends;
        private object oldTransport;
        private string oldRole;
        private Dictionary<string,string> prefs=new Dictionary<string,string>();
        private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
        [SetUp] public void SetUp()
        {
            fixture=new BoardAutoSaveTests();fixture.SetUp();
            oldRole=BackendClient.Instance.UserType;
            typeof(BackendClient).GetProperty("UserType").SetValue(BackendClient.Instance,"psychologist");
            string prefix="shared_reports_"+BackendClient.Instance.UserId+"_";
            foreach(var suffix in new[]{"queue","recipients_Test board","revision_delivery-report"})
            {
                string key=prefix+suffix;prefs[key]=PlayerPrefs.HasKey(key)?PlayerPrefs.GetString(key):null;
                // Revision is an integer; this unique test report does not use an existing real report ID.
                if(suffix=="revision_delivery-report") Assert.IsFalse(PlayerPrefs.HasKey(key));
                PlayerPrefs.DeleteKey(key);
            }
            friends=FriendsClient.Instance;oldTransport=typeof(FriendsClient).GetField("TestTransport",Flags).GetValue(friends);
            root=new GameObject("ReportDeliveryPrivacyTest");delivery=root.AddComponent<ReportDeliveryClient>();
            delivery.EnsureAccount();delivery.Configure("Test board",new ReportRecipients{owner_code="AAAAAA",client_code="BBBBBB"});
        }
        [TearDown] public void TearDown()
        {
            typeof(FriendsClient).GetField("TestTransport",Flags).SetValue(friends,oldTransport);
            UnityEngine.Object.DestroyImmediate(root);
            foreach(var pair in prefs) {if(pair.Value==null)PlayerPrefs.DeleteKey(pair.Key);else PlayerPrefs.SetString(pair.Key,pair.Value);}
            PlayerPrefs.Save();
            typeof(BackendClient).GetProperty("UserType").SetValue(BackendClient.Instance,oldRole);
            fixture.TearDown();
        }
        [Test] public void NetworkPayloadExcludesPrivateAndUnreviewedAIAndAcknowledgmentDrainsQueue()
        {
            int publications=0;
            Action<string,object,Action<string>,Action<string>> transport=(path,body,ok,fail)=>
            {
                if(path=="reports/publish/")
                {
                    publications++;var payload=(ReportPublication)body;
                    StringAssert.Contains("Public observation",payload.text);
                    StringAssert.DoesNotContain("PRIVATE",payload.text);StringAssert.DoesNotContain("AI draft",payload.text);
                    ok(JsonUtility.ToJson(new SharedReportInfo{revision=1,text=payload.text}));
                }
                else if(path=="notifications/")ok("{\"items\":[],\"unread\":0}");
                else Assert.Fail("Unexpected request: "+path);
            };
            typeof(FriendsClient).GetField("TestTransport",Flags).SetValue(friends,transport);
            var report=new AnalysisReport{ReportId="delivery-report",Source="manual",ResultText="PRIVATE full report",Sections=new ReportSections{Observations="Public observation",PractitionerNotes="PRIVATE",AIReflection="AI draft"}};
            SessionManager.Instance.AppendAnalysisReport("Test board",report);
            delivery.Queue("Test board",report);
            var sendNext = typeof(ReportDeliveryClient).GetMethod("SendNext",Flags);
            sendNext.Invoke(delivery,new object[] { false });
            Assert.AreEqual(1,publications);Assert.AreEqual(0,delivery.PendingCount);
            sendNext.Invoke(delivery,new object[] { false });
            Assert.AreEqual(1,publications);
        }

        [TestCase(false, 1000, 850)]
        [TestCase(true, 1000, 850)]
        [TestCase(true, 390, 780)]
        public void UnassignedBoardSendReviewRequiresAnExplicitlySelectedEmail(bool fromReportList, int width, int height)
        {
            var manager = SessionManager.Instance;
            manager.AssignClient("Test board", "");
            var report = new AnalysisReport
            {
                ReportId = "local-delivery-review", Source = "manual", ResultText = "Public observations",
                Sections = new ReportSections { Observations = "Public observations", PractitionerNotes = "Private notes" }
            };
            Assert.That(manager.AppendAnalysisReport("Test board", report), Is.True);

            var canvas = new GameObject("LocalReportDelivery", typeof(RectTransform), typeof(Canvas));
            canvas.transform.SetParent(root.transform, false);
            canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            var scene = canvas.AddComponent<SceneBootstrapper>();
            typeof(SceneBootstrapper).GetField("_safeArea", Flags).SetValue(scene, canvas);
            var statusObject = new GameObject("Status", typeof(RectTransform), typeof(TextMeshProUGUI));
            statusObject.transform.SetParent(canvas.transform, false);
            var status = statusObject.GetComponent<TMP_Text>();

            JObject sent = null;
            Action<string, object, Action<string>, Action<string>> transport = (path, body, success, fail) =>
            {
                if (path == "reports/deliver/")
                {
                    sent = JObject.Parse(JsonUtility.ToJson(body));
                    success("{\"deliveries\":[{\"status\":\"sent\",\"email\":\"reviewer@example.com\"}]}");
                }
                else Assert.Fail("Unexpected request: " + path);
            };
            typeof(FriendsClient).GetField("TestTransport", Flags).SetValue(friends, transport);
            Transform card;
            if (fromReportList)
            {
                typeof(SceneBootstrapper).GetMethod("AddBoardReportRow", Flags).Invoke(scene,
                    new object[] { canvas.transform, "Test board", report, status, "Test report", "Local", true });
                var view = canvas.GetComponentsInChildren<Button>().Single(item =>
                    item.GetComponentInChildren<TMP_Text>().text == Localization.Get("report.view"));
                view.onClick.Invoke();
                card = canvas.transform.Find("ClientDialog/Card");
            }
            else
            {
                card = (Transform)typeof(SceneBootstrapper).GetMethod("ClientDialog", Flags)
                    .Invoke(scene, new object[] { "Send", 720f, 680f });
                var buttonObject = new GameObject("Open", typeof(RectTransform), typeof(Button));
                buttonObject.transform.SetParent(card, false);
                typeof(SceneBootstrapper).GetMethod("SendSavedReportToClient", Flags).Invoke(scene,
                    new object[] { "Test board", report, buttonObject.GetComponent<Button>(), status, null });
            }
            var overlay = card.Find(fromReportList ? "ReportDocument/ReportRecipientReview" : "ReportRecipientReview");
            Assert.That(overlay, Is.Not.Null);
            var preview = overlay.Find("ReportToSend");
            Assert.That(preview.GetComponent<Sandplay.UI.RichReportEditor>().Value.readOnly, Is.True);
            if (fromReportList)
            {
                var sidebar = (RectTransform)overlay.Find("Recipients");
                if (width < 720) Assert.That(sidebar.anchorMin.x, Is.Zero);
                else Assert.That(sidebar.anchorMin.x, Is.GreaterThan(0));
                Assert.That(((RectTransform)sidebar.Find("RecipientList")).rect.height, Is.GreaterThan(0));
            }
            Button FindButton(Transform parent, string name) => parent.GetComponentsInChildren<Button>().Single(item => item.name == name);
            var send = FindButton(overlay, "report.send");
            var add = FindButton(overlay, "report.add_recipient");
            Assert.That(send.interactable, Is.False);
            Assert.That(add.interactable, Is.True);
            add.onClick.Invoke();
            var addDialog = overlay.Find("AddReportRecipientDialog");
            addDialog.GetComponentInChildren<TMP_InputField>().text = "reviewer@example.com";
            FindButton(addDialog, "report.add_recipient").onClick.Invoke();
            Assert.That(send.interactable, Is.True);
            var recipient = overlay.GetComponentInChildren<Toggle>();
            recipient.isOn = false;
            Assert.That(send.interactable, Is.False);
            recipient.isOn = true;
            send.onClick.Invoke();
            Assert.That(sent, Is.Not.Null);
            Assert.That((bool)sent["standalone"], Is.True);
            Assert.That(sent["additional_emails"].Values<string>(), Is.EqualTo(new[] { "reviewer@example.com" }));
            Assert.That((string)sent["text"], Does.Contain("Public observations").And.Not.Contain("Private notes"));
            if (fromReportList)
            {
                FindButton(overlay, "report.close_view").onClick.Invoke();
                Assert.That(canvas.transform.Find("ClientDialog"), Is.Null);
            }
        }

        [TestCase("live_report", "done", 1000, false)]
        [TestCase("test", "done", 390, true)]
        [TestCase("live_report", "pending", 320, true)]
        [TestCase("test", "pending", 1000, false)]
        public void SessionReportRowsFitTheAvailableActions(string kind, string state, int width, bool stacked)
        {
            var canvas = new GameObject("CompletedReportActions", typeof(RectTransform), typeof(Canvas));
            canvas.transform.SetParent(root.transform, false);
            canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(width, 780);
            var scene = canvas.AddComponent<SceneBootstrapper>();
            typeof(SceneBootstrapper).GetField("_mainMenuPanel", Flags).SetValue(scene, canvas);
            typeof(SceneBootstrapper).GetField("_therapistReportList", Flags).SetValue(scene, canvas.transform);
            typeof(SceneBootstrapper).GetMethod("AddScheduledReportWorkRow", Flags).Invoke(scene, new object[]
            {
                new ScheduledSession { kind = kind, report_state = state, id = Guid.NewGuid().ToString(), client_name = "Client" },
            });
            var row = (RectTransform)canvas.transform.Find("ReportWork");
            row.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 82);
            var layout = row.GetComponent("WorkspaceLayout");
            layout.GetType().GetMethod("Apply", Flags).Invoke(layout, null);
            var actions = row.GetComponentsInChildren<Button>();
            string write = FriendsClient.Text("Write report", "撰写报告");
            string delete = Localization.Get("reports.delete");
            if (state == "done")
                CollectionAssert.AreEqual(new[] { Localization.Get("report.view"), write, delete },
                    actions.Select(button => button.GetComponentInChildren<TMP_Text>().text));
            else
                CollectionAssert.AreEquivalent(kind == "live_report" ? new[] { delete, write } : new[] { write },
                    actions.Select(button => button.GetComponentInChildren<TMP_Text>().text));
            Assert.That(actions.All(button => button.interactable), Is.True);
            float previousRight = -width;
            foreach (var action in actions.OrderBy(button => ((RectTransform)button.transform).offsetMin.x))
            {
                var rect = (RectTransform)action.transform;
                var label = action.GetComponentInChildren<TMP_Text>();
                label.ForceMeshUpdate();
                float expectedHeight = width <= 390 ? 24 : 30;
                Assert.That(rect.rect.height, Is.EqualTo(expectedHeight));
                Assert.That(rect.rect.width, Is.InRange(44f, 125f));
                Assert.That(rect.offsetMin.x, Is.GreaterThan(previousRight));
                Assert.That(rect.offsetMax.y, Is.EqualTo((stacked ? -91f : -41f) + expectedHeight * .5f));
                Assert.That(label.isTextTruncated, Is.False);
                Assert.That(rect.rect.height - action.image.raycastPadding.y - action.image.raycastPadding.w,
                    Is.GreaterThanOrEqualTo(44));
                previousRight = rect.offsetMax.x;
            }
        }

        [Test]
        public void CompletedLiveWriterUsesTheSharedPdfAndRecipientPanels()
        {
            var canvas = new GameObject("LiveReportActions", typeof(RectTransform), typeof(Canvas));
            canvas.transform.SetParent(root.transform, false);
            canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(1000, 850);
            var scene = canvas.AddComponent<SceneBootstrapper>();
            typeof(SceneBootstrapper).GetField("_safeArea", Flags).SetValue(scene, canvas);
            var type = typeof(SceneBootstrapper).GetNestedType("LiveReport", BindingFlags.NonPublic);
            var report = JsonUtility.FromJson("{\"id\":\"4ae363c1-8168-485b-ade3-26a345556d23\",\"report_state\":\"done\"," +
                "\"report_revision\":1,\"text\":\"Saved live report\",\"rich_html\":\"<p>Saved live report</p>\"}", type);
            var stopping = typeof(UnityRequestLifetime).GetProperty("IsStopping");
            var wasStopping = stopping.GetValue(null);
            try
            {
                stopping.SetValue(null, true);
                typeof(SceneBootstrapper).GetMethod("ShowLiveSessionReportEditor", Flags).Invoke(scene, new[] { report, null });
                var card = canvas.transform.Find("ClientDialog/Card");
                Assert.That(card.Find("manual.save").GetComponent<Button>().interactable, Is.True);
                card.Find("report.export").GetComponent<Button>().onClick.Invoke();
                var pdf = card.Find("Live report confirmation");
                Assert.That(pdf.Find("FormattedPdfPreview"), Is.Not.Null);
                pdf.Find("dialog.cancel").GetComponent<Button>().onClick.Invoke();

                card.Find("report.send").GetComponent<Button>().onClick.Invoke();
                var review = card.Find("ReportRecipientReview");
                Assert.That(review.Find("ReportToSend").GetComponent<Sandplay.UI.RichReportEditor>().Value.readOnly, Is.True);
                Assert.That(review.Find("Recipients/report.add_recipient").GetComponent<Button>().interactable, Is.True);
                Assert.That(review.Find("Recipients/report.send").GetComponent<Button>().interactable, Is.False);
            }
            finally { stopping.SetValue(null, wasStopping); }
        }
    }
}
