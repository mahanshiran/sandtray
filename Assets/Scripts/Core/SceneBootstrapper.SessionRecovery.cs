using System;
using System.Collections;
using System.IO;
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
        [Serializable]
        private sealed class HostedRecoveryState { public string state, room_code; }

        private SessionRecoveryEntry _hostingRecovery, _resumingHost, _guestRecovery;
        private Coroutine _guestReconnect;
        private Action _recoveryTransportCleanup;
        private bool _recoveryEnding, _resumeRequestBusy;
        private int _recoveryGeneration;
        private double _nextHomeRecoveryCheck;
        private int _homeRecoveryEpoch = -1;
        private TextMeshProUGUI _sandboxExitLabel;
        private RectTransform _sandboxHistoryToolbar;

        private SessionRecoveryStore RecoveryStore()
        {
            var backend = BackendClient.Instance;
            if (backend == null || !backend.IsLoggedIn || backend.UserId <= 0) return null;
            return new SessionRecoveryStore(LocalAccountStorage.Root, AccountRegion.Current,
                backend.UserId, LocalAccountStorage.CaptureGuard());
        }

        private SessionRecoveryEntry SavedRecovery(bool host, string scheduleId = null, bool immediateOnly = false)
        {
            try { return RecoveryStore()?.Read().FirstOrDefault(item => item.Host == host &&
                (!immediateOnly || !item.Scheduled) && (scheduleId == null || (item.Scheduled && item.Id == scheduleId))); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
            { return null; }
        }

        private void StoreRecovery(SessionRecoveryEntry item)
        {
            try { RecoveryStore()?.Save(item); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
            { Debug.LogWarning("[Session] Could not save the recovery entry: " + e.GetType().Name); }
        }

        private void RemoveRecovery(SessionRecoveryEntry item)
        {
            if (item == null) return;
            try { RecoveryStore()?.Remove(item); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
            { Debug.LogWarning("[Session] Could not remove the recovery entry: " + e.GetType().Name); }
            _nextHomeRecoveryCheck = 0;
        }

        private void PrepareHostRecovery(string boardName)
        {
            var backend = BackendClient.Instance;
            _hostingRecovery = null;
            var resumed = _resumingHost;
            _resumingHost = null;
            bool scheduled = !string.IsNullOrEmpty(_pendingScheduleStartId);
            if (!scheduled && (!backend.IsTherapistAccount || backend.IsOrganizationTherapist ||
                !string.IsNullOrEmpty(backend.ActiveHostingOrganizationId) ||
                !string.IsNullOrEmpty(SessionManager.Instance.CurrentOrganizationId))) return;
            var store = RecoveryStore();
            if (store == null) return;
            var entry = resumed ?? new SessionRecoveryEntry
            {
                Id = scheduled ? _pendingScheduleStartId : Guid.NewGuid().ToString("D"),
                Scheduled = scheduled,
                Host = true,
                TherapistMode = _hostTherapistMode,
                OrganizationId = backend.ActiveHostingOrganizationId
            };
            entry.BoardName = boardName;
            entry.BoardHistoryId = SessionManager.Instance.LoadSessionData(boardName)?.BoardHistoryId;
            store.Save(entry);
            _hostingRecovery = entry;
            UpdateHostingExitButton();
        }

        private void UpdateHostingExitButton()
        {
            if (_sandboxExitLabel == null) return;
            bool hosted = _hostingRecovery != null;
            _sandboxExitLabel.text = Localization.Get(hosted ? "recovery.end" : "tool.exit");
            var exit = (RectTransform)_sandboxExitLabel.transform.parent;
            float textWidth = _sandboxExitLabel.GetPreferredValues(_sandboxExitLabel.text).x;
            float width = Mathf.Max(hosted ? 108f : 50f, Mathf.Ceil(textWidth + 16f));
            exit.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            if (_sandboxHistoryToolbar == null) return;
            _sandboxHistoryToolbar.anchoredPosition = exit.anchoredPosition + new Vector2(width + 4, 0);
            PositionScheduledTestSubmitButton(_sandboxHistoryToolbar);
        }

        private void RememberGuestRecovery(string scheduleId, string hostedId, bool watchOnly)
        {
            string id = scheduleId ?? hostedId;
            _guestRecovery = Guid.TryParseExact(id, "D", out _) ? new SessionRecoveryEntry
            {
                Id = id, Scheduled = scheduleId != null, WatchOnly = watchOnly, Connected = true
            } : null;
            if (_guestRecovery != null) StoreRecovery(_guestRecovery);
        }

        private void ReadRecoveryState(SessionRecoveryEntry entry, Action<string, string> success, Action<string> error)
        {
            var backend = BackendClient.Instance;
            if (entry.Scheduled)
                backend.Schedules(entry.Id + "/", null, json =>
                {
                    var item = JsonUtility.FromJson<ScheduledSession>(json);
                    if (item == null || item.id != entry.Id || item.kind != "online") { error("Invalid session response."); return; }
                    bool ended = ScheduleHasEnded(item, DateTimeOffset.Now) || item.status == "cancelled" ||
                        item.status == "declined" || item.status == "expired";
                    string state = ended ? "ended" : item.status == "accepted" ? "ready_to_host" :
                        IsValidJoinRoomCode(item.room_code) ? "live" : "interrupted";
                    success(state, item.room_code);
                }, error);
            else
                backend.HostedSessions(entry.Id, false, json =>
                {
                    var state = JsonUtility.FromJson<HostedRecoveryState>(json);
                    if (state == null || string.IsNullOrEmpty(state.state)) { error("Invalid session response."); return; }
                    success(state.state, state.room_code);
                }, error);
        }

        private void ResumeHost(SessionRecoveryEntry entry)
        {
            if (_resumeRequestBusy || _recoveryEnding || !RequireMultiplayerAccount(() => ResumeHost(entry))) return;
            _resumeRequestBusy = true;
            var loading = BeginUiOperation(F("Checking session…", "正在检查会话…"), 20f, () => _resumeRequestBusy = false);
            ReadRecoveryState(entry, (state, _) =>
            {
                if (!CompleteUiOperation(loading)) return;
                _resumeRequestBusy = false;
                if (state == "ended")
                {
                    RemoveRecovery(entry);
                    RefreshRecoveryHome();
                    ShowLockedFeatureDialog(Localization.Get("recovery.start_another"), "recovery.ended_title", offerUpgrade: false);
                }
                else if (state == "live")
                    ShowLockedFeatureDialog(Localization.Get("recovery.wait_to_resume"), "recovery.already_live_title", offerUpgrade: false);
                else
                    ReopenHostBoard(entry);
            }, error =>
            {
                if (!CompleteUiOperation(loading)) return;
                _resumeRequestBusy = false;
                if (!entry.Scheduled && !entry.Connected && (error == "Not found." || error == "HTTP 404"))
                    ReopenHostBoard(entry);
                else ShowLockedFeatureDialog(error, "recovery.resume_failed_title", offerUpgrade: false);
            });
        }

        private void ReopenHostBoard(SessionRecoveryEntry entry)
        {
            var manager = SessionManager.Instance;
            if (manager?.AutoSaveActive == true && !manager.TrySaveCurrentBoard())
            {
                ShowLockedFeatureDialog(Localization.Get("save.failed"), "recovery.resume_failed_title", offerUpgrade: false);
                return;
            }
            bool Matches(string board)
            {
                var data = string.IsNullOrEmpty(board) ? null : manager?.LoadSessionData(board);
                return data != null && (string.IsNullOrEmpty(entry.BoardHistoryId) || data.BoardHistoryId == entry.BoardHistoryId);
            }
            string boardName = Matches(entry.BoardName) ? entry.BoardName : null;
            if (boardName == null && !string.IsNullOrEmpty(entry.BoardHistoryId))
                boardName = manager?.GetSavedSessions().Select(board => board.SessionName).FirstOrDefault(Matches);
            if (boardName == null)
            {
                ShowLockedFeatureDialog(Localization.Get("recovery.board_unavailable"), "recovery.resume_failed_title", offerUpgrade: false);
                return;
            }
            CloseClientDialog();
            _resumingHost = entry;
            _pendingScheduleStartId = entry.Scheduled ? entry.Id : null;
            BackendClient.Instance.ActiveHostingOrganizationId = entry.OrganizationId ?? "";
            _hostTherapistMode = entry.TherapistMode;
            _pendingHostMode = HostMode.Cloud;
            EnterSandbox(boardName, false);
        }

        private void ConfirmHostedSessionEnd(SessionRecoveryEntry entry, bool fromHome = false)
        {
            if (_recoveryEnding || _resumeRequestBusy) return;
            int epoch = LocalAccountStorage.Epoch;
            bool Current() => epoch == LocalAccountStorage.Epoch &&
                (fromHome ? entry.Host && IsHomeMenuActive && CurrentEntryRole == EntryRole.Therapist : _hostingRecovery == entry);
            if (!Current()) return;
            var box = WorkspaceDialog(Localization.Get("recovery.end_title"), 440, 216, false, centerOnPhone: true);
            var dialog = _clientDialog;
            if (!fromHome) RaiseAboveSandboxToolbar(dialog);
            var label = ClientText(box, Localization.Get(fromHome ? "recovery.end_home_confirm" : "recovery.end_confirm"),
                16, 0, 0, 1, 0, EntryMuted);
            label.enableWordWrapping = true;
            WorkspaceLayout.Top(label.transform, 0, 1, 57, 84, 18, 18);
            var cancel = WorkspaceAction(box, Localization.Get("dialog.cancel"), CloseClientDialog);
            var close = box.Find("Close").GetComponent<Button>();
            var focus = dialog.GetComponent<KeyboardFocusScope>();
            Button end = null;
            void SetPending(bool pending)
            {
                _recoveryEnding = pending;
                if (dialog == null || _clientDialog != dialog) return;
                cancel.interactable = close.interactable = end.interactable = !pending;
                focus.Configure(true, pending ? null : (Action)CloseClientDialog);
            }
            end = WorkspaceAction(box, Localization.Get("recovery.end"), () =>
            {
                if (_recoveryEnding || _resumeRequestBusy || _clientDialog != dialog || !Current()) return;
                var manager = SessionManager.Instance;
                if (!fromHome && manager?.AutoSaveActive == true && !manager.TrySaveCurrentBoard())
                {
                    label.text = Localization.Get("save.failed");
                    return;
                }
                SetPending(true);
                label.text = Localization.Get("recovery.ending");
                var timeout = BeginUiOperation(label.text, 20f, () => Failed(Localization.Get("recovery.end_failed")));
                void Failed(string error)
                {
                    SetPending(false);
                    if (_clientDialog != dialog || dialog == null) return;
                    label.text = error;
                }
                void Completed(string json)
                {
                    if (!CompleteUiOperation(timeout)) return;
                    bool ended;
                    try
                    {
                        ended = entry.Scheduled ? JsonUtility.FromJson<ScheduledSession>(json)?.status == "completed" :
                            JsonUtility.FromJson<HostedRecoveryState>(json)?.state == "ended";
                    }
                    catch (ArgumentException) { ended = false; }
                    if (!ended) { Failed(Localization.Get("recovery.end_failed")); return; }
                    _recoveryEnding = false;
                    SaveLiveReview(entry);
                    RemoveRecovery(entry);
                    if (_clientDialog == dialog) CloseClientDialog();
                    if (!fromHome && _hostingRecovery == entry)
                    {
                        _hostingRecovery = null;
                        _activeScheduleId = _activeScheduleRoomCode = null;
                        NetworkBootstrapper.Instance?.Disconnect();
                        UpdateHostingExitButton();
                        LeaveSandbox(showEndedSchedules: entry.Scheduled);
                    }
                    if (fromHome && entry.Scheduled)
                    {
                        if (_entryAppointment?.id == entry.Id) _entryAppointment = null;
                        ++_entryScheduleRequest;
                        _entryScheduleLoading = false;
                        _entryScheduleRefreshAt = 0;
                        RefreshScheduleBadgeData();
                    }
                    RefreshRecoveryHome();
                    RefreshTherapistReportBadge();
                }
                void Rejected(string error) { if (CompleteUiOperation(timeout)) Failed(error); }
                if (entry.Scheduled)
                    BackendClient.Instance.Schedules(entry.Id + "/", new ScheduleAction { action = "complete" }, Completed, Rejected);
                else BackendClient.Instance.HostedSessions(entry.Id, true, Completed, Rejected);
            }, true);
            end.GetComponent<Image>().color = WorkspaceDanger;
            WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 16, 46, 18, 5);
            WorkspaceLayout.Bottom(end.transform, .5f, 1, 16, 46, 5, 18);
        }

        private void HandleHostRelayInterruption()
        {
            if (_hostingRecovery == null || !_hostingRecovery.Connected || _recoveryEnding || IsHomeMenuActive) return;
            var entry = _hostingRecovery;
            var box = WorkspaceDialog(Localization.Get("recovery.interrupted"), 440, 216, false, centerOnPhone: true);
            RaiseAboveSandboxToolbar(_clientDialog);
            var label = ClientText(box, Localization.Get("recovery.host_disconnected"), 16, 0, 0, 1, 0, EntryMuted);
            WorkspaceLayout.Top(label.transform, 0, 1, 57, 82, 18, 18);
            var home = WorkspaceAction(box, Localization.Get("reconnect.return"), () => { CloseClientDialog(); LeaveSandbox(); });
            var resume = WorkspaceAction(box, Localization.Get("recovery.resume"), () => ResumeHost(entry), true);
            WorkspaceLayout.Bottom(home.transform, 0, .5f, 16, 46, 18, 5);
            WorkspaceLayout.Bottom(resume.transform, .5f, 1, 16, 46, 5, 18);
        }

        private void HandleGuestRelayInterruption(bool hostInterrupted)
        {
            if (_guestRecovery == null || _guestReconnect != null) return;
            ClearJoinedSessionLoadingHandlers();
            HideBoardLoadingOverlay();
            RecoverGuest(_guestRecovery, hostInterrupted);
        }

        private void RecoverGuest(SessionRecoveryEntry entry, bool hostInterrupted)
        {
            if (entry == null || _guestReconnect != null) return;
            _guestRecovery = entry;
            int generation = ++_recoveryGeneration;
            _guestReconnect = StartCoroutine(RecoverGuestRoutine(entry, generation, hostInterrupted));
        }

        private SessionRecoveryEntry ScheduledGuestRecovery(ScheduledSession item, int viewerId) =>
            viewerId > 0 && item != null && item.kind == "online" && item.status == "in_progress" &&
            item.client_id == viewerId && !ScheduleHasEnded(item, DateTimeOffset.Now)
                ? SavedRecovery(false, item.id) : null;

        private void RejoinScheduledSession(ScheduledSession item, SessionRecoveryEntry entry)
        {
            CloseClientDialog();
            RecoverGuest(entry, !IsValidJoinRoomCode(item.room_code));
        }

        private IEnumerator RecoverGuestRoutine(SessionRecoveryEntry entry, int generation, bool hostInterrupted)
        {
            int epoch = LocalAccountStorage.Epoch;
            var network = NetworkBootstrapper.Instance;
            bool Current() => generation == _recoveryGeneration && epoch == LocalAccountStorage.Epoch;
            bool wasInSandbox = !IsHomeMenuActive;
            ShowRecoveryStatus(hostInterrupted ? "recovery.host_wait" : "recovery.checking");
            // Let StartCoroutine return before a locally rejected request can finish the operation.
            yield return null;
            try
            {
                while (Current())
                {
                    bool read = false;
                    string room = null, state = null, problem = null;
                    ReadRecoveryState(entry, (value, code) => { state = value; room = code; read = true; }, error =>
                    { problem = error; read = true; });
                    float responseDeadline = Time.realtimeSinceStartup + 24;
                    while (Current() && !read && Time.realtimeSinceStartup < responseDeadline) yield return null;
                    if (!Current()) yield break;
                    if (state == "ended") { HandleScheduledRoomClosed(); yield break; }
                    if (problem == "Not found." || problem == "HTTP 404")
                    {
                        HandleScheduledRoomClosed(unavailable: true);
                        yield break;
                    }
                    if (state == "interrupted" || state == "ready_to_host") ShowRecoveryStatus("recovery.host_wait");
                    else if (state == "live" && IsValidJoinRoomCode(room) && network != null)
                    {
                        bool disconnected = false, ready = false, snapshotFailed = false;
                        void Disconnected() => disconnected = true;
                        void Ready() => ready = true;
                        void SnapshotFailed(string _) => snapshotFailed = true;
                        void Connected()
                        {
                            if (!Current()) return;
                            if (wasInSandbox) return;
                            _mainMenuPanel.SetActive(false);
                            if (_mainMenuBackground != null) _mainMenuBackground.SetActive(false);
                            _sandboxRoot.SetActive(true);
                            _sandboxUI.SetActive(false);
                            BeginJoinedSessionLoading(network);
                            if (_networkCatalogItems == null) LoadCatalogFromAPI();
                            wasInSandbox = true;
                        }
                        network.OnDisconnected += Disconnected;
                        network.OnSnapshotReady += Ready;
                        network.OnSnapshotLoadFailed += SnapshotFailed;
                        network.OnConnected += Connected;
                        void Detach()
                        {
                            network.OnDisconnected -= Disconnected;
                            network.OnSnapshotReady -= Ready;
                            network.OnSnapshotLoadFailed -= SnapshotFailed;
                            network.OnConnected -= Connected;
                        }
                        _recoveryTransportCleanup = Detach;
                        try
                        {
                            ShowRecoveryStatus("recovery.rejoining");
                            network.StartClientRelay(RelayAddress, room, PlayerRole.Observer, entry.WatchOnly,
                                recoverBySession: true, expectedSessionId: entry.Id, scheduled: entry.Scheduled);
                            float deadline = Time.realtimeSinceStartup + 65;
                            while (Current() && !ready && !disconnected && !snapshotFailed &&
                                Time.realtimeSinceStartup < deadline) yield return null;
                            if (!Current()) yield break;
                            if (ready && !disconnected && network.IsOnline)
                            {
                                _sandboxUI.SetActive(true);
                                HideReconnectOverlay();
                                yield break;
                            }
                            ClearJoinedSessionLoadingHandlers();
                            HideBoardLoadingOverlay();
                            network.Disconnect();
                        }
                        finally
                        {
                            Detach();
                            if (_recoveryTransportCleanup == (Action)Detach) _recoveryTransportCleanup = null;
                        }
                    }
                    yield return new WaitForSecondsRealtime(3f);
                }
            }
            finally
            {
                if (generation == _recoveryGeneration)
                {
                    _guestReconnect = null;
                    if (!Current()) HideReconnectOverlay();
                }
            }
        }

        private void CancelGuestRecovery()
        {
            ++_recoveryGeneration;
            _recoveryTransportCleanup?.Invoke();
            _recoveryTransportCleanup = null;
            if (_guestReconnect != null) StopCoroutine(_guestReconnect);
            _guestReconnect = null;
            _guestRecovery = null;
            HideReconnectOverlay();
        }

        private void RefreshRecoveryHome()
        {
            if (CurrentEntryRole == EntryRole.Guest || !IsHomeMenuActive) return;
            if (_activeHomeNav == "schedules" && _scheduleFilter == 1)
            {
                RefreshSchedulesPage();
                return;
            }
            if (_activeHomeNav != "home") return;
            // Rebuild after a recovered or completed entry changes the space reserved for its row.
            _entryWindowSize = Vector2.zero;
            RefreshEntryWorkspace("home");
        }

        private void TickRecoveryHome()
        {
            bool ongoingSchedule = _activeHomeNav == "schedules" && _scheduleFilter == 1;
            var role = CurrentEntryRole;
            if ((_activeHomeNav != "home" && !ongoingSchedule) || !IsHomeMenuActive || role == EntryRole.Guest ||
                BackendClient.Instance.RequiresSignIn) return;
            int epoch = LocalAccountStorage.Epoch;
            if (_homeRecoveryEpoch != epoch) { _homeRecoveryEpoch = epoch; _nextHomeRecoveryCheck = 0; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextHomeRecoveryCheck) return;
            _nextHomeRecoveryCheck = now + 15;
            var entry = SavedRecovery(role == EntryRole.Therapist, immediateOnly: ongoingSchedule);
            if (entry == null) return;
            ReadRecoveryState(entry, (state, _) =>
            {
                if (epoch != LocalAccountStorage.Epoch || state != "ended") return;
                RemoveRecovery(entry);
                RefreshRecoveryHome();
            }, _ => { });
        }

        private float BuildRecoveryHomeRow(RectTransform body, bool host, float x, float top, float width)
        {
            var entry = SavedRecovery(host, immediateOnly: !host);
            if (entry == null) return 0;
            bool stackActions = host && _entryCompact;
            const float inset = 8, gap = 8, buttonHeight = 44;
            float buttonTop = stackActions ? 36 : 5;
            float resumeWidth = stackActions ? (width - inset * 2 - gap) / 2 : 130;
            float endWidth = stackActions ? resumeWidth : 108;
            float resumeX = width - inset - resumeWidth;
            float endX = resumeX - gap - endWidth;
            float height = host ? buttonTop + buttonHeight + (stackActions ? inset : buttonTop) : 47;
            var row = TherapistHomeCard(body, "SessionRecoveryRow", x, top, width, height);
            if (host)
            {
                EntryText(row, "recovery.interrupted", 11, 0, (stackActions ? width : endX) - 22,
                    stackActions ? buttonTop : height, 14, muted: true);
                var end = EntryButton(row, "recovery.end", endX, buttonTop, endWidth, buttonHeight,
                    EntryButtonStyle.Filled, () => ConfirmHostedSessionEnd(entry, fromHome: true), 14);
                end.targetGraphic.color = WorkspaceDanger;
                EntryButton(row, "recovery.resume", resumeX, buttonTop, resumeWidth, buttonHeight,
                    EntryButtonStyle.Filled, () => ResumeHost(entry), 14);
            }
            else
            {
                EntryText(row, "recovery.online_session", 11, 0, width - 148, height, 14, muted: true);
                EntryButton(row, "recovery.rejoin", width - 130, 4, 125, 39,
                    EntryButtonStyle.Filled, () => RecoverGuest(entry, false), 14);
            }
            return height;
        }

        private bool AddImmediateRecoveryScheduleRow(Transform list)
        {
            if (_scheduleFilter != 1) return false;
            var entry = SavedRecovery(BackendClient.Instance.IsTherapistAccount, immediateOnly: true);
            if (entry == null) return false;
            var row = ClientRow(list, "ImmediateSessionRecovery", 59);
            StyleWorkspaceCard(row.GetComponent<Image>());
            var label = ClientText(row, Localization.Get(entry.Host ? "recovery.interrupted" : "recovery.online_session"),
                17, 0, 0, 1, 1, EntryInk);
            label.rectTransform.offsetMin = new Vector2(13, 0);
            label.rectTransform.offsetMax = new Vector2(-136, 0);
            var recover = ClientButton(row, entry.Host ? "recovery.resume" : "recovery.rejoin", 0, 0, 0, 0,
                () => { if (entry.Host) ResumeHost(entry); else RecoverGuest(entry, false); }, true);
            StyleWorkspaceAction(recover, true);
            WorkspaceLayout.Top(recover.transform, 1, 1, 7, 44, -130, 8);
            return true;
        }
    }
}
