using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Sandplay.Core;
using Sandplay.Data;
using Sandplay.Objects;
using Sandplay.UI;

namespace Sandplay.Core
{
    /// <summary>
    /// SceneBootstrapper partial — Main Menu & Board Management UI
    /// </summary>
    public partial class SceneBootstrapper : MonoBehaviour
    {
        private GameObject _boardListContent;
        private GameObject _homeDashboardContent;
        private GameObject _myBoardsPage;
        private GameObject _myBoardsListContent;
        private GameObject _multiplayerPage;
        private GameObject _replaysPage;
        private GameObject _aiPage;
        private GameObject _objectsPage;
        private GameObject _schedulesPage;
        private GameObject _settingsPage;
        private GameObject _homeReplaysListContent;
        private TMP_Text _homeReplaysNoteTxt;
        private TextMeshProUGUI _myBoardsTitleTxt;
        private TextMeshProUGUI _myBoardsCountTxt;
        private TMP_Text _myBoardsRangeTxt;
        private TMP_InputField _myBoardsSearchInput;
        private TMP_Dropdown _myBoardsSortDropdown;
        private Button _myBoardsAllFilterBtn;
        private Button _myBoardsClientFilterBtn;
        private Button _myBoardsPrevBtn;
        private Button _myBoardsNextBtn;
        private TMP_Text _myBoardsPageTxt;
        private string _myBoardsQuery = "";
        private bool _myBoardsClientOnly;
        private int _myBoardsPageIndex;
        private const int MyBoardsPageSize = 5;
        private TextMeshProUGUI _savedBoardsLabel;
        private TextMeshProUGUI _sidebarUserTxt;
        private TextMeshProUGUI _sidebarProBadgeTxt;
        private Image _sidebarProBadgeImg;
        private ScrollRect _boardListScroll;
        private GameObject _openBoardOverflowMenu;
        private GameObject _homeSettingsSheet;
        private readonly Dictionary<string, GameObject> _homePages = new Dictionary<string, GameObject>();
        private readonly Dictionary<string, GameObject> _homeNavItems = new Dictionary<string, GameObject>();
        private string _activeHomeNav = "home";
        private readonly Stack<string> _phonePageHistory = new Stack<string>();
        private Sprite _homeBgSprite;

        private bool IsHomeMenuActive =>
            _mainMenuPanel != null && _mainMenuPanel.activeInHierarchy;

        private readonly Dictionary<string, Sprite> _homeIconCache = new Dictionary<string, Sprite>();
        private Sprite _navActiveGradientSprite;

        private void ShowMainMenu()
        {
            if (LocalAccountStorage.RequiresRestart) { LocalAccountStorage.ShowRestartShield(); return; }
            _localReportWorkCountsKnown = false;
            EndTestTableReview();
            CloseGameSidePanes();
            // Hosting warnings belong to an open board, never to home pages.
            ClearHostingWarningAfterBoardExit();
            ClearContextInviteCard();
            _sandboxRoot.SetActive(false);
            _sandboxUI.SetActive(false);

            if (_mainMenuPanel != null)
            {
                _mainMenuPanel.SetActive(true);
                EnsureMainMenuBackground();
                UpdateHomeUserChrome();
                RefreshBoardList();
                RefreshScheduleBadgeData();
                ShowHomeSection(_activeHomeNav);
                return;
            }

            EnsureMainMenuBackground();

            _mainMenuPanel = new GameObject("MainMenuPanel");
            var menuRT = _mainMenuPanel.AddComponent<RectTransform>();
            _mainMenuPanel.transform.SetParent(_safeArea.transform, false);
            menuRT.anchorMin = Vector2.zero;
            menuRT.anchorMax = Vector2.one;
            menuRT.offsetMin = Vector2.zero;
            menuRT.offsetMax = Vector2.zero;

            // Quiet application surface; board imagery provides the visual warmth.
            var scrim = new GameObject("BackgroundScrim");
            scrim.transform.SetParent(_mainMenuPanel.transform, false);
            var scrimImage = scrim.AddComponent<Image>();
            scrimImage.color = HomeBg;
            scrimImage.raycastTarget = false;
            StretchFull(scrim);

            var menuFont = GetUIFont();

            // ═══ SIDEBAR ═══
            var sidebar = new GameObject("Sidebar");
            sidebar.transform.SetParent(_mainMenuPanel.transform, false);
            var sidebarImg = sidebar.AddComponent<Image>();
            sidebarImg.color = HomeSidebar;
            var sidebarOutline = sidebar.AddComponent<Outline>();
            sidebarOutline.effectColor = new Color(0.20f, 0.75f, 0.70f, 0.22f);
            sidebarOutline.effectDistance = new Vector2(1.2f, -1.2f);
            var sidebarRT = sidebar.GetComponent<RectTransform>();
            sidebarRT.anchorMin = new Vector2(0f, 0f);
            sidebarRT.anchorMax = new Vector2(HomeSidebarWidth, 1f);
            sidebarRT.offsetMin = Vector2.zero;
            sidebarRT.offsetMax = Vector2.zero;

            var brandGo = new GameObject("Brand");
            brandGo.transform.SetParent(sidebar.transform, false);
            var brandTxt = brandGo.AddComponent<TextMeshProUGUI>();
            brandTxt.text = Localization.Get("menu.title");
            brandTxt.font = menuFont;
            brandTxt.fontSize = 20;
            brandTxt.fontStyle = FontStyles.Bold;
            brandTxt.color = Color.white;
            brandTxt.alignment = TextAlignmentOptions.Left;
            var brandRT = brandGo.GetComponent<RectTransform>();
            brandRT.anchorMin = new Vector2(0.10f, 0.915f);
            brandRT.anchorMax = new Vector2(0.94f, 0.975f);
            brandRT.offsetMin = Vector2.zero;
            brandRT.offsetMax = Vector2.zero;

            float navY = 0.855f;
            float navH = 0.052f;
            float navGap = 0.012f;
            _homeNavItems.Clear();
            RegisterHomeNav(CreateHomeNavItem(sidebar.transform, "Nav_Home", "home", Localization.Get("menu.nav_home"),
                navY, navH, true, false, () => ShowHomeSection("home")), "home");
            navY -= navH + navGap;
            RegisterHomeNav(CreateHomeNavItem(sidebar.transform, "Nav_Clients", "join", Localization.Get("clients.title"),
                navY, navH, false, false, () => ShowHomeSection("clients")), "clients");

            navY -= navH + navGap;
            RegisterHomeNav(CreateHomeNavItem(sidebar.transform, "Nav_Schedules", "calendar", F("Schedules", "预约日程"),
                navY, navH, false, false, () => ShowSchedules()), "schedules");
            navY -= navH + navGap;
            var reportsNav = CreateHomeNavItem(sidebar.transform, "Nav_Reports", "report", F("Reports", "报告"),
                navY, navH, false, false, OpenReceivedReports);
            RegisterHomeNav(reportsNav, "reports");
            WireReportsBadge(reportsNav.transform);
            navY -= navH + navGap;
            var chatNav = CreateHomeNavItem(sidebar.transform, "Nav_Chats", "multiplayer", F("Chats", "聊天"),
                navY, navH, false, false, () => ShowHomeSection("chats"));
            RegisterHomeNav(chatNav, "chats");
            WireChatNavBadge(chatNav.transform);

            // Account card is moved into the dashboard header once its container exists.
            var accountCard = new GameObject("HeaderAccount");
            accountCard.transform.SetParent(sidebar.transform, false);
            var accountCardImg = accountCard.AddComponent<Image>();
            accountCardImg.color = HomeAccountCard;
            ApplyHomeRoundedCorners(accountCardImg, 14f);
            var accountCardRT = accountCard.GetComponent<RectTransform>();
            accountCardRT.anchorMin = new Vector2(0.08f, 0.03f);
            accountCardRT.anchorMax = new Vector2(0.92f, 0.125f);
            accountCardRT.offsetMin = Vector2.zero;
            accountCardRT.offsetMax = Vector2.zero;
            _accountBtn = accountCard.AddComponent<Button>();
            _accountBtn.targetGraphic = accountCardImg;
            _accountBtn.onClick.AddListener(OpenLoginScreen);

            var avatar = new GameObject("Avatar");
            avatar.transform.SetParent(accountCard.transform, false);
            var avatarImg = avatar.AddComponent<Image>();
            avatarImg.color = new Color(0.35f, 0.38f, 0.45f, 1f);
            ApplyHomeRoundedCorners(avatarImg, 20f); // circular pill look
            var avatarRT = avatar.GetComponent<RectTransform>();
            avatarRT.anchorMin = new Vector2(0.06f, 0.5f);
            avatarRT.anchorMax = new Vector2(0.06f, 0.5f);
            avatarRT.pivot = new Vector2(0f, 0.5f);
            avatarRT.sizeDelta = new Vector2(34f, 34f);
            avatarRT.anchoredPosition = Vector2.zero;
            // Reuse the account-aware photo loader and its missing-photo fallback.
            avatar.AddComponent<Sandplay.UI.AccountAvatar>();

            var userGo = new GameObject("UserName");
            userGo.transform.SetParent(accountCard.transform, false);
            _sidebarUserTxt = userGo.AddComponent<TextMeshProUGUI>();
            _sidebarUserTxt.font = menuFont;
            _sidebarUserTxt.fontSize = 13;
            _sidebarUserTxt.fontStyle = FontStyles.Bold;
            _sidebarUserTxt.color = Color.white;
            _sidebarUserTxt.alignment = TextAlignmentOptions.Left;
            var userRT = userGo.GetComponent<RectTransform>();
            userRT.anchorMin = new Vector2(0.34f, 0.45f);
            userRT.anchorMax = new Vector2(0.82f, 0.88f);
            userRT.offsetMin = Vector2.zero;
            userRT.offsetMax = Vector2.zero;

            var sideProGo = new GameObject("SideProBadge");
            sideProGo.transform.SetParent(accountCard.transform, false);
            _sidebarProBadgeImg = sideProGo.AddComponent<Image>();
            ApplyHomeRoundedCorners(_sidebarProBadgeImg, 10f);
            var sideProRT = sideProGo.GetComponent<RectTransform>();
            sideProRT.anchorMin = new Vector2(0.34f, 0.12f);
            sideProRT.anchorMax = new Vector2(0.70f, 0.42f);
            sideProRT.offsetMin = Vector2.zero;
            sideProRT.offsetMax = Vector2.zero;
            var sideProLblGo = new GameObject("Label");
            sideProLblGo.transform.SetParent(sideProGo.transform, false);
            _sidebarProBadgeTxt = sideProLblGo.AddComponent<TextMeshProUGUI>();
            _sidebarProBadgeTxt.font = menuFont;
            _sidebarProBadgeTxt.fontSize = 9;
            _sidebarProBadgeTxt.fontStyle = FontStyles.Bold;
            _sidebarProBadgeTxt.alignment = TextAlignmentOptions.Center;
            _sidebarProBadgeTxt.color = new Color(0.12f, 0.10f, 0.05f, 1f);
            StretchFull(sideProLblGo);

            var chevronAcc = new GameObject("Chevron");
            chevronAcc.transform.SetParent(accountCard.transform, false);
            var chevronAccTxt = chevronAcc.AddComponent<TextMeshProUGUI>();
            chevronAccTxt.text = "›";
            chevronAccTxt.font = menuFont;
            chevronAccTxt.fontSize = 18;
            chevronAccTxt.color = Color.white;
            chevronAccTxt.alignment = TextAlignmentOptions.Center;
            chevronAccTxt.raycastTarget = false;
            var chevronAccRT = chevronAcc.GetComponent<RectTransform>();
            chevronAccRT.anchorMin = new Vector2(0.82f, 0.25f);
            chevronAccRT.anchorMax = new Vector2(0.96f, 0.75f);
            chevronAccRT.offsetMin = Vector2.zero;
            chevronAccRT.offsetMax = Vector2.zero;

            // ═══ MAIN CONTENT ═══
            var content = new GameObject("HomeContent");
            _homeDashboardContent = content;
            content.transform.SetParent(_mainMenuPanel.transform, false);
            var contentRTRoot = content.AddComponent<RectTransform>();
            contentRTRoot.anchorMin = new Vector2(HomeSidebarWidth, 0f);
            contentRTRoot.anchorMax = new Vector2(1f, 1f);
            contentRTRoot.offsetMin = new Vector2(34f, 20f);
            contentRTRoot.offsetMax = new Vector2(-34f, -20f);

            if (RevenueCatManager.Instance != null)
            {
                RevenueCatManager.Instance.OnSubscriptionStatusChanged -= OnHomeSubscriptionStatusChanged;
                RevenueCatManager.Instance.OnSubscriptionStatusChanged += OnHomeSubscriptionStatusChanged;
            }

            // Compact profile action mirrors the reference header.
            accountCard.transform.SetParent(content.transform, false);
            accountCardRT.anchorMin = new Vector2(.945f, .91f);
            accountCardRT.anchorMax = new Vector2(.995f, .995f);
            accountCardRT.offsetMin = Vector2.zero;
            accountCardRT.offsetMax = Vector2.zero;
            avatarRT.anchorMin = avatarRT.anchorMax = new Vector2(.5f, .5f);
            avatarRT.pivot = new Vector2(.5f, .5f);
            avatarRT.anchoredPosition = Vector2.zero;
            avatarRT.sizeDelta = new Vector2(44, 44);
            userRT.anchorMin = new Vector2(0, .42f);
            userRT.anchorMax = new Vector2(1, .94f);
            userRT.offsetMin = new Vector2(68, 0);
            userRT.offsetMax = new Vector2(-36, 0);
            userGo.SetActive(false);
            sideProGo.SetActive(false);
            chevronAcc.SetActive(false);

            var eyebrowGo = new GameObject("WorkspaceEyebrow");
            eyebrowGo.transform.SetParent(content.transform, false);
            var eyebrowTxt = eyebrowGo.AddComponent<TextMeshProUGUI>();
            eyebrowTxt.text = Localization.Get("menu.workspace");
            eyebrowTxt.font = menuFont;
            eyebrowTxt.fontSize = 11;
            eyebrowTxt.fontStyle = FontStyles.Bold;
            eyebrowTxt.characterSpacing = 7f;
            eyebrowTxt.color = HomeMuted;
            eyebrowTxt.alignment = TextAlignmentOptions.BottomLeft;
            var eyebrowRT = eyebrowGo.GetComponent<RectTransform>();
            eyebrowRT.anchorMin = new Vector2(.01f, .945f);
            eyebrowRT.anchorMax = new Vector2(.58f, .995f);
            eyebrowRT.offsetMin = eyebrowRT.offsetMax = Vector2.zero;

            _proBtn = null;

            var scanJoinBtn = CreateMenuButton(content.transform, "Btn_ScanJoin", "",
                new Vector2(.78f, .925f), new Vector2(.825f, .985f), HomeChromeButton);
            SetScanButtonIcon(scanJoinBtn);
            foreach (var stroke in scanJoinBtn.transform.Find("ScanIcon").GetComponentsInChildren<Image>()) stroke.color = HomeChromeIcon;
            scanJoinBtn.onClick.AddListener(() => ShowJoinPanel(true));

            var bellBtn = CreateMenuButton(content.transform, "Btn_Bell", "",
                new Vector2(.835f, .925f), new Vector2(.88f, .985f), HomeChromeButton);
            foreach (Transform child in bellBtn.transform)
                if (child.name == "Label") Destroy(child.gameObject);
            AddHomeIconGraphic(bellBtn.transform, "bell", new Vector2(0.22f, 0.22f), new Vector2(0.78f, 0.78f), HomeChromeIcon);

            WireNotificationCenter(bellBtn.transform);

            var settingsBtn = CreateMenuButton(content.transform, "Btn_Settings", "",
                new Vector2(.89f, .925f), new Vector2(.935f, .985f), HomeChromeButton);
            foreach (Transform child in settingsBtn.transform)
                if (child.name == "Label") Destroy(child.gameObject);
            AddHomeIconGraphic(settingsBtn.transform, "settings", new Vector2(.22f, .22f), new Vector2(.78f, .78f), HomeChromeIcon);
            settingsBtn.onClick.AddListener(() => ShowHomeSection("settings"));

            // Primary actions sit directly beneath the heading.
            var ctaRow = new GameObject("CtaRow");
            ctaRow.transform.SetParent(content.transform, false);
            var ctaRowRT = ctaRow.AddComponent<RectTransform>();
            ctaRowRT.anchorMin = new Vector2(0f, 0.73f);
            ctaRowRT.anchorMax = new Vector2(1f, 0.865f);
            ctaRowRT.offsetMin = Vector2.zero;
            ctaRowRT.offsetMax = Vector2.zero;
            var ctaLayout = ctaRow.AddComponent<HorizontalLayoutGroup>();
            ctaLayout.spacing = 12f;
            ctaLayout.padding = new RectOffset(0, 0, 0, 0);
            ctaLayout.childAlignment = TextAnchor.MiddleCenter;
            ctaLayout.childControlWidth = true;
            ctaLayout.childControlHeight = true;
            ctaLayout.childForceExpandWidth = true;
            ctaLayout.childForceExpandHeight = true;

            CreateHomeCtaCard(ctaRow.transform, "Btn_NewBoard", "new_board",
                Localization.Get("menu.new_board"), Localization.Get("menu.cta_new_desc"),
                Vector2.zero, Vector2.one, HomeBlue, () =>
                {
                    ShowNewBoardDialog("Board " + DateTime.Now.ToString("MMM dd HH:mm"));
                });
            CreateHomeCtaCard(ctaRow.transform, "Btn_HostOnline", "host",
                Localization.Get("menu.host_online"), Localization.Get("menu.cta_host_desc"),
                Vector2.zero, Vector2.one, HomeCard, TryStartHostOnline);


            // Load Boards header — tight gap above the board cards
            var savedLabel = new GameObject("SavedLabel");
            savedLabel.transform.SetParent(content.transform, false);
            _savedBoardsLabel = savedLabel.AddComponent<TextMeshProUGUI>();
            _savedBoardsLabel.font = menuFont;
            _savedBoardsLabel.fontSize = 20;
            _savedBoardsLabel.fontStyle = FontStyles.Bold;
            _savedBoardsLabel.color = HomeText;
            _savedBoardsLabel.alignment = TextAlignmentOptions.MidlineLeft;
            var savedRT = savedLabel.GetComponent<RectTransform>();
            savedRT.anchorMin = new Vector2(0.01f, 0.655f);
            savedRT.anchorMax = new Vector2(0.50f, 0.705f);
            savedRT.offsetMin = Vector2.zero;
            savedRT.offsetMax = Vector2.zero;

            var viewAllBtn = CreateMenuButton(content.transform, "Btn_ViewAll",
                Localization.Get("menu.view_all"),
                new Vector2(0.78f, 0.655f), new Vector2(0.995f, 0.705f),
                new Color(0f, 0f, 0f, 0f));
            var viewAllLbl = viewAllBtn.GetComponentInChildren<TextMeshProUGUI>();
            if (viewAllLbl != null)
            {
                viewAllLbl.fontSize = 14;
                viewAllLbl.color = new Color(0.03f, 0.48f, 0.46f, 1f);
                viewAllLbl.alignment = TextAlignmentOptions.Right;
            }
            viewAllBtn.onClick.AddListener(() => ShowHomeSection("boards"));

            var listArea = new GameObject("BoardListArea");
            listArea.transform.SetParent(content.transform, false);
            var listAreaImg = listArea.AddComponent<Image>();
            listAreaImg.color = new Color(0f, 0f, 0f, 0f);
            var listAreaRT = listArea.GetComponent<RectTransform>();
            // Shifted down toward the feature tiles to close the empty gap.
            listAreaRT.anchorMin = new Vector2(0.01f, 0.225f);
            listAreaRT.anchorMax = new Vector2(0.995f, 0.645f);
            listAreaRT.offsetMin = Vector2.zero;
            listAreaRT.offsetMax = Vector2.zero;
            listArea.AddComponent<RectMask2D>();

            _boardListContent = new GameObject("BoardListContent");
            _boardListContent.transform.SetParent(listArea.transform, false);
            var contentRT = _boardListContent.AddComponent<RectTransform>();
            contentRT.anchorMin = new Vector2(0f, 0f);
            contentRT.anchorMax = new Vector2(0f, 1f);
            contentRT.pivot = new Vector2(0f, 0.5f);
            contentRT.anchoredPosition = Vector2.zero;
            contentRT.sizeDelta = new Vector2(400f, 0f);

            _boardListScroll = listArea.AddComponent<ScrollRect>();
            _boardListScroll.content = contentRT;
            _boardListScroll.horizontal = true;
            _boardListScroll.vertical = false;
            _boardListScroll.movementType = ScrollRect.MovementType.Clamped;
            _boardListScroll.scrollSensitivity = 30f;
            _boardListScroll.inertia = true;
            _boardListScroll.decelerationRate = 0.135f;
            _boardListContent.AddComponent<RecentBoardSquareLayout>();

            // Feature tiles — deep tinted glass (mockup)
            CreateHomeFeatureTile(content.transform, "Tile_Replays", "replays",
                Localization.Get("menu.tile_replays"), Localization.Get("menu.tile_replays_desc"),
                new Vector2(0.01f, 0.03f), new Vector2(0.494f, 0.19f),
                HomeCard, false, () => ShowHomeSection("replays"));
            CreateHomeFeatureTile(content.transform, "Tile_Objects", "objects",
                Localization.Get("menu.tile_objects"), Localization.Get("menu.tile_objects_desc"),
                new Vector2(0.511f, 0.03f), new Vector2(0.995f, 0.19f),
                HomeCard, false, OpenHomeObjectsEntry);

            _homePages.Clear();
            _homePages["home"] = _homeDashboardContent;
            BuildMyBoardsPage();
            BuildClientsPage();
            BuildSchedulesPage();
            BuildReportsPage();
            BuildChatsPage();
            BuildMultiplayerPage();
            BuildHomeReplaysPage();
            BuildHomeAiPage();
            BuildHomeObjectsPage();
            BuildHomeSettingsPage();

            _entryMenuRoot = _mainMenuPanel;
            UpdateHomeUserChrome();
            RefreshBoardList();
            RefreshScheduleBadgeData();
            ShowHomeSection("home");
        }

