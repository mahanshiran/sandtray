using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Sandplay.Core;
using Sandplay.Camera;
using Sandplay.Data;
using Sandplay.Objects;
using Sandplay.Sand;
using Sandplay.UI;

namespace Sandplay.Core
{
    /// <summary>
    /// SceneBootstrapper partial — Hosting/Joining Multiplayer Sessions
    /// </summary>
    public partial class SceneBootstrapper : MonoBehaviour
    {
        // Relay server address (change to your Aliyun ECS public IP)
        private static string RelayAddress => AccountRegion.Host;

        private void UpdateRoomCodeDisplay()
        {
            if (_roomCodeText == null) return;
            var net = NetworkBootstrapper.Instance;
            if (net != null && net.IsOnline && !string.IsNullOrEmpty(net.RoomCode))
            {
                _roomCodeText.text = Localization.Get("net.room", net.RoomCode);
                if (_netOverlayGo != null) _netOverlayGo.SetActive(true);
                // Generate QR code from room code
                if (_qrCodeImage != null && _qrCodeImage.sprite == null)
                {
                    var tex = Sandplay.UI.QRCodeGenerator.Generate(net.RoomCode, 8, Color.white, new Color(0.1f, 0.1f, 0.1f, 1f));
                    _qrCodeImage.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                }
            }
            else
            {
                if (_netOverlayGo != null) _netOverlayGo.SetActive(false);
                // Clear QR when no room
                if (_qrCodeImage != null) _qrCodeImage.sprite = null;
            }
        }

        private Coroutine _enterSandboxRoutine;
        private sealed class SessionInviteTarget
        {
            public int UserId;
            public string Name;
            public string AvatarUrl;
            public string IdentityCode;
            public string AccountCode;
            public string OrganizationId;
            public string OrganizationClientId;
            public bool IsOrganization => !string.IsNullOrEmpty(OrganizationId) &&
                !string.IsNullOrEmpty(OrganizationClientId);
            public bool HasAccount => UserId > 0 &&
                (Guid.TryParse(IdentityCode, out _) || !string.IsNullOrWhiteSpace(AccountCode));
        }
        private GameObject _contextInviteCard;
        private Coroutine _contextInviteRoutine;
        private bool _contextInviteSending;
        private bool _contextInviteSent;
        private string _contextInviteError;
        private TMP_Text _contextInviteStatus;
        private Button _contextInviteButton;

        private SessionInviteTarget InviteTargetForClient(ClientRecord client)
        {
            if (client == null) return null;
            var account = client.Account?.Backend == BackendClient.BaseUrl ? client.Account : null;
            var person = account == null ? null : Array.Find(
                FriendsClient.Instance.State?.people ?? Array.Empty<FriendPerson>(),
                item => item != null && item.id == account.UserId);
            return new SessionInviteTarget
            {
                UserId = account?.UserId ?? 0,
                Name = client.Name,
                AvatarUrl = person?.avatar_url,
                IdentityCode = person?.code ?? account?.IdentityCode,
                AccountCode = account?.AccountCode,
            };
        }

        private static SessionInviteTarget InviteTargetForFriend(FriendPerson person) => person == null ? null :
            new SessionInviteTarget
            {
                UserId = person.id, Name = person.name, AvatarUrl = person.avatar_url,
                IdentityCode = person.code,
            };

        private static SessionInviteTarget InviteTargetForOrganizationClient(
            BackendClient.OrganizationWorkspace workspace, BackendClient.OrganizationClient client) =>
            workspace == null || client == null ? null : new SessionInviteTarget
            {
                UserId = client.linked_user_id,
                Name = client.name,
                AvatarUrl = client.avatar_url,
                OrganizationId = workspace.id,
                OrganizationClientId = client.id,
            };
        private Action _pendingSessionSignInRetry;

        private void RememberSessionSignInRetry(Action retry, Func<bool> stillRelevant)
        {
            var client = BackendClient.Instance;
            int user = client.UserId, epoch = LocalAccountStorage.Epoch;
            _pendingSessionSignInRetry = () =>
            {
                if (this != null && client != null && client.IsLoggedIn && !client.RequiresSignIn &&
                    BackendClient.CanResumeCloudIdentity(user, client.UserId) &&
                    epoch == LocalAccountStorage.Epoch && !LocalAccountStorage.RequiresRestart && stillRelevant())
                    retry();
            };
        }

