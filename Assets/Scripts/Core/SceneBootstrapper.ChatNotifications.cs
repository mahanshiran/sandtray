using System;
using System.Linq;
using Sandplay.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private FriendsClient _chatNotificationService;
        private int _chatIconBadge = -1;

        private void WireChatNotifications()
        {
            _chatNotificationService = FriendsClient.Instance;
            _chatNotificationService.Changed += SyncChatIconBadge;
            _chatNotificationService.NewUnread += OnNewChatActivity;
            SyncChatIconBadge();
        }

        private void UnwireChatNotifications()
        {
            if (_chatNotificationService == null) return;
            _chatNotificationService.Changed -= SyncChatIconBadge;
            _chatNotificationService.NewUnread -= OnNewChatActivity;
            DesktopChatNotifications.Clear();
        }

        private void SyncChatIconBadge()
        {
            var push = MobilePushClient.Instance;
            bool enabled = CanShowChats && push.Enabled && push.Preference("messages");
            long unread = enabled ? WorkspaceChatContacts(_chatNotificationService.State?.people)
                .Sum(person => (long)Math.Max(0, person.unread)) : 0;
            int count = (int)Math.Min(unread, int.MaxValue);
            if (_chatIconBadge == count) return;
            _chatIconBadge = count;
            push.SetChatBadge(count);
            DesktopChatNotifications.SetBadge(count);
        }

        private void OnNewChatActivity(FriendPerson[] people)
        {
            if (_safeArea == null || !CanShowChats) return;
            var push = MobilePushClient.Instance;
            if (!push.Preference("messages")) return;
            var person = WorkspaceChatContacts(people).OrderByDescending(contact => contact.latest_unread_id)
                .FirstOrDefault(contact => _friendChatCode != contact.code || _canReadCurrentChat?.Invoke() != true);
            if (person == null) return;
            if (!Application.isFocused)
            {
                if (push.Enabled) DesktopChatNotifications.Show(Application.productName, Localization.Get("chat.new_message"));
                return;
            }
            if (_notificationHeadsUp != null && _notificationHeadsUp.name == "SessionInvitationHeadsUp") return;
            ShowChatHeadsUp(person);
        }

        private void ShowChatHeadsUp(FriendPerson person)
        {
            HideNotificationHeadsUp();
            var card = ClientRect(_safeArea.transform, "ChatHeadsUp", .5f, 1, 0, 0);
            _notificationHeadsUp = card.gameObject;
            card.pivot = new Vector2(.5f, 1);
            card.sizeDelta = new Vector2(Mathf.Min(460, ((RectTransform)_safeArea.transform).rect.width - 24), 72);
            card.anchoredPosition = new Vector2(0, -12);
            StyleWorkspaceCard(card.gameObject.AddComponent<Image>());
            var canvas = card.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = 140;
            card.gameObject.AddComponent<GraphicRaycaster>();
            card.gameObject.AddComponent<CanvasGroup>().alpha = 0;
            AddChatGlyph(ClientRect(card, "ChatIcon", .035f, .31f, .08f, .38f), EntryInk);
            var title = ClientText(card, Localization.Get("chat.new_message"), 15, .15f, .53f, .53f, .29f, HomeText);
            title.fontStyle = FontStyles.Bold;
            var sender = ClientText(card, person.name, 13, .15f, .17f, .54f, .28f, HomeMuted);
            sender.enableWordWrapping = false;

            string region = AccountRegion.Current;
            int userId = BackendClient.Instance.UserId;
            var open = ClientButton(card, "chat.open", .71f, .18f, .25f, .64f, () =>
            {
                HideNotificationHeadsUp();
                var backend = BackendClient.Instance;
                if (!backend.IsLoggedIn || backend.UserId != userId || AccountRegion.Current != region) return;
                var current = WorkspaceChatContacts(_chatNotificationService.State?.people)
                    .FirstOrDefault(contact => contact.code == person.code);
                if (current != null) OpenFriendConversation(current);
            }, true);
            StyleWorkspaceAction(open, true);
            card.SetAsLastSibling();
            UITapHaptics.NotificationReceived();
            _notificationHeadsUpRoutine = StartCoroutine(HideNotificationHeadsUpAfter(card.gameObject, 5f, true));
        }
    }
}
