using System;
using System.Collections;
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
        ReportDeliveryClient _notificationHeadsUpService;
        bool _notificationHeadsUpSeeded;
        int _notificationHeadsUpUser;
        readonly HashSet<long> _seenSessionInvitations=new HashSet<long>();
        readonly HashSet<long> _expectedSessionInvitations=new HashSet<long>();
        GameObject _notificationHeadsUp;
        Coroutine _notificationHeadsUpRoutine;
        GameObject _receivedReportsPage;
        Action _refreshReceivedReports;

        [Serializable] class ReceivedReportPage
        {
            public ReportNoticeInfo[] items;
            public bool more;
        }

        void WireReportsBadge(Transform nav)
        {
            var service=ReportDeliveryClient.Instance;
            service.EnsureAccount();
            var badge=CreateHomeNavigationBadge(nav);
            _therapistReportNavBadge=badge;
            void Render()
            {
                if(badge==null)return;
                if(CanUsePersonalClientDirectory)return;
                int count=service.Inbox?.reports_unread??0;
                badge.transform.parent.gameObject.SetActive(count>0);
                badge.text=count>99?"99+":count.ToString();
            }
            service.Changed+=Render;
            nav.gameObject.AddComponent<FriendViewLifetime>().Released=()=>service.Changed-=Render;
            Render();
        }

        TMP_Text CreateHomeNavigationBadge(Transform nav)
        {
            var badge=CreateRequestBadge(nav);
            var badgeRect=(RectTransform)badge.transform.parent;
            badgeRect.anchorMin=badgeRect.anchorMax=new Vector2(1f,.5f);
            badgeRect.pivot=new Vector2(1f,.5f);
            badgeRect.anchoredPosition=new Vector2(-12f,0f);
            var labelRect=nav.Find("Label") as RectTransform;
            if(labelRect!=null)
            {
                labelRect.anchorMax=new Vector2(1f,1f);
                labelRect.offsetMax=new Vector2(-36f,0f);
            }
            return badge;
        }

        void OpenReceivedReports()
        {
            if(!BackendClient.Instance.IsLoggedIn){OpenLoginScreen(OpenReceivedReports);return;}
            if(!IsHomeMenuActive){OpenNotificationCenter();return;}
            CloseClientDialog();
            ShowHomeSection("reports");
        }

        private void ShowReportsPage()
        {
            bool therapist = CanUsePersonalClientDirectory;
            if(_therapistReportsPage!=null)_therapistReportsPage.SetActive(therapist);
            if(_receivedReportsPage!=null)_receivedReportsPage.SetActive(!therapist);
            if(therapist)RefreshTherapistReportsPage();
            else _refreshReceivedReports?.Invoke();
        }

        private Button BuildReportPageHeader(Transform page, string refreshName, Action onRefresh)
        {
            var title = AddHomePageTitle(page, F("Reports", "报告"), Vector2.zero, Vector2.one);
            WorkspaceLayout.Top(title.transform, 0, .47f, 0, 48);
            title.enableAutoSizing = true;
            title.fontSizeMin = 18;
            title.fontSizeMax = IsPhoneHomeLayout() ? 20 : 32;
            title.enableWordWrapping = false;
            var refresh = ClientButton(page, F("Refresh", "刷新"), 0, 0, 0, 0, onRefresh);
            refresh.name = refreshName;
            StyleWorkspaceAction(refresh);
            WorkspaceLayout.Top(refresh.transform, 1, 1, 1, 46, -112);
            return refresh;
        }

        private void BuildReportsPage()
        {
            var page=CreateHomePrimaryPage("ReportsPage");
            var bounds = (RectTransform)page.transform;
            bounds.offsetMin = new Vector2(20, 10);
            bounds.offsetMax = new Vector2(-20, -16);
            _homePages["reports"]=page;
            BuildTherapistReportsPage(page.transform);
            var box=ClientRect(page.transform,"ReceivedReportsPage",0,0,1,1);
            _receivedReportsPage=box.gameObject;
            var service=ReportDeliveryClient.Instance;
            var status=ClientText(box,"",14,0,0,1,0,HomeMuted);
            WorkspaceLayout.Top(status.transform, 0, 1, 54, 28);
            status.richText=false;
            var list=ClientScroll(box,"ReceivedReports",0,0,1,1);
            WorkspaceLayout.Body(list.parent, 0, 1, 90);
            var previews = new Dictionary<string, Sprite>();
            void ClearPreviews()
            {
                foreach (var sprite in previews.Values) ReleaseReportThumbnail(sprite);
                previews.Clear();
            }
            int offset=0,request=0,rowGeneration=0,user=0,epoch=-1;
            int nextOffset = 0;
            string accessToken=null;
            bool loading=false;
            Button previous=null,next=null;
            MobileListGestures gestures = null;
            bool morePages = false;
            void FitPager(bool mobile)
            {
                bool paging = !mobile && (offset > 0 || morePages);
                previous.gameObject.SetActive(paging);
                next.gameObject.SetActive(paging);
                ((RectTransform)list.parent).offsetMin = new Vector2(0, paging ? 46 : 0);
            }
            var visibleIds = new HashSet<string>();
            bool Visible()=>box!=null && box.gameObject.activeInHierarchy && BackendClient.Instance.IsLoggedIn;
            void Load(bool append = false, bool refreshPreviews = false)
            {
                if(!Visible())return;
                if(user!=BackendClient.Instance.UserId||epoch!=LocalAccountStorage.Epoch||accessToken!=BackendClient.Instance.AccessToken)
                {
                    user=BackendClient.Instance.UserId;epoch=LocalAccountStorage.Epoch;
                    accessToken=BackendClient.Instance.AccessToken;
                    offset=0;loading=false;ClearClientChildren(list);
                    append=false;rowGeneration++;
                    ClearPreviews();
                }
                if(loading)return;
                bool mobile = gestures?.IsMobile == true;
                int requestedOffset = mobile ? (append ? nextOffset : 0) : offset;
                if (!append && gestures != null) gestures.HasMore = false;
                int started=++request;
                int owner=user, ownerEpoch=epoch;
                string token=accessToken;
                bool SameAccount()=>box!=null&&BackendClient.Instance.UserId==owner&&
                    LocalAccountStorage.Epoch==ownerEpoch&&BackendClient.Instance.AccessToken==token;
                bool Current()=>started==request&&SameAccount();
                loading=true;previous.interactable=next.interactable=false;
                status.text=append?F("Loading more…","正在加载更多…"):F("Loading reports…","正在加载报告…");
                FriendsClient.Instance.Request<ReceivedReportPage>("reports/received/?offset="+requestedOffset,null,page=>
                {
                    if(!Current())return;
                    loading=false;
                    if (!Visible()) return;
                    if (!append)
                    {
                        rowGeneration++;
                        visibleIds.Clear();
                        ClearClientChildren(list);
                        if (refreshPreviews) ClearPreviews();
                        list.parent.GetComponent<ScrollRect>().verticalNormalizedPosition = 1;
                    }
                    morePages = page.more;
                    FitPager(mobile);
                    previous.interactable=requestedOffset>0;next.interactable=page.more;
                    status.text=F("Reports shared with you by your therapist","治疗师与您共享的报告");
                    var items=page.items??Array.Empty<ReportNoticeInfo>();
                    if (mobile)
                    {
                        nextOffset = requestedOffset + 50;
                        gestures.HasMore = page.more && items.Length > 0;
                    }
                    if(!append && items.Length==0)ClientText(ClientRow(list,"Empty",90),F("No reports yet. Reports your therapist shares will appear here.","暂无报告。治疗师共享的报告将显示在此处。"),16,.04f,0,.92f,1,HomeMuted);
                    var unfilled = new List<(string Id, Image Image)>();
                    foreach (var item in items.Where(item => item != null))
                    {
                        if (!visibleIds.Add(item.report_id)) continue;
                        var row = ClientRow(list, "SharedReport", 100);
                        string path = "reports/received/" + Uri.EscapeDataString(item.report_id ?? "") + "/";
                        var button = ClientButton(row, "", .02f, .04f, .96f, .92f,
                            () => OpenSharedReport(path, true));
                        StyleWorkspaceAction(button);
                        var preview = AddReportThumbnail(button.transform);
                        bool cached = !string.IsNullOrEmpty(item.report_id) && previews.TryGetValue(item.report_id, out _);
                        if (cached) ShowReportThumbnail(preview, previews[item.report_id]);
                        else if (!string.IsNullOrEmpty(item.report_id)) unfilled.Add((item.report_id, preview));

                        var title = ClientText(button.transform, (item.read ? "" : "● ") + item.table_name,
                            18, 0, 0, 1, 0, EntryInk);
                        title.fontStyle = FontStyles.Bold;
                        title.enableWordWrapping = false;
                        WorkspaceLayout.Top(title.transform, 0, 1, 12, 31, 86, 12);
                        string date = DateTimeOffset.TryParse(item.created, out var created)
                            ? created.ToLocalTime().ToString("g", Localization.Culture) : item.created;
                        var meta = ClientText(button.transform, item.author_name + " · " + date, 14, 0, 0, 1, 0, EntryMuted);
                        meta.enableWordWrapping = false;
                        WorkspaceLayout.Top(meta.transform, 0, 1, 44, 26, 86, 12);
                    }
                    foreach (string id in previews.Keys.Where(id => !visibleIds.Contains(id)).ToArray())
                    {
                        ReleaseReportThumbnail(previews[id]);
                        previews.Remove(id);
                    }
                    if (Application.isPlaying && unfilled.Count > 0)
                    {
                        int generation = rowGeneration;
                        StartCoroutine(LoadVisibleReportThumbnails(unfilled, (RectTransform)list.parent, previews,
                            () => Visible() && SameAccount() && generation == rowGeneration));
                    }
                },error=>{if(!Current())return;loading=false;status.text=error;previous.interactable=offset>0;FitPager(mobile);});
            }
            previous=ClientButton(box,F("Previous","上一页"),0,0,0,0,()=>{offset=Math.Max(0,offset-50);Load();});
            next=ClientButton(box,F("Next","下一页"),0,0,0,0,()=>{offset+=50;Load();});
            previous.name = "ReceivedReportsPrevious";
            next.name = "ReceivedReportsNext";
            WorkspaceLayout.Bottom(previous.transform, 1, 1, 0, 38, -184, 92);
            WorkspaceLayout.Bottom(next.transform, 1, 1, 0, 38, -84);
            void Refresh()
            {
                if(loading)return;
                offset=0;
                Load(refreshPreviews: true);
                service.Refresh();
            }
            var refresh = BuildReportPageHeader(box, "ReceivedReportsRefresh", Refresh);
            gestures = UseMobileList(list, Refresh, () => Load(true), mobile =>
            {
                FitPager(mobile);
                refresh.gameObject.SetActive(!mobile);
                if (gestures == null) return;
                loading = false;
                Load();
            }, box);
            _refreshReceivedReports=()=>{Load();service.Refresh();};
            void InboxChanged()
            {
                if (!Visible()) return;
                if (gestures.IsMobile && (nextOffset > 50 || list.parent.GetComponent<ScrollRect>().verticalNormalizedPosition < .99f ||
                    service.Inbox?.items?.Any(item => item != null && !visibleIds.Contains(item.report_id)) != true)) return;
                Load();
            }
            service.Changed+=InboxChanged;
            box.gameObject.AddComponent<FriendViewLifetime>().Released=()=>
            {
                service.Changed-=InboxChanged;
                ClearPreviews();
            };
        }

        RectTransform WireNotificationCenter(Transform bell)
        {
            var service=ReportDeliveryClient.Instance;service.EnsureAccount();
            EnsureNotificationHeadsUp();
            var badge=CreateRequestBadge(bell);badge.transform.parent.name="ReportNotificationsBadge";
            void Render(){if(badge==null)return;int count=service.Inbox?.unread??0;badge.transform.parent.gameObject.SetActive(count>0);badge.text=count>99?"99+":count.ToString();}
            service.Changed+=Render;bell.gameObject.AddComponent<FriendViewLifetime>().Released=()=>service.Changed-=Render;Render();
            bell.GetComponent<UnityEngine.UI.Button>().onClick.AddListener(OpenNotificationCenter);
            return (RectTransform)badge.transform.parent;
        }

        void EnsureNotificationHeadsUp()
        {
            if(_notificationHeadsUpService!=null)return;
            _notificationHeadsUpService=ReportDeliveryClient.Instance;
            _notificationHeadsUpService.Changed+=OnNotificationInboxChanged;
            OnNotificationInboxChanged();
        }

        void UnwireNotificationHeadsUp()
        {
            if(_notificationHeadsUpService!=null)
                _notificationHeadsUpService.Changed-=OnNotificationInboxChanged;
            _notificationHeadsUpService=null;
        }

        void OnNotificationInboxChanged()
        {
            int user=BackendClient.Instance.IsLoggedIn?BackendClient.Instance.UserId:0;
            if(user!=_notificationHeadsUpUser)
            {
                _notificationHeadsUpUser=user;
                _notificationHeadsUpSeeded=false;
                _seenSessionInvitations.Clear();
                _expectedSessionInvitations.Clear();
                HideNotificationHeadsUp();
            }
            var inbox=ReportDeliveryClient.Instance.Inbox;
            if(user==0||inbox==null)return;
            var invitations=inbox.session_invitations??Array.Empty<SessionInvitationNoticeInfo>();
            var expected=invitations.Where(invitation=>_expectedSessionInvitations.Contains(invitation.id))
                .OrderByDescending(invitation=>DateTimeOffset.TryParse(invitation.created_at,out var created)
                    ?created:DateTimeOffset.MinValue).FirstOrDefault();
            if(!_notificationHeadsUpSeeded)
            {
                foreach(var invitation in invitations)_seenSessionInvitations.Add(invitation.id);
                _notificationHeadsUpSeeded=true;
                if(expected!=null&&Application.isFocused)ShowSessionInvitationHeadsUp(expected);
                if(expected!=null)_expectedSessionInvitations.Remove(expected.id);
                return;
            }
            var received=invitations.Where(invitation=>!_seenSessionInvitations.Contains(invitation.id))
                .OrderByDescending(invitation=>DateTimeOffset.TryParse(invitation.created_at,out var created)
                    ?created:DateTimeOffset.MinValue).FirstOrDefault();
            foreach(var invitation in invitations)_seenSessionInvitations.Add(invitation.id);
            foreach(var invitation in invitations)_expectedSessionInvitations.Remove(invitation.id);
            if(expected!=null)received=expected;
            if(received!=null&&Application.isFocused)ShowSessionInvitationHeadsUp(received);
        }

        public bool ReceiveForegroundPush(PushDestination target)
        {
            if(_safeArea==null)return false;
            if (target?.kind == "messages")
            {
                FriendsClient.Instance.Refresh();
                return true;
            }
            if(target?.kind=="reports"){ReportDeliveryClient.Instance.Refresh();return true;}
            if(target?.kind=="schedules")
            {
                ReportDeliveryClient.Instance.Refresh();
                RefreshTherapistReportBadge();
                return true;
            }
            if(target==null||(target.kind!="invitations"&&target.kind!="session_invitations"))return true;
            EnsureNotificationHeadsUp();
            OnNotificationInboxChanged();
            if(long.TryParse(target.invitation_id,out var invitationId)&&invitationId>0)
                _expectedSessionInvitations.Add(invitationId);
            OnNotificationInboxChanged();
            ReportDeliveryClient.Instance.Refresh();
            return true;
        }

        void ShowSessionInvitationHeadsUp(SessionInvitationNoticeInfo invitation)
        {
            if(_safeArea==null)return;
            HideNotificationHeadsUp();
            var card=ClientRect(_safeArea.transform,"SessionInvitationHeadsUp",.5f,1,0,0);
            _notificationHeadsUp=card.gameObject;
            card.anchorMin=card.anchorMax=new Vector2(.5f,1);
            card.pivot=new Vector2(.5f,1);
            float available=((RectTransform)_safeArea.transform).rect.width;
            card.sizeDelta=new Vector2(Mathf.Min(560,Mathf.Max(300,available-24)),92);
            card.anchoredPosition=new Vector2(0,-12);
            var image=card.gameObject.AddComponent<Image>();image.color=HomeIsLight
                ?new Color(.985f,.99f,.99f,.98f):new Color(.055f,.09f,.105f,.98f);
            ApplyHomeRoundedCorners(image,16f);
            var outline=card.gameObject.AddComponent<Outline>();outline.effectColor=HomeCardBorder;outline.effectDistance=new Vector2(1,-1);
            var canvas=card.gameObject.AddComponent<Canvas>();canvas.overrideSorting=true;canvas.sortingOrder=140;
            card.gameObject.AddComponent<GraphicRaycaster>();
            var group=card.gameObject.AddComponent<CanvasGroup>();group.alpha=0;
            var symbolCircle=ClientRect(card,"InvitationIcon",.025f,.23f,.10f,.54f);
            var symbolBg=symbolCircle.gameObject.AddComponent<Image>();symbolBg.color=HomePrimary;ApplyHomeRoundedCorners(symbolBg,22f);
            var symbol=ClientText(symbolCircle,"!",19,0,0,1,1,Color.white);symbol.alignment=TextAlignmentOptions.Center;
            var title=ClientText(card,F("Live session invitation","实时会话邀请"),15,.15f,.53f,.59f,.28f,HomeText);title.fontStyle=FontStyles.Bold;
            var sender=ClientText(card,invitation.sender_name??"",12,.15f,.19f,.59f,.27f,HomeMuted);sender.richText=false;
            bool joining=false;
            Button join=null;
            void Join()
            {
                if(joining)return;joining=true;join.interactable=false;sender.text=F("Joining…","正在加入…");
                AcceptAndJoinSessionInvitation(invitation,error=>
                {
                    if(card==null)return;joining=false;join.interactable=true;sender.text=error;
                    if(_notificationHeadsUpRoutine!=null)StopCoroutine(_notificationHeadsUpRoutine);
                    _notificationHeadsUpRoutine=StartCoroutine(HideNotificationHeadsUpAfter(card.gameObject,2f,false));
                });
            }
            join=ClientButton(card,F("Join now","立即加入"),.76f,.20f,.21f,.60f,Join,true);
            ApplyHomeRoundedCorners(join.GetComponent<Image>(),11f);
            var whole=card.gameObject.AddComponent<Button>();whole.targetGraphic=image;whole.onClick.AddListener(Join);
            card.SetAsLastSibling();
            Sandplay.UI.UITapHaptics.NotificationReceived();
            _notificationHeadsUpRoutine=StartCoroutine(HideNotificationHeadsUpAfter(card.gameObject,2f,true));
        }

        IEnumerator HideNotificationHeadsUpAfter(GameObject banner,float delay,bool animateIn)
        {
            var rect=banner==null?null:(RectTransform)banner.transform;
            var group=banner==null?null:banner.GetComponent<CanvasGroup>();
            if(rect==null||group==null)yield break;
            if(animateIn)
            {
                float elapsed=0;while(elapsed<.16f&&banner!=null)
                {elapsed+=Time.unscaledDeltaTime;float t=Mathf.Clamp01(elapsed/.16f);group.alpha=t;rect.anchoredPosition=new Vector2(0,Mathf.Lerp(10,-12,t));yield return null;}
            }
            else group.alpha=1;
            yield return new WaitForSecondsRealtime(delay);
            float fade=0;while(fade<.15f&&banner!=null)
            {fade+=Time.unscaledDeltaTime;group.alpha=1-Mathf.Clamp01(fade/.15f);yield return null;}
            if(_notificationHeadsUp==banner)HideNotificationHeadsUp();
        }

        void HideNotificationHeadsUp()
        {
            if(_notificationHeadsUpRoutine!=null)StopCoroutine(_notificationHeadsUpRoutine);
            _notificationHeadsUpRoutine=null;
            if(_notificationHeadsUp!=null)Destroy(_notificationHeadsUp);
            _notificationHeadsUp=null;
        }

        void AcceptAndJoinSessionInvitation(SessionInvitationNoticeInfo invitation,Action<string> failed)
        {
            FriendsClient.Instance.Request<FriendMessage>("invitations/"+invitation.id+"/",
                new FriendAction{action="accept"},message=>
                {
                    if(!IsValidJoinRoomCode(message.room))
                    {failed?.Invoke(F("This invitation is no longer available.","此邀请已不可用。"));ReportDeliveryClient.Instance.Refresh();return;}
                    HideNotificationHeadsUp();CloseClientDialog();ShowJoinPanel();
                    var room=_networkPanel?.transform.Find("Card/RoomCodeInput")?.GetComponent<TMP_InputField>();
                    var joinButton=_networkPanel?.transform.Find("Card/Btn_CloudJoin")?.GetComponent<Button>();
                    if(room!=null&&joinButton!=null){room.text=message.room;joinButton.onClick.Invoke();}
                    else failed?.Invoke(F("Could not open the session.","无法打开会话。"));
                },failed);
        }
        void GuardNotificationAccount(Transform box,GameObject dialog)
        {
            int user=BackendClient.Instance.UserId;string token=BackendClient.Instance.AccessToken;
            StartCoroutine(Guard());IEnumerator Guard(){while(box!=null){if(!BackendClient.Instance.IsLoggedIn || BackendClient.Instance.UserId!=user || BackendClient.Instance.AccessToken!=token){Destroy(dialog);yield break;}yield return new WaitForSeconds(.25f);}}
        }
        void OpenNotificationCenter()
        {
            if(!BackendClient.Instance.IsLoggedIn){OpenLoginScreen();return;}
            var service=ReportDeliveryClient.Instance;service.EnsureAccount();
            var box=ClientDialog(F("Notification center","通知中心"),740,700);StyleFriendDialog(box);
            if (MobilePushClient.Instance.Supported)
                StyleWorkspaceAction(ClientButton(box, "chat.notification_settings", .59f, .765f, .36f, .058f, OpenPushSettings));
            var dialog=_clientDialog;var list=ClientScroll(box,"Notices",.03f,.13f,.94f,MobilePushClient.Instance.Supported ? .60f : .71f);
            var status=ClientText(box,"",12,.04f,.045f,.66f,.06f,HomeMuted);status.richText=false;
            long before=0;bool loading=false;
            bool reloadRequested = false, loadedMore = false;
            ReportInbox displayedInbox = null;
            MobileListGestures gestures = null;
            var orderedRows=new List<KeyValuePair<Transform,DateTimeOffset>>();
            DateTimeOffset NoticeTime(string value)=>DateTimeOffset.TryParse(value,out var parsed)
                ?parsed:DateTimeOffset.MinValue;
            void Track(Transform row,string created)
            {
                orderedRows.Add(new KeyValuePair<Transform,DateTimeOffset>(row,NoticeTime(created)));
            }
            void SortRows()
            {
                int index=0;
                foreach(var entry in orderedRows.Where(entry=>entry.Key!=null)
                    .OrderByDescending(entry=>entry.Value))entry.Key.SetSiblingIndex(index++);
            }
            void RemoveRow(Transform row)
            {
                orderedRows.RemoveAll(entry=>entry.Key==null || entry.Key==row);
                if(row!=null)Destroy(row.gameObject);
            }
            Button DeleteButton(Transform row,Action onDelete,float x=.84f,float width=.13f)
            {
                var button=ClientButton(row,"×",x,.16f,width,.68f,onDelete);
                var image=button.GetComponent<Image>();
                if(image!=null) image.color=Color.clear;
                var label=button.GetComponentInChildren<TMP_Text>();
                if(label!=null){label.alignment=TextAlignmentOptions.Center;label.fontSize=18;label.color=HomeMuted;}
                return button;
            }
            void DeleteRemote(Transform row,string path)
            {
                status.text=F("Deleting notification…","正在删除通知…");
                FriendsClient.Instance.RequestDelete<FriendResult>(path,_=>
                {
                    RemoveRow(row);service.Refresh();
                },error=>{if(status!=null)status.text=error;});
            }
            void Add(ReportInbox page,bool clear)
            {
                if(box==null || _clientDialog!=dialog)return;
                if (clear)
                {
                    ClearClientChildren(list);
                    orderedRows.Clear();
                    list.parent.GetComponent<ScrollRect>().verticalNormalizedPosition = 1;
                }
                before = page.before;
                if (gestures != null) gestures.HasMore = before > 0;
                // The backend cursor paginates report notices. The other live
                // notification groups are returned on every page, so render them
                // only on a fresh load to avoid duplicate rows after "More".
                var scheduleNotifications=clear?page.schedule_notifications??Array.Empty<ScheduleNoticeInfo>():Array.Empty<ScheduleNoticeInfo>();
                foreach(var notice in scheduleNotifications)
                {
                    var row=ClientRow(list,"Schedule notification",92);
                    Track(row,notice.created_at);
                    string title=notice.@event=="report_pending"?F("Test completed · Report pending","测试已完成 · 待撰写报告"):
                        notice.@event=="request"?F("Session request","会话预约请求"):
                        notice.@event=="updated"?F("Schedule updated","日程已更新"):
                        notice.@event=="confirmed"?F("Session confirmed","会话预约已确认"):
                        notice.@event=="cancelled"?F("Session cancelled","会话预约已取消"):
                        notice.@event=="declined"?F("Session declined","会话预约已拒绝"):
                        notice.@event=="reminder_1440"?F("Session reminder · 1 day","会话提醒 · 1 天"):
                        notice.@event=="reminder_60"?F("Session reminder · 1 hour","会话提醒 · 1 小时"):
                        F("Session reminder · 10 minutes","会话提醒 · 10 分钟");
                    string participant=notice.therapist_name+" · "+notice.client_name;
                    string date=DateTimeOffset.TryParse(notice.starts_at,out var startsAt)?startsAt.ToLocalTime().ToString("g"):notice.starts_at;
                    var button=ClientButton(row,(notice.read?"":"● ")+title+"\n"+participant+" · "+date,
                        .02f,.04f,.78f,.92f,()=>OpenScheduleNotice(notice));
                    var text=button.GetComponentInChildren<TMP_Text>();
                    text.richText=false;text.alignment=TextAlignmentOptions.Left;text.margin=new Vector4(14,0,8,0);
                    DeleteButton(row,()=>DeleteRemote(row,"notifications/schedules/"+notice.id+"/"));
                }
                var sessionInvitations=clear?page.session_invitations??Array.Empty<SessionInvitationNoticeInfo>():Array.Empty<SessionInvitationNoticeInfo>();
                foreach(var invitation in sessionInvitations)
                {
                    var row=ClientRow(list,"Session invitation",112);
                    Track(row,invitation.created_at);
                    string date=DateTimeOffset.TryParse(invitation.created_at,out var invitedAt)?invitedAt.ToLocalTime().ToString("g"):invitation.created_at;
                    var invitationText=ClientText(row,F("Live session invitation","实时会话邀请")+" · "+(invitation.sender_name??"")+"\n"+date,
                        14,.02f,.34f,.54f,.60f,HomeText);
                    invitationText.richText=false;invitationText.alignment=TextAlignmentOptions.Left;invitationText.margin=new Vector4(14,0,8,0);
                    bool responding=false;
                    Button accept=null,decline=null;
                    void Respond(bool join)
                    {
                        if(responding || box==null || _clientDialog!=dialog)return;
                        responding=true;accept.interactable=decline.interactable=false;
                        status.text=join?F("Opening session…","正在打开会话…"):F("Declining invitation…","正在拒绝邀请…");
                        FriendsClient.Instance.Request<FriendMessage>("invitations/"+invitation.id+"/",
                            new FriendAction{action=join?"accept":"decline"},message=>
                            {
                                if(box==null || _clientDialog!=dialog)return;
                                if(!join){status.text=F("Invitation declined.","邀请已拒绝。");service.Refresh();return;}
                                if(!IsValidJoinRoomCode(message.room))
                                {status.text=F("This invitation is no longer available.","此邀请已不可用。");service.Refresh();return;}
                                CloseClientDialog();ShowJoinPanel();
                                var room=_networkPanel?.transform.Find("Card/RoomCodeInput")?.GetComponent<TMP_InputField>();
                                var joinButton=_networkPanel?.transform.Find("Card/Btn_CloudJoin")?.GetComponent<Button>();
                                if(room!=null&&joinButton!=null){room.text=message.room;joinButton.onClick.Invoke();}
                            },error=>
                            {
                                if(box==null || _clientDialog!=dialog)return;
                                responding=false;accept.interactable=decline.interactable=true;status.text=error;
                            });
                    }
                    decline=ClientButton(row,F("Decline","拒绝"),.60f,.12f,.14f,.34f,()=>Respond(false));
                    accept=ClientButton(row,F("Join","加入"),.76f,.12f,.14f,.34f,()=>Respond(true));
                    DeleteButton(row,()=>DeleteRemote(row,"invitations/"+invitation.id+"/"),.91f,.07f);
                }
                var organizationInvitations=clear?page.organization_invitations??Array.Empty<OrganizationNoticeInfo>():Array.Empty<OrganizationNoticeInfo>();
                foreach(var invitation in organizationInvitations)
                {
                    var row=ClientRow(list,"Organization invitation",112);
                    Track(row,invitation.created_at);
                    string date=DateTimeOffset.TryParse(invitation.created_at,out var invitedAt)?invitedAt.ToLocalTime().ToString("g"):invitation.created_at;
                    var organizationText=ClientText(row,F("Organization invitation","机构邀请")+" · "+(invitation.organization_name??"")+"\n"+
                        F("Invited by ","邀请人：")+(invitation.invited_by_name??"")+" · "+date,
                        14,.02f,.34f,.54f,.60f,HomeText);
                    organizationText.richText=false;organizationText.alignment=TextAlignmentOptions.Left;organizationText.margin=new Vector4(14,0,8,0);
                    bool responding=false;
                    Button accept=null,decline=null;
                    void Respond(bool join)
                    {
                        if(responding || box==null || _clientDialog!=dialog)return;
                        responding=true;accept.interactable=decline.interactable=false;
                        status.text=join?F("Joining organization…","正在加入机构…"):F("Declining invitation…","正在拒绝邀请…");
                        BackendClient.Instance.RespondOrganizationInvitation(invitation.id,join,_=>
                        {
                            if(box==null || _clientDialog!=dialog)return;
                            status.text=join?F("Organization joined.","已加入机构。"):F("Invitation declined.","已拒绝邀请。");
                            service.Refresh();
                        },error=>
                        {
                            if(box==null || _clientDialog!=dialog)return;
                            responding=false;accept.interactable=decline.interactable=true;status.text=error;
                        });
                    }
                    decline=ClientButton(row,F("Decline","拒绝"),.60f,.12f,.14f,.34f,()=>Respond(false));
                    accept=ClientButton(row,F("Accept","接受"),.76f,.12f,.14f,.34f,()=>Respond(true));
                    DeleteButton(row,()=>
                    {
                        status.text=F("Deleting notification…","正在删除通知…");
                        BackendClient.Instance.RespondOrganizationInvitation(invitation.id,false,_=>
                        { RemoveRow(row);service.Refresh(); },error=>{if(status!=null)status.text=error;});
                    },.91f,.07f);
                }
                foreach(var item in page.items??Array.Empty<ReportNoticeInfo>())
                {
                    var row=ClientRow(list,"Report notification",92);
                    Track(row,item.created);
                    string date=DateTimeOffset.TryParse(item.created,out var d)?d.ToLocalTime().ToString("g"):item.created;
                    var button=ClientButton(row,(item.read?"":"● ")+F("New report","新报告")+" · "+item.table_name+"\n"+item.author_name+" · "+date,.02f,.04f,.78f,.92f,()=>OpenReportNotice(item.id));
                    var text=button.GetComponentInChildren<TMP_Text>();
                    text.richText=false;text.alignment=TextAlignmentOptions.Left;text.margin=new Vector4(14,0,8,0);
                    DeleteButton(row,()=>DeleteRemote(row,"notifications/"+item.id+"/"));
                }
                if(clear && scheduleNotifications.Length==0 && sessionInvitations.Length==0 && organizationInvitations.Length==0 && (page.items==null || page.items.Length==0))
                    ClientText(ClientRow(list,"Empty",72),F("No notifications yet.","暂无通知。"),16,.04f,0,.92f,1,HomeMuted);
                SortRows();
            }
            void Render()
            {
                if (box == null) return;
                status.text=service.Error??(service.PendingCount>0?F("Reports waiting to upload: ","等待上传的报告：")+service.PendingCount:F("Reports shared with you","与你共享的报告"));
                if (loading || service.Inbox == null || service.Inbox == displayedInbox || loadedMore && !reloadRequested) return;
                displayedInbox = service.Inbox;
                reloadRequested = loadedMore = false;
                Add(displayedInbox, true);
            }
            void Refresh()
            {
                if (loading) return;
                reloadRequested = true;
                service.Refresh();
            }
            void More()
            {
                if(loading || before==0)return;
                loading=true;
                status.text=F("Loading more…","正在加载更多…");
                FriendsClient.Instance.Request<ReportInbox>("notifications/?before="+before,null,page=>
                {
                    loading=false;
                    loadedMore=true;
                    Add(page,false);
                    Render();
                },error=>{loading=false;if(status!=null)status.text=error;});
            }
            var moreButton=ClientButton(box,F("More / refresh","更多 / 刷新"),.72f,.035f,.24f,.08f,()=>
            {
                if(before==0) Refresh(); else More();
            });
            gestures = UseMobileList(list, Refresh, More, mobile =>
            {
                moreButton.gameObject.SetActive(!mobile);
                status.rectTransform.anchorMax = new Vector2(mobile ? .96f : .70f, .105f);
            });
            service.Changed+=Render;box.gameObject.AddComponent<FriendViewLifetime>().Released=()=>service.Changed-=Render;
            Render();service.Refresh();GuardNotificationAccount(box,dialog);
        }
        void OpenScheduleNotice(ScheduleNoticeInfo notice)
        {
            if(notice==null||!Guid.TryParse(notice.schedule_id,out _))return;
            FriendsClient.Instance.Request<FriendResult>("notifications/schedules/"+notice.id+"/",
                new FriendResult(),_=>
                {
                    ReportDeliveryClient.Instance.Refresh();
                    ShowScheduleDetail(notice.schedule_id,notice.@event=="report_pending");
                },error=>
                {
                    // A stale notice must not prevent the participant from opening
                    // the appointment through its participant-only endpoint.
                    ShowScheduleDetail(notice.schedule_id,notice.@event=="report_pending");
                });
        }
        void OpenReportNotice(long id) => OpenSharedReport("notifications/"+id+"/", false);
        void OpenSharedReport(string path, bool fromReports)
        {
            if(fromReports&&IsHomeMenuActive&&_activeHomeNav!="reports")ShowHomeSection("reports");
            var box=ClientDialog(F("Session report","会话报告"),1000,800);
            var card=(RectTransform)box;
            StyleFriendDialog(box);
            var title=box.GetComponentInChildren<TMP_Text>();
            title.enableWordWrapping=false;
            title.fontSizeMin=12;
            var close=box.Find("Close").GetComponent<Button>();
            var sheetHandle=box.Find("SheetHandle");
            if(sheetHandle!=null)sheetHandle.gameObject.SetActive(false);
            var dialog=_clientDialog;int user=BackendClient.Instance.UserId,epoch=LocalAccountStorage.Epoch;
            bool Current()=>box!=null && _clientDialog==dialog && BackendClient.Instance.IsLoggedIn &&
                BackendClient.Instance.UserId==user && LocalAccountStorage.Epoch==epoch;
            var status=ClientText(box,"",13,0,0,1,0,HomeMuted);
            status.name="ReceivedReportStatus";
            status.rectTransform.offsetMin=new Vector2(12,4);
            status.rectTransform.offsetMax=new Vector2(-12,30);
            var content=ClientScroll(box,"ReceivedReportDocument",0,0,1,1);
            var documentViewport=(RectTransform)content.parent;
            documentViewport.GetComponent<Image>().color=new Color(.98f,.985f,.98f);
            var layout=content.GetComponent<VerticalLayoutGroup>();
            layout.padding=new RectOffset(24,24,20,24);layout.spacing=12;
            var ink=new Color(.09f,.16f,.19f);var teal=new Color(.03f,.43f,.40f);
            const float appBarHeight=54;
            const float documentInset=6;
            void SetStatus(string message)
            {
                bool visible=!string.IsNullOrWhiteSpace(message);
                status.text=visible?message:"";
                status.gameObject.SetActive(visible);
                WorkspaceLayout.Body(documentViewport,0,1,appBarHeight,visible?34:documentInset,documentInset,documentInset);
            }
            void DocumentText(string value,int size,Color color,bool heading=false)
            {
                var row=ClientRow(content,heading?"SectionHeading":"Paragraph",40);
                row.GetComponent<Image>().color=heading?new Color(.89f,.95f,.93f):new Color(.98f,.985f,.98f);
                var text=ClientText(row,value??"",size,.02f,0,.96f,1,color);
                text.richText=false;text.enableWordWrapping=true;text.alignment=TextAlignmentOptions.MidlineLeft;
                if(heading)text.fontStyle=FontStyles.Bold;
                Canvas.ForceUpdateCanvases();
                float width=Mathf.Max(100,((RectTransform)content).rect.width-60);
                row.GetComponent<LayoutElement>().preferredHeight=Mathf.Max(40,text.GetPreferredValues(text.text,width,0).y+20);
            }
            SharedReportInfo loaded=null;
            Button export=null;
            export=ClientButton(box,F("Export PDF","导出 PDF"),0,0,0,0,()=>
            {
                if(!Current() || loaded==null)return;
                export.interactable=false;SetStatus(Localization.Get("reports.pdf_downloading"));
                string id=loaded.id;
                BackendClient.Instance.DownloadReceivedReportPdf(id,bytes=>
                {
                    if(!Current())return;
                    try
                    {
                        if(bytes==null || bytes.Length==0)throw new InvalidOperationException("Empty PDF");
                        string filename="report_"+id+".pdf";
                        string dir=System.IO.Path.Combine(LocalAccountStorage.Root,"Reports");
                        System.IO.Directory.CreateDirectory(dir);
                        NativeShare.SavePdf(filename,bytes,System.IO.Path.Combine(dir,filename));
                        SetStatus(Localization.Get("reports.pdf_saved"));
                    }
                    catch(Exception){SetStatus(F("Could not save the PDF. Please try again.","无法保存 PDF，请重试。"));}
                    export.interactable=true;
                },error=>{if(Current()){SetStatus(error);export.interactable=true;}});
            },true);
            export.name="ReceivedReportExport";
            export.interactable=false;
            StyleWorkspaceAction(export,true);
            Button back=null;
            TMP_Text backLabel=null;
            Transform backChevron=null;
            if(!fromReports)
            {
                back=ClientButton(box,F("Back to notifications","返回通知中心"),0,0,0,0,OpenNotificationCenter);
                back.name="ReceivedReportBack";
                backLabel=back.GetComponentInChildren<TMP_Text>(true);
                backLabel.gameObject.SetActive(true);
                StyleWorkspaceAction(back);
                RecordSearchGlyph.StyleBackButton(back,EntryInk);
                backChevron=back.transform.Find("BackChevron");
            }
            WorkspaceLayout.Track(card.parent,size=>
            {
                bool compact=size.x<520;
                float outerInset=compact?2:8;
                WorkspaceLayout.Body(card,0,1,outerInset,outerInset,outerInset,outerInset);
                WorkspaceLayout.Top(close.transform,1,1,4,44,-48,4);
                WorkspaceLayout.Top(export.transform,1,1,4,44,compact?-156:-184,54);
                if(back!=null)
                {
                    backLabel.gameObject.SetActive(!compact);
                    backChevron.gameObject.SetActive(compact);
                    if(compact)
                        WorkspaceLayout.Top(back.transform,0,0,4,44,4,-48);
                    else
                        WorkspaceLayout.Top(back.transform,1,1,4,44,-366,190);
                }
                WorkspaceLayout.Top(title.transform,0,1,4,44,compact&&back!=null?56:16,
                    compact?164:back!=null?376:194);
            });
            SetStatus(F("Loading…","加载中…"));
            FriendsClient.Instance.Request<SharedReportInfo>(path,null,report=>{
                if(!Current())return;
                loaded=report;
                if(!string.IsNullOrEmpty(report.rich_html))
                {
                    content.gameObject.SetActive(false);
                    var native=ClientRect(documentViewport,"Rich received report",0,0,1,1);
                    native.gameObject.AddComponent<Sandplay.UI.RichReportEditor>().Initialize(native,
                        new Sandplay.UI.RichReportEditor.Document {html=report.rich_html,readOnly=true,light=true},
                        Current,null,null,message=>{if(Current())SetStatus(message);});
                }
                else
                {
                DocumentText(F("SESSION REPORT","会话报告"),25,ink);
                DocumentText(report.table_name,20,teal);
                string issued=DateTimeOffset.TryParse(report.created,out var date)?date.ToLocalTime().ToString("f",Localization.Culture):report.created;
                DocumentText(F("Client: ","来访者：")+(report.client_name??"")+"\n"+
                    F("Therapist: ","治疗师：")+report.author_name+"\n"+F("Issued: ","签发日期：")+issued+"\n"+
                    F("Revision: ","版本：")+report.revision,14,ink);
                if(report.source=="ai")DocumentText(F("AI-assisted reflection","AI 辅助反思"),14,teal);
                if(report.sections!=null && report.sections.Length>0)
                    foreach(var section in report.sections)
                    {
                        if(!string.IsNullOrWhiteSpace(section.heading))DocumentText(section.heading,18,teal,true);
                        if(!string.IsNullOrWhiteSpace(section.body))DocumentText(section.body,16,ink);
                    }
                else DocumentText(report.text,16,ink);
                DocumentText(F("Report ID: ","报告编号：")+report.id,11,new Color(.38f,.45f,.48f));
                }
                SetStatus("");export.interactable=true;
                Canvas.ForceUpdateCanvases();content.parent.GetComponent<ScrollRect>().verticalNormalizedPosition=1;
                FriendsClient.Instance.Request<FriendResult>(path,new FriendResult(),_=>ReportDeliveryClient.Instance.Refresh(),error=>{if(Current())SetStatus(error);});
            },error=>{if(Current())SetStatus(error);});
            StartCoroutine(Guard());IEnumerator Guard(){while(box!=null){if(!Current()){Destroy(dialog);yield break;}yield return new WaitForSeconds(.5f);}}
        }
        [Serializable] private sealed class ClientReportPublication
        {
            public string local_id, table_name, source, text, rich_html, organization_id, organization_client_id;
            public int revision, client_user_id;
            public bool send_to_client = true;
        }

        private void SendSavedReportToClientLegacy(string board, AnalysisReport report, Button button, TMP_Text status)
        {
            if (report == null || !SessionManager.CanEditReport(report)) return;
            var manager = SessionManager.Instance;
            var session = manager.LoadSessionData(board);
            if (session == null) return;
            bool organization = !string.IsNullOrEmpty(session.OrganizationId) && !string.IsNullOrEmpty(session.OrganizationClientId);
            var client = organization ? null : ClientStore.GetAll().Find(item => item.Id == session.ClientId);
            if (!organization && (client?.Account == null || client.Account.UserId <= 0 || client.Account.Backend != BackendClient.BaseUrl))
            {
                status.text = F("Link this client to their account before sending a report.", "请先将此来访者关联到其账户，再发送报告。");
                return;
            }
            if (!ReportSharingText.TryPublication(report, out var text, out var error))
            { status.text = Localization.Get(error); return; }
            int account = BackendClient.Instance.UserId, epoch = LocalAccountStorage.Epoch;
            string revisionKey = "shared_reports_" + account + "_revision_" + report.ReportId;
            bool Current() => this != null && button != null && status != null &&
                BackendClient.Instance.UserId == account && LocalAccountStorage.Epoch == epoch;
            button.interactable = false;
            status.text = F("Sending report…", "正在发送报告…");
            FriendsClient.Instance.Request<SharedReportInfo>("reports/publish/", new ClientReportPublication {
                local_id = report.ReportId, table_name = board, source = report.Source, text = text, rich_html = RichReportDocument.ExportHtml(report),
                revision = PlayerPrefs.GetInt(revisionKey, 0), client_user_id = client?.Account?.UserId ?? 0,
                organization_id = session.OrganizationId, organization_client_id = session.OrganizationClientId
            }, sent => {
                if (BackendClient.Instance.UserId != account || LocalAccountStorage.Epoch != epoch) return;
                PlayerPrefs.SetInt(revisionKey, sent.revision); PlayerPrefs.Save();
                if (!Current()) return;
                button.interactable = true;
                status.text = F("Sent to client. The report is available in their Reports tab and a notification has been created.",
                    "已发送给来访者。报告已显示在其报告页面，并已生成通知。");
            }, failure => {
                if (!Current()) return;
                button.interactable = true;
                status.text = F("Report was not sent: ", "报告未发送：") + failure;
            });
        }

        void OpenReportSharing(string board,AnalysisReport report)
        {
            if(report==null || !SessionManager.CanEditReport(report) || !BackendClient.Instance.IsTherapistAccount)return;
            var service=ReportDeliveryClient.Instance;
            var box=ClientDialog(F("Share & notify","共享并通知"),720,680);StyleFriendDialog(box);var dialog=_clientDialog;
            var saved=service.Recipients(board);
            ClientText(box,Localization.Get("sharing.auto_notice"),15,.04f,.64f,.92f,.19f,HomeText);
            ClientText(box,F("Table owner ID","沙盘所有者 ID"),14,.04f,.58f,.92f,.05f,HomeText);
            var owner=ClientInput(box,saved?.owner_code??FriendsClient.Instance.State?.me?.friend_code??"",F("6 letters","6 位字母"),.04f,.50f,.92f,.075f,6);StyleReportInput(owner);
            ClientText(box,F("Client ID","来访者 ID"),14,.04f,.43f,.92f,.05f,HomeText);
            var client=ClientInput(box,saved?.client_code??"",F("6 letters","6 位字母"),.04f,.35f,.92f,.075f,6);StyleReportInput(client);
            var info=ClientText(box,Localization.Get("sharing.recipient_notice"),14,.04f,.15f,.92f,.17f,HomeMuted);info.richText=false;
            GuardNotificationAccount(box,dialog);
            if(saved!=null)ClientButton(box,F("Stop future sharing","停止后续共享"),.04f,.85f,.92f,.06f,()=>{service.StopSharing(board);if(info!=null)info.text=F("Future sharing stopped. Previously shared reports remain available to recipients.","已停止后续共享。接收者仍可查看此前共享的报告。");});
            int sharingUser=BackendClient.Instance.UserId;
            string verifiedOwner=null,verifiedClient=null;bool busy=false;
            var confirm=ClientButton(box,F("Verify recipients","核对接收者"),.04f,.04f,.92f,.085f,()=>{});
            confirm.onClick.AddListener(()=>{
                if(busy || !BackendClient.Instance.IsLoggedIn || BackendClient.Instance.UserId!=sharingUser || box==null || _clientDialog!=dialog)return;string o=owner.text.Trim().ToUpperInvariant(),c=client.text.Trim().ToUpperInvariant();
                if(o.Length!=6 || c.Length!=6){info.text=F("Enter both 6-letter IDs.","请输入双方的 6 位字母 ID。");return;}
                if(o==verifiedOwner && c==verifiedClient)
                {
                    ReviewSharedReport(box,board,report,reviewed=>
                    {
                        if(box==null || _clientDialog!=dialog || BackendClient.Instance.UserId!=sharingUser || owner.text.Trim().ToUpperInvariant()!=o || client.text.Trim().ToUpperInvariant()!=c)return;
                        service.Configure(board,new ReportRecipients{owner_code=o,client_code=c});service.Queue(board,reviewed);
                        info.text=F("Queued. Delivery status appears in the notification center. Keep the app open while syncing.","已排队。同步时请保持应用打开，可在通知中心查看状态。");confirm.interactable=false;
                    });
                    return;
                }
                busy=true;
                FriendsClient.Instance.Request<FriendPerson>("search/?code="+Uri.EscapeDataString(o),null,a=>FriendsClient.Instance.Request<FriendPerson>("search/?code="+Uri.EscapeDataString(c),null,b=>{
                    busy=false;if(box==null || _clientDialog!=dialog)return;verifiedOwner=o;verifiedClient=c;
                    info.text=F("Owner: ","所有者：")+a.name+" ("+o+")\n"+F("Client: ","来访者：")+b.name+" ("+c+")";
                    confirm.GetComponentInChildren<TMP_Text>().text=Localization.Get("sharing.review_button");
                },error=>{busy=false;if(info!=null)info.text=error;}),error=>{busy=false;if(info!=null)info.text=error;});
            });
        }
    }
}