        private void RegisterHomeNav(GameObject item, string key)
        {
            if (item != null)
                _homeNavItems[key] = item;
        }

        private void EnsureMainMenuBackground()
        {
            if (_mainMenuBackground == null)
            {
                _mainMenuBackground = new GameObject("MenuBackground");
                _mainMenuBackground.transform.SetParent(_canvasGo.transform, false);
                _mainMenuBackground.AddComponent<Image>();
                var bgRT = _mainMenuBackground.GetComponent<RectTransform>();
                bgRT.anchorMin = Vector2.zero;
                bgRT.anchorMax = Vector2.one;
                bgRT.offsetMin = Vector2.zero;
                bgRT.offsetMax = Vector2.zero;
            }

            _mainMenuBackground.SetActive(true);
            _mainMenuBackground.transform.SetParent(_canvasGo.transform, false);
            _mainMenuBackground.transform.SetAsFirstSibling();

            var bgImg = _mainMenuBackground.GetComponent<Image>();
            if (bgImg == null) return;

            bgImg.sprite = null;
            bgImg.color = EntryMenuReady && CurrentEntryRole != EntryRole.Legacy ? EntryBackground : HomeBg;
            bgImg.raycastTarget = false;
        }

        private RectTransform _workspaceBoardPreview;
        private string _workspaceBoardSelection;
        private MobileListGestures _myBoardsGestures;
        private List<SessionListEntry> _phoneBoards;
        private bool UseWorkspaceBoardPage => EntryMenuReady && CurrentEntryRole == EntryRole.Therapist;

        private void BuildMyBoardsPage()
        {
            _myBoardsPage = CreateHomeSidePage("MyBoardsPage");
            var page = (RectTransform)_myBoardsPage.transform;
            page.offsetMin = new Vector2(20, 10);
            page.offsetMax = new Vector2(-20, -68);
            _myBoardsTitleTxt = null;
            var workspaceHeading = AddHomePageTitle(page, Localization.Get("menu.nav_boards"), Vector2.zero, Vector2.one);
            workspaceHeading.name = "WorkspaceBoardsHeading";
            var settings = WorkspaceSettings(page);

            _myBoardsSearchInput = ClientInput(_myBoardsPage.transform, _myBoardsQuery, Localization.Get("menu.search_boards"),
                .01f,.795f,.43f,.062f,100);
            _myBoardsSearchInput.gameObject.name = "BoardSearch";
            StyleWorkspaceCard(_myBoardsSearchInput.GetComponent<Image>());
            _myBoardsSearchInput.textComponent.color = HomeText;
            ((TMP_Text)_myBoardsSearchInput.placeholder).color = HomeMuted;
            _myBoardsSearchInput.onValueChanged.AddListener(value =>
            {
                _myBoardsQuery = value ?? "";
                _myBoardsPageIndex = 0;
                RefreshMyBoardsList();
            });

            var boardFilters = CreateWorkspaceFilterRow(page, "BoardFilters", .01f, .875f, .98f, .06f);
            _myBoardsAllFilterBtn = CreateWorkspaceFilterChip(boardFilters, "Btn_AllBoards", Localization.Get("menu.filter_all"),
                () => SetMyBoardsClientFilter(false), !_myBoardsClientOnly);
            _myBoardsClientFilterBtn = CreateWorkspaceFilterChip(boardFilters, "Btn_ClientBoards", Localization.Get("menu.filter_client"),
                () => SetMyBoardsClientFilter(true), _myBoardsClientOnly);

            var newBoard = ClientButton(page, "+ " + Localization.Get("entry.new_board"), 0, 0, 0, 0, OpenEntryNewBoard, true);
            newBoard.name = "NewBoard";
            StyleWorkspaceAction(newBoard, true);

            var sortRow = ClientRect(_myBoardsPage.transform, "SortRow", .66f,.795f,.16f,.062f);
            _myBoardsSortDropdown = SettingsDropdown(sortRow, "BoardSort", new[] {
                Localization.Get("menu.sort_updated"), Localization.Get("menu.sort_name"), Localization.Get("menu.sort_oldest")
            }, 0, _ => { _myBoardsPageIndex = 0; RefreshMyBoardsList(); });
            var sortRT = _myBoardsSortDropdown.GetComponent<RectTransform>();
            sortRT.anchorMin = Vector2.zero; sortRT.anchorMax = Vector2.one;
            sortRT.offsetMin = sortRT.offsetMax = Vector2.zero;
            _myBoardsSortDropdown.GetComponent<Image>().color = HomeCard;
            foreach (var text in _myBoardsSortDropdown.GetComponentsInChildren<TMP_Text>(true)) text.color = HomeText;

            var listArea = new GameObject("MyBoardsListArea");
            listArea.transform.SetParent(_myBoardsPage.transform, false);
            var listAreaImg = listArea.AddComponent<Image>();
            listAreaImg.color = HomeCard;
            ApplyHomeRoundedCorners(listAreaImg, 12f);
            var outline = listArea.AddComponent<Outline>();
            outline.effectColor = HomeCardBorder;
            outline.effectDistance = new Vector2(1,-1);
            var listAreaRT = listArea.GetComponent<RectTransform>();
            listAreaRT.anchorMin = Vector2.zero;
            listAreaRT.anchorMax = Vector2.one;
            listAreaRT.offsetMin = Vector2.zero;
            listAreaRT.offsetMax = Vector2.zero;

            _workspaceBoardPreview = ClientRect(page, "BoardPreview", 0, 0, 1, 1);
            StyleWorkspaceCard(_workspaceBoardPreview.gameObject.AddComponent<Image>());
            _workspaceBoardPreview.gameObject.SetActive(false);

            const float footerHeight = 54;
            var viewport = ClientRect(listArea.transform, "RowsViewport", 0, 0, 1, 1);
            viewport.offsetMin = new Vector2(0, footerHeight);
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = Color.clear;

            _myBoardsListContent = new GameObject("MyBoardsListContent");
            _myBoardsListContent.transform.SetParent(viewport, false);
            var contentRT = _myBoardsListContent.AddComponent<RectTransform>();
            contentRT.anchorMin = new Vector2(0f, 1f);
            contentRT.anchorMax = new Vector2(1f, 1f);
            contentRT.pivot = new Vector2(0.5f, 1f);
            contentRT.anchoredPosition = Vector2.zero;
            contentRT.sizeDelta = new Vector2(0f, 100f);

            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = contentRT;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 25f;
            scroll.inertia = true;
            scroll.decelerationRate = 0.135f;

            var footer = ClientRect(listArea.transform, "Footer", 0, 0, 1, 0);
            footer.offsetMax = new Vector2(0, footerHeight);
            _myBoardsRangeTxt = ClientText(footer, "", 12, 0, 0, 1, 1, HomeMuted);
            _myBoardsRangeTxt.rectTransform.offsetMin = new Vector2(20, 0);
            _myBoardsRangeTxt.rectTransform.offsetMax = new Vector2(-152, 0);
            _myBoardsRangeTxt.alignment = TextAlignmentOptions.Left;
            _myBoardsPrevBtn = CreateMenuButton(footer, "Btn_Previous", "‹", Vector2.one, Vector2.one, HomeChromeButton);
            _myBoardsPageTxt = ClientText(footer, "1", 12, 1, 0, 0, 0, HomeText);
            _myBoardsPageTxt.alignment = TextAlignmentOptions.Center;
            _myBoardsNextBtn = CreateMenuButton(footer, "Btn_Next", "›", Vector2.one, Vector2.one, HomeChromeButton);
            void PositionPager(RectTransform rect, float right)
            {
                rect.anchorMin = rect.anchorMax = new Vector2(1, .5f);
                rect.pivot = new Vector2(1, .5f);
                rect.anchoredPosition = new Vector2(-right, 0);
                rect.sizeDelta = new Vector2(38, 34);
            }
            PositionPager((RectTransform)_myBoardsPrevBtn.transform, 104);
            PositionPager(_myBoardsPageTxt.rectTransform, 61);
            PositionPager((RectTransform)_myBoardsNextBtn.transform, 18);
            _myBoardsPrevBtn.onClick.AddListener(() => { if (_myBoardsPageIndex > 0) { _myBoardsPageIndex--; RefreshMyBoardsList(); } });
            _myBoardsNextBtn.onClick.AddListener(() => { _myBoardsPageIndex++; RefreshMyBoardsList(); });

            _myBoardsPage.AddComponent<BoardsPageLayout>().Initialize(
                boardFilters,
                (RectTransform)_myBoardsSearchInput.transform, sortRow,
                (RectTransform)newBoard.transform, listAreaRT, workspaceHeading.rectTransform,
                (RectTransform)settings.transform, _workspaceBoardPreview, () => UseWorkspaceBoardPage);
            _myBoardsGestures = UseMobileList(contentRT, RefreshMyBoardsList, () => RenderMyBoardsList(true), mobile =>
            {
                float height = mobile ? 30 : footerHeight;
                viewport.offsetMin = new Vector2(0, height);
                footer.offsetMax = new Vector2(0, height);
                _myBoardsRangeTxt.rectTransform.offsetMax = new Vector2(mobile ? -18 : -152, 0);
                foreach (var control in new[] { _myBoardsPrevBtn.transform, _myBoardsPageTxt.transform, _myBoardsNextBtn.transform })
                    control.gameObject.SetActive(!mobile);
                if (_myBoardsGestures != null && page.gameObject.activeInHierarchy) RefreshMyBoardsList();
            }, page);
            _myBoardsPage.SetActive(false);
            _homePages["boards"] = _myBoardsPage;
        }

        private void SetMyBoardsClientFilter(bool clientOnly)
        {
            _myBoardsClientOnly = clientOnly;
            _myBoardsPageIndex = 0;
            RefreshMyBoardsList();
        }

        private string _primaryHomeSection = "home";
        private GameObject _secondaryHomeHeader;
        private TMP_Text _secondaryHomeHeaderTitle;
        private Button _secondaryHomeHeaderBell;
        private Button _secondaryHomeHeaderSettings;
        private GameObject _secondaryHomeHeaderAccount;
        private Button _settingsSignOut;

        private static bool IsPrimaryHomeSection(string key) => key == "home" || key == "clients" || key == "organization" || key == "schedules" || key == "reports" || key == "chats";

        private static string SecondaryHomeTitleKey(string key)
        {
            switch (key)
            {
                case "boards": return "menu.nav_boards";
                case "replays": return "menu.nav_replays";
                case "objects": return "menu.nav_objects";
                case "ai": return "menu.nav_ai";
                case "multiplayer": return "menu.nav_multiplayer";
                case "settings": return "menu.nav_settings";
                case "profile": return "entry.profile";
                default: return null;
            }
        }

        private void RefreshHomeNavigationLevel(string key)
        {
            bool primary = IsPrimaryHomeSection(key);
            bool workspaceBoards = key == "boards" && UseWorkspaceBoardPage;
            if (primary || workspaceBoards)
                _primaryHomeSection = key == "chats" && BackendClient.Instance.IsTherapistAccount ? "clients" : key;
            var sidebar = _mainMenuPanel.transform.Find("Sidebar");
            if (sidebar != null) sidebar.gameObject.SetActive(primary && !EntryMenuReady);
            if (_secondaryHomeHeader == null)
            {
                var header = ClientRect(_mainMenuPanel.transform,"SecondaryPageHeader",0,1,1,0);
                header.pivot = new Vector2(.5f,1); header.sizeDelta = new Vector2(0,64); header.anchoredPosition = Vector2.zero;
                _secondaryHomeHeader = header.gameObject;
                var back = ClientButton(header,"",0,0,0,0,ReturnFromHomeSubpage);
                back.name = "BackToMainPage";
                var rect = back.GetComponent<RectTransform>();
                rect.anchorMin = rect.anchorMax = new Vector2(0,.5f); rect.pivot = new Vector2(0,.5f);
                rect.anchoredPosition = new Vector2(24,0); rect.sizeDelta = new Vector2(44,44);
                back.GetComponent<Image>().color = HomeChromeButton;
                ApplyHomeRoundedCorners(back.GetComponent<Image>(),10);
                Sandplay.UI.RecordSearchGlyph.StyleBackButton(back, HomeText);
                _secondaryHomeHeaderTitle = ClientText(header, "", 24, .20f,.10f,.56f,.80f, HomeText);
                _secondaryHomeHeaderTitle.name = "Title";
                _secondaryHomeHeaderTitle.fontStyle = FontStyles.Bold;
                _secondaryHomeHeaderTitle.alignment = TextAlignmentOptions.Center;
                _secondaryHomeHeaderBell = ClientButton(header, "", .64f, .12f, .045f, .76f, () => { });
                AddHomeIconGraphic(_secondaryHomeHeaderBell.transform, "bell", new Vector2(.18f, .18f), new Vector2(.82f, .82f), HomeText);
                WireNotificationCenter(_secondaryHomeHeaderBell.transform);
                _secondaryHomeHeaderSettings = ClientButton(header, "", .70f, .12f, .045f, .76f, () => ShowHomeSection("settings"));
                AddHomeIconGraphic(_secondaryHomeHeaderSettings.transform, "settings", new Vector2(.18f, .18f), new Vector2(.82f, .82f), HomeText);
                var accountRect = ClientRect(header, "Account", .76f, .12f, .045f, .76f);
                var accountImage = accountRect.gameObject.AddComponent<Image>();
                accountImage.sprite = SessionAvatars.Circle();
                accountImage.color = HomeAvatarBackground;
                accountRect.gameObject.AddComponent<AccountAvatar>();
                accountRect.gameObject.AddComponent<Button>().onClick.AddListener(OpenOwnAvatarProfile);
                _secondaryHomeHeaderAccount = accountRect.gameObject;

                _settingsSignOut = ClientButton(header, "login.sign_out", 0, 0, 0, 0, SignOutFromHome);
                _settingsSignOut.name = "SettingsSignOut";
                var signOutRect = (RectTransform)_settingsSignOut.transform;
                signOutRect.anchorMin = signOutRect.anchorMax = new Vector2(1, .5f);
                signOutRect.pivot = new Vector2(1, .5f);
                signOutRect.anchoredPosition = new Vector2(-24, 0);
                signOutRect.sizeDelta = new Vector2(96, 44);
            }
            string titleKey = SecondaryHomeTitleKey(key);
            if (_secondaryHomeHeaderTitle != null)
            {
                _secondaryHomeHeaderTitle.text = titleKey == null ? "" : Localization.Get(titleKey);
                _secondaryHomeHeaderTitle.gameObject.SetActive(titleKey != null);
            }
            if (_secondaryHomeHeaderBell != null)
                _secondaryHomeHeaderBell.gameObject.SetActive(key == "multiplayer");
            if (_secondaryHomeHeaderSettings != null)
                _secondaryHomeHeaderSettings.gameObject.SetActive(key == "multiplayer");
            if (_secondaryHomeHeaderAccount != null)
                _secondaryHomeHeaderAccount.SetActive(key == "multiplayer");
            RefreshSettingsSignOut(key, BackendClient.Instance.IsLoggedIn);
            bool showBack = key != "boards" && (key != "settings" || !EntryMenuReady || CurrentEntryRole == EntryRole.Guest);
            _secondaryHomeHeader.transform.Find("BackToMainPage").gameObject.SetActive(showBack);
            if (EntryMenuReady && IsPhoneHomeLayout())
                LayoutPhoneSecondaryHeader(key);
            else
            {
                var header = (RectTransform)_secondaryHomeHeader.transform;
                header.localScale = Vector3.one;
                header.anchorMin = new Vector2(0, 1);
                header.anchorMax = Vector2.one;
                header.pivot = new Vector2(.5f, 1);
                header.sizeDelta = new Vector2(0, 64);
                header.anchoredPosition = Vector2.zero;
                var back = (RectTransform)header.Find("BackToMainPage");
                back.anchoredPosition = new Vector2(24, 0);
                back.GetComponent<Image>().color = HomeChromeButton;
                _secondaryHomeHeaderTitle.alignment = TextAlignmentOptions.Center;
                var signOut = (RectTransform)_settingsSignOut.transform;
                signOut.anchoredPosition = new Vector2(-24, 0);
                signOut.sizeDelta = new Vector2(96, 44);
                RestoreHeaderAction(_secondaryHomeHeaderBell.transform, .64f);
                RestoreHeaderAction(_secondaryHomeHeaderSettings.transform, .70f);
                RestoreHeaderAction(_secondaryHomeHeaderAccount.transform, .76f);
            }
            _secondaryHomeHeader.SetActive(!primary && !workspaceBoards);
            _secondaryHomeHeader.transform.SetAsLastSibling();
        }

