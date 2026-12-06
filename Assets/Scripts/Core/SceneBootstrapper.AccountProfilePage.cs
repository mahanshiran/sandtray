using System;
using Sandplay.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private Transform _accountProfileContent;
        private string _profileReturnSection = "home";

        private bool IsPhoneHomeLayout() => _mainMenuPanel != null &&
            IsCompactEntryLayout(((RectTransform)_mainMenuPanel.transform).rect.size, Application.isMobilePlatform);

        private void ReturnFromHomeSubpage() => ShowHomeSection(
            _activeHomeNav == "profile" ? _profileReturnSection : _primaryHomeSection);

        private void BuildAccountProfilePage()
        {
            var page = CreateHomeSidePage("AccountProfilePage");
            var rect = (RectTransform)page.transform;
            rect.offsetMin = new Vector2(12, 12);
            rect.offsetMax = new Vector2(-12, -68);
            _accountProfileContent = ClientScroll(page.transform, "ProfileContent", 0, 0, 1, 1);
            _accountProfileContent.parent.GetComponent<Image>().color = Color.clear;
            _accountProfileContent.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(0, 4, 2, 8);
            _homePages["profile"] = page;
        }

        private void RefreshAccountProfilePage()
        {
            var account = BackendClient.Instance;
            if (_accountProfileContent == null || !account.IsLoggedIn) return;
            ClearClientChildren(_accountProfileContent);

            var identity = ClientRow(_accountProfileContent, "AccountIdentity", 116);
            StyleWorkspaceCard(identity.GetComponent<Image>());
            var avatar = ClientRect(identity, "Avatar", 0, 0, 0, 0);
            WorkspaceLayout.Top(avatar, 0, 0, 22, 72, 16, -88);
            AddWorkspaceAvatar(avatar, new FriendPerson { id = account.UserId, name = account.UserName, avatar_url = account.UserAvatarUrl });
            var name = ClientText(identity, account.UserName, 23, 0, 0, 0, 0, EntryInk);
            name.fontStyle = FontStyles.Bold;
            name.enableWordWrapping = false;
            name.overflowMode = TextOverflowModes.Ellipsis;
            name.richText = false;
            WorkspaceLayout.Top(name.transform, 0, 1, 24, 35, 102, 14);
            var detail = ClientText(identity, account.IsClientAccount ? F("Client account", "来访者账号") : account.UserEmail,
                15, 0, 0, 0, 0, EntryMuted);
            detail.enableWordWrapping = false;
            detail.overflowMode = TextOverflowModes.Ellipsis;
            detail.richText = false;
            WorkspaceLayout.Top(detail.transform, 0, 1, 62, 24, 102, 14);

            AddAccountProfileAction("EditPersonalProfile", F("Edit profile", "编辑个人资料"), EditAccountProfile);
            if (account.IsTherapistAccount)
                AddAccountProfileAction("EditTherapistProfile", F("Edit therapist profile", "编辑治疗师资料"), OpenTherapistProfile);
            if (!account.IsClientAccount)
            {
                AddAccountProfileAction("AccountSecurity", F("Account security", "账号安全"), () => ShowAccountSecurity(false));
                var usage = AddAccountProfileAction("Btn_ProfileUsage", F("Usage tracking", "用量记录"), () => ShowHostingUsage(),
                    F("Hosting minutes", "主持分钟数"));
                _hostingWalletLabel = usage;
                _hostingWalletNext = 0;
                _hostingWalletUser = -1;
                AddAccountProfileAction("ProfileSubscription", F("VIP plans", "VIP 方案"), () => ShowPaywallPanel(),
                    account.IsSubscribed ? F("VIP active", "VIP 已开通") : F("Free plan", "免费方案"));
            }
            AddAccountProfileAction("ProfileSignOut", F("Log out", "退出登录"), SignOutFromHome, destructive: true);
        }

        private TMP_Text AddAccountProfileAction(string name, string title, Action action, string subtitle = null, bool destructive = false)
        {
            var row = ClientRow(_accountProfileContent, name, subtitle == null ? 57 : 72);
            var surface = row.GetComponent<Image>();
            StyleWorkspaceCard(surface);
            var button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = surface;
            button.onClick.AddListener(() => action());
            var label = ClientText(row, title, 17, 0, 0, 0, 0, destructive ? WorkspaceDangerText : EntryInk);
            WorkspaceLayout.Top(label.transform, 0, 1, subtitle == null ? 11 : 9, 34, 16, 42);
            if (!destructive)
            {
                var chevron = ClientRect(row, "Chevron", 1, .5f, 0, 0);
                chevron.sizeDelta = new Vector2(14, 14);
                chevron.anchoredPosition = new Vector2(-20, 0);
                AddHomeIconGraphic(chevron, "chevron", Vector2.zero, Vector2.one, EntryMuted);
            }
            if (subtitle == null) return null;
            var caption = ClientText(row, subtitle, 13, 0, 0, 0, 0, EntryMuted);
            WorkspaceLayout.Top(caption.transform, 0, 1, 40, 22, 16, 42);
            return caption;
        }

        private Color WorkspaceDangerText => HomeIsLight ? new Color32(166, 35, 43, 255) : new Color32(255, 145, 145, 255);
    }
}
