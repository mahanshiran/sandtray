using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Sandplay.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        bool _notificationHeadsUpWired;
        bool _notificationHeadsUpSeeded;
        int _notificationHeadsUpUser;
        readonly HashSet<long> _seenSessionInvitations=new HashSet<long>();
        readonly HashSet<long> _expectedSessionInvitations=new HashSet<long>();
        GameObject _notificationHeadsUp;
        Coroutine _notificationHeadsUpRoutine;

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
            var service=ReportDeliveryClient.Instance;service.EnsureAccount();
            var box=ClientDialog(F("Reports","报告"),960,760);StyleFriendDialog(box);
            var dialog=_clientDialog;int user=BackendClient.Instance.UserId;
            var status=ClientText(box,F("Reports shared with you by your therapist","治疗师与您共享的报告"),14,.04f,.78f,.92f,.065f,HomeMuted);
            status.richText=false;
            var list=ClientScroll(box,"ReceivedReports",.03f,.15f,.94f,.62f);
            int offset=0;bool loading=false;
            Button previous=null,next=null;
            bool Current()=>box!=null && _clientDialog==dialog && BackendClient.Instance.IsLoggedIn && BackendClient.Instance.UserId==user;
            void Load()
            {
                if(loading || !Current())return;
                loading=true;previous.interactable=next.interactable=false;
                status.text=F("Loading reports…","正在加载报告…");
                FriendsClient.Instance.Request<ReceivedReportPage>("reports/received/?offset="+offset,null,page=>
                {
                    if(!Current())return;
                    loading=false;ClearClientChildren(list);
                    previous.interactable=offset>0;next.interactable=page.more;
                    status.text=F("Reports shared with you by your therapist","治疗师与您共享的报告");
                    var items=page.items??Array.Empty<ReportNoticeInfo>();
                    if(items.Length==0)ClientText(ClientRow(list,"Empty",90),F("No reports yet. Reports your therapist shares will appear here.","暂无报告。治疗师共享的报告将显示在此处。"),16,.04f,0,.92f,1,HomeMuted);
                    foreach(var item in items)
                    {
                        var row=ClientRow(list,"SharedReport",100);
                        string date=DateTimeOffset.TryParse(item.created,out var created)?created.ToLocalTime().ToString("g"):item.created;
                        var button=ClientButton(row,(item.read?"":"● ")+item.table_name+"\n"+item.author_name+" · "+date,.02f,.04f,.96f,.92f,
                            ()=>OpenSharedReport("reports/received/"+item.report_id+"/",true));
                        var text=button.GetComponentInChildren<TMP_Text>();
                        text.richText=false;text.alignment=TextAlignmentOptions.Left;text.margin=new Vector4(14,0,8,0);
                    }
                },error=>{if(!Current())return;loading=false;status.text=error;previous.interactable=offset>0;});
            }
            previous=ClientButton(box,F("Previous","上一页"),.04f,.04f,.26f,.075f,()=>{offset=Math.Max(0,offset-50);Load();});
            ClientButton(box,F("Refresh","刷新"),.37f,.04f,.26f,.075f,()=>{if(loading)return;offset=0;Load();service.Refresh();});
            next=ClientButton(box,F("Next","下一页"),.70f,.04f,.26f,.075f,()=>{offset+=50;Load();});
            service.Changed+=Load;
            box.gameObject.AddComponent<FriendViewLifetime>().Released=()=>service.Changed-=Load;
            GuardNotificationAccount(box,dialog);Load();service.Refresh();
        }

        void WireNotificationCenter(Transform bell)
        {
            var service=ReportDeliveryClient.Instance;service.EnsureAccount();
            EnsureNotificationHeadsUp();
            var badge=CreateRequestBadge(bell);badge.transform.parent.name="ReportNotificationsBadge";
            void Render(){if(badge==null)return;int count=service.Inbox?.unread??0;badge.transform.parent.gameObject.SetActive(count>0);badge.text=count>99?"99+":count.ToString();}
            service.Changed+=Render;bell.gameObject.AddComponent<FriendViewLifetime>().Released=()=>service.Changed-=Render;Render();
            bell.GetComponent<UnityEngine.UI.Button>().onClick.AddListener(OpenNotificationCenter);
        }

        void EnsureNotificationHeadsUp()
        {
            if(_notificationHeadsUpWired)return;
            _notificationHeadsUpWired=true;
            ReportDeliveryClient.Instance.Changed+=OnNotificationInboxChanged;
            OnNotificationInboxChanged();
        }

        void UnwireNotificationHeadsUp()
        {
            if(!_notificationHeadsUpWired)return;
            _notificationHeadsUpWired=false;
            if(ReportDeliveryClient.Instance!=null)
                ReportDeliveryClient.Instance.Changed-=OnNotificationInboxChanged;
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
            var dialog=_clientDialog;var list=ClientScroll(box,"Notices",.03f,.13f,.94f,.71f);
            var status=ClientText(box,"",12,.04f,.045f,.66f,.06f,HomeMuted);status.richText=false;
            long before=0;bool loading=false;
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
                if(clear){ClearClientChildren(list);orderedRows.Clear();}before=page.before;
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
            if(service.Inbox!=null)Add(service.Inbox,true);
            void Render(){if(box==null)return;status.text=service.Error??(service.PendingCount>0?F("Reports waiting to upload: ","等待上传的报告：")+service.PendingCount:F("Reports shared with you","与你共享的报告"));if(service.Inbox!=null && before==0)Add(service.Inbox,true);}
            service.Changed+=Render;box.gameObject.AddComponent<FriendViewLifetime>().Released=()=>service.Changed-=Render;
            ClientButton(box,F("More / refresh","更多 / 刷新"),.72f,.035f,.24f,.08f,()=>{
                if(loading)return;if(before==0){service.Refresh();return;}loading=true;
                FriendsClient.Instance.Request<ReportInbox>("notifications/?before="+before,null,page=>{loading=false;Add(page,false);},error=>{loading=false;if(status!=null)status.text=error;});
            });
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
            var box=ClientDialog(F("Session report","会话报告"),1000,800);
            var card=(RectTransform)box;
            card.anchorMin=new Vector2(.07f,.04f);card.anchorMax=new Vector2(.94f,.95f);
            card.offsetMin=card.offsetMax=Vector2.zero;
            StyleFriendDialog(box);
            var dialog=_clientDialog;int user=BackendClient.Instance.UserId,epoch=LocalAccountStorage.Epoch;
            bool Current()=>box!=null && _clientDialog==dialog && BackendClient.Instance.IsLoggedIn &&
                BackendClient.Instance.UserId==user && LocalAccountStorage.Epoch==epoch;
            var status=ClientText(box,F("Loading…","加载中…"),12,.04f,.10f,.92f,.045f,HomeMuted);status.richText=false;
            var content=ClientScroll(box,"ReceivedReportDocument",.04f,.16f,.92f,.66f);
            content.parent.GetComponent<Image>().color=new Color(.98f,.985f,.98f);
            var layout=content.GetComponent<VerticalLayoutGroup>();
            layout.padding=new RectOffset(24,24,20,24);layout.spacing=12;
            var ink=new Color(.09f,.16f,.19f);var teal=new Color(.03f,.43f,.40f);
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
            export=ClientButton(box,F("Export PDF","导出 PDF"),.515f,.025f,.445f,.065f,()=>
            {
                if(!Current() || loaded==null)return;
                export.interactable=false;status.text=Localization.Get("reports.pdf_downloading");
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
                        status.text=Localization.Get("reports.pdf_saved");
                    }
                    catch(Exception){status.text=F("Could not save the PDF. Please try again.","无法保存 PDF，请重试。");}
                    export.interactable=true;
                },error=>{if(Current()){status.text=error;export.interactable=true;}});
            },true);
            export.interactable=false;
            FriendsClient.Instance.Request<SharedReportInfo>(path,null,report=>{
                if(!Current())return;
                loaded=report;
                if(!string.IsNullOrEmpty(report.rich_html))
                {
                    var viewport=(RectTransform)content.parent;content.gameObject.SetActive(false);
                    var native=ClientRect(box,"Rich received report",.04f,.16f,.92f,.66f);
                    native.gameObject.AddComponent<Sandplay.UI.RichReportEditor>().Initialize(native,
                        new Sandplay.UI.RichReportEditor.Document {html=report.rich_html,readOnly=true,light=true},
                        Current,null,null,message=>{if(Current())status.text=message;});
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
                status.text="";export.interactable=true;
                Canvas.ForceUpdateCanvases();content.parent.GetComponent<ScrollRect>().verticalNormalizedPosition=1;
                FriendsClient.Instance.Request<FriendResult>(path,new FriendResult(),_=>ReportDeliveryClient.Instance.Refresh(),error=>{if(Current())status.text=error;});
            },error=>{if(Current())status.text=error;});
            ClientButton(box,fromReports?F("Back to reports","返回报告"):F("Back to notifications","返回通知中心"),.04f,.025f,.445f,.065f,()=>{if(fromReports)OpenReceivedReports();else OpenNotificationCenter();});
            StartCoroutine(Guard());IEnumerator Guard(){while(box!=null){if(!Current()){Destroy(dialog);yield break;}yield return new WaitForSeconds(.5f);}}
        }
        [Serializable] private sealed class ClientReportPublication
        {
            public string local_id, table_name, source, text, rich_html, organization_id, organization_client_id;
            public int revision, client_user_id;
            public bool send_to_client = true;
        }

        [Serializable] private class ProfileReportRecipient { public string name,email,digest;public bool client_self,supports_rich_reports; }
        [Serializable] private class ProfileReportDelivery { public string id,status,recipient_name,email; }
        [Serializable] private class ProfileReportRequest { public string client_id,local_id,table_name,source,text,rich_html,recipient_digest,schedule_id; }
        private void SendSavedReportToClient(string board,AnalysisReport report,Button button,TMP_Text status)
        {
            if(report==null||!SessionManager.CanEditReport(report))return;
            var manager=SessionManager.Instance;var session=manager.LoadSessionData(board);
            if(session==null)return;
            if(!string.IsNullOrEmpty(session.OrganizationId)) {SendSavedReportToClientLegacy(board,report,button,status);return;}
            var client=ClientStore.GetAll().Find(item=>item.Id==session.ClientId);
            if(client==null){status.text=F("Assign this table to a client before sending its report.","请先将此沙盘分配给来访者，再发送报告。");return;}
            if(!ReportSharingText.TryPublication(report,out var text,out var error)){status.text=Localization.Get(error);return;}
            int owner=BackendClient.Instance.UserId,epoch=LocalAccountStorage.Epoch;
            string expectedText=report.ResultText,expectedFingerprint=ReportSharingText.Fingerprint(report);
            string reportTitle=string.IsNullOrEmpty(session.ScheduledReviewId)?board:client.Name+F(" · Test report"," · 测试报告");
            var dialog=_clientDialog;var host=dialog!=null?dialog.transform.Find("Card"):null;
            if(host==null)return;
            var overlay=ClientRect(host,"ReportRecipientReview",0,0,1,1);
            overlay.gameObject.AddComponent<Image>().color=HomeCard;
            ClientText(overlay,F("Send report","发送报告"),20,.04f,.89f,.92f,.08f,HomeText);
            var recipientText=ClientText(overlay,F("Loading recipient from the client profile…","正在从来访者资料加载接收人…"),14,.04f,.70f,.92f,.17f,HomeText);recipientText.richText=false;
            var preview=ClientScroll(overlay,"ReportToSend",.04f,.23f,.92f,.44f);
            var row=ClientRow(preview,"PublicReport",100);
            var body=ClientText(row,text,14,.03f,0,.94f,1,HomeText);body.richText=false;
            Canvas.ForceUpdateCanvases();
            row.GetComponent<LayoutElement>().preferredHeight=Mathf.Max(100,body.GetPreferredValues(text,Mathf.Max(180,((RectTransform)host).rect.width*.84f),0).y+24);
            var info=ClientText(overlay,"",12,.04f,.13f,.92f,.08f,HomeMuted);info.richText=false;
            bool Current()=>overlay!=null&&dialog!=null&&_clientDialog==dialog&&BackendClient.Instance.UserId==owner&&LocalAccountStorage.Epoch==epoch;
            if (RichReportDocument.IsRich(report))
            {
                preview.parent.gameObject.SetActive(false);
                var formattedPreview=ClientRect(overlay,"FormattedReportToSend",.04f,.23f,.92f,.44f);
                formattedPreview.gameObject.AddComponent<Sandplay.UI.RichReportEditor>().Initialize(formattedPreview,
                    new Sandplay.UI.RichReportEditor.Document {html=RichReportDocument.ExportHtml(report),readOnly=true,light=true},
                    Current,null,null,message=>{if(Current())info.text=message;});
            }
            button.interactable=false;
            void Close(){if(button!=null)button.interactable=true;if(overlay!=null){overlay.gameObject.SetActive(false);if(Application.isPlaying)Destroy(overlay.gameObject);else DestroyImmediate(overlay.gameObject);}}
            var cancel=ClientButton(overlay,F("Cancel","取消"),.04f,.035f,.44f,.07f,Close);
            ProfileReportRecipient recipient=null;
            Button send=null;
            send=ClientButton(overlay,F("Send report","发送报告"),.52f,.035f,.44f,.07f,()=>
            {
                if(!Current()||recipient==null)return;
                if(!manager.IsCurrentReportText(board,report.ReportId,expectedText)||ReportSharingText.Fingerprint(manager.LoadSessionData(board).Reports.Find(r=>r.ReportId==report.ReportId))!=expectedFingerprint){info.text=F("The report changed. Reopen it before sending.","报告已更改，请重新打开后发送。");return;}
                send.interactable=false;info.text=F("Queuing report…","正在加入报告发送队列…");
                FriendsClient.Instance.Request<ProfileReportDelivery>("reports/deliver/",new ProfileReportRequest{client_id=client.Id,
                    local_id=report.ReportId,table_name=reportTitle,source=report.Source=="ai"?"ai":"manual",text=text,rich_html=RichReportDocument.ExportHtml(report),recipient_digest=recipient.digest,
                    schedule_id=session.ScheduledReviewId},job=>
                {
                    if(!Current())return;
                    cancel.GetComponentInChildren<TMP_Text>().text=F("Done","完成");
                    ShowDelivery(job);if(job.status=="pending"||job.status=="sending")StartCoroutine(Poll(job.id));
                },failure=>{if(Current()){send.interactable=true;info.text=failure;}});
            },true);send.interactable=false;
            void ShowDelivery(ProfileReportDelivery job)
            {
                string message=job.status=="sent"?F("Sent to ","已发送至 ")+job.email:
                    job.status=="pending"||job.status=="sending"?F("Queued for ","已排队发送至 ")+job.email:
                    job.status=="cancelled"?F("Receiver settings changed. Close and review the current recipient.","接收人设置已更改，请关闭后重新核对。"):F("Delivery could not be confirmed. Check the recipient's inbox before sending again.","尚无法确认送达。再次发送前请先检查接收人邮箱。");
                info.text=message;if(status!=null)status.text=message;
            }
            IEnumerator Poll(string id)
            {
                double until=Time.realtimeSinceStartupAsDouble+45;
                bool finished=false;
                while(Current()&&!finished&&Time.realtimeSinceStartupAsDouble<until)
                {
                    yield return new WaitForSecondsRealtime(2);if(!Current())yield break;
                    bool done=false;
                    FriendsClient.Instance.Request<ProfileReportDelivery>("reports/deliver/"+id+"/",null,job=>
                    {done=true;if(Current()){ShowDelivery(job);finished=job.status!="pending"&&job.status!="sending";}},_=>done=true);
                    double started=Time.realtimeSinceStartupAsDouble;
                    while(Current()&&!done&&Time.realtimeSinceStartupAsDouble-started<16)yield return null;
                }
            }
            StartCoroutine(LoadRecipient());
            IEnumerator LoadRecipient()
            {
                var sync=PersonalClientSyncClient.Instance;sync.Refresh();double start=Time.realtimeSinceStartupAsDouble;
                while(Current()&&sync.Busy&&Time.realtimeSinceStartupAsDouble-start<20)yield return null;
                if(!Current())yield break;
                if(sync.Busy){info.text=F("The client profile is still syncing. Please try again shortly.","来访者资料仍在同步，请稍后重试。");yield break;}
                FriendsClient.Instance.Request<ProfileReportRecipient>("reports/deliver/?client_id="+Uri.EscapeDataString(client.Id),null,value=>
                {
                    if(!Current())return;recipient=value;
                    if(RichReportDocument.IsRich(report)&&!value.supports_rich_reports)
                    {info.text=F("The server needs the report-editor update before formatted reports can be sent.","服务器需要更新报告编辑器后才能发送格式化报告。");return;}
                    recipientText.text=F("Report recipient: ","报告接收人：")+value.name+"\n"+value.email+"\n"+
                        (value.client_self?F("Client himself · from client profile","来访者本人 · 按资料设置"):F("Named receiver only · from client profile","仅指定接收人 · 按资料设置"));
                    info.text=value.client_self&&!string.IsNullOrEmpty(session.ScheduledReviewId)
                        ?F("The client will receive the PDF by email and can read the report in Sandtray.","来访者将收到 PDF 邮件，并可在 Sandtray 中查看报告。")
                        :F("The saved report will be emailed as a PDF to this recipient.","将把已保存报告的 PDF 发送至此接收人的邮箱。");
                    send.interactable=true;
                },failure=>{if(Current())info.text=failure;});
            }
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