        private static void RestoreHeaderAction(Transform action, float left)
        {
            var rect = (RectTransform)action;
            rect.anchorMin = new Vector2(left, .12f);
            rect.anchorMax = new Vector2(left + .045f, .88f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private void LayoutPhoneSecondaryHeader(string key)
        {
            var header = (RectTransform)_secondaryHomeHeader.transform;
            // The menu canvas uses desktop units. Match the phone content's logical width.
            var size = ((RectTransform)_mainMenuPanel.transform).rect.size;
            float scale = Mathf.Min(size.x / 390, size.y / 420);
            header.anchorMin = header.anchorMax = header.pivot = Vector2.up;
            header.sizeDelta = new Vector2(size.x / scale, PhoneBarHeight);
            header.localScale = Vector3.one * scale;
            header.anchoredPosition = Vector2.zero;
            var back = (RectTransform)header.Find("BackToMainPage");
            bool showBack = key != "boards" || BackendClient.Instance.IsClientAccount;
            back.gameObject.SetActive(showBack);
            back.anchoredPosition = new Vector2(4, 0);
            back.GetComponent<Image>().color = Color.clear;
            var title = _secondaryHomeHeaderTitle;
            WorkspaceLayout.Top(title.transform, 0, 1, 0, PhoneBarHeight, showBack ? 56 : 16,
                _settingsSignOut.gameObject.activeSelf ? 96 : key == "multiplayer" ? 135 : 16);
            title.alignment = TextAlignmentOptions.MidlineLeft;
            title.enableWordWrapping = false;
            title.enableAutoSizing = true;
            title.fontSizeMin = 15;
            title.fontSizeMax = 20;
            var signOut = (RectTransform)_settingsSignOut.transform;
            signOut.anchoredPosition = new Vector2(-8, 0);
            signOut.sizeDelta = new Vector2(85, 44);
            if (key == "multiplayer")
            {
                WorkspaceLayout.Top(_secondaryHomeHeaderBell.transform, 1, 1, 4, 44, -136, 92);
                WorkspaceLayout.Top(_secondaryHomeHeaderSettings.transform, 1, 1, 4, 44, -92, 48);
                WorkspaceLayout.Top(_secondaryHomeHeaderAccount.transform, 1, 1, 8, 36, -44, 8);
            }
        }

        private void RefreshSettingsSignOut(string section, bool loggedIn)
        {
            if (_settingsSignOut == null) return;
            bool visible = section == "settings" && loggedIn;
            _settingsSignOut.gameObject.SetActive(visible);

            var title = _secondaryHomeHeaderTitle.rectTransform;
            title.anchorMin = new Vector2(visible ? 0f : .20f, .10f);
            title.anchorMax = new Vector2(visible ? 1f : .76f, .90f);
            title.offsetMin = visible ? new Vector2(76, 0) : Vector2.zero;
            title.offsetMax = visible ? new Vector2(-128, 0) : Vector2.zero;
            _secondaryHomeHeaderTitle.enableAutoSizing = visible;
            _secondaryHomeHeaderTitle.fontSizeMin = 14;
            _secondaryHomeHeaderTitle.fontSizeMax = 24;
            if (!visible) _secondaryHomeHeaderTitle.fontSize = 24;
        }

        private GameObject CreateHomePrimaryPage(string name)
        {
            var page = CreateHomeSidePage(name);
            var rect = page.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(HomeSidebarWidth, 0f);
            rect.offsetMin = new Vector2(28f, 16f);
            rect.offsetMax = new Vector2(-24f, -16f);
            return page;
        }

        private GameObject CreateHomeSidePage(string name)
        {
            var page = new GameObject(name);
            page.transform.SetParent(_mainMenuPanel.transform, false);
            var pageRT = page.AddComponent<RectTransform>();
            pageRT.anchorMin = Vector2.zero;
            pageRT.anchorMax = new Vector2(1f, 1f);
            pageRT.offsetMin = new Vector2(28f, 16f);
            pageRT.offsetMax = new Vector2(-24f, -72f);
            page.SetActive(false);
            return page;
        }

        private TextMeshProUGUI AddHomePageTitle(Transform parent, string text, Vector2 min, Vector2 max)
        {
            var go = new GameObject("Title");
            go.transform.SetParent(parent, false);
            var txt = go.AddComponent<TextMeshProUGUI>();
            txt.text = text;
            txt.font = GetUIFont();
            txt.fontSize = IsPhoneHomeLayout() ? 20 : 32;
            txt.fontStyle = FontStyles.Bold;
            txt.color = HomeText;
            txt.alignment = TextAlignmentOptions.Left;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return txt;
        }

        private TextMeshProUGUI AddHomePageSubtitle(Transform parent, string text, Vector2 min, Vector2 max)
        {
            var go = new GameObject("Subtitle");
            go.transform.SetParent(parent, false);
            var txt = go.AddComponent<TextMeshProUGUI>();
            txt.text = text;
            txt.font = GetUIFont();
            txt.fontSize = 12;
            txt.color = HomeMuted;
            txt.alignment = TextAlignmentOptions.Left;
            txt.enableWordWrapping = true;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return txt;
        }

        private void BuildMultiplayerPage()
        {
            _multiplayerPage = CreateHomeSidePage("MultiplayerPage");
            AddHomePageSubtitle(_multiplayerPage.transform, Localization.Get("menu.tile_multiplayer_desc"),
                new Vector2(0.01f, 0.88f), new Vector2(0.95f, 0.97f));

            CreateHomeCtaCard(_multiplayerPage.transform, "Btn_Host", "host",
                Localization.Get("menu.host_online"), Localization.Get("menu.cta_host_desc"),
                new Vector2(0.01f, 0.62f), new Vector2(0.49f, 0.84f), HomeGreen, TryStartHostOnline);
            CreateHomeCtaCard(_multiplayerPage.transform, "Btn_Join", "join",
                Localization.Get("menu.join_session"), Localization.Get("menu.cta_join_desc"),
                new Vector2(0.51f, 0.62f), new Vector2(0.99f, 0.84f), HomePurple, () => ShowJoinPanel());

            var tipGo = new GameObject("Tip");
            tipGo.transform.SetParent(_multiplayerPage.transform, false);
            var tipTxt = tipGo.AddComponent<TextMeshProUGUI>();
            tipTxt.text = Localization.Get("host.title") + "  ·  " + Localization.Get("join.title");
            tipTxt.font = GetUIFont();
            tipTxt.fontSize = 11;
            tipTxt.color = new Color(HomeMuted.r, HomeMuted.g, HomeMuted.b, 0.85f);
            tipTxt.alignment = TextAlignmentOptions.Left;
            var tipRT = tipGo.GetComponent<RectTransform>();
            tipRT.anchorMin = new Vector2(0.01f, 0.51f);
            tipRT.anchorMax = new Vector2(0.99f, 0.59f);
            tipRT.offsetMin = Vector2.zero;
            tipRT.offsetMax = Vector2.zero;

            if (Application.isMobilePlatform && IsPhoneHomeLayout())
            {
                WorkspaceLayout.Top(_multiplayerPage.transform.Find("Subtitle"), 0, 1, 0, 44);
                tipGo.SetActive(false);
            }
            _homePages["multiplayer"] = _multiplayerPage;
        }

        private TMP_InputField _replaySearch;
        private int _replayPageIndex;
        private bool _replayOldestFirst;
        private Button _replayPrev, _replayNext;
        private TMP_Text _replayPageLabel;
        private Transform _phoneReplayCards;
        private MobileListGestures _replayGestures;
        private List<string> _phoneReplayFiles;
        private string _latestReplay;
        private const int ReplayPageSize = 4;
        private void BuildHomeReplaysPage()
        {
            _replaysPage=CreateHomeSidePage("ReplaysPage");
            var root=_replaysPage.transform;
            var banner=ClientRect(root,"StorageNote",.01f,.895f,.98f,.07f);
            var image=banner.gameObject.AddComponent<Image>();image.color=HomeIsLight?new Color(.97f,.94f,.86f):HomeCard;ApplyHomeRoundedCorners(image,8);
            _homeReplaysNoteTxt=ClientText(banner,"",12,.025f,0,.95f,1,HomeMuted);
            _replaySearch=ClientInput(root,"",F("Search replays","搜索回放"),.01f,.805f,.81f,.065f,100);
            var sort=ClientButton(root,F("Newest first","最新优先"),.835f,.805f,.155f,.065f,()=>{});
            sort.onClick.AddListener(()=>{_replayOldestFirst=!_replayOldestFirst;sort.GetComponentInChildren<TextMeshProUGUI>().text=_replayOldestFirst?F("Oldest first","最早优先"):F("Newest first","最新优先");_replayPageIndex=0;RefreshHomeReplaysPage();});
            _replaySearch.onValueChanged.AddListener(_=>{_replayPageIndex=0;RefreshHomeReplaysPage();});
            _homeReplaysListContent=ClientRect(root,"ReplayCards",.01f,.105f,.98f,.675f).gameObject;
            _replayPrev=ClientButton(root,F("Previous","上一页"),.31f,.02f,.14f,.06f,()=>{_replayPageIndex--;RefreshHomeReplaysPage();});
            _replayPageLabel=ClientText(root,"",13,.455f,.02f,.09f,.06f,HomePrimary);_replayPageLabel.alignment=TextAlignmentOptions.Center;
            _replayNext=ClientButton(root,F("Next","下一页"),.55f,.02f,.14f,.06f,()=>{_replayPageIndex++;RefreshHomeReplaysPage();});
            _phoneReplayCards = ClientScroll(root, "PhoneReplayCards", .01f, .025f, .98f, .755f);
            var phoneViewport = _phoneReplayCards.parent.gameObject;
            _replayGestures = UseMobileList(_phoneReplayCards, RefreshHomeReplaysPage, () => RenderHomeReplaysPage(true), mobile =>
            {
                phoneViewport.SetActive(mobile);
                _homeReplaysListContent.SetActive(!mobile);
                _replayPrev.gameObject.SetActive(!mobile);
                _replayNext.gameObject.SetActive(!mobile);
                _replayPageLabel.gameObject.SetActive(!mobile);
                if (_replayGestures != null && root.gameObject.activeInHierarchy) RefreshHomeReplaysPage();
            }, root, trackRoot: true);
            if (Application.isMobilePlatform && IsPhoneHomeLayout())
            {
                WorkspaceLayout.Top(banner, 0, 1, 4, 40);
                WorkspaceLayout.Top(_replaySearch.transform, 0, 1, 52, 44, 0, 108);
                WorkspaceLayout.Top(sort.transform, 1, 1, 52, 44, -100, 0);
                WorkspaceLayout.Body(phoneViewport.transform, 0, 1, 104, 0);
            }
            _homePages["replays"]=_replaysPage;
        }

        private Transform _homeAiReportList;
        private TMP_InputField _homeAiReportSearch;
        private TMP_Text _homeAiReportStatus;
        private Button _homeAiArchiveFilter;
        private bool _homeAiShowArchived;

        private void BuildHomeAiPage()
        {
            _aiPage = CreateHomeSidePage("AiPage");
            AddHomePageSubtitle(_aiPage.transform, Localization.Get("menu.tile_ai_desc"),
                new Vector2(.01f,.89f),new Vector2(.99f,.97f));
            _homeAiReportSearch=ClientInput(_aiPage.transform,"",F("Search by board, author, or report text","搜索沙盘、作者或报告内容"),.01f,.80f,.55f,.065f,0);
            StyleReportInput(_homeAiReportSearch);
            _homeAiReportSearch.onValueChanged.AddListener(_=>RefreshHomeAiReports());
            _homeAiArchiveFilter=ClientButton(_aiPage.transform,F("Current reports","当前报告"),.58f,.80f,.22f,.065f,()=>
            {
                _homeAiShowArchived=!_homeAiShowArchived;
                _homeAiArchiveFilter.GetComponentInChildren<TMP_Text>().text=_homeAiShowArchived?F("Archived reports","已归档报告"):F("Current reports","当前报告");
                RefreshHomeAiReports();
            });
            var refresh = ClientButton(_aiPage.transform,F("Refresh","刷新"),.82f,.80f,.17f,.065f,RefreshHomeAiReports);
            _homeAiReportStatus=ClientText(_aiPage.transform,"",13,.01f,.73f,.98f,.05f,HomeMuted);
            _homeAiReportStatus.richText=false;
            _homeAiReportList=ClientScroll(_aiPage.transform,"AIReports",.01f,.035f,.98f,.68f);
            UseMobileList(_homeAiReportList, RefreshHomeAiReports, layout: mobile =>
            {
                refresh.gameObject.SetActive(!mobile);
                ((RectTransform)_homeAiArchiveFilter.transform).anchorMax = new Vector2(mobile ? .99f : .80f, .865f);
            }, layoutRoot: _aiPage.transform);
            _homePages["ai"] = _aiPage;
        }

        private void RefreshHomeAiReports()
        {
            if(_homeAiReportList==null)return;
            ClearClientChildren(_homeAiReportList);
            var manager=SessionManager.Instance;
            var backend=BackendClient.Instance;
            if(manager==null || !backend.IsLoggedIn)
            {
                _homeAiReportStatus.text=F("Sign in to manage your AI reports.","登录后管理您的 AI 报告。");
                ClientButton(ClientRow(_homeAiReportList,"SignIn",64),F("Sign in","登录"),.03f,.15f,.30f,.70f,()=>OpenLoginScreen(RefreshHomeAiReports));
                return;
            }
            int epoch=LocalAccountStorage.Epoch;
            bool Current()=>this!=null && epoch==LocalAccountStorage.Epoch && backend.IsLoggedIn;
            string query=(_homeAiReportSearch?.text??"").Trim();
            var reports=new List<(string board,AnalysisReport report)>();
            int unreadable=0;
            foreach(var board in manager.GetSavedSessions(includeArchived:true, includeScheduledReviews:true))
            {
                SessionData data;
                try { data=manager.LoadSessionData(board.SessionName); }
                catch { unreadable++;continue; }
                if(data==null){unreadable++;continue;}
                foreach(var report in data.Reports??new List<AnalysisReport>())
                {
                    if(report==null || report.Source!="ai" || report.AuthorUserId!=backend.UserId || report.Archived!=_homeAiShowArchived)continue;
                    string searchable=board.SessionName+"\n"+report.AuthorName+"\n"+report.ResultText;
                    if(query.Length>0 && searchable.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
                    reports.Add((board.SessionName,report));
                }
            }
            reports=reports.OrderByDescending(item=>DateTimeOffset.TryParse(item.report.CreatedAt,out var date)?date:DateTimeOffset.MinValue).ToList();
            _homeAiReportStatus.text=reports.Count+F(" reports · newest first"," 份报告 · 最新优先")+
                (unreadable>0?F(" · Some boards could not be loaded."," · 部分沙盘无法加载。") : "");
            if(reports.Count==0)
            {
                var empty=ClientRow(_homeAiReportList,"Empty",130);
                ClientText(empty,query.Length>0?F("No matching AI reports.","没有匹配的 AI 报告。"):
                    _homeAiShowArchived?F("No archived AI reports.","暂无已归档的 AI 报告。"):
                    F("No saved AI reports.","暂无已保存的 AI 报告。"),16,.03f,.15f,.94f,.70f,HomeMuted);
            }
            foreach(var item in reports)
            {
                var report=item.report;string board=item.board;
                var row=ClientRow(_homeAiReportList,"AIReport",180);
                var thumbnail=ClientRect(row,"BoardThumbnail",.025f,.36f,.19f,.59f);
                var background=thumbnail.gameObject.AddComponent<Image>();
                background.color=HomeChromeButton;
                background.raycastTarget=false;
                var capture=ScreenshotManager.LoadAnalysisPreview(report.ReportId);
                if(capture==null)capture=ScreenshotManager.LoadThumbnail(board);
                if(capture!=null)
                {
                    var imageRect=ClientRect(thumbnail,"Image",0,0,1,1);
                    var image=imageRect.gameObject.AddComponent<Image>();
                    image.sprite=capture;image.preserveAspect=true;image.raycastTarget=false;
                    // Each load owns a new sprite and texture; release both when the list refreshes.
                    var ownedCapture=capture;
                    thumbnail.gameObject.AddComponent<FriendViewLifetime>().Released=()=>
                    {
                        if(ownedCapture!=null){Destroy(ownedCapture.texture);Destroy(ownedCapture);}
                    };
                    var open=thumbnail.gameObject.AddComponent<Button>();
                    open.targetGraphic=background;
                    background.raycastTarget=true;
                    open.onClick.AddListener(()=>{if(Current())ShowReportDetail(report,board);});
                }
                else
                {
                    var placeholder=ClientText(thumbnail,F("No preview","暂无预览"),12,0,0,1,1,HomeMuted);
                    placeholder.alignment=TextAlignmentOptions.Center;placeholder.raycastTarget=false;
                }
                var name=ClientText(row,board,19,.235f,.73f,.74f,.22f,HomeText);
                name.richText=false;name.fontStyle=FontStyles.Bold;
                string date=DateTimeOffset.TryParse(report.CreatedAt,out var created)?created.ToLocalTime().ToString("g"):report.CreatedAt;
                var meta=ClientText(row,date+" · "+report.AuthorName+(string.IsNullOrEmpty(report.EditedAt)?"":F(" · Edited"," · 已编辑")),12,.235f,.56f,.74f,.17f,HomeMuted);meta.richText=false;
                string preview=(report.ResultText??"").Replace('\n',' ');
                if(preview.Length>180)preview=preview.Substring(0,180)+"…";
                var summary=ClientText(row,preview,13,.235f,.34f,.74f,.22f,HomeMuted);summary.richText=false;summary.overflowMode=TextOverflowModes.Ellipsis;
                ClientButton(row,F("Open","打开"),.025f,.07f,.15f,.23f,()=>{if(Current())ShowReportDetail(report,board);},true);
                ClientButton(row,F("Edit","编辑"),.185f,.07f,.15f,.23f,()=>{if(Current())ShowReportEditor(report,board,RefreshHomeAiReports);});
                Button pdf=null;
                pdf=ClientButton(row,F("Export PDF","导出 PDF"),.345f,.07f,.19f,.23f,()=>{if(Current())ExportReportPdf(report,board,pdf,(TextMeshProUGUI)_homeAiReportStatus);});
                if(backend.IsTherapistAccount)
                    ClientButton(row,F("Share","共享"),.545f,.07f,.17f,.23f,()=>{if(Current())OpenReportSharing(board,report);});
                ClientButton(row,report.Archived?F("Restore","恢复"):F("Archive","归档"),.735f,.07f,.24f,.23f,()=>
                {
                    if(!Current())return;
                    try { manager.SetReportArchived(board,report.ReportId,!report.Archived);RefreshHomeAiReports(); }
                    catch(Exception) { _homeAiReportStatus.text=Localization.Get("clients.storage_error"); }
                });
            }
        }

        private void BuildHomeObjectsPage()
        {
            _objectsPage = CreateHomeSidePage("ObjectsPage");
            AddHomePageSubtitle(_objectsPage.transform, Localization.Get("menu.tile_objects_desc"),
                new Vector2(0.01f, 0.88f), new Vector2(0.95f, 0.97f));

            CreateHomeCtaCard(_objectsPage.transform, "Btn_ObjectsOpen", "objects",
                Localization.Get("menu.tile_objects"), Localization.Get("menu.tile_objects_desc"),
                new Vector2(0.01f, 0.62f), new Vector2(0.99f, 0.84f),
                HomeObjects, OpenHomeObjectsEntry);

            if (Application.isMobilePlatform && IsPhoneHomeLayout())
                _objectsPage.transform.Find("Subtitle").gameObject.SetActive(false);
            _homePages["objects"] = _objectsPage;
        }

        private bool _settingsPageForClient;
        private EntryRole _settingsEntryRole;

        private void BuildHomeSettingsPage()
        {
            _settingsPageForClient = BackendClient.Instance.IsClientAccount;
            _settingsEntryRole = CurrentEntryRole;
            _settingsPage = CreateHomeSidePage("SettingsPage");
            var list = ClientScroll(_settingsPage.transform, "SettingsList", .01f,.025f,.98f,.98f);
            BuildGeneralSettingsRows(list, true);
            _homePages["settings"] = _settingsPage;

            // One visual-order focus scope covers the sidebar and whichever Home page
            // is active. Shared dialogs register their own modal scope above it.
            var focusScope = _mainMenuPanel.GetComponent<Sandplay.UI.KeyboardFocusScope>();
            if (focusScope == null) focusScope = _mainMenuPanel.AddComponent<Sandplay.UI.KeyboardFocusScope>();
            focusScope.Configure(false,
                () =>
                {
                    if (_activeHomeNav == "chats" && _workspaceChatOpen) BackFromWorkspaceConversation();
                    else if (_activeHomeNav == "chats" && BackendClient.Instance.IsTherapistAccount) ShowHomeSection("clients");
                    else if (_activeHomeNav == "clients" && _compactClientPage && _clientProfileOpen)
                    {
                        _clientProfileOpen = false;
                        UpdateClientDirectoryVisibility();
                    }
                    else if (_activeHomeNav == "boards" && UseWorkspaceBoardPage) ShowHomeSection("home");
                    else if (!IsPrimaryHomeSection(_activeHomeNav)) ReturnFromHomeSubpage();
                    else if (_activeHomeNav != "home") ShowHomeSection("home");
                },
                () =>
                {
                    if (_activeHomeNav != "boards") ShowHomeSection("boards");
                    if (_myBoardsSearchInput != null)
                    {
                        _myBoardsSearchInput.Select();
                        _myBoardsSearchInput.ActivateInputField();
                    }
                },
                () => ShowNewBoardDialog("Board " + DateTime.Now.ToString("MMM dd HH:mm")));
        }

        private void ShowHomeSection(string key)
        {
            if (string.IsNullOrEmpty(key)) key = "home";
            if (BackendClient.Instance.IsClientAccount && !IsClientTab(key) && key != "settings" && key != "profile") key = "home";
            if (key == "profile" && !BackendClient.Instance.IsLoggedIn) key = "home";
            if (key == "profile" && !_homePages.ContainsKey(key)) BuildAccountProfilePage();
            if (key == "clients" && !CanShowClientNavigation) key = "home";
            if (key == "chats" && !CanShowChats) key = "home";
            if (key != "chats" && _workspaceChatOpen) CloseFriendChat();
            if (key == "organization" && !CanShowOrganizationNavigation) key = "home";
            if (key == "settings" && (_settingsPageForClient != BackendClient.Instance.IsClientAccount ||
                EntryMenuReady && _settingsEntryRole != CurrentEntryRole))
            {
                if (_settingsPage != null) { _settingsPage.SetActive(false); Destroy(_settingsPage); }
                BuildHomeSettingsPage();
            }
            if (!IsPhoneHomeLayout() || IsPrimaryHomeSection(key) || key == "boards" && UseWorkspaceBoardPage)
                _phonePageHistory.Clear();
            else if (_activeHomeNav != key)
            {
                if (_phonePageHistory.Count > 0 && _phonePageHistory.Peek() == key) _phonePageHistory.Pop();
                else _phonePageHistory.Push(_activeHomeNav);
            }
            _activeHomeNav = key;
            RefreshHomeNavigationLevel(key);

            CloseBoardOverflowMenu();
            if (_homeSettingsSheet != null)
            {
                Destroy(_homeSettingsSheet);
                _homeSettingsSheet = null;
            }
            if (_replaysPanel != null)
            {
                Destroy(_replaysPanel);
                _replaysPanel = null;
            }
            if (key != "multiplayer" && _networkPanel != null)
            {
                Destroy(_networkPanel);
                _networkPanel = null;
            }

            foreach (var pair in _homePages)
            {
                if (pair.Value != null)
                    pair.Value.SetActive(pair.Key == key && !UseEntryLanding(key));
            }

            foreach (var pair in _homeNavItems)
                ApplyHomeNavVisual(pair.Value, pair.Key == key);

            if (key == "boards")
                RefreshMyBoardsList();
            else if (key == "clients")
                RefreshClientsPage();
            else if (key == "organization")
                RefreshOrganizationPage();
            else if (key == "replays")
                RefreshHomeReplaysPage();
            else if (key == "schedules")
                RefreshSchedulesPage();
            else if (key == "reports")
                ShowReportsPage();
            else if (key == "chats")
                OpenChatsWorkspace();
            else if (key == "ai")
                RefreshHomeAiReports();
            else if (key == "settings")
                RefreshAccountSettings();
            else if (key == "profile")
                RefreshAccountProfilePage();
            if (_secondaryHomeHeader != null) _secondaryHomeHeader.transform.SetAsLastSibling();
            RefreshEntryWorkspace(key);
        }

        private void ApplyHomeNavVisual(GameObject nav, bool active)
        {
            if (nav == null) return;
            var img = nav.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = active ? GetNavActiveGradientSprite() : null;
                img.type = active ? Image.Type.Sliced : Image.Type.Simple;
                img.color = active ? Color.white : new Color(0f, 0f, 0f, 0f);
            }

            var iconImg = nav.transform.Find("Icon")?.GetComponent<Image>();
            if (iconImg != null)
                iconImg.color = HomeNavIdle;

            var label = nav.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
            if (label != null)
            {
                label.color = HomeNavIdle;
                label.fontStyle = active ? FontStyles.Bold : FontStyles.Normal;
            }
        }

        private void OnHomeSubscriptionStatusChanged(bool subscribed)
        {
            UpdateHomeUserChrome();
            RefreshSettingsValues();
        }

        private void OnAccountStatusChanged()
        {
            if (LocalAccountStorage.RequiresRestart) return;
            if (EntryMenuReady && CurrentEntryRole != _entryRole)
            {
                _entryScheduleRefreshAt = 0;
                _entryScheduleLoading = false;
                _entryScheduleRequest++;
                if (IsHomeMenuActive) ShowHomeSection("home");
                else _activeHomeNav = "home";
            }
            if (BackendClient.Instance.RequiresSignIn)
            {
                CloseAccountPopover();
                if (FindObjectOfType<Sandplay.UI.LoginScreen>() == null) OpenLoginScreen();
            }
            UpdateHomeUserChrome();
            RefreshSettingsValues();
            if (_accountPopover != null && _accountPopover.activeInHierarchy)
                CloseAccountPopover();
            else if (_activeHomeNav == "profile" && IsHomeMenuActive) RefreshAccountProfilePage();
        }

        private Sprite GetNavActiveGradientSprite()
        {
            if (_navActiveGradientSprite != null) return _navActiveGradientSprite;

            const int w = 64;
            const int h = 8;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            for (int x = 0; x < w; x++)
            {
                float t = x / (float)(w - 1);
                Color c = Color.Lerp(HomeNavActive, HomeNavActiveEnd, t);
                for (int y = 0; y < h; y++)
                    tex.SetPixel(x, y, c);
            }
            tex.Apply(false, true);
            _navActiveGradientSprite = Sprite.Create(
                tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(4, 4, 4, 4));
            return _navActiveGradientSprite;
        }

        private void ApplyHomeRoundedCorners(Image img, float radius)
        {
            if (img == null) return;
            if (_roundedUIMaterial == null)
            {
                var shader = Resources.Load<Shader>("Shaders/RoundedUI");
                if (shader == null) return;
                _roundedUIMaterial = new Material(shader);
                _roundedUIMaterial.SetFloat("_CornerRadius", 8f);
            }
            var mat = new Material(_roundedUIMaterial);
            mat.SetFloat("_CornerRadius", radius);
            img.material = mat;
        }

        private Sprite LoadHomeIcon(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (_homeIconCache.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var tex = Resources.Load<Texture2D>("UI/Home/" + key);
            if (tex == null) return null;
            var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            _homeIconCache[key] = sprite;
            return sprite;
        }

        private Image AddHomeIconGraphic(Transform parent, string iconKey, Vector2 anchorMin, Vector2 anchorMax, Color tint)
        {
            var iconGo = new GameObject("Icon");
            iconGo.transform.SetParent(parent, false);
            var iconImg = iconGo.AddComponent<Image>();
            iconImg.sprite = LoadHomeIcon(iconKey);
            iconImg.preserveAspect = true;
            iconImg.color = tint;
            iconImg.raycastTarget = false;
            var iconRT = iconGo.GetComponent<RectTransform>();
            iconRT.anchorMin = anchorMin;
            iconRT.anchorMax = anchorMax;
            iconRT.offsetMin = Vector2.zero;
            iconRT.offsetMax = Vector2.zero;
            return iconImg;
        }

        private void RefreshHomeReplaysPage() => RenderHomeReplaysPage(false);

        private void RenderHomeReplaysPage(bool append)
        {
            if(_homeReplaysListContent==null)return;
            CloseBoardOverflowMenu();
            bool mobile = _replayGestures?.IsMobile == true;
            var cards = mobile ? _phoneReplayCards : _homeReplaysListContent.transform;
            if (!append)
            {
                ClearClientChildren(_homeReplaysListContent.transform);
                ClearClientChildren(_phoneReplayCards);
                if (mobile) cards.parent.GetComponent<ScrollRect>().verticalNormalizedPosition = 1;
            }
            bool vip=HasCapability("replays.play");
            _homeReplaysNoteTxt.text=vip ? Localization.Get("replays.storage_note") : F("Replays are saved on this device. Playback depends on your plan and grants.", "回放保存在此设备上，播放权限取决于您的方案及授权。");
            var files = append ? _phoneReplayFiles : ListSessionFiles();
            if (files == null) return;
            if (!append)
            {
                _latestReplay = files.Count > 0 ? files[0] : null;
                string query = _replaySearch.text.Trim();
                files.RemoveAll(path =>
                {
                    SessionPlayer.TryPeek(path, out var meta);
                    string name = string.IsNullOrEmpty(meta.BoardName) ? System.IO.Path.GetFileNameWithoutExtension(path) : meta.BoardName;
                    return name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0;
                });
                if (_replayOldestFirst) files.Reverse();
                _phoneReplayFiles = mobile ? files : null;
            }
            int pages = Mathf.Max(1, (files.Count + ReplayPageSize - 1) / ReplayPageSize);
            _replayPageIndex = Mathf.Clamp(_replayPageIndex, 0, pages - 1);
            _replayPrev.interactable = _replayPageIndex > 0;
            _replayNext.interactable = _replayPageIndex + 1 < pages;
            _replayPageLabel.text = $"{_replayPageIndex + 1} / {pages}";
            int first = mobile ? cards.childCount : _replayPageIndex * ReplayPageSize;
            int end = Mathf.Min(first + ReplayPageSize, files.Count);
            if (_replayGestures != null) _replayGestures.HasMore = mobile && end < files.Count;
            if (files.Count == 0)
            {
                var empty = mobile ? ClientRow(cards, "EmptyReplays", 96) : cards;
                ClientText(empty, Localization.Get("replays.empty"), 16, 0, .35f, 1, .3f, HomeMuted).alignment = TextAlignmentOptions.Center;
            }
            var replayBoards = SessionManager.Instance?.GetSavedSessions(includeArchived: true);
            var replayClientNames = BoardClientNames();
            for (int index = first; index < end; index++)
            {
                string path = files[index];
                AddHomeReplayCard(cards, path, vip, path == _latestReplay, index - first, replayBoards, replayClientNames, mobile);
            }
        }

        /// <summary>
        /// Parent a host/join panel into the Multiplayer right page (no cancel needed).
        /// </summary>
        private bool TryEmbedNetworkPanelInHome(GameObject panel)
        {
            if (!IsHomeMenuActive || _multiplayerPage == null || panel == null || BackendClient.Instance.IsClientAccount)
                return false;

            // The shared secondary-page header stays outside the embedded form.
            ShowHomeSection("multiplayer");
            if (_secondaryHomeHeaderTitle != null)
                _secondaryHomeHeaderTitle.text = panel.name == "HostPanel"
                    ? F("Host a session", "主持会话")
                    : F("Join a session", "加入会话");
            // Notification/settings/account controls belong to the Multiplayer
            // landing page, not to the focused host/join workflow.
            if (_secondaryHomeHeaderBell != null)
                _secondaryHomeHeaderBell.gameObject.SetActive(false);
            if (_secondaryHomeHeaderSettings != null)
                _secondaryHomeHeaderSettings.gameObject.SetActive(false);
            if (_secondaryHomeHeaderAccount != null)
                _secondaryHomeHeaderAccount.SetActive(false);

            panel.transform.SetParent(_multiplayerPage.transform, false);
            StretchFull(panel);
            panel.transform.SetAsLastSibling();
            return true;
        }

        private GameObject CreateHomeNavItem(Transform parent, string name, string iconKey, string label,
            float anchorMaxY, float height, bool active, bool proBadge, Action onClick)
        {
            float anchorMinY = anchorMaxY - height;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = active ? GetNavActiveGradientSprite() : null;
            img.type = active ? Image.Type.Sliced : Image.Type.Simple;
            img.color = active ? Color.white : new Color(0f, 0f, 0f, 0f);
            ApplyHomeRoundedCorners(img, 12f);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.08f, anchorMinY);
            rt.anchorMax = new Vector2(0.92f, anchorMaxY);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            AddHomeIconGraphic(go.transform, iconKey,
                new Vector2(0.08f, 0.24f), new Vector2(0.22f, 0.76f),
                HomeNavIdle);

            var txtGo = new GameObject("Label");
            txtGo.transform.SetParent(go.transform, false);
            var txt = txtGo.AddComponent<TextMeshProUGUI>();
            txt.text = label;
            txt.font = GetUIFont();
            txt.fontSize = 14;
            txt.enableWordWrapping = false;
            txt.enableAutoSizing = true;
            txt.fontSizeMin = 7;
            txt.fontSizeMax = 14;
            txt.overflowMode = TextOverflowModes.Ellipsis;
            txt.fontStyle = active ? FontStyles.Bold : FontStyles.Normal;
            txt.color = HomeNavIdle;
            txt.alignment = TextAlignmentOptions.MidlineLeft;
            txt.raycastTarget = false;
            var txtRT = txtGo.GetComponent<RectTransform>();
            txtRT.anchorMin = new Vector2(0.28f, 0f);
            txtRT.anchorMax = new Vector2(proBadge ? 0.75f : 0.94f, 1f);
            txtRT.offsetMin = Vector2.zero;
            txtRT.offsetMax = Vector2.zero;

            if (proBadge)
            {
                var badgeGo = new GameObject("ProBadge");
                badgeGo.transform.SetParent(go.transform, false);
                var badgeImg = badgeGo.AddComponent<Image>();
                badgeImg.color = HomeProPurple;
                badgeImg.raycastTarget = false;
                ApplyHomeRoundedCorners(badgeImg, 10f);
                var badgeRT = badgeGo.GetComponent<RectTransform>();
                badgeRT.anchorMin = new Vector2(0.78f, 0.26f);
                badgeRT.anchorMax = new Vector2(0.94f, 0.74f);
                badgeRT.offsetMin = Vector2.zero;
                badgeRT.offsetMax = Vector2.zero;
                var badgeLblGo = new GameObject("Label");
                badgeLblGo.transform.SetParent(badgeGo.transform, false);
                var badgeLbl = badgeLblGo.AddComponent<TextMeshProUGUI>();
                badgeLbl.text = Localization.Get("sub.pro_badge") + "+";
                badgeLbl.font = GetUIFont();
                badgeLbl.fontSize = 8;
                badgeLbl.enableWordWrapping = false;
                badgeLbl.enableAutoSizing = true;
                badgeLbl.fontSizeMin = 5;
                badgeLbl.fontSizeMax = 8;
                badgeLbl.overflowMode = TextOverflowModes.Ellipsis;
                badgeLbl.fontStyle = FontStyles.Bold;
                badgeLbl.alignment = TextAlignmentOptions.Center;
                badgeLbl.color = Color.white;
                badgeLbl.raycastTarget = false;
                StretchFull(badgeLblGo);
            }

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.92f, 0.94f, 1f, 1f);
            colors.pressedColor = new Color(0.85f, 0.88f, 0.95f, 1f);
            colors.selectedColor = Color.white;
            btn.colors = colors;
            if (onClick != null)
                btn.onClick.AddListener(() => onClick());

            return go;
        }

        private void CreateHomeCtaCard(Transform parent, string name, string iconKey, string title, string desc,
            Vector2 anchorMin, Vector2 anchorMax, Color bg, Action onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = bg;
            ApplyRoundedCorners(img);
            var outline = go.AddComponent<Outline>();
            outline.effectColor = HomeCardBorder;
            outline.effectDistance = new Vector2(1f, -1f);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            // Equal flex when parented under a HorizontalLayoutGroup (home CTA row).
            var le = go.AddComponent<LayoutElement>();
            le.flexibleWidth = 1f;
            le.flexibleHeight = 1f;
            le.minWidth = 0f;

            var iconGo = new GameObject("IconBg");
            iconGo.transform.SetParent(go.transform, false);
            var iconBg = iconGo.AddComponent<Image>();
            bool lightSurface = HomeIsLight && bg.grayscale > 0.70f;
            Color cardInk = lightSurface ? HomeText : Color.white;
            iconBg.color = lightSurface ? new Color(0.05f, 0.42f, 0.40f, 0.09f) : new Color(1f, 1f, 1f, 0.16f);
            iconBg.raycastTarget = false;
            ApplyRoundedCorners(iconBg);
            var iconRT = iconGo.GetComponent<RectTransform>();
            iconRT.anchorMin = new Vector2(0.05f, 0.26f);
            iconRT.anchorMax = new Vector2(0.05f, 0.74f);
            iconRT.pivot = new Vector2(0f, 0.5f);
            iconRT.sizeDelta = new Vector2(36f, 0f);
            AddHomeIconGraphic(iconGo.transform, iconKey,
                new Vector2(0.18f, 0.18f), new Vector2(0.82f, 0.82f), lightSurface ? HomeIconAccent(iconKey) : Color.white);

            var titleGo = new GameObject("Title");
            titleGo.transform.SetParent(go.transform, false);
            var titleTxt = titleGo.AddComponent<TextMeshProUGUI>();
            titleTxt.text = title;
            titleTxt.font = GetUIFont();
            titleTxt.fontSize = 16;
            titleTxt.fontStyle = FontStyles.Bold;
            titleTxt.color = cardInk;
            titleTxt.alignment = TextAlignmentOptions.Left;
            titleTxt.raycastTarget = false;
            var titleRT = titleGo.GetComponent<RectTransform>();
            titleRT.anchorMin = new Vector2(0.22f, 0.50f);
            titleRT.anchorMax = new Vector2(0.86f, 0.88f);
            titleRT.offsetMin = Vector2.zero;
            titleRT.offsetMax = Vector2.zero;

            var descGo = new GameObject("Desc");
            descGo.transform.SetParent(go.transform, false);
            var descTxt = descGo.AddComponent<TextMeshProUGUI>();
            descTxt.text = desc;
            descTxt.font = GetUIFont();
            descTxt.fontSize = 9;
            descTxt.color = lightSurface ? HomeMuted : new Color(1f, 1f, 1f, 0.80f);
            descTxt.alignment = TextAlignmentOptions.TopLeft;
            descTxt.raycastTarget = false;
            var descRT = descGo.GetComponent<RectTransform>();
            descRT.anchorMin = new Vector2(0.22f, 0.12f);
            descRT.anchorMax = new Vector2(0.86f, 0.52f);
            descRT.offsetMin = Vector2.zero;
            descRT.offsetMax = Vector2.zero;

            if (name == "Btn_HostOnline")
            {
                titleRT.anchorMax = new Vector2(.57f, .88f);
                descRT.anchorMax = new Vector2(.57f, .52f);
                var video = ClientRect(go.transform, "VideoIcon", .59f, .30f, .09f, .40f)
                    .gameObject.AddComponent<Sandplay.UI.MeetingHudGlyph>();
                video.Icon = Sandplay.UI.MeetingHudGlyph.Kind.Camera;
                video.color = cardInk;
                video.raycastTarget = false;
                var voice = ClientRect(go.transform, "VoiceIcon", .73f, .30f, .09f, .40f)
                    .gameObject.AddComponent<Sandplay.UI.MeetingHudGlyph>();
                voice.Icon = Sandplay.UI.MeetingHudGlyph.Kind.Microphone;
                voice.color = cardInk;
                voice.raycastTarget = false;
            }

            AddHomeIconGraphic(go.transform, "chevron",
                new Vector2(0.88f, 0.32f), new Vector2(0.96f, 0.68f),
                lightSurface ? HomeText : new Color(1f, 1f, 1f, 0.72f));

            if (Application.isMobilePlatform && IsPhoneHomeLayout() &&
                (parent.gameObject == _multiplayerPage || parent.gameObject == _objectsPage))
            {
                float top = parent.gameObject == _objectsPage ? 4 : name == "Btn_Join" ? 128 : 48;
                WorkspaceLayout.Top(go.transform, 0, 1, top, 72);
                WorkspaceLayout.Top(iconRT, 0, 0, 16, 40, 8, -48);
                WorkspaceLayout.Top(titleRT, 0, 1, 9, 24, 58, 32);
                WorkspaceLayout.Top(descRT, 0, 1, 34, 34, 58, 32);
                descTxt.fontSize = 13;
            }
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.highlightedColor = HomeIsLight ? Color.Lerp(bg, HomePrimary, 0.07f) : bg * 1.12f;
            colors.pressedColor = Color.Lerp(bg, HomePrimary, 0.14f);
            btn.colors = colors;
            btn.onClick.AddListener(() => onClick?.Invoke());
        }

        private void CreateHomeFeatureTile(Transform parent, string name, string iconKey, string title, string desc,
            Vector2 anchorMin, Vector2 anchorMax, Color bg, bool proBadge, Action onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = bg;
            ApplyRoundedCorners(img);
            var outline = go.AddComponent<Outline>();
            outline.effectColor = HomeCardBorder;
            outline.effectDistance = new Vector2(1f, -1f);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var iconPlate = new GameObject("IconPlate");
            iconPlate.transform.SetParent(go.transform, false);
            var iconPlateImage = iconPlate.AddComponent<Image>();
            Color accent = HomeIconAccent(iconKey);
            iconPlateImage.color = new Color(accent.r, accent.g, accent.b, HomeIsLight ? .10f : .20f);
            iconPlateImage.raycastTarget = false;
            ApplyHomeRoundedCorners(iconPlateImage, 10f);
            var iconPlateRT = iconPlate.GetComponent<RectTransform>();
            iconPlateRT.anchorMin = new Vector2(.05f, .5f);
            iconPlateRT.anchorMax = new Vector2(.05f, .5f);
            iconPlateRT.pivot = new Vector2(0, .5f);
            iconPlateRT.sizeDelta = new Vector2(54, 54);
            AddHomeIconGraphic(iconPlate.transform, iconKey,
                new Vector2(0.22f, 0.22f), new Vector2(0.78f, 0.78f), accent);

            var titleGo = new GameObject("Title");
            titleGo.transform.SetParent(go.transform, false);
            var titleTxt = titleGo.AddComponent<TextMeshProUGUI>();
            titleTxt.text = title;
            titleTxt.font = GetUIFont();
            titleTxt.fontSize = 13;
            titleTxt.fontStyle = FontStyles.Bold;
            titleTxt.color = HomeText;
            titleTxt.alignment = TextAlignmentOptions.MidlineLeft;
            titleTxt.enableWordWrapping = false;
            titleTxt.enableAutoSizing = true;
            titleTxt.fontSizeMin = 10;
            titleTxt.fontSizeMax = 13;
            titleTxt.overflowMode = TextOverflowModes.Ellipsis;
            titleTxt.raycastTarget = false;
            var titleRT = titleGo.GetComponent<RectTransform>();
            // Match the icon's left anchor, then reserve its fixed width and a gap.
            titleRT.anchorMin = new Vector2(.05f, .53f);
            titleRT.anchorMax = new Vector2(.88f, .80f);
            titleRT.offsetMin = new Vector2(68f, 0f);
            titleRT.offsetMax = new Vector2(proBadge ? -60f : 0f, 0f);

            var descGo = new GameObject("Desc");
            descGo.transform.SetParent(go.transform, false);
            var descTxt = descGo.AddComponent<TextMeshProUGUI>();
            descTxt.text = desc;
            descTxt.font = GetUIFont();
            descTxt.fontSize = 8;
            descTxt.color = HomeMuted;
            descTxt.alignment = TextAlignmentOptions.MidlineLeft;
            descTxt.enableWordWrapping = true;
            descTxt.overflowMode = TextOverflowModes.Ellipsis;
            descTxt.raycastTarget = false;
            var descRT = descGo.GetComponent<RectTransform>();
            descRT.anchorMin = new Vector2(.05f, .17f);
            descRT.anchorMax = new Vector2(.88f, .51f);
            descRT.offsetMin = new Vector2(68f, 0f);
            descRT.offsetMax = Vector2.zero;

            if (proBadge)
            {
                var badgeGo = new GameObject("ProBadge");
                badgeGo.transform.SetParent(go.transform, false);
                var badgeImg = badgeGo.AddComponent<Image>();
                badgeImg.color = HomeProPurple;
                badgeImg.raycastTarget = false;
                ApplyHomeRoundedCorners(badgeImg, 9f);
                var badgeRT = badgeGo.GetComponent<RectTransform>();
                badgeRT.anchorMin = new Vector2(.88f, .665f);
                badgeRT.anchorMax = new Vector2(.88f, .665f);
                badgeRT.pivot = new Vector2(1f, .5f);
                badgeRT.anchoredPosition = Vector2.zero;
                badgeRT.sizeDelta = new Vector2(52f, 20f);
                var badgeLblGo = new GameObject("Label");
                badgeLblGo.transform.SetParent(badgeGo.transform, false);
                var badgeLbl = badgeLblGo.AddComponent<TextMeshProUGUI>();
                badgeLbl.text = Localization.Get("sub.pro_badge") + "+";
                badgeLbl.font = GetUIFont();
                badgeLbl.fontSize = 9;
                badgeLbl.fontStyle = FontStyles.Bold;
                badgeLbl.alignment = TextAlignmentOptions.Center;
                badgeLbl.color = HomeIsLight ? new Color(.25f,.10f,.50f,1f) : Color.white;
                badgeLbl.raycastTarget = false;
                StretchFull(badgeLblGo);
            }

            AddHomeIconGraphic(go.transform, "chevron",
                new Vector2(.91f, .30f), new Vector2(.98f, .70f),
                HomeText);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
        }

        private void OpenHomeObjectsEntry()
        {
            var client = BackendClient.Instance;
            if (client == null || !client.IsLoggedIn)
            {
                OpenLoginScreen(OpenHomeObjectsEntry);
                return;
            }
            ShowCatalogManagementPanel();
        }

        private void ShowHomeSettingsSheet()
        {
            if (_homeSettingsSheet != null) { CloseHomeSettingsSheet(); return; }
            var overlay = ClientRect(_mainMenuPanel.transform, "HomeSettingsSheet", 0,0,1,1);
            _homeSettingsSheet = overlay.gameObject;
            var dim = overlay.gameObject.AddComponent<Image>(); dim.color = new Color(0,0,0,.65f);
            Sandplay.UI.DialogBackdrop.Apply(dim);
            var dismiss = overlay.gameObject.AddComponent<Button>();
            dismiss.transition = Selectable.Transition.None;
            dismiss.onClick.AddListener(CloseHomeSettingsSheet);
            var box = ClientRect(overlay, "Box", .5f,.5f,0,0);
            var size = ((RectTransform)_mainMenuPanel.transform).rect.size;
            box.sizeDelta = new Vector2(Mathf.Min(700, size.x-24), Mathf.Min(520, size.y-24));
            StylePopupSurface(box.gameObject.AddComponent<Image>());
            box.gameObject.AddComponent<Button>().transition = Selectable.Transition.None;
            ClientText(box, Localization.Get("settings.title"), 23, .04f,.84f,.78f,.12f, HomeText);
            ClientButton(box, "×", .87f,.85f,.09f,.10f, CloseHomeSettingsSheet);
            var list = ClientScroll(box, "SettingsList", .03f,.04f,.94f,.76f);
            BuildGeneralSettingsRows(list, false);
        }

        private void CloseHomeSettingsSheet()
        {
            var sheet = _homeSettingsSheet;
            _homeSettingsSheet = null;
            if (sheet == null) return;
            sheet.SetActive(false);
            if (Application.isPlaying) Destroy(sheet); else DestroyImmediate(sheet);
        }

        private void UpdateHomeUserChrome()
        {
            RefreshAccountSettings();
            bool loggedIn = BackendClient.Instance != null && BackendClient.Instance.IsLoggedIn;
            RefreshSettingsSignOut(_activeHomeNav, loggedIn);
            if (_secondaryHomeHeader != null && _secondaryHomeHeader.activeSelf && EntryMenuReady && IsPhoneHomeLayout())
                LayoutPhoneSecondaryHeader(_activeHomeNav);
            string userName = loggedIn ? BackendClient.Instance.UserName : Localization.Get("menu.account");
            bool subscribed = BackendClient.Instance != null && BackendClient.Instance.IsSubscribed;

            if (_friendsSidebar != null)
                _friendsSidebar.gameObject.SetActive(BackendClient.Instance.ExternalContactsAllowed);

            if (_sidebarUserTxt != null)
                _sidebarUserTxt.text = userName;

            if (_sidebarProBadgeTxt != null)
            {
                // Target mockup: gold pill + dark "PRO+" text
                _sidebarProBadgeTxt.text = Localization.Get("sub.pro_badge") + "+";
                _sidebarProBadgeTxt.color = new Color(0.12f, 0.10f, 0.05f, 1f);
            }
            if (_sidebarProBadgeImg != null)
            {
                _sidebarProBadgeImg.color = HomeGold;
                bool compactHeader = _homeDashboardContent != null &&
                    _sidebarProBadgeImg.transform.IsChildOf(_homeDashboardContent.transform);
                _sidebarProBadgeImg.gameObject.SetActive(subscribed && !compactHeader);
            }

            if (_proBtn != null) _proBtn.gameObject.SetActive(!BackendClient.Instance.IsClientAccount);
            if (_proBtn != null)
            {
                var lbl = _proBtn.GetComponentInChildren<TextMeshProUGUI>();
                if (lbl != null)
                    lbl.text = subscribed
                        ? Localization.Get("sub.subscribed_badge")
                        : Localization.Get("sub.pro_badge");
                var img = _proBtn.GetComponent<Image>();
                if (img != null)
                    img.color = subscribed
                        ? new Color(0.16f, 0.58f, 0.38f, 1f)
                        : HomeGold;
            }
        }

        // ── RevenueCat ───────────────────────────────────────────────────────

        private void CreateRevenueCatManager()
        {
            var go = new GameObject("RevenueCatManager");
            var mgr = go.AddComponent<RevenueCatManager>();
            mgr.Initialize(
                _config != null ? _config.RevenueCatAppleApiKey : "REPLACE_WITH_APPLE_KEY",
                _config != null ? _config.RevenueCatGoogleApiKey : "REPLACE_WITH_GOOGLE_KEY",
                _config != null ? _config.RevenueCatEntitlementId : "premium"
            );
        }

        private GameObject _accountPopover;
        private void CloseAccountPopover()
        {
            var overlay = _accountPopover;
            _accountPopover = null;
            if (overlay == null) return;
            overlay.SetActive(false);
            if (Application.isPlaying) Destroy(overlay); else DestroyImmediate(overlay);
        }

        private void ShowAccountPopover()
        {
            var selected = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
            OpenAccountMenu(selected != null && selected.activeInHierarchy ? selected.transform as RectTransform : null);
        }

        private void OpenAccountMenu(RectTransform trigger)
        {
            if (_accountPopover != null) { CloseAccountPopover(); return; }
            var client = BackendClient.Instance;
            if (!client.IsLoggedIn) { OpenLoginScreen(null); return; }
            if (IsHomeMenuActive && (IsPhoneHomeLayout() || _activeHomeNav == "profile"))
            {
                if (_activeHomeNav != "profile") _profileReturnSection = _activeHomeNav;
                ShowHomeSection("profile");
                return;
            }

            var overlay = ClientRect(_safeArea.transform, "ProfilePopover", 0, 0, 1, 1);
            _accountPopover = overlay.gameObject;
            var backdrop = ClientRect(overlay, "Backdrop", 0, 0, 1, 1);
            backdrop.gameObject.AddComponent<Image>().color = new Color(.04f, .08f, .09f, .09f);
            var dismiss = backdrop.gameObject.AddComponent<Button>();
            dismiss.transition = Selectable.Transition.None;
            dismiss.navigation = new Navigation { mode = Navigation.Mode.None };
            dismiss.onClick.AddListener(CloseAccountPopover);

            var card = ClientRect(overlay, "YourProfile", 0, 1, 0, 0);
            card.pivot = new Vector2(0, 1);
            StylePopupSurface(card.gameObject.AddComponent<Image>());
            var viewport = ClientRect(card, "Viewport", 0, 0, 1, 1);
            const float inset = 8;
            viewport.offsetMin = new Vector2(inset, inset);
            viewport.offsetMax = new Vector2(-inset, -inset);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = ClientRect(viewport, "Content", 0, 1, 1, 0);
            content.pivot = new Vector2(.5f, 1);
            var scroll = card.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28;
            var focus = card.gameObject.AddComponent<KeyboardFocusScope>();
            focus.Configure(true, CloseAccountPopover);
            focus.OpenedWithPointer = Input.GetMouseButtonUp(0) || Input.touchCount > 0;

            var photo = ClientRect(content, "Avatar", 0, 0, 0, 0);
            WorkspaceLayout.Top(photo, 0, 0, 4, 36, 8, -44);
            AddWorkspaceAvatar(photo, new FriendPerson { id = client.UserId, name = client.UserName, avatar_url = client.UserAvatarUrl });
            var name = ClientText(content, client.UserName, 16, 0, 0, 0, 0, HomeText);
            name.fontStyle = FontStyles.Bold;
            name.enableWordWrapping = false;
            WorkspaceLayout.Top(name.transform, 0, 1, 2, 22, 54, 8);
            var identity = ClientText(content, client.IsClientAccount ? F("Client account", "来访者账号") : client.UserEmail,
                14, 0, 0, 0, 0, HomeMuted);
            identity.enableWordWrapping = false;
            WorkspaceLayout.Top(identity.transform, 0, 1, 24, 17, 54, 8);

            float y = 45;
            const float rowGap = 3;
            void Rule()
            {
                var rule = ClientRect(content, "Divider", 0, 0, 0, 0);
                WorkspaceLayout.Top(rule, 0, 1, y + 3, 1, 8, 8);
                rule.gameObject.AddComponent<Image>().color = WorkspaceBorder;
                rule.GetComponent<Image>().raycastTarget = false;
                y += 10;
            }
            void ActionRow(string id, string title, Action action, bool danger = false, bool usage = false)
            {
                var row = ClientRect(content, id, 0, 0, 0, 0);
                float height = usage ? 44 : 32;
                WorkspaceLayout.Top(row, 0, 1, y, height);
                var surface = row.gameObject.AddComponent<Image>();
                surface.color = PopupSurface;
                ApplyHomeRoundedCorners(surface, 6);
                var button = row.gameObject.AddComponent<Button>();
                button.targetGraphic = surface;
                SandtrayActionButton.ApplyTint(button);
                button.onClick.AddListener(() => { CloseAccountPopover(); action(); });
                var label = ClientText(row, title, 14, 0, 0, 0, 0, danger ? WorkspaceDangerText : HomeText);
                WorkspaceLayout.Top(label.transform, 0, 1, usage ? 2 : 0, usage ? 22 : height, 8, 8);
                if (usage)
                {
                    _hostingWalletLabel = ClientText(row, F("Hosting minutes", "主持分钟数"), 13, 0, 0, 0, 0, HomeMuted);
                    WorkspaceLayout.Top(_hostingWalletLabel.transform, 0, 1, 23, 17, 8, 8);
                    _hostingWalletNext = 0;
                    _hostingWalletUser = -1;
                }
                y += height + rowGap;
            }

            Rule();
            ActionRow("EditPersonalProfile", F("Edit profile", "编辑个人资料"), EditAccountProfile);
            if (client.IsTherapistAccount)
                ActionRow("EditTherapistProfile", F("Edit therapist profile", "编辑治疗师资料"), OpenTherapistProfile);
            if (!client.IsClientAccount)
            {
                ActionRow("AccountSecurity", F("Account security", "账号安全"), () => ShowAccountSecurity(false));
                Rule();
                ActionRow("ProfileSubscription", client.IsSubscribed ? F("VIP active", "VIP 已开通") : F("Explore VIP plans", "了解 VIP 方案"), ShowPaywallPanel);
                ActionRow("Btn_ProfileUsage", F("Usage tracking", "用量记录"), () => ShowHostingUsage(), usage: true);
            }
            Rule();
            ActionRow("ProfileSignOut", F("Log out", "退出登录"), SignOutFromHome, danger: true);

            content.sizeDelta = new Vector2(0, y - rowGap);
            WorkspaceLayout.Track(overlay, size =>
            {
                const float margin = 10, gap = 10;
                float width = Mathf.Min(260, Mathf.Max(1, size.x - 2 * margin));
                float right = size.x - margin, top = margin, bottom = margin;
                if (trigger != null && trigger.gameObject.activeInHierarchy)
                {
                    var bounds = trigger.rect;
                    var upper = overlay.InverseTransformPoint(trigger.TransformPoint(new Vector2(bounds.xMax, bounds.yMax)));
                    var lower = overlay.InverseTransformPoint(trigger.TransformPoint(bounds.min));
                    right = upper.x - overlay.rect.xMin;
                    top = overlay.rect.yMax - upper.y;
                    bottom = overlay.rect.yMax - lower.y;
                }
                float below = size.y - bottom - gap - margin;
                float above = top - gap - margin;
                float natural = content.sizeDelta.y + 2 * inset;
                bool flip = below < natural && above > below;
                float height = Mathf.Clamp(natural, 1, Mathf.Max(1, flip ? above : below));
                float left = Mathf.Clamp(right - width, margin, Mathf.Max(margin, size.x - width - margin));
                float menuTop = Mathf.Clamp(flip ? top - gap - height : bottom + gap, margin, Mathf.Max(margin, size.y - height - margin));
                card.sizeDelta = new Vector2(width, height);
                card.anchoredPosition = new Vector2(left, -menuTop);
            });
        }

        private void SignOutFromHome()
        {
            var client = BackendClient.Instance;
            if (!client.IsLoggedIn) return;
            CloseAccountPopover();
            client.SignOut();
            UpdateAccountButton();
        }

        private void EditAccountProfile()
        {
            var client = BackendClient.Instance;
            if (!client.IsLoggedIn) return;
            var box = ClientDialog(F("Edit profile", "编辑个人资料"), 680, 700);
            var dialog = _clientDialog; int user = client.UserId;
            bool Current() => dialog != null && _clientDialog == dialog && client.IsLoggedIn && client.UserId == user;
            var content = ClientScroll(box,"PersonalProfileFields",.04f,.18f,.92f,.65f);
            var status = ClientText(box,F("Loading profile…", "正在加载资料…"),12,.04f,.12f,.92f,.05f,HomeMuted);
            BackendClient.PersonalProfileData data = null;
            bool saving = false;
            var save = ClientButton(box,F("Save changes", "保存更改"),.52f,.035f,.44f,.07f,()=>
            {
                if (data == null || saving) return;
                if (string.IsNullOrWhiteSpace(data.name) || string.IsNullOrWhiteSpace(data.email))
                { status.text = F("Enter a name and email address.", "请输入姓名和邮箱地址。"); return; }
                if (!string.IsNullOrWhiteSpace(data.age) && (!int.TryParse(data.age,out int age) || age < 0 || age > 120))
                { status.text = F("Age must be between 0 and 120, or blank.", "年龄应为 0 至 120，或留空。"); return; }
                saving = true;
                var group = content.GetComponent<CanvasGroup>(); group.interactable = false;
                status.text = F("Saving…", "正在保存…");
                client.PersonalProfile(data, result =>
                {
                    if (!Current()) return;
                    UpdateAccountButton(); CloseClientDialog(); ShowAccountPopover();
                }, error =>
                {
                    if (!Current()) return;
                    saving = false; group.interactable = true; status.text = error;
                });
            },true);
            save.interactable = false;
            ClientButton(box,"dialog.cancel",.04f,.035f,.44f,.07f,CloseClientDialog);
            content.gameObject.AddComponent<CanvasGroup>();
            client.PersonalProfile(null, profile =>
            {
                if (!Current()) return;
                data = profile; save.interactable = true;
                status.text = F("Optional details are private; they are not automatically shared with therapists.", "选填资料为私密信息，不会自动分享给治疗师。");
                void Field(string label, string value, int limit, Action<string> change, bool multiline = false)
                {
                    var row = ClientRow(content,"Field",multiline ? 126 : 78);
                    ClientText(row,label,12,.025f,.72f,.95f,.25f,HomeMuted);
                    var input = ClientInput(row,value ?? "",F("Optional", "选填"),.025f,.06f,.95f,.63f,limit);
                    if (multiline) input.lineType = TMP_InputField.LineType.MultiLineNewline;
                    input.readOnly = change == null;
                    if (change != null) input.onValueChanged.AddListener(newValue => change(newValue));
                }
                var photoRow = ClientRow(content,"Photo",108);
                var avatar = ClientRect(photoRow,"Avatar",.025f,.12f,.18f,.76f);
                byte[] photo = null;
                try { if (!string.IsNullOrEmpty(data.image_data)) photo = Convert.FromBase64String(data.image_data); } catch (FormatException) { }
                SetClientAvatar(avatar,data.name,photo);
                SetClientPhotoOverlay(avatar,photo!=null&&photo.Length>0);
                var picker = box.gameObject.AddComponent<ClientPhotoPicker>();
                ClientButton(photoRow,F("Choose photo", "选择照片"),.25f,.52f,.70f,.36f,()=>picker.Pick(bytes=>
                {
                    if (!Current() || saving) return;
                    data.image_data = Convert.ToBase64String(bytes); SetClientAvatar(avatar,data.name,bytes);
                    SetClientPhotoOverlay(avatar,true);
                },()=> { if (Current()) status.text = F("Unable to read photo.", "无法读取照片。"); },F("Choose profile photo", "选择个人照片")));
                ClientButton(photoRow,F("Remove photo", "移除照片"),.25f,.10f,.70f,.36f,()=>
                { data.image_data = ""; SetClientAvatar(avatar,data.name,null); SetClientPhotoOverlay(avatar,false); });
                Field(F("Display name (required)", "显示名称（必填）"),data.name,150,v=>data.name=v.Trim());
                if (!client.IsClientAccount) Field(F("Email · change in Account security", "邮箱 · 请在账号安全中更改"),data.email,254,null);
                Field(F("Preferred name", "常用称呼"),data.preferred_name,150,v=>data.preferred_name=v);
                Field(F("Age", "年龄"),data.age,3,v=>data.age=v.Trim());
                Field(F("Gender (self-described)", "性别（自行填写）"),data.gender,80,v=>data.gender=v);
                Field(F("Pronouns", "称谓 / 代词"),data.pronouns,80,v=>data.pronouns=v);
                Field(F("Preferred languages", "常用语言"),data.languages,200,v=>data.languages=v);
                Field(F("Country / region", "国家 / 地区"),data.country,100,v=>data.country=v);
                Field(F("City", "城市"),data.city,100,v=>data.city=v);
                Field(F("Occupation / studies", "职业 / 学业"),data.occupation,150,v=>data.occupation=v);
                Field(F("Phone (include country code)", "电话（含国家区号）"),data.phone,50,v=>data.phone=v);
                Field(F("Emergency contact — name, relationship, phone", "紧急联系人 — 姓名、关系、电话"),data.emergency_contact,300,v=>data.emergency_contact=v,true);
                Field(F("What would you like support with?", "希望获得哪些支持？"),data.goals,2000,v=>data.goals=v,true);
                Field(F("Accessibility / communication preferences", "无障碍 / 沟通偏好"),data.accessibility,1000,v=>data.accessibility=v,true);
                var consentRow = ClientRow(content,"MarketingEmailConsent",104);
                var consentTitle = ClientText(consentRow,F("Marketing emails", "营销邮件"),13,.025f,.60f,.69f,.27f,HomeText);
                consentTitle.fontStyle = FontStyles.Bold;
                var consentDescription = ClientText(consentRow,
                    F("Product updates, helpful tips, and occasional offers. Optional; you can withdraw consent anytime.",
                      "产品更新、实用提示和不定期优惠。此项可选，您可以随时撤回同意。"),
                    10,.025f,.08f,.69f,.48f,HomeMuted);
                consentDescription.alignment = TextAlignmentOptions.TopLeft;
                consentDescription.enableWordWrapping = true;
                Button consentToggle = null;
                void RefreshConsentToggle()
                {
                    if (consentToggle == null) return;
                    consentToggle.GetComponent<Image>().color = data.marketing_email_consent ? HomePrimary : HomeChromeButton;
                    var label = consentToggle.GetComponentInChildren<TextMeshProUGUI>();
                    label.text = data.marketing_email_consent ? F("On", "已开启") : F("Off", "已关闭");
                    label.color = data.marketing_email_consent ? Color.white : HomeText;
                }
                consentToggle = ClientButton(consentRow,"",.74f,.25f,.23f,.50f,()=>
                {
                    if (saving) return;
                    data.marketing_email_consent = !data.marketing_email_consent;
                    RefreshConsentToggle();
                });
                consentToggle.gameObject.name = "MarketingEmailConsentToggle";
                ApplyHomeRoundedCorners(consentToggle.GetComponent<Image>(),10f);
                RefreshConsentToggle();
            }, error => { if (Current()) status.text = error; });
        }

        private void OpenLoginScreen()
        {
            if (BackendClient.Instance.IsLoggedIn && !BackendClient.Instance.RequiresSignIn) { ShowAccountPopover(); return; }
            OpenLoginScreen(null);
        }

        private void OpenLoginScreen(System.Action afterAuth)
        {
            OpenEntryLogin(LoginScreen.EntryMode.SignIn, afterAuth, fromWelcome: false);
        }

        private void OpenEntryLogin(LoginScreen.EntryMode entry, Action afterAuth = null, bool fromWelcome = true)
        {
            if (FindObjectOfType<Sandplay.UI.LoginScreen>() != null) return;
            var go = new GameObject("LoginScreen");
            go.transform.SetParent(_canvasGo.transform, false);
            var ls = go.AddComponent<Sandplay.UI.LoginScreen>();
            ls.Entry = entry;
            ls.PhonePage = fromWelcome && IsPhoneHomeLayout();
            ls.OnAuthChanged += UpdateAccountButton;
            if (afterAuth != null)
            {
                int owner = BackendClient.Instance.UserId;
                string region = AccountRegion.Current;
                ls.OnAuthChanged += () =>
                {
                    if (owner == 0 || (owner == BackendClient.Instance.UserId && region == AccountRegion.Current))
                        afterAuth();
                };
            }
            ls.Initialize();
        }

        /// <summary>
        /// Host Online: requires login; free users get 3 lifetime hosts; VIP unlimited.
        /// </summary>
        private void TryStartHostOnline()
        {
            var client = BackendClient.Instance;
            if (client == null || !client.IsLoggedIn || client.RequiresSignIn)
            {
                OpenLoginScreen(TryStartHostOnline);
                return;
            }
            StartPersonalHosting();
        }

        private void StartPersonalHosting()
        {
            var client = BackendClient.Instance;
            client.ActiveHostingOrganizationId = "";
            int userId = client.UserId;
            long epoch = LocalAccountStorage.Epoch;
            bool Current() => this != null && client != null && client.IsLoggedIn &&
                client.UserId == userId && LocalAccountStorage.Epoch == epoch;
            var loading = BeginUiOperation(F("Preparing session…", "正在准备会话…"));
            client.ConsumeFreeFeature(
                BackendClient.FeatureHostSession,
                _ => { if (CompleteUiOperation(loading) && Current()) ShowHostPanel(); },
                () => { if (CompleteUiOperation(loading) && Current()) ShowLockedFeatureDialog(Localization.Get("sub.free_host_limit"), "entry.host_limit_title"); },
                error => { if (CompleteUiOperation(loading) && Current()) ShowLockedFeatureDialog(F("The session service could not be reached. Please try again.","无法连接会话服务，请重试。"), "entry.host_unavailable_title", offerUpgrade: false); }
            );
        }

        private void UpdateAccountButton()
        {
            UpdateHomeUserChrome();
            RefreshClientNavigationVisibility();
            PromptManagedPasswordChange();
        }

        private static List<SessionListEntry> PersonalWorkspaceBoards()
        {
            return SessionManager.Instance?.GetSavedSessions()
                ?.Where(entry => entry != null &&
                    string.IsNullOrWhiteSpace(entry.ClientId) &&
                    string.IsNullOrWhiteSpace(entry.OrganizationClientId))
                .ToList();
        }

        private void RefreshBoardList()
        {
            if (_boardListContent == null) return;

            while (_boardListContent.transform.childCount > 0)
                DestroyImmediate(_boardListContent.transform.GetChild(0).gameObject);

            // Home is a personal workspace shortcut. Client-linked boards belong in
            // Clients > Board history, where the client context is explicit and the
            // user is less likely to open or edit a clinical record accidentally.
            var sessions = PersonalWorkspaceBoards();
            RenderTherapistRecentBoards();
            if (_savedBoardsLabel != null)
                _savedBoardsLabel.text = Localization.Get("menu.continue_playing");

            var contentRT = _boardListContent.GetComponent<RectTransform>();
            if (sessions == null || sessions.Count == 0)
            {
                contentRT.anchorMin = new Vector2(0f, 0f);
                contentRT.anchorMax = new Vector2(1f, 1f);
                contentRT.sizeDelta = Vector2.zero;
                // A new account should have a useful first action here, rather than an
                // otherwise empty strip beneath the dashboard actions.
                var emptyGo = new GameObject("FirstBoardEmptyState");
                emptyGo.transform.SetParent(_boardListContent.transform, false);
                var emptyImg = emptyGo.AddComponent<Image>();
                emptyImg.color = HomeCard;
                ApplyHomeRoundedCorners(emptyImg, 14f);
                var emptyOutline = emptyGo.AddComponent<Outline>();
                emptyOutline.effectColor = HomeCardBorder;
                emptyOutline.effectDistance = new Vector2(1f, -1f);
                var emptyRT = emptyGo.GetComponent<RectTransform>();
                emptyRT.anchorMin = new Vector2(.01f, 0.06f);
                emptyRT.anchorMax = new Vector2(.99f, 0.94f);
                emptyRT.pivot = new Vector2(0f, 0.5f);
                emptyRT.offsetMin = new Vector2(4f, 0f);
                emptyRT.offsetMax = new Vector2(-4f, 0f);

                var iconPlate = new GameObject("IconPlate");
                iconPlate.transform.SetParent(emptyGo.transform, false);
                var iconPlateImg = iconPlate.AddComponent<Image>();
                iconPlateImg.color = new Color(HomePrimary.r, HomePrimary.g, HomePrimary.b, HomeIsLight ? .10f : .20f);
                iconPlateImg.raycastTarget = false;
                ApplyHomeRoundedCorners(iconPlateImg, 12f);
                var iconPlateRT = iconPlate.GetComponent<RectTransform>();
                iconPlateRT.anchorMin = new Vector2(.045f, .5f);
                iconPlateRT.anchorMax = new Vector2(.045f, .5f);
                iconPlateRT.pivot = new Vector2(0f, .5f);
                iconPlateRT.sizeDelta = new Vector2(64f, 64f);
                AddHomeIconGraphic(iconPlate.transform, "new_board",
                    new Vector2(.22f, .22f), new Vector2(.78f, .78f), HomePrimary);

                var titleGo = new GameObject("Title");
                titleGo.transform.SetParent(emptyGo.transform, false);
                var titleTxt = titleGo.AddComponent<TextMeshProUGUI>();
                titleTxt.text = Localization.Get("menu.empty_title");
                titleTxt.fontSize = 20;
                titleTxt.enableAutoSizing = true;
                titleTxt.fontSizeMin = 12;
                titleTxt.fontSizeMax = 20;
                titleTxt.enableWordWrapping = true;
                titleTxt.fontStyle = FontStyles.Bold;
                titleTxt.alignment = TextAlignmentOptions.MidlineLeft;
                titleTxt.color = HomeText;
                titleTxt.font = GetUIFont();
                titleTxt.raycastTarget = false;
                var titleRT = titleGo.GetComponent<RectTransform>();
                titleRT.anchorMin = new Vector2(.15f, .53f);
                titleRT.anchorMax = new Vector2(.61f, .84f);
                titleRT.offsetMin = Vector2.zero;
                titleRT.offsetMax = Vector2.zero;

                var emptyTxtGo = new GameObject("Message");
                emptyTxtGo.transform.SetParent(emptyGo.transform, false);
                var emptyTxt = emptyTxtGo.AddComponent<TextMeshProUGUI>();
                emptyTxt.text = Localization.Get("menu.empty");
                emptyTxt.fontSize = 11;
                emptyTxt.enableAutoSizing = true;
                emptyTxt.fontSizeMin = 8;
                emptyTxt.fontSizeMax = 11;
                emptyTxt.enableWordWrapping = true;
                emptyTxt.alignment = TextAlignmentOptions.TopLeft;
                emptyTxt.color = HomeMuted;
                emptyTxt.font = GetUIFont();
                emptyTxt.raycastTarget = false;
                var messageRT = emptyTxtGo.GetComponent<RectTransform>();
                messageRT.anchorMin = new Vector2(.15f, .22f);
                messageRT.anchorMax = new Vector2(.61f, .53f);
                messageRT.offsetMin = Vector2.zero;
                messageRT.offsetMax = Vector2.zero;

                var createBtn = CreateMenuButton(emptyGo.transform, "Btn_CreateFirstBoard",
                    Localization.Get("menu.empty_action"),
                    new Vector2(.65f, .53f), new Vector2(.95f, .84f), HomePrimary);
                var createLabel = createBtn.GetComponentInChildren<TextMeshProUGUI>();
                if (createLabel != null)
                {
                    createLabel.fontSize = 12;
                    createLabel.enableAutoSizing = true;
                    createLabel.fontSizeMin = 9;
                    createLabel.fontSizeMax = 12;
                }
                createBtn.onClick.AddListener(() => ShowNewBoardDialog("Board " + DateTime.Now.ToString("MMM dd HH:mm")));

                var joinBtn = CreateMenuButton(emptyGo.transform, "Btn_JoinFirstSession",
                    Localization.Get("menu.empty_join"),
                    new Vector2(.65f, .16f), new Vector2(.95f, .47f), new Color(0f, 0f, 0f, 0f));
                var joinLabel = joinBtn.GetComponentInChildren<TextMeshProUGUI>();
                if (joinLabel != null)
                {
                    joinLabel.fontSize = 12;
                    joinLabel.enableAutoSizing = true;
                    joinLabel.fontSizeMin = 9;
                    joinLabel.fontSizeMax = 12;
                    joinLabel.color = HomePrimary;
                }
                var joinOutline = joinBtn.gameObject.AddComponent<Outline>();
                joinOutline.effectColor = HomeCardBorder;
                joinOutline.effectDistance = new Vector2(1f, -1f);
                joinBtn.onClick.AddListener(ShowJoinPanel);

                RefreshMyBoardsList();
                return;
            }

            contentRT.anchorMin = new Vector2(0f, 0f);
            contentRT.anchorMax = new Vector2(0f, 1f);

            sessions.Sort((a, b) => string.Compare(b.ModifiedAt, a.ModifiedAt, StringComparison.Ordinal));
            CloseBoardOverflowMenu();

            const float cardWidth = 238f;
            const float spacing = 12f;
            float xPos = 4f;
            var clientNames = BoardClientNames();

            foreach (var entry in sessions)
            {
                var card = new GameObject($"Board_{entry.SessionName}");
                card.transform.SetParent(_boardListContent.transform, false);
                var cardImg = card.AddComponent<Image>();
                cardImg.color = HomeCard;
                ApplyRoundedCorners(cardImg);
                var cardRT = card.GetComponent<RectTransform>();
                // The responsive row layout keeps the entire card square.
                cardRT.anchorMin = cardRT.anchorMax = new Vector2(0f, 0.5f);
                cardRT.pivot = new Vector2(0f, 0.5f);
                cardRT.anchoredPosition = new Vector2(xPos, 0f);
                cardRT.sizeDelta = new Vector2(cardWidth, cardWidth);

                string loadName = entry.SessionName;
                string renameName = entry.SessionName;
                string reportsName = entry.SessionName;
                string delName = entry.SessionName;

                var openHit = card.AddComponent<Button>();
                openHit.targetGraphic = cardImg;
                openHit.onClick.AddListener(() =>
                {
                    CloseBoardOverflowMenu();
                    EnterSandbox(loadName, isNew: false);
                });

                // Crop the preview without distorting the saved image.
                var thumbArea = new GameObject("ThumbArea");
                thumbArea.transform.SetParent(card.transform, false);
                var thumbAreaRT = thumbArea.AddComponent<RectTransform>();
                thumbAreaRT.anchorMin = new Vector2(0.035f, 0.30f);
                thumbAreaRT.anchorMax = new Vector2(0.965f, 0.95f);
                thumbAreaRT.offsetMin = Vector2.zero;
                thumbAreaRT.offsetMax = Vector2.zero;
                thumbArea.AddComponent<RectMask2D>();

                var thumbGo = new GameObject("Thumb");
                thumbGo.transform.SetParent(thumbArea.transform, false);
                var thumbImg = thumbGo.AddComponent<Image>();
                thumbImg.preserveAspect = false;
                thumbImg.raycastTarget = false;
                var sprite = ScreenshotManager.LoadThumbnail(entry.SessionName);
                if (sprite != null)
                    thumbImg.sprite = sprite;
                else
                    thumbImg.color = new Color(0.20f, 0.24f, 0.30f, 1f);
                ApplyRoundedCorners(thumbImg);
                var thumbRT = thumbGo.GetComponent<RectTransform>();
                thumbRT.anchorMin = Vector2.zero;
                thumbRT.anchorMax = Vector2.one;
                thumbRT.offsetMin = thumbRT.offsetMax = Vector2.zero;
                if (sprite != null)
                {
                    var crop = thumbGo.AddComponent<AspectRatioFitter>();
                    crop.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                    crop.aspectRatio = sprite.rect.width / sprite.rect.height;
                }

                AddBoardClientLabel(thumbArea.transform, entry, clientNames, true);

                var more = ClientRect(card.transform, "Btn_More", 1, 1, 0, 0);
                float hitSize = IsPhoneHomeLayout() ? 44 : 36;
                more.pivot = Vector2.one;
                more.anchoredPosition = new Vector2(-4, -4);
                more.sizeDelta = new Vector2(hitSize, hitSize);
                AddRecentBoardMore(more, () => ToggleBoardOverflowMenu(card.transform, renameName, reportsName, delName));

                var nameGo = new GameObject("Name");
                nameGo.transform.SetParent(card.transform, false);
                var nameTxt = nameGo.AddComponent<TextMeshProUGUI>();
                nameTxt.text = entry.SessionName;
                nameTxt.fontSize = 13;
                nameTxt.fontStyle = FontStyles.Bold;
                nameTxt.color = HomeText;
                nameTxt.alignment = TextAlignmentOptions.BottomLeft;
                nameTxt.font = GetUIFont();
                nameTxt.enableWordWrapping = false;
                nameTxt.overflowMode = TextOverflowModes.Ellipsis;
                nameTxt.raycastTarget = false;
                var nameRT = nameGo.GetComponent<RectTransform>();
                nameRT.anchorMin = new Vector2(0.07f, 0.13f);
                nameRT.anchorMax = new Vector2(0.93f, 0.25f);
                nameRT.offsetMin = Vector2.zero;
                nameRT.offsetMax = Vector2.zero;

                string dateStr = "";
                string timeStr = "";
                if (DateTime.TryParse(entry.ModifiedAt, out var dt))
                {
                    var local = dt.ToLocalTime();
                    dateStr = local.ToString("d", Localization.Culture);
                    timeStr = local.ToString("t", Localization.Culture);
                }
                var dateGo = new GameObject("Date");
                dateGo.transform.SetParent(card.transform, false);
                var dateTxt = dateGo.AddComponent<TextMeshProUGUI>();
                dateTxt.text = string.IsNullOrEmpty(timeStr) ? dateStr : $"{dateStr}   {timeStr}";
                dateTxt.fontSize = 10;
                dateTxt.color = HomeMuted;
                dateTxt.alignment = TextAlignmentOptions.TopLeft;
                dateTxt.font = GetUIFont();
                dateTxt.raycastTarget = false;
                var dateRT = dateGo.GetComponent<RectTransform>();
                dateRT.anchorMin = new Vector2(0.07f, 0.02f);
                dateRT.anchorMax = new Vector2(0.93f, 0.13f);
                dateRT.offsetMin = Vector2.zero;
                dateRT.offsetMax = Vector2.zero;

                xPos += cardWidth + spacing;
            }

            contentRT.sizeDelta = new Vector2(xPos + 8f, 0f);
            if (_boardListScroll != null)
                _boardListScroll.horizontalNormalizedPosition = 0f;

            RefreshMyBoardsList();
        }

        private void RefreshMyBoardsList() => RenderMyBoardsList(false);

        private void RenderMyBoardsList(bool append)
        {
            if (_myBoardsListContent == null) return;
            CloseBoardOverflowMenu();
            var contentRT = (RectTransform)_myBoardsListContent.transform;
            bool mobile = _myBoardsGestures?.IsMobile == true;
            int rendered = append ? contentRT.childCount : 0;
            if (!append)
            {
                ClearClientChildren(contentRT);
                ClearClientChildren(_workspaceBoardPreview);
                var scroll = contentRT.parent.GetComponent<ScrollRect>();
                scroll.StopMovement();
            }
            var sessions = append ? null : SessionManager.Instance?.GetSavedSessions();
            int count = sessions?.Count ?? 0;

            if (_myBoardsTitleTxt != null)
                _myBoardsTitleTxt.text = Localization.Get("menu.nav_boards");
            if (_myBoardsCountTxt != null && !append)
                _myBoardsCountTxt.text = string.Format(Localization.Get("menu.my_boards_sub"), count);

            string query = (_myBoardsQuery ?? "").Trim();
            var visible = append ? _phoneBoards : FilterMyBoards(sessions, query);
            if (visible == null) return;
            if (!append) _phoneBoards = mobile ? visible : null;

            int pageCount = Mathf.Max(1, Mathf.CeilToInt(visible.Count / (float)MyBoardsPageSize));
            _myBoardsPageIndex = Mathf.Clamp(_myBoardsPageIndex, 0, pageCount - 1);
            int firstIndex = mobile ? 0 : _myBoardsPageIndex * MyBoardsPageSize;
            const float rowHeight = 96;
            float viewportHeight = ((RectTransform)contentRT.parent).rect.height;
            int batchSize = mobile ? Mathf.Max(MyBoardsPageSize, Mathf.CeilToInt(viewportHeight / rowHeight) + 1) : MyBoardsPageSize;
            int lastExclusive = Mathf.Min(firstIndex + rendered + batchSize, visible.Count);
            if (_myBoardsGestures != null) _myBoardsGestures.HasMore = mobile && lastExclusive < visible.Count;

            StyleMyBoardsFilters();
            if (_myBoardsRangeTxt != null)
            {
                _myBoardsRangeTxt.text = visible.Count == 0
                    ? Localization.Get("menu.range_empty")
                    : string.Format(Localization.Get("menu.range"), firstIndex + 1, lastExclusive, visible.Count);
            }
            if (_myBoardsPageTxt != null) _myBoardsPageTxt.text = (_myBoardsPageIndex + 1).ToString();
            SetMyBoardsPagerState(_myBoardsPrevBtn, _myBoardsPageIndex > 0);
            SetMyBoardsPagerState(_myBoardsNextBtn, _myBoardsPageIndex + 1 < pageCount);

            bool hasRows = visible.Count > 0;
            _myBoardsPage.GetComponent<BoardsPageLayout>().SetHasPreview(hasRows);
            if (!append)
            {
                var footer = (RectTransform)_myBoardsRangeTxt.transform.parent;
                footer.gameObject.SetActive(hasRows);
                ((RectTransform)contentRT.parent).offsetMin = new Vector2(0, hasRows ? footer.rect.height : 0);
                float anchorY = hasRows ? 1f : .5f;
                contentRT.anchorMin = new Vector2(0, anchorY);
                contentRT.anchorMax = new Vector2(1, anchorY);
                contentRT.pivot = new Vector2(.5f, anchorY);
                contentRT.anchoredPosition = Vector2.zero;
            }
            if (!hasRows)
            {
                _workspaceBoardSelection = null;
                bool filtered = count > 0 && (query.Length > 0 || _myBoardsClientOnly);
                float height = filtered ? 178 : 144;
                contentRT.sizeDelta = new Vector2(0, height);
                var empty = ClientRect(contentRT, "EmptyBoardsState", .02f, 0, .96f, 1);
                var icon = ClientRect(empty, "EmptyTray", .5f, 1, 0, 0);
                WorkspaceLayout.Top(icon, .5f, .5f, 8, 36, -18, -18);
                AddHomeIconGraphic(icon, "boards", Vector2.zero, Vector2.one, HomeMuted);
                var title = ClientText(empty, Localization.Get(filtered ? "menu.no_results_title" : "menu.empty_title"),
                    20, 0, 0, 1, 0, EntryInk);
                WorkspaceLayout.Top(title.transform, 0, 1, 52, 30, 8, 8);
                title.alignment = TextAlignmentOptions.Center;
                title.fontStyle = FontStyles.Bold;
                if (filtered)
                {
                    var body = ClientText(empty, Localization.Get("menu.no_results"), 15, 0, 0, 1, 0, HomeMuted);
                    WorkspaceLayout.Top(body.transform, 0, 1, 84, 30, 8, 8);
                    body.alignment = TextAlignmentOptions.Center;
                }
                var action = ClientButton(empty, filtered ? "menu.clear_filters" : "menu.empty_action",
                    .5f, 0, 0, 0, filtered ? (Action)ClearMyBoardsFilters : OpenEntryNewBoard, true);
                StyleWorkspaceAction(action, true);
                var buttonRect = (RectTransform)action.transform;
                buttonRect.anchoredPosition = new Vector2(0, 30);
                buttonRect.sizeDelta = new Vector2(0, 44);
                var label = action.GetComponentInChildren<TMP_Text>();
                label.fontSize = label.fontSizeMax = 15;
                var layout = action.gameObject.AddComponent<HorizontalLayoutGroup>();
                layout.padding = new RectOffset(18, 18, 0, 0);
                layout.childControlWidth = layout.childControlHeight = true;
                layout.childAlignment = TextAnchor.MiddleCenter;
                action.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
                return;
            }

            var entries = visible.GetRange(firstIndex, lastExclusive - firstIndex);
            if (!entries.Exists(entry => entry.SessionName == _workspaceBoardSelection))
                _workspaceBoardSelection = entries[0].SessionName;
            var clients = BoardClientRecords();
            for (int index = rendered; index < entries.Count; index++)
            {
                var entry = entries[index];
                string name = entry.SessionName;
                clients.TryGetValue(entry.ClientId ?? "", out var client);
                string date = DateTimeOffset.TryParse(entry.ModifiedAt, out var modified)
                    ? modified.ToLocalTime().ToString("g", Localization.Culture) : "";
                var row = ClientRect(contentRT, "BoardTableRow_" + name, 0, 1, 1, 0);
                WorkspaceLayout.Top(row, 0, 1, index * rowHeight, rowHeight, 6, 10);
                var surface = row.gameObject.AddComponent<Image>();
                surface.color = UseWorkspaceBoardPage && name == _workspaceBoardSelection ? WorkspaceSelection : HomeCard;
                AddListDivider(row);
                var sprite = LoadWorkspaceThumbnail(row, name);
                var thumbnail = ClientRect(row, "Thumb", 0, 0, 0, 0);
                WorkspaceLayout.Top(thumbnail, 0, 0, 10, 76, 10, -106);
                RenderWorkspaceThumbnail(thumbnail, sprite);
                var heading = ClientText(row, name, 20, 0, 0, 0, 0, EntryInk);
                heading.fontStyle = FontStyles.Bold;
                heading.enableWordWrapping = false;
                WorkspaceLayout.Top(heading.transform, 0, 1, 8, 31, 120, 109);
                var visitor = ClientRect(row, "BoardClient", 0, 0, 0, 0);
                WorkspaceLayout.Top(visitor, 0, 1, 40, 23, 120, 109);
                RenderWorkspaceBoardClient(visitor, entry.ClientId, client, 15);
                var updated = ClientText(row, date, 14, 0, 0, 0, 0, HomeMuted);
                WorkspaceLayout.Top(updated.transform, 0, 1, 63, 23, 120, 109);
                var reports = ClientButton(row, "board.reports", 0, 0, 0, 0, () => OpenBoardReportList(name));
                StyleWorkspaceAction(reports);
                WorkspaceLayout.Top(reports.transform, 1, 1, 24, 46, -138, 62);
                var more = ClientButton(row, "", 0, 0, 0, 0, () => ToggleBoardOverflowMenu(row, name, name, name));
                more.name = "Btn_More";
                StyleWorkspaceAction(more);
                WorkspaceLayout.Top(more.transform, 1, 1, 24, 46, -54, 8);
                AddHomeIconGraphic(more.transform, "more", new Vector2(.2f, .2f), new Vector2(.8f, .8f), EntryInk);
                WorkspaceLayout.Track(row, size =>
                {
                    bool narrow = size.x < 480;
                    reports.gameObject.SetActive(!narrow);
                    int right = narrow ? 64 : 148;
                    WorkspaceLayout.Top(heading.transform, 0, 1, 8, 31, 120, right);
                    WorkspaceLayout.Top(visitor, 0, 1, 40, 23, 120, right);
                    WorkspaceLayout.Top(updated.transform, 0, 1, 63, 23, 120, right);
                });

                var open = row.gameObject.AddComponent<Button>();
                open.targetGraphic = surface;
                open.onClick.AddListener(() =>
                {
                    if (!UseWorkspaceBoardPage) { EnterSandbox(name, false); return; }
                    _workspaceBoardSelection = name;
                    foreach (Transform sibling in contentRT)
                        sibling.GetComponent<Image>().color = sibling == row ? WorkspaceSelection : WorkspaceCard;
                    BuildWorkspaceBoardPreview(_workspaceBoardPreview, entry, sprite, client, date, false);
                    if (!_workspaceBoardPreview.gameObject.activeInHierarchy)
                    {
                        var detail = WorkspaceDialog(name, 650, 635, fullPage: true);
                        BuildWorkspaceBoardPreview(detail, entry, LoadWorkspaceThumbnail(detail, name), client, date, true);
                    }
                });
                if (name == _workspaceBoardSelection)
                    BuildWorkspaceBoardPreview(_workspaceBoardPreview, entry, sprite, client, date, false);
            }
            contentRT.sizeDelta = new Vector2(0, rowHeight * entries.Count);
        }

        private List<SessionListEntry> FilterMyBoards(List<SessionListEntry> sessions, string query)
        {
            var visible = new List<SessionListEntry>();
            if (sessions != null)
            {
                foreach (var entry in sessions)
                {
                    if (_myBoardsClientOnly && string.IsNullOrWhiteSpace(entry.ClientId)) continue;
                    if (query.Length > 0 && entry.SessionName.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                    visible.Add(entry);
                }
            }

            int sortMode = _myBoardsSortDropdown != null ? _myBoardsSortDropdown.value : 0;
            if (sortMode == 1)
                visible.Sort((a,b) => string.Compare(a.SessionName,b.SessionName,StringComparison.CurrentCultureIgnoreCase));
            else if (sortMode == 2)
                visible.Sort((a,b) => string.Compare(a.ModifiedAt,b.ModifiedAt,StringComparison.Ordinal));
            else
                visible.Sort((a,b) => string.Compare(b.ModifiedAt,a.ModifiedAt,StringComparison.Ordinal));
            return visible;
        }

        private Sprite LoadWorkspaceThumbnail(Transform owner, string board)
        {
            var sprite = ScreenshotManager.LoadThumbnail(board);
            if (sprite != null)
            {
                var texture = sprite.texture;
                var lifetime = owner.gameObject.AddComponent<FriendViewLifetime>();
                lifetime.Released = () =>
                {
                    if (Application.isPlaying) { Destroy(sprite); Destroy(texture); }
                    else { DestroyImmediate(sprite); DestroyImmediate(texture); }
                };
            }
            return sprite;
        }

        private void RenderWorkspaceThumbnail(RectTransform rect, Sprite sprite)
        {
            var fill = rect.gameObject.AddComponent<Image>();
            fill.color = HomeIsLight ? new Color32(235, 225, 208, 255) : HomeChromeButton;
            fill.raycastTarget = false;
            ApplyHomeRoundedCorners(fill, 10);
            if (sprite == null)
            {
                var tray = ClientRect(rect, "TrayPlaceholder", .28f, .23f, .44f, .54f);
                tray.gameObject.AddComponent<TopViewTrayPreview>().raycastTarget = false;
                return;
            }
            var image = ClientRect(rect, "Image", 0, 0, 1, 1).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
        }

        private void BuildWorkspaceBoardPreview(Transform panel, SessionListEntry entry, Sprite sprite,
            ClientRecord client, string date, bool dialog)
        {
            if (!dialog) ClearClientChildren(panel);
            string name = entry.SessionName;
            if (dialog && !PhoneFullPage)
            {
                var title = panel.GetComponentInChildren<TMP_Text>();
                WorkspaceLayout.Top(title.transform, 0, 1, 16, 46, 65, 16);
                var back = panel.Find("Close").GetComponent<Button>();
                WorkspaceLayout.Top(back.transform, 0, 0, 17, 44, 12, -56);
                RecordSearchGlyph.StyleBackButton(back, EntryInk);
            }
            else if (!dialog)
            {
                var heading = ClientText(panel, name, 24, .05f, .36f, .90f, .085f, EntryInk);
                heading.fontStyle = FontStyles.Bold;
                heading.enableWordWrapping = false;
            }
            RenderWorkspaceThumbnail(ClientRect(panel, "BoardImage", .05f, .46f, .90f, dialog ? .44f : .50f), sprite);
            var visitor = ClientRect(panel, "BoardClient", .05f, dialog ? .35f : .30f, .90f, .06f);
            RenderWorkspaceBoardClient(visitor, entry.ClientId, client, 16, showClientLabel: true);
            string updated = string.IsNullOrEmpty(date) ? "" : Localization.Get("menu.sort_updated") + "  ·  " + date;
            ClientText(panel, updated, 14, .05f, dialog ? .29f : .245f, .90f, .05f, HomeMuted);
            var reports = ClientButton(panel, "board.reports", .05f, .14f, dialog ? .74f : .90f, .085f, () =>
            {
                if (dialog) CloseClientDialog();
                OpenBoardReportList(name);
            });
            StyleWorkspaceAction(reports);
            if (dialog)
            {
                var more = ClientButton(panel, "", .81f, .14f, .14f, .085f, () => ShowBoardOverflowMenu(panel, name, name, name, boardDetail: true));
                more.name = "Btn_More";
                StyleWorkspaceAction(more);
                AddHomeIconGraphic(more.transform, "more", new Vector2(.2f, .2f), new Vector2(.8f, .8f), EntryInk);
            }
            var open = ClientButton(panel, F("Open board", "打开沙盘"), .05f, .035f, .90f, .085f, () =>
            {
                if (dialog) CloseClientDialog();
                EnterSandbox(name, false);
            }, true);
            StyleWorkspaceAction(open, true);
        }

        private void OpenBoardReportList(string board)
        {
            if (!UseWorkspaceBoardPage) { ShowReportsPanel(board); return; }
            var manager = SessionManager.Instance;
            var data = manager?.LoadSessionData(board);
            if (data == null) { ShowClientMessage("report.no_board"); return; }

            var panel = WorkspaceDialog(F("Board reports", "沙盘报告"), 820, 660, fullPage: true);
            var dialog = _clientDialog;
            WorkspaceLayout.Top(panel.GetComponentInChildren<TMP_Text>().transform, 0, 1, 12, 45, 18, 64);
            var preview = ClientRect(panel, "ReportBoardThumbnail", 0, 0, 1, 1);
            WorkspaceLayout.Top(preview, 0, 0, 66, 72, 18, -90);
            RenderWorkspaceThumbnail(preview, LoadWorkspaceThumbnail(preview, board));
            var name = ClientText(panel, board, 22, 0, 0, 1, 1, EntryInk);
            name.fontStyle = FontStyles.Bold;
            name.enableWordWrapping = false;
            WorkspaceLayout.Top(name.transform, 0, 1, 73, 34, 102, 18);
            string clientName = string.IsNullOrWhiteSpace(data.OrganizationClientId) ? "-" : Localization.Get("board.client_linked");
            if (!string.IsNullOrWhiteSpace(data.ClientId))
            {
                BoardClientRecords().TryGetValue(data.ClientId, out var client);
                clientName = BoardWorkspaceClientName(data.ClientId, client);
            }
            var clientLabel = ClientText(panel, Localization.Get("board.client_label", clientName), 15, 0, 0, 1, 1, HomeMuted);
            WorkspaceLayout.Top(clientLabel.transform, 0, 1, 110, 24, 102, 18);
            var list = ClientScroll(panel, "BoardReports", 0, 0, 1, 1);
            WorkspaceLayout.Body(list.parent, 0, 1, 150, 89, 18, 18);
            list.parent.GetComponent<Image>().color = Color.clear;
            var status = ClientText(panel, "", 14, 0, 0, 1, 1, HomeMuted);
            WorkspaceLayout.Bottom(status.transform, 0, 1, 60, 25, 18, 18);
            var create = WorkspaceAction(panel, F("Create report", "新建报告"), null, true);
            WorkspaceLayout.Bottom(create.transform, 0, 1, 12, 44, 18, 18);
            create.onClick.AddListener(() => WithLocalCreation(() =>
            {
                if (dialog == null || _clientDialog != dialog) return;
                try
                {
                    var draft = manager.CreateBoardReportDraft(board);
                    MoveUnassignedReportDraft(board, draft);
                    OpenBoardReportForWriting(board, draft.ReportId, status);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[Reports] Could not create a board draft: " + ex.GetType().Name);
                    status.text = Localization.Get("clients.storage_error");
                }
            }));
            var reports = data.Reports?.Where(report => report != null && !report.Archived)
                .OrderByDescending(report => report.CreatedAt, StringComparer.Ordinal);
            if (reports != null)
            {
                foreach (var report in reports)
                {
                    var label = report.Source == "ai" ? F("AI reflection", "AI 反思") : string.IsNullOrWhiteSpace(report.ResultText)
                        ? F("Draft report", "报告草稿") : F("Report", "报告");
                    string date = DateTimeOffset.TryParse(report.CreatedAt, out var created)
                        ? created.ToLocalTime().ToString("g", Localization.Culture) : report.CreatedAt;
                    AddBoardReportRow(list, board, report, status, label, date ?? "");
                }
            }
            if (list.childCount == 0)
                ClientText(ClientRow(list, "NoBoardReports", 80), Localization.Get("reports.empty"),
                    16, .05f, .05f, .90f, .90f, HomeMuted);
        }

        private void ConfirmWorkspaceBoardDelete(string board)
        {
            var box = WorkspaceDialog(F("Delete sandtray?", "删除沙盘？"), 370, 188, false, centerOnPhone: true);
            var dialog = _clientDialog;
            var message = ClientText(box, board, 17, .06f, .37f, .88f, .35f, EntryInk);
            var cancel = ClientButton(box, "dialog.cancel", .06f, .08f, .41f, .19f, CloseClientDialog);
            Button confirm = null;
            confirm = ClientButton(box, "board.delete", .53f, .08f, .41f, .19f, () =>
            {
                confirm.interactable = cancel.interactable = false;
                DeleteWorkspaceBoard(board, false,
                    () => { if (dialog != null && dialog == _clientDialog) CloseClientDialog(); },
                    error =>
                    {
                        if (dialog == null || dialog != _clientDialog) return;
                        message.text = error;
                        confirm.interactable = cancel.interactable = true;
                    });
            }, true);
            StyleWorkspaceAction(cancel);
            StyleWorkspaceAction(confirm, true);
            confirm.GetComponent<Image>().color = WorkspaceDanger;
            WorkspaceLayout.Top(message.transform, 0, 1, 51, 63, 17, 17);
            WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 16, 46, 17, 5);
            WorkspaceLayout.Bottom(confirm.transform, .5f, 1, 16, 46, 5, 17);
        }

        private void DeleteWorkspaceBoard(string board, bool refreshClient, Action completed = null, Action<string> failed = null)
        {
            int epoch = LocalAccountStorage.Epoch;
            var manager = SessionManager.Instance;
            if (manager == null) { failed?.Invoke(Localization.Get("report.no_board")); return; }
            manager.DeleteSessionAsync(board, () =>
            {
                if (this == null || epoch != LocalAccountStorage.Epoch) return;
                _localReportWorkCountsKnown = false;
                completed?.Invoke();
                RefreshBoardList();
                if (refreshClient && _clientsPage != null) RefreshClientsPage();
            }, error =>
            {
                if (this == null || epoch != LocalAccountStorage.Epoch) return;
                if (failed != null) failed(error);
                else Debug.LogWarning("[Records] " + error);
            });
        }

        private void StyleMyBoardsFilters()
        {
            StyleWorkspaceFilterChip(_myBoardsAllFilterBtn, !_myBoardsClientOnly);
            StyleWorkspaceFilterChip(_myBoardsClientFilterBtn, _myBoardsClientOnly);
        }

        private void ClearMyBoardsFilters()
        {
            _myBoardsQuery = "";
            _myBoardsClientOnly = false;
            _myBoardsPageIndex = 0;
            if (_myBoardsSearchInput != null)
                _myBoardsSearchInput.SetTextWithoutNotify("");
            RefreshMyBoardsList();
        }

        private void SetMyBoardsPagerState(Button button, bool enabled)
        {
            if (button == null) return;
            button.interactable = enabled;
            var image = button.GetComponent<Image>();
            image.color = enabled ? HomeChromeButton : new Color(HomeChromeButton.r,HomeChromeButton.g,HomeChromeButton.b,.35f);
            var text = button.GetComponentInChildren<TextMeshProUGUI>();
            if (text != null) text.color = enabled ? HomeText : HomeMuted;
        }

        private void CloseBoardOverflowMenu()
        {
            if (_openBoardOverflowMenu == null) return;
            _openBoardOverflowMenu.SetActive(false);
            if (Application.isPlaying) Destroy(_openBoardOverflowMenu);
            else DestroyImmediate(_openBoardOverflowMenu);
            _openBoardOverflowMenu = null;
        }

        private void ToggleBoardOverflowMenu(Transform card, string renameName, string reportsName, string delName) =>
            ShowBoardOverflowMenu(card, renameName, reportsName, delName, boardDetail: false);

        private void ShowBoardOverflowMenu(Transform card, string renameName, string reportsName, string delName, bool boardDetail)
        {
            bool clientMenu = _clientDetail != null && card.IsChildOf(_clientDetail);
            bool workspaceBoard = boardDetail || UseWorkspaceBoardPage && (card.name.StartsWith("BoardTableRow_", StringComparison.Ordinal) ||
                card.name.StartsWith("RecentBoard_", StringComparison.Ordinal));
            bool tableMenu = clientMenu || !workspaceBoard && card.name.StartsWith("BoardTableRow_", StringComparison.Ordinal);
            bool canMoveToClient = BackendClient.Instance.IsLoggedIn &&
                BoardClientMoveAvailable(BackendClient.Instance.UserType);
            if (_openBoardOverflowMenu != null && _openBoardOverflowMenu.name == "OverflowMenu_" + renameName)
            {
                CloseBoardOverflowMenu();
                return;
            }
            CloseBoardOverflowMenu();

            bool phoneSheet = EntryMenuReady && CompactWorkspace;
            _openBoardOverflowMenu = new GameObject("OverflowMenu_" + renameName);
            _openBoardOverflowMenu.transform.SetParent(_safeArea.transform, false);
            _openBoardOverflowMenu.AddComponent<Image>().color = phoneSheet ? new Color(0, 0, 0, .64f) : Color.clear;
            StretchFull(_openBoardOverflowMenu);
            _openBoardOverflowMenu.AddComponent<Button>().onClick.AddListener(CloseBoardOverflowMenu);
            var menu=ClientRect(_openBoardOverflowMenu.transform,"Menu",.5f,.5f,0,0);
            StylePopupSurface(menu.gameObject.AddComponent<Image>());
            menu.gameObject.AddComponent<Button>().transition=Selectable.Transition.None;
            Canvas.ForceUpdateCanvases();
            var area=(RectTransform)_openBoardOverflowMenu.transform;
            var corners=new Vector3[4];
            var trigger=card.Find("Btn_More") as RectTransform;
            (trigger!=null?trigger:(RectTransform)card).GetWorldCorners(corners);
            var position=area.InverseTransformPoint(corners[3]);
            float height=tableMenu?(canMoveToClient?240f:190f):(canMoveToClient?300f:245f);
            int rowIndex = 0;
            if (phoneSheet)
            {
                int rowCount = 3 + (tableMenu ? 0 : 1) + (canMoveToClient ? 1 : 0);
                PlaceWorkspaceDialog(menu, 420, 115 + 48 * rowCount);
                var heading = ClientText(menu, renameName, 21, 0, 0, 1, 0, EntryInk);
                heading.fontStyle = FontStyles.Bold;
                heading.enableWordWrapping = false;
                WorkspaceLayout.Top(heading.transform, 0, 1, 16, 40, 18, 18);
                var cancel = WorkspaceAction(menu, Localization.Get("dialog.cancel"), CloseBoardOverflowMenu);
                WorkspaceLayout.Bottom(cancel.transform, 0, 1, 14, 44, 14, 14);
            }
            else
            {
                menu.pivot = Vector2.one;
                menu.sizeDelta = new Vector2(220, height);
                menu.anchoredPosition = new Vector2(Mathf.Clamp(position.x, area.rect.xMin + 228, area.rect.xMax - 8),
                    Mathf.Clamp(position.y - 5, area.rect.yMin + height + 8, area.rect.yMax - 8));
            }

            void AddItem(string key, string label, Color color, Action action, float yMin, float yMax)
            {
                var btn = CreateMenuButton(menu, key, label,
                    new Vector2(0.06f, yMin), new Vector2(0.94f, yMax), color);
                if (phoneSheet)
                {
                    StyleWorkspaceAction(btn);
                    btn.GetComponent<Image>().color = Color.clear;
                    btn.GetComponent<Outline>().enabled = false;
                    WorkspaceLayout.Top(btn.transform, 0, 1, 57 + rowIndex++ * 48, 46, 12, 12);
                }
                var lbl = btn.GetComponentInChildren<TextMeshProUGUI>();
                if (lbl != null)
                {
                    if (phoneSheet) lbl.fontSizeMax = 16;
                    else lbl.fontSize = 12;
                    lbl.fontStyle = FontStyles.Normal;
                    lbl.color = key=="Delete" ? new Color(.8f,.13f,.15f) : HomeText;
                    lbl.alignment = TextAlignmentOptions.MidlineLeft;
                    lbl.rectTransform.offsetMin = new Vector2(43,0);
                }
                var glyph=ClientRect(btn.transform,"Icon",0,.5f,0,0);
                glyph.anchoredPosition=new Vector2(20,0);glyph.sizeDelta=new Vector2(22,22);
                var artwork=glyph.gameObject.AddComponent<BoardMenuIcon>();artwork.Kind=key;
                artwork.color=key=="Delete"?new Color(.8f,.13f,.15f):HomeText;artwork.raycastTarget=false;
                var colors=btn.colors;colors.highlightedColor=new Color(.87f,.96f,.94f);colors.selectedColor=colors.highlightedColor;btn.colors=colors;
                btn.onClick.AddListener(() =>
                {
                    CloseBoardOverflowMenu();
                    if (boardDetail) CloseClientDialog();
                    action?.Invoke();
                });
            }

            Color neutralItem = HomeCard;
            AddItem("Rename", Localization.Get("board.rename"), neutralItem,
                () =>
                {
                    ShowNameDialog(Localization.Get("dialog.rename"), renameName, newName =>
                    {
                        if (!string.IsNullOrEmpty(newName) && newName != renameName)
                        {
                            if (SessionManager.Instance == null || !SessionManager.Instance.RenameSession(renameName, newName))
                            {
                                ShowClientMessage("clients.rename_error");
                                return;
                            }
                            if (_currentBoardName == renameName)
                                _currentBoardName = newName;
                            RefreshBoardList();
                            if (clientMenu && _clientsPage != null) RefreshClientsPage();
                        }
                    });
                }, tableMenu ? (canMoveToClient ? .77f : .70f) : (canMoveToClient ? .80f : .76f), .97f);

            if (!tableMenu)
                AddItem("Reports", Localization.Get("board.reports"),
                    HomeCard,
                    () => { if (workspaceBoard) OpenBoardReportList(reportsName); else ShowReportsPanel(reportsName); }, canMoveToClient ? .61f : .52f, canMoveToClient ? .78f : .73f);

            if (canMoveToClient)
                AddItem("MoveClient", Localization.Get("clients.move_title"),
                    HomeCard,
                    () => ShowMoveTableDialog(renameName), tableMenu ? .52f : .42f, tableMenu ? .74f : .59f);

            AddItem("Versions", Localization.Get("versions.title"), HomeCard,
                () => OpenBoardVersions(renameName), tableMenu ? (canMoveToClient ? .27f : .36f) : (canMoveToClient ? .23f : .27f),
                tableMenu ? (canMoveToClient ? .49f : .63f) : (canMoveToClient ? .40f : .48f));

            AddItem("Delete", Localization.Get("board.delete"),
                HomeCard,
                () =>
                {
                    if (workspaceBoard) ConfirmWorkspaceBoardDelete(delName);
                    else DeleteWorkspaceBoard(delName, clientMenu);
                }, .03f, tableMenu ? (canMoveToClient ? .24f : .30f) : (canMoveToClient ? .21f : .22f));

            var divider=ClientRect(menu,"Divider",.06f,
                tableMenu ? (canMoveToClient ? .255f : .315f) : (canMoveToClient ? .22f : .235f),.88f,.005f);
            divider.gameObject.AddComponent<Image>().color=HomeCardBorder;
            divider.gameObject.SetActive(!phoneSheet);
            if (tableMenu)
            {
                foreach (var text in _openBoardOverflowMenu.GetComponentsInChildren<TextMeshProUGUI>(true))
                    text.color = text.transform.parent.name == "Delete" ? new Color(.86f,.10f,.14f) : HomeText;
            }
        }

        private static bool BoardClientMoveAvailable(string userType) => userType == "psychologist";

        private void ShowNameDialog(string title, string defaultName, Action<string> onConfirm)
        {
            if (_nameDialogPanel != null) RemoveEntryView((RectTransform)_nameDialogPanel.transform);
            var overlay = ClientRect(_safeArea.transform, "NameDialog", 0, 0, 1, 1);
            _nameDialogPanel = overlay.gameObject;
            var background = overlay.gameObject.AddComponent<Image>();
            background.color = new Color(0, 0, 0, HomeIsLight ? .42f : .68f);
            DialogBackdrop.Apply(background);
            var card = ClientRect(overlay, "DialogBox", 0, 0, 1, 1);
            StylePopupSurface(card.gameObject.AddComponent<Image>());
            var heading = ClientText(card, title, 21, 0, 0, 1, 0, EntryInk);
            heading.fontStyle = FontStyles.Bold;
            var input = ClientInput(card, defaultName, "", 0, 0, 1, 0, 40);
            input.name = "InputBg";
            StyleReportInput(input);

            void Close()
            {
                if (overlay == null || _nameDialogPanel != overlay.gameObject) return;
                _nameDialogPanel = null;
                RemoveEntryView(overlay);
            }
            void Save()
            {
                if (overlay == null || _nameDialogPanel != overlay.gameObject || string.IsNullOrWhiteSpace(input.text)) return;
                string value = input.text.Trim();
                Close();
                onConfirm?.Invoke(value);
            }
            overlay.gameObject.AddComponent<KeyboardFocusScope>().Configure(true, Close);
            var cancel = WorkspaceAction(card, Localization.Get("dialog.cancel"), Close);
            cancel.name = "Btn_Cancel";
            var confirm = WorkspaceAction(card, Localization.Get("dialog.ok"), Save, true);
            confirm.name = "Btn_OK";
            confirm.interactable = !string.IsNullOrWhiteSpace(input.text);
            input.onValueChanged.AddListener(value => confirm.interactable = !string.IsNullOrWhiteSpace(value));
            input.onSubmit.AddListener(_ => Save());
            overlay.gameObject.AddComponent<KeyboardAwareLayout>().Configure(input, (size, keyboard) =>
            {
                card.anchorMin = card.anchorMax = card.pivot = new Vector2(.5f, .5f);
                card.sizeDelta = new Vector2(Mathf.Min(390, size.x - 32), 189);
                card.anchoredPosition = new Vector2(0, keyboard * .5f);
                WorkspaceLayout.Top(heading.transform, 0, 1, 9, 44, 17, 17);
                WorkspaceLayout.Top(input.transform, 0, 1, 61, 48, 17, 17);
                WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 16, 46, 17, 5);
                WorkspaceLayout.Bottom(confirm.transform, .5f, 1, 16, 46, 5, 17);
            });
            if (!CompactWorkspace) input.ActivateInputField();
        }