        private void ShowConnectionError(string message)
        {
            _pendingScheduleStartId = null;
            HideBoardLoadingOverlay();
            HideReconnectOverlay();
            if (_netOverlayGo != null) _netOverlayGo.SetActive(false);
            var client = BackendClient.Instance;
            if (client != null && client.RequiresSignIn &&
                (message ?? "").IndexOf("sign in", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var retry = _pendingSessionSignInRetry;
                _pendingSessionSignInRetry = null;
                CloseClientDialog();
                OpenLoginScreen(() => retry?.Invoke());
                return;
            }
            var box = ClientDialog(Localization.Get("net.connection_error_title"), 560, 320);
            var text = ClientText(box, message, 16, .06f, .28f, .88f, .50f, Color.white);
            text.name = "ConnectionErrorMessage";
            text.enableWordWrapping = true;
            ClientButton(box, "net.dismiss", .60f, .07f, .34f, .15f, CloseClientDialog, true).name = "DismissConnectionError";
        }
        private GameObject _boardLoadingOverlay;
        private CanvasGroup _boardLoadingGroup;
        private Image _boardLoadingProgressFill;
        private TextMeshProUGUI _boardLoadingStatusTxt;
        private RectTransform _boardLoadingCard;
        private GameObject _boardLoadingThumb;
        private GameObject _boardLoadingSpinner;
        private TextMeshProUGUI _boardLoadingTitleTxt;
        private Button _boardLoadingActionButton;
        private NetworkBootstrapper _sessionLoadingNetwork;
        private Action<int, int> _sessionLoadProgressHandler;
        private Action _sessionLoadReadyHandler;
        private Action<string> _sessionLoadFailedHandler;
        private Action _sessionLoadDisconnectedHandler;
        private Coroutine _sessionReadyRoutine;

        private static string BoardOpenFailureMessage(bool isNew, string reason)
        {
            string message = Localization.Get(isNew ? "save.create_failed" : "save.load_failed");
            return isNew && !string.IsNullOrWhiteSpace(reason) ? message + "\n\n" + reason : message;
        }

        private void EnterSandbox(string boardName, bool isNew, float width = 10f, float depth = 10f,
            string clientId = null, string organizationId = null, string organizationClientId = null,
            SessionInviteTarget inviteTarget = null, bool circularTray = false,
            BoardEnvironment environment = BoardEnvironment.TherapyRoom)
        {
            if (isNew) { WithLocalBoardCreation(() => EnterAuthorizedSandbox(boardName, true, width, depth,
                clientId, organizationId, organizationClientId, inviteTarget, circularTray, environment: environment)); return; }
            EnterAuthorizedSandbox(boardName, false, width, depth, clientId, organizationId, organizationClientId,
                inviteTarget, circularTray, environment: environment);
        }

        private void EnterAuthorizedSandbox(string boardName, bool isNew, float width, float depth,
            string clientId, string organizationId, string organizationClientId, SessionInviteTarget inviteTarget,
            bool circularTray = false, Action openBoardReport = null, Action exitBoardReview = null, SessionData reviewSnapshot = null,
            BoardEnvironment environment = BoardEnvironment.TherapyRoom)
        {
            if (LocalAccountStorage.RequiresRestart) { LocalAccountStorage.ShowRestartShield(); return; }
            EndTestTableReview();
            if (_enterSandboxRoutine != null)
                StopCoroutine(_enterSandboxRoutine);
            if (isNew && SessionManager.Instance != null)
                boardName = SessionManager.Instance.GetAvailableSessionName(boardName);
            _enterSandboxRoutine = StartCoroutine(EnterSandboxRoutine(boardName, isNew, width, depth,
                clientId, organizationId, organizationClientId, inviteTarget, circularTray,
                openBoardReport: openBoardReport, exitBoardReview: exitBoardReview, reviewSnapshot: reviewSnapshot, environment: environment));
        }

        private void StartGuestDemo()
        {
            if (BackendClient.Instance.IsLoggedIn || _enterSandboxRoutine != null) return;
            if (LocalAccountStorage.RequiresRestart) { LocalAccountStorage.ShowRestartShield(); return; }
            _pendingHostMode = HostMode.None;
            _pendingScheduleStartId = null;
            _enterSandboxRoutine = StartCoroutine(EnterSandboxRoutine(Localization.Get("entry.demo_title"),
                true, 10f, 10f, null, null, null, null, demo: true));
        }

        private string HostedClientCodeAccess()
        {
            var backend = BackendClient.Instance;
            var board = SessionManager.Instance;
            if (backend == null || !backend.IsTherapistAccount || backend.IsOrganizationTherapist || board == null ||
                !string.IsNullOrEmpty(_pendingScheduleStartId) || !string.IsNullOrEmpty(backend.ActiveHostingOrganizationId) ||
                !string.IsNullOrEmpty(board.CurrentOrganizationId) || !string.IsNullOrEmpty(board.CurrentOrganizationClientId))
                return null;
            if (string.IsNullOrEmpty(board.CurrentClientId)) return "linked";
            try
            {
                var client = ClientStore.GetAll().Find(item => item.Id == board.CurrentClientId && !item.Archived);
                var account = client?.Account;
                return account != null && account.UserId > 0 && account.Backend == BackendClient.BaseUrl
                    ? account.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            }
            catch (Exception error) when (error is InvalidDataException || error is IOException || error is UnauthorizedAccessException)
            { return null; }
        }

        private IEnumerator EnterSandboxRoutine(string boardName, bool isNew, float width, float depth,
            string clientId, string organizationId, string organizationClientId, SessionInviteTarget inviteTarget,
            bool circularTray = false, bool demo = false, Action openBoardReport = null, Action exitBoardReview = null,
            SessionData reviewSnapshot = null, BoardEnvironment environment = BoardEnvironment.TherapyRoom)
        {
            // Game pattern: veil first so players never see a half-built board hitch.
            ShowBoardLoadingOverlay(boardName, isNew);
            SetBoardLoadingProgress(0.08f, Localization.Get(isNew ? "board.loading_new" : "board.loading"));
            yield return null;

            _currentBoardName = demo ? null : boardName;
            if (SessionManager.Instance != null)
            {
                SessionManager.Instance.PrepareBoard(_currentBoardName, isNew ? clientId : null,
                    isNew ? organizationId : null, isNew ? organizationClientId : null);
            }
            if (_mainMenuPanel != null) _mainMenuPanel.SetActive(false);
            if (_mainMenuBackground != null) _mainMenuBackground.SetActive(false);
            if (_networkPanel != null) { Destroy(_networkPanel); _networkPanel = null; }
            _sandboxRoot.SetActive(true);
            _sandboxUI.SetActive(false);
            UpdateRoomCodeDisplay();

            SetBoardLoadingProgress(0.22f, Localization.Get("board.loading_catalog"));
            yield return null;

            // Only prime the registry — do NOT mass-preload every GLB/thumbnail here.
            // Missing catalog pieces must never block opening the board.
            PrimeCatalogForBoardEnter();

            SetBoardLoadingProgress(0.40f, Localization.Get(isNew ? "board.loading_prepare" : "board.loading_restore"));
            yield return null;

            bool newScenePrepared = false;
            string createError = null;
            try
            {
                if (isNew)
                {
                    _config.CircularTray = circularTray;
                    _config.SandboxWidth = width;
                    _config.SandboxDepth = depth;
                    SandMesh.Instance?.Reinitialize(width, depth);
                    var frame = FindAnyObjectByType<SandboxFrame>();
                    frame?.Rebuild();
                    if (frame != null)
                    {
                        _wallOuterMaterial = frame.OuterWallMaterial;
                        _wallInnerMaterial = frame.InnerPanelMaterial;
                        _floorMaterial = frame.FloorMaterial;
                    }
                    FindAnyObjectByType<Sandplay.Camera.SandboxCamera>()?.FitToBoard();
                    ApplyEnvironmentState(environment);
                    SandMesh.Instance?.GenerateRandomTerrain();
                    Sandplay.Sand.SandMaterialController.Instance?.ClearSplatmap();
                    FindAnyObjectByType<ObjectPlacer>()?.ClearAll();
                    newScenePrepared = true;
                    // First save is coordinated below, after preparing the scene.
                }
                else
                {
                    if (reviewSnapshot != null) SessionManager.Instance?.ApplyLiveReview(reviewSnapshot);
                    else SessionManager.Instance?.LoadSession(boardName);
                }
            }
            catch (System.Exception ex)
            {
                if (isNew) createError = ex.Message;
                Debug.LogWarning($"[Sandbox] Board preparation failed: {ex.Message}");
            }

            if (!demo && isNew && newScenePrepared && SessionManager.Instance != null)
            {
                bool completed = false;
                SessionManager.Instance.SaveNewSession(boardName, () => completed = true,
                    error => { createError = error; completed = true; });
                while (!completed) yield return null;
                if (createError != null) Debug.LogWarning("[Sandbox] New table save failed: " + createError);
            }

            if (demo ? !newScenePrepared : SessionManager.Instance == null || !SessionManager.Instance.BoardReady)
            {
                if (LocalAccountStorage.RequiresRestart) { LocalAccountStorage.ShowRestartShield(); yield break; }
                HideBoardLoadingOverlay();
                _currentBoardName = null;
                SessionManager.Instance?.PrepareBoard(null, null);
                _pendingHostMode = HostMode.None;
                _pendingScheduleStartId = null;
                ShowMainMenu();
                ShowLockedFeatureDialog(BoardOpenFailureMessage(isNew, createError), "save.title", false);
                _enterSandboxRoutine = null;
                yield break;
            }
            if (!demo && openBoardReport == null) SessionManager.Instance.BeginAutoSave();

            SetBoardLoadingProgress(0.62f, Localization.Get("board.loading_objects"));
            yield return null;
            yield return null;

            // Wait a bit for board objects, then always proceed — never hang on failed GLBs.
            float minDisplay = isNew ? 0.35f : 0.55f;
            float maxWait = isNew ? 0.9f : 4f;
            float elapsed = 0f;
            while (elapsed < minDisplay ||
                   (SessionManager.Instance != null &&
                    SessionManager.Instance.IsRestoringNetworkObjects &&
                    elapsed < maxWait))
            {
                elapsed += Time.unscaledDeltaTime;
                float settle = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, maxWait));
                float p = Mathf.Lerp(0.62f, 0.92f, settle);
                if (SessionManager.Instance != null && SessionManager.Instance.IsRestoringNetworkObjects)
                    SetBoardLoadingProgress(p, Localization.Get("board.loading_objects"));
                else
                    SetBoardLoadingProgress(Mathf.Max(p, 0.88f), Localization.Get("board.loading_ready"));
                yield return null;
            }

            SetBoardLoadingProgress(1f, Localization.Get("board.loading_ready"));

            if (_pendingHostMode == HostMode.Cloud)
            {
                if (_roomCodeText != null)
                    _roomCodeText.text = Localization.Get("net.connecting");
                if (_netOverlayGo != null)
                    _netOverlayGo.SetActive(true);
                try
                {
                    PrepareHostRecovery(boardName);
                    NetworkBootstrapper.Instance?.StartHostRelay(RelayAddress, _hostTherapistMode, HostedClientCodeAccess(),
                        _hostingRecovery?.Scheduled == false ? _hostingRecovery.Id : null);
                }
                catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException)
                {
                    ShowConnectionError(F("The recovery record could not be saved. Try hosting again.", "无法保存会话恢复记录，请重新主持。"));
                }
            }
            else if (_pendingHostMode == HostMode.LAN)
            {
                NetworkBootstrapper.Instance?.StartHost();
            }
            _pendingHostMode = HostMode.None;

            // Local recording is available to every account, including offline use.
            // Plan checks apply when playing a saved replay, not when capturing it.
            string reviewId=isNew||reviewSnapshot!=null?null:SessionManager.Instance.LoadSessionData(boardName)?.ScheduledReviewId;
            if(!demo && openBoardReport == null && string.IsNullOrEmpty(reviewId))StartLocalReplayRecording(boardName);

            if (_sandboxUI != null) _sandboxUI.SetActive(true);
            if (openBoardReport != null)
            {
                _exitBoardReportReview = exitBoardReview;
                BeginReadOnlyTrayReview(F("Exit review", "退出查看"), () =>
                {
                    if (_requestTestReportNavigation != null) _requestTestReportNavigation(exitBoardReview);
                    else exitBoardReview();
                });
            }
            else if(!string.IsNullOrEmpty(reviewId))BeginTestTableReview(boardName,reviewId);
            ShowContextInviteCard(inviteTarget);

            // Hold the doorway or outdoor establishing view under the loading veil.
            CloseCatalogPanel();
            var cam = FindAnyObjectByType<Sandplay.Camera.SandboxCamera>();
            cam?.SnapToIntroStart();
            yield return null;

            yield return FadeBoardLoadingOverlay(0f, 0.35f);
            HideBoardLoadingOverlay();

            cam?.PlayIntro();

            // Open after the camera actually arrives, including the door-entry
            // path, rather than guessing its duration with a fixed delay.
            while (cam != null && cam.IsAnimatingIntro)
                yield return null;
            if (_sandboxRoot != null && _sandboxRoot.activeInHierarchy &&
                _sandboxUI != null && _sandboxUI.activeInHierarchy &&
                (GameManager.Instance == null || !GameManager.Instance.IsSpectator))
                OpenCatalogPanel();

