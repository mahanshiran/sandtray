using System;
using System.Collections.Generic;
using Sandplay.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private enum EntryRole { Legacy, Guest, Therapist, Client }
        private enum EntryButtonStyle { Filled, Outline }

        private GameObject _entryMenuRoot;
        private RectTransform _entrySurface, _entryNavigation;
        private Image _entryMenuBackground;
        private RectTransform _entryAdjustedPage;
        private (Vector2 Min, Vector2 Max, Vector2 Lower, Vector2 Upper) _entryPageBounds;
        private Vector2 _entryWindowSize;
        private EntryRole _entryRole;
        private string _entrySection;
        private bool _entryCompact;
        private bool? _entryPortraitAllowed;
        private float _entryUnit, _entryWidth, _entryHeight, _entryRailWidth;
        private Texture2D _entryTray;
        private const float EntryTabHeight = 70;
        private const float EntrySettingsButtonSize = 44;

        private Color EntryBackground => HomeIsLight ? new Color32(247, 242, 233, 255) : new Color32(16, 25, 29, 255);
        private Color EntryPanel => HomeIsLight ? new Color32(235, 224, 207, 255) : new Color32(27, 44, 49, 255);
        private Color EntrySidebar => HomeIsLight ? new Color32(241, 234, 223, 255) : new Color32(18, 29, 33, 255);
        private Color EntryGroup => HomeIsLight ? EntryBackground : new Color32(21, 31, 36, 255);
        private Color EntryInk => HomeIsLight ? new Color32(9, 48, 57, 255) : new Color32(243, 245, 241, 255);
        private Color EntryMuted => HomeIsLight ? new Color32(87, 88, 66, 255) : new Color32(182, 198, 198, 255);
        private Color EntryLine => HomeIsLight ? new Color32(187, 179, 162, 255) : new Color32(59, 82, 89, 255);
        private Color EntryPrimary => HomeIsLight ? new Color32(15, 60, 62, 255) : new Color32(17, 112, 106, 255);
        private Color EntrySelected => HomeIsLight ? new Color32(221, 232, 216, 255) : new Color32(37, 65, 63, 255);

        private EntryRole CurrentEntryRole
        {
            get
            {
                var backend = BackendClient.Instance;
                if (!backend.IsLoggedIn) return EntryRole.Guest;
                if (backend.IsClientAccount) return EntryRole.Client;
                return backend.IsTherapistAccount ? EntryRole.Therapist : EntryRole.Legacy;
            }
        }

        private bool EntryMenuReady => _mainMenuPanel != null && _mainMenuPanel == _entryMenuRoot;
        private bool UseClientSessionHome(string section) =>
            EntryMenuReady && section == "home" && CurrentEntryRole == EntryRole.Client;
        private bool UseEntryLanding(string section) => EntryMenuReady && section == "home";

        private void TickEntryWorkspace()
        {
            UpdateEntryOrientation();
            if (!EntryMenuReady || !IsHomeMenuActive) return;
            RefreshEntryWorkspace(_activeHomeNav);
            TickEntrySchedule();
            TickRecoveryHome();
        }

        private void UpdateEntryOrientation()
        {
            if (!Application.isMobilePlatform || !EntryMenuReady) return;
            bool portrait = IsHomeMenuActive;
            if (_entryPortraitAllowed == portrait) return;
            _entryPortraitAllowed = portrait;
            Screen.autorotateToPortrait = portrait;
            if (!portrait && Screen.height > Screen.width)
                Screen.orientation = ScreenOrientation.LandscapeLeft;
            Screen.orientation = ScreenOrientation.AutoRotation;
        }

        private void RefreshEntryWorkspace(string section)
        {
            if (!EntryMenuReady || !IsHomeMenuActive) return;
            var menu = (RectTransform)_mainMenuPanel.transform;
            var size = menu.rect.size;
            if (size.x < 1 || size.y < 1) return;
            var role = CurrentEntryRole;
            bool landing = UseEntryLanding(section);
            bool changed = _entryMenuBackground == null || _entryMenuBackground.transform.parent != menu ||
                _entryRole != role || _entrySection != section || (size - _entryWindowSize).sqrMagnitude > .25f ||
                (_entrySurface != null) != landing;
            if (!changed) return;

            RestoreEntryPageBounds();
            RemoveEntryView(_entrySurface);
            RemoveEntryView(_entryNavigation);
            _entrySurface = _entryNavigation = null;
            _entryScheduleTitle = _entryScheduleStatus = null;
            _entryScheduleButton = _entryScheduleListButton = null;
            _therapistRecentBoards = null;
            if (_entryMenuBackground == null || _entryMenuBackground.transform.parent != menu)
                _entryMenuBackground = menu.Find("BackgroundScrim").GetComponent<Image>();
            _entryRole = role;
            _entrySection = section;
            _entryWindowSize = size;
            _entryMenuBackground.color = EntryBackground;
            if (_mainMenuBackground != null) _mainMenuBackground.GetComponent<Image>().color = _entryMenuBackground.color;
            var sidebar = menu.Find("Sidebar");
            bool compactPhone = IsCompactEntryLayout(size, Application.isMobilePlatform);
            if (sidebar != null) sidebar.gameObject.SetActive(false);
            _entryCompact = compactPhone;
            _entryUnit = _entryCompact
                ? Mathf.Min(size.x / 390, size.y / 420)
                : Mathf.Min(size.x / 1280, size.y / 720);
            _entryWidth = _entryCompact ? Mathf.Min(size.x / _entryUnit, 520) : size.x / _entryUnit;
            _entryHeight = size.y / _entryUnit;
            _entryRailWidth = _entryCompact ? 0 : Mathf.Clamp(_entryWidth * .179f, 202, 280);

            bool primary = landing || IsPrimaryHomeSection(section) || section == "boards" || section == "settings";

            if (landing)
            {
                if (_homePages.TryGetValue(section, out var previous) && previous != null) previous.SetActive(false);
                BuildEntryLanding(menu, role);
            }
            else if (primary && role != EntryRole.Guest)
                InsetEntryPage(section);
            if (primary && role != EntryRole.Guest)
                BuildEntryNavigation(menu, role, section);
            if (section == "chats") UpdateChatPresentation();
            if (_secondaryHomeHeader != null)
                ((RectTransform)_secondaryHomeHeader.transform).offsetMin =
                    new Vector2(primary ? _entryRailWidth * _entryUnit : 0,
                        ((RectTransform)_secondaryHomeHeader.transform).offsetMin.y);
        }

        internal static bool IsCompactEntryLayout(Vector2 size, bool mobile)
        {
            float aspect = size.x / size.y;
            return aspect < .92f || mobile && aspect > 1.5f;
        }

        private static void RemoveEntryView(RectTransform view)
        {
            if (view == null) return;
            view.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(view.gameObject);
            else DestroyImmediate(view.gameObject);
        }

        private void InsetEntryPage(string section)
        {
            if (!_homePages.TryGetValue(section, out var page) || page == null) return;
            var rect = (RectTransform)page.transform;
            _entryAdjustedPage = rect;
            _entryPageBounds = (rect.anchorMin, rect.anchorMax, rect.offsetMin, rect.offsetMax);
            bool secondary = !IsPrimaryHomeSection(section);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            bool boards = section == "boards";
            rect.offsetMin = new Vector2(_entryRailWidth * _entryUnit + (_entryCompact ? 12 : boards ? 20 : 26),
                (boards ? 10 : 16) + (_entryCompact ? EntryTabHeight * _entryUnit : 0));
            rect.offsetMax = new Vector2(_entryCompact ? -12 : boards ? -20 : -24,
                boards && UseWorkspaceBoardPage ? -16 : boards ? -68 : secondary ? -72 : -16);
        }

        private void RestoreEntryPageBounds()
        {
            if (_secondaryHomeHeader != null)
            {
                var header = (RectTransform)_secondaryHomeHeader.transform;
                header.offsetMin = new Vector2(0, header.offsetMin.y);
            }
            if (_entryAdjustedPage == null) return;
            _entryAdjustedPage.anchorMin = _entryPageBounds.Min;
            _entryAdjustedPage.anchorMax = _entryPageBounds.Max;
            _entryAdjustedPage.offsetMin = _entryPageBounds.Lower;
            _entryAdjustedPage.offsetMax = _entryPageBounds.Upper;
            _entryAdjustedPage = null;
        }

        private void BuildEntryLanding(RectTransform menu, EntryRole role)
        {
            float tabs = _entryCompact && role != EntryRole.Guest ? EntryTabHeight : 0;
            float width = _entryWidth - (role == EntryRole.Guest ? 0 : _entryRailWidth);
            float height = _entryHeight - tabs;
            _entrySurface = EntryFrame(menu, "EntryWorkspace", width, height,
                (menu.rect.width / _entryUnit - _entryWidth) * .5f + (role == EntryRole.Guest ? 0 : _entryRailWidth));
            var hitArea = _entrySurface.gameObject.AddComponent<Image>();
            hitArea.color = Color.clear;
            _entrySurface.gameObject.AddComponent<RectMask2D>();
            var scroll = _entrySurface.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = _entrySurface;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;
            bool workspace = role == EntryRole.Therapist || role == EntryRole.Legacy;
            float minimum = role == EntryRole.Guest ? 750 : workspace ? (_entryCompact ? 710 : 680) : 500;
            var body = EntryRect(_entrySurface, role.ToString(), 0, 0, width,
                _entryCompact || workspace ? Mathf.Max(height, minimum) : height);
            scroll.content = body;
            if (role == EntryRole.Guest) BuildWelcomeEntry(body);
            else if (role == EntryRole.Client) BuildClientEntry(body);
            else BuildTherapistEntry(body);
            scroll.vertical = _entryCompact || workspace && body.rect.height > height;
            if (role != EntryRole.Guest) RenderEntrySchedule();
        }

        private void BuildEntryNavigation(RectTransform menu, EntryRole role, string selected)
        {
            if (role == EntryRole.Therapist && selected == "chats") selected = "clients";
            var items = new List<(string Key, string Icon, string Label)>
            {
                ("home", "home", "menu.nav_home")
            };
            if (role == EntryRole.Therapist)
                items.Add(("clients", "join", "clients.title"));
            if (!BackendClient.Instance.IsOrganizationTherapist || BackendClient.Instance.ManagedCanCreateSchedules)
                items.Add(("schedules", "calendar", _entryCompact && role != EntryRole.Client ? F("Schedule", "预约") : "entry.schedule"));
            if (role != EntryRole.Client)
                items.Add(("boards", "boards", "entry.boards"));
            if (role != EntryRole.Legacy || BackendClient.Instance.UserType == "normal")
                items.Add(("reports", "report", "entry.reports"));
            if (role != EntryRole.Therapist && CanShowChats && _chatsPage != null)
                items.Add(("chats", "chat", F("Chats", "聊天")));
            if (_entryCompact)
            {
                _entryNavigation = EntryFrame(menu, "BottomNavigation", _entryWidth, EntryTabHeight,
                    (menu.rect.width / _entryUnit - _entryWidth) * .5f);
                _entryNavigation.anchoredPosition = new Vector2(_entryNavigation.anchoredPosition.x,
                    -(_entryHeight - EntryTabHeight) * _entryUnit);
                EntryFill(_entryNavigation, EntrySidebar);
                EntryLineAt(_entryNavigation, 0, 0, _entryWidth, 1);
                float tabWidth = (_entryWidth - 16) / items.Count;
                for (int i = 0; i < items.Count; i++)
                    AddEntryNavItem(_entryNavigation, items[i], selected, 8 + tabWidth * i, 7, tabWidth - 3, 55, true);
                return;
            }
            _entryNavigation = EntryFrame(menu, "WorkspaceSidebar", _entryRailWidth, _entryHeight, 0);
            EntryFill(_entryNavigation, EntrySidebar);
            EntryLineAt(_entryNavigation, _entryRailWidth - 1, 0, 1, _entryHeight);
            EntryBrand(_entryNavigation, 21, 24, _entryRailWidth - 34, 38);
            for (int i = 0; i < items.Count; i++)
                AddEntryNavItem(_entryNavigation, items[i], selected, 8, 93 + i * 57, _entryRailWidth - 17, 51, false);
            AddEntryNavItem(_entryNavigation, ("settings", "settings", "menu.nav_settings"), selected,
                8, _entryHeight - 75, _entryRailWidth - 17, 51, false);
        }

        private void AddEntryNavItem(Transform parent, (string Key, string Icon, string Label) item, string selected,
            float x, float y, float width, float height, bool compact)
        {
            var node = EntryRect(parent, "Nav_" + item.Key, x, y, width, height);
            var surface = EntryFill(node, selected == item.Key ? EntrySelected : Color.clear, rounded: true);
            var button = node.gameObject.AddComponent<Button>();
            button.targetGraphic = surface;
            button.onClick.AddListener(() =>
            {
                if (item.Key == "clients" && _entryCompact) _clientProfileOpen = false;
                ShowHomeSection(item.Key);
            });
            var icon = compact ? EntryRect(node, "Icon", width * .5f - 12, 5, 24, 24) :
                EntryRect(node, "Icon", 16, (height - 28) * .5f, 28, 28);
            if (item.Icon == "chat")
            {
                AddChatGlyph(icon, EntryInk);
                WireChatNavBadge(node);
            }
            else AddHomeIconGraphic(icon, item.Icon, Vector2.zero, Vector2.one, EntryInk);
            if (item.Key == "clients" && CanShowChats && _chatsPage != null) WireChatNavBadge(node);
            if (item.Key == "reports")
            {
                WireReportsBadge(node);
                if (CanUsePersonalClientDirectory) RefreshTherapistReportBadge();
            }
            EntryText(node, item.Label, compact ? 0 : 66, compact ? 28 : 0,
                compact ? width : width - 72, compact ? 23 : height, compact ? 12 : 22,
                bold: selected == item.Key, center: compact);
        }

        private void BuildWelcomeEntry(RectTransform body)
        {
            float width = body.rect.width, height = body.rect.height;
            float right = _entryCompact ? 17 : 27;
            float settingsX = width - right - EntrySettingsButtonSize;
            float signInWidth = _entryCompact ? 133 : 218;
            float signInX = settingsX - signInWidth - 10;
            float signInHeight = _entryCompact ? 44 : 48;
            EntryButton(body, "entry.therapist_signin", signInX, 22, signInWidth, signInHeight, EntryButtonStyle.Outline,
                () => OpenEntryLogin(LoginScreen.EntryMode.SignIn), _entryCompact ? 14 : 23);
            EntrySettingsIcon(body, settingsX, 22 + (signInHeight - EntrySettingsButtonSize) * .5f);
            if (_entryCompact)
            {
                EntryBrand(body, 17, 24, signInX - 27, 40);
                EntryText(body, "entry.headline", 21, 99, width - 42, 98, 38, bold: true);
                EntryText(body, "entry.subtitle", 21, 207, width - 42, 32, 18, muted: true);
                EntryArt(body, 3, 250, width - 6, 214);
                EntryButton(body, "entry.therapist_register", 16, 495, width - 32, 55, EntryButtonStyle.Filled,
                    () => OpenEntryLogin(LoginScreen.EntryMode.Register), 22);
                AddWelcomeRow(body, 16, 574, width - 32, 80, false);
                AddWelcomeRow(body, 16, 654, width - 32, 76, true);
                return;
            }
            float mainHeight = height * .782f;
            float left = 46;
            float textWidth = width * .43f;
            EntryBrand(body, 31, 14, 300, 66);
            EntryText(body, "entry.headline", left, mainHeight * .29f, textWidth, mainHeight * .25f, 61, bold: true);
            EntryText(body, "entry.subtitle", left, mainHeight * .548f, textWidth, 43, 25, muted: true);
            EntryArt(body, width * .347f, mainHeight * .15f, width * .685f, mainHeight * .81f);
            EntryButton(body, "entry.therapist_register", left, mainHeight * .68f, textWidth * .83f, 70,
                EntryButtonStyle.Filled, () => OpenEntryLogin(LoginScreen.EntryMode.Register), 28);
            AddWelcomeRow(body, 0, mainHeight, width * .5f, height - mainHeight, false, center: true);
            AddWelcomeRow(body, width * .5f, mainHeight, width * .5f, height - mainHeight, true, center: true);
            EntryLineAt(body, width * .5f, mainHeight, 1, height - mainHeight);
        }

        private void AddWelcomeRow(Transform parent, float x, float y, float width, float height, bool demo, bool center = false)
        {
            var row = EntryRect(parent, demo ? "DemoRow" : "ClientSignInRow", x, y, width, height);
            var surface = EntryFill(row, Color.clear);
            var button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = surface;
            button.onClick.AddListener(() =>
            {
                if (demo) StartGuestDemo();
                else OpenEntryLogin(LoginScreen.EntryMode.Client);
            });
            EntryLineAt(row, 0, 0, width, 1);
            int headingSize = center ? 34 : 24;
            var heading = EntryText(row, demo ? "entry.demo" : "entry.client_signin", 4, height * .18f,
                width - (center ? 32 : 40), height * .37f, headingSize, bold: true, center: center);
            EntryText(row, demo ? "entry.demo_hint" : "entry.client_hint", 4,
                height * .52f, width - 8, height * .40f, center ? 21 : 14, muted: true, center: center);
            if (center)
                EntryArrow(row, Mathf.Min(width - 36, width * .5f + heading.preferredWidth * .5f),
                    height * .365f - 12, 24);
            else EntryArrow(row, width - 31, 22, 25);
        }

        private void BuildClientEntry(RectTransform body)
        {
            float width = body.rect.width, height = body.rect.height;
            float margin = _entryCompact ? 14 : 25;
            float main = width - margin * 2;
            float headerTop = _entryCompact ? 8 : height * .086f;
            float headerHeight = _entryCompact ? 48 : 61;
            float actionsLeft = BuildClientHomeActions(body, width - margin, headerTop, headerHeight);
            var title = EntryText(body, "entry.your_sessions", margin + 3, headerTop,
                actionsLeft - margin - 13, headerHeight, _entryCompact ? 19 : 52, bold: true);
            title.enableWordWrapping = false;

            float top = _entryCompact ? headerTop + headerHeight + 10 : height * .212f;
            float heroHeight = _entryCompact ? 308 : height * .422f;
            var hero = EntryRect(body, "NextSession", margin, top, main, heroHeight);
            EntryFill(hero, EntryPanel, rounded: true);
            float inset = _entryCompact ? 16 : 33;
            float content = _entryCompact ? main - 2 * inset : main * .49f;
            float textTop = _entryCompact ? 153 : heroHeight * .107f;
            if (_entryCompact) EntryArt(hero, 0, 6, main, 146);
            else EntryArt(hero, main * .46f, 10, main * .55f, heroHeight - 20);
            EntryText(hero, "entry.next_session", inset, textTop, content, _entryCompact ? 22 : 31,
                _entryCompact ? 14 : 24, bold: true, muted: true);
            _entryScheduleTitle = EntryText(hero, "entry.schedule_loading", inset, textTop + (_entryCompact ? 23 : 32), content,
                _entryCompact ? 40 : 60, _entryCompact ? 20 : 44, bold: true);
            _entryScheduleStatus = EntryText(hero, "", inset, textTop + (_entryCompact ? 64 : 95), content,
                _entryCompact ? 27 : 42, _entryCompact ? 14 : 22, muted: true);
            _entryScheduleButton = EntryButton(hero, "entry.join", inset, _entryCompact ? 250 : heroHeight * .64f,
                _entryCompact ? content : content * .62f, _entryCompact ? 44 : 65, EntryButtonStyle.Filled,
                OpenEntrySchedule, _entryCompact ? 16 : 29);

            float codeTop = top + heroHeight + (_entryCompact ? 16 : height * .055f);
            float recoveryHeight = BuildRecoveryHomeRow(body, false, margin, codeTop, main);
            if (recoveryHeight > 0) codeTop += recoveryHeight + 10;
            EntryLineAt(body, margin, codeTop, main, 1);
            EntryText(body, "entry.have_code", margin, codeTop + (_entryCompact ? 10 : 28), main,
                _entryCompact ? 30 : 41, _entryCompact ? 17 : 32, bold: true);
            EntryButton(body, "entry.enter_code", margin, codeTop + (_entryCompact ? 46 : 76),
                _entryCompact ? main : Mathf.Min(284, main), _entryCompact ? 44 : 58, EntryButtonStyle.Outline,
                () => ShowJoinPanel(), _entryCompact ? 16 : 22);
            if (_entryCompact && recoveryHeight > 0)
                body.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(body.rect.height, codeTop + 104));
        }

        private float BuildClientHomeActions(RectTransform body, float right, float top, float height)
        {
            const float desktopSize = 48;
            float visualScale = _entryCompact ? .8f : 1;
            float size = _entryCompact ? 44 : desktopSize;
            float visualSize = desktopSize * visualScale;
            float visualInset = (size - visualSize) * .5f;
            float gap = _entryCompact ? 3 : 8;
            float width = 4 * size + 3 * gap;
            var actions = EntryRect(body, "ClientHomeActions", right - width, top + (height - size) * .5f, width, size);

            Button AddAction(string name, int index, string icon, Action onClick = null)
            {
                var rect = EntryRect(actions, name, index * (size + gap), 0, size, size);
                var button = rect.gameObject.AddComponent<Button>();
                EntryFill(rect, Color.clear);
                var chrome = EntryRect(rect, "Surface", visualInset, visualInset, visualSize, visualSize);
                button.targetGraphic = EntryFill(chrome, HomeChromeButton, rounded: true);
                button.targetGraphic.raycastTarget = false;
                if (icon != null)
                    AddHomeIconGraphic(chrome, icon, new Vector2(.25f, .25f), new Vector2(.75f, .75f), EntryInk);
                if (onClick != null) button.onClick.AddListener(() => onClick());
                return button;
            }

            var scan = AddAction("ClientHomeScan", 0, null, () => ShowJoinPanel(true));
            SetScanButtonIcon(scan);
            var scanIcon = scan.transform.Find("ScanIcon");
            scanIcon.localScale = Vector3.one * visualScale;
            foreach (var stroke in scanIcon.GetComponentsInChildren<Image>())
                stroke.color = EntryInk;
            var notifications = AddAction("ClientHomeNotifications", 1, "bell");
            var badge = WireNotificationCenter(notifications.transform);
            badge.anchoredPosition = new Vector2(-5, -3) * visualScale - Vector2.one * visualInset;
            AddAction("ClientHomeSettings", 2, "settings", () => ShowHomeSection("settings"));

            var profile = AddAction("ClientHomeProfile", 3, null, ShowAccountPopover);
            profile.targetGraphic.color = Color.clear;
            float avatarSize = 40 * visualScale;
            float avatarInset = (size - avatarSize) * .5f;
            var avatar = EntryRect(profile.transform, "Avatar", avatarInset, avatarInset, avatarSize, avatarSize);
            var image = EntryFill(avatar, HomeAvatarBackground);
            image.raycastTarget = false;
            var backend = BackendClient.Instance;
            var label = EntryText(avatar, "", 0, 0, avatarSize, avatarSize, 18 * visualScale, center: true);
            label.text = string.IsNullOrWhiteSpace(backend.UserName) ? "?" :
                System.Globalization.StringInfo.GetNextTextElement(backend.UserName.Trim()).ToUpperInvariant();
            label.color = HomeText;
            avatar.gameObject.AddComponent<AccountAvatar>().SetPerson(backend.UserId, backend.UserAvatarUrl, label);
            return right - width;
        }

        private void OpenEntryNewBoard() => ShowNewBoardDialog("Board " + DateTime.Now.ToString("MMM dd HH:mm"));

        private void EntrySettingsIcon(Transform parent, float x, float y)
        {
            var rect = EntryRect(parent, "Settings", x, y, EntrySettingsButtonSize, EntrySettingsButtonSize);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = EntryFill(rect, Color.clear);
            AddHomeIconGraphic(rect, "settings", new Vector2(.18f, .18f), new Vector2(.82f, .82f), EntryInk);
            button.onClick.AddListener(() => ShowHomeSection("settings"));
        }

        private RectTransform EntryFrame(RectTransform parent, string name, float width, float height, float x)
        {
            var rect = EntryRect(parent, name, x * _entryUnit, 0, width, height);
            rect.localScale = Vector3.one * _entryUnit;
            return rect;
        }

        private static RectTransform EntryRect(Transform parent, string name, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        private TMP_Text EntryText(Transform parent, string key, float x, float y, float width, float height, float size,
            bool bold = false, bool muted = false, bool center = false)
        {
            var rect = EntryRect(parent, key, x, y, width, height);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = GetUIFont();
            label.text = string.IsNullOrEmpty(key) ? "" : Localization.Get(key);
            label.fontSize = size;
            label.enableAutoSizing = true;
            label.fontSizeMin = size * .66f;
            label.fontSizeMax = size;
            label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            label.alignment = center ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
            label.color = muted ? EntryMuted : EntryInk;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.richText = false;
            label.raycastTarget = false;
            return label;
        }

        private Button EntryButton(Transform parent, string key, float x, float y, float width, float height,
            EntryButtonStyle style, Action action, int size)
        {
            var rect = EntryRect(parent, key + "_button", x, y, width, height);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = EntryFill(rect, style == EntryButtonStyle.Filled ? EntryPrimary : Color.clear, rounded: true);
            if (style == EntryButtonStyle.Outline) EntryBorder(rect, EntryInk, 1.6f);
            var text = EntryText(rect, key, 8, 0, width - 16, height, size,
                bold: style != EntryButtonStyle.Outline, center: true);
            if (style == EntryButtonStyle.Filled) text.color = Color.white;
            button.onClick.AddListener(() => action());
            return button;
        }

        private static Image EntryFill(RectTransform rect, Color color, bool rounded = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            if (rounded)
            {
                image.sprite = LoginScreen.GetRoundedFillSprite();
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 2;
            }
            return image;
        }

        private static void EntryBorder(RectTransform rect, Color tint, float weight)
        {
            var border = EntryRect(rect, "Border", 0, 0, rect.rect.width, rect.rect.height).gameObject.AddComponent<Image>();
            border.sprite = LoginScreen.GetRoundedBorderSprite();
            border.type = Image.Type.Sliced;
            border.pixelsPerUnitMultiplier = 3 / weight;
            border.raycastTarget = false;
            border.color = tint;
        }

        private void EntryLineAt(Transform parent, float x, float y, float width, float height)
        {
            EntryFill(EntryRect(parent, "Divider", x, y, width, height), EntryLine).raycastTarget = false;
        }

        private void EntryBrand(Transform parent, float x, float y, float width, float height)
        {
            float iconSize = height * 1.15f;
            var mark = EntryRect(parent, "TrayMark", x, y, iconSize, height).gameObject.AddComponent<RecordSearchGlyph>();
            mark.Icon = RecordSearchGlyph.Kind.Tray;
            mark.color = EntryInk;
            mark.raycastTarget = false;
            EntryText(parent, "menu.title", x + iconSize + 6, y, width - iconSize - 6, height,
                height * .64f, bold: true);
        }

        private void EntryArrow(Transform parent, float x, float y, float size)
        {
            var arrow = EntryRect(parent, "Arrow", x + size / 2, y + size / 2, size, size);
            arrow.pivot = new Vector2(.5f, .5f);
            arrow.localRotation = Quaternion.Euler(0, 0, 180);
            var glyph = arrow.gameObject.AddComponent<RecordSearchGlyph>();
            glyph.Icon = RecordSearchGlyph.Kind.Back;
            glyph.color = EntryInk;
            glyph.raycastTarget = false;
        }

        private void EntryArt(Transform parent, float x, float y, float width, float height)
        {
            if (_entryTray == null) _entryTray = Resources.Load<Texture2D>("UI/Home/WelcomeTray");
            if (_entryTray == null) return;
            float ratio = (float)_entryTray.width / _entryTray.height;
            float fit = Mathf.Min(width, height * ratio);
            var artwork = EntryRect(parent, "SandtrayArtwork", x + (width - fit) * .5f,
                y + (height - fit / ratio) * .5f, fit, fit / ratio).gameObject.AddComponent<RawImage>();
            artwork.texture = _entryTray;
            artwork.raycastTarget = false;
        }
    }
}
