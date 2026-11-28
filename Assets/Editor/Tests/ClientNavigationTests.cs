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
        private void Refresh() => typeof(SceneBootstrapper).GetMethod("RefreshAccountTypeSettings", Flags).Invoke(bootstrap, null);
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
        [TestCase("normal", false, true)]
        [TestCase("psychologist", false, true)]
        [TestCase("normal", true, false)]
        [TestCase("psychologist", true, false)]
        [TestCase("client", false, false)]
        [TestCase("admin", false, false)]
        public void AccountTypePromptOnlyAppliesToUnfinishedPublicAccounts(string type, bool selected, bool expected)
        {
            bool previous = client.AccountTypeSelected;
            try
            {
                SetAccount(type);
                typeof(BackendClient).GetProperty("AccountTypeSelected").SetValue(client, selected);
                Assert.AreEqual(expected, client.NeedsAccountTypeSelection);
            }
            finally { typeof(BackendClient).GetProperty("AccountTypeSelected").SetValue(client, previous); }
        }

        [Test]
        public void ClientAccountOnlyShowsSchedulesAndCanOpenSettings()
        {
            SetAccount("client"); Refresh();
            foreach (var entry in nav)
                Assert.AreEqual(entry.Key == "schedules", entry.Value.activeSelf, entry.Key);
            typeof(SceneBootstrapper).GetMethod("ShowHomeSection", Flags).Invoke(bootstrap, new object[] { "settings" });
            Assert.AreEqual("settings", typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).GetValue(bootstrap));
            typeof(SceneBootstrapper).GetMethod("ShowHomeSection", Flags).Invoke(bootstrap, new object[] { "boards" });
            Assert.AreEqual("schedules", typeof(SceneBootstrapper).GetField("_activeHomeNav", Flags).GetValue(bootstrap));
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
                .Invoke(bootstrap, new object[] { profile });
            var card = root.transform.Find("ClientDialog/Card");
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
            var viewport = (RectTransform)card.Find("ProfileForm");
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
                .Invoke(bootstrap, new object[] { profile });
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
