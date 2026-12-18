using System;
using System.Reflection;
using System.IO;
using NUnit.Framework;
using Sandplay.Core;
using Sandplay.Data;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sandplay.Tests
{
    public sealed class WorkspaceDesignTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject _root;
        private SceneBootstrapper _scene;
        private BackendClient _backend;
        private string _previousToken, _previousRole;

        private void Build(float width, float height)
        {
            _root = new GameObject("Workspace layout", typeof(RectTransform));
            _root.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            _scene = _root.AddComponent<SceneBootstrapper>();
            foreach (var name in new[] { "_safeArea", "_mainMenuPanel", "_entryMenuRoot" })
                typeof(SceneBootstrapper).GetField(name, Private).SetValue(_scene, _root);
        }

        [SetUp]
        public void SetUp()
        {
            _backend = BackendClient.Instance;
            _previousToken = _backend.AccessToken;
            _previousRole = _backend.UserType;
            typeof(BackendClient).GetProperty("AccessToken").SetValue(_backend, "workspace-layout-test");
            typeof(BackendClient).GetProperty("UserType").SetValue(_backend, "psychologist");
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            typeof(BackendClient).GetProperty("AccessToken").SetValue(_backend, _previousToken);
            typeof(BackendClient).GetProperty("UserType").SetValue(_backend, _previousRole);
        }

        private object Call(string method, params object[] args) =>
            typeof(SceneBootstrapper).GetMethod(method, Private).Invoke(_scene, args);

        [TestCase(0, 1280)]
        [TestCase(1, 390)]
        public void ClientDirectoryUsesOneThemedSurfaceWithInsetDividers(int theme, int width)
        {
            const string key = "sandplay_home_theme";
            bool saved = PlayerPrefs.HasKey(key);
            int previous = PlayerPrefs.GetInt(key);
            try
            {
                PlayerPrefs.SetInt(key, theme);
                Build(width, 800);
                Call("BuildClientsPage");
                var list = (Transform)typeof(SceneBootstrapper).GetField("_clientList", Private).GetValue(_scene);
                var home = (Color)typeof(SceneBootstrapper).GetProperty("HomeCard", Private).GetValue(_scene);
                var selection = (Color)typeof(SceneBootstrapper).GetProperty("WorkspaceSelection", Private).GetValue(_scene);
                var tables = new System.Collections.Generic.List<SessionListEntry>();
                typeof(SceneBootstrapper).GetField("_selectedClientId", Private).SetValue(_scene, "second");
                Call("AddClientListRow", new ClientRecord { Id = "first", Name = "First" }, tables);
                Call("AddClientListRow", new ClientRecord { Id = "second", Name = "Second" }, tables);
                Assert.That(list.GetComponent<VerticalLayoutGroup>().spacing, Is.Zero);
                Assert.That(list.parent.GetComponent<Image>().color, Is.EqualTo(home));
                var first = list.GetChild(0);
                var second = list.GetChild(1);
                Assert.That(first.GetComponent<Image>().color, Is.EqualTo(home));
                Assert.That(second.GetComponent<Image>().color, Is.EqualTo(selection));
                Assert.That(first.GetComponent<Outline>(), Is.Null);
                Assert.That(second.GetComponent<Outline>(), Is.Null);
                Assert.That(first.Find("RowDivider"), Is.Null);
                var divider = (RectTransform)second.Find("RowDivider");
                Assert.That(divider.rect.height, Is.EqualTo(1));
                Assert.That(divider.offsetMin.x, Is.GreaterThan(0));
                Assert.That(divider.GetComponent<Image>().raycastTarget, Is.False);
                Assert.That(second.GetComponentInChildren<Sandplay.UI.PortraitPhoto>(true), Is.Not.Null);
                Assert.That(second.Find("Avatar/Square/PortraitRim").GetComponent<Image>().raycastTarget, Is.False);
            }
            finally
            {
                if (saved) PlayerPrefs.SetInt(key, previous); else PlayerPrefs.DeleteKey(key);
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        public void SecondaryActionsAreDistinctFromPanelsAndDisabledButtons(int theme)
        {
            const string themeKey = "sandplay_home_theme";
            bool saved = PlayerPrefs.HasKey(themeKey);
            int previousTheme = PlayerPrefs.GetInt(themeKey);
            PlayerPrefs.SetInt(themeKey, theme);
            try
            {
                Build(1280, 820);
                var secondary = (Button)Call("ClientButton", _root.transform, "dialog.cancel", 0f, 0f, .5f, .1f, null, false);
                var workspace = (Button)Call("WorkspaceAction", _root.transform, "View report", null, false);
                var report = new GameObject("Report actions", typeof(RectTransform));
                report.transform.SetParent(_root.transform, false);
                var pdf = (Button)Call("ClientButton", report.transform, "report.export", 0f, 0f, .33f, .1f, null, false);
                var send = (Button)Call("ClientButton", report.transform, "report.send", .33f, 0f, .33f, .1f, null, false);
                var save = (Button)Call("ClientButton", report.transform, "manual.save", .66f, 0f, .34f, .1f, null, true);
                var primaryFill = save.image.color;
                send.interactable = false;
                Call("StyleReportActions", report.transform);
                Assert.That(save.image.color, Is.EqualTo(primaryFill));
                Assert.That(send.interactable, Is.False);
                Assert.That(pdf.interactable, Is.True);

                Assert.That(secondary.image.color, Is.EqualTo(workspace.image.color));
                Assert.That(secondary.image.color, Is.EqualTo(pdf.image.color));
                Assert.That(send.image.color, Is.Not.EqualTo(pdf.image.color));
                var panel = (Color)typeof(SceneBootstrapper).GetProperty("HomeCard", Private).GetValue(_scene);
                foreach (var action in new[] { secondary, workspace, pdf })
                {
                    Assert.That(Contrast(action.GetComponentInChildren<TMPro.TMP_Text>().color, action.image.color), Is.GreaterThan(4.5f));
                    Assert.That(Contrast(action.GetComponent<Outline>().effectColor, panel), Is.GreaterThan(3f));
                    Assert.That(action.colors.disabledColor.a, Is.LessThan(action.colors.normalColor.a * .5f));
                }
                Assert.That(send.GetComponentInChildren<TMPro.TMP_Text>().color,
                    Is.Not.EqualTo(pdf.GetComponentInChildren<TMPro.TMP_Text>().color));
                send.interactable = true;
                Assert.That(send.image.color, Is.EqualTo(pdf.image.color));
                Assert.That(send.GetComponentInChildren<TMPro.TMP_Text>().color,
                    Is.EqualTo(pdf.GetComponentInChildren<TMPro.TMP_Text>().color));
            }
            finally
            {
                if (saved) PlayerPrefs.SetInt(themeKey, previousTheme);
                else PlayerPrefs.DeleteKey(themeKey);
            }

            float Contrast(Color first, Color second)
            {
                float Luminance(Color value) => Vector3.Dot(new Vector3(value.linear.r, value.linear.g, value.linear.b),
                    new Vector3(.2126f, .7152f, .0722f));
                float a = Luminance(first), b = Luminance(second);
                return (Mathf.Max(a, b) + .05f) / (Mathf.Min(a, b) + .05f);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LiveReportKeepsItsDraftAndCompletionActionsInTheReviewDock(bool withTray)
        {
            Build(1280, 820);
            var type = typeof(SceneBootstrapper).GetNestedType("LiveReport", BindingFlags.NonPublic);
            var report = JsonUtility.FromJson("{\"text\":\"Saved draft\",\"report_state\":\"pending\",\"client_id\":2}", type);
            bool exited = false;
            if (withTray) Call("ShowLiveSessionReportEditor", report, (Action)(() => exited = true));
            else Call("OpenLiveReportReview", report);
            var card = _root.transform.Find(withTray ? "DockedReportWorkspace/Card" : "ClientDialog/Card");
            Assert.That(card, Is.Not.Null);
            var editor = card.Find("Live report document").GetComponent<Sandplay.UI.RichReportEditor>();
            Assert.That(editor.Value.html, Does.Contain("Saved draft"));
            var labels = System.Array.ConvertAll(card.GetComponentsInChildren<Button>(), button =>
                button.GetComponentInChildren<TMPro.TMP_Text>().text);
            Assert.That(labels, Does.Contain(FriendsClient.Text("Save draft", "保存草稿")));
            Assert.That(labels, Does.Contain(FriendsClient.Text("Mark complete", "标记为已完成")));
            card.Find("Close").GetComponent<Button>().onClick.Invoke();
            if (withTray) Assert.That(exited, Is.True);
        }

        [TestCase(false, false, 1280, 820, "home")]
        [TestCase(true, false, 1280, 820, "schedules")]
        [TestCase(true, true, 390, 780, "schedules")]
        public void ClosedLiveSessionReturnsToTheWorkspace(bool scheduled, bool client, int width, int height, string section)
        {
            if (client) typeof(BackendClient).GetProperty("UserType").SetValue(_backend, "client");
            Build(width, height);
            void Set(string name, object value) => typeof(SceneBootstrapper).GetField(name, Private).SetValue(_scene, value);
            Set("_canvasGo", _root);
            new GameObject("BackgroundScrim", typeof(RectTransform), typeof(Image)).transform.SetParent(_root.transform, false);
            var sandbox = new GameObject("Sandbox");
            sandbox.transform.SetParent(_root.transform, false);
            var controls = new GameObject("SandboxControls");
            controls.transform.SetParent(sandbox.transform, false);
            Set("_sandboxRoot", sandbox);
            Set("_sandboxUI", controls);
            Call("BuildSchedulesPage");
            var legacy = new GameObject("MultiplayerPage");
            legacy.transform.SetParent(_root.transform, false);
            var pages = (System.Collections.Generic.Dictionary<string, GameObject>)typeof(SceneBootstrapper)
                .GetField("_homePages", Private).GetValue(_scene);
            pages["multiplayer"] = legacy;
            Set("_activeHomeNav", "multiplayer");
            Set("_scheduleFilter", 1);
            Set("_scheduleOffset", 50);
            var recoveryField = typeof(SceneBootstrapper).GetField(client ? "_guestRecovery" : "_hostingRecovery", Private);
            var recoveryType = recoveryField.FieldType;
            var recovery = Activator.CreateInstance(recoveryType, nonPublic: true);
            recoveryType.GetField("Id").SetValue(recovery, Guid.NewGuid().ToString("D"));
            recoveryType.GetField("Host").SetValue(recovery, !client);
            recoveryType.GetField("Scheduled").SetValue(recovery, scheduled);
            recoveryField.SetValue(_scene, recovery);
            _root.SetActive(false);

            var stopping = typeof(UnityRequestLifetime).GetProperty("IsStopping");
            bool wasStopping = UnityRequestLifetime.IsStopping;
            stopping.SetValue(null, true);
            try
            {
                typeof(SceneBootstrapper).GetMethod("HandleScheduledRoomClosed", Private, null, Type.EmptyTypes, null)
                    .Invoke(_scene, null);
                Assert.That(_root.activeSelf, Is.True);
                Assert.That(sandbox.activeSelf, Is.False);
                Assert.That(legacy.activeSelf, Is.False);
                Assert.That(typeof(SceneBootstrapper).GetField("_activeHomeNav", Private).GetValue(_scene), Is.EqualTo(section));
                if (scheduled)
                {
                    Assert.That(pages["schedules"].activeSelf, Is.True);
                    Assert.That(typeof(SceneBootstrapper).GetField("_scheduleFilter", Private).GetValue(_scene), Is.EqualTo(2));
                    Assert.That(typeof(SceneBootstrapper).GetField("_scheduleOffset", Private).GetValue(_scene), Is.Zero);
                }
                else Assert.That(_root.transform.Find("EntryWorkspace"), Is.Not.Null);
            }
            finally { stopping.SetValue(null, wasStopping); }
        }

        [Test]
        public void ReportThumbnailUsesTheFirstDecodableEmbeddedImage()
        {
            var texture = new Texture2D(12, 8);
            Sprite preview = null;
            try
            {
                var decode = typeof(SceneBootstrapper).GetMethod("DecodeReportThumbnail", BindingFlags.Static | BindingFlags.NonPublic);
                Sprite Decode(string html) => (Sprite)decode.Invoke(null, new object[] { html });
                string image = Convert.ToBase64String(texture.EncodeToPNG());
                string external = "<img src=\"https://example.test/image.png\">";
                Assert.That(Decode("<p>Text-only report</p>" + external), Is.Null);
                preview = Decode(external +
                    "<img src='data:image/png;base64,broken'>" +
                    "<img alt='Sandtray' src='data:image/png;base64," + image + "'>");
                Assert.That(preview, Is.Not.Null);
                Assert.That(preview.rect.size, Is.EqualTo(new Vector2(12, 8)));
            }
            finally
            {
                if (preview != null)
                {
                    UnityEngine.Object.DestroyImmediate(preview.texture);
                    UnityEngine.Object.DestroyImmediate(preview);
                }
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [TestCase(1280, 800)]
        [TestCase(390, 700)]
        public void RecentSandtrayPreviewIsSquareWithControlsBelowIt(int width, int height)
        {
            var fixture = new BoardAutoSaveTests();
            fixture.SetUp();
            try
            {
                SessionManager.Instance.PrepareBoard("Preview board", null);
                SessionManager.Instance.SaveSession("Preview board");
                Build(width, height);
                var scrim = new GameObject("BackgroundScrim", typeof(RectTransform), typeof(Image));
                scrim.transform.SetParent(_root.transform, false);
                Call("ShowHomeSection", "home");

                var workspace = _root.transform.Find("EntryWorkspace");
                var card = workspace.GetComponent<ScrollRect>().content.Find("RecentBoards/RecentBoardCards/RecentBoard_Preview board");
                Assert.That(card, Is.Not.Null);
                var preview = (RectTransform)card.Find("Preview");
                var thumbnail = preview.Find("Thumbnail").GetComponent<Image>();
                var more = (RectTransform)card.Find("Btn_More");
                Assert.That(preview.rect.width, Is.EqualTo(preview.rect.height).Within(.01f));
                Assert.That(thumbnail.rectTransform.rect.size, Is.EqualTo(preview.rect.size));
                Assert.That(thumbnail.preserveAspect, Is.True);
                Assert.That(-more.anchoredPosition.y, Is.GreaterThanOrEqualTo(-preview.anchoredPosition.y + preview.rect.height));
                Assert.That(((RectTransform)more.Find("MenuSurface")).rect.size, Is.EqualTo(Vector2.one * 28));
                Assert.That(more.rect.width, Is.EqualTo(width < 500 ? 44 : 36));

                var body = workspace.GetComponent<ScrollRect>().content;
                var replays = (RectTransform)body.Find("replaysTool");
                var objects = (RectTransform)body.Find("objectsTool");
                var recent = (RectTransform)body.Find("RecentBoards");
                Assert.That(body.Find("aiTool"), Is.Null);
                Assert.That(replays.rect.width, Is.EqualTo(objects.rect.width).Within(.01f));
                Assert.That(objects.anchoredPosition.x + objects.rect.width,
                    Is.EqualTo(recent.anchoredPosition.x + recent.rect.width).Within(.01f));
                Assert.That(-replays.anchoredPosition.y + replays.rect.height, Is.LessThanOrEqualTo(body.rect.height));
            }
            finally { fixture.TearDown(); }
        }

        [TestCase(1280, 800, 6)]
        [TestCase(390, 780, 3)]
        public void NewBoardEnvironmentCardsShowThumbnailsAndFitTheDialog(int width, int height, int firstRowCount)
        {
            Build(width, height);
            Call("ShowNewBoardDialog", "Preview", null, false, null, null, null, null);
            var picker = (RectTransform)_root.transform.Find("NewBoardDialog/DialogBox/EnvironmentChoices");
            Assert.That(picker, Is.Not.Null);
            var layout = picker.GetComponent("WorkspaceLayout");
            layout.GetType().GetMethod("Apply", Private).Invoke(layout, null);

            int firstRow = 0;
            Assert.That(picker.childCount, Is.EqualTo(6));
            foreach (RectTransform card in picker)
            {
                if (Mathf.Approximately(card.anchoredPosition.y, 0)) firstRow++;
                Assert.That(card.anchoredPosition.x, Is.GreaterThanOrEqualTo(-.01f));
                Assert.That(card.anchoredPosition.x + card.rect.width, Is.LessThanOrEqualTo(picker.rect.width + .01f));
                Assert.That(-card.anchoredPosition.y + card.rect.height, Is.LessThanOrEqualTo(picker.rect.height + .01f));
                var thumbnail = card.Find("EnvironmentThumbnail").GetComponent<RawImage>();
                Assert.That(thumbnail.texture, Is.Not.Null);
                Assert.That(thumbnail.rectTransform.rect.height, Is.GreaterThan(24));
                Assert.That(thumbnail.enabled, Is.True);
            }
            Assert.That(firstRow, Is.EqualTo(firstRowCount));
        }

        [TestCase(1280, 800, 4)]
        [TestCase(390, 700, 2)]
        public void RecentSandtraysFitTheAvailableColumns(int width, int height, int expected)
        {
            var fixture = new BoardAutoSaveTests();
            fixture.SetUp();
            try
            {
                for (int i = 0; i < 5; i++)
                {
                    string name = "Recent board " + i;
                    SessionManager.Instance.PrepareBoard(name, null);
                    SessionManager.Instance.SaveSession(name);
                }
                Build(width, height);
                var scrim = new GameObject("BackgroundScrim", typeof(RectTransform), typeof(Image));
                scrim.transform.SetParent(_root.transform, false);
                Call("ShowHomeSection", "home");
                var workspace = _root.transform.Find("EntryWorkspace");
                var cards = (RectTransform)workspace.GetComponent<ScrollRect>().content.Find("RecentBoards/RecentBoardCards");
                Assert.That(cards.childCount, Is.EqualTo(expected));
                foreach (RectTransform card in cards)
                {
                    Assert.That(card.anchoredPosition.x + card.rect.width, Is.LessThanOrEqualTo(cards.rect.width + .01f));
                    Assert.That(card.Find("Preview").GetComponent<RectTransform>().rect.width, Is.GreaterThan(0));
                }
            }
            finally { fixture.TearDown(); }
        }

        [Test]
        public void PhoneRoomCodeUsesABottomSheetAndRequiresAnAlphanumericCode()
        {
            Build(390, 780);
            typeof(SceneBootstrapper).GetMethod("ShowJoinPanel", Private, null, new[] { typeof(bool) }, null)
                .Invoke(_scene, new object[] { false });
            var sheet = (RectTransform)_root.transform.Find("JoinPanel/Card");
            var input = sheet.Find("RoomCodeInput").GetComponent<TMPro.TMP_InputField>();
            var join = sheet.Find("Btn_CloudJoin").GetComponent<Button>();
            Assert.That(sheet.anchorMin, Is.EqualTo(Vector2.zero));
            Assert.That(sheet.anchorMax, Is.EqualTo(Vector2.right));
            Assert.That(sheet.rect.height, Is.LessThan(340));
            Assert.That(join.interactable, Is.False);
            input.text = "a7k";
            Assert.That(join.interactable, Is.False);
            input.text = "a7kf";
            Assert.That(input.text, Is.EqualTo("A7KF"));
            Assert.That(join.interactable, Is.True);
            Assert.That(sheet.Find("Btn_ScanQR").GetComponent<Button>().interactable, Is.True);
            sheet.Find("Close").GetComponent<Button>().onClick.Invoke();
            Assert.That(_root.transform.Find("JoinPanel"), Is.Null);
        }

        [TestCase(390, 820, true)]
        [TestCase(1280, 820, false)]
        public void ChatsOpenAThreadInsideTheWorkspace(int width, int height, bool phone)
        {
            typeof(BackendClient).GetProperty("UserType").SetValue(_backend, "client");
            Build(width, height);
            var scrim = new GameObject("BackgroundScrim", typeof(RectTransform), typeof(Image));
            scrim.transform.SetParent(_root.transform, false);
            var service = FriendsClient.Instance;
            var transport = typeof(FriendsClient).GetField("TestTransport", Private);
            var previous = transport.GetValue(service);
            service.EnsureAccount();
            int historyRequests = 0;
            transport.SetValue(service, (Action<string, object, Action<string>, Action<string>>)((path, body, success, failure) =>
            {
                if (!path.StartsWith("conversation/", StringComparison.Ordinal)) { success("{\"ok\":true}"); return; }
                bool earlier = path.Contains("?before=42");
                if (earlier) historyRequests++;
                success(earlier ? "{\"can_send\":true,\"messages\":[],\"updates\":[]}" :
                    "{\"before\":42,\"can_send\":true,\"messages\":[],\"updates\":[]}");
            }));
            try
            {
                Call("BuildChatsPage");
                Call("ShowHomeSection", "chats");
                var nav = _root.transform.Find(phone ? "BottomNavigation/Nav_chats" : "WorkspaceSidebar/Nav_chats");
                Assert.That(nav, Is.Not.Null);
                var page = _root.transform.Find("ChatsPage");
                Assert.That(page.Find("Inbox").gameObject.activeSelf, Is.True);
                Assert.That(page.Find("Inbox/BackToClients").gameObject.activeSelf, Is.False);
                Call("OpenWorkspaceConversation", new FriendPerson { id = 89, code = "ABCDEF", name = "Preview", state = "accepted", user_type = "psychologist" });
                Assert.That(page.Find("Thread/ChatConversation/MessageComposer"), Is.Not.Null);
                var history = page.Find("Thread/ChatConversation/Conversation").GetComponent("MobileListGestures");
                PullList(history, 90);
                Assert.That(historyRequests, Is.EqualTo(phone ? 1 : 0));
                Assert.That(page.Find("Inbox").gameObject.activeSelf, Is.EqualTo(!phone));
                Assert.That(nav.parent.gameObject.activeSelf, Is.EqualTo(!phone));
                Call("CloseFriendChat");
                Assert.That(page.Find("Thread/ChatConversation"), Is.Null);
                Assert.That(page.Find("Inbox").gameObject.activeSelf, Is.True);
                Assert.That(nav.parent.gameObject.activeSelf, Is.True);
            }
            finally { transport.SetValue(service, previous); }
        }

        [TestCase(390, 820)]
        [TestCase(1280, 820)]
        public void TherapistsOpenChatsFromClientsAndSeeOnlyLinkedAccounts(int width, int height)
        {
            Build(width, height);
            var scrim = new GameObject("BackgroundScrim", typeof(RectTransform), typeof(Image));
            scrim.transform.SetParent(_root.transform, false);
            var service = FriendsClient.Instance;
            service.EnsureAccount();
            var stateProperty = typeof(FriendsClient).GetProperty("State");
            var oldState = service.State;
            var transport = typeof(FriendsClient).GetField("TestTransport", Private);
            var previous = transport.GetValue(service);
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var store = new ClientRecordStore(directory);
            var linked = new FriendPerson { id = 89, code = Guid.NewGuid().ToString(), name = "Linked client", state = "accepted", user_type = "client" };
            var unrelated = new FriendPerson { id = 90, code = Guid.NewGuid().ToString(), name = "Other contact", state = "accepted", user_type = "client" };
            stateProperty.SetValue(service, new FriendsState { people = new[] { linked, unrelated } });
            transport.SetValue(service, (Action<string, object, Action<string>, Action<string>>)((path, body, success, failure) =>
                success("{\"can_send\":true,\"messages\":[],\"updates\":[]}")));
            try
            {
                typeof(SceneBootstrapper).GetField("_clientStore", Private).SetValue(_scene, store);
                string backendUrl = (string)typeof(BackendClient).GetProperty("BaseUrl", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                store.Save(new ClientRecord { Name = "Linked client", Account = new ClientAccountLink
                {
                    UserId = linked.id, IdentityCode = linked.code, AccountCode = "CLIENT", Backend = backendUrl
                } });
                Call("BuildClientsPage");
                Call("BuildChatsPage");
                Call("ShowHomeSection", "clients");
                string navName = width < 500 ? "BottomNavigation" : "WorkspaceSidebar";
                var primary = _root.transform.Find(navName);
                Assert.That(primary.Find("Nav_clients"), Is.Not.Null);
                Assert.That(primary.Find("Nav_chats"), Is.Null);
                var back = _root.transform.Find("SecondaryPageHeader/BackToMainPage");
                Assert.That(back.gameObject.activeInHierarchy, Is.False);
                var clients = _root.transform.Find("ClientsPage/DirectoryControls");
                clients.Find("ClientChats").GetComponent<Button>().onClick.Invoke();

                var inbox = _root.transform.Find("ChatsPage/Inbox");
                Assert.That(inbox.gameObject.activeInHierarchy, Is.True);
                Assert.That(inbox.Find("ChatInbox/Content/Chat_" + linked.code), Is.Not.Null);
                Assert.That(inbox.Find("ChatInbox/Content/Chat_" + unrelated.code), Is.Null);
                Assert.That(inbox.Find("NewChat"), Is.Null);
                Assert.That(inbox.Find("ChatFriendRequests"), Is.Null);
                Call("OpenWorkspaceConversation", unrelated);
                Assert.That(_root.transform.Find("ChatsPage/Thread/ChatConversation"), Is.Null);
                inbox.Find("BackToClients").GetComponent<Button>().onClick.Invoke();
                Assert.That(clients.gameObject.activeInHierarchy, Is.True);
                clients.Find("ClientList/Content").GetComponentInChildren<Button>().onClick.Invoke();
                var message = _root.transform.Find("ClientsPage/ClientDetail/MessageClient");
                Assert.That(message, Is.Not.Null);
                message.GetComponent<Button>().onClick.Invoke();
                Assert.That(_root.transform.Find("ChatsPage/Thread/ChatConversation"), Is.Not.Null);
                Call("BackFromWorkspaceConversation");
                Assert.That(_root.transform.Find("ClientsPage/ClientDetail").gameObject.activeInHierarchy, Is.True);
            }
            finally
            {
                stateProperty.SetValue(service, oldState);
                transport.SetValue(service, previous);
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        [TestCase(0, "psychologist", true)]
        [TestCase(1, "client", false)]
        public void DesktopAccountMenuUsesTheTriggerAndTheSharedPopupSurface(int theme, string role, bool nearTop)
        {
            const string key = "sandplay_home_theme";
            bool saved = PlayerPrefs.HasKey(key);
            int previous = PlayerPrefs.GetInt(key);
            try
            {
                PlayerPrefs.SetInt(key, theme);
                typeof(BackendClient).GetProperty("UserType").SetValue(_backend, role);
                Build(1000, 700);
                var trigger = (RectTransform)Call("ClientRect", _root.transform, "AvatarTrigger", .78f,
                    nearTop ? .85f : .09f, .04f, .055f);
                Call("OpenAccountMenu", trigger);
                var card = (RectTransform)_root.transform.Find("ProfilePopover/YourProfile");
                var upper = trigger.TransformPoint(trigger.rect.max);
                var lower = trigger.TransformPoint(trigger.rect.min);
                var top = card.TransformPoint(card.rect.max);
                var bottom = card.TransformPoint(card.rect.min);
                Assert.That(top.x, Is.EqualTo(upper.x).Within(.1f));
                if (nearTop) Assert.That(top.y, Is.EqualTo(lower.y - 10).Within(.1f));
                else Assert.That(bottom.y, Is.EqualTo(upper.y + 10).Within(.1f));
                var content = card.Find("Viewport/Content");
                var photo = (RectTransform)content.Find("Avatar");
                var edit = (RectTransform)content.Find("EditPersonalProfile");
                var title = edit.GetComponentInChildren<TMPro.TMP_Text>().rectTransform;
                Assert.That(title.TransformPoint(title.rect.min).x, Is.EqualTo(photo.TransformPoint(photo.rect.min).x).Within(.1f));
                if (role == "psychologist")
                {
                    var next = (RectTransform)content.Find("EditTherapistProfile");
                    Assert.That(edit.TransformPoint(edit.rect.min).y - next.TransformPoint(next.rect.max).y,
                        Is.EqualTo(3).Within(.1f));
                }
                Assert.That(content.Find("EditTherapistProfile") != null, Is.EqualTo(role == "psychologist"));
                Assert.That(content.Find("ProfileSignOut"), Is.Not.Null);

                var dropdown = (TMPro.TMP_Dropdown)Call("SettingsDropdown", _root.transform, "Language",
                    new[] { "English", "简体中文" }, 0, null, true);
                var face = card.GetComponent<Image>().color;
                var home = (Color)typeof(SceneBootstrapper).GetProperty("HomeCard", Private).GetValue(_scene);
                Assert.That(face, Is.Not.EqualTo(home));
                Assert.That(dropdown.template.GetComponent<Image>().color, Is.EqualTo(face));
                Assert.That(dropdown.template.GetComponent<Outline>(), Is.Not.Null);
                _root.transform.Find("ProfilePopover/Backdrop").GetComponent<Button>().onClick.Invoke();
                Assert.That(_root.transform.Find("ProfilePopover"), Is.Null);
            }
            finally
            {
                if (saved) PlayerPrefs.SetInt(key, previous); else PlayerPrefs.DeleteKey(key);
            }
        }

        [TestCase("psychologist")]
        [TestCase("client")]
        public void PhoneProfileOpensAsAPageAndReturnsToItsOrigin(string role)
        {
            typeof(BackendClient).GetProperty("UserType").SetValue(_backend, role);
            Build(390, 820);
            var scrim = new GameObject("BackgroundScrim", typeof(RectTransform), typeof(Image));
            scrim.transform.SetParent(_root.transform, false);
            Call("BuildHomeSettingsPage");
            Call("ShowHomeSection", "settings");
            var back = _root.transform.Find("SecondaryPageHeader/BackToMainPage");
            Assert.That(back.gameObject.activeInHierarchy, Is.True);
            Assert.That(_root.transform.Find("BottomNavigation/Nav_home")?.gameObject.activeInHierarchy ?? false, Is.False);
            Call("ShowAccountPopover");
            Assert.That(_root.transform.Find("ProfilePopover"), Is.Null);
            var content = _root.transform.Find("AccountProfilePage/ProfileContent/Content");
            Assert.That(content.gameObject.activeInHierarchy, Is.True);
            Assert.That(content.Find("EditPersonalProfile").GetComponent<Button>(), Is.Not.Null);
            Assert.That(content.Find("ProfileSignOut").GetComponent<Button>(), Is.Not.Null);
            Assert.That(content.Find("AccountSecurity") == null, Is.EqualTo(role == "client"));
            Assert.That(back.gameObject.activeInHierarchy, Is.True);
            back.GetComponent<Button>().onClick.Invoke();
            Assert.That(_root.transform.Find("SettingsPage").gameObject.activeInHierarchy, Is.True);
            Assert.That(back.gameObject.activeInHierarchy, Is.True);
        }

        [TestCase(1280, 820, true)]
        [TestCase(390, 780, false)]
        public void BoardsSwitchBetweenPreviewPaneAndFullWidthLibrary(int width, int height, bool desktop)
        {
            Build(width, height);
            Call("BuildMyBoardsPage");
            var page = _root.transform.Find("MyBoardsPage");
            page.gameObject.SetActive(true);
            var preview = (RectTransform)page.Find("BoardPreview");
            var list = (RectTransform)page.Find("MyBoardsListArea");
            var create = (RectTransform)page.Find("NewBoard");
            var search = (RectTransform)page.Find("BoardSearch");
            var sort = (RectTransform)page.Find("SortRow");
            Assert.That(page.Find("SearchRecords"), Is.Null);
            Assert.That(search.offsetMax.y, Is.EqualTo(sort.offsetMax.y));
            Assert.That(search.anchorMax.x, Is.EqualTo(sort.anchorMin.x));
            Assert.That(search.offsetMax.x, Is.LessThan(sort.offsetMin.x));
            Assert.That(preview.gameObject.activeSelf, Is.EqualTo(desktop));
            Assert.That(list.anchorMax.x, Is.EqualTo(desktop ? .64f : 1f));
            Assert.That(create.offsetMin.y, Is.GreaterThan(search.offsetMax.y));
            Assert.That(list.offsetMax.y, Is.LessThan(search.offsetMin.y));
            Assert.That(create.rect.height, Is.GreaterThanOrEqualTo(44));
            Assert.That(list.Find("Footer/Btn_Previous").gameObject.activeSelf, Is.EqualTo(desktop));
            Assert.That(list.Find("Footer/Btn_Next").gameObject.activeSelf, Is.EqualTo(desktop));
        }

        [Test]
        public void FriendsDialogUsesFormerSearchSpaceForContacts()
        {
            Build(1280, 820);
            var store = new ClientRecordStore(Path.Combine(Path.GetTempPath(), "friends-dialog-" + Guid.NewGuid().ToString("N")));
            typeof(SceneBootstrapper).GetField("_clientStore", Private).SetValue(_scene, store);
            var service = FriendsClient.Instance;
            var transport = typeof(FriendsClient).GetField("TestTransport", Private);
            var previous = transport.GetValue(service);
            try
            {
                service.EnsureAccount();
                transport.SetValue(service, (Action<string, object, Action<string>, Action<string>>)((path, _, done, failed) =>
                    done(path == "state/" ? "{\"people\":[{\"id\":62,\"code\":\"old-connection\",\"name\":\"Alex\",\"state\":\"accepted\"}]}" : "{\"ok\":true}")));
                Call("OpenFriendsWindow");
                var dialog = (GameObject)typeof(SceneBootstrapper).GetField("_clientDialog", Private).GetValue(_scene);
                Assert.IsEmpty(dialog.GetComponentsInChildren<TMPro.TMP_InputField>(true));
                var list = Array.Find(dialog.GetComponentsInChildren<ScrollRect>(), scroll => scroll.name == "People");
                Assert.That(((RectTransform)list.transform).anchorMax.y, Is.GreaterThan(.74f));
                Assert.That(list.content.Find("Friend old-connection/Avatar").GetComponent<Sandplay.UI.AccountAvatar>(), Is.Not.Null);
            }
            finally
            {
                transport.SetValue(service, previous);
                Call("CloseClientDialog");
            }
        }

        [TestCase(1280, 820)]
        [TestCase(390, 780)]
        public void BoardClientNamesShowCircularPhotosAndPlaceholders(int width, int height)
        {
            var fixture = new BoardAutoSaveTests();
            fixture.SetUp();
            var photo = new Texture2D(8, 8);
            try
            {
                var manager = SessionManager.Instance;
                var savePath = (string)typeof(SessionManager).GetField("_savePath", Private).GetValue(manager);
                var store = new ClientRecordStore(Path.Combine(savePath, "Clients"));
                var withPhoto = store.Save(new ClientRecord { Name = "Jamie Morgan" }, photo.EncodeToPNG(), replacePhoto: true);
                var withInitials = store.Save(new ClientRecord { Name = "Alex Rivera", Archived = true });

                void SaveBoard(string name, string clientId)
                {
                    manager.PrepareBoard(name, clientId);
                    manager.SaveSession(name);
                }
                SaveBoard("Photo board", withPhoto.Id);
                SaveBoard("Initials board", withInitials.Id);
                SaveBoard("Unassigned board", null);

                Build(width, height);
                typeof(SceneBootstrapper).GetField("_clientStore", Private).SetValue(_scene, store);
                Call("BuildMyBoardsPage");
                var page = _root.transform.Find("MyBoardsPage");
                page.gameObject.SetActive(true);
                Call("RefreshMyBoardsList");
                var list = page.Find("MyBoardsListArea/RowsViewport").GetComponent<ScrollRect>().content;
                Transform ClientLine(string board) => list.Find("BoardTableRow_" + board + "/BoardClient");

                var photoLine = ClientLine("Photo board");
                var avatar = (RectTransform)photoLine.Find("ClientAvatar");
                var name = photoLine.Find("ClientName").GetComponent<TMPro.TMP_Text>();
                Assert.That(name.text, Is.EqualTo("Jamie Morgan"));
                Assert.That(avatar.sizeDelta.x, Is.EqualTo(avatar.sizeDelta.y));
                Assert.That(name.rectTransform.offsetMin.x, Is.GreaterThan(avatar.sizeDelta.x));
                Assert.That(avatar.Find("Avatar/Square/Background").GetComponent<Image>().sprite,
                    Is.SameAs(Sandplay.UI.SessionAvatars.Circle()));
                Assert.That(avatar.GetComponentInChildren<RawImage>().enabled, Is.True);
                Assert.That(ClientLine("Initials board").Find("ClientAvatar").GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo("AR"));
                Assert.That(ClientLine("Test board").Find("ClientAvatar").GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo("?"));
                Assert.That(ClientLine("Unassigned board").Find("ClientAvatar"), Is.Null);

                photoLine.parent.GetComponent<Button>().onClick.Invoke();
                Assert.That(page.Find("BoardPreview/BoardClient/ClientAvatar").GetComponentInChildren<RawImage>().enabled, Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(photo);
                fixture.TearDown();
            }
        }

        [Test]
        public void PhoneBoardsAppendOncePerSwipeAndPullReloadsTheFirstBatch()
        {
            var fixture = new BoardAutoSaveTests();
            fixture.SetUp();
            try
            {
                for (int i = 0; i < 15; i++)
                {
                    string name = "Phone board " + i;
                    SessionManager.Instance.PrepareBoard(name, null);
                    SessionManager.Instance.SaveSession(name);
                }
                Build(390, 780);
                Call("BuildMyBoardsPage");
                var page = _root.transform.Find("MyBoardsPage");
                page.gameObject.SetActive(true);
                Call("RefreshMyBoardsList");
                var scroll = page.Find("MyBoardsListArea/RowsViewport").GetComponent<ScrollRect>();
                var gestures = scroll.GetComponent("MobileListGestures");
                var first = scroll.content.GetChild(0);
                int initialCount = scroll.content.childCount;
                Assert.That(initialCount, Is.InRange(1, 15));

                scroll.verticalNormalizedPosition = 0;
                var drag = BeginListDrag(gestures);
                drag.position -= new Vector2(0, 90);
                ((IDragHandler)gestures).OnDrag(drag);
                int appendedCount = scroll.content.childCount;
                Assert.That(appendedCount, Is.GreaterThan(initialCount));
                Assert.That(scroll.content.GetChild(0), Is.SameAs(first));
                ((IDragHandler)gestures).OnDrag(drag);
                ((IEndDragHandler)gestures).OnEndDrag(drag);
                Assert.That(scroll.content.childCount, Is.EqualTo(appendedCount));

                scroll.verticalNormalizedPosition = 0;
                PullList(gestures, 90);
                Assert.That(scroll.content.childCount, Is.EqualTo(appendedCount));
                scroll.verticalNormalizedPosition = 1;
                PullList(gestures, 28);
                Assert.That(scroll.content.childCount, Is.EqualTo(appendedCount));
                PullList(gestures, 90);
                Assert.That(scroll.content.childCount, Is.EqualTo(initialCount));
            }
            finally { fixture.TearDown(); }
        }

        [Test]
        public void PhoneReceivedReportsRequestTheNextOffsetAndKeepEarlierRows()
        {
            Build(390, 780);
            var service = FriendsClient.Instance;
            var transport = typeof(FriendsClient).GetField("TestTransport", Private);
            var original = transport.GetValue(service);
            var offsets = new System.Collections.Generic.List<int>();
            service.EnsureAccount();
            transport.SetValue(service, (Action<string, object, Action<string>, Action<string>>)((path, body, success, failure) =>
            {
                if (!path.StartsWith("reports/received/?offset=", StringComparison.Ordinal))
                {
                    success("{}");
                    return;
                }
                int offset = int.Parse(path.Substring("reports/received/?offset=".Length));
                offsets.Add(offset);
                success(offset == 0
                    ? "{\"more\":true,\"items\":[{\"report_id\":\"one\",\"table_name\":\"First\"}]}"
                    : "{\"more\":false,\"items\":[{\"report_id\":\"two\",\"table_name\":\"Second\"}]}");
            }));
            try
            {
                Call("BuildReportsPage");
                var page = _root.transform.Find("ReportsPage");
                page.gameObject.SetActive(true);
                var received = page.Find("ReceivedReportsPage");
                var scroll = received.Find("ReceivedReports").GetComponent<ScrollRect>();
                var gestures = scroll.GetComponent("MobileListGestures");
                Assert.That(received.Find("ReceivedReportsRefresh").gameObject.activeSelf, Is.False);
                Assert.That(received.Find("ReceivedReportsPrevious").gameObject.activeSelf, Is.False);
                Assert.That(received.Find("ReceivedReportsNext").gameObject.activeSelf, Is.False);
                ((Action)typeof(SceneBootstrapper).GetField("_refreshReceivedReports", Private).GetValue(_scene))();
                var first = scroll.content.GetChild(0);
                PullList(gestures, -90);
                Assert.That(offsets, Is.EqualTo(new[] { 0, 50 }));
                Assert.That(scroll.content.childCount, Is.EqualTo(2));
                Assert.That(scroll.content.GetChild(0), Is.SameAs(first));
                PullList(gestures, -90);
                Assert.That(offsets.Count, Is.EqualTo(2));
                PullList(gestures, 90);
                Assert.That(offsets, Is.EqualTo(new[] { 0, 50, 0 }));
                Assert.That(scroll.content.childCount, Is.EqualTo(1));
            }
            finally { transport.SetValue(service, original); }
        }

        private static PointerEventData BeginListDrag(Component gestures)
        {
            var drag = new PointerEventData(null) { position = new Vector2(160, 250), pointerId = 1 };
            ((IBeginDragHandler)gestures).OnBeginDrag(drag);
            return drag;
        }

        private static void PullList(Component gestures, float distance)
        {
            var drag = BeginListDrag(gestures);
            drag.position += new Vector2(0, distance);
            ((IDragHandler)gestures).OnDrag(drag);
            ((IEndDragHandler)gestures).OnEndDrag(drag);
        }

        [Test]
        public void EmptyLibraryExpandsInsteadOfShowingAnEmptyInspector()
        {
            Build(1280, 820);
            Call("BuildMyBoardsPage");
            var page = _root.transform.Find("MyBoardsPage");
            var layout = page.GetComponent("BoardsPageLayout");
            layout.GetType().GetMethod("SetHasPreview", Private).Invoke(layout, new object[] { false });
            Assert.That(page.Find("BoardPreview").gameObject.activeSelf, Is.False);
            Assert.That(((RectTransform)page.Find("MyBoardsListArea")).anchorMax.x, Is.EqualTo(1));
        }

        [TestCase(390, 780)]
        [TestCase(1280, 820)]
        public void FirstBoardPromptCentersThreeRowsAndFitsItsAction(int width, int height)
        {
            var fixture = new BoardAutoSaveTests();
            fixture.SetUp();
            var manager = SessionManager.Instance;
            var singleton = typeof(SessionManager).GetProperty("Instance");
            try
            {
                singleton.SetValue(null, null);
                Build(width, height);
                Call("BuildMyBoardsPage");
                var page = _root.transform.Find("MyBoardsPage");
                page.gameObject.SetActive(true);
                Call("RefreshMyBoardsList");
                var card = (RectTransform)page.Find("MyBoardsListArea");
                var scroll = card.Find("RowsViewport").GetComponent<ScrollRect>();
                var empty = (RectTransform)scroll.content.Find("EmptyBoardsState");
                Assert.AreEqual(3, empty.childCount);
                var icon = (RectTransform)empty.GetChild(0);
                var title = (RectTransform)empty.GetChild(1);
                var action = (RectTransform)empty.GetChild(2);
                LayoutRebuilder.ForceRebuildLayoutImmediate(action);
                float top = card.InverseTransformPoint(icon.TransformPoint(new Vector2(0, icon.rect.yMax))).y;
                float bottom = card.InverseTransformPoint(action.TransformPoint(new Vector2(0, action.rect.yMin))).y;
                Assert.AreEqual(card.rect.center.y, (top + bottom) / 2, .1f);
                foreach (var row in new[] { icon, title, action })
                    Assert.AreEqual(card.rect.center.x, card.InverseTransformPoint(row.TransformPoint(row.rect.center)).x, .1f);
                Assert.That(action.rect.width, Is.GreaterThan(60).And.LessThan(card.rect.width * .65f));
                Assert.AreEqual(Localization.Get("menu.empty_action"), action.GetComponentInChildren<TMPro.TMP_Text>().text);
                Assert.IsFalse(card.Find("Footer").gameObject.activeSelf);

                singleton.SetValue(null, manager);
                Call("RefreshMyBoardsList");
                Assert.IsTrue(card.Find("Footer").gameObject.activeSelf);
                Assert.AreEqual(1f, scroll.content.pivot.y);
                Assert.IsNotNull(scroll.content.Find("BoardTableRow_Test board"));
            }
            finally
            {
                singleton.SetValue(null, manager);
                fixture.TearDown();
            }
        }

        [TestCase(1280, 820, "psychologist")]
        [TestCase(390, 780, "psychologist")]
        [TestCase(390, 780, "client")]
        public void ParticipantProfileUsesAccountRoleAndClosesBackToAppointment(int width, int height, string role)
        {
            Build(width, height);
            var appointment = (Transform)Call("ClientDialog", "Appointment", 620f, 640f);
            var profile = (Transform)Call("OpenProfileDialog", (Func<bool>)null);
            var account = new SessionProfile {
                name = "Test participant", user_type = role, therapist = new TherapistProfileData {
                    display_name = "Test therapist", professional_title = "Counsellor", specialties = new[] { "Family therapy" }
                }
            };
            Call("DrawUserProfile", profile, account, (default(byte[]), true), null);
            var labels = Array.ConvertAll(profile.GetComponentsInChildren<TMPro.TMP_Text>(), text => text.text);
            Assert.That(labels, Does.Contain(role == "psychologist" ? "Test therapist" : "Test participant"));
            Assert.That(Array.IndexOf(labels, "Family therapy") >= 0, Is.EqualTo(role == "psychologist"));
            Assert.That(Array.IndexOf(labels, "Counsellor") >= 0, Is.EqualTo(role == "psychologist"));
            Assert.That(profile.parent.parent, Is.EqualTo(appointment.parent));
            profile.Find("Close").GetComponent<Button>().onClick.Invoke();
            Assert.That(profile == null, Is.True);
            Assert.That(appointment.gameObject.activeInHierarchy, Is.True);
        }

        [TestCase(390, 104)]
        [TestCase(850, 81)]
        public void AgendaActionsKeepCompactSurfacesAndFullTapHeight(int width, int expectedRowHeight)
        {
            Build(width, 820);
            var item = new ScheduledSession { id = Guid.NewGuid().ToString(), therapist_id = 4, client_id = 8,
                client_name = "Sample client", status = "in_progress", kind = "online" };
            Call("BuildAgendaRow", _root.transform, item, item.therapist_id, Array.Empty<ClientRecord>(), 0d);
            var row = (RectTransform)_root.transform.Find("Session");
            row.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, expectedRowHeight);
            var layout = row.GetComponent("WorkspaceLayout");
            layout.GetType().GetMethod("Apply", Private).Invoke(layout, null);
            Assert.AreEqual(expectedRowHeight, row.GetComponent<LayoutElement>().preferredHeight);
            var badge = (RectTransform)row.Find("AgendaStatus");
            var label = badge.GetComponentInChildren<TMPro.TMP_Text>();
            Assert.AreEqual(12, label.fontSizeMax);
            Assert.AreEqual(19, badge.rect.height);
            Assert.That(badge.rect.width, Is.EqualTo(Mathf.Ceil(label.preferredWidth) + 14).Within(1));
            var actions = row.GetComponentsInChildren<Sandplay.UI.SandtrayActionButton>(true);
            Assert.AreEqual(3, actions.Length);
            foreach (var action in actions)
            {
                var rect = action.image.rectTransform;
                Assert.AreEqual(30, rect.rect.height);
                Assert.AreEqual(13, action.GetComponentInChildren<TMPro.TMP_Text>(true).fontSizeMax);
                foreach (var offset in new[] { -21.5f, 21.5f })
                {
                    var point = rect.TransformPoint(rect.rect.center + Vector2.up * offset);
                    Assert.IsTrue(RectTransformUtility.RectangleContainsScreenPoint(rect, point, null, action.image.raycastPadding));
                    Assert.IsTrue(RectTransformUtility.RectangleContainsScreenPoint(row, point));
                }
            }
        }

        [TestCase(1280, "Ongoing", 4)]
        [TestCase(390, "进行中", 105)]
        public void OngoingBadgeFollowsTheRenderedTabLabel(int width, string caption, int count)
        {
            Build(width, 800);
            _root.AddComponent<Canvas>();
            Call("BuildSchedulesPage");
            _root.transform.Find("SchedulesPage").gameObject.SetActive(true);
            var button = (Button)typeof(SceneBootstrapper).GetField("_scheduleOngoingTab", Private).GetValue(_scene);
            var label = button.GetComponentInChildren<TMPro.TMP_Text>();
            var badge = (RectTransform)label.transform.Find("OngoingCountBadge");
            var serverCount = typeof(SceneBootstrapper).GetField("_scheduleServerOngoingCount", Private);
            serverCount.SetValue(_scene, count);
            Call("UpdateScheduleBadges", new object[] { null });
            label.text = caption;
            label.ForceMeshUpdate();
            Assert.That(badge.gameObject.activeSelf, Is.True);
            Assert.That(badge.GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo(count > 99 ? "99+" : count.ToString()));
            var last = label.textInfo.characterInfo[label.textInfo.characterCount - 1];
            Assert.That(badge.anchoredPosition.x, Is.EqualTo(last.topRight.x + 2).Within(.1f));
            Assert.That(badge.anchoredPosition.y, Is.GreaterThan(last.baseLine));
            Assert.That(badge.anchoredPosition.x + badge.rect.width, Is.LessThanOrEqualTo(
                label.rectTransform.rect.xMax + badge.rect.width + 2));
            serverCount.SetValue(_scene, 0);
            Call("UpdateScheduleBadges", new object[] { null });
            Assert.That(badge.gameObject.activeSelf, Is.False);
            Assert.That(label.rectTransform.offsetMax.x, Is.Zero);
        }

        [TestCase(1280, 820, true)]
        [TestCase(390, 780, false)]
        public void AgendaUsesMonthRailOrDateStripAndDateOpensBottomSheet(int width, int height, bool desktop)
        {
            Build(width, height);
            Call("BuildSchedulesPage");
            var page = _root.transform.Find("SchedulesPage");
            page.gameObject.SetActive(true);
            var selected = new DateTime(2026, 12, 3);
            typeof(SceneBootstrapper).GetField("_agendaSelectedDate", Private).SetValue(_scene, selected);
            var dates = (System.Collections.Generic.Dictionary<DateTime, int>)typeof(SceneBootstrapper)
                .GetField("_agendaCounts", Private).GetValue(_scene);
            dates[selected] = 2;
            dates[selected.AddDays(-1)] = 1;
            Call("RenderAgendaCalendars");
            var rail = page.Find("MonthCalendar");
            var strip = page.Find("AgendaDateStrip");
            Assert.That(page.Find("ScheduleRefresh").gameObject.activeSelf, Is.EqualTo(desktop));
            Assert.That(rail.gameObject.activeSelf, Is.EqualTo(desktop));
            Assert.That(strip.gameObject.activeSelf, Is.EqualTo(!desktop));
            Assert.That(rail.GetComponentsInChildren<Button>(true).Length, Is.GreaterThan(27));
            void AssertCalendarDots(Transform calendar)
            {
                Assert.That(calendar.Find("2/ScheduleDot"), Is.Not.Null);
                Assert.That(calendar.Find("4/ScheduleDot"), Is.Null);
                var marker = calendar.Find("3/ScheduleDot").GetComponent<Image>();
                Assert.That(marker.rectTransform.anchorMin, Is.EqualTo(new Vector2(.5f, .16f)));
                Assert.That(marker.raycastTarget, Is.False);
            }
            AssertCalendarDots(rail);
            if (desktop) return;
            AssertCalendarDots(strip);
            var dayChip = strip.Find("3");
            Assert.That(dayChip.Find("TabIndicator"), Is.Null);
            Assert.That(dayChip.GetComponent<Image>().color, Is.Not.EqualTo(strip.Find("4").GetComponent<Image>().color));
            Assert.That(dayChip.GetComponent<Outline>().enabled, Is.True);
            strip.GetComponentInChildren<Button>().onClick.Invoke();
            var sheet = (RectTransform)_root.transform.Find("ClientDialog/Card");
            Assert.That(sheet, Is.Not.Null);
            Assert.That(sheet.anchorMin, Is.EqualTo(Vector2.zero));
            Assert.That(sheet.anchorMax, Is.EqualTo(Vector2.right));
            var month = sheet.Find("CalendarMonth");
            Assert.That(month, Is.Not.Null);
            AssertCalendarDots(month);
        }

        [TestCase(1280, 720, false)]
        [TestCase(1280, 720, true)]
        [TestCase(390, 780, false)]
        [TestCase(390, 780, true)]
        public void ReceivedReportGivesTheDocumentTheSpaceBelowItsAppBar(int width, int height, bool fromReports)
        {
            Build(width, height);
            if (fromReports)
                typeof(SceneBootstrapper).GetField("_activeHomeNav", Private).SetValue(_scene, "reports");
            var friends = FriendsClient.Instance;
            var transport = typeof(FriendsClient).GetField("TestTransport", Private);
            var previous = transport.GetValue(friends);
            Action<string> complete = null;
            transport.SetValue(friends, (Action<string, object, Action<string>, Action<string>>)((path, body, success, failure) =>
            {
                if (body == null) complete = success;
            }));
            try
            {
                Call("OpenSharedReport", "notifications/1/", fromReports);
                var card = _root.transform.Find("ClientDialog/Card");
                var document = (RectTransform)card.Find("ReceivedReportDocument");
                var status = card.Find("ReceivedReportStatus");
                var export = (RectTransform)card.Find("ReceivedReportExport");
                var back = (RectTransform)card.Find("ReceivedReportBack");
                Assert.That(status.gameObject.activeSelf, Is.True);
                Assert.That(export.GetComponent<Button>().interactable, Is.False);
                complete("{\"id\":\"1\",\"table_name\":\"Sample\",\"text\":\"Sample report\"}");
                Assert.That(status.gameObject.activeSelf, Is.False);
                Assert.That(export.GetComponent<Button>().interactable, Is.True);
                Assert.That(document.rect.height, Is.GreaterThan(height * .85f));
                Assert.That(export.offsetMin.y - document.offsetMax.y, Is.InRange(0f, 8f));
                Assert.That(document.offsetMin.y, Is.LessThan(10));
                if (fromReports)
                {
                    Assert.That(back, Is.Null);
                    card.Find("Close").GetComponent<Button>().onClick.Invoke();
                    Assert.That(_root.transform.Find("ClientDialog"), Is.Null);
                    Assert.That(typeof(SceneBootstrapper).GetField("_activeHomeNav", Private).GetValue(_scene), Is.EqualTo("reports"));
                }
                else
                {
                    Assert.That(back, Is.Not.Null);
                    Assert.That(back.Find("BackChevron").gameObject.activeSelf, Is.EqualTo(width < 520));
                }
            }
            finally { transport.SetValue(friends, previous); }
        }

        [Test]
        public void CalendarAnchorsSessionGroupsToLocalDates()
        {
            string starts = new DateTimeOffset(2026, 12, 3, 0, 30, 0, TimeSpan.FromHours(8)).ToString("O");
            var item = new ScheduledSession { starts_at = starts };
            var agendaDate = typeof(SceneBootstrapper).GetMethod("AgendaDate", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(agendaDate.Invoke(null, new object[] { item }), Is.EqualTo(DateTimeOffset.Parse(starts).LocalDateTime.Date));
            item.starts_at = "invalid";
            Assert.That(agendaDate.Invoke(null, new object[] { item }), Is.Null);
        }
    }
}