        private void CompleteNewBoardSetup(string boardName, float width, float depth, string clientId,
            bool hostOnline, string organizationId = null, string organizationClientId = null,
            SessionInviteTarget inviteTarget = null, bool circularTray = false,
            BoardEnvironment environment = BoardEnvironment.TherapyRoom)
        {
            if (hostOnline && !RequireMultiplayerAccount(() => CompleteNewBoardSetup(
                    boardName, width, depth, clientId, true, organizationId, organizationClientId, inviteTarget, circularTray, environment))) return;
            SetNewBoardHosting(hostOnline);
            EnterSandbox(boardName, isNew: true, width, depth, clientId,
                organizationId, organizationClientId, inviteTarget, circularTray, environment);
        }

        private void SetNewBoardHosting(bool hostOnline)
        {
            _pendingHostMode = hostOnline ? HostMode.Cloud : HostMode.None;
        }

        private void ShowNewBoardDialog(string defaultName, string clientId = null, bool hostOnline = false,
            string organizationId = null, string organizationClientId = null,
            SessionInviteTarget inviteTarget = null, Action onHostingBoardChosen = null)
        {
            if (_nameDialogPanel != null) RemoveEntryView((RectTransform)_nameDialogPanel.transform);
            var dialog = new GameObject("NewBoardDialog", typeof(RectTransform), typeof(Image));
            _nameDialogPanel = dialog;
            dialog.transform.SetParent(_safeArea.transform, false);
            StretchFull(dialog);
            var overlay = dialog.GetComponent<Image>();
            overlay.color = new Color(0, 0, 0, HomeIsLight ? .42f : .68f);
            Sandplay.UI.DialogBackdrop.Apply(overlay);

            var box = ClientRect(dialog.transform, "DialogBox", .5f, .5f, 0, 0);
            PlaceWorkspaceDialog(box, 790, 650);
            StylePopupSurface(box.gameObject.AddComponent<Image>());
            var title = ClientText(box, hostOnline ? F("Host online", "在线主持") : F("New sandtray", "新建沙盘"),
                22, .07f, .86f, .86f, .09f, EntryInk);
            title.fontStyle = FontStyles.Bold;
            var nameLabel = ClientText(box, F("Board name", "沙盘名称"), 15, .07f, .79f, .86f, .05f, EntryMuted);
            var nameInput = ClientInput(box, defaultName ?? "", F("Enter a board name", "输入沙盘名称"),
                .07f, .67f, .86f, .11f, 40);
            nameInput.name = "BoardName";
            nameInput.textComponent.richText = false;
            nameInput.lineType = TMP_InputField.LineType.SingleLine;
            StyleWorkspaceTextField(nameInput);
            var shapeLabel = ClientText(box, F("Table type", "沙盘形状"), 15, .07f, .59f, .86f, .05f, EntryMuted);

            bool circular = false;
            Button squareButton = null, circleButton = null, start = null;
            var rectangularFields = ClientRect(box, "RectangularDimensions", .07f, .33f, .86f, .13f);
            var circularFields = ClientRect(box, "CircularDimensions", .07f, .33f, .86f, .13f);
            TMP_InputField Dimension(Transform parent, string name, string label, string value, float x, float width)
            {
                ClientText(parent, label, 14, x, .68f, width, .32f, HomeMuted);
                var input = ClientInput(parent, value, "", x, 0, width, .63f, 6);
                input.name = name;
                StyleReportInput(input);
                input.contentType = TMP_InputField.ContentType.DecimalNumber;
                input.lineType = TMP_InputField.LineType.SingleLine;
                return input;
            }
            var widthInput = Dimension(rectangularFields, "BoardWidth", F("Width (1–30)", "宽度（1–30）"), "10", 0, .47f);
            var heightInput = Dimension(rectangularFields, "BoardHeight", F("Height (1–30)", "高度（1–30）"), "10", .53f, .47f);
            var radiusInput = Dimension(circularFields, "BoardRadius", F("Radius (0.5–15)", "半径（0.5–15）"), "5", 0, 1);
            bool ReadDimension(TMP_InputField input, float min, float max, out float value) =>
                float.TryParse(input.text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
            bool ReadDimensions(out float width, out float height)
            {
                width = height = 0;
                if (circular)
                {
                    if (!ReadDimension(radiusInput, .5f, 15, out float radius)) return false;
                    width = height = radius * 2;
                    return true;
                }
                bool validWidth = ReadDimension(widthInput, 1, 30, out width);
                bool validHeight = ReadDimension(heightInput, 1, 30, out height);
                return validWidth && validHeight;
            }
            void RefreshStart()
            {
                if (start != null) start.interactable = !string.IsNullOrWhiteSpace(nameInput.text) && ReadDimensions(out _, out _);
                if (squareButton != null && ReadDimension(widthInput, 1, 30, out float width) && ReadDimension(heightInput, 1, 30, out float height))
                    squareButton.GetComponentInChildren<TopViewTrayPreview>().SetDimensions(width, height);
            }
            widthInput.onValueChanged.AddListener(_ => RefreshStart());
            heightInput.onValueChanged.AddListener(_ => RefreshStart());
            radiusInput.onValueChanged.AddListener(_ => RefreshStart());
            void RefreshSelection()
            {
                rectangularFields.gameObject.SetActive(!circular);
                circularFields.gameObject.SetActive(circular);
                RefreshStart();
                foreach (var button in new[] { squareButton, circleButton })
                {
                    bool selected = button == (circular ? circleButton : squareButton);
                    button.GetComponent<Image>().color = selected ? WorkspaceSelection : WorkspaceCard;
                    button.GetComponent<Outline>().effectColor = selected ? WorkspaceAccent : WorkspaceBorder;
                    button.GetComponentInChildren<TextMeshProUGUI>().color = EntryInk;
                }
            }
            Button ShapeChoice(string name, string label, float x, bool round)
            {
                var button = CreateMenuButton(box, name, label, new Vector2(x, .47f),
                    new Vector2(x + .41f, .585f), HomeChromeButton);
                StyleWorkspaceAction(button);
                var previewRect = ClientRect(button.transform, "TopViewPreview", .11f, .32f, .78f, .62f);
                var preview = previewRect.gameObject.AddComponent<TopViewTrayPreview>();
                preview.SetDimensions(10, 10); if (round) preview.SetCircular(); preview.raycastTarget = false;
                var labelText = button.GetComponentInChildren<TextMeshProUGUI>();
                labelText.rectTransform.anchorMin = new Vector2(.04f, .02f);
                labelText.rectTransform.anchorMax = new Vector2(.96f, .31f);
                labelText.rectTransform.offsetMin = labelText.rectTransform.offsetMax = Vector2.zero;
                button.onClick.AddListener(() => { circular = round; RefreshSelection(); });
                return button;
            }
            squareButton = ShapeChoice("Btn_Square", F("Square", "正方形"), .07f, false);
            circleButton = ShapeChoice("Btn_Circle", F("Circle", "圆形"), .52f, true);
            RefreshSelection();

            var environmentLabel = ClientText(box, Localization.Get("settings.environment"), 15, .07f, .28f, .86f, .045f, EntryMuted);
            var environmentPicker = CreateEnvironmentChoices(box, out var selectedEnvironment);

            void Close()
            {
                if (dialog == null || _nameDialogPanel != dialog) return;
                _nameDialogPanel = null;
                RemoveEntryView((RectTransform)dialog.transform);
            }
            var cancel = CreateMenuButton(box, "Btn_Cancel", Localization.Get("dialog.cancel"),
                new Vector2(.07f, .025f), new Vector2(.48f, .115f), HomeChromeButton);
            StyleWorkspaceAction(cancel);
            cancel.onClick.AddListener(Close);
            start = CreateMenuButton(box, "Btn_Start", hostOnline ? F("Start hosting", "开始主持") : F("Start", "开始"),
                new Vector2(.52f, .025f), new Vector2(.93f, .115f), HomePrimary);
            StyleWorkspaceAction(start, true);
            dialog.AddComponent<KeyboardFocusScope>().Configure(true, Close);
            var sheetHandle = box.Find("SheetHandle");
            dialog.AddComponent<KeyboardAwareLayout>().Configure(null, (size, keyboard) =>
            {
                if (!WorkspaceLayout.Compact(size)) return;
                float unit = Mathf.Min(size.x / 390, Mathf.Max(.40f, (size.y - keyboard) / 604));
                float height = 596 * unit;
                WorkspaceLayout.BottomSheet(box, height);
                box.offsetMin = new Vector2(0, keyboard);
                box.offsetMax = new Vector2(0, keyboard + height);
                if (sheetHandle != null)
                    WorkspaceLayout.Top(sheetHandle, .5f, .5f, 8 * unit, 4 * unit, -18 * unit, -18 * unit);
                float pad = 18 * unit;
                WorkspaceLayout.Top(title.transform, 0, 1, 18 * unit, 34 * unit, pad, pad);
                WorkspaceLayout.Top(nameLabel.transform, 0, 1, 57 * unit, 23 * unit, pad, pad);
                WorkspaceLayout.Top(nameInput.transform, 0, 1, 83 * unit, 46 * unit, pad, pad);
                WorkspaceLayout.Top(shapeLabel.transform, 0, 1, 139 * unit, 22 * unit, pad, pad);
                WorkspaceLayout.Top(squareButton.transform, 0, .5f, 168 * unit, 65 * unit, pad, 5 * unit);
                WorkspaceLayout.Top(circleButton.transform, .5f, 1, 168 * unit, 65 * unit, 5 * unit, pad);
                foreach (var fields in new[] { rectangularFields, circularFields })
                    WorkspaceLayout.Top(fields, 0, 1, 246 * unit, 68 * unit, pad, pad);
                WorkspaceLayout.Top(environmentLabel.transform, 0, 1, 322 * unit, 22 * unit, pad, pad);
                WorkspaceLayout.Top(environmentPicker, 0, 1, 348 * unit, 164 * unit, pad, pad);
                WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 17 * unit, 48 * unit, pad, 5 * unit);
                WorkspaceLayout.Bottom(start.transform, .5f, 1, 17 * unit, 48 * unit, 5 * unit, pad);
            });
            RefreshStart();
            nameInput.onValueChanged.AddListener(_ => RefreshStart());
            bool started = false;
            start.onClick.AddListener(() =>
            {
                if (started || dialog == null || dialog != _nameDialogPanel || string.IsNullOrWhiteSpace(nameInput.text)) return;
                if (!ReadDimensions(out float width, out float height)) return;
                started = true;
                string boardName = nameInput.text.Trim();
                Close();
                onHostingBoardChosen?.Invoke();
                CompleteNewBoardSetup(boardName, width, height, clientId, hostOnline,
                    organizationId, organizationClientId, inviteTarget, circular, selectedEnvironment());
            });
        }

