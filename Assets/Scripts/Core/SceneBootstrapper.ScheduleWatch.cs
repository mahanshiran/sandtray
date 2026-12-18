using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sandplay.Data;
using Sandplay.Objects;
using Sandplay.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        [Serializable] private sealed class TestLiveUpdate { public bool leave, stop_watching; public string snapshot; }
        [Serializable] private sealed class TestLiveState { public bool live, watching, ended; public string revision, snapshot; }

        private readonly Dictionary<string, (Button Button, TMP_Text Status, ScheduledSession Session)> _scheduleRowActions = new();
        private const double ScheduleRowRefreshSeconds = 5;
        private const double ScheduleWatchFreshnessSeconds = 15;
        private double _nextScheduleRowActionRefresh, _scheduleWatchFreshUntil, _scheduleRowPollDeadline;
        private int _scheduleRowPollSequence;
        private bool _schedulePageLoading;
        private string _liveVoiceWatchId;
        private GameObject _testWatchAudioDock;

        internal static bool CanWatchSchedule(ScheduledSession item, int viewerId)
        {
            if (item == null || viewerId <= 0 || ScheduleHasEnded(item, DateTimeOffset.Now)) return false;
            if (item.kind == "test")
                return item.therapist_id == viewerId && item.test_live &&
                    (item.status == "accepted" || item.status == "in_progress");
            return (item.therapist_id == viewerId || item.client_id == viewerId) &&
                item.status == "in_progress" && IsValidJoinRoomCode(item.room_code);
        }

        private bool CanStartScheduleRow(ScheduledSession item, BackendClient backend, DateTimeOffset now)
            => CanStartScheduleFromList(item, backend.UserId, now) &&
               (!backend.IsOrganizationTherapist || backend.ManagedCanHostSessions);

        private void UpdateScheduleRowAction(Button button, TMP_Text status, ScheduledSession item, BackendClient backend,
            DateTimeOffset now, bool watchDataIsFresh)
        {
            bool start = CanStartScheduleRow(item, backend, now);
            bool resume = watchDataIsFresh && CanResumeScheduledSession(item, backend.UserId);
            bool rejoin = ScheduledGuestRecovery(item, backend.UserId) != null;
            bool mayWatch = CanWatchSchedule(item, backend.UserId);
            bool watch = watchDataIsFresh && mayWatch;
            button.gameObject.SetActive(start || resume || rejoin || watch);
            if (start || resume || rejoin || watch)
                button.GetComponentInChildren<TMP_Text>().text = start ? F("Start", "开始") :
                    resume ? Localization.Get("recovery.resume_short") : rejoin ? Localization.Get("recovery.rejoin") :
                    item.kind == "online" && item.client_id == backend.UserId ? Localization.Get("entry.join") : F("Watch", "实时观看");
            string label = !watchDataIsFresh && mayWatch
                ? F("Status unavailable", "暂时无法确认状态")
                : ScheduledSessionState(item);
            status.text = label;
            if (status.transform.parent.name != "AgendaStatus") return;
            var pill = status.transform.parent.GetComponent<Image>();
            bool pending = item.status == "pending" && label == ScheduleState("pending");
            bool active = item.status == "accepted" || item.status == "in_progress";
            if (pending) status.text = F("Pending", "待确认");
            LayoutAgendaStatus(status, ((RectTransform)pill.transform.parent).rect.width);
            pill.color = pending
                ? (HomeIsLight ? new Color32(248, 229, 197, 255) : new Color32(83, 66, 38, 255))
                : active ? WorkspaceSelection : HomeChromeButton;
        }

        private void StartScheduleFromList(string id, BackendClient backend)
        {
            var loading = BeginUiOperation(F("Checking session…", "正在检查会话…"));
            int generation = _scheduleRequest;
            bool OnCurrentPage() => this != null && generation == _scheduleRequest &&
                _schedulesPage != null && _schedulesPage.activeInHierarchy;
            backend.Schedules(id + "/", null, json =>
            {
                if (!CompleteUiOperation(loading) || !OnCurrentPage()) return;
                var item = JsonUtility.FromJson<ScheduledSession>(json);
                if (CanStartScheduleRow(item, backend, DateTimeOffset.Now))
                    AuthorizeScheduledHosting(item);
                else if (CanResumeScheduledSession(item, backend.UserId))
                    ResumeScheduledSession(item);
                else
                    ShowScheduleDetail(id);
            }, error =>
            {
                if (CompleteUiOperation(loading) && OnCurrentPage())
                    _scheduleStatus.text = error;
            });
        }

        private void RefreshScheduleRowActions()
        {
            double elapsed = Time.realtimeSinceStartupAsDouble;
            if (_schedulesPage == null || !_schedulesPage.activeInHierarchy ||
                _schedulePageLoading || elapsed < _nextScheduleRowActionRefresh)
                return;
            _nextScheduleRowActionRefresh = elapsed + ScheduleRowRefreshSeconds;
            var backend = BackendClient.Instance;
            if (backend == null || !backend.IsLoggedIn) return;
            var now = DateTimeOffset.Now;
            foreach (var action in _scheduleRowActions.Values)
                if (action.Button != null) UpdateScheduleRowAction(action.Button, action.Status, action.Session, backend,
                    now, elapsed < _scheduleWatchFreshUntil);
            if (_scheduleFilter != 1 || elapsed < _scheduleRowPollDeadline) return;

            int generation = _scheduleRequest;
            int poll = ++_scheduleRowPollSequence;
            double deadline = _scheduleRowPollDeadline = elapsed + ScheduleWatchFreshnessSeconds;
            bool Current() => this != null && generation == _scheduleRequest && poll == _scheduleRowPollSequence &&
                _schedulesPage != null && _schedulesPage.activeInHierarchy && Time.realtimeSinceStartupAsDouble < deadline;
            bool mobile = _scheduleGestures?.IsMobile == true;
            backend.Schedules(ScheduleQuery(mobile ? 0 : _scheduleOffset, _scheduleFilter), null, json =>
            {
                if (!Current()) return;
                _scheduleRowPollDeadline = 0;
                var schedules = JsonUtility.FromJson<ScheduleList>(json);
                if (schedules?.items == null) return;
                int visible = 0;
                foreach (var item in schedules.items)
                {
                    if (item == null || string.IsNullOrEmpty(schedules.state) && ScheduleCategory(item) != _scheduleFilter) continue;
                    visible++;
                    if ((!mobile || _schedulePhoneFirstPage.Contains(item.id)) &&
                        _scheduleRowActions.TryGetValue(item.id, out var current) &&
                        CanEndScheduledSession(current.Session, backend.UserId) == CanEndScheduledSession(item, backend.UserId))
                        continue;
                    RefreshSchedulesPage();
                    return;
                }
                if (visible != (mobile ? _schedulePhoneFirstPage.Count : _scheduleRowActions.Count))
                {
                    RefreshSchedulesPage();
                    return;
                }
                _scheduleWatchFreshUntil = deadline;
                AcceptScheduleBadges(schedules);
                foreach (var item in schedules.items)
                {
                    if (item == null || !_scheduleRowActions.TryGetValue(item.id, out var action) || action.Button == null)
                        continue;
                    _scheduleRowActions[item.id] = (action.Button, action.Status, item);
                    UpdateScheduleRowAction(action.Button, action.Status, item, backend, DateTimeOffset.Now, true);
                }
            }, _ => { if (Current()) _scheduleRowPollDeadline = 0; });
        }

        private void OpenScheduleWatch(string id)
        {
            var box = ClientDialog(F("Watch live","实时观看"),540,280);
            var dialog = _clientDialog;
            var status = ClientText(box,F("Connecting…","正在连接…"),15,.06f,.28f,.88f,.5f,HomeText);
            var backend = BackendClient.Instance;
            _scheduleRowActions.TryGetValue(id, out var listed);
            backend.Schedules(id+"/", null, json =>
            {
                if (dialog == null || dialog != _clientDialog) return;
                var item = JsonUtility.FromJson<ScheduledSession>(json);
                if (!CanWatchSchedule(item, backend.UserId))
                {
                    status.text = F("This session is no longer live.","该会话当前未直播。");
                    if (item != null && _scheduleRowActions.TryGetValue(id, out var action) &&
                        ReferenceEquals(listed.Session, action.Session) && action.Button != null)
                    {
                        if (ScheduleCategory(item) != _scheduleFilter)
                            RefreshSchedulesPage();
                        else
                        {
                            // A poll started before this check may still contain the old room.
                            ++_scheduleRowPollSequence;
                            _scheduleRowPollDeadline = 0;
                            _scheduleRowActions[id] = (action.Button, action.Status, item);
                            UpdateScheduleRowAction(action.Button, action.Status, item, backend, DateTimeOffset.Now, true);
                        }
                    }
                    return;
                }
                if (item.kind == "test") StartCoroutine(WatchScheduledTest(item.id,dialog,status));
                else JoinScheduledRoom(item.id,item.room_code,watchOnly:item.therapist_id == backend.UserId);
            }, error => { if (status != null) status.text = error; });
        }

        private GameObject CreateTestWatchBadge(ScheduledSession item)
        {
            var badge = CreateCommunicationDock(_sandboxUI.transform, "TestWatchBadge", out var row);
            var identity = ClientRect(row, "Therapist", 0, 0, 1, 1);
            MeetingDock.AddItem(row, identity.gameObject, 153);
            string therapist = string.IsNullOrWhiteSpace(item.therapist_name)
                ? F("Therapist","咨询师") : item.therapist_name;
            var avatar = (RectTransform)AddScheduleAvatar(identity,item.therapist_id,item.therapist_avatar_url,therapist,0,.5f,30);
            avatar.anchoredPosition = new Vector2(16,0);
            var name = ClientText(identity,therapist,14,.24f,.47f,.76f,.43f,Color.white);
            name.enableWordWrapping = false;
            name.overflowMode = TextOverflowModes.Ellipsis;
            if (BackendClient.Instance.UserId == item.client_id)
                BindScheduledProfile(avatar, name, item, item.client_id);
            ClientText(identity,F("Joined to watch","已加入观看"),11,.24f,.11f,.76f,.36f,new Color(.72f,.78f,.81f));
            MeetingDock.AddSeparator(row);
            CreateTestWatchMic(row, item.id);
            badge.gameObject.AddComponent<MeetingDock>().Initialize(badge, row, independent: true);
            badge.gameObject.SetActive(false);
            return badge.gameObject;
        }

        private GameObject CreateTestWatchMic(Transform row, string testId)
        {
            var button = ClientButton(row,F("Connecting audio…","正在连接语音…"),0,0,1,1,null,true);
            button.gameObject.name = "TestWatchMicrophone";
            button.interactable = false;
            button.gameObject.AddComponent<ScheduledTestVoiceControls>().Initialize(testId,button,() => OpenLoginScreen(null));
            MeetingDock.AddItem(row, button.gameObject, 140);
            return button.gameObject;
        }

        private IEnumerator PublishScheduledTestPreview(string id, string board, SessionManager manager, GameObject badge, Func<bool> current)
        {
            var path = "tests/"+id+"/live/";
            bool watching = false;
            string previous = null;
            bool uploadingFrame = false;
            double lastFrame = 0, nextPresence = 0;
            try
            {
                while (current() && !_finishTestRequested)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (watching && !uploadingFrame)
                    {
                        try
                        {
                            var data = manager.CaptureSession(board);
                            if (data != null)
                            {
                                data.CreatedAt = data.ModifiedAt = data.SessionName = null;
                                data.ClientId = data.OrganizationClientId = data.OrganizationId = null;
                                data.CreatorUserId = 0;
                                var frame = JsonUtility.ToJson(data);
                                bool changed = frame != previous;
                                // A client reopening this test must be able to restore every edit the therapist saw.
                                bool publish = changed
                                    ? manager.CurrentBoardName == board && manager.TrySaveCurrentBoard()
                                    : now - lastFrame >= 7;
                                if (publish)
                                {
                                    uploadingFrame = true;
                                    BackendClient.Instance.Schedules(path, new TestLiveUpdate { snapshot = frame }, _ =>
                                    {
                                        uploadingFrame = false;
                                        if (!current() || !watching) return;
                                        previous = frame;
                                        lastFrame = Time.realtimeSinceStartupAsDouble;
                                    }, _ => uploadingFrame = false);
                                }
                            }
                        }
                        catch (Exception e) { Debug.LogWarning("[Test watch] Capture failed: "+e.GetType().Name); }
                    }
                    if (now >= nextPresence)
                    {
                        double request = nextPresence = now + 8;
                        // Keep presence independent of the potentially large preview upload.
                        BackendClient.Instance.Schedules(path, new TestLiveUpdate(), json =>
                        {
                            if (request != nextPresence || !current() || _finishTestRequested || badge == null) return;
                            nextPresence = Time.realtimeSinceStartupAsDouble + 4;
                            var response = JsonUtility.FromJson<TestLiveState>(json);
                            if (response == null) return;
                            watching = response.watching;
                            badge.SetActive(watching);
                            if (!watching) previous = null;
                        }, _ => { });
                    }
                    yield return new WaitForSecondsRealtime(watching ? 1.5f : 2f);
                }
            }
            finally
            {
                if (badge != null) badge.SetActive(false);
            }
        }

        private IEnumerator WatchScheduledTest(string id, GameObject dialog, TMP_Text status)
        {
            var backend = BackendClient.Instance;
            int user = backend.UserId, epoch = LocalAccountStorage.Epoch;
            var manager = SessionManager.Instance;
            GameObject watchChrome = null;
            GameObject microphone = null;
            SessionData previous = null;
            bool previewContinuous = false;
            string revision = null;
            bool Current() => user == backend.UserId && epoch == LocalAccountStorage.Epoch &&
                (watchChrome != null ? watchChrome == _testReviewChrome : dialog != null && dialog == _clientDialog);
            double began = Time.realtimeSinceStartupAsDouble;
            while (Current())
            {
                bool done = false;
                TestLiveState state = null;
                double started = Time.realtimeSinceStartupAsDouble;
                backend.Schedules("tests/"+id+"/live/?since="+(revision??""),null,json =>
                { state=JsonUtility.FromJson<TestLiveState>(json); done=true; }, _=>done=true);
                while (!done && Current() && Time.realtimeSinceStartupAsDouble-started < 8) yield return null;
                if (!Current()) yield break;
                if (state != null && !state.live)
                {
                    previewContinuous = false;
                    if (state.ended || watchChrome == null)
                    {
                        if (microphone != null) microphone.SetActive(false);
                        status.text = F("The participant has stopped playing.","参与者已停止操作。");
                        yield break;
                    }
                    status.text = F("Preview paused","预览已暂停");
                }
                else if (state == null)
                {
                    previewContinuous = false;
                    status.text = F("Reconnecting preview…","正在重新连接预览…");
                }
                else if (!string.IsNullOrEmpty(state.snapshot))
                {
                    try
                    {
                        var data = JsonUtility.FromJson<SessionData>(state.snapshot);
                        if (!IsValidTestPreview(data)) throw new InvalidOperationException("Invalid test preview.");
                        foreach (var placed in data.PlacedObjects)
                        {
                            if (!Uri.TryCreate(placed.NetworkModelUrl, UriKind.Absolute, out var modelUrl) ||
                                modelUrl.Scheme != Uri.UriSchemeHttps || !modelUrl.IsDefaultPort ||
                                !string.IsNullOrEmpty(modelUrl.UserInfo) ||
                                (modelUrl.Host != AccountRegion.Host && modelUrl.Host != "assets.sandtraypro.com"))
                                placed.NetworkModelUrl = null;
                        }
                        if (watchChrome == null)
                        {
                            _sandboxRoot.SetActive(true);
                            _mainMenuPanel.SetActive(false);
                            if (_mainMenuBackground != null) _mainMenuBackground.SetActive(false);
                            PrimeCatalogForBoardEnter();
                            manager.EndAutoSave();
                            _currentBoardName = manager.CurrentBoardName = null;
                            BeginTestTableReview(null,id,live:true);
                            watchChrome = _testReviewChrome;
                            var dock = CreateCommunicationDock(_safeArea.transform, "TestWatchAudioDock", out var row);
                            _testWatchAudioDock = dock.gameObject;
                            status = ClientText(row,"",15,0,0,1,1,Color.white);
                            status.alignment = TextAlignmentOptions.Center;
                            MeetingDock.AddItem(row, status.gameObject, 152);
                            MeetingDock.AddSeparator(row);
                            microphone = CreateTestWatchMic(row, id);
                            dock.gameObject.AddComponent<MeetingDock>().Initialize(dock, row, independent: true);
                            _liveVoiceWatchId = id;
                            CloseClientDialog();
                        }
                        if (!manager.IsRestoringNetworkObjects)
                        {
                            manager.ApplyLiveTestFrame(data, previous);
                            if (previewContinuous && previous != null)
                            {
                                var added = LatestPreviewPlacement(previous, data);
                                if (added != null) ShowPlacementHighlight(added.Position, watchChrome);
                            }
                            previous = data;
                            previewContinuous = true;
                            revision = state.revision;
                        }
                        status.text = F("Watching live","正在实时观看");
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[Test watch] Could not display frame: "+e.GetType().Name);
                        status.text = F("Could not display the live tray. Retrying…","无法显示实时沙盘，正在重试…");
                    }
                }
                else if (previous != null) status.text = F("Watching live","正在实时观看");
                if (watchChrome == null && Time.realtimeSinceStartupAsDouble-began > 25)
                {
                    status.text = F("No live tray received. Try again from Schedules.","尚未收到实时沙盘，请返回日程重试。");
                    yield break;
                }
                yield return new WaitForSecondsRealtime(1.5f);
            }
        }

        internal static PlacedObjectData LatestPreviewPlacement(SessionData previous, SessionData current)
        {
            if (previous == null || current.PlacedObjects.Count == 0) return null;
            var known = new HashSet<string>();
            foreach (var piece in previous.PlacedObjects) known.Add(piece.InstanceId);
            return current.PlacedObjects.FindLast(piece => !string.IsNullOrEmpty(piece.InstanceId) && !known.Contains(piece.InstanceId));
        }

        private void StopScheduledTestWatch()
        {
            if (_testWatchAudioDock != null)
            {
                _testWatchAudioDock.SetActive(false);
                if (Application.isPlaying) Destroy(_testWatchAudioDock);
                else DestroyImmediate(_testWatchAudioDock);
                _testWatchAudioDock = null;
            }
            if (string.IsNullOrEmpty(_liveVoiceWatchId)) return;
            var id = _liveVoiceWatchId;
            _liveVoiceWatchId = null;
            BackendClient.Instance.Schedules("tests/"+id+"/live/",new TestLiveUpdate { stop_watching = true },_=>{},_=>{});
        }

        private void ExitLiveTestWatch()
        {
            CloseClientDialog();
            SessionManager.Instance?.ClearLiveTestFrame();
            ShowMainMenu();
            ShowHomeSection("schedules");
        }

        private static bool IsValidTestPreview(SessionData data)
        {
            if (data == null || !(data.SandboxWidth >= 1 && data.SandboxWidth <= 30) ||
                !(data.SandboxDepth >= 1 && data.SandboxDepth <= 30) ||
                data.HeightmapResolution < 2 || data.HeightmapResolution > 512 || !data.HasFiniteObjectTransforms())
                return false;
            int bytes = data.HeightmapResolution * data.HeightmapResolution * sizeof(float);
            return data.HeightmapBase64?.Length == (bytes+2)/3*4;
        }
    }
}
