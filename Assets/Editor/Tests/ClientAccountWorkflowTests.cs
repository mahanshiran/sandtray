using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Sandplay.Core;
using Sandplay.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Tests
{
    public class ClientAccountWorkflowTests
    {
        [TestCase(1000, 900, "client-alias", "client-alias", "", 1, "male")]
        [TestCase(390, 844, "first.last+client@example.test", "first.last+client", "first.last+client@example.test", 2, "female")]
        public void NewClientStartsWithCredentialsAndOffersUnfinishedProfiles(int width, int height,
            string username, string defaultName, string defaultEmail, int genderSelection, string savedGender)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var root = new GameObject("NewClientSetupTest", typeof(RectTransform), typeof(Canvas));
            root.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            var scene = root.AddComponent<SceneBootstrapper>();
            var backend = BackendClient.Instance;
            var userType = typeof(BackendClient).GetProperty("UserType");
            var previousType = backend.UserType;
            var directory = Path.Combine(Path.GetTempPath(), "client-setup-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                userType.SetValue(backend, "psychologist");
                typeof(SceneBootstrapper).GetField("_safeArea", flags).SetValue(scene, root);
                var storeField = typeof(SceneBootstrapper).GetField("_clientStore", flags);
                var store = new ClientRecordStore(directory);
                storeField.SetValue(scene, store);
                var start = typeof(SceneBootstrapper).GetMethod("StartNewClientSetup", flags);
                void Open() => start.Invoke(scene, null);
                Button ButtonWith(Transform parent, string key) => parent.GetComponentsInChildren<Button>().Single(button =>
                    button.GetComponentInChildren<TMP_Text>()?.text == Localization.Get(key));
                List<ClientAccountLink> PendingAccounts() => (List<ClientAccountLink>)typeof(ClientRecordStore)
                    .GetMethod("PendingNewClientAccounts", flags).Invoke(store, null);

                Open();
                var card = root.transform.Find("ClientDialog/Card");
                CollectionAssert.AreEquivalent(new[] { "ClientUsername", "ClientPassword" },
                    card.GetComponentsInChildren<TMP_InputField>().Select(field => field.name));
                Assert.That(card.Find("ClientPassword").GetComponent<TMP_InputField>().contentType,
                    Is.EqualTo(TMP_InputField.ContentType.Password));
                Assert.IsNull(card.Find("ProfileForm"));
                Assert.IsNull(card.Find("clients.unfinished_profiles"));

                var link = new ClientAccountLink { UserId = 456, DisplayName = username, AccountCode = "ABCDEF",
                    Backend = "https://api.sandtraypro.com/api" };
                var other = new ClientAccountLink { UserId = 789, DisplayName = "another-client", AccountCode = "XYZABC",
                    Backend = link.Backend };
                Directory.CreateDirectory(directory);
                string pendingPath = Path.Combine(directory, "pending-new-client-account.json");
                File.WriteAllText(pendingPath, JsonUtility.ToJson(link));
                Assert.That(PendingAccounts().Single().UserId, Is.EqualTo(link.UserId));
                typeof(ClientRecordStore).GetMethod("RememberNewClientAccount", flags).Invoke(store, new object[] { other });
                store = new ClientRecordStore(directory);
                storeField.SetValue(scene, store);
                Open();
                var dialog = root.transform.Find("ClientDialog");
                card = dialog.Find("Card");
                Assert.IsNull(card.Find("ProfileForm"));
                var newUsername = card.Find("ClientUsername").GetComponent<TMP_InputField>();
                var newPassword = card.Find("ClientPassword").GetComponent<TMP_InputField>();
                Assert.That(newUsername.text, Is.Empty);
                Assert.That(newPassword.text, Is.Empty);
                newUsername.text = "different-client";

                var recovery = ButtonWith(card, "clients.unfinished_profiles");
                recovery.onClick.Invoke();
                var recoveryCard = dialog.Find("UnfinishedClientProfiles/Card");
                ButtonWith(recoveryCard, "dialog.cancel").onClick.Invoke();
                Assert.IsNull(dialog.Find("UnfinishedClientProfiles"));
                Assert.That(newUsername.text, Is.EqualTo("different-client"));
                recovery.onClick.Invoke();
                recoveryCard = dialog.Find("UnfinishedClientProfiles/Card");
                var rows = recoveryCard.Find("Accounts/Content").Cast<Transform>().ToArray();
                Assert.That(rows.Length, Is.EqualTo(2));
                var target = rows.Single(row => row.GetComponentsInChildren<TMP_Text>().Any(text => text.text == username));
                ButtonWith(target, "clients.finish_profile").onClick.Invoke();

                card = root.transform.Find("ClientDialog/Card");
                ButtonWith(card, "clients.finish_later").onClick.Invoke();
                Open();
                dialog = root.transform.Find("ClientDialog");
                card = dialog.Find("Card");
                Assert.That(card.Find("ClientUsername").GetComponent<TMP_InputField>().text, Is.Empty);
                ButtonWith(card, "clients.unfinished_profiles").onClick.Invoke();
                target = dialog.Find("UnfinishedClientProfiles/Card/Accounts/Content").Cast<Transform>()
                    .Single(row => row.GetComponentsInChildren<TMP_Text>().Any(text => text.text == username));
                ButtonWith(target, "clients.finish_profile").onClick.Invoke();
                card = root.transform.Find("ClientDialog/Card");
                var content = card.Find("ProfileForm/Content");
                Assert.IsNotNull(content);
                Assert.IsNull(content.Find("AccountLink"));
                var login = content.Find("ClientLogin/LoginUsername").GetComponent<TMP_InputField>();
                Assert.IsTrue(login.readOnly);
                Assert.IsEmpty(login.text, "The profile must never substitute the display name for a verified login username.");
                Assert.IsFalse(content.Find("ClientLogin/ResetClientPassword").gameObject.activeSelf);
                var fields = content.Find("Fields");
                var name = fields.Find("clients.name").GetComponent<TMP_InputField>();
                var email = fields.Find("clients.email_required").GetComponent<TMP_InputField>();
                var reference = fields.Find("clients.reference").GetComponent<TMP_InputField>();
                Assert.That(name.text, Is.EqualTo(defaultName));
                Assert.That(email.text, Is.EqualTo(defaultEmail));
                Assert.That(reference.text, Does.Match("^[A-Z]{8}$"));
                Assert.IsNull(card.Find("ClientPassword"));
                fields.Find("Gender/GenderDropdown").GetComponent<TMP_Dropdown>().value = genderSelection;
                reference.text = "My own code";
                if (defaultEmail.Length == 0) email.text = "profile@example.test";
                content.Find("ReportResultReceiver/ClientSelfToggle").GetComponent<Toggle>().isOn = true;
                card.GetComponentsInChildren<Button>().Single(button =>
                    button.GetComponentInChildren<TMP_Text>()?.text == Localization.Get("clients.save")).onClick.Invoke();

                var saved = store.GetAll().Single();
                Assert.That(saved.Account.UserId, Is.EqualTo(link.UserId));
                Assert.That(saved.Email, Is.EqualTo(email.text));
                Assert.That(saved.Name, Is.EqualTo(defaultName));
                Assert.That(saved.Reference, Is.EqualTo("My own code"));
                Assert.That(saved.Gender, Is.EqualTo(savedGender));
                Assert.That(PendingAccounts().Single().UserId, Is.EqualTo(other.UserId));
                typeof(ClientRecordStore).GetMethod("CompleteNewClientAccount", flags).Invoke(store, new object[] { other });
                Assert.That(PendingAccounts(), Is.Empty);
                Assert.IsFalse(File.Exists(pendingPath));
            }
            finally
            {
                userType.SetValue(backend, previousType);
                UnityEngine.Object.DestroyImmediate(root);
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        [TestCase(1000, 900)]
        [TestCase(390, 844)]
        public void ClientPasswordResetOpensWithAMaskedEmptyFieldAndCancels(int width, int height)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var root = new GameObject("ClientPasswordResetTest", typeof(RectTransform), typeof(Canvas));
            root.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            var scene = root.AddComponent<SceneBootstrapper>();
            try
            {
                typeof(SceneBootstrapper).GetField("_safeArea", flags).SetValue(scene, root);
                typeof(SceneBootstrapper).GetMethod("ShowClientPasswordReset", flags).Invoke(scene,
                    new object[] { root.transform, 456, "client-login@example.test", (Func<bool>)(() => true) });
                var card = root.transform.Find("ClientPasswordReset/Card");
                var password = card.Find("NewClientPassword").GetComponent<TMP_InputField>();
                Assert.That(password.contentType, Is.EqualTo(TMP_InputField.ContentType.Password));
                Assert.IsEmpty(password.text);
                Assert.IsTrue(card.GetComponentsInChildren<TMP_Text>().Any(text => text.text == "client-login@example.test"));
                var cancel = card.GetComponentsInChildren<Button>().Single(button =>
                    button.GetComponentInChildren<TMP_Text>().text == Localization.Get("dialog.cancel"));
                password.text = "unsubmitted-test-password";
                cancel.onClick.Invoke();
                Assert.IsNull(root.transform.Find("ClientPasswordReset"));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase(false, 570, 610)]
        [TestCase(true, 320, 510)]
        public void ClientProfileHeaderKeepsContactAndMetadataOnSeparateRows(bool compact, int width, int height)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var root = new GameObject("ClientProfileTest", typeof(RectTransform), typeof(Canvas));
            try
            {
                var detail = root.GetComponent<RectTransform>();
                detail.sizeDelta = new Vector2(width, height);
                var scene = root.AddComponent<SceneBootstrapper>();
                typeof(SceneBootstrapper).GetField("_clientDetail", flags).SetValue(scene, detail);
                typeof(SceneBootstrapper).GetField("_compactClientPage", flags).SetValue(scene, compact);
                var client = new ClientRecord { Name = "Client", Email = "contact@example.test", Gender = "female",
                    DateOfBirth = "2015-02-19", Reference = "ABCDWXYZ", Phone = "555-0100", Notes = "Notes",
                    Account = new ClientAccountLink { DisplayName = "login@example.test" } };
                var header = typeof(SceneBootstrapper).GetMethod("RenderClientHeader", flags);
                float tabsTop = (float)header.Invoke(scene, new object[] { client, compact ? 14f : 18f });
                Canvas.ForceUpdateCanvases();

                var rows = new[] { "ClientName", "ClientEmail", "LinkedAccount", "ClientMetadata", "ClientNotes" }
                    .Select(id => (RectTransform)detail.Find(id)).ToArray();
                for (int index = 1; index < rows.Length; index++)
                    Assert.That(rows[index].offsetMax.y, Is.LessThanOrEqualTo(rows[index - 1].offsetMin.y));
                Assert.That((detail.Find("Avatar") as RectTransform).offsetMin.y, Is.GreaterThan(rows[3].offsetMax.y));
                Assert.That(tabsTop, Is.GreaterThan(-rows.Last().offsetMin.y));
                Assert.That(rows[3].GetComponent<TMP_Text>().text, Does.Contain(Localization.Get("clients.gender_female")));
                var linked = rows[2];
                var copy = linked.Find("CopyLinkedAccount").GetComponent<Button>();
                var edit = detail.Find("clients.edit").GetComponent<Button>();
                Assert.That(((RectTransform)copy.transform).rect.size, Is.EqualTo(new Vector2(40, 22)));
                Assert.That(copy.GetComponentInChildren<TMP_Text>().fontSizeMax, Is.EqualTo(10));
                Assert.That(((RectTransform)edit.transform).rect.height, Is.EqualTo(30));
                Assert.That(((RectTransform)edit.transform).rect.width, Is.LessThan(76));
                Assert.That(edit.GetComponentInChildren<TMP_Text>().fontSizeMax, Is.EqualTo(11));
                Assert.That((linked.Find("LinkedAccountLabel") as RectTransform).offsetMax.x,
                    Is.LessThan((linked.Find("CopyLinkedAccount") as RectTransform).offsetMin.x));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void FriendSelectionPreservesDraftAndCancelDoesNotModifySavedRecord()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var backend = BackendClient.Instance;
            var token = backend.AccessToken;
            var service = FriendsClient.Instance;
            var transport = typeof(FriendsClient).GetField("TestTransport", flags);
            var oldTransport = transport.GetValue(service);
            var root = new GameObject("ClientAccountTest", typeof(RectTransform), typeof(Canvas));
            var scene = root.AddComponent<SceneBootstrapper>();
            root.GetComponent<RectTransform>().sizeDelta = new Vector2(1000, 900);
            var original = new ClientRecord
            {
                Name = "Therapist alias", Notes = "Private notes", Email = "manual@example.test",
                ReportReceiver = new ClientReportReceiver { ClientSelf = true }
            };
            string directory = Path.Combine(Path.GetTempPath(), "client-photo-test-" + Guid.NewGuid().ToString("N"));
            var store = new ClientRecordStore(directory);
            original.Id = null;
            store.Save(original);
            typeof(SceneBootstrapper).GetField("_clientStore", flags).SetValue(scene, store);
            try
            {
                typeof(BackendClient).GetProperty("AccessToken").SetValue(backend, "test-only");
                service.EnsureAccount();
                var image = new Texture2D(4, 4);
                byte[] imageBytes;
                try { imageBytes = image.EncodeToPNG(); } finally { UnityEngine.Object.DestroyImmediate(image); }
                ProfileImageCache.Shared.Get(ProfileImageCache.AccountScope, "public:https://example.test/avatar.png",
                    done => done(imageBytes, 300), bytes => { });
                transport.SetValue(service, (Action<string, object, Action<string>, Action<string>>)((path, body, success, failure) =>
                {
                    Assert.AreEqual("state/", path);
                    success("{\"me\":{\"id\":1},\"people\":[{\"id\":99999,\"code\":\"stable-identity\",\"friend_code\":\"ABCDEF\",\"name\":\"Public name\",\"state\":\"accepted\",\"user_type\":\"client\",\"avatar_url\":\"https://example.test/avatar.png\"},{\"id\":88888,\"code\":\"pending\",\"name\":\"Pending\",\"state\":\"pending\",\"user_type\":\"client\"},{\"id\":77777,\"code\":\"other\",\"name\":\"Other therapist\",\"state\":\"accepted\",\"user_type\":\"psychologist\"}],\"blocked\":[]}");
                }));
                typeof(SceneBootstrapper).GetField("_safeArea", flags).SetValue(scene, root);
                typeof(SceneBootstrapper).GetMethod("ShowClientEditor", flags).Invoke(scene, new object[] { original });
                Button ButtonWith(string label) => root.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<TMP_Text>()?.text == label);
                ButtonWith(FriendsClient.Text("Add from friends", "从好友添加")).onClick.Invoke();
                Assert.AreEqual(1, root.GetComponentsInChildren<Button>().Count(b => b.GetComponentInChildren<TMP_Text>()?.text == FriendsClient.Text("Add", "添加")));
                ButtonWith(FriendsClient.Text("Add", "添加")).onClick.Invoke();
                var values = root.GetComponentsInChildren<TMP_InputField>().Select(i => i.text).ToArray();
                CollectionAssert.Contains(values, "Therapist alias");
                CollectionAssert.Contains(values, "Private notes");
                CollectionAssert.Contains(values, "manual@example.test");
                Assert.IsTrue(root.GetComponentsInChildren<TMP_Text>().Any(t => t.text.Contains("ABCDEF")));
                var clientPhoto = root.GetComponentsInChildren<Sandplay.UI.ClientAvatarTexture>().Single().GetComponent<RawImage>();
                Assert.IsTrue(clientPhoto.enabled, "Friend photo must appear in the client draft.");
                Assert.AreEqual(256, clientPhoto.texture.width);
                Assert.AreEqual(256, clientPhoto.texture.height);
                Assert.IsTrue(string.IsNullOrEmpty(original.PhotoFile), "Selecting an account must not persist its photo before Save.");
                ButtonWith(Localization.Get("clients.remove_photo")).onClick.Invoke();
                ButtonWith(FriendsClient.Text("Add from friends", "从好友添加")).onClick.Invoke();
                ButtonWith(FriendsClient.Text("Add", "添加")).onClick.Invoke();
                Assert.IsFalse(root.GetComponentsInChildren<Sandplay.UI.ClientAvatarTexture>().Single().GetComponent<RawImage>().enabled,
                    "An explicit photo removal must not be overwritten by account selection.");
                Assert.IsNull(original.Account, "Selection must remain a draft until Save.");
                typeof(SceneBootstrapper).GetMethod("CloseClientDialog", flags).Invoke(scene, null);
                Assert.IsNull(original.Account);
                Assert.IsTrue(string.IsNullOrEmpty(store.GetAll()[0].PhotoFile));
                typeof(SceneBootstrapper).GetMethod("ShowClientEditor", flags).Invoke(scene, new object[] { original });
                ButtonWith(FriendsClient.Text("Add from friends", "从好友添加")).onClick.Invoke();
                ButtonWith(FriendsClient.Text("Add", "添加")).onClick.Invoke();
                ButtonWith(Localization.Get("clients.save")).onClick.Invoke();
                var saved = new ClientRecordStore(directory).GetAll().Single();
                Assert.AreEqual(original.Id, saved.Id);
                Assert.AreEqual("Private notes", saved.Notes);
                Assert.AreEqual(99999, saved.Account.UserId);
                var savedPhoto = store.ReadPhoto(saved.PhotoFile);
                Assert.IsNotNull(savedPhoto);
                Assert.Greater(savedPhoto.Length, 8);
                CollectionAssert.AreEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, savedPhoto.Take(8).ToArray());
                var render = typeof(SceneBootstrapper).GetMethod("ClientRecordAvatar", flags);
                Transform Render(ClientRecord record) => (Transform)render.Invoke(scene, new object[] { root.transform, record, 0f, 0f, .2f, .2f });
                Assert.IsTrue(Render(saved).GetComponentInChildren<RawImage>().enabled, "Saved photo appears in list/header avatar.");
                saved.PhotoFile = "";
                var person = new FriendPerson { id = 99999, code = "stable-identity", friend_code = "ABCDEF", avatar_url = "https://example.test/avatar.png" };
                ProfileImageCache.Shared.Get(ProfileImageCache.AccountScope, "client-account-lookup:99999:ABCDEF",
                    done => done(System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(person)), 300), bytes => { });
                Assert.IsTrue(Render(saved).GetComponentInChildren<RawImage>().enabled, "Older linked records resolve the cached account photo.");
                saved.AccountPhotoSuppressed = true;
                Assert.IsFalse(Render(saved).GetComponentInChildren<RawImage>().enabled, "Explicit photo removal suppresses remote fallback.");
                Assert.IsFalse(Render(new ClientRecord { Name = "Manual" }).GetComponentInChildren<RawImage>().enabled);
                Assert.IsFalse(Render(null).GetComponentInChildren<RawImage>().enabled, "Unassigned tables are not an account.");
            }
            finally
            {
                ProfileImageCache.Shared.Clear();
                transport.SetValue(service, oldTransport);
                typeof(BackendClient).GetProperty("AccessToken").SetValue(backend, token);
                service.EnsureAccount();
                UnityEngine.Object.DestroyImmediate(root);
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}
