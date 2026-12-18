using System;
using System.Collections.Generic;
using System.Linq;
using Sandplay.Data;
using Sandplay.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private GameObject _chatsPage;
        private RectTransform _chatInbox, _chatThread, _chatEmpty, _chatList;
        private TMP_InputField _chatSearch;
        private Button _chatAll, _chatUnread, _chatBackToClients;
        private TMP_Text _chatHeading;
        private bool _chatsCompact, _chatUnreadOnly, _workspaceChatOpen;
        private bool _chatReturnsToClient;
        private string _selectedChat;
        private int _chatSummaryGeneration = -1;
        private readonly Dictionary<string, FriendMessage> _chatSummaries = new Dictionary<string, FriendMessage>();
        private readonly Dictionary<string, float> _chatSummaryRetry = new Dictionary<string, float>();
        private int _chatSummaryRequests;

        private static bool CanShowChats => BackendClient.Instance.IsLoggedIn && BackendClient.Instance.ExternalContactsAllowed;

        private Button WorkspaceAction(Transform parent, string label, Action action, bool primary = false)
        {
            var button = ClientButton(parent, label, 0, 0, 1, 0, action, primary);
            StyleWorkspaceAction(button, primary);
            return button;
        }

        private void BuildChatsPage()
        {
            _chatsPage = CreateHomePrimaryPage("ChatsPage");
            _homePages["chats"] = _chatsPage;
            var page = (RectTransform)_chatsPage.transform;
            _chatInbox = ClientRect(page, "Inbox", 0, 0, 1, 1);
            StyleWorkspaceCard(_chatInbox.gameObject.AddComponent<Image>());
            _chatThread = ClientRect(page, "Thread", 0, 0, 1, 1);
            StyleWorkspaceCard(_chatThread.gameObject.AddComponent<Image>());

            _chatHeading = ClientText(_chatInbox, F("Chats", "聊天"), 23, 0, 0, 1, 0, EntryInk);
            _chatHeading.fontStyle = FontStyles.Bold;
            _chatBackToClients = WorkspaceAction(_chatInbox, "", () => ShowHomeSection("clients"));
            _chatBackToClients.name = "BackToClients";
            RecordSearchGlyph.StyleBackButton(_chatBackToClients, EntryInk);
            _chatSearch = ClientInput(_chatInbox, "", F("Search chats", "搜索聊天"), 0, 0, 1, 0, 100);
            _chatSearch.name = "ChatSearch";
            StyleWorkspaceTextField(_chatSearch);
            _chatSearch.onValueChanged.AddListener(_ => RenderChatInbox());
            var filters = CreateWorkspaceFilterRow(_chatInbox, "ChatFilters", 0, 0, 1, 1);
            _chatAll = CreateWorkspaceFilterChip(filters, "ChatAll", F("All", "全部"),
                () => SetChatUnreadFilter(false), !_chatUnreadOnly);
            _chatUnread = CreateWorkspaceFilterChip(filters, "ChatUnread", F("Unread", "未读"),
                () => SetChatUnreadFilter(true), _chatUnreadOnly);

            _chatList = (RectTransform)ClientScroll(_chatInbox, "ChatInbox", 0, 0, 1, 1);
            _chatList.parent.GetComponent<Image>().color = Color.clear;
            var listLayout = _chatList.GetComponent<VerticalLayoutGroup>();
            listLayout.padding = new RectOffset(8, 10, 6, 4);
            _chatEmpty = ClientRect(_chatThread, "NoConversationSelected", 0, 0, 1, 1);
            var empty = ClientText(_chatEmpty, F("Select a conversation", "选择一个聊天"), 18, .05f, .40f, .90f, .20f, EntryMuted);
            empty.alignment = TextAlignmentOptions.Center;

            var service = FriendsClient.Instance;
            UseMobileList(_chatList, service.Refresh);
            service.Changed += RefreshChatServiceState;
            page.gameObject.AddComponent<FriendViewLifetime>().Released = () => service.Changed -= RefreshChatServiceState;

            _chatInbox.gameObject.AddComponent<KeyboardAwareLayout>().Configure(_chatSearch, (size, keyboard) =>
                WorkspaceLayout.Body(_chatList.parent, 0, 1, 155, Mathf.Max(8, keyboard + 6), 1, 1));

            WorkspaceLayout.Track(page, size =>
            {
                _chatsCompact = Application.isMobilePlatform || WorkspaceLayout.Compact(size);
                float rail = _chatsCompact ? size.x : Mathf.Clamp(size.x * .34f, 270, 380);
                float split = _chatsCompact ? 0 : rail / size.x;
                WorkspaceLayout.Body(_chatInbox, 0, _chatsCompact ? 1 : split, 0, 0, 0, _chatsCompact ? 0 : 5);
                WorkspaceLayout.Body(_chatThread, split, 1, 0, 0, _chatsCompact ? 0 : 5);
                WorkspaceLayout.Top(_chatBackToClients.transform, 0, 0, 8, 42, 12, -54);
                WorkspaceLayout.Top(_chatSearch.transform, 0, 1, 59, 44, 12, 12);
                WorkspaceLayout.Top(filters, 0, 1, 111, 37, 12, 12);
                UpdateChatPresentation();
            });
            UpdateChatPresentation();
        }

        private void UpdateChatPresentation()
        {
            if (_chatInbox == null || _chatsPage == null) return;
            bool therapist = BackendClient.Instance.IsTherapistAccount;
            _chatBackToClients.gameObject.SetActive(therapist);
            _chatHeading.fontSize = _chatsCompact ? 20 : 23;
            if (_chatsCompact) _chatBackToClients.GetComponent<Image>().color = Color.clear;
            WorkspaceLayout.Top(_chatHeading.transform, 0, 1, 5, 48, therapist ? 64 : 14, 14);
            _chatInbox.gameObject.SetActive(!_chatsCompact || !_workspaceChatOpen);
            _chatThread.gameObject.SetActive(!_chatsCompact || _workspaceChatOpen);
            _chatEmpty.gameObject.SetActive(!_workspaceChatOpen);
            if (_activeHomeNav != "chats") return;
            bool showNav = !_chatsCompact || !_workspaceChatOpen;
            if (_entryNavigation != null) _entryNavigation.gameObject.SetActive(showNav);
            if (_entryAdjustedPage == _chatsPage.transform && _entryCompact)
            {
                var rect = (RectTransform)_chatsPage.transform;
                LayoutPhonePage(rect, false, showNav);
            }
        }

        private void SetChatUnreadFilter(bool unread)
        {
            _chatUnreadOnly = unread;
            RenderChatInbox();
        }

        private void RefreshChatServiceState()
        {
            if (_chatsPage == null || !_chatsPage.activeInHierarchy || !CanShowChats) return;
            var service = FriendsClient.Instance;
            EnsureChatSummaries(service);
            RenderChatInbox();
            if (Application.isPlaying) WarmChatSummaries(service);
        }

        private void OpenChatsWorkspace()
        {
            if (!CanShowChats || _chatsPage == null) return;
            RefreshChatServiceState();
            if (Application.isPlaying) FriendsClient.Instance.Refresh();
        }

        private void EnsureChatSummaries(FriendsClient service)
        {
            if (_chatSummaryGeneration == service.Generation) return;
            _chatSummaryGeneration = service.Generation;
            _chatSummaries.Clear();
            _chatSummaryRetry.Clear();
            _chatSummaryRequests = 0;
            if (_workspaceChatOpen) CloseFriendChat();
            _selectedChat = null;
        }

        private void WarmChatSummaries(FriendsClient service)
        {
            int generation = service.Generation;
            var people = service.State?.people;
            if (people == null) return;
            float now = Time.unscaledTime;
            foreach (var person in WorkspaceChatContacts(people).OrderByDescending(p => p.unread).Take(12))
            {
                if (_chatSummaryRequests >= 2) break;
                if (person.code == _selectedChat ||
                    (_chatSummaryRetry.TryGetValue(person.code, out float next) && next > now)) continue;
                _chatSummaryRetry[person.code] = now + 90;
                _chatSummaryRequests++;
                service.Request<FriendHistory>("conversation/" + person.code + "/", null, history =>
                {
                    if (this == null || generation != _chatSummaryGeneration) return;
                    _chatSummaryRequests--;
                    RecordChatSummary(person.code, history?.messages?.LastOrDefault());
                    if (_chatsPage != null && _chatsPage.activeInHierarchy) WarmChatSummaries(service);
                }, _ =>
                {
                    if (this != null && generation == _chatSummaryGeneration) _chatSummaryRequests--;
                });
            }
        }

        private void RecordChatSummary(string code, FriendMessage message)
        {
            if (message == null) return;
            if (_chatSummaries.TryGetValue(code, out var previous) && previous.id >= message.id &&
                (previous.id != message.id || previous.state == message.state)) return;
            _chatSummaries[code] = message;
            RenderChatInbox();
        }

        private static bool IsChatContact(FriendPerson person) =>
            person != null && !string.IsNullOrEmpty(person.code) && (person.state == "accepted" || person.state == "removed");

        private static bool HasLinkedChatAccount(ClientRecord record) =>
            record?.Account != null && record.Account.UserId > 0 && record.Account.Backend == BackendClient.BaseUrl;

        private ClientRecord[] LinkedChatClients()
        {
            try { return ClientStore.GetAll().Where(HasLinkedChatAccount).ToArray(); }
            catch (Exception) { return Array.Empty<ClientRecord>(); }
        }

        private static bool MatchesClientAccount(ClientRecord record, FriendPerson person) =>
            record.Account.UserId == person.id && (string.IsNullOrWhiteSpace(record.Account.IdentityCode) ||
                string.Equals(record.Account.IdentityCode, person.code, StringComparison.OrdinalIgnoreCase));

        private IEnumerable<FriendPerson> WorkspaceChatContacts(IEnumerable<FriendPerson> people)
        {
            if (people == null) return Array.Empty<FriendPerson>();
            var contacts = people.Where(IsChatContact);
            var backend = BackendClient.Instance;
            if (backend.IsTherapistAccount)
            {
                var clients = LinkedChatClients();
                return contacts.Where(person => person.user_type == "client" && clients.Any(client => MatchesClientAccount(client, person)));
            }
            if (backend.IsClientAccount)
                return contacts.Where(person => string.IsNullOrEmpty(person.user_type) || person.user_type == "psychologist");
            return contacts;
        }

        private void OpenLinkedClientChat(ClientRecord client)
        {
            if (!CanShowChats || !HasLinkedChatAccount(client)) return;
            var service = FriendsClient.Instance;
            service.EnsureAccount();
            FriendPerson FindContact(FriendsState state) => state?.people?.FirstOrDefault(contact =>
                IsChatContact(contact) && contact.user_type == "client" && MatchesClientAccount(client, contact));
            void Open(FriendPerson person)
            {
                if (this == null || !IsHomeMenuActive || _activeHomeNav != "clients" || _selectedClientId != client.Id) return;
                if (person == null)
                {
                    ShowConnectionError(F("Chat is unavailable for this client account.", "暂时无法与该来访者账号聊天。"));
                    return;
                }
                OpenWorkspaceConversation(person);
                _chatReturnsToClient = _workspaceChatOpen && _friendChatCode == person.code;
            }
            var linked = FindContact(service.State);
            if (linked != null) Open(linked);
            else service.Request<FriendsState>("state/", null, state => Open(FindContact(state)), _ => Open(null));
        }

        private Button BuildClientChatShortcut(Transform parent, string name, Action open, bool showUnread = false, ClientRecord client = null)
        {
            var chat = WorkspaceAction(parent, "", open);
            chat.name = name;
            AddChatGlyph(ClientRect(chat.transform, "ChatIcon", .24f, .24f, .52f, .52f), EntryInk);
            if (showUnread || client != null) WireChatNavBadge(chat.transform, client);
            return chat;
        }

        private void RenderChatInbox()
        {
            if (_chatsPage == null || !_chatsPage.activeInHierarchy || _chatList == null) return;
            var scroll = _chatList.parent.GetComponent<ScrollRect>();
            float position = scroll.verticalNormalizedPosition;
            ClearClientChildren(_chatList);
            var service = FriendsClient.Instance;
            var state = service.State;
            StyleWorkspaceFilterChip(_chatAll, !_chatUnreadOnly);
            StyleWorkspaceFilterChip(_chatUnread, _chatUnreadOnly);
            string query = _chatSearch.text.Trim();
            var contacts = WorkspaceChatContacts(state?.people)
                .Where(person => !_chatUnreadOnly || person.unread > 0)
                .Where(person => query.Length == 0 ||
                    (person.name ?? "").IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                    _chatSummaries.TryGetValue(person.code, out var preview) &&
                    (preview.text ?? "").IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
                .OrderByDescending(person => _chatSummaries.TryGetValue(person.code, out var message) &&
                    DateTimeOffset.TryParse(message.created, out var date) ? date : DateTimeOffset.MinValue)
                .ThenByDescending(person => person.unread).ThenBy(person => person.name).ToArray();

            if (contacts.Length == 0)
            {
                var empty = ClientRow(_chatList, "EmptyChats", 76);
                empty.GetComponent<Image>().color = Color.clear;
                string copy = service.Error ?? (state == null ? F("Loading chats…", "正在加载聊天…") :
                    query.Length > 0 ? F("No matching chats", "没有匹配的聊天") :
                    _chatUnreadOnly ? F("No unread chats", "暂无未读聊天") :
                    BackendClient.Instance.IsTherapistAccount
                        ? F("Chats with your linked clients appear here.", "已关联来访者的聊天会显示在这里。")
                        : BackendClient.Instance.IsClientAccount
                            ? F("Chats with your therapist appear here.", "与治疗师的聊天会显示在这里。")
                            : F("No conversations yet.", "暂无聊天。"));
                ClientText(empty, copy, 16, .04f, 0, .92f, 1, EntryMuted);
            }

            var avatarRecords = LoadScheduleClientRecords();
            foreach (var person in contacts)
            {
                _chatSummaries.TryGetValue(person.code, out var message);
                var row = ClientRow(_chatList, "Chat_" + person.code, 72);
                var surface = row.GetComponent<Image>();
                surface.color = _selectedChat == person.code ? EntrySelected : Color.clear;
                var open = row.gameObject.AddComponent<Button>();
                open.targetGraphic = surface;
                open.onClick.AddListener(() => OpenWorkspaceConversation(person));

                var avatar = ClientRect(row, "Avatar", 0, 0, 0, 0);
                WorkspaceLayout.Top(avatar, 0, 0, 14, 44, 9, -53);
                AddWorkspaceAvatar(avatar, person, FindAvatarClient(avatarRecords, person.id));
                var name = ClientText(row, person.name, 17, 0, 0, 1, 0, EntryInk);
                name.fontStyle = FontStyles.Bold;
                name.enableWordWrapping = false;
                WorkspaceLayout.Top(name.transform, 0, 1, 10, 27, 63, 82);
                string snippet = message?.invitation == true ? F("Session invitation", "会话邀请") :
                    message?.text ?? (person.state == "removed" ? F("Previous conversation", "历史聊天") : FriendStatus(person.presence));
                var previewText = ClientText(row, snippet, 14, 0, 0, 1, 0, EntryMuted);
                previewText.enableWordWrapping = false;
                WorkspaceLayout.Top(previewText.transform, 0, 1, 37, 25, 63, 41);
                if (message != null && DateTimeOffset.TryParse(message.created, out var date))
                {
                    string stamp = date.LocalDateTime.Date == DateTime.Today
                        ? date.LocalDateTime.ToString("t", Localization.Culture) : date.LocalDateTime.ToString("M", Localization.Culture);
                    var time = ClientText(row, stamp, 12, 0, 0, 1, 0, EntryMuted);
                    time.alignment = TextAlignmentOptions.Right;
                    WorkspaceLayout.Top(time.transform, 1, 1, 9, 24, -78, 9);
                }
                if (person.unread > 0)
                {
                    var badge = CreateCountBadge(row, "Unread");
                    ((RectTransform)badge.transform.parent).anchoredPosition = new Vector2(-17, -47);
                    badge.text = person.unread > 99 ? "99+" : person.unread.ToString();
                    badge.transform.parent.gameObject.SetActive(true);
                }
            }
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = Mathf.Clamp01(position);
        }

        private static void AddChatGlyph(RectTransform rect, Color tint, RecordSearchGlyph.Kind icon = RecordSearchGlyph.Kind.Chat)
        {
            var glyph = rect.gameObject.AddComponent<RecordSearchGlyph>();
            glyph.Icon = icon;
            glyph.color = tint;
            glyph.raycastTarget = false;
        }

        private void WireChatNavBadge(Transform nav, ClientRecord client = null)
        {
            var badge = CreateCountBadge(nav, "ChatUnreadBadge");
            var rect = (RectTransform)badge.transform.parent;
            rect.anchorMin = rect.anchorMax = new Vector2(.82f, .66f);
            rect.anchoredPosition = Vector2.zero;
            var service = FriendsClient.Instance;
            void UpdateBadge()
            {
                if (badge == null) return;
                var people = service.State?.people;
                var contacts = client == null ? WorkspaceChatContacts(people) :
                    (people ?? Array.Empty<FriendPerson>()).Where(person => IsChatContact(person) && MatchesClientAccount(client, person));
                long unread = contacts.Sum(person => (long)Math.Max(0, person.unread));
                badge.text = unread > 99 ? "99+" : unread.ToString();
                rect.gameObject.SetActive(unread > 0 && CanShowChats);
            }
            service.Changed += UpdateBadge;
            nav.gameObject.AddComponent<FriendViewLifetime>().Released = () => service.Changed -= UpdateBadge;
            UpdateBadge();
        }

        private void AddWorkspaceAvatar(RectTransform root, FriendPerson person, ClientRecord record = null)
        {
            var image = root.gameObject.AddComponent<Image>();
            image.color = HomeAvatarBackground;
            var initials = string.IsNullOrWhiteSpace(person.name) ? "?" :
                System.Globalization.StringInfo.GetNextTextElement(person.name.Trim()).ToUpperInvariant();
            var label = ClientText(root, initials, 17, 0, 0, 1, 1, HomeText);
            label.alignment = TextAlignmentOptions.Center;
            SetContactAvatar(root, person.id, person.avatar_url, label, record);
        }

        private void OpenWorkspaceConversation(FriendPerson person)
        {
            if (!CanShowChats || _chatThread == null || !WorkspaceChatContacts(new[] { person }).Any()) return;
            if (_clientDialog != null) CloseClientDialog();
            if (_activeHomeNav != "chats") ShowHomeSection("chats");
            if (_workspaceChatOpen && _friendChatCode == person.code && _friendChatWindow != null) return;
            CloseFriendChat();
            _selectedChat = person.code;
            _workspaceChatOpen = true;
            UpdateChatPresentation();
            BuildFriendConversation(person, _chatThread);
            RenderChatInbox();
        }

        private void BackFromWorkspaceConversation()
        {
            bool returnToClient = _chatReturnsToClient;
            CloseFriendChat();
            if (returnToClient) ShowHomeSection("clients");
        }

        private RectTransform CreateWorkspaceConversation(RectTransform host, FriendPerson person)
        {
            var card = ClientRect(host, "ChatConversation", 0, 0, 1, 1);
            _friendChatWindow = card.gameObject;
            _friendChatCode = person.code;
            return card;
        }

        private void OpenConversationActions(FriendPerson person, Button invite, FriendMessage latestReceived)
        {
            var box = ClientDialog(person.name, 420, 282);
            var profile = WorkspaceAction(box, F("View profile", "查看资料"), () => OpenFriendProfile(person));
            var inviteAction = WorkspaceAction(box, F("Invite to session", "邀请加入会话"), () =>
            {
                CloseClientDialog();
                if (invite != null && invite.interactable) invite.onClick.Invoke();
            });
            inviteAction.interactable = invite != null && invite.interactable;
            var report = WorkspaceAction(box, F("Report message", "举报消息"), () =>
            {
                CloseClientDialog();
                OpenFriendMessageReport(latestReceived, blocked => { if (blocked) CloseFriendChat(); });
            });
            report.interactable = latestReceived != null;
            var block = WorkspaceAction(box, F("Block", "屏蔽"), () =>
            {
                ConfirmFriendAction(person, "block", () =>
                {
                    var owner = _clientDialog;
                    FriendsClient.Instance.Request<FriendResult>("relationship/",
                        new FriendAction { code = person.code, action = "block" }, _ =>
                        {
                            if (owner != null && _clientDialog == owner) CloseClientDialog();
                            CloseFriendChat();
                            FriendsClient.Instance.Refresh();
                        }, message => { if (owner != null && _clientDialog == owner) ShowConnectionError(message); });
                });
            });
            var rows = new[] { profile, inviteAction, report, block };
            for (int index = 0; index < rows.Length; index++)
                WorkspaceLayout.Top(rows[index].transform, 0, 1, 59 + 51 * index, 46, 16, 16);
        }
    }
}
