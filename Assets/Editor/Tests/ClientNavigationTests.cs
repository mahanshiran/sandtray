using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Sandplay.Core;

namespace Sandplay.Tests
{
    public class ClientNavigationTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject root;
        private SceneBootstrapper bootstrap;
        private BackendClient client;
        private string oldToken, oldType;
        private Dictionary<string, GameObject> nav;
        private void SetAccount(string type, bool loggedIn = true)
        {
            typeof(BackendClient).GetProperty("UserType").SetValue(client, type);
            typeof(BackendClient).GetProperty("AccessToken").SetValue(client, loggedIn ? "test-only-not-sent" : "");
        }
        private void Refresh() => typeof(SceneBootstrapper).GetMethod("RefreshAccountSettings", Flags).Invoke(bootstrap, null);
        [SetUp]
        public void SetUp()
        {
            client = BackendClient.Instance;
            oldToken = client.AccessToken; oldType = client.UserType;
            root = new GameObject("ClientNavigationTest",typeof(RectTransform),typeof(Canvas));
            bootstrap = root.AddComponent<SceneBootstrapper>();
            typeof(SceneBootstrapper).GetField("_safeArea",Flags).SetValue(bootstrap,root);
            typeof(SceneBootstrapper).GetField("_mainMenuPanel",Flags).SetValue(bootstrap,root);
            nav = (Dictionary<string, GameObject>)typeof(SceneBootstrapper).GetField("_homeNavItems", Flags).GetValue(bootstrap);
            foreach (string key in new[] { "home", "boards", "clients", "organization", "schedules", "multiplayer", "replays", "ai", "objects", "settings" })
            {
                var item = new GameObject(key, typeof(RectTransform)); item.transform.SetParent(root.transform);
                nav[key] = item;
            }
        }
        [TearDown]
        public void TearDown()
        {
            typeof(BackendClient).GetProperty("AccessToken").SetValue(client, oldToken);
            typeof(BackendClient).GetProperty("UserType").SetValue(client, oldType);
            Object.DestroyImmediate(root);
        }
        [Test]
        public void ClientAccountShowsHomeSchedulesAndReportsAndCanOpenSettings()
        {
            var reportsNav = new GameObject("reports", typeof(RectTransform));
            reportsNav.transform.SetParent(root.transform);
            nav["reports"] = reportsNav;
            SetAccount("client"); Refresh();
            foreach (var key in new[] { "home", "boards", "clients", "organization", "schedules", "reports", "multiplayer" })
                Assert.AreEqual(key == "home" || key == "schedules" || key == "reports", nav[key].activeSelf, key);
            typeof(SceneBootstrapper).GetMethod("ShowHomeSection", Flags).Invoke(bootstrap, new object[] { "settings" });
            Assert.AreEqual("settings", typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).GetValue(bootstrap));
            typeof(SceneBootstrapper).GetMethod("ShowHomeSection", Flags).Invoke(bootstrap, new object[] { "boards" });
            Assert.AreEqual("home", typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).GetValue(bootstrap));
        }

        [Test]
        public void ClientReportsOpenInTheMainContentArea()
        {
            SetAccount("client");
            var transport = typeof(FriendsClient).GetField("TestTransport", Flags);
            var service = FriendsClient.Instance;
            var originalTransport = transport.GetValue(service);
            transport.SetValue(service, (System.Action<string,object,System.Action<string>,System.Action<string>>)
                ((path, body, success, failure) => success(path.StartsWith("reports/received/")
                    ? "{\"items\":[{\"table_name\":\"Shared test report\"}]}" : "{}")));
            try
            {
                typeof(SceneBootstrapper).GetMethod("BuildReportsPage", Flags).Invoke(bootstrap, null);
                typeof(SceneBootstrapper).GetMethod("OpenReceivedReports", Flags).Invoke(bootstrap, null);
                Refresh();
                Assert.That(typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).GetValue(bootstrap), Is.EqualTo("reports"));
                Assert.That(root.transform.Find("ClientDialog"), Is.Null);
                var reports = root.transform.Find("ReportsPage/ReceivedReportsPage");
                Assert.That(reports.gameObject.activeInHierarchy, Is.True);
                var row = reports.Find("ReceivedReports/Content/SharedReport");
                Assert.That(row, Is.Not.Null);
                var thumbnail = System.Array.Find(row.GetComponentsInChildren<RectTransform>(true), item => item.name == "ReportThumbnail");
                Assert.That(thumbnail, Is.Not.Null);
                Assert.That(thumbnail.offsetMin.x, Is.GreaterThanOrEqualTo(0));
                Assert.That(thumbnail.rect.size, Is.EqualTo(Vector2.one * 64));
                Assert.That(thumbnail.Find("Icon").gameObject.activeSelf, Is.True);
                typeof(SceneBootstrapper).GetMethod("ShowHomeSection", Flags).Invoke(bootstrap, new object[] { "schedules" });
                Assert.That(reports.gameObject.activeInHierarchy, Is.False);
            }
            finally { transport.SetValue(service, originalTransport); }
        }

        [Test]
        public void ChatBadgeChangesOnTheSchedulePage()
        {
            SetAccount("client");
            typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).SetValue(bootstrap, "schedules");
            var chat = new GameObject("ChatNav", typeof(RectTransform));
            chat.transform.SetParent(root.transform, false);
            var service = FriendsClient.Instance;
            var transport = typeof(FriendsClient).GetField("TestTransport", Flags);
            var originalTransport = transport.GetValue(service);
            try
            {
                int unread = 1;
                transport.SetValue(service, (System.Action<string, object, System.Action<string>, System.Action<string>>)
                    ((path, _, success, failure) => success(path == "heartbeat/" ? "{\"ok\":true}" :
                        JsonUtility.ToJson(new FriendsState
                        {
                            me = new FriendPerson { id = client.UserId },
                            people = new[] { new FriendPerson { id = 15, code = "therapist", user_type = "psychologist",
                                state = "accepted", unread = unread } }
                        }))));
                typeof(SceneBootstrapper).GetMethod("WireChatNavBadge", Flags).Invoke(bootstrap, new object[] { chat.transform, null });
                var badge = chat.GetComponentInChildren<TMPro.TMP_Text>(true);
                service.Refresh();
                Assert.That(badge.text, Is.EqualTo("1"));
                Assert.That(badge.transform.parent.gameObject.activeSelf, Is.True);
                unread = 2;
                service.Refresh();
                Assert.That(badge.text, Is.EqualTo("2"));
                unread = 0;
                service.Refresh();
                Assert.That(badge.transform.parent.gameObject.activeSelf, Is.False);
                Assert.That(typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).GetValue(bootstrap), Is.EqualTo("schedules"));
            }
            finally { transport.SetValue(service, originalTransport); }
        }

        [Test]
        public void OnlyTherapistAccountShowsClients_AndLayoutClosesGap()
        {
            SetAccount("psychologist"); Refresh();
            Assert.IsTrue(nav["clients"].activeSelf);
            Assert.IsFalse(nav["organization"].activeSelf);
            float therapistY = nav["multiplayer"].GetComponent<RectTransform>().anchorMax.y;
            foreach (string type in new[] { "normal", "admin", "" })
            {
                SetAccount(type); Refresh();
                Assert.IsFalse(nav["clients"].activeSelf);
                Assert.IsFalse(nav["organization"].activeSelf);
                Assert.That(nav["multiplayer"].GetComponent<RectTransform>().anchorMax.y, Is.EqualTo(therapistY + .064f).Within(.0001f));
            }
            SetAccount("organization"); Refresh();
            Assert.IsFalse(nav["clients"].activeSelf);
            Assert.IsFalse(nav["organization"].activeSelf);
            Assert.That(nav["multiplayer"].GetComponent<RectTransform>().anchorMax.y, Is.EqualTo(therapistY + .064f).Within(.0001f));
            SetAccount("psychologist", false); Refresh();
            Assert.IsFalse(nav["clients"].activeSelf);
            Assert.IsFalse(nav["organization"].activeSelf);
            SetAccount("psychologist"); Refresh();
            Assert.IsTrue(nav["clients"].activeSelf);
        }
        [Test]
        public void SwitchingToNormalLeavesClients_AndDirectNavigationIsGuarded()
        {
            typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).SetValue(bootstrap, "clients");
            SetAccount("normal"); Refresh();
            Assert.AreEqual("home", typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).GetValue(bootstrap));
            typeof(SceneBootstrapper).GetMethod("ShowHomeSection", Flags).Invoke(bootstrap, new object[] { "clients" });
            Assert.AreEqual("home", typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).GetValue(bootstrap));
        }

        [Test]
        public void OrganizationNavigationRequiresOrganizationAccount()
        {
            SetAccount("organization"); Refresh();
            typeof(SceneBootstrapper).GetMethod("ShowHomeSection", Flags).Invoke(bootstrap, new object[] { "organization" });
            Assert.AreEqual("home", typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).GetValue(bootstrap));

            SetAccount("psychologist"); Refresh();
            Assert.IsFalse(nav["organization"].activeSelf);
            Assert.AreEqual("home", typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).GetValue(bootstrap));
            typeof(SceneBootstrapper).GetMethod("ShowHomeSection", Flags).Invoke(bootstrap, new object[] { "organization" });
            Assert.AreEqual("home", typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).GetValue(bootstrap));
        }

        [Test]
        public void OnlyTherapistAccountsCanMoveBoardsToClients()
        {
            var method=typeof(SceneBootstrapper).GetMethod("BoardClientMoveAvailable",BindingFlags.Static|BindingFlags.NonPublic);
            Assert.IsTrue((bool)method.Invoke(null,new object[]{"psychologist"}));
            foreach(string type in new[]{"normal","admin","personal",""})
                Assert.IsFalse((bool)method.Invoke(null,new object[]{type}));
            Assert.IsFalse((bool)method.Invoke(null,new object[]{null}));
        }

        [Test]
        public void PersonalBoardOverflowOmitsMoveActionAndUsesCompactHeight()
        {
            var card=new GameObject("BoardCard",typeof(RectTransform));
            card.transform.SetParent(root.transform,false);
            card.GetComponent<RectTransform>().sizeDelta=new Vector2(300,180);
            var more=new GameObject("Btn_More",typeof(RectTransform));
            more.transform.SetParent(card.transform,false);
            var toggle=typeof(SceneBootstrapper).GetMethod("ToggleBoardOverflowMenu",Flags);

            SetAccount("normal");
            toggle.Invoke(bootstrap,new object[]{card.transform,"Board","Board","Board"});
            var personal=(GameObject)typeof(SceneBootstrapper).GetField("_openBoardOverflowMenu",Flags).GetValue(bootstrap);
            var personalMenu=personal.transform.Find("Menu");
            Assert.IsNull(personalMenu.Find("MoveClient"));
            Assert.AreEqual(245f,((RectTransform)personalMenu).sizeDelta.y);

            SetAccount("psychologist");
            toggle.Invoke(bootstrap,new object[]{card.transform,"BoardTherapist","BoardTherapist","BoardTherapist"});
            var therapist=(GameObject)typeof(SceneBootstrapper).GetField("_openBoardOverflowMenu",Flags).GetValue(bootstrap);
            var therapistMenu=therapist.transform.Find("Menu");
            Assert.IsNotNull(therapistMenu.Find("MoveClient"));
            Assert.AreEqual(300f,((RectTransform)therapistMenu).sizeDelta.y);
        }

        [TestCase(900, 740)]
        [TestCase(480, 820)]
        public void ClientFormShowsEveryReceiverErrorAndKeepsTheFooterError(int width, int height)
        {
            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            root.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            var profile = new Sandplay.Data.ClientRecord { Name = "Test client", Email = "test@example.com" };
            typeof(SceneBootstrapper).GetMethod("ShowAuthorizedClientEditor", Flags)
                .Invoke(bootstrap, new object[] { profile, null, true });
            var card = root.transform.Find("ClientDialog/Card");
            var viewport = (RectTransform)card.Find("ProfileForm");
            var heading = card.GetComponentInChildren<TMPro.TMP_Text>();
            Assert.That(heading.text, Is.EqualTo(Localization.Get("clients.profile")));
            Assert.That(viewport.anchorMax.y, Is.EqualTo(1));
            Assert.That(viewport.offsetMax.y, Is.EqualTo(width < height ? -62f : -56f).Within(.01f));
            Assert.That(viewport.offsetMax.y, Is.LessThan(heading.rectTransform.offsetMin.y));
            var fields = card.Find("ProfileForm/Content/ReportResultReceiver/ReceiverFields");
            var submit = card.Find("clients.save").GetComponent<UnityEngine.UI.Button>();
            var footer = card.Find("ProfileError").GetComponent<TMPro.TMP_Text>();
            var errors = new[] { "clients.invalid_receiver_name", "clients.invalid_receiver_email",
                "clients.invalid_receiver_phone", "clients.invalid_receiver_relationship" };

            submit.onClick.Invoke();
            Assert.IsTrue(submit.interactable);
            Assert.IsFalse(submit.transform.Find("Spinner").gameObject.activeSelf);
            foreach (string key in errors)
                Assert.AreEqual(Localization.Get(key), fields.Find(key).GetComponent<TMPro.TMP_Text>().text);
            Assert.AreEqual(Localization.Get(errors[0]), footer.text);
            var firstError = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, fields.Find(errors[0]));
            Assert.That(firstError.min.y, Is.GreaterThanOrEqualTo(viewport.rect.yMin - 1f));
            Assert.That(firstError.max.y, Is.LessThanOrEqualTo(viewport.rect.yMax + 1f));

            var receiverName = fields.GetComponentInChildren<TMPro.TMP_InputField>();
            receiverName.text = "Test receiver";
            Assert.IsEmpty(fields.Find(errors[0]).GetComponent<TMPro.TMP_Text>().text);
            Assert.AreEqual(Localization.Get(errors[1]), footer.text);

            fields.parent.Find("ClientSelfToggle").GetComponent<UnityEngine.UI.Toggle>().isOn = true;
            Assert.IsFalse(fields.gameObject.activeSelf);
            Assert.IsEmpty(footer.text);

            var profileFields = card.Find("ProfileForm/Content/Fields");
            foreach (var input in profileFields.GetComponentsInChildren<TMPro.TMP_InputField>())
            {
                if (input.text == profile.Name) input.text = "";
                if (input.text == profile.Email) input.text = "invalid-email";
            }
            foreach (string key in new[] { "clients.invalid_name", "clients.invalid_email" })
                Assert.AreEqual(Localization.Get(key), profileFields.Find(key).GetComponent<TMPro.TMP_Text>().text);
            Assert.AreEqual(Localization.Get("clients.invalid_name"), footer.text);
        }

        [Test]
        public void ClientSaveShowsProgressAndRestoresButtonAfterFailure()
        {
            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            root.GetComponent<RectTransform>().sizeDelta = new Vector2(900, 740);
            var profile = new Sandplay.Data.ClientRecord
            {
                Name = "Test client", Email = "test@example.com",
                ReportReceiver = new Sandplay.Data.ClientReportReceiver { ClientSelf = true }
            };
            typeof(SceneBootstrapper).GetMethod("ShowAuthorizedClientEditor", Flags)
                .Invoke(bootstrap, new object[] { profile, null, true });
            var card = root.transform.Find("ClientDialog/Card");
            var submit = card.Find("clients.save").GetComponent<UnityEngine.UI.Button>();
            var spinner = submit.transform.Find("Spinner").gameObject;
            var caption = submit.GetComponentInChildren<TMPro.TMP_Text>();
            bool showedProgress = false;
            int attempts = 0;
            const string failure = "Test save failed.";
            var store = new Sandplay.Data.ClientRecordStore(System.IO.Path.GetTempPath(), () =>
            {
                attempts++;
                showedProgress = spinner.activeSelf && !submit.interactable &&
                    caption.text == Localization.Get("clients.saving");
                submit.onClick.Invoke();
                throw new System.IO.IOException(failure);
            });
            typeof(SceneBootstrapper).GetField("_clientStore", Flags).SetValue(bootstrap, store);

            submit.onClick.Invoke();

            Assert.IsTrue(showedProgress);
            Assert.AreEqual(1, attempts);
            Assert.IsTrue(submit.interactable);
            Assert.IsFalse(spinner.activeSelf);
            Assert.AreEqual(Localization.Get("clients.save"), caption.text);
            Assert.AreEqual(failure, card.Find("ProfileError").GetComponent<TMPro.TMP_Text>().text);
        }
    }
}