        private void ShowCatalogManagementPanel()
        {
            if (BackendClient.Instance == null || !BackendClient.Instance.IsLoggedIn)
            {
                UpdateAccountButton();
                OpenLoginScreen();
                return;
            }
            var existing = GameObject.Find("CatalogManagementPanel");
            if (existing != null)
            {
                existing.GetComponent<CatalogManagementUI>()?.Show();
                return;
            }
            var panel = new GameObject("CatalogManagementPanel", typeof(RectTransform));
            panel.layer = _canvasGo.layer;
            panel.transform.SetParent(_safeArea != null ? _safeArea.transform : _canvasGo.transform, false);
            var library = panel.AddComponent<CatalogManagementUI>();
            library.BuildRuntimeUI(GetUIFont(), ApplyRoundedCorners);
            library.Show();
        }
    }

    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class TopViewTrayPreview : MaskableGraphic
    {
        private float width = 10, trayDepth = 10;
        private bool circular;
        public void SetCircular() { circular = true; SetVerticesDirty(); }
        public void SetDimensions(float w, float d)
        { width = Mathf.Max(1, w); trayDepth = Mathf.Max(1, d); SetVerticesDirty(); }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var bounds = rectTransform.rect;
            float scale = Mathf.Min(bounds.width / width, bounds.height / trayDepth);
            var tray = new Rect(bounds.center.x - width * scale / 2, bounds.center.y - trayDepth * scale / 2, width * scale, trayDepth * scale);
            void Fill(Rect r, Color tint)
            {
                if (circular)
                {
                    int start = mesh.currentVertCount;
                    mesh.AddVert(r.center, tint, Vector2.zero);
                    for (int i = 0; i <= 64; i++)
                    {
                        float angle = i * Mathf.PI * 2 / 64;
                        mesh.AddVert(r.center + new Vector2(Mathf.Cos(angle) * r.width / 2, Mathf.Sin(angle) * r.height / 2), tint, Vector2.zero);
                        if (i > 0) mesh.AddTriangle(start, start + i, start + i + 1);
                    }
                    return;
                }
                int v = mesh.currentVertCount;
                mesh.AddVert(new Vector2(r.xMin,r.yMin),tint,Vector2.zero);
                mesh.AddVert(new Vector2(r.xMin,r.yMax),tint,Vector2.zero);
                mesh.AddVert(new Vector2(r.xMax,r.yMax),tint,Vector2.zero);
                mesh.AddVert(new Vector2(r.xMax,r.yMin),tint,Vector2.zero);
                mesh.AddTriangle(v,v+1,v+2);mesh.AddTriangle(v,v+2,v+3);
            }
            Fill(tray,new Color(.66f,.46f,.22f));
            float rim = Mathf.Min(tray.width,tray.height)*.07f;
            tray = new Rect(tray.x+rim,tray.y+rim,tray.width-2*rim,tray.height-2*rim);
            Fill(tray,new Color(.12f,.48f,.65f));
            tray = new Rect(tray.x+rim*.6f,tray.y+rim*.6f,tray.width-1.2f*rim,tray.height-1.2f*rim);
            Fill(tray,new Color(.94f,.74f,.38f));
        }
    }

    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class BoardMenuIcon : MaskableGraphic
    {
        public string Kind;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();var r=rectTransform.rect;
            void Line(float x,float y,float xx,float yy)
            {
                var a=new Vector2(r.xMin+x*r.width,r.yMin+y*r.height);
                var b=new Vector2(r.xMin+xx*r.width,r.yMin+yy*r.height);
                var n=new Vector2(-(b-a).y,(b-a).x).normalized*.85f;
                int v=mesh.currentVertCount;
                mesh.AddVert(a+n,color,Vector2.zero);mesh.AddVert(b+n,color,Vector2.zero);
                mesh.AddVert(b-n,color,Vector2.zero);mesh.AddVert(a-n,color,Vector2.zero);
                mesh.AddTriangle(v,v+1,v+2);mesh.AddTriangle(v,v+2,v+3);
            }
            void Box(float x,float y,float w,float h)
            {Line(x,y,x+w,y);Line(x+w,y,x+w,y+h);Line(x+w,y+h,x,y+h);Line(x,y+h,x,y);}
            if(Kind=="Rename")
            {Line(.15f,.15f,.23f,.39f);Line(.23f,.39f,.73f,.89f);Line(.73f,.89f,.89f,.73f);Line(.89f,.73f,.39f,.23f);Line(.39f,.23f,.15f,.15f);Line(.65f,.81f,.81f,.65f);}
            else if(Kind=="Reports")
            {Box(.23f,.10f,.56f,.80f);Line(.35f,.70f,.66f,.70f);Line(.35f,.52f,.66f,.52f);Line(.35f,.34f,.60f,.34f);}
            else if(Kind=="Delete")
            {Box(.29f,.10f,.44f,.62f);Line(.17f,.76f,.85f,.76f);Box(.39f,.78f,.22f,.13f);Line(.43f,.23f,.43f,.59f);Line(.59f,.23f,.59f,.59f);}
            else
            {
                for(int j=0;j<24;j++){float a=j*Mathf.PI*2/24,b=(j+1)*Mathf.PI*2/24;Line(.38f+Mathf.Cos(a)*.15f,.75f+Mathf.Sin(a)*.15f,.38f+Mathf.Cos(b)*.15f,.75f+Mathf.Sin(b)*.15f);}
                Line(.13f,.12f,.18f,.39f);Line(.18f,.39f,.38f,.48f);Line(.38f,.48f,.55f,.42f);
                Line(.48f,.28f,.91f,.28f);Line(.75f,.44f,.91f,.28f);Line(.91f,.28f,.75f,.12f);
            }
        }
    }

    // Reflow existing cards on window resize without reloading thumbnails.
    public sealed class RecentBoardSquareLayout : MonoBehaviour
    {
        void LateUpdate()
        {
            var content = (RectTransform)transform;
            var viewport = (RectTransform)transform.parent;
            float width = viewport.rect.width, height = viewport.rect.height;
            if (width <= 8 || height <= 8) return;
            int count = 0;
            foreach (Transform child in transform) if (child.name.StartsWith("Board_", StringComparison.Ordinal)) count++;
            if (count == 0) return;
            const float inset = 4f, gap = 12f;
            int visible = Mathf.Clamp(Mathf.FloorToInt((width - inset * 2 + gap) / 172f), 1, 4);
            float side = Mathf.Min(height - inset * 2, (width - inset * 2 - gap * (visible - 1)) / visible);
            // Short landscape screens must not distribute unused width into huge gaps.
            float spacing = Application.isMobilePlatform ? 8f : gap;
            int index = 0;
            foreach (Transform child in transform)
            {
                if (!child.name.StartsWith("Board_", StringComparison.Ordinal)) continue;
                var card = (RectTransform)child;
                card.anchorMin = card.anchorMax = new Vector2(0, .5f);
                card.pivot = new Vector2(0, .5f);
                card.sizeDelta = new Vector2(side, side);
                card.anchoredPosition = new Vector2(inset + index++ * (side + spacing), 0);
            }
            content.sizeDelta = new Vector2(Mathf.Max(width, inset * 2 + count * side + (count - 1) * spacing), 0);
        }
    }
}
