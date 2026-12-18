using System;
using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sandplay.UI;
using Sandplay.Data;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private string _pendingScheduleStartId;
        private string _activeScheduleId;
        private string _activeScheduleRoomCode;
        private int _scheduledJoinAttempt;

        internal static bool ScheduleCanStart(string startsAt, DateTimeOffset now)
            => DateTimeOffset.TryParse(startsAt, out var start) && now >= start.AddMinutes(-15);

        internal static bool CanStartScheduleFromList(ScheduledSession item, int viewerId, DateTimeOffset now)
            => viewerId > 0 && item != null && item.therapist_id == viewerId &&
               item.kind == "online" && item.status == "accepted" &&
               !DateTimeOffset.TryParse(item.ended_at, out _) && ScheduleCanStart(item.starts_at, now);

        internal static bool CanEndScheduledSession(ScheduledSession item, int viewerId) =>
            viewerId > 0 && item != null && item.therapist_id == viewerId &&
            item.kind == "online" && item.status == "in_progress" && !DateTimeOffset.TryParse(item.ended_at, out _);

        internal static bool CanResumeScheduledSession(ScheduledSession item, int viewerId) =>
            CanEndScheduledSession(item, viewerId) && !IsValidJoinRoomCode(item.room_code);

        private void ResumeScheduledSession(ScheduledSession item)
        {
            var saved = SavedRecovery(true, item.id);
            if (saved != null) ResumeHost(saved);
            else AuthorizeScheduledHosting(item);
        }

        private void AddScheduledSessionControls(Transform box, GameObject dialog,
            ScheduledSession item, TMP_Text status)
        {
            if (DateTimeOffset.TryParse(item.ended_at, out _)) return;
            bool therapist = item.therapist_id == BackendClient.Instance.UserId;
            if (item.status == "accepted")
            {
                if (therapist)
                {
                    bool ready = ScheduleCanStart(item.starts_at, DateTimeOffset.Now);
                    var start = ClientButton(box,
                        ready ? F("Start session", "开始会话") : F("Available 15 minutes before start", "开始前15分钟可进入"),
                        .05f,.19f,.90f,.075f,()=>AuthorizeScheduledHosting(item),true);
                    start.interactable = ready;
                }
                else
                {
                    var waiting = ClientText(box,F("Waiting for the therapist to start…", "正在等待咨询师开始会话…"),
                        15,.05f,.19f,.61f,.075f,HomeMuted);
                    waiting.alignment = TextAlignmentOptions.MidlineLeft;
                    ClientButton(box,F("Check again", "重新检查"),.69f,.19f,.26f,.075f,()=>ShowScheduleDetail(item.id));
                    StartCoroutine(PollScheduledSession(item.id,dialog));
                }
            }
            else if (item.status == "in_progress")
            {
                if (therapist)
                {
                    if (CanResumeScheduledSession(item, BackendClient.Instance.UserId))
                        ClientButton(box,"recovery.resume",.05f,.19f,.57f,.075f,()=>ResumeScheduledSession(item),true);
                    ClientButton(box,F("End session", "结束会话"),.65f,.19f,.30f,.075f,()=>ConfirmScheduledSessionEnd(item));
                }
                else if (ScheduledGuestRecovery(item, BackendClient.Instance.UserId) is SessionRecoveryEntry recovery)
                    ClientButton(box,"recovery.rejoin",.05f,.19f,.90f,.075f,()=>RejoinScheduledSession(item, recovery),true);
                else if (IsValidJoinRoomCode(item.room_code))
                    ClientButton(box,"entry.join",.05f,.19f,.90f,.075f,
                        ()=>JoinScheduledRoom(item.id,item.room_code),true);
                else
                {
                    status.text=F("Waiting for the therapist to restart. This session is still available.","正在等待咨询师重新开启，会话仍可恢复。");
                    ClientButton(box,F("Check again", "重新检查"),.05f,.19f,.90f,.075f,()=>ShowScheduleDetail(item.id));
                    StartCoroutine(PollScheduledSession(item.id,dialog));
                }
            }
        }

        private IEnumerator PollScheduledSession(string id, GameObject dialog)
        {
            while (dialog != null && dialog == _clientDialog)
            {
                yield return new WaitForSecondsRealtime(3f);
                if (dialog == null || dialog != _clientDialog) yield break;
                bool finished=false;
                BackendClient.Instance.Schedules(id+"/",null,json=>
                {
                    finished=true;
                    if (dialog==null || dialog!=_clientDialog)return;
                    var current=JsonUtility.FromJson<ScheduledSession>(json);
                    if(current!=null && (current.status=="in_progress" && IsValidJoinRoomCode(current.room_code) || current.status=="completed" || current.status=="cancelled"))ShowScheduleDetail(id);
                },_=>finished=true);
                while(!finished && dialog!=null && dialog==_clientDialog)yield return null;
            }
        }

        private void AuthorizeScheduledHosting(ScheduledSession item)
        {
            if (item == null || !ScheduleCanStart(item.starts_at,DateTimeOffset.Now)) return;
            var client=BackendClient.Instance;
            if(client==null || !client.IsLoggedIn){OpenLoginScreen(()=>ShowScheduleDetail(item.id));return;}
            if(client.IsOrganizationTherapist && !client.ManagedCanHostSessions)
            {ShowLockedFeatureDialog(F("Your organization has not allowed this account to host online sessions.","您的机构尚未允许此账户主持在线会话。"), "entry.host_unavailable_title", offerUpgrade: false);return;}
            void Open()
            {
                client.ActiveHostingOrganizationId=item.organization_id??"";
                ShowScheduledBoardChooser(item);
            }
            if(item.status=="in_progress" || !string.IsNullOrEmpty(item.organization_id) || client.IsManagedTherapist)Open();
            else
            {
                client.ActiveHostingOrganizationId="";
                var loading=BeginUiOperation(F("Preparing session…","正在准备会话…"));
                client.ConsumeFreeFeature(BackendClient.FeatureHostSession,_=>
                    {if(CompleteUiOperation(loading))Open();},
                    ()=>{if(CompleteUiOperation(loading))ShowLockedFeatureDialog(Localization.Get("sub.free_host_limit"), "entry.host_limit_title");},
                    error=>{if(CompleteUiOperation(loading))ShowLockedFeatureDialog(error, "entry.host_unavailable_title", offerUpgrade: false);});
            }
        }

        private string LocalClientId(ScheduledSession item)
        {
            if(item==null || !string.IsNullOrEmpty(item.organization_client_id))return null;
            try{return ClientStore.GetAll().FirstOrDefault(c=>c?.Account!=null &&
                c.Account.Backend==BackendClient.BaseUrl && c.Account.UserId==item.client_id)?.Id;}
            catch(Exception){return null;}
        }

        internal static bool BoardMatchesSchedule(SessionListEntry board, ScheduledSession item, string localClientId)
        {
            if(board==null || item==null)return false;
            if(!string.IsNullOrEmpty(item.organization_client_id))
                return board.OrganizationId==item.organization_id && board.OrganizationClientId==item.organization_client_id;
            return !string.IsNullOrEmpty(localClientId) && board.ClientId==localClientId &&
                string.IsNullOrEmpty(board.OrganizationClientId);
        }

        private void ShowScheduledBoardChooser(ScheduledSession item)
        {
            var box=ClientDialog(F("Choose a board", "选择沙盘"),760,700);var dialog=_clientDialog;
            string localClientId=LocalClientId(item);
            ClientText(box,item.client_name,16,.05f,.84f,.90f,.055f,HomeMuted);
            var newBoard=ClientButton(box,F("＋ Start a new board", "＋ 新建沙盘"),.05f,.72f,.90f,.10f,()=>
            {
                if(dialog==null || dialog!=_clientDialog)return;
                CloseClientDialog();
                _hostTherapistMode=true;
                string suggested=F("Session ","会话 ")+DateTime.Now.ToString("yyyy-MM-dd HHmm");
                ShowNewBoardDialog(suggested,localClientId,true,
                        item.organization_id,item.organization_client_id,null,
                        ()=>_pendingScheduleStartId=item.id);
            },true);
            newBoard.name="ScheduledNewBoard";
            ClientText(box,F("Or continue an existing board for this client", "或继续该来访者已有的沙盘"),
                14,.05f,.64f,.90f,.055f,HomeText);
            var search=ClientInput(box,"",Localization.Get("menu.search_boards"),.05f,.565f,.90f,.065f,100);
            var list=ClientScroll(box,"ScheduledBoards",.05f,.13f,.90f,.42f);
            list.parent.GetComponent<Image>().color=HomeCard;
            var boards=(SessionManager.Instance?.GetSavedSessions()??new System.Collections.Generic.List<SessionListEntry>())
                .Where(b=>BoardMatchesSchedule(b,item,localClientId)).OrderByDescending(b=>b.ModifiedAt).ToList();
            void Render()
            {
                ClearClientChildren(list);int count=0;
                foreach(var board in boards)
                {
                    if(board.SessionName.IndexOf(search.text.Trim(),StringComparison.CurrentCultureIgnoreCase)<0)continue;
                    count++;var row=ClientRow(list,"ScheduledBoard",72);
                    var thumb=ClientRect(row,"Thumbnail",0,.08f,0,.84f);thumb.pivot=new Vector2(0,.5f);
                    thumb.anchoredPosition=new Vector2(8,0);thumb.sizeDelta=new Vector2(72,0);
                    var image=thumb.gameObject.AddComponent<Image>();image.sprite=ScreenshotManager.LoadThumbnail(board.SessionName);
                    image.preserveAspect=true;image.color=image.sprite==null?HomeTeal:Color.white;
                    var name=ClientText(row,board.SessionName,15,0,.43f,1,.48f,HomeText);
                    name.rectTransform.offsetMin=new Vector2(92,0);name.rectTransform.offsetMax=new Vector2(-140,0);
                    var date=ClientText(row,DateTime.TryParse(board.ModifiedAt,out var changed)?changed.ToLocalTime().ToString("g",Localization.Culture):"",
                        11,0,.10f,1,.28f,HomeMuted);date.rectTransform.offsetMin=new Vector2(92,0);date.rectTransform.offsetMax=new Vector2(-140,0);
                    string selected=board.SessionName;
                    var continueButton=ClientButton(row,F("Continue", "继续"),1,.5f,0,0,()=>
                    {
                        if(dialog==null || dialog!=_clientDialog)return;
                        CloseClientDialog();_pendingScheduleStartId=item.id;_hostTherapistMode=true;
                        _pendingHostMode=HostMode.Cloud;EnterSandbox(selected,false);
                    },true);
                    var action=(RectTransform)continueButton.transform;action.sizeDelta=new Vector2(122,48);
                    action.anchorMin=action.anchorMax=new Vector2(1,.5f);
                    action.pivot=new Vector2(1,.5f);action.anchoredPosition=new Vector2(-8,0);
                }
                if(count==0)ClientText(ClientRow(list,"NoBoards",86),
                    F("No existing boards for this client. Start a new board above.","该来访者暂无已有沙盘，请在上方新建。"),
                    13,.04f,0,.92f,1,HomeMuted).alignment=TextAlignmentOptions.Center;
            }
            search.onValueChanged.AddListener(_=>Render());Render();
            ClientButton(box,"dialog.cancel",.30f,.035f,.40f,.065f,()=>ShowScheduleDetail(item.id));
        }

        private void HandleScheduledRoomCreated(string roomCode)
        {
            string id=_pendingScheduleStartId;
            if(string.IsNullOrEmpty(id) || !IsValidJoinRoomCode(roomCode))return;
            _pendingScheduleStartId=null;
            BackendClient.Instance.Schedules(id+"/",new ScheduleAction{action="start",room_code=roomCode},json=>
            {
                var item=JsonUtility.FromJson<ScheduledSession>(json);
                if(item==null || item.status!="in_progress")return;
                var network=NetworkBootstrapper.Instance;
                if(network!=null && network.IsOnline && network.IsHost && network.RoomCode==roomCode)
                    { _activeScheduleId=id; _activeScheduleRoomCode=roomCode; }
                else
                    BackendClient.Instance.Schedules(id+"/",new ScheduleAction{action="pause",room_code=roomCode},_=>{},
                        error=>Debug.LogWarning("[Schedules] Closed room remains recoverable: "+error));
            },error=>
            {
                Debug.LogWarning("[Schedules] Live room could not be published: "+error);
                ShowConnectionError(F("The room started, but the scheduled client could not be notified. Share the room code manually.\n\n","房间已开始，但无法通知预约来访者。请手动分享房间码。\n\n")+error);
            });
        }

        private void ConfirmScheduledSessionEnd(ScheduledSession item)
        {
            var backend = BackendClient.Instance;
            if (backend == null || !CanEndScheduledSession(item, backend.UserId)) return;
            var box = ClientDialog(F("End this live session?", "结束此在线会话？"), 560, 330);
            var dialog = _clientDialog;
            ClientText(box, F("This will close the room for everyone. The session cannot be resumed.",
                "会话将对所有参与者关闭，结束后无法恢复。"), 16,.06f,.37f,.88f,.38f,HomeText);
            var status = ClientText(box, "", 13,.06f,.24f,.88f,.12f,HomeMuted);
            var cancel = ClientButton(box, "dialog.cancel", .06f,.08f,.42f,.14f,CloseClientDialog);
            var end = ClientButton(box, F("End session", "结束会话"), .52f,.08f,.42f,.14f,null,true);
            end.GetComponent<Image>().color = new Color(.62f, .19f, .20f);
            end.onClick.AddListener(() =>
            {
                cancel.interactable = end.interactable = false;
                status.text = F("Ending session…", "正在结束会话…");
                var recovery = SavedRecovery(true, item.id);
                backend.Schedules(item.id + "/", new ScheduleAction { action = "complete" }, json =>
                {
                    if (dialog == null || dialog != _clientDialog) return;
                    var result = JsonUtility.FromJson<ScheduledSession>(json);
                    if (result?.status != "completed")
                    {
                        ShowError(F("The server did not confirm the end of the session.", "服务器尚未确认会话结束。"));
                        return;
                    }
                    SaveLiveReview(recovery);
                    RemoveRecovery(recovery);
                    _scheduleFilter = 2;
                    ShowSchedules();
                    RefreshTherapistReportBadge();
                }, ShowError);
            });

            void ShowError(string error)
            {
                if (dialog == null || dialog != _clientDialog) return;
                end.interactable = cancel.interactable = true;
                status.text = error;
            }
        }

        private void HandleScheduledRoomClosed() => HandleScheduledRoomClosed(unavailable: false);

        private void HandleScheduledRoomClosed(bool unavailable)
        {
            var network = NetworkBootstrapper.Instance;
            bool therapist = _hostingRecovery != null || network?.IsHost == true;
            if (therapist && _recoveryEnding) return;
            var recovery = therapist ? _hostingRecovery : _guestRecovery;
            bool scheduled = recovery?.Scheduled == true ||
                !string.IsNullOrEmpty(_activeScheduleId ?? network?.RelayScheduledSessionId);
            if (therapist && !unavailable && (SessionManager.Instance?.AutoSaveActive != true || SessionManager.Instance.TrySaveCurrentBoard()))
                SaveLiveReview(recovery);
            RemoveRecovery(recovery);
            _hostingRecovery = null;
            _activeScheduleId = _activeScheduleRoomCode = null;
            CancelGuestRecovery();
            network?.Disconnect();
            LeaveAgoraSession();
            LeaveSandbox(showEndedSchedules: scheduled && !unavailable);
            if (!IsHomeMenuActive) return;
            if (scheduled && unavailable && BackendClient.Instance.IsLoggedIn) ShowSchedules();
            else RefreshRecoveryHome();
            if (!therapist)
                ShowLockedFeatureDialog(Localization.Get(unavailable ? "recovery.unavailable" : "recovery.ended_by_host"),
                    unavailable ? "recovery.rejoin_failed_title" : "recovery.ended_title", offerUpgrade: false);
        }

        private void PauseActiveScheduledSession()
        {
            string id=_activeScheduleId, room=_activeScheduleRoomCode;_activeScheduleId=null;_activeScheduleRoomCode=null;
            if(string.IsNullOrEmpty(id) || BackendClient.Instance==null || !BackendClient.Instance.IsLoggedIn)return;
            BackendClient.Instance.Schedules(id+"/",new ScheduleAction{action="pause",room_code=room},_=>RefreshScheduleBadgeData(),
                error=>Debug.LogWarning("[Schedules] Session remains in Ongoing; room pause was not recorded: "+error));
        }

        private void JoinScheduledRoom(string scheduleId,string roomCode,bool watchOnly=false)
        {
            if(!IsValidJoinRoomCode(roomCode))return;
            CloseClientDialog();
            var network=NetworkBootstrapper.Instance;
            if(network==null){ShowScheduleDetail(scheduleId);return;}
            CancelGuestRecovery();
            int attempt=++_scheduledJoinAttempt;
            network.RequestedRole=PlayerRole.Observer;
            Action connected=null,disconnected=null;
            void Clear(){network.OnConnected-=connected;network.OnDisconnected-=disconnected;}
            connected=()=>
            {
                Clear();if(attempt!=_scheduledJoinAttempt)return;
                if(_networkPanel!=null){Destroy(_networkPanel);_networkPanel=null;}
                _mainMenuPanel.SetActive(false);if(_mainMenuBackground!=null)_mainMenuBackground.SetActive(false);
                RememberGuestRecovery(scheduleId, null, watchOnly);
                _sandboxRoot.SetActive(true);_sandboxUI.SetActive(false);BeginJoinedSessionLoading(network);
                if(_networkCatalogItems==null)LoadCatalogFromAPI();
            };
            disconnected=()=>
            {
                Clear();if(attempt!=_scheduledJoinAttempt)return;
                ShowScheduleDetail(scheduleId);
            };
            network.OnConnected+=connected;network.OnDisconnected+=disconnected;
            RememberSessionSignInRetry(() => JoinScheduledRoom(scheduleId, roomCode, watchOnly),
                () => attempt == _scheduledJoinAttempt && network != null && !network.IsOnline);
            network.StartClientRelay(RelayAddress,roomCode,PlayerRole.Observer,watchOnly, recoverBySession: true);
        }
    }
}

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        [Serializable] private class TherapistReportWorkPage
        { public ScheduledSession[] items;public bool has_more;public int pending_count,done_count; }
        [Serializable] private class TherapistReportSave
        { public string report,snapshot_digest;public int revision; }
        [Serializable] private class TherapistReportDelete
        { public string action="delete";public int revision; }
        [Serializable] private class TherapistReportSaved
        { public string report_state, report, client_id;public int report_revision;public string[] deleted_report_ids;public bool organization_scoped; }
        private GameObject _therapistReportsPage,_testReviewChrome;
        private Button _testReviewReopenButton;

        private void UpdateTestReviewReopenButton()
        {
            if (_testReviewReopenButton == null) return;
            bool visible = _clientDialog == null && !IsHomeMenuActive;
            if (_testReviewReopenButton.gameObject.activeSelf != visible)
                _testReviewReopenButton.gameObject.SetActive(visible);
        }
        private Transform _therapistReportList;
        private TMP_Text _therapistReportStatus, _therapistReportNavBadge;
        private Button _reportPendingTab,_reportDoneTab,_reportWorkPrevious,_reportWorkNext;
        private const int ReportWorkPageSize = 50;
        private enum ReportWorkKind { All, Live, Sandtray, Local }
        private ReportWorkKind _reportWorkKind;
        private readonly Button[] _reportWorkKindFilters = new Button[4];
        private int _reportWorkOffset, _reportWorkRequest, _reportWorkOwner = -1, _reportWorkEpoch = -1;
        private int _cloudReportPendingCount, _cloudReportDoneCount, _localReportPendingCount, _localReportDoneCount;
        private int _reportWorkClientId, _visibleReportPendingCount, _visibleReportDoneCount;
        private bool _localReportWorkCountsKnown;
        private Button _reportWorkClearClient;
        private string _reportWorkClientName;
        private bool _reportWorkDone;
        private MobileListGestures _reportWorkGestures;
        private bool _reportWorkLoading;
        private int _reportWorkNextOffset;
        private readonly System.Collections.Generic.HashSet<string> _reportWorkIds = new();
        private double _nextReportWorkRefresh;
        private readonly System.Collections.Generic.Dictionary<string,ScheduledSession> _testReportBoards=new();
        private readonly System.Collections.Generic.List<Behaviour> _testReviewDisabled=new();

        private void UpdateTherapistReportWork()
        {
            if(!CanUsePersonalClientDirectory)return;
            EnsureReportWorkAccount();
            if(!IsHomeMenuActive||Time.realtimeSinceStartupAsDouble<_nextReportWorkRefresh)return;
            _nextReportWorkRefresh=Time.realtimeSinceStartupAsDouble+(_activeHomeNav=="reports"?5:30);
            RefreshTherapistReportBadge();
        }

        private void EnsureReportWorkAccount()
        {
            int user = BackendClient.Instance.UserId;
            int epoch = LocalAccountStorage.Epoch;
            if (_reportWorkOwner == user && _reportWorkEpoch == epoch) return;
            _reportWorkOwner = user;
            _reportWorkEpoch = epoch;
            _testReportBoards.Clear();
            _reportWorkClientId = 0;
            _reportWorkClientName = null;
            _reportWorkOffset = 0;
            _reportWorkNextOffset = 0;
            _reportWorkLoading = false;
            _reportWorkKind = ReportWorkKind.All;
            _reportWorkDone = false;
            _cloudReportPendingCount = _cloudReportDoneCount = _localReportPendingCount = _localReportDoneCount = 0;
            _visibleReportPendingCount = _visibleReportDoneCount = 0;
            _localReportWorkCountsKnown = false;
            _nextReportWorkRefresh = 0;
            RenderReportWorkCounts();
        }

        private void RenderReportWorkCounts()
        {
            int allPending = _cloudReportPendingCount + _localReportPendingCount;
            if(_therapistReportNavBadge!=null&&CanUsePersonalClientDirectory)
            {
                _therapistReportNavBadge.text = allPending > 99 ? "99+" : allPending.ToString();
                _therapistReportNavBadge.transform.parent.gameObject.SetActive(allPending > 0);
            }
            bool unfiltered = _reportWorkKind == ReportWorkKind.All && _reportWorkClientId == 0;
            int pending = unfiltered ? allPending : _visibleReportPendingCount;
            int done = unfiltered ? _cloudReportDoneCount + _localReportDoneCount : _visibleReportDoneCount;
            if(_reportPendingTab!=null)_reportPendingTab.GetComponentInChildren<TMP_Text>().text=F("Pending reports","待完成报告")+" ("+pending+")";
            if(_reportDoneTab!=null)_reportDoneTab.GetComponentInChildren<TMP_Text>().text=F("Done","已完成")+" ("+done+")";
        }
        private (string Board, string ClientId, AnalysisReport Report)[] ReadLocalReportWork()
        {
            var manager = SessionManager.Instance;
            if (manager == null || !manager.WorkspaceIsCurrent)
                return Array.Empty<(string, string, AnalysisReport)>();
            var reports = manager.GetLocalBoardReports().ToArray();
            _localReportPendingCount = reports.Count(entry => string.IsNullOrWhiteSpace(entry.Report.ResultText));
            _localReportDoneCount = reports.Length - _localReportPendingCount;
            _localReportWorkCountsKnown = true;
            return reports;
        }

        private void RefreshTherapistReportBadge()
        {
            if(!CanUsePersonalClientDirectory)return;
            EnsureReportWorkAccount();
            if (!_localReportWorkCountsKnown)
            {
                ReadLocalReportWork();
                RenderReportWorkCounts();
            }
            int epoch = LocalAccountStorage.Epoch;
            BackendClient.Instance.Schedules("reports/?state=pending&include_live=1",null,json=>
            {
                if (epoch != LocalAccountStorage.Epoch || !CanUsePersonalClientDirectory) return;
                var page=JsonUtility.FromJson<TherapistReportWorkPage>(json);
                if(page==null)return;
                bool changed = page.pending_count != _cloudReportPendingCount || page.done_count != _cloudReportDoneCount;
                _cloudReportPendingCount = page.pending_count;
                _cloudReportDoneCount = page.done_count;
                RenderReportWorkCounts();
                if (changed && _activeHomeNav == "reports" && _reportWorkKind != ReportWorkKind.Local && !_reportWorkLoading)
                    RefreshTherapistReportsPage();
            },_=>{});
        }
        private void BuildTherapistReportsPage(Transform parent)
        {
            _therapistReportsPage=ClientRect(parent,"TherapistReportsPage",0,0,1,1).gameObject;
            var page=_therapistReportsPage.transform;
            var refresh = BuildReportPageHeader(page, "ReportWorkRefresh", RefreshTherapistReportsPage);
            _reportWorkClearClient = ClientButton(page, "", 0, 0, 0, 0, () =>
            {
                _reportWorkClientId = 0;
                _reportWorkClientName = null;
                _reportWorkOffset = 0;
                RefreshTherapistReportsPage();
            });
            _reportWorkClearClient.name = "ClearReportWorkClient";
            StyleWorkspaceAction(_reportWorkClearClient);
            _reportWorkClearClient.gameObject.SetActive(false);
            _reportPendingTab=CreateMenuButton(page,"PendingReportsTab",F("Pending reports","待完成报告"),Vector2.zero, Vector2.one, Color.clear);
            _reportDoneTab=CreateMenuButton(page,"DoneReportsTab",F("Done","已完成"),Vector2.zero, Vector2.one, Color.clear);
            void Filter(bool done){_reportWorkDone=done;_reportWorkOffset=0;RefreshTherapistReportsPage();}
            _reportPendingTab.onClick.AddListener(()=>Filter(false));_reportDoneTab.onClick.AddListener(()=>Filter(true));
            WorkspaceLayout.Top(_reportPendingTab.transform, 0, .5f, 54, 44, 0, 4);
            WorkspaceLayout.Top(_reportDoneTab.transform, .5f, 1, 54, 44, 4, 0);
            var filters = CreateWorkspaceFilterRow(page, "ReportKindFilters", 0, 0, 1, 0);
            WorkspaceLayout.Top(filters, 0, 1, 104, 36);
            string[] kindLabels = { F("All", "全部"), F("Live sessions", "在线会话"), F("Sandtray sessions", "沙盘会话"), F("Local", "本地") };
            for (int index = 0; index < kindLabels.Length; index++)
            {
                var kind = (ReportWorkKind)index;
                _reportWorkKindFilters[index] = CreateWorkspaceFilterChip(filters, "ReportKind" + kind, kindLabels[index], () =>
                {
                    if (_reportWorkKind == kind) return;
                    _reportWorkKind = kind;
                    _reportWorkOffset = 0;
                    _visibleReportPendingCount = _visibleReportDoneCount = 0;
                    StyleReportWorkTabs();
                    RenderReportWorkCounts();
                    RefreshTherapistReportsPage();
                });
            }
            StyleReportWorkTabs();
            _therapistReportList=ClientScroll(page,"ReportWorkList",0,0,1,1);
            WorkspaceLayout.Body(_therapistReportList.parent, 0, 1, 148);
            _therapistReportStatus=ClientText(page,"",13,0,0,1,0,HomeMuted);
            WorkspaceLayout.Bottom(_therapistReportStatus.transform, 0, 1, 0, 38);
            _reportWorkPrevious=ClientButton(page,"‹",0,0,0,0,()=>{_reportWorkOffset=Math.Max(0,_reportWorkOffset-ReportWorkPageSize);RefreshTherapistReportsPage();});
            _reportWorkNext=ClientButton(page,"›",0,0,0,0,()=>{_reportWorkOffset+=ReportWorkPageSize;RefreshTherapistReportsPage();});
            _reportWorkPrevious.name = "ReportWorkPrevious";
            _reportWorkNext.name = "ReportWorkNext";
            WorkspaceLayout.Bottom(_reportWorkPrevious.transform, 1, 1, 0, 38, -84, 46);
            WorkspaceLayout.Bottom(_reportWorkNext.transform, 1, 1, 0, 38, -38);
            _therapistReportStatus.RegisterDirtyVerticesCallback(FitReportWorkFooter);
            _reportWorkGestures = UseMobileList(_therapistReportList, () =>
            {
                if (!_reportWorkLoading) RefreshTherapistReportsPage();
            }, () =>
            {
                if (!_reportWorkLoading) LoadTherapistReportsPage(true);
            }, mobile =>
            {
                refresh.gameObject.SetActive(!mobile);
                _reportWorkPrevious.gameObject.SetActive(false);
                _reportWorkNext.gameObject.SetActive(false);
                WorkspaceLayout.Top(_reportWorkClearClient.transform, .47f, 1, 2, 44, 4, mobile ? 0 : 122);
                FitReportWorkFooter();
                if (_reportWorkGestures != null && page.gameObject.activeInHierarchy) RefreshTherapistReportsPage();
            }, page);
        }

        private void FitReportWorkFooter()
        {
            if (_therapistReportList == null || _therapistReportStatus == null || _reportWorkPrevious == null || _reportWorkNext == null) return;
            bool paging = _reportWorkPrevious.gameObject.activeSelf || _reportWorkNext.gameObject.activeSelf;
            var viewport = (RectTransform)_therapistReportList.parent;
            float bottom = paging || !string.IsNullOrEmpty(_therapistReportStatus.text) ? 46 : 0;
            if (viewport.offsetMin.y != bottom) viewport.offsetMin = new Vector2(0, bottom);
            var label = _therapistReportStatus.rectTransform;
            float right = paging ? -94 : 0;
            if (label.offsetMax.x != right) label.offsetMax = new Vector2(right, label.offsetMax.y);
        }

        private void StyleReportWorkTabs()
        {
            StyleContentTab(_reportPendingTab, !_reportWorkDone);
            StyleContentTab(_reportDoneTab, _reportWorkDone);
            for (int index = 0; index < _reportWorkKindFilters.Length; index++)
                StyleWorkspaceFilterChip(_reportWorkKindFilters[index], (int)_reportWorkKind == index);
        }

        private void RefreshTherapistReportsPage() => LoadTherapistReportsPage(false);

        private void OpenClientReportWork(ClientRecord client)
        {
            EnsureReportWorkAccount();
            _reportWorkClientId = client.Account.UserId;
            _reportWorkClientName = client.Name;
            _visibleReportPendingCount = _visibleReportDoneCount = 0;
            _reportWorkKind = ReportWorkKind.All;
            _reportWorkDone = false;
            _reportWorkOffset = 0;
            ShowHomeSection("reports");
        }

        private void LoadTherapistReportsPage(bool append)
        {
            if (_therapistReportList == null || !CanUsePersonalClientDirectory) return;
            EnsureReportWorkAccount();
            bool mobile = _reportWorkGestures?.IsMobile == true;
            int offset = mobile ? (append ? _reportWorkNextOffset : 0) : _reportWorkOffset;
            if (!append)
            {
                if (_reportWorkGestures != null) _reportWorkGestures.HasMore = false;
                ClearClientChildren(_therapistReportList);
                _reportWorkIds.Clear();
                _therapistReportList.parent.GetComponent<ScrollRect>().verticalNormalizedPosition = 1;
                _reportWorkPrevious.gameObject.SetActive(false);
                _reportWorkNext.gameObject.SetActive(false);
            }
            _reportWorkLoading = true;
            _nextReportWorkRefresh = Time.realtimeSinceStartupAsDouble + 5;
            int request = ++_reportWorkRequest;
            int epoch = LocalAccountStorage.Epoch;
            int clientId = _reportWorkClientId;
            bool done = _reportWorkDone;
            var kind = _reportWorkKind;
            _reportWorkClearClient.gameObject.SetActive(clientId > 0);
            _reportWorkClearClient.GetComponentInChildren<TMP_Text>().text = _reportWorkClientName + "  ×";
            StyleReportWorkTabs();
            _therapistReportStatus.text = append ? F("Loading more…", "正在加载更多…") : F("Loading…", "正在加载…");
            FitReportWorkFooter();

            var clientNames = new System.Collections.Generic.Dictionary<string, ClientRecord>();
            var local = Array.Empty<(string Board, string ClientId, AnalysisReport Report)>();
            if (kind == ReportWorkKind.All || kind == ReportWorkKind.Local)
            {
                local = ReadLocalReportWork();
                if (local.Any(entry => !string.IsNullOrEmpty(entry.ClientId)))
                {
                    try { clientNames = ClientStore.GetAll().ToDictionary(client => client.Id); }
                    catch (Exception error) { Debug.LogWarning("[Reports] Could not read client labels: " + error.GetType().Name); }
                }
            }
            RenderReportWorkCounts();
            if (clientId > 0)
                local = local.Where(entry => entry.ClientId != null && clientNames.TryGetValue(entry.ClientId, out var client) &&
                    client.Account?.UserId == clientId && client.Account.Backend == BackendClient.BaseUrl).ToArray();

            int localPending = local.Count(entry => string.IsNullOrWhiteSpace(entry.Report.ResultText));
            int localDone = local.Length - localPending;
            var localMatches = local.Where(entry => done != string.IsNullOrWhiteSpace(entry.Report.ResultText))
                .OrderByDescending(entry => entry.Report.CreatedAt, StringComparer.Ordinal)
                .ThenBy(entry => entry.Board, StringComparer.Ordinal)
                .ThenBy(entry => entry.Report.ReportId, StringComparer.Ordinal).ToArray();

            // The All list puts local boards before cloud reports. Both use one page offset.
            var localPage = localMatches.Skip(offset).Take(ReportWorkPageSize).ToArray();
            int cloudOffset = Math.Max(0, offset - localMatches.Length);
            int cloudSlots = ReportWorkPageSize - localPage.Length;

            void Render(TherapistReportWorkPage page, string error)
            {
                if (request != _reportWorkRequest || epoch != LocalAccountStorage.Epoch ||
                    !CanUsePersonalClientDirectory || _therapistReportList == null) return;
                _reportWorkLoading = false;
                bool unfiltered = kind == ReportWorkKind.All && clientId == 0;
                if (page != null && unfiltered)
                {
                    _cloudReportPendingCount = page.pending_count;
                    _cloudReportDoneCount = page.done_count;
                }
                _visibleReportPendingCount = localPending + (page?.pending_count ?? 0);
                _visibleReportDoneCount = localDone + (page?.done_count ?? 0);
                RenderReportWorkCounts();

                int count = done ? _visibleReportDoneCount : _visibleReportPendingCount;
                if (error == null && !mobile && offset > 0 && offset >= count)
                {
                    _reportWorkOffset = Math.Max(0, count - 1) / ReportWorkPageSize * ReportWorkPageSize;
                    RefreshTherapistReportsPage();
                    return;
                }

                var items = page?.items ?? Array.Empty<ScheduledSession>();
                bool hasMore = offset + ReportWorkPageSize < localMatches.Length || items.Length > cloudSlots || page?.has_more == true;
                _reportWorkPrevious.gameObject.SetActive(!mobile && offset > 0);
                _reportWorkNext.gameObject.SetActive(!mobile && hasMore);
                _therapistReportStatus.text = error ?? "";
                FitReportWorkFooter();
                if (mobile)
                {
                    _reportWorkNextOffset = offset + ReportWorkPageSize;
                    _reportWorkGestures.HasMore = hasMore;
                }
                if (!append && localPage.Length == 0 && (items.Length == 0 || cloudSlots == 0) && error == null)
                    ClientText(ClientRow(_therapistReportList, "EmptyReports", 120),
                        done ? F("No completed reports yet.", "暂无已完成报告。") : F("No pending reports.", "暂无待完成报告。"),
                        17, .03f, .20f, .94f, .55f, HomeMuted);

                foreach (var entry in localPage)
                {
                    if (mobile && !string.IsNullOrEmpty(entry.Report.ReportId) &&
                        !_reportWorkIds.Add("local/" + entry.Board + "/" + entry.Report.ReportId)) continue;
                    string client = entry.ClientId != null && clientNames.TryGetValue(entry.ClientId, out var record)
                        ? record.Name : "-";
                    string date = DateTimeOffset.TryParse(entry.Report.CreatedAt, out var created)
                        ? created.ToLocalTime().ToString("g", Localization.Culture) : entry.Report.CreatedAt;
                    string subtitle = F("Local", "本地") + " · " + client;
                    if (!string.IsNullOrEmpty(date)) subtitle += " · " + date;
                    AddBoardReportRow(_therapistReportList, entry.Board, entry.Report, _therapistReportStatus,
                        entry.Board, subtitle, fromReportsPage: true);
                }
                foreach (var item in items.Take(cloudSlots))
                    if (item != null && (!mobile || _reportWorkIds.Add(item.kind + "/" + item.id)))
                        AddScheduledReportWorkRow(item);
            }

            if (kind == ReportWorkKind.Local)
            {
                Render(null, null);
                return;
            }
            string filter = kind == ReportWorkKind.Live ? "&kind=live" :
                kind == ReportWorkKind.Sandtray ? "&kind=sandtray" : "";
            if (clientId > 0) filter += "&client_id=" + clientId;
            BackendClient.Instance.Schedules("reports/?state=" + (done ? "done" : "pending") +
                "&offset=" + cloudOffset + "&include_live=1" + filter, null, json =>
            {
                var page = JsonUtility.FromJson<TherapistReportWorkPage>(json);
                Render(page, page == null ? F("Could not load session reports.", "无法加载会话报告。") : null);
            }, error => Render(null, error));
        }

        private void AddScheduledReportWorkRow(ScheduledSession item)
        {
            bool live = item.kind == "live_report";
            var row = ClientRow(_therapistReportList, "ReportWork", 82);
            AddLocalReportThumbnail(row, null, live ? null : "Test review_" + item.id);
            var name = ClientText(row, live && item.client_id == 0 ? F("Client to be assigned", "待关联来访者") : item.client_name,
                18, 0, 0, 1, 0, EntryInk);
            name.fontStyle = FontStyles.Bold;
            name.enableWordWrapping = false;
            string time = live ? F("Live session", "在线会话") : F("Sandtray session", "沙盘会话");
            time += " · " + ScheduleTime(item);
            var date = ClientText(row, time, 14, 0, 0, 1, 0, EntryMuted);
            date.enableWordWrapping = false;
            void Write()
            {
                if (live) OpenLiveSessionReport(item.id, _therapistReportStatus, write: true);
                else OpenTestReport(item, _therapistReportStatus);
            }
            void Delete()
            {
                if (live) ConfirmLiveReportDeletion(item);
                else ConfirmTestReportDeletion(item);
            }
            if (item.report_state == "done")
            {
                AddCompletedReportActions(row, name, date, () =>
                {
                    if (live) OpenLiveSessionReport(item.id, _therapistReportStatus);
                    else ViewTestReport(item, _therapistReportStatus);
                }, Write, Delete);
                return;
            }

            var openReport = WorkspaceAction(row, F("Write report", "撰写报告"), Write, true);
            Button delete = null;
            if (live)
            {
                delete = WorkspaceAction(row, "reports.delete", Delete);
                delete.GetComponent<Image>().color = WorkspaceDanger;
                delete.GetComponentInChildren<TMP_Text>().color = Color.white;
            }
            LayoutReportRowActions(row, name, date,
                stacked => date.text = stacked ? time : F("Pending report", "待完成报告") + " · " + time,
                delete != null ? new[] { delete, openReport } : new[] { openReport });
        }

        private void ConfirmTestReportDeletion(ScheduledSession item)
        {
            var box=ClientDialog(F("Delete report?","删除报告？"),570,325);
            var dialog=_clientDialog;
            ClientText(box,item.client_name+"\n"+ScheduleTime(item),15,.06f,.61f,.88f,.20f,HomeText);
            ClientText(box,F("The completed test will return to Pending reports. Copies already sent will remain with their recipients.",
                             "已完成的测试将移回待完成报告。接收人仍可保留已发送的副本。"),
                14,.06f,.35f,.88f,.23f,HomeMuted);
            var status=ClientText(box,"",13,.06f,.22f,.88f,.12f,HomeMuted);
            var cancel=ClientButton(box,"dialog.cancel",.06f,.06f,.42f,.13f,CloseClientDialog);
            Button confirm=null;
            confirm=ClientButton(box,"reports.delete",.52f,.06f,.42f,.13f,()=>
            {
                confirm.interactable=false;cancel.interactable=false;
                status.text=F("Deleting report…","正在删除报告…");
                void Failed(string error)
                {
                    if(dialog==null||_clientDialog!=dialog)return;
                    confirm.interactable=true;cancel.interactable=true;status.text=error;
                }
                BackendClient.Instance.Schedules("tests/"+item.id+"/report/",new TherapistReportDelete{revision=item.report_revision},json=>
                {
                    var result=JsonUtility.FromJson<TherapistReportSaved>(json);
                    if(result?.report_state!="pending"||result.deleted_report_ids==null||result.deleted_report_ids.Length==0)
                    {Failed(F("The server did not confirm deletion.","服务器未确认删除。"));return;}
                    string board="Test review_"+item.id;
                    _testReportBoards.Remove(board);
                    string cacheError=null;
                    try {SessionManager.Instance?.ApplyScheduledReportDeletions(board,result.deleted_report_ids);}
                    catch(Exception e){cacheError=e.Message;Debug.LogWarning("[Report deletion] "+e.Message);}
                    bool confirmedHere=dialog!=null&&_clientDialog==dialog;
                    if(confirmedHere)CloseClientDialog();
                    if(_activeHomeNav=="reports")RefreshTherapistReportsPage();else RefreshTherapistReportBadge();
                    if(cacheError!=null&&confirmedHere)
                    {
                        var notice=ClientDialog(F("Report deleted from cloud","云端报告已删除"),520,245);
                        ClientText(notice,F("The cached copy on this device could not be updated. Reopen the test to sync it.",
                            "本机缓存未能更新。请重新打开测试以同步。"),15,.06f,.22f,.88f,.53f,HomeText);
                    }
                },Failed);
            });
            confirm.GetComponent<Image>().color=new Color(.48f,.22f,.22f);
            confirm.GetComponentInChildren<TMP_Text>().color=Color.white;
        }

        private void FetchTestReview(ScheduledSession item,TMP_Text status,Action<string> done)
        {
            int owner=BackendClient.Instance.UserId,epoch=LocalAccountStorage.Epoch;
            if(status!=null)status.text=F("Loading saved table…","正在加载沙盘存档…");
            var loading = BeginUiOperation(F("Downloading saved table…", "正在下载沙盘存档…"), 185f);
            BackendClient.Instance.Schedules("tests/"+item.id+"/attempt/",null,json=>
            {
                if (!CompleteUiOperation(loading)) return;
                if(owner!=BackendClient.Instance.UserId||epoch!=LocalAccountStorage.Epoch)return;
                try
                {
                    var response=JsonUtility.FromJson<TestAttemptState>(json);
                    if(response == null || !response.submission_received || response.status != "completed" ||
                        string.IsNullOrEmpty(response.snapshot))
                    {if(status!=null)status.text=F("Waiting for the final submission.","正在等待最终提交。");return;}
                    string board="Test review_"+item.id;
                    var manager=SessionManager.Instance;
                    var existing=manager.LoadSessionData(board);
                    var data=JsonUtility.FromJson<SessionData>(response.snapshot);
                    data.ScheduledReviewId=item.id;
                    // Preserve local drafts if the previous cloud completion failed.
                    data.Reports=existing?.Reports??new System.Collections.Generic.List<AnalysisReport>();
                    if(!string.IsNullOrEmpty(response.therapist_report))
                    {
                        var report=JsonUtility.FromJson<AnalysisReport>(response.therapist_report);
                        item.saved_test_report_id = report.ReportId;
                        var local=data.Reports.Find(r=>r.ReportId==report.ReportId);
                        if(local!=null&&local.ResultText!=report.ResultText)
                        {
                            // Keep a local edit whose cloud completion may have failed.
                            local.ReportId=Guid.NewGuid().ToString("N");local.CreatedAt=DateTime.UtcNow.ToString("o");
                        }
                        data.Reports.RemoveAll(r=>r.ReportId==report.ReportId);data.Reports.Add(report);
                    }
                    if(string.IsNullOrEmpty(item.test_client_id))item.test_client_id=response.test_client_id;
                    manager.RestoreScheduledTest(board,JsonUtility.ToJson(data),item.test_client_id,response.deleted_report_ids);
                    item.report_revision=response.report_revision;item.report_snapshot_digest=response.snapshot_digest;
                    item.status=response.status;
                    if(item.status=="completed")item.report_state=response.report_state;
                    _testReportBoards[board]=item;
                    done(board);
                }
                catch(Exception e){if(status!=null)status.text=e.Message;}
            },error=>{if(!CompleteUiOperation(loading))return;if(status!=null)status.text=error;});
        }
        private void ViewTestReport(ScheduledSession item, TMP_Text status)
        {
            var previous = _clientDialog;
            string section = _activeHomeNav;
            int epoch = LocalAccountStorage.Epoch;
            bool Current() => this != null && _clientDialog == previous && _activeHomeNav == section && epoch == LocalAccountStorage.Epoch;
            var loading = BeginUiOperation(F("Opening report…", "正在打开报告…"));
            BackendClient.Instance.Schedules("tests/" + item.id + "/report/", null, json =>
            {
                if (!CompleteUiOperation(loading) || !Current()) return;
                var saved = JsonUtility.FromJson<TherapistReportSaved>(json);
                var report = string.IsNullOrEmpty(saved?.report) ? null : JsonUtility.FromJson<AnalysisReport>(saved.report);
                if (report == null)
                {
                    ShowError(F("The completed report is unavailable.", "无法加载已完成的报告。"));
                    return;
                }
                ShowSavedReportPreview(report, CloseClientDialog, (host, close, feedback) =>
                    !saved.organization_scoped && ShowReportRecipientReview(report, new SelectedReportRequest
                    {
                        client_id = saved.client_id, schedule_id = item.id, schedule_revision = saved.report_revision,
                        table_name = item.client_name + F(" · Test report", " · 测试报告"),
                    }, () => true, host, null, close, feedback));
            }, error =>
            {
                if (CompleteUiOperation(loading) && Current()) ShowError(error);
            });

            void ShowError(string message)
            {
                if (status != null && status.gameObject.activeInHierarchy) status.text = message;
                else ShowLockedFeatureDialog(message, offerUpgrade: false);
            }
        }
        private void OpenTestReport(ScheduledSession item,TMP_Text status)
        {
            void OpenWriter(string board)
            {
                var manual = FindBoardReport(board, item.saved_test_report_id) ??
                    ManualReportHistory(SessionManager.Instance.LoadSessionData(board)).FirstOrDefault();
                OpenReportWorkspaceRecord(board,manual==null,manual?.ReportId);
            }
            // Keep the displayed immutable snapshot and its revision together while writing.
            if(_testReviewChrome!=null&&!IsHomeMenuActive&&_testReportBoards.TryGetValue(_currentBoardName,out var current)&&current.id==item.id)
            {
                if(_clientDialog!=null&&_clientDialog.GetComponent<Sandplay.UI.ResizableReportDock>()!=null)return;
                OpenWriter(_currentBoardName);return;
            }
            if(status==null)
            {
                var loading=ClientDialog(F("Report","报告"),540,280);
                status=ClientText(loading,F("Loading…","正在加载…"),15,.06f,.22f,.88f,.42f,HomeMuted);
            }
            FetchTestReview(item,status,board=>
            {
                CloseClientDialog();SetNewBoardHosting(false);EnterSandbox(board,false);
                StartCoroutine(OpenAfterLoad(board));
            });
            System.Collections.IEnumerator OpenAfterLoad(string board)
            {
                int owner=BackendClient.Instance.UserId,epoch=LocalAccountStorage.Epoch;
                while(_enterSandboxRoutine!=null)yield return null;
                if(owner!=BackendClient.Instance.UserId||epoch!=LocalAccountStorage.Epoch||_testReviewChrome==null||_currentBoardName!=board||IsHomeMenuActive)yield break;
                OpenWriter(board);
            }
        }
        private void ExitTestTableReview()
        {
            void Exit(){ShowMainMenu();ShowHomeSection("reports");}
            if(_requestTestReportNavigation!=null)_requestTestReportNavigation(Exit);
            else{CloseClientDialog();Exit();}
        }
        private void CompleteTestReport(string board,AnalysisReport report,Action<string> done)
        {
            if(!_testReportBoards.TryGetValue(board,out var item)){done(null);return;}
            BackendClient.Instance.Schedules("tests/"+item.id+"/report/",new TherapistReportSave{report=JsonUtility.ToJson(report),revision=item.report_revision,snapshot_digest=item.report_snapshot_digest},json=>
            {
                var result=JsonUtility.FromJson<TherapistReportSaved>(json);
                if(result.report_state!="done"){done(F("The server has not confirmed this report.","服务器尚未确认此报告。"));return;}
                item.report_revision=result.report_revision;item.report_state="done";
                RefreshTherapistReportBadge();if(IsHomeMenuActive&&_activeHomeNav=="reports")RefreshTherapistReportsPage();
                done(null);
            },done);
        }
        private void BeginTestTableReview(string board,string id,bool live=false)
        {
            var chrome = BeginReadOnlyTrayReview(live ? F("Stop watching", "停止观看") : F("Exit review", "退出查看"),
                live ? ExitLiveTestWatch : ExitTestTableReview);
            if (!live && _testReportBoards.TryGetValue(board, out var review) && review.status == "completed")
            {
                _testReviewReopenButton=ClientButton(chrome,F("Open report","打开报告"),0,1,0,0,
                    ()=>OpenTestReport(review,null),true);
                var reopenRect=_testReviewReopenButton.GetComponent<RectTransform>();
                reopenRect.pivot=new Vector2(0,1);
                reopenRect.anchoredPosition=new Vector2(168,0);
                reopenRect.sizeDelta=new Vector2(160,40);
                UpdateTestReviewReopenButton();
            }
        }

        private RectTransform BeginReadOnlyTrayReview(string exitLabel, Action exit)
        {
            GameManager.Instance?.SetToolMode(ToolMode.None);
            CloseCatalogPanel();
            void Disable<T>() where T:Behaviour
            {foreach(var component in FindObjectsByType<T>(FindObjectsSortMode.None))if(component.enabled){component.enabled=false;_testReviewDisabled.Add(component);}}
            Disable<Sandplay.Sand.SandToolController>();Disable<Sandplay.Sand.SandSyncManager>();
            Disable<Sandplay.Objects.ObjectPlacer>();Disable<Sandplay.Objects.ObjectSyncManager>();
            Disable<Sandplay.Camera.WalkModeController>();Disable<Sandplay.Data.UndoManager>();
            Disable<Sandplay.UI.ObjectTransformGizmo>();
            _sandboxUI.SetActive(false);
            var chrome=ClientRect(_safeArea.transform,"TestReviewChrome",0,1,0,0);_testReviewChrome=chrome.gameObject;
            chrome.pivot=new Vector2(0,1);
            chrome.anchoredPosition=new Vector2(12,-12);
            chrome.sizeDelta=new Vector2(160,40);
            var exitReview=ClientButton(chrome,exitLabel,0,0,1,1,exit);
            exitReview.GetComponent<Image>().color=new Color(.8f,.16f,.16f);
            exitReview.GetComponentInChildren<TMP_Text>().color=Color.white;
            return chrome;
        }
        private void EndTestTableReview()
        {
            StopScheduledTestWatch();
            _testReviewReopenButton=null;
            if(_clientDialog!=null&&_clientDialog.GetComponent<Sandplay.UI.ResizableReportDock>()!=null)CloseClientDialog();
            _requestTestReportNavigation=null;
            _exitBoardReportReview=null;
            foreach(var component in _testReviewDisabled)if(component!=null)component.enabled=true;
            _testReviewDisabled.Clear();
            if(_testReviewChrome!=null)
            {
                _testReviewChrome.SetActive(false);
                if(Application.isPlaying)Destroy(_testReviewChrome);else DestroyImmediate(_testReviewChrome);
                _testReviewChrome=null;
            }
        }
    }
}