            _enterSandboxRoutine = null;
            openBoardReport?.Invoke();
        }

        private void StartLocalReplayRecording(string boardName)
        {
            var recorder = SessionRecorder.GetOrCreate();
            recorder.StartRecording(boardName);
            if (recorder.IsRecording && NetworkBootstrapper.Instance != null)
                recorder.Record(SessionRecorder.Direction.Outgoing, NetMsgType.FullState,
                    NetworkBootstrapper.Instance.BuildFullStatePayload());
        }

        private void ShowContextInviteCard(SessionInviteTarget target)
        {
            ClearContextInviteCard();
            if (target == null || _sandboxUI == null) return;
            _contextInviteCard = new GameObject("ContextInviteCard", typeof(RectTransform));
            _contextInviteCard.transform.SetParent(_sandboxUI.transform, false);
            var rect = (RectTransform)_contextInviteCard.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(1, 0);
            rect.pivot = new Vector2(1, 0);
            rect.sizeDelta = new Vector2(360, 76);
            rect.anchoredPosition = new Vector2(-18, 88);
            var background = _contextInviteCard.AddComponent<Image>();
            background.color = new Color(.07f, .08f, .085f, .90f);
            ApplyHomeRoundedCorners(background, 14f);
            var outline = _contextInviteCard.AddComponent<Outline>();
            outline.effectColor = new Color(1, 1, 1, .13f);
            outline.effectDistance = new Vector2(1, -1);

            var avatar = ClientRect(rect, "Avatar", 0, .5f, 0, 0);
            avatar.pivot = new Vector2(0, .5f);
            avatar.anchoredPosition = new Vector2(12, 0);
            avatar.sizeDelta = new Vector2(50, 50);
            var circle = avatar.gameObject.AddComponent<Image>();
            circle.sprite = SessionAvatars.Circle();
            circle.color = new Color(.13f, .35f, .36f);
            string initial = string.IsNullOrWhiteSpace(target.Name) ? "?" :
                System.Globalization.StringInfo.GetNextTextElement(target.Name.Trim()).ToUpperInvariant();
            var avatarLabel = ClientText(avatar, initial, 20, 0, 0, 1, 1, Color.white);
            avatarLabel.alignment = TextAlignmentOptions.Center;
            var localClient = target.IsOrganization ? null : FindAvatarClient(LoadScheduleClientRecords(), target.UserId);
            SetContactAvatar(avatar, target.UserId, target.AvatarUrl, avatarLabel, localClient);

            var name = ClientText(rect, target.Name ?? F("Client", "来访者"), 15, 0, .46f, 1, .34f, Color.white);
            name.rectTransform.offsetMin = new Vector2(74, 0);
            name.rectTransform.offsetMax = new Vector2(-112, 0);
            name.fontStyle = FontStyles.Bold;
            name.enableWordWrapping = false;
            name.overflowMode = TextOverflowModes.Ellipsis;
            _contextInviteStatus = ClientText(rect, F("Connecting…", "连接中…"), 11, 0, .15f, 1, .27f,
                new Color(1, 1, 1, .67f));
            _contextInviteStatus.rectTransform.offsetMin = new Vector2(74, 0);
            _contextInviteStatus.rectTransform.offsetMax = new Vector2(-112, 0);
            _contextInviteButton = ClientButton(rect, F("Invite", "邀请"), 1, .5f, 0, 0,
                () => SendContextInvitation(target), true);
            var buttonRect = (RectTransform)_contextInviteButton.transform;
            buttonRect.pivot = new Vector2(1, .5f);
            buttonRect.anchoredPosition = new Vector2(-10, 0);
            buttonRect.sizeDelta = new Vector2(94, 48);
            _contextInviteButton.GetComponent<Image>().color = new Color(.025f, .43f, .40f, 1);
            ApplyHomeRoundedCorners(_contextInviteButton.GetComponent<Image>(), 10f);
            _contextInviteButton.interactable = false;
            _contextInviteRoutine = StartCoroutine(UpdateContextInviteCard(target));
        }

        private IEnumerator UpdateContextInviteCard(SessionInviteTarget target)
        {
            while (_contextInviteCard != null)
            {
                bool roomReady = TryGetInvitationRoom(out _);
                bool recipientReady = target.IsOrganization || target.HasAccount;
                if (!_contextInviteSending && !_contextInviteSent && _contextInviteButton != null)
                    _contextInviteButton.interactable = roomReady && recipientReady;
                if (!_contextInviteSending && !_contextInviteSent && _contextInviteStatus != null &&
                    string.IsNullOrEmpty(_contextInviteError))
                    _contextInviteStatus.text = !roomReady ? F("Connecting…", "连接中…") :
                        recipientReady ? F("Ready to invite", "可以邀请") :
                        F("Link a client account to invite them", "请先关联来访者账号");
                yield return new WaitForSecondsRealtime(.35f);
            }
        }

        private bool TryGetInvitationRoom(out string room)
        {
            var network = NetworkBootstrapper.Instance;
            room = network?.RoomCode;
            return network != null && network.IsOnline && network.IsHost && IsValidJoinRoomCode(room);
        }

        private void SendRoomInvitation(SessionInviteTarget target, Action sent, Action<string> failed)
        {
            if (!TryGetInvitationRoom(out var room))
            {
                failed(F("Host a session first, then invite the client.", "请先主持会话，然后邀请来访者。"));
                return;
            }
            if (target.IsOrganization)
            {
                BackendClient.Instance.InviteOrganizationClientToSession(target.OrganizationId,
                    target.OrganizationClientId, room, sent, failed);
                return;
            }
            if (!target.HasAccount)
            {
                failed(F("Link a client account to invite them.", "请先关联来访者账号。"));
                return;
            }
            var service = FriendsClient.Instance;
            void Send(string identity)
            {
                if (!TryGetInvitationRoom(out var currentRoom) || currentRoom != room)
                {
                    failed(F("The hosted session changed. Try inviting again.", "主持的会话已更改，请重新邀请。"));
                    return;
                }
                service.Request<FriendMessage>("conversation/" + identity + "/",
                    new FriendSend { nonce = Guid.NewGuid().ToString(), room = room }, _ => sent(), failed);
            }
            if (Guid.TryParse(target.IdentityCode, out var identityCode)) Send(identityCode.ToString());
            else service.Request<FriendPerson>("search/?code=" + Uri.EscapeDataString(target.AccountCode), null, person =>
            {
                if (person?.id == target.UserId && Guid.TryParse(person.code, out var resolvedCode))
                    Send(resolvedCode.ToString());
                else failed(F("This linked account could not be found.", "找不到此关联账号。"));
            }, failed);
        }

        private void SendContextInvitation(SessionInviteTarget target)
        {
            if (_contextInviteSending || _contextInviteSent || !TryGetInvitationRoom(out _)) return;
            var card = _contextInviteCard;
            _contextInviteSending = true;
            _contextInviteError = null;
            _contextInviteButton.interactable = false;
            _contextInviteStatus.text = F("Sending invitation…", "正在发送邀请…");
            void Sent()
            {
                if (card == null || _contextInviteCard != card) return;
                _contextInviteSending = false;
                _contextInviteSent = true;
                _contextInviteStatus.text = F("Invitation sent", "邀请已发送");
                _contextInviteButton.GetComponentInChildren<TMP_Text>().text = F("Sent", "已发送");
            }
            void Failed(string error)
            {
                if (card == null || _contextInviteCard != card) return;
                _contextInviteSending = false;
                _contextInviteError = string.IsNullOrWhiteSpace(error) ? F("Could not send", "发送失败") : error;
                _contextInviteStatus.text = _contextInviteError;
            }
            SendRoomInvitation(target, Sent, Failed);
        }

        private void ClearContextInviteCard()
        {
            if (_contextInviteRoutine != null) StopCoroutine(_contextInviteRoutine);
            _contextInviteRoutine = null;
            if (_contextInviteCard != null) Destroy(_contextInviteCard);
            _contextInviteCard = null;
            _contextInviteButton = null;
            _contextInviteStatus = null;
            _contextInviteSending = _contextInviteSent = false;
            _contextInviteError = null;
        }

        private void ShowBoardLoadingOverlay(string boardName, bool isNew)
        {
            HideBoardLoadingOverlay();

            _boardLoadingOverlay = new GameObject("BoardLoadingOverlay", typeof(RectTransform));
            Transform parent = transform;
            if (_safeArea != null && _safeArea.transform.parent != null)
                parent = _safeArea.transform.parent;
            else if (_safeArea != null)
                parent = _safeArea.transform;
            _boardLoadingOverlay.transform.SetParent(parent, false);
            _boardLoadingOverlay.transform.SetAsLastSibling();

            var bg = _boardLoadingOverlay.AddComponent<Image>();
            bg.color = new Color(0.04f, 0.05f, 0.07f, 1f);
            bg.raycastTarget = true;
            var rt = _boardLoadingOverlay.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            _boardLoadingGroup = _boardLoadingOverlay.AddComponent<CanvasGroup>();
            _boardLoadingGroup.alpha = 1f;
            _boardLoadingGroup.blocksRaycasts = true;
            _boardLoadingGroup.interactable = false;

            var card = new GameObject("Card", typeof(RectTransform));
            card.transform.SetParent(_boardLoadingOverlay.transform, false);
            var cardImg = card.AddComponent<Image>();
            cardImg.color = new Color(0.10f, 0.12f, 0.16f, 0.96f);
            ApplyRoundedCorners(cardImg);
            var cardRT = card.GetComponent<RectTransform>();
            _boardLoadingCard = cardRT;
            cardRT.anchorMin = new Vector2(0.5f, 0.5f);
            cardRT.anchorMax = new Vector2(0.5f, 0.5f);
            cardRT.pivot = new Vector2(0.5f, 0.5f);
            cardRT.sizeDelta = new Vector2(360f, 320f);

            var thumbGo = new GameObject("Thumb", typeof(RectTransform));
            _boardLoadingThumb = thumbGo;
            thumbGo.transform.SetParent(card.transform, false);
            var thumbImg = thumbGo.AddComponent<Image>();
            thumbImg.preserveAspect = true;
            var sprite = ScreenshotManager.LoadThumbnail(boardName);
            if (sprite != null)
                thumbImg.sprite = sprite;
            else
                thumbImg.color = new Color(0.18f, 0.22f, 0.28f, 1f);
            ApplyRoundedCorners(thumbImg);
            var thumbRT = thumbGo.GetComponent<RectTransform>();
            thumbRT.anchorMin = new Vector2(0.5f, 1f);
            thumbRT.anchorMax = new Vector2(0.5f, 1f);
            thumbRT.pivot = new Vector2(0.5f, 1f);
            thumbRT.anchoredPosition = new Vector2(0f, -28f);
            thumbRT.sizeDelta = new Vector2(140f, 140f);

            var titleGo = new GameObject("Title", typeof(RectTransform));
            titleGo.transform.SetParent(card.transform, false);
            var titleTxt = titleGo.AddComponent<TextMeshProUGUI>();
            _boardLoadingTitleTxt = titleTxt;
            titleTxt.text = boardName ?? "";
            titleTxt.font = GetUIFont();
            titleTxt.fontSize = 20;
            titleTxt.fontStyle = FontStyles.Bold;
            titleTxt.alignment = TextAlignmentOptions.Center;
            titleTxt.color = Color.white;
            var titleRT = titleGo.GetComponent<RectTransform>();
            titleRT.anchorMin = new Vector2(0.08f, 0.38f);
            titleRT.anchorMax = new Vector2(0.92f, 0.48f);
            titleRT.offsetMin = Vector2.zero;
            titleRT.offsetMax = Vector2.zero;

            var statusGo = new GameObject("Status", typeof(RectTransform));
            statusGo.transform.SetParent(card.transform, false);
            _boardLoadingStatusTxt = statusGo.AddComponent<TextMeshProUGUI>();
            _boardLoadingStatusTxt.text = Localization.Get(isNew ? "board.loading_new" : "board.loading");
            _boardLoadingStatusTxt.font = GetUIFont();
            _boardLoadingStatusTxt.fontSize = 14;
            _boardLoadingStatusTxt.alignment = TextAlignmentOptions.Center;
            _boardLoadingStatusTxt.color = new Color(0.72f, 0.78f, 0.86f, 1f);
            var statusRT = statusGo.GetComponent<RectTransform>();
            statusRT.anchorMin = new Vector2(0.08f, 0.26f);
            statusRT.anchorMax = new Vector2(0.92f, 0.36f);
            statusRT.offsetMin = Vector2.zero;
            statusRT.offsetMax = Vector2.zero;

            var trackGo = new GameObject("ProgressTrack", typeof(RectTransform));
            trackGo.transform.SetParent(card.transform, false);
            var trackImg = trackGo.AddComponent<Image>();
            trackImg.color = new Color(0.18f, 0.20f, 0.26f, 1f);
            ApplyRoundedCorners(trackImg);
            var trackRT = trackGo.GetComponent<RectTransform>();
            trackRT.anchorMin = new Vector2(0.12f, 0.16f);
            trackRT.anchorMax = new Vector2(0.88f, 0.21f);
            trackRT.offsetMin = Vector2.zero;
            trackRT.offsetMax = Vector2.zero;

            var fillGo = new GameObject("ProgressFill", typeof(RectTransform));
            fillGo.transform.SetParent(trackGo.transform, false);
            _boardLoadingProgressFill = fillGo.AddComponent<Image>();
            _boardLoadingProgressFill.color = new Color(0.35f, 0.72f, 0.55f, 1f);
            ApplyRoundedCorners(_boardLoadingProgressFill);
            var fillRT = fillGo.GetComponent<RectTransform>();
            fillRT.anchorMin = Vector2.zero;
            fillRT.anchorMax = new Vector2(0.08f, 1f);
            fillRT.offsetMin = Vector2.zero;
            fillRT.offsetMax = Vector2.zero;

            var spinGo = new GameObject("Spinner", typeof(RectTransform));
            _boardLoadingSpinner = spinGo;
            spinGo.transform.SetParent(card.transform, false);
            spinGo.AddComponent<LoadingSpinner>();
            var spinImg = spinGo.AddComponent<Image>();
            var spinSprite = LoadIconRaw("loading");
            if (spinSprite != null)
            {
                spinImg.sprite = spinSprite;
                spinImg.color = Color.white;
            }
            else
            {
                spinImg.color = new Color(0.55f, 0.65f, 0.75f, 0.9f);
            }
            spinImg.preserveAspect = true;
            spinImg.raycastTarget = false;
            var spinRT = spinGo.GetComponent<RectTransform>();
            spinRT.anchorMin = new Vector2(0.5f, 0.05f);
            spinRT.anchorMax = new Vector2(0.5f, 0.05f);
            spinRT.pivot = new Vector2(0.5f, 0f);
            spinRT.anchoredPosition = new Vector2(0f, 8f);
            spinRT.sizeDelta = new Vector2(28f, 28f);

            if (boardName != null && boardName.StartsWith("Test review_", StringComparison.Ordinal))
            {
                // Review storage keys are internal identifiers, not display names.
                // A compact loader has no blank thumbnail or decorative hourglass.
                bg.color = HomeBg;
                cardImg.color = HomeCard;
                cardRT.sizeDelta = new Vector2(420f, 180f);
                thumbGo.SetActive(false);
                spinGo.SetActive(false);
                titleTxt.text = F("Opening report", "正在打开报告");
                titleTxt.color = HomeText;
                titleTxt.fontSize = 21;
                titleRT.anchorMin = new Vector2(.08f, .65f);
                titleRT.anchorMax = new Vector2(.92f, .86f);
                _boardLoadingStatusTxt.color = HomeMuted;
                statusRT.anchorMin = new Vector2(.08f, .40f);
                statusRT.anchorMax = new Vector2(.92f, .59f);
                trackImg.color = HomeChromeButton;
                trackRT.anchorMin = new Vector2(.08f, .20f);
                trackRT.anchorMax = new Vector2(.92f, .245f);
                _boardLoadingProgressFill.color = HomePrimary;
            }
        }

        private void BeginJoinedSessionLoading(NetworkBootstrapper network)
        {
            ClearJoinedSessionLoadingHandlers();
            _sessionLoadingNetwork = network;
            ShowBoardLoadingOverlay(Localization.Get("session.loading_title"), true);

            var bg = _boardLoadingOverlay != null ? _boardLoadingOverlay.GetComponent<Image>() : null;
            if (bg != null) bg.color = new Color(0.02f, 0.04f, 0.05f, 0.76f);
            if (_boardLoadingCard != null) _boardLoadingCard.sizeDelta = new Vector2(440f, 240f);
            if (_boardLoadingThumb != null) _boardLoadingThumb.SetActive(false);
            if (_boardLoadingTitleTxt != null)
            {
                _boardLoadingTitleTxt.rectTransform.anchorMin = new Vector2(0.08f, 0.70f);
                _boardLoadingTitleTxt.rectTransform.anchorMax = new Vector2(0.92f, 0.88f);
            }
            if (_boardLoadingStatusTxt != null)
            {
                _boardLoadingStatusTxt.rectTransform.anchorMin = new Vector2(0.08f, 0.48f);
                _boardLoadingStatusTxt.rectTransform.anchorMax = new Vector2(0.92f, 0.64f);
            }
            var track = _boardLoadingProgressFill != null
                ? _boardLoadingProgressFill.transform.parent.GetComponent<RectTransform>() : null;
            if (track != null)
            {
                track.anchorMin = new Vector2(0.10f, 0.33f);
                track.anchorMax = new Vector2(0.90f, 0.40f);
            }
            if (_boardLoadingSpinner != null)
            {
                var spinnerRT = _boardLoadingSpinner.GetComponent<RectTransform>();
                spinnerRT.anchorMin = spinnerRT.anchorMax = new Vector2(0.5f, 0.13f);
                spinnerRT.anchoredPosition = Vector2.zero;
            }
            SetBoardLoadingProgress(0f, Localization.Get("session.loading_receiving"));

            _sessionLoadProgressHandler = (loaded, total) =>
            {
                float progress = total <= 0 ? 0f : (float)loaded / total;
                string status = total <= 0
                    ? Localization.Get("session.loading_receiving")
                    : loaded == total
                        ? F("Syncing sand and session state…", "正在同步沙盘和会话状态…")
                        : Localization.Get("session.loading_objects", loaded, total, Mathf.RoundToInt(progress * 100f));
                SetBoardLoadingProgress(progress * .95f, status);
            };
            _sessionLoadReadyHandler = () =>
            {
                if (_sessionReadyRoutine != null) StopCoroutine(_sessionReadyRoutine);
                _sessionReadyRoutine = StartCoroutine(CompleteJoinedSessionLoading());
            };
            _sessionLoadFailedHandler = ShowJoinedSessionLoadFailure;
            _sessionLoadDisconnectedHandler = () => ShowJoinedSessionLoadFailure(Localization.Get("session.loading_disconnected"));
            network.OnSnapshotLoadProgress += _sessionLoadProgressHandler;
            network.OnSnapshotReady += _sessionLoadReadyHandler;
            network.OnSnapshotLoadFailed += _sessionLoadFailedHandler;
            network.OnDisconnected += _sessionLoadDisconnectedHandler;
        }

        private IEnumerator CompleteJoinedSessionLoading()
        {
            // Joining clients also retain their own local replay after the initial
            // snapshot has finished loading. Do not restart on a repeated ready event.
            if (!(SessionRecorder.Instance?.IsRecording ?? false))
                StartLocalReplayRecording(F("Online session", "在线会话") + " " +
                    (_sessionLoadingNetwork != null ? _sessionLoadingNetwork.RoomCode : ""));
            SetBoardLoadingProgress(1f, Localization.Get("session.loading_success"));
            if (_boardLoadingSpinner != null) _boardLoadingSpinner.SetActive(false);
            ClearJoinedSessionLoadingHandlers();
            if (_sandboxUI != null) _sandboxUI.SetActive(true);
            UpdateRoomCodeDisplay();
            yield return FadeBoardLoadingOverlay(0f, 0.18f);
            HideBoardLoadingOverlay();
            _sessionReadyRoutine = null;
        }

        private void ShowJoinedSessionLoadFailure(string reason)
        {
            if (!string.IsNullOrWhiteSpace(reason))
                Debug.LogWarning("[Session] Join failed while loading snapshot: " + reason);
            if (_sessionReadyRoutine != null)
            {
                StopCoroutine(_sessionReadyRoutine);
                _sessionReadyRoutine = null;
            }
            ClearJoinedSessionLoadingHandlers();
            if (_boardLoadingTitleTxt != null)
                _boardLoadingTitleTxt.text = Localization.Get("session.loading_failed_title");
            if (_boardLoadingStatusTxt != null)
                _boardLoadingStatusTxt.text = Localization.Get("session.loading_failed");
            if (_boardLoadingProgressFill != null)
                _boardLoadingProgressFill.color = new Color(0.86f, 0.30f, 0.28f, 1f);
            if (_boardLoadingSpinner != null) _boardLoadingSpinner.SetActive(false);
            if (_boardLoadingGroup != null) _boardLoadingGroup.interactable = true;
            if (_boardLoadingCard == null || _boardLoadingActionButton != null) return;
            _boardLoadingActionButton = CreateMenuButton(_boardLoadingCard, "Btn_ReturnFromFailedSession",
                Localization.Get("session.loading_return"), new Vector2(0.24f, 0.08f),
                new Vector2(0.76f, 0.25f), new Color(0.05f, 0.47f, 0.43f, 1f));
            _boardLoadingActionButton.onClick.AddListener(() =>
            {
                HideBoardLoadingOverlay();
                ReturnToMenu();
            });
        }

        private void ClearJoinedSessionLoadingHandlers()
        {
            if (_sessionLoadingNetwork != null)
            {
                if (_sessionLoadProgressHandler != null)
                    _sessionLoadingNetwork.OnSnapshotLoadProgress -= _sessionLoadProgressHandler;
                if (_sessionLoadReadyHandler != null)
                    _sessionLoadingNetwork.OnSnapshotReady -= _sessionLoadReadyHandler;
                if (_sessionLoadFailedHandler != null)
                    _sessionLoadingNetwork.OnSnapshotLoadFailed -= _sessionLoadFailedHandler;
                if (_sessionLoadDisconnectedHandler != null)
                    _sessionLoadingNetwork.OnDisconnected -= _sessionLoadDisconnectedHandler;
            }
            _sessionLoadingNetwork = null;
            _sessionLoadProgressHandler = null;
            _sessionLoadReadyHandler = null;
            _sessionLoadFailedHandler = null;
            _sessionLoadDisconnectedHandler = null;
        }

        private void SetBoardLoadingProgress(float progress01, string status)
        {
            if (_boardLoadingStatusTxt != null && !string.IsNullOrEmpty(status))
                _boardLoadingStatusTxt.text = status;
            if (_boardLoadingProgressFill == null) return;
            float p = Mathf.Clamp01(progress01);
            var fillRT = _boardLoadingProgressFill.rectTransform;
            fillRT.anchorMin = Vector2.zero;
            fillRT.anchorMax = new Vector2(p, 1f);
            fillRT.offsetMin = Vector2.zero;
            fillRT.offsetMax = Vector2.zero;
        }

        private IEnumerator FadeBoardLoadingOverlay(float targetAlpha, float duration)
        {
            if (_boardLoadingGroup == null) yield break;
            float start = _boardLoadingGroup.alpha;
            float t = 0f;
            duration = Mathf.Max(0.01f, duration);
            while (t < duration)
            {
                if (_boardLoadingGroup == null) yield break;
                t += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(t / duration);
                float ease = 1f - Mathf.Pow(1f - u, 3f);
                _boardLoadingGroup.alpha = Mathf.Lerp(start, targetAlpha, ease);
                yield return null;
            }
            _boardLoadingGroup.alpha = targetAlpha;
        }

        private void HideBoardLoadingOverlay()
        {
            if (_boardLoadingOverlay != null)
            {
                _boardLoadingOverlay.SetActive(false);
                if (Application.isPlaying) Destroy(_boardLoadingOverlay);
                else DestroyImmediate(_boardLoadingOverlay);
                _boardLoadingOverlay = null;
            }
            _boardLoadingGroup = null;
            _boardLoadingProgressFill = null;
            _boardLoadingStatusTxt = null;
            _boardLoadingCard = null;
            _boardLoadingThumb = null;
            _boardLoadingSpinner = null;
            _boardLoadingTitleTxt = null;
            _boardLoadingActionButton = null;
        }

        private void ShowSandboxExitConfirmation(Action confirmed)
        {
            var box = WorkspaceDialog(Localization.Get("exit.title"), 395, 207, false, centerOnPhone: true);
            var dialog = _clientDialog;
            string board = _currentBoardName;
            int epoch = LocalAccountStorage.Epoch;
            RaiseAboveSandboxToolbar(dialog);
            var message = ClientText(box, Localization.Get("exit.confirm"), 16, 0, 0, 1, 0, EntryMuted);
            message.enableWordWrapping = true;
            WorkspaceLayout.Top(message.transform, 0, 1, 58, 78, 18, 18);
            var cancel = WorkspaceAction(box, Localization.Get("dialog.cancel"), CloseClientDialog);
            var exit = WorkspaceAction(box, Localization.Get("tool.exit"), () =>
            {
                if (dialog == null || _clientDialog != dialog) return;
                CloseClientDialog();
                if (epoch != LocalAccountStorage.Epoch || board != _currentBoardName) return;
                confirmed?.Invoke();
            }, true);
            WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 16, 46, 18, 5);
            WorkspaceLayout.Bottom(exit.transform, .5f, 1, 16, 46, 5, 18);
        }

        private static void RaiseAboveSandboxToolbar(GameObject dialog)
        {
            // Sandbox toolbar controls have their own canvas at order 50.
            var canvas = dialog.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = 60;
            dialog.AddComponent<GraphicRaycaster>();
        }

        private void OpenSandboxExit()
        {
            RequestGamePaneNavigation(() =>
            {
                if (!string.IsNullOrEmpty(_runningTestId)) ReturnToMenu();
                else if (_hostingRecovery != null) ConfirmHostedSessionEnd(_hostingRecovery);
                else ShowSandboxExitConfirmation(ReturnToMenu);
            });
        }

        private void ReturnToMenu()

        {
            if (!string.IsNullOrEmpty(_runningTestId))
            {
                if (_finishTestRequested) return;
                var box = WorkspaceDialog(F("End this test?", "结束测试？"), 404, 219, false, centerOnPhone: true);
                RaiseAboveSandboxToolbar(_clientDialog);
                var message = ClientText(box, F("Leaving submits your current sandtray and ends this test. The timer keeps running.",
                    "离开将提交当前沙盘并结束测试。计时仍会继续。"), 16, 0, 0, 1, 0, EntryMuted);
                message.enableWordWrapping = true;
                WorkspaceLayout.Top(message.transform, 0, 1, 58, 88, 18, 18);
                var cancel = WorkspaceAction(box, F("Continue test", "继续测试"), CloseClientDialog);
                var exit = WorkspaceAction(box, F("Submit and exit", "提交并退出"), RequestScheduledTestSubmission, true);
                exit.GetComponent<Image>().color = WorkspaceDanger;
                WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 16, 46, 18, 5);
                WorkspaceLayout.Bottom(exit.transform, .5f, 1, 16, 46, 5, 18);
                return;
            }
            LeaveSandbox();
        }

        private void LeaveSandbox(bool finalTestSaved = false, bool showEndedSchedules = false)
        {
            ClearJoinedSessionLoadingHandlers();
            // Keep the board open if persistence fails; do not silently discard this session.
            if (!finalTestSaved && _currentBoardName != null && SessionManager.Instance != null &&
                SessionManager.Instance.AutoSaveActive && !SessionManager.Instance.TrySaveCurrentBoard())
            {
                ShowLockedFeatureDialog(Localization.Get("save.failed"), "save.title", false);
                return;
            }
            if (_enterSandboxRoutine != null)
            {
                StopCoroutine(_enterSandboxRoutine);
                _enterSandboxRoutine = null;
            }
            HideBoardLoadingOverlay();
            CancelGuestRecovery();

            _pendingHostMode = HostMode.None;
            _pendingScheduleStartId = null;
            _hostingRecovery = _resumingHost = null;
            UpdateHostingExitButton();

            // Exit walk mode if active
            if (WalkModeController.Instance != null && WalkModeController.Instance.IsActive)
                GameManager.Instance.SetToolMode(ToolMode.None);

            // Auto-save current board + thumbnail
            if (_currentBoardName != null)
            {
                try { ScreenshotManager.Instance?.SaveThumbnail(_currentBoardName); }
                catch (Exception ex) { Debug.LogWarning("[Session] Preview save failed: " + ex.GetType().Name); }
            }
            SessionManager.Instance?.EndAutoSave();
            if (SessionManager.Instance != null) SessionManager.Instance.CurrentBoardName = null;
            _currentBoardName = null;

            // Capture replay preview while the sandbox is still visible
            var recorder = SessionRecorder.Instance;
            string sandlogPath = (recorder != null && recorder.IsRecording) ? recorder.CurrentFilePath : null;
            if (!string.IsNullOrEmpty(sandlogPath))
                TrySaveReplayPreview(sandlogPath);

            // Leaving preserves the schedule so both participants can reconnect.
            PauseActiveScheduledSession();

            // Disconnect from network if online
            NetworkBootstrapper.Instance?.Disconnect();
            LeaveAgoraSession();


            ClearHostingWarningAfterBoardExit();

            // Finalize the .sandlog (if any)
            SessionRecorder.Instance?.StopRecording();

            // Drop orphan preview if the recording was discarded as too short
            if (!string.IsNullOrEmpty(sandlogPath) && !File.Exists(sandlogPath))
                ScreenshotManager.DeleteReplayPreview(sandlogPath);

            CloseClientDialog();
            if (showEndedSchedules && BackendClient.Instance.IsLoggedIn)
            {
                _scheduleOffset = 0;
                _scheduleFilter = 2;
                _activeHomeNav = "schedules";
            }
            else if (_activeHomeNav == "multiplayer")
                _activeHomeNav = "home";
            ShowMainMenu();
        }

        private static void TrySaveReplayPreview(string path, Action<string> save = null)
        {
            try
            {
                if (save != null) save(path);
                else ScreenshotManager.Instance?.SaveReplayPreview(path);
            }
            catch (Exception ex)
            {
                // A preview is optional; the board has already been persisted.
                Debug.LogWarning("[Session] Replay preview failed: " + ex.GetType().Name);
            }
        }

        // ======================= Network UI =======================

        private bool RequireMultiplayerAccount(System.Action resume)
        {
            if (BackendClient.Instance != null && BackendClient.Instance.IsLoggedIn && !BackendClient.Instance.RequiresSignIn) return true;
            OpenLoginScreen(() =>
            {
                if (this != null && BackendClient.Instance != null && BackendClient.Instance.IsLoggedIn)
                    resume?.Invoke();
            });
            return false;
        }

        private void ShowHostPanel()
        {
            if (!RequireMultiplayerAccount(ShowHostPanel)) return;
            if (_networkPanel != null) Destroy(_networkPanel);
            _networkPanel = new GameObject("HostPanel");
            _networkPanel.transform.SetParent(_safeArea.transform, false);
            _networkPanel.AddComponent<Image>().color = HomeBg;
            StretchFull(_networkPanel);
            bool embedded = TryEmbedNetworkPanelInHome(_networkPanel);
            var root = _networkPanel.transform;
            var hostPanel = _networkPanel;

            RectTransform Card(string name,float x,float w)
            {
                var card=ClientRect(root,name,x,.08f,w,.85f);
                var image=card.gameObject.AddComponent<Image>();image.color=HomeCard;
                ApplyHomeRoundedCorners(image,12f);
                var border=card.gameObject.AddComponent<Outline>();border.effectColor=HomeCardBorder;border.effectDistance=new Vector2(1,-1);
                return card;
            }
            var chooser=Card("ChooseBoard",.02f,.57f);
            var setup=Card("SessionSetup",.61f,.37f);
            ClientText(chooser,F("Choose a board", "选择沙盘"),21,.04f,.88f,.64f,.09f,HomeText).fontStyle=FontStyles.Bold;
            ClientText(setup,F("Session setup", "会话设置"),21,.06f,.88f,.88f,.09f,HomeText).fontStyle=FontStyles.Bold;
            ClientButton(chooser,F("+ New board", "+ 新建沙盘"),.73f,.885f,.23f,.075f,()=>
            {
                if (!RequireMultiplayerAccount(ShowHostPanel)) return;
                Destroy(_networkPanel);_networkPanel=null;_pendingHostMode=HostMode.None;
                ShowNewBoardDialog("",hostOnline:true);
            },true);
            var search=ClientInput(chooser,"",Localization.Get("menu.search_boards"),.04f,.775f,.65f,.08f,100);
            var list=ClientScroll(chooser,"Boards",.02f,.025f,.96f,.72f);
            list.parent.GetComponent<Image>().color=HomeCard;
            var sessions=SessionManager.Instance?.GetSavedSessions();
            sessions?.Sort((a,b)=>string.Compare(b.ModifiedAt,a.ModifiedAt,StringComparison.Ordinal));
            string selected=sessions!=null && sessions.Count>0?sessions[0].SessionName:null;
            bool sortByName=false;
            var preview=ClientRect(setup,"SelectedThumbnail",.06f,.635f,.38f,.24f).gameObject.AddComponent<Image>();
            preview.preserveAspect=true;
            ClientText(setup,F("Selected board", "已选沙盘"),12,.48f,.77f,.46f,.05f,HomeMuted);
            var selectedName=ClientText(setup,"",18,.48f,.66f,.46f,.11f,HomeText);selectedName.fontStyle=FontStyles.Bold;
            var separator=ClientRect(setup,"Separator",.06f,.61f,.88f,.002f);separator.gameObject.AddComponent<Image>().color=HomeCardBorder;
            ClientText(setup,F("Editing mode", "编辑模式"),14,.06f,.535f,.88f,.055f,HomeText);
            var mode=ClientButton(setup,Localization.Get(_hostTherapistMode?"host.client_edits":"host.i_edit"),.06f,.425f,.88f,.095f,()=>{});
            AddSwitchIndicator(mode);
            var modeDescription=ClientText(setup,Localization.Get(_hostTherapistMode?"host.client_edits_desc":"host.therapist_mode_desc"),12,.06f,.305f,.88f,.10f,HomeMuted);
            mode.onClick.AddListener(()=>
            {
                _hostTherapistMode=!_hostTherapistMode;
                mode.GetComponentInChildren<TextMeshProUGUI>().text=Localization.Get(_hostTherapistMode?"host.client_edits":"host.i_edit");
                modeDescription.text=Localization.Get(_hostTherapistMode?"host.client_edits_desc":"host.therapist_mode_desc");
            });
            var start=ClientButton(setup,F("Start session", "开始会话"),.06f,.11f,.88f,.10f,()=>
            {
                if(selected==null || hostPanel==null || _networkPanel!=hostPanel)return;
                if(!RequireMultiplayerAccount(ShowHostPanel))return;
                _pendingHostMode=HostMode.Cloud;
                Destroy(_networkPanel);_networkPanel=null;
                EnterSandbox(selected,isNew:false);
            },true);
            var startHint=ClientText(setup,"",11,.06f,.04f,.88f,.055f,HomeMuted);
            startHint.alignment=TextAlignmentOptions.Center;
            void Render()
            {
                ClearClientChildren(list);
                selectedName.text=selected??F("Choose a board", "选择沙盘");
                preview.sprite=selected==null?null:ScreenshotManager.LoadThumbnail(selected);
                preview.color=preview.sprite==null?HomeTeal:Color.white;
                start.interactable=selected!=null;
                startHint.text=selected==null ? F("Choose or create a board to start.", "选择或新建沙盘以开始会话。")
                    : F("Create the room, then share its code.", "创建房间后，分享房间码。");
                int count=0;
                if(sessions!=null)foreach(var entry in sessions)
                {
                    if(entry.SessionName.IndexOf(search.text.Trim(),StringComparison.CurrentCultureIgnoreCase)<0)continue;
                    count++;
                    string board=entry.SessionName;
                    var row=ClientRow(list,"Board "+board,64);
                    var image=row.GetComponent<Image>();image.color=board==selected?WorkspaceSelection:HomeCard;
                    var thumb=ClientRect(row,"Thumbnail",0,.08f,0,.84f);
                    thumb.pivot=new Vector2(0,.5f);thumb.anchoredPosition=new Vector2(6,0);thumb.sizeDelta=new Vector2(58,0);
                    var photo=thumb.gameObject.AddComponent<Image>();photo.sprite=ScreenshotManager.LoadThumbnail(board);photo.preserveAspect=true;photo.color=photo.sprite==null?HomeTeal:Color.white;
                    var name=ClientText(row,board,15,0,.45f,1,.48f,HomeText);name.rectTransform.offsetMin=new Vector2(76,0);name.rectTransform.offsetMax=new Vector2(-36,0);name.enableWordWrapping=false;
                    string date=DateTime.TryParse(entry.ModifiedAt,out var dt)?dt.ToLocalTime().ToString("g",Localization.Culture):"";
                    var modified=ClientText(row,date,11,0,.1f,1,.3f,HomeMuted);modified.rectTransform.offsetMin=new Vector2(76,0);modified.rectTransform.offsetMax=new Vector2(-36,0);
                    var radio=ClientRect(row,"Selection",1,.5f,0,0);radio.anchoredPosition=new Vector2(-20,0);radio.sizeDelta=new Vector2(18,18);
                    var ring=radio.gameObject.AddComponent<Image>();ring.sprite=SessionAvatars.Circle();ring.color=board==selected?HomePrimary:HomeMuted;
                    var inner=ClientRect(radio,"Inner",.1f,.1f,.8f,.8f).gameObject.AddComponent<Image>();inner.sprite=SessionAvatars.Circle();inner.color=image.color;
                    if(board==selected){var dot=ClientRect(radio,"Dot",.25f,.25f,.5f,.5f).gameObject.AddComponent<Image>();dot.sprite=SessionAvatars.Circle();dot.color=HomePrimary;}
                    var button=row.gameObject.AddComponent<Button>();button.targetGraphic=image;button.onClick.AddListener(()=>{selected=board;Render();});
                }
                if(count==0)ClientText(ClientRow(list,"Empty",70),F("No boards found. Create a new board or change your search.", "未找到沙盘，请新建沙盘或修改搜索。"),13,.04f,0,.92f,1,HomeMuted);
            }
            var sort=ClientButton(chooser,Localization.Get("menu.sort_updated"),.71f,.775f,.25f,.08f,()=>{});
            AddSwitchIndicator(sort);
            sort.onClick.AddListener(()=>
            {
                sortByName=!sortByName;
                sessions?.Sort((a,b)=>sortByName?string.Compare(a.SessionName,b.SessionName,StringComparison.CurrentCultureIgnoreCase):string.Compare(b.ModifiedAt,a.ModifiedAt,StringComparison.Ordinal));
                sort.GetComponentInChildren<TextMeshProUGUI>().text=Localization.Get(sortByName?"menu.sort_name":"menu.sort_updated");Render();
            });
            search.onValueChanged.AddListener(_=>Render());Render();
            var join=ClientButton(root,F("Have a room code? Join a session", "已有房间码？加入会话"),.25f,.01f,.50f,.06f,ShowJoinPanel);
            join.GetComponent<Image>().color=Color.clear;join.GetComponentInChildren<TextMeshProUGUI>().color=HomePrimary;
            if(!embedded)ClientButton(root,Localization.Get("dialog.cancel"),.02f,.01f,.18f,.06f,()=>{Destroy(_networkPanel);_networkPanel=null;});
        }

        private void AddSwitchIndicator(Button button)
        {
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            label.rectTransform.offsetMax -= new Vector2(18, 0);
            var rect = ClientRect(button.transform, "SwitchIndicator", 1, .5f, 0, 0);
            rect.anchoredPosition = new Vector2(-13, 0);
            rect.sizeDelta = new Vector2(15, 15);
            var glyph = rect.gameObject.AddComponent<RecordSearchGlyph>();
            glyph.Icon = RecordSearchGlyph.Kind.Switch;
            glyph.color = SandtrayActionButton.Ink(HomeIsLight);
            glyph.raycastTarget = false;
        }

        private static void SetScanButtonIcon(Button button)
        {
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null) label.gameObject.SetActive(false);
            var icon = new GameObject("ScanIcon", typeof(RectTransform));
            icon.transform.SetParent(button.transform, false);
            var rt = icon.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(28, 28);
            void Stroke(float x, float y, float width, float height)
            {
                var part = new GameObject("Stroke", typeof(RectTransform), typeof(Image));
                part.transform.SetParent(icon.transform, false);
                var rect = part.GetComponent<RectTransform>();
                rect.anchorMin = rect.anchorMax = Vector2.zero;
                rect.pivot = Vector2.zero;
                rect.anchoredPosition = new Vector2(x, y);
                rect.sizeDelta = new Vector2(width, height);
                part.GetComponent<Image>().raycastTarget = false;
            }
            foreach (float x in new[] { 0f, 20f })
                foreach (float y in new[] { 0f, 20f })
                {
                    Stroke(x, y == 0 ? 0 : 25, 8, 3);
                    Stroke(x == 0 ? 0 : 25, y, 3, 8);
                }
            Stroke(6, 12.5f, 16, 3);
        }

        internal static bool IsValidJoinRoomCode(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length < 4 || code.Length > 6) return false;
            foreach (char c in code)
                if (!(c >= 'A' && c <= 'Z') && !(c >= '0' && c <= '9')) return false;
            return true;
        }

        private void ShowJoinPanel() => ShowJoinPanel(false);

        private void ShowJoinPanel(bool scanImmediately)
        {
            if (!BackendClient.Instance.CanUseCloudSession && CompactWorkspace)
            {
                var gate = WorkspaceDialog(F("Sign in to join", "登录后加入会话"), 388, 207, false, centerOnPhone: true);
                var signInHint = ClientText(gate, F("Sign in to enter a room code or scan a QR code.", "登录后继续输入房间码或扫描二维码。"),
                    16, 0, 0, 1, 0, EntryMuted);
                signInHint.enableWordWrapping = true;
                WorkspaceLayout.Top(signInHint.transform, 0, 1, 59, 76, 18, 18);
                var goBack = WorkspaceAction(gate, Localization.Get("dialog.cancel"), CloseClientDialog);
                var signIn = WorkspaceAction(gate, F("Sign in", "登录"), () =>
                {
                    CloseClientDialog();
                    if (RequireMultiplayerAccount(() => ShowJoinPanel(scanImmediately))) ShowJoinPanel(scanImmediately);
                }, true);
                WorkspaceLayout.Bottom(goBack.transform, 0, .5f, 16, 46, 18, 5);
                WorkspaceLayout.Bottom(signIn.transform, .5f, 1, 16, 46, 5, 18);
                return;
            }
            if (!RequireMultiplayerAccount(() => ShowJoinPanel(scanImmediately))) return;
            if (_networkPanel != null) RemoveEntryView((RectTransform)_networkPanel.transform);

            var overlay = ClientRect(_safeArea.transform, "JoinPanel", 0, 0, 1, 1);
            _networkPanel = overlay.gameObject;
            var backdrop = overlay.gameObject.AddComponent<Image>();
            backdrop.color = new Color(0, 0, 0, HomeIsLight ? .42f : .64f);
            var card = ClientRect(overlay, "Card", 0, 0, 1, 1);
            StylePopupSurface(card.gameObject.AddComponent<Image>());

            var title = ClientText(card, F("Enter room code", "输入房间码"), 21, 0, 0, 1, 0, EntryInk);
            title.fontStyle = FontStyles.Bold;
            var handle = ClientRect(card, "SheetHandle", .5f, 1, 0, 0);
            EntryFill(handle, EntryLine, rounded: true).raycastTarget = false;
            var roomInput = ClientInput(card, "", F("Room code", "房间码"), 0, 0, 1, 0, 6);
            roomInput.name = "RoomCodeInput";
            roomInput.contentType = TMP_InputField.ContentType.Alphanumeric;
            roomInput.lineType = TMP_InputField.LineType.SingleLine;
            roomInput.textComponent.richText = false;
            StyleWorkspaceTextField(roomInput);
            roomInput.textComponent.fontSize = 19;
            var fieldBorder = roomInput.GetComponent<Outline>() ?? roomInput.gameObject.AddComponent<Outline>();
            fieldBorder.effectDistance = new Vector2(1, -1);
            roomInput.textViewport.offsetMax = new Vector2(-76, roomInput.textViewport.offsetMax.y);

            string hint = F("4–6 letters or numbers", "4–6 位字母或数字");
            var status = ClientText(card, hint, 14, 0, 0, 1, 0, EntryMuted);
            status.name = "CloudStatus";
            status.enableWordWrapping = true;
            var join = ClientButton(card, F("Join session", "加入会话"), 0, 0, 1, 0, null, true);
            join.name = "Btn_CloudJoin";
            var scan = ClientButton(card, F("Scan QR code", "扫描二维码"), 0, 0, 1, 0, null);
            scan.name = "Btn_ScanQR";
            var paste = ClientButton(card, F("Paste", "粘贴"), 0, 0, 1, 0, null);
            paste.name = "PasteRoomCode";
            var close = ClientButton(card, "×", 0, 0, 1, 0, null);
            close.name = "Close";
            var cancel = ClientButton(card, "dialog.cancel", 0, 0, 1, 0, null);
            cancel.name = "Btn_Cancel";
            foreach (var button in new[] { join, scan, paste, close, cancel })
                StyleWorkspaceAction(button, button == join);
            foreach (var button in new[] { paste, close, cancel })
            {
                button.GetComponent<Image>().color = Color.clear;
                button.GetComponent<Outline>().enabled = false;
            }
            paste.GetComponentInChildren<TMP_Text>().color = HomeIsLight ? WorkspaceAccent : new Color32(116, 220, 199, 255);
            close.GetComponentInChildren<TMP_Text>().fontSizeMax = 24;
            var scanLabel = scan.GetComponentInChildren<TMP_Text>();
            SetScanButtonIcon(scan);
            scanLabel.gameObject.SetActive(true);
            scanLabel.rectTransform.offsetMin += new Vector2(26, 0);
            var scanIcon = (RectTransform)scan.transform.Find("ScanIcon");
            scanIcon.anchorMin = scanIcon.anchorMax = new Vector2(.5f, .5f);
            scanIcon.anchoredPosition = new Vector2(Localization.UsesChinese ? -62 : -68, 0);
            scanIcon.localScale = Vector3.one * .68f;
            foreach (var stroke in scanIcon.GetComponentsInChildren<Image>()) stroke.color = EntryInk;
            var progress = AddHomeIconGraphic(join.transform, "refresh", Vector2.zero, Vector2.one, Color.white);
            var progressRect = progress.rectTransform;
            progressRect.anchorMin = progressRect.anchorMax = new Vector2(.5f, .5f);
            progressRect.sizeDelta = new Vector2(18, 18);
            progressRect.anchoredPosition = new Vector2(-66, 0);
            progress.gameObject.AddComponent<LoadingSpinner>();

            bool busy = false;
            string error = "";
            GameObject activeScanner = null;
            NetworkBootstrapper attempt = null;
            Action connected = null, disconnected = null;
            var joinLabel = join.GetComponentInChildren<TMP_Text>();
            bool Current() => overlay != null && overlay.gameObject == _networkPanel;
            void Refresh()
            {
                var danger = HomeIsLight ? new Color32(157, 54, 38, 255) : new Color32(255, 168, 148, 255);
                bool failed = !string.IsNullOrEmpty(error);
                status.text = failed ? error : hint;
                status.color = failed ? danger : EntryMuted;
                fieldBorder.effectColor = failed ? danger : roomInput.isFocused ? EntryPrimary : EntryLine;
                roomInput.readOnly = busy;
                join.interactable = !busy && IsValidJoinRoomCode(roomInput.text);
                join.GetComponent<Image>().color = join.interactable || busy ? WorkspaceAccent : EntryLine;
                joinLabel.text = busy ? Localization.Get("join.joining") : failed ? F("Retry", "重试") : F("Join session", "加入会话");
                progress.gameObject.SetActive(busy);
                paste.interactable = scan.interactable = !busy;
                cancel.gameObject.SetActive(busy);
            }
            void Detach()
            {
                if (attempt != null)
                {
                    attempt.OnConnected -= connected;
                    attempt.OnDisconnected -= disconnected;
                }
                attempt = null;
            }
            overlay.gameObject.AddComponent<FriendViewLifetime>().Released = Detach;

            void Close()
            {
                if (!Current()) return;
                var pending = attempt;
                _networkPanel = null;
                Detach();
                if (activeScanner != null) Destroy(activeScanner);
                RemoveEntryView(overlay);
                if (busy) pending?.Disconnect();
            }
            overlay.gameObject.AddComponent<KeyboardFocusScope>().Configure(true, Close);
            close.onClick.AddListener(Close);
            cancel.onClick.AddListener(Close);

            void Submit()
            {
                if (!Current() || busy || !IsValidJoinRoomCode(roomInput.text)) return;
                if (!RequireMultiplayerAccount(Submit)) return;
                string code = roomInput.text;
                var network = NetworkBootstrapper.Instance;
                if (network == null)
                {
                    error = Localization.Get("join.room_not_found");
                    Refresh();
                    return;
                }
                busy = true;
                error = "";
                roomInput.DeactivateInputField();
                Refresh();
                CancelGuestRecovery();
                attempt = network;
                network.RequestedRole = PlayerRole.Observer;
                connected = () =>
                {
                    Detach();
                    if (!Current()) return;
                    busy = false;
                    Close();
                    _mainMenuPanel.SetActive(false);
                    if (_mainMenuBackground != null) _mainMenuBackground.SetActive(false);
                    _sandboxRoot.SetActive(true);
                    _sandboxUI.SetActive(false);
                    RememberGuestRecovery(network.RelayScheduledSessionId, network.RelayHostedSessionId, false);
                    BeginJoinedSessionLoading(network);
                    if (_networkCatalogItems == null) LoadCatalogFromAPI();
                };
                disconnected = () =>
                {
                    Detach();
                    if (!Current()) return;
                    busy = false;
                    error = BackendClient.Instance.RequiresSignIn
                        ? F("Your login expired. Please sign in again.", "登录已过期，请重新登录。")
                        : network.RelayJoinFailure ?? Localization.Get("join.room_not_found");
                    Refresh();
                };
                network.OnConnected += connected;
                network.OnDisconnected += disconnected;
                RememberSessionSignInRetry(Submit, () => Current() && network != null && !network.IsOnline && roomInput.text == code);
                network.StartClientRelay(RelayAddress, code, PlayerRole.Observer);
            }

            void ApplySharedCode(string value, bool autoJoin)
            {
                if (!Current() || busy) return;
                string code = (value ?? "").Trim().ToUpperInvariant();
                if (!IsValidJoinRoomCode(code))
                {
                    error = hint;
                    Refresh();
                    return;
                }
                roomInput.text = code;
                if (autoJoin) Submit();
            }

            join.onClick.AddListener(Submit);
            roomInput.onSubmit.AddListener(_ => Submit());
            roomInput.onValueChanged.AddListener(value =>
            {
                roomInput.SetTextWithoutNotify(value.ToUpperInvariant());
                error = "";
                Refresh();
            });
            roomInput.onSelect.AddListener(_ => Refresh());
            roomInput.onDeselect.AddListener(_ => Refresh());
            paste.onClick.AddListener(() => ApplySharedCode(GUIUtility.systemCopyBuffer, false));
            scan.onClick.AddListener(() =>
            {
                if (!Current() || busy || activeScanner != null) return;
                roomInput.DeactivateInputField();
                activeScanner = new GameObject("QRScanner");
                activeScanner.transform.SetParent(_canvasGo.transform, false);
                var scanner = activeScanner.AddComponent<QRCodeScannerOverlay>();
                scanner.OnCodeScanned = code => ApplySharedCode(code, true);
                scanner.Initialize();
            });

            overlay.gameObject.AddComponent<KeyboardAwareLayout>().Configure(roomInput, (size, keyboard) =>
            {
                bool phone = WorkspaceLayout.Compact(size);
                float unit = phone ? Mathf.Min(size.x / 390, Mathf.Max(.44f, (size.y - keyboard) / 310)) : 1;
                float height = 300 * unit;
                if (phone)
                {
                    WorkspaceLayout.BottomSheet(card, height);
                    card.offsetMin = new Vector2(0, keyboard);
                    card.offsetMax = new Vector2(0, keyboard + height);
                }
                else
                {
                    card.anchorMin = card.anchorMax = card.pivot = new Vector2(.5f, .5f);
                    card.anchoredPosition = Vector2.zero;
                    card.sizeDelta = new Vector2(Mathf.Min(440, size.x - 28), height);
                }

                float pad = 18 * unit;
                void Row(Transform child, float y, float h) =>
                    WorkspaceLayout.Top(child, 0, 1, y * unit, h * unit, pad, pad);
                WorkspaceLayout.Top(handle, .5f, .5f, 8 * unit, 4 * unit, -18 * unit, -18 * unit);
                handle.gameObject.SetActive(phone);
                WorkspaceLayout.Top(title.transform, 0, 1, 16 * unit, 44 * unit, pad, 62 * unit);
                WorkspaceLayout.Top(close.transform, 1, 1, 16 * unit, 44 * unit, -58 * unit, 14 * unit);
                Row(roomInput.transform, 68, 48);
                WorkspaceLayout.Top(paste.transform, 1, 1, 68 * unit, 48 * unit, -88 * unit, pad);
                Row(status.transform, 118, 32);
                Row(join.transform, 153, 48);
                Row(scan.transform, 211, 48);
                Row(cancel.transform, 260, 38);
            });
            Refresh();
            if (scanImmediately) scan.onClick.Invoke();
        }

        /// <summary>
        /// Apply a material color received from the network.
        /// Called by NetworkBootstrapper on client side.
        /// </summary>
        public void ApplyNetworkColor(string materialName, Color color)
        {
            switch (materialName)
            {
                case "Sand Color":
                    SetMaterialDisplayColor(_sandMaterial, color, "_Color0", "_Color", "_BaseColor");
                    break;
                case "Box Outer":
                    SetMaterialDisplayColor(_wallOuterMaterial, color, "_Color", "_BaseColor");
                    break;
                case "Box Inner":
                    SetMaterialDisplayColor(_wallInnerMaterial, color, "_Color", "_BaseColor");
                    break;
                case "Floor":
                    SetMaterialDisplayColor(_floorMaterial, color, "_Color", "_BaseColor");
                    break;
            }

            if (_colorRows.TryGetValue(materialName, out var row)) row.refresh(color);
        }

        // ======================= Reconnection UI =======================

        private GameObject _reconnectOverlay;
        private TMP_Text _reconnectTitle, _reconnectStatus;

        private void ShowReconnectOverlay(int attempt)
        {
            if (_reconnectOverlay == null)
            {
                var backdrop=ClientRect(_safeArea.transform,"ReconnectOverlay",0,0,1,1);
                _reconnectOverlay=backdrop.gameObject;
                var bg=backdrop.gameObject.AddComponent<Image>();
                bg.color=new Color(.015f,.03f,.035f,.48f);
                bg.raycastTarget=true;

                var card=ClientRect(backdrop,"ReconnectCard",.5f,.5f,0,0);
                card.pivot=new Vector2(.5f,.5f);
                card.sizeDelta=new Vector2(Mathf.Min(380f,Mathf.Max(240f,_safeArea.GetComponent<RectTransform>().rect.width-32f)),218f);
                StylePopupSurface(card.gameObject.AddComponent<Image>());

                var iconRect=ClientRect(card,"ReconnectIndicator",.07f,.69f,0,0);
                iconRect.sizeDelta=new Vector2(28,28);
                var icon=AddHomeIconGraphic(iconRect,"refresh",Vector2.zero,Vector2.one,HomePrimary);
                icon.gameObject.AddComponent<Sandplay.UI.LoadingSpinner>();
                _reconnectTitle=ClientText(card,"",20,.19f,.67f,.74f,.19f,HomeText);
                _reconnectTitle.fontStyle=FontStyles.Bold;
                _reconnectTitle.alignment=TextAlignmentOptions.MidlineLeft;
                _reconnectStatus=ClientText(card,"",14,.07f,.47f,.86f,.16f,HomeMuted);
                _reconnectStatus.alignment=TextAlignmentOptions.MidlineLeft;
                var hint=ClientText(card,F("You can stay here while we reconnect.","请稍候，我们正在尝试恢复连接。"),12,.07f,.32f,.86f,.12f,HomeMuted);
                hint.alignment=TextAlignmentOptions.MidlineLeft;
                var cancelBtn=ClientButton(card,"reconnect.return",.07f,.10f,.86f,.17f,()=>
                {
                    NetworkBootstrapper.Instance?.StopReconnection();
                    CancelGuestRecovery();
                    NetworkBootstrapper.Instance?.Disconnect();
                    if (!IsHomeMenuActive) ReturnToMenu();
                });
                cancelBtn.GetComponentInChildren<TMP_Text>().fontSize=14;
            }

            var message=Localization.Get("reconnect.message",attempt).Split('\n');
            if(_reconnectTitle!=null)_reconnectTitle.text=message[0];
            if(_reconnectStatus!=null)_reconnectStatus.text=message.Length>1?message[1]:message[0];
            _reconnectOverlay.SetActive(true);
            _reconnectOverlay.transform.SetAsLastSibling();
        }

        private void ShowRecoveryStatus(string key)
        {
            ShowReconnectOverlay(1);
            if (_reconnectTitle != null) _reconnectTitle.text = Localization.Get("recovery.interrupted");
            if (_reconnectStatus != null) _reconnectStatus.text = Localization.Get(key);
        }

        private void HideReconnectOverlay()
        {
            if (_reconnectOverlay != null)
                _reconnectOverlay.SetActive(false);
        }

        private System.Collections.IEnumerator StoreFrameMaterialsAfterStart(SandboxFrame frame)
        {
            yield return null; // Wait one frame for frame.Start() to build walls
            _wallOuterMaterial = frame.OuterWallMaterial;
            _wallInnerMaterial = frame.InnerPanelMaterial;
            _floorMaterial = frame.FloorMaterial;
        }

    }
}
