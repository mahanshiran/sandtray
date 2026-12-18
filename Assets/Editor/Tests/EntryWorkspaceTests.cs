using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Sandplay.Core;
using Sandplay.Data;
using Sandplay.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Sandplay.Tests
{
    public sealed class EntryWorkspaceTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private BackendClient _backend;
        private string _token, _type;
        private GameObject _screen;
        private SceneBootstrapper _scene;

        [SetUp]
        public void SetUp()
        {
            _backend = BackendClient.Instance;
            _token = _backend.AccessToken;
            _type = _backend.UserType;
        }

        [TearDown]
        public void TearDown()
        {
            if (_screen != null) Object.DestroyImmediate(_screen);
            typeof(BackendClient).GetProperty("AccessToken").SetValue(_backend, _token);
            typeof(BackendClient).GetProperty("UserType").SetValue(_backend, _type);
        }

        [TestCase("", false)]
        [TestCase("", true)]
        [TestCase("psychologist", false)]
        [TestCase("psychologist", true)]
        [TestCase("normal", false)]
        [TestCase("normal", true)]
        [TestCase("client", false)]
        [TestCase("client", true)]
        public void RoleLandingUsesItsPhoneOrDesktopLayout(string userType, bool compact)
        {
            BuildEntry(userType, compact ? new Vector2(390, 780) : new Vector2(1280, 800));
            var surface = _screen.transform.Find("EntryWorkspace");
            Assert.That(surface, Is.Not.Null);
            Assert.That(_screen.transform.Find("Sidebar").gameObject.activeSelf, Is.False);
            Assert.That(_screen.transform.Find("LegacyPage").gameObject.activeSelf, Is.False);
            var content = surface.GetComponent<ScrollRect>();
            Assert.That(content.vertical, Is.EqualTo(compact));
            Transform Find(string name) => Array.Find(surface.GetComponentsInChildren<Transform>(true), child => child.name == name);
            GameObject FindButton(string key) => Find(key + "_button")?.gameObject;
            if (userType == "")
            {
                var signIn = (RectTransform)FindButton("entry.therapist_signin").transform;
                var settings = (RectTransform)Find("Settings");
                Assert.That(settings.anchoredPosition.x, Is.GreaterThan(signIn.anchoredPosition.x + signIn.rect.width));
                Assert.That(FindButton("entry.therapist_register"), Is.Not.Null);
                Assert.That(Find("ClientSignInRow").GetComponent<Button>(), Is.Not.Null);
                Assert.That(Find("DemoRow").GetComponent<Button>(), Is.Not.Null);

                typeof(SceneBootstrapper).GetMethod("BuildHomeSettingsPage", Private).Invoke(_scene, null);
                settings.GetComponent<Button>().onClick.Invoke();
                Assert.That(_screen.transform.Find("SettingsPage").gameObject.activeSelf, Is.True);
                _screen.transform.Find("SecondaryPageHeader/BackToMainPage").GetComponent<Button>().onClick.Invoke();
                Assert.That(_screen.transform.Find("EntryWorkspace").gameObject.activeSelf, Is.True);
                return;
            }

            var navigation = _screen.transform.Find(compact ? "BottomNavigation" : "WorkspaceSidebar");
            Assert.That(navigation, Is.Not.Null);
            Assert.That(navigation.Find("Nav_schedules"), Is.Not.Null);
            if (userType == "client")
            {
                Assert.That(navigation.Find("Nav_boards"), Is.Null);
                Assert.That(navigation.Find("Nav_home"), Is.Not.Null);
                Assert.That(navigation.Find("Nav_reports"), Is.Not.Null);
                Assert.That(navigation.Find("Nav_settings") == null, Is.EqualTo(compact));
                Assert.That(FindButton("entry.enter_code"), Is.Not.Null);
                Assert.That(FindButton("entry.join").activeSelf, Is.False);
                var title = Find("entry.your_sessions").GetComponent<TMPro.TMP_Text>();
                Assert.That(title.fontSizeMax, Is.EqualTo(compact ? 19 : 52));
                var actions = (RectTransform)Find("ClientHomeActions");
                Assert.That(actions.anchoredPosition.x, Is.GreaterThan(title.rectTransform.anchoredPosition.x + title.rectTransform.rect.width));
                foreach (string name in new[] { "Scan", "Notifications", "Settings", "Profile" })
                {
                    var action = (RectTransform)actions.Find("ClientHome" + name);
                    var button = action.GetComponent<Button>();
                    Assert.That(action.GetComponent<Image>().raycastTarget, Is.True);
                    Assert.That(action.rect.size, Is.EqualTo(Vector2.one * (compact ? 44 : 48)));
                    Assert.That(button.targetGraphic.rectTransform.rect.width, Is.EqualTo(compact ? 38.4f : 48).Within(.01f));
                }
                Assert.That(((RectTransform)actions.Find("ClientHomeProfile/Avatar")).rect.width, Is.EqualTo(compact ? 32 : 40));
                Assert.That(actions.Find("ClientHomeScan/ScanIcon").localScale.x, Is.EqualTo(compact ? .8f : 1));
                var badge = (RectTransform)actions.Find("ClientHomeNotifications/ReportNotificationsBadge");
                Assert.That(badge, Is.Not.Null);
                Assert.That(-actions.anchoredPosition.y - badge.anchoredPosition.y - badge.rect.height * .5f,
                    Is.GreaterThanOrEqualTo(0));

                var pages = (Dictionary<string, GameObject>)typeof(SceneBootstrapper).GetField("_homePages", Private).GetValue(_scene);
                foreach (string tab in new[] { "schedules", "reports" })
                {
                    var page = new GameObject(tab, typeof(RectTransform));
                    page.transform.SetParent(_screen.transform, false);
                    pages[tab] = page;
                    navigation.Find("Nav_" + tab).GetComponent<Button>().onClick.Invoke();
                    Assert.That(page.activeInHierarchy, Is.True);
                    Assert.That(_screen.transform.Find("EntryWorkspace"), Is.Null);
                    navigation = _screen.transform.Find(compact ? "BottomNavigation" : "WorkspaceSidebar");
                    navigation.Find("Nav_home").GetComponent<Button>().onClick.Invoke();
                    Assert.That(page.activeInHierarchy, Is.False);
                    Assert.That(_screen.transform.Find("EntryWorkspace").gameObject.activeInHierarchy, Is.True);
                    navigation = _screen.transform.Find(compact ? "BottomNavigation" : "WorkspaceSidebar");
                }
            }
            else
            {
                Assert.That(navigation.Find("Nav_boards"), Is.Not.Null);
                Assert.That(FindButton("entry.host"), Is.Not.Null);
                Assert.That(FindButton("entry.new_board"), Is.Not.Null);
                Assert.That(FindButton("entry.add_client") != null, Is.EqualTo(userType == "psychologist"));
                Assert.That(Find("RecentBoards"), Is.Not.Null);
                Assert.That(navigation.Find("Nav_reports"), Is.Not.Null);
            }
        }

        [Test]
        public void ClientScheduleSelectsTheirLiveRoomBeforeUpcomingAppointments()
        {
            var now = DateTimeOffset.Now;
            ScheduledSession Appointment(string id, int client, string status, string code, int minutes) => new ScheduledSession
            {
                id = id, client_id = client, therapist_id = 3, kind = "online", status = status,
                room_code = code, starts_at = now.AddMinutes(minutes).ToString("O")
            };
            var upcoming = new ScheduleList { items = new[] { Appointment("next", 27, "accepted", null, 45) } };
            var ongoing = new ScheduleList { items = new[]
            {
                Appointment("foreign", 99, "in_progress", "123456", -60),
                Appointment("completed", 27, "completed", "123456", -45),
                Appointment("live", 27, "in_progress", "123456", -5)
            } };
            var select = typeof(SceneBootstrapper).GetMethod("SelectEntryAppointment", BindingFlags.Static | BindingFlags.NonPublic);
            ScheduledSession Select(int user) => (ScheduledSession)select.Invoke(null, new object[] { upcoming, ongoing, user, true });
            Assert.That(Select(27).id, Is.EqualTo("live"));
            Assert.That(Select(99).id, Is.EqualTo("foreign"));
            Assert.That(Select(88), Is.Null);
        }

        [TestCase(390, 780)]
        [TestCase(1280, 800)]
        public void RestartedTherapistSeesSavedRecoveryImmediatelyBelowHostingCard(int width, int height)
        {
            WithRecoveryJournal(true, false, _ =>
            {
                BuildEntry("psychologist", new Vector2(width, height));
                RectTransform Find(string name) => Array.Find(_screen.GetComponentsInChildren<RectTransform>(true), child => child.name == name);
                var hero = Find("StartSession");
                var row = Find("SessionRecoveryRow");
                var recent = Find("RecentBoards");
                var resume = (RectTransform)row.Find("recovery.resume_button");
                var end = row.Find("recovery.end_button").GetComponent<Button>();
                var endRect = (RectTransform)end.transform;
                Assert.That(resume, Is.Not.Null);
                Assert.That(end.targetGraphic.color.r, Is.GreaterThan(end.targetGraphic.color.g));
                Assert.That(endRect.anchoredPosition.x + endRect.rect.width, Is.LessThan(resume.anchoredPosition.x));
                Assert.That(row.anchoredPosition.y, Is.LessThan(hero.anchoredPosition.y - hero.rect.height));
                Assert.That(recent.anchoredPosition.y, Is.LessThan(row.anchoredPosition.y - row.rect.height));

                Set("_safeArea", _screen);
                end.onClick.Invoke();
                var dialog = _screen.transform.Find("ClientDialog");
                var texts = dialog.GetComponentsInChildren<TMPro.TMP_Text>();
                Assert.That(Array.Exists(texts, t => t.text == Localization.Get("recovery.end_title")), Is.True);
                Assert.That(Array.Exists(texts, t => t.text == Localization.Get("recovery.end_home_confirm")), Is.True);
                Array.Find(dialog.GetComponentsInChildren<Button>(),
                    b => b.GetComponentInChildren<TMPro.TMP_Text>().text == Localization.Get("dialog.cancel")).onClick.Invoke();
                Assert.That(_screen.transform.Find("ClientDialog"), Is.Null);
                Assert.That(row.gameObject.activeInHierarchy, Is.True);

                Set("_scheduleFilter", 1);
                var list = new GameObject("Schedule list", typeof(RectTransform));
                list.transform.SetParent(_screen.transform, false);
                Assert.That(typeof(SceneBootstrapper).GetMethod("AddImmediateRecoveryScheduleRow", Private)
                    .Invoke(_scene, new object[] { list.transform }), Is.True);
                Assert.That(list.transform.Find("ImmediateSessionRecovery").GetComponentInChildren<Button>()
                    .GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo(Localization.Get("recovery.resume")));
            });
        }

        [TestCase(390, 780)]
        [TestCase(1280, 800)]
        public void PreviouslyJoinedClientCanRejoinFromHomeAndScheduleWhileHostIsAway(int width, int height)
        {
            WithRecoveryJournal(false, true, id =>
            {
                BuildEntry("client", new Vector2(width, height));
                var appointment = new ScheduledSession { id = id, kind = "online", status = "in_progress",
                    client_id = _backend.UserId, therapist_id = _backend.UserId + 1 };
                Set("_entryScheduleOwner", _backend.UserId);
                Set("_entryScheduleEpoch", LocalAccountStorage.Epoch);
                Set("_entryScheduleLoaded", true);
                Set("_entryAppointment", appointment);
                typeof(SceneBootstrapper).GetMethod("RenderEntrySchedule", Private).Invoke(_scene, null);
                var action = (Button)typeof(SceneBootstrapper).GetField("_entryScheduleButton", Private).GetValue(_scene);
                var status = (TMPro.TMP_Text)typeof(SceneBootstrapper).GetField("_entryScheduleStatus", Private).GetValue(_scene);
                Assert.That(action.GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo(Localization.Get("recovery.rejoin")));
                Assert.That(status.text, Is.EqualTo(Localization.Get("recovery.host_wait")));
                typeof(SceneBootstrapper).GetMethod("UpdateScheduleRowAction", Private).Invoke(_scene,
                    new object[] { action, status, appointment, _backend, DateTimeOffset.Now, false });
                Assert.That(action.gameObject.activeSelf, Is.True);
                Assert.That(action.GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo(Localization.Get("recovery.rejoin")));
            });
        }

        private void WithRecoveryJournal(bool host, bool scheduled, Action<string> test)
        {
            WithIsolatedLocalAccount((id, directory) =>
            {
                const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
                var region = typeof(BackendClient).Assembly.GetType("Sandplay.Core.AccountRegion")
                    .GetProperty("Current", flags).GetValue(null);
                var journal = Path.Combine(directory, $"session-recovery-{region}-{_backend.UserId}.json");
                File.WriteAllText(journal, $"{{\"Sessions\":[{{\"Id\":\"{id}\",\"Host\":{host.ToString().ToLowerInvariant()}," +
                    $"\"Scheduled\":{scheduled.ToString().ToLowerInvariant()},\"BoardName\":\"Saved tray\",\"Connected\":true}}]}}");
                test(id);
            });
        }

        private void WithIsolatedLocalAccount(Action<string, string> test)
        {
            const int user = 792952;
            string id = Guid.NewGuid().ToString("D");
            string directory = Path.Combine(Path.GetTempPath(), id);
            Directory.CreateDirectory(directory);
            var userProperty = typeof(BackendClient).GetProperty("UserId");
            object previousId = userProperty.GetValue(_backend);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var scope = typeof(LocalAccountStorage).GetField("scope", flags);
            var status = typeof(LocalAccountStorage).GetField("activationStatus", flags);
            object previousScope = scope.GetValue(null), previousStatus = status.GetValue(null);
            try
            {
                userProperty.SetValue(_backend, user);
                scope.SetValue(null, new LocalStorageScope(directory, user, () => _backend.UserId));
                status.SetValue(null, new LocalOwnershipActivation.Status());
                test(id, directory);
            }
            finally
            {
                scope.SetValue(null, previousScope);
                status.SetValue(null, previousStatus);
                userProperty.SetValue(_backend, previousId);
                Directory.Delete(directory, true);
            }
        }

        [TestCase(390, 780, "recovery.ended_title", "recovery.ended_by_host")]
        [TestCase(1280, 800, "recovery.rejoin_failed_title", "recovery.unavailable")]
        public void SessionNoticeShowsTheOutcomeInACompactDismissibleDialog(int width, int height, string titleKey, string messageKey)
        {
            BuildEntry("client", new Vector2(width, height));
            Set("_safeArea", _screen);
            _scene.ShowLockedFeatureDialog(Localization.Get(messageKey), titleKey, offerUpgrade: false);

            var card = (RectTransform)_screen.transform.Find("LockedDialog/Box");
            var title = card.Find("Title").GetComponent<TMPro.TMP_Text>();
            var message = card.Find("Msg").GetComponent<TMPro.TMP_Text>();
            Assert.That(title.text, Is.EqualTo(Localization.Get(titleKey)).And.Not.EqualTo(titleKey));
            Assert.That(message.text, Is.EqualTo(Localization.Get(messageKey)).And.Not.EqualTo(messageKey));
            Assert.That(card.rect.size, Is.EqualTo(new Vector2(Mathf.Min(width - 32, 440), 220)));
            Assert.That(card.Find("Accent"), Is.Null);
            Assert.That(card.Find("Btn_Upgrade"), Is.Null);
            card.Find("Btn_Close").GetComponent<Button>().onClick.Invoke();
            Assert.That(_screen.transform.Find("LockedDialog"), Is.Null);
            Assert.That(_screen.transform.Find("EntryWorkspace").gameObject.activeSelf, Is.True);
        }

        [TestCase(390, 780)]
        [TestCase(1280, 800)]
        public void SubmissionRequiresTwoFailedRetriesToCloseAndShowsCheckOnlyWithReceipt(int width, int height)
        {
            WithIsolatedLocalAccount((id, directory) =>
            {
                BuildEntry("client", new Vector2(width, height));
                Set("_safeArea", _screen);
                Set("_testUploadOwner", _backend.UserId);
                Set("_testUploadEpoch", LocalAccountStorage.Epoch);
                Set("_testUploadBusy", true);
                Set("_testUploadId", id);
                var authority = (string)typeof(BackendClient).GetProperty("BaseUrl", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                var outbox = new TestSubmissionOutbox(directory, _backend.UserId, authority);
                const string snapshot = "{\"PlacedObjects\":[]}";
                outbox.Enqueue(id, "Final tray", snapshot);
                var show = typeof(SceneBootstrapper).GetMethod("ShowTestSubmissionStatus", Private);
                var fail = typeof(SceneBootstrapper).GetMethod("RecordTestUploadFailure", Private);
                show.Invoke(_scene, new object[] { id, true });
                var dialog = _screen.transform.Find("ClientDialog");
                var close = dialog.Find("Card/Close").GetComponent<Button>();
                var action = dialog.Find("Card/TestUploadAction").GetComponent<Button>();
                var check = (RectTransform)dialog.Find("Card/SavedCheck");
                var escape = (Action)typeof(KeyboardFocusScope).GetField("escapeRequested", Private)
                    .GetValue(dialog.GetComponent<KeyboardFocusScope>());
                Assert.That(action.interactable, Is.False);
                Assert.That(close.gameObject.activeSelf, Is.False);
                Assert.That(check.gameObject.activeSelf, Is.False);
                escape();
                Assert.That(dialog.gameObject.activeSelf, Is.True);

                Set("_testUploadBusy", false);
                fail.Invoke(_scene, new object[] { Guid.NewGuid().ToString(), "Other upload failed" });
                for (int i = 0; i < 2; i++)
                {
                    fail.Invoke(_scene, new object[] { id, "Upload failed" });
                    Assert.That(close.gameObject.activeSelf, Is.False);
                    close.onClick.Invoke();
                    Assert.That(dialog.gameObject.activeSelf, Is.True);
                    Assert.That(check.gameObject.activeSelf, Is.False);
                }
                fail.Invoke(_scene, new object[] { id, "Upload failed" });
                Assert.That(close.gameObject.activeSelf, Is.True);
                escape();
                Assert.That(dialog == null, Is.True);
                Assert.That(outbox.Read(id).Snapshot, Is.EqualTo(snapshot));

                Assert.Throws<InvalidDataException>(() => outbox.Confirm(id, "different snapshot"));
                outbox.Confirm(id, snapshot);
                show.Invoke(_scene, new object[] { id, true });
                dialog = _screen.transform.Find("ClientDialog");
                check = (RectTransform)dialog.Find("Card/SavedCheck");
                Assert.That(check.gameObject.activeSelf, Is.True);
                Assert.That(check.anchorMin, Is.EqualTo(new Vector2(.5f, .5f)));
                Assert.That(check.anchoredPosition, Is.EqualTo(Vector2.zero));
                Assert.That(check.GetComponentInChildren<RecordSearchGlyph>().Icon, Is.EqualTo(RecordSearchGlyph.Kind.Check));
                Assert.That(dialog.Find("Card/Close").gameObject.activeSelf, Is.False);
                action = dialog.Find("Card/TestUploadAction").GetComponent<Button>();
                Assert.That(action.GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo(FriendsClient.Text("Done", "完成")));
                action.onClick.Invoke();
                Assert.That(dialog == null, Is.True);
            });
        }

        [TestCase(390, 780)]
        [TestCase(1280, 800)]
        public void TherapistUpcomingCardDistinguishesScheduleListFromSessionDetails(int width, int height)
        {
            BuildEntry("psychologist", new Vector2(width, height));
            Set("_entryScheduleOwner", _backend.UserId);
            Set("_entryScheduleEpoch", Sandplay.Data.LocalAccountStorage.Epoch);
            Set("_entryScheduleLoaded", true);
            var card = Array.Find(_screen.GetComponentsInChildren<RectTransform>(true), child => child.name == "UpcomingSession");
            var list = (RectTransform)card.Find("entry.view_schedule_button");
            var quick = card.Find("entry.schedule_session_button");
            var render = typeof(SceneBootstrapper).GetMethod("RenderEntrySchedule", Private);
            string Label(Transform button) => button.GetComponentInChildren<TMPro.TMP_Text>(true).text;

            render.Invoke(_scene, null);
            Assert.That(quick.gameObject.activeSelf, Is.True);
            Assert.That(Label(quick), Is.EqualTo(Localization.Get("entry.schedule_session")));
            Set("_entryAppointment", new ScheduledSession { id = "next", starts_at = DateTimeOffset.Now.AddHours(1).ToString("O") });
            render.Invoke(_scene, null);
            Assert.That(Label(list), Is.EqualTo(Localization.Get("entry.view_schedule")));
            Assert.That(Label(quick), Is.EqualTo(Localization.Get("entry.session_details")));
            Assert.That(list.anchorMax.x, Is.EqualTo(.5f));

            Set("_entryAppointment", null);
            Set("_entryScheduleFailed", true);
            render.Invoke(_scene, null);
            Assert.That(quick.gameObject.activeSelf, Is.False);
            Assert.That(list.anchorMax.x, Is.EqualTo(1f));
        }

        [TestCase("entry.therapist_signin_button", false, false)]
        [TestCase("entry.therapist_register_button", true, false)]
        [TestCase("ClientSignInRow", false, true)]
        public void WelcomeActionOpensTheExpectedAuthenticationForm(string clicked, bool registration, bool client)
        {
            BuildEntry("", new Vector2(390, 780));
            Set("_canvasGo", _screen);
            var button = Array.Find(_screen.GetComponentsInChildren<Button>(true), candidate => candidate.name == clicked);
            Assert.That(button, Is.Not.Null);
            button.onClick.Invoke();
            var login = _screen.GetComponentInChildren<LoginScreen>();
            Assert.That(login, Is.Not.Null);
            var card = login.transform.Find("SafeArea/FormViewport/Card");
            Assert.That(card.Find("Brand"), Is.Null);
            Assert.That(login.transform.Find("SafeArea/AppBar/Heading").GetComponent<TMPro.TMP_Text>().text, Is.EqualTo(Localization.Get(
                client ? "entry.client_signin" : registration ? "entry.therapist_register" : "entry.therapist_signin")));
            foreach (var path in new[] { "EmailRow/EmailField", "PassRow/PassField" })
            {
                var input = card.Find(path).GetComponent<TMPro.TMP_InputField>();
                Assert.That(input.textViewport.GetComponent<RectMask2D>(), Is.Not.Null);
                Assert.That(input.textComponent.transform.parent, Is.EqualTo(input.textViewport));
                Assert.That(input.caretWidth, Is.GreaterThan(1));
            }
            var username = card.Find("EmailRow/EmailField").GetComponent<TMPro.TMP_InputField>();
            var password = card.Find("PassRow/PassField").GetComponent<TMPro.TMP_InputField>();
            Assert.That(username.keyboardType, Is.EqualTo(TouchScreenKeyboardType.EmailAddress));
            Assert.That(username.characterValidation, Is.EqualTo(TMPro.TMP_InputField.CharacterValidation.None));
            Assert.That(password.inputType, Is.EqualTo(TMPro.TMP_InputField.InputType.Password));
            password.text = "mIxEd !7";
            var eye = card.Find("PassRow/PasswordToggle").GetComponent<Button>();
            eye.onClick.Invoke();
            Assert.That(password.keyboardType, Is.EqualTo(TouchScreenKeyboardType.Search));
            Assert.That(password.inputType, Is.EqualTo(TMPro.TMP_InputField.InputType.Standard));
            eye.onClick.Invoke();
            Assert.That(password.inputType, Is.EqualTo(TMPro.TMP_InputField.InputType.Password));
            Assert.That(password.text, Is.EqualTo("mIxEd !7"));
            Assert.That(card.Find("AccountRegion").gameObject.activeSelf, Is.EqualTo(registration));
            Assert.That(card.Find("SocialSignInRow").gameObject.activeSelf, Is.False);
            Assert.That(card.Find("ToggleBtn").gameObject.activeSelf, Is.EqualTo(!client));
            Assert.That(card.Find("ClientSignInHint") != null, Is.EqualTo(client));
        }

        [TestCase(390)]
        [TestCase(1280)]
        public void BoardReportListOffersThreeActionsForAnUnassignedDraft(int width)
        {
            var fixture = new BoardAutoSaveTests();
            fixture.SetUp();
            try
            {
                var manager = SessionManager.Instance;
                manager.AssignClient("Test board", "");
                var draft = manager.CreateBoardReportDraft("Test board");
                BuildEntry("psychologist", new Vector2(width, 800));
                Set("_safeArea", _screen);
                typeof(SceneBootstrapper).GetMethod("OpenBoardReportList", Private)
                    .Invoke(_scene, new object[] { "Test board" });
                var panel = _screen.transform.Find("ClientDialog/Card");
                Assert.That(panel, Is.Not.Null);
                var row = panel.Find("BoardReports/Content/BoardReport");
                Assert.That(row, Is.Not.Null);
                var actions = row.GetComponentsInChildren<Button>();
                Assert.That(actions.Length, Is.EqualTo(3));
                Assert.That(actions, Has.All.Matches<Button>(button => button.interactable));
                Assert.That(panel.GetComponentsInChildren<TMPro.TMP_Text>(), Has.Some.Matches<TMPro.TMP_Text>(
                    label => label.text == Localization.Get("board.client_label", "-")));

                System.Array.Find(actions, button => button.GetComponentInChildren<TMPro.TMP_Text>().text ==
                    Localization.Get("reports.delete")).onClick.Invoke();
                var confirmation = _screen.transform.Find("ClientDialog/Card");
                Assert.That(confirmation, Is.Not.SameAs(panel));
                System.Array.Find(confirmation.GetComponentsInChildren<Button>(), button =>
                    button.GetComponentInChildren<TMPro.TMP_Text>().text == Localization.Get("dialog.cancel")).onClick.Invoke();
                Assert.That(manager.LoadSessionData("Test board").Reports[0].ReportId, Is.EqualTo(draft.ReportId));
            }
            finally { fixture.TearDown(); }
        }

        private void BuildEntry(string userType, Vector2 size)
        {
            typeof(BackendClient).GetProperty("AccessToken").SetValue(_backend, userType == "" ? "" : "test-only");
            typeof(BackendClient).GetProperty("UserType").SetValue(_backend, userType);
            _screen = new GameObject("Entry Test", typeof(RectTransform));
            ((RectTransform)_screen.transform).sizeDelta = size;
            _scene = _screen.AddComponent<SceneBootstrapper>();
            Set("_mainMenuPanel", _screen);
            Set("_entryMenuRoot", _screen);
            var scrim = new GameObject("BackgroundScrim", typeof(RectTransform), typeof(Image));
            scrim.transform.SetParent(_screen.transform, false);
            var sidebar = new GameObject("Sidebar", typeof(RectTransform));
            sidebar.transform.SetParent(_screen.transform, false);
            const string section = "home";
            var legacyPage = new GameObject("LegacyPage", typeof(RectTransform));
            legacyPage.transform.SetParent(_screen.transform, false);
            var pages = (Dictionary<string, GameObject>)typeof(SceneBootstrapper).GetField("_homePages", Private).GetValue(_scene);
            pages[section] = legacyPage;
            typeof(SceneBootstrapper).GetMethod("ShowHomeSection", Private).Invoke(_scene, new object[] { section });
        }

        private void Set(string field, object value) => typeof(SceneBootstrapper).GetField(field, Private).SetValue(_scene, value);
    }

}
