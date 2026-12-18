using System;
using System.Collections;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Sandplay.Data;
using Sandplay.UI;
namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private Button _scheduleNewRequest;
        private Button _scheduleTestRequest;
        private Button _scheduleRefresh;
        private Transform _scheduleListContent;
        private TMP_Text _scheduleStatus;
        private Button _schedulePrevious;
        private Button _scheduleNext;
        private Button _scheduleUpcomingTab;
        private Button _scheduleOngoingTab;
        private Button _scheduleEndedTab;
        private TMP_Text _scheduleOngoingBadge;
        private TMP_Text _scheduleNavBadge;
        private int _scheduleOffset;
        private int _scheduleRequest;
        private int _scheduleFilter;
        private MobileListGestures _scheduleGestures;
        private int _schedulePhoneNextOffset;
        private readonly HashSet<string> _schedulePhoneFirstPage = new();
        private ScheduledSession[] _scheduleItemsCache;
        private int? _scheduleServerOngoingCount;

        string ScheduleState(string state)=>state=="pending"?F("Awaiting client response","等待来访者回复"):state=="accepted"?F("Confirmed","已确认"):state=="in_progress"?F("In session","会话进行中"):state=="completed"?F("Ended","已结束"):state=="cancelled"?F("Cancelled","已取消"):state=="declined"?F("Declined","已拒绝"):F("Expired","已过期");
        private string ScheduledSessionState(ScheduledSession item)
        {
            if (item.auto_submitted && item.status == "completed") return F("Auto-submitted", "已自动提交");
            if (ScheduleHasEnded(item, DateTimeOffset.Now) &&
                item.status != "cancelled" && item.status != "declined" && item.status != "expired")
                return ScheduleState("completed");
            if (item.status == "in_progress")
            {
                if (item.kind == "online" && !IsValidJoinRoomCode(item.room_code)) return F("Paused", "已暂停");
            }
            return ScheduleState(item.status);
        }
        string ScheduleTime(ScheduledSession item)
        {
            if(!DateTimeOffset.TryParse(item.starts_at,out var start))return "";
            string label=start.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            if(DateTimeOffset.TryParse(item.ends_at,out var end))
            {
                var localEnd=end.ToLocalTime();
                return label+" – "+localEnd.ToString(localEnd.Date==start.ToLocalTime().Date?"HH:mm zzz":"yyyy-MM-dd HH:mm zzz");
            }
            return start.ToLocalTime().ToString("yyyy-MM-dd HH:mm zzz");
        }

        private string TestTimingDescription(ScheduledSession item)
        {
            if(item.timing_mode=="flexible")
            {
                string closes=DateTimeOffset.TryParse(item.ends_at,out var end)?end.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):"";
                return F("Entry closes: ","最晚进入：")+closes+F(". A full time limit from first entry; you may finish later. Reconnecting does not reset it.","。首次进入后获得完整时限，可晚于此时间完成；重新连接不会重置计时。");
            }
            return F("Fixed start: late entry has only the remaining time.","统一开始：迟到者仅获得剩余时间。");
        }

        internal static bool ScheduleHasEnded(ScheduledSession item, DateTimeOffset now)
        {
            if (item == null) return false;
            if (item.status == "completed" || DateTimeOffset.TryParse(item.ended_at, out _)) return true;
            if (DateTimeOffset.TryParse(item.server_time, out var serverNow)) now = serverNow;
            return item.kind == "test" && DateTimeOffset.TryParse(item.deadline, out var deadline) && now >= deadline;
        }

        private bool IsScheduleOngoing(ScheduledSession item) => item != null && ScheduleCategory(item) == 1;

        private int ScheduleCategory(ScheduledSession item)
        {
            if (item == null) return 0;
            var now = DateTimeOffset.Now;
            if (ScheduleHasEnded(item, now) || item.status == "cancelled" ||
                item.status == "declined" || item.status == "expired") return 2;
            if (item.status == "in_progress") return 1;
            if (!DateTimeOffset.TryParse(item.starts_at, out var start) || now < start) return 0;
            if (item.kind != "test" && item.status == "pending") return 2;
            return 1;
        }

        private static string ScheduleQuery(int offset, int filter) =>
            "?offset=" + offset + "&state=" + (filter == 2 ? "ended" : filter == 1 ? "ongoing" : "upcoming");

        private void SetScheduleFilter(int filter)
        {
            _scheduleFilter = filter;
            _scheduleOffset = 0;
            RefreshSchedulesPage();
        }

        private void EnsureScheduleNavBadge()
        {
            if (_scheduleNavBadge != null || !_homeNavItems.TryGetValue("schedules", out var nav) || nav == null) return;
            _scheduleNavBadge = CreateHomeNavigationBadge(nav.transform);
            _scheduleNavBadge.transform.parent.name = "OngoingBadge";
            _scheduleNavBadge.transform.parent.gameObject.SetActive(false);
        }

        private void UpdateScheduleBadges(ScheduledSession[] items)
        {
            int ongoing = _scheduleServerOngoingCount ?? (items == null ? 0 : items.Count(IsScheduleOngoing));
            if (_scheduleOngoingBadge != null)
            {
                var badge = (RectTransform)_scheduleOngoingBadge.transform.parent;
                bool show = ongoing > 0;
                if (badge.gameObject.activeSelf != show)
                {
                    var label = (RectTransform)badge.parent;
                    label.offsetMax = new Vector2(show ? -badge.rect.width - 2 : 0, label.offsetMax.y);
                    badge.gameObject.SetActive(show);
                }
                _scheduleOngoingBadge.text = ongoing > 99 ? "99+" : ongoing.ToString();
            }
            if (_scheduleNavBadge != null)
            {
                _scheduleNavBadge.text = ongoing > 99 ? "99+" : ongoing.ToString();
                _scheduleNavBadge.transform.parent.gameObject.SetActive(ongoing > 0);
            }
        }

        private void RefreshScheduleBadgeClock()
        {
            if (_scheduleItemsCache != null) UpdateScheduleBadges(_scheduleItemsCache);
        }

        private void RefreshScheduleBadgeData()
        {
            if (BackendClient.Instance == null || !BackendClient.Instance.IsLoggedIn) return;
            BackendClient.Instance.Schedules(ScheduleQuery(0, 1), null, json =>
            {
                var data = JsonUtility.FromJson<ScheduleList>(json);
                AcceptScheduleBadges(data);
            }, _ => { });
        }

        private void AcceptScheduleBadges(ScheduleList data)
        {
            _scheduleItemsCache = data?.items ?? Array.Empty<ScheduledSession>();
            _scheduleServerOngoingCount = string.IsNullOrEmpty(data?.state) ? (int?)null : data.ongoing_count;
            UpdateScheduleBadges(_scheduleItemsCache);
        }
        private ClientRecord[] LoadScheduleClientRecords()
        {
            if (!CanUsePersonalClientDirectory) return Array.Empty<ClientRecord>();
            try { return ClientStore.GetAll().ToArray(); }
            catch (Exception) { return Array.Empty<ClientRecord>(); }
        }

        private static ClientRecord ScheduledClientRecord(ScheduledSession item, int viewerId, ClientRecord[] records)
        {
            if (item.therapist_id != viewerId || !string.IsNullOrEmpty(item.organization_id) ||
                !string.IsNullOrEmpty(item.organization_client_id)) return null;
            return records.FirstOrDefault(client => client?.Account?.Backend == BackendClient.BaseUrl &&
                client.Account.UserId == item.client_id &&
                (string.IsNullOrEmpty(item.test_client_id) || client.Id == item.test_client_id));
        }

        private RectTransform AddScheduledParticipantAvatar(Transform parent, ScheduledSession item, int viewerId,
            ClientRecord[] records, float x, float y, float size)
        {
            bool viewerIsTherapist = item.therapist_id == viewerId;
            var record = ScheduledClientRecord(item, viewerId, records);
            return (RectTransform)AddScheduleAvatar(parent, viewerIsTherapist ? item.client_id : item.therapist_id,
                viewerIsTherapist ? item.client_avatar_url : item.therapist_avatar_url,
                viewerIsTherapist ? item.client_name : item.therapist_name, x, y, size, record);
        }

        private Transform AddScheduleAvatar(Transform parent,int userId,string avatarUrl,
            string displayName,float x,float y,float size,ClientRecord record=null)
        {
            var avatar=ClientRect(parent,"ParticipantAvatar",x,y,0,0);
            avatar.pivot=new Vector2(.5f,.5f);
            avatar.sizeDelta=new Vector2(size,size);
            if (record != null)
            {
                RenderClientRecordAvatar(avatar, record, 0, 0, 1, 1, avatarUrl, circular: true);
                return avatar;
            }
            var circle=avatar.gameObject.AddComponent<Image>();
            circle.sprite=Sandplay.UI.SessionAvatars.Circle();circle.color=HomeAvatarBackground;
            string initial=string.IsNullOrWhiteSpace(displayName)?"?":
                StringInfo.GetNextTextElement(displayName.Trim()).ToUpperInvariant();
            var label=ClientText(avatar,initial,Mathf.RoundToInt(Mathf.Clamp(size*.38f,14,24)),0,0,1,1,Color.white);
            label.alignment=TextAlignmentOptions.Center;
            avatar.gameObject.AddComponent<Sandplay.UI.AccountAvatar>()
                .SetPerson(userId,avatarUrl,label);
            return avatar;
        }
        public bool ScheduleLinkReady => _safeArea != null;
        public bool OpenScheduleLink(string id)
        {
            if(_safeArea==null)return false;
            if(!BackendClient.Instance.IsLoggedIn){OpenLoginScreen();return false;}
            ShowScheduleDetail(id,true);return true;
        }
        void ShowSchedules(int offset=0)
        {
            if(!BackendClient.Instance.IsLoggedIn){OpenLoginScreen();return;}
            CloseClientDialog();
            _scheduleOffset=Math.Max(0,offset);
            ShowHomeSection("schedules");
        }

        private static string ScheduleLiveSessionLabel => F("Schedule live session", "安排实时会话");
        private static string ScheduleSandtraySessionsLabel => F("Schedule sandtray sessions", "安排沙盘会话");

        private TMP_Text StyleScheduleCreationAction(Button button, bool sandtray, bool primary = false)
        {
            StyleWorkspaceAction(button, primary);
            var label = button.GetComponentInChildren<TMP_Text>();
            var icon = ClientRect(button.transform, "ScheduleKindIcon", 0, .5f, 0, 0);
            icon.sizeDelta = new Vector2(21, 21);
            icon.anchoredPosition = new Vector2(18, 0);
            AddScheduleKindGlyph(icon, sandtray, label.color);
            label.rectTransform.offsetMin = new Vector2(32, 0);
            label.rectTransform.offsetMax = new Vector2(-7, 0);
            return label;
        }

        private void BuildSchedulesPage()
        {
            _schedulesPage = CreateHomePrimaryPage("SchedulesPage");
            var page = _schedulesPage.transform;
            EnsureScheduleNavBadge();
            var heading = AddHomePageTitle(page, Localization.Get("entry.schedule"), Vector2.zero, Vector2.one);
            _scheduleNewRequest = ClientButton(page, ScheduleLiveSessionLabel,
                0, 0, 0, 0, ShowScheduleClientPicker, true);
            _scheduleTestRequest = ClientButton(page, ScheduleSandtraySessionsLabel, 0, 0, 0, 0, () => ShowTestScheduleDialog());
            var liveScheduleLabel = StyleScheduleCreationAction(_scheduleNewRequest, sandtray: false, primary: true);
            var sandtrayScheduleLabel = StyleScheduleCreationAction(_scheduleTestRequest, sandtray: true);
            _scheduleRefresh = ClientButton(page, "", 0, 0, 0, 0, RefreshSchedulesPage);
            _scheduleRefresh.name = "ScheduleRefresh";
            StyleWorkspaceAction(_scheduleRefresh);
            AddHomeIconGraphic(_scheduleRefresh.transform, "refresh", new Vector2(.22f, .22f), new Vector2(.78f, .78f), EntryInk);
            var settings = WorkspaceSettings(page);

            _scheduleUpcomingTab = ClientButton(page, F("Upcoming", "即将开始"), 0, 0, 0, 0, () => SetScheduleFilter(0));
            _scheduleOngoingTab = ClientButton(page, F("Ongoing", "进行中"), 0, 0, 0, 0, () => SetScheduleFilter(1));
            _scheduleEndedTab = ClientButton(page, F("Ended", "已结束"), 0, 0, 0, 0, () => SetScheduleFilter(2));
            var ongoingLabel = _scheduleOngoingTab.GetComponentInChildren<TMP_Text>(true);
            _scheduleOngoingBadge = CreateCountBadge(ongoingLabel.transform, "OngoingCountBadge");
            var ongoingBadge = (RectTransform)_scheduleOngoingBadge.transform.parent;
            ongoingBadge.anchorMin = ongoingBadge.anchorMax = ongoingLabel.rectTransform.pivot;
            ongoingBadge.pivot = new Vector2(0, .5f);
            ongoingLabel.OnPreRenderText += info =>
            {
                if (!ongoingBadge.gameObject.activeSelf || info.characterCount == 0) return;
                var corner = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
                for (int i = 0; i < info.characterCount; i++)
                {
                    var glyph = info.characterInfo[i];
                    if (glyph.isVisible) corner = Vector2.Max(corner, glyph.topRight);
                }
                if (float.IsNegativeInfinity(corner.x)) return;
                ongoingBadge.anchoredPosition = new Vector2(corner.x + 2,
                    Mathf.Min(corner.y, ongoingLabel.rectTransform.rect.yMax - ongoingBadge.rect.height * .5f));
            };
            _scheduleListContent = ClientScroll(page, "ScheduleList", 0, 0, 1, 1);
            _scheduleStatus = ClientText(page, "", 14, 0, 0, 0, 0, HomeMuted);
            _schedulePrevious = ClientButton(page, "‹", 0, 0, 0, 0, () =>
            {
                _scheduleOffset = Math.Max(0, _scheduleOffset - 50);
                RefreshSchedulesPage();
            });
            _scheduleNext = ClientButton(page, "›", 0, 0, 0, 0, () =>
            {
                _scheduleOffset += 50;
                RefreshSchedulesPage();
            });
            _schedulePrevious.name = "SchedulePrevious";
            _scheduleNext.name = "ScheduleNext";
            StyleWorkspaceAction(_schedulePrevious);
            StyleWorkspaceAction(_scheduleNext);
            _agendaMonthPanel = ClientRect(page, "MonthCalendar", 0, 0, 0, 0);
            _agendaDateStrip = ClientRect(page, "AgendaDateStrip", 0, 0, 0, 0);
            StyleWorkspaceCard(_agendaMonthPanel.gameObject.AddComponent<Image>());
            StyleWorkspaceCard(_agendaDateStrip.gameObject.AddComponent<Image>());
            _homePages["schedules"] = _schedulesPage;

            WorkspaceLayout.Track(page, size =>
            {
                bool client = BackendClient.Instance.IsClientAccount;
                bool therapist = CanUsePersonalClientDirectory && !client;
                bool compact = WorkspaceLayout.Compact(size);
                bool mobile = MobileListGestures.UseGestures(size);
                bool rail = therapist && !compact && size.x >= 850;
                float unit = therapist && compact ? WorkspaceLayout.PhoneUnit(size) : 1;
                float tabsTop = therapist && compact ? 111 * unit : 57;
                float tabsRight = rail ? .65f : 1;
                _agendaMonthPanel.gameObject.SetActive(rail);
                _agendaDateStrip.gameObject.SetActive(therapist && !rail);
                settings.gameObject.SetActive(therapist && compact);
                WorkspaceLayout.Top(settings.transform, 1, 1, 1, 44 * unit, -44 * unit);
                WorkspaceLayout.Top(heading.transform, 0, 1, 0, 47 * unit, 0,
                    mobile ? (therapist && compact ? 52 * unit : 0) : client ? 52 : compact ? 105 * unit : 520);
                WorkspaceLayout.Top(_scheduleRefresh.transform, 1, 1, 1, 44 * unit,
                    therapist && compact ? -96 * unit : -44, therapist && compact ? 52 * unit : 0);
                const float liveActionShare = .44f;
                WorkspaceLayout.Top(_scheduleNewRequest.transform, compact ? 0 : 1, compact ? liveActionShare : 1,
                    compact ? 55 * unit : 1, 46 * unit, compact ? 0 : -512, compact ? 5 : 297);
                WorkspaceLayout.Top(_scheduleTestRequest.transform, compact ? liveActionShare : 1, 1,
                    compact ? 55 * unit : 1, 46 * unit, compact ? 5 : -289, compact ? 0 : 52);
                bool wrapActionLabels = compact && Localization.Current != Language.Chinese;
                liveScheduleLabel.enableWordWrapping = sandtrayScheduleLabel.enableWordWrapping = wrapActionLabels;
                WorkspaceLayout.Top(_scheduleUpcomingTab.transform, 0, tabsRight / 3, tabsTop, 44 * unit, 0, 4);
                WorkspaceLayout.Top(_scheduleOngoingTab.transform, tabsRight / 3, tabsRight * 2 / 3, tabsTop, 44 * unit, 4, 4);
                WorkspaceLayout.Top(_scheduleEndedTab.transform, tabsRight * 2 / 3, tabsRight, tabsTop, 44 * unit, 4);
                WorkspaceLayout.Top(_agendaMonthPanel, .65f, 1, tabsTop, Mathf.Clamp(size.y - tabsTop - 12, 0, 360), 14);
                WorkspaceLayout.Top(_agendaDateStrip, 0, 1, tabsTop + 54 * unit, 62 * unit);
                WorkspaceLayout.Body(_scheduleListContent.parent, 0, tabsRight,
                    tabsTop + (therapist && !rail ? 126 : 53) * unit, mobile ? 36 : 56);
                WorkspaceLayout.Top(_scheduleStatus.transform, 0, 1, Mathf.Max(0, size.y - (mobile ? 36 : 47)),
                    mobile ? 36 : 44, 0, mobile ? 0 : 115);
                WorkspaceLayout.Top(_schedulePrevious.transform, 1, 1, Mathf.Max(0, size.y - 47), 44, -98, 52);
                WorkspaceLayout.Top(_scheduleNext.transform, 1, 1, Mathf.Max(0, size.y - 47), 44, -44);
            });
            _scheduleGestures = UseMobileList(_scheduleListContent, () =>
            {
                if (!_schedulePageLoading) RefreshSchedulesPage();
            }, () =>
            {
                if (!_schedulePageLoading) LoadSchedulesPage(true);
            }, mobile =>
            {
                _scheduleRefresh.gameObject.SetActive(!mobile);
                _schedulePrevious.gameObject.SetActive(!mobile && _scheduleOffset > 0);
                _scheduleNext.gameObject.SetActive(false);
                if (_scheduleGestures != null && page.gameObject.activeInHierarchy) RefreshSchedulesPage();
            }, page);
            StyleContentTab(_scheduleUpcomingTab, true);
            StyleContentTab(_scheduleOngoingTab, false);
            StyleContentTab(_scheduleEndedTab, false);
            UpdateScheduleBadges(null);
        }

        private void RefreshSchedulesPage() => LoadSchedulesPage(false);

        private void LoadSchedulesPage(bool append)
        {
            StyleContentTab(_scheduleUpcomingTab, _scheduleFilter == 0);
            StyleContentTab(_scheduleOngoingTab, _scheduleFilter == 1);
            StyleContentTab(_scheduleEndedTab, _scheduleFilter == 2);
            if (_scheduleTestRequest != null) _scheduleTestRequest.gameObject.SetActive(CanUsePersonalClientDirectory);
            if (_scheduleNewRequest != null) _scheduleNewRequest.gameObject.SetActive(CanUsePersonalClientDirectory);
            if(_schedulesPage==null||_scheduleListContent==null)return;
            int request=++_scheduleRequest;
            bool mobile = _scheduleGestures?.IsMobile == true;
            int offset = mobile ? (append ? _schedulePhoneNextOffset : 0) : _scheduleOffset;
            if (!append)
            {
                if (_scheduleGestures != null) _scheduleGestures.HasMore = false;
                _scheduleRowActions.Clear();
                _schedulePhoneFirstPage.Clear();
                _agendaDays.Clear();
                _agendaCounts.Clear();
                _agendaIsPaged = offset > 0;
                RenderAgendaCalendars();
                _scheduleWatchFreshUntil = 0;
            }
            _schedulePageLoading = false;
            _scheduleRowPollDeadline = 0;
            if(!BackendClient.Instance.IsLoggedIn)
            {
                ClearClientChildren(_scheduleListContent);
                _scheduleStatus.text="";
                AddScheduleMessage(F("Sign in to view schedules.","登录后查看预约日程。"));
                return;
            }
            var list=_scheduleListContent;
            _schedulePageLoading = true;
            _scheduleStatus.text = append ? F("Loading more…", "正在加载更多…") : "";
            if (!append)
            {
                ClearClientChildren(list);
                AddScheduleMessage(F("Loading schedules…","正在加载预约日程…"));
            }
            _schedulePrevious.gameObject.SetActive(false);
            _scheduleNext.gameObject.SetActive(false);
            double requestedAt = Time.realtimeSinceStartupAsDouble;
            BackendClient.Instance.Schedules(ScheduleQuery(offset, _scheduleFilter),null,json=>
            {
                if(this==null||request!=_scheduleRequest)return;
                _schedulePageLoading = false;
                if(_schedulesPage==null||!_schedulesPage.activeInHierarchy)return;
                var data=JsonUtility.FromJson<ScheduleList>(json);
                if (data == null) data = new ScheduleList { items = Array.Empty<ScheduledSession>() };
                if (data.items == null) data.items = Array.Empty<ScheduledSession>();
                if (!append) ClearClientChildren(list);
                double elapsed = Time.realtimeSinceStartupAsDouble;
                _nextScheduleRowActionRefresh = elapsed + ScheduleRowRefreshSeconds;
                _scheduleWatchFreshUntil = requestedAt + ScheduleWatchFreshnessSeconds;
                _scheduleStatus.text="";
                AcceptScheduleBadges(data);
                _agendaIsPaged = !mobile && offset > 0 || data.has_more;
                var visible = string.IsNullOrEmpty(data.state)
                    ? data.items.Where(item => item != null && ScheduleCategory(item) == _scheduleFilter).ToArray()
                    : data.items.Where(item => item != null).ToArray();
                if (mobile)
                {
                    _schedulePhoneNextOffset = offset + 50;
                    _scheduleGestures.HasMore = data.has_more && data.items.Length > 0;
                    if (!append) _schedulePhoneFirstPage.UnionWith(visible.Select(item => item.id));
                }
                int viewerId = BackendClient.Instance.UserId;
                var clientRecords = visible.Any(item => item.therapist_id == viewerId)
                    ? LoadScheduleClientRecords() : Array.Empty<ClientRecord>();
                bool recoveringImmediate = !append && AddImmediateRecoveryScheduleRow(list);
                if(!append && visible.Length==0 && !recoveringImmediate)
                    AddScheduleMessage(_scheduleFilter == 0 ? F("No upcoming schedules.","没有即将开始的日程。") : _scheduleFilter == 1 ? F("No ongoing schedules.","没有进行中的日程。") : F("No ended schedules.","没有已结束的日程。"));
                foreach (var group in visible.Where(item => !append || !_scheduleRowActions.ContainsKey(item.id)).GroupBy(AgendaDate))
                {
                    if (group.Key.HasValue)
                    {
                        DateTime date = group.Key.Value;
                        if (!_agendaDays.ContainsKey(date))
                        {
                            var day = ClientRow(list, "AgendaDay", 43);
                            day.GetComponent<Image>().color = Color.clear;
                            var title = ClientText(day, date.ToString(F("ddd, MMM d", "M月d日 ddd"), Localization.Culture),
                                21, .015f, .05f, .97f, .9f, EntryInk);
                            title.fontStyle = FontStyles.Bold;
                            _agendaDays[date] = (RectTransform)day;
                        }
                        _agendaCounts.TryGetValue(date, out int count);
                        _agendaCounts[date] = count + group.Count();
                    }
                    foreach (var item in group) BuildAgendaRow(list, item, viewerId, clientRecords, elapsed);
                }
                if (!_agendaSelectedDate.HasValue && _agendaDays.Count > 0)
                    _agendaSelectedDate = _agendaDays.Keys.First();
                RenderAgendaCalendars();
                var scroll = list.parent.GetComponent<ScrollRect>();
                if (!append) scroll.verticalNormalizedPosition = 1;
                _schedulePrevious.gameObject.SetActive(!mobile && offset>0);
                _scheduleNext.gameObject.SetActive(!mobile && data.has_more);
            },error=>
            {
                if(this==null||request!=_scheduleRequest||_scheduleStatus==null)return;
                _schedulePageLoading = false;
                if (append) { _scheduleStatus.text = error; return; }
                ClearClientChildren(list);
                _scheduleStatus.text="";
                AddImmediateRecoveryScheduleRow(list);
                AddScheduleMessage(error);
            });
        }

        private void AddScheduleMessage(string message)
        {
            if (_scheduleListContent == null) return;
            var row = ClientRow(_scheduleListContent, "ScheduleMessage", 260);
            var icon = ClientRect(row, "CalendarIcon", .5f, .72f, 0, 0);
            icon.sizeDelta = new Vector2(44, 44);
            AddHomeIconGraphic(icon, "calendar", Vector2.zero, Vector2.one, HomeMuted);
            var text = ClientText(row, message, 17, .06f, .41f, .88f, .18f, EntryInk);
            text.alignment = TextAlignmentOptions.Center;
            if (_scheduleFilter == 0 && message == F("No upcoming schedules.", "没有即将开始的日程。") && CanUsePersonalClientDirectory)
            {
                var create = ClientButton(row, ScheduleLiveSessionLabel, .18f, .15f, .64f, .18f,
                    ShowScheduleClientPicker, true);
                StyleWorkspaceAction(create, true);
            }
        }

        [Serializable] private class LiveScheduleEdit
        {
            public string action = "edit", starts_at;
            public int revision, live_duration_minutes, utc_offset_minutes;
        }

        [Serializable] private class TestScheduleRequest
        {
            public string id, starts_at;
            public string[] client_ids;
            public int duration_minutes = 60, utc_offset_minutes;
            public bool notify_receiver;
            public string action,timing_mode="fixed",ends_at;public int revision;
            public string table_type = "square";
            public float table_width = 10, table_height = 10;
        }
        [Serializable] private class TestAttemptRequest { public string action = "enter", snapshot; public bool receipt_only; }
        [Serializable] private class TestAttemptState { public string phase, server_time, starts_at, deadline, snapshot, table_type, timing_mode, ends_at; public int duration_minutes; public float table_width, table_height; public string therapist_report,snapshot_digest,status,test_client_id,report_state; public int report_revision; public bool submission_received; public string[] deleted_report_ids; }

        private static bool HasTestParticipantAccount(ClientRecord client) =>
            client?.Account?.UserId > 0 && client.Account.Backend == BackendClient.BaseUrl;

        private static bool CanScheduleTestParticipant(ClientRecord client) => HasTestParticipantAccount(client) &&
            !client.Archived && ClientReportReceiver.ValidEmail(client.Email);

        internal static bool ScheduleRequiresClientSync(string error) =>
            error == "Refresh your client directory before scheduling." ||
            error == "The client profile is unavailable. Refresh the client directory.";

        private void ShowTestScheduleDialog(ScheduledSession editing = null)
        {
            if (!CanUsePersonalClientDirectory) return;
            string title = editing == null ? ScheduleSandtraySessionsLabel : F("Edit this sandtray session", "编辑此沙盘会话");
            var box = WorkspaceDialog(title, 1020, 760, fullPage: true); var dialog = _clientDialog;
            var backend = BackendClient.Instance;
            int epoch = LocalAccountStorage.Epoch, owner = backend.UserId;
            bool Current() => dialog != null && _clientDialog == dialog && epoch == LocalAccountStorage.Epoch &&
                backend.IsLoggedIn && backend.UserId == owner && CanUsePersonalClientDirectory;
            bool busy = false;
            var selected = new HashSet<string>();
            if(editing!=null)selected.Add(editing.test_client_id);
            var participants = ClientScroll(box, "TestParticipants", .03f,.18f,.42f,.64f);
            var participantsTitle = ClientText(box, F("Choose participants", "选择来访者"), 18, .03f, .82f, .42f, .05f, EntryInk);
            var options = ClientRect(box,"TestOptions",.49f,.18f,.48f,.66f);
            if (CompactWorkspace)
            {
                var body = ClientScroll(box, "TestForm", .04f, 0, .92f, 1);
                body.parent.GetComponent<Image>().color = Color.clear;
                WorkspaceLayout.Body(body.parent, .04f, .96f, 76, 106);
                var fields = ClientRow(body, "TestFormFields", 690);
                fields.GetComponent<Image>().color = Color.clear;
                participantsTitle.transform.SetParent(fields, false);
                participants.parent.SetParent(fields, false);
                options.SetParent(fields, false);
                WorkspaceLayout.Top(participantsTitle.transform, 0, 1, 0, 28);
                WorkspaceLayout.Top(participants.parent, 0, 1, 32, 171);
                WorkspaceLayout.Top(options, 0, 1, 213, 465);
            }
            void BuildParticipantRow(ClientRecord person)
            {
                var row = ClientRow(participants,"Participant",64);
                bool eligible = CanScheduleTestParticipant(person);
                var button = ClientButton(row, "", .01f,.08f,.98f,.84f,null);
                var checkBox=ClientRect(row,"CircleSelector",0,.5f,0,0);
                checkBox.pivot=new Vector2(0,.5f);checkBox.anchoredPosition=new Vector2(12,0);checkBox.sizeDelta=new Vector2(22,22);
                var checkBackground=checkBox.gameObject.AddComponent<Image>();
                checkBackground.sprite=Sandplay.UI.SessionAvatars.Circle();checkBackground.color=HomeMuted;checkBackground.raycastTarget=false;
                var inset=ClientRect(checkBox,"RingInset",.10f,.10f,.80f,.80f);
                var insetImage=inset.gameObject.AddComponent<Image>();insetImage.sprite=Sandplay.UI.SessionAvatars.Circle();
                insetImage.color=HomeChromeButton;insetImage.raycastTarget=false;
                var check=ClientRect(checkBox,"Check",.20f,.20f,.60f,.60f);
                SearchIcon(check,Sandplay.UI.RecordSearchGlyph.Kind.Check,Color.white);check.gameObject.SetActive(false);
                foreach(var graphic in check.GetComponentsInChildren<Graphic>())graphic.raycastTarget=false;
                var avatarSlot=ClientRect(row,"ParticipantAvatar",0,.5f,0,0);
                avatarSlot.pivot=new Vector2(0,.5f);avatarSlot.anchoredPosition=new Vector2(46,0);avatarSlot.sizeDelta=new Vector2(40,40);
                var avatar=ClientRecordAvatar(avatarSlot,person,0,0,1,1);
                foreach(var graphic in avatar.GetComponentsInChildren<Graphic>(true))graphic.raycastTarget=false;
                var label=ClientText(row,person.Name,14,0,.43f,1,.44f,eligible?HomeText:HomeMuted);
                label.rectTransform.offsetMin=new Vector2(100,0);label.rectTransform.offsetMax=new Vector2(-12,0);
                label.alignment=TextAlignmentOptions.MidlineLeft;label.raycastTarget=false;
                string detail = person.Archived ? F("Archived client", "已归档来访者") : eligible ? person.Email :
                    HasTestParticipantAccount(person) ? F("Add a valid email in Clients", "请在来访者资料中填写有效邮箱") :
                    F("Link an account in Clients", "请在来访者资料中关联账号");
                var detailLabel = ClientText(row, detail, 12, 0, .15f, 1, .28f, HomeMuted);
                detailLabel.rectTransform.offsetMin = new Vector2(100, 0);
                detailLabel.rectTransform.offsetMax = new Vector2(-12, 0);
                detailLabel.enableWordWrapping = false;
                button.interactable=eligible&&editing==null;
                void RenderSelection()
                {
                    check.gameObject.SetActive(selected.Contains(person.Id));
                    insetImage.color=selected.Contains(person.Id)?HomePrimary:HomeChromeButton;
                    checkBackground.color=selected.Contains(person.Id)?new Color(.80f,.88f,.91f):HomeMuted;
                    button.GetComponent<Image>().color = selected.Contains(person.Id) ? HomePrimary : HomeChromeButton;
                }
                RenderSelection();
                button.onClick.AddListener(() =>
                {
                    if (busy) return;
                    if (!selected.Add(person.Id)) selected.Remove(person.Id);
                    RenderSelection();
                });
            }
            void RefreshParticipants()
            {
                var clients = LoadScheduleClientRecords();
                if (editing == null) selected.RemoveWhere(id => !clients.Any(client => client.Id == id && CanScheduleTestParticipant(client)));
                ClearClientChildren(participants);
                foreach (var person in clients.Where(client => editing == null ? !client.Archived : client.Id == editing.test_client_id))
                    BuildParticipantRow(person);
            }
            RefreshParticipants();
            DateTime selectedStart = editing == null ? DefaultScheduleStart(ScheduleStartMinimum()) : DateTimeOffset.Parse(editing.starts_at).LocalDateTime;
            int minutes=editing?.duration_minutes??60;
            bool flexible=editing?.timing_mode=="flexible";
            DateTimeOffset ClosingMinimum() => ScheduleInstant(selectedStart).AddMinutes(minutes);
            DateTime closing = editing != null && DateTimeOffset.TryParse(editing.ends_at, out var close)
                ? close.LocalDateTime : DefaultScheduleStart(ClosingMinimum());
            Button fixedMode=null,flexibleMode=null,date=null,time=null,endDate=null,endTime=null;
            var modeHint=ClientText(options,"",12,0,.70f,1,.12f,HomeMuted);
            void StyleTimingOption(Button button, bool selected)
            {
                if (button == null) return;
                button.GetComponent<Image>().color = selected ? HomePrimary : HomeChromeButton;
                button.GetComponentInChildren<TMP_Text>().color = selected ? Color.white : HomeText;
            }
            void RefreshTiming()
            {
                var minimum = ClosingMinimum();
                if (!flexible || !ScheduleMinuteAvailable(closing, minimum, TimeZoneInfo.Local)) closing = DefaultScheduleStart(minimum);
                StyleTimingOption(fixedMode, !flexible);
                StyleTimingOption(flexibleMode, flexible);
                if(endDate!=null){endDate.interactable=flexible;endDate.GetComponentInChildren<TMP_Text>().text=closing.ToString("d",Localization.Culture);}
                if(endTime!=null){endTime.interactable=flexible;endTime.GetComponentInChildren<TMP_Text>().text=closing.ToString("HH:mm");}
                modeHint.text=flexible?F("A full time limit from first entry. Entry closes at the time below; active tests may finish later. Reconnecting does not restart the clock.","首次进入后获得完整时限。截止时间后不再允许新进入，已开始者可继续完成。重新连接不会重置计时。"):
                    F("The clock starts at the scheduled time. Late entry has only the remaining time.","从预定开始时间计时，迟到者仅获得剩余时间。");
            }
            ClientText(options,F("Timing rule","计时规则"),14,0,.94f,1,.06f,HomeText);
            fixedMode=ClientButton(options,F("Fixed start","统一开始"),0,.83f,.48f,.09f,()=>{flexible=false;RefreshTiming();});
            flexibleMode=ClientButton(options,F("Flexible start","灵活开始"),.52f,.83f,.48f,.09f,()=>{flexible=true;RefreshTiming();});
            ClientText(options,F("Starts / opens (device time zone)","开始 / 开放时间（设备时区）"),13,0,.64f,1,.06f,HomeMuted);
            void SetStart(DateTime value)
            {
                selectedStart = value;
                date.GetComponentInChildren<TMP_Text>().text = value.ToString("d", Localization.Culture);
                time.GetComponentInChildren<TMP_Text>().text = ScheduleClockLabel(value);
                RefreshTiming();
            }
            date = ClientButton(options, selectedStart.ToString("d", Localization.Culture), 0, .55f, .62f, .08f,
                () => ShowScheduleStartDatePicker(dialog.transform, selectedStart, SetStart));
            time = ClientButton(options, ScheduleClockLabel(selectedStart), .66f, .55f, .34f, .08f,
                () => ShowScheduleTimePicker(dialog.transform, selectedStart, SetStart, ScheduleStartMinimum, ScheduleLeadMinutes));
            var endLabel=ClientText(options,"",13,0,.48f,1,.06f,HomeMuted);
            endDate = ClientButton(options, "", 0, .39f, .62f, .08f, () => ShowScheduleDatePicker(dialog.transform, closing,
                F("Entry closes", "最晚进入时间"), ClosingMinimum, selectedStart.Date.AddYears(1), value => { closing = value; RefreshTiming(); }));
            endTime = ClientButton(options, "", .66f, .39f, .34f, .08f, () => ShowScheduleTimePicker(dialog.transform, closing,
                value => { closing = value; RefreshTiming(); }, ClosingMinimum));
            bool circularTable=editing?.table_type=="circle";float tableWidth=editing?.table_width??10,tableHeight=editing?.table_height??10;
            ClientText(options,F("Table type","沙盘类型"),13,0,.31f,.48f,.06f,HomeMuted);
            ClientText(options,F("Time limit","时间限制"),13,.52f,.31f,.48f,.06f,HomeMuted);
            Button table=null;
            string TableLabel()=>(circularTable?F("Circle","圆形"):F("Square","方形"))+" · "+tableWidth.ToString("0.#",Localization.Culture)+" × "+tableHeight.ToString("0.#",Localization.Culture);
            table=ClientButton(options,TableLabel(),0,.21f,.48f,.09f,()=>ShowTestTableDialog(dialog.transform,circularTable,tableWidth,tableHeight,(round,w,h)=>
            {circularTable=round;tableWidth=w;tableHeight=h;table.GetComponentInChildren<TMP_Text>().text=TableLabel();}));
            var durationRow=ClientRect(options,"TimeLimit",.52f,.21f,.48f,.09f);
            var duration=ClientText(durationRow,minutes+F(" min"," 分钟"),16,.22f,0,.56f,1,HomeText);duration.alignment=TextAlignmentOptions.Center;
            void UpdateRule(){endLabel.text=flexible?F("Entry closes · full time after entry","最晚进入时间 · 进入后获得完整时限"):F("Ends automatically","自动结束时间");RefreshTiming();}
            fixedMode.onClick.AddListener(UpdateRule);flexibleMode.onClick.AddListener(UpdateRule);
            ClientButton(durationRow,"−",0,0,.21f,1,()=>{minutes=Math.Max(5,minutes-5);duration.text=minutes+F(" min"," 分钟");RefreshTiming();});
            ClientButton(durationRow,"+",.79f,0,.21f,1,()=>{minutes=Math.Min(120,minutes+5);duration.text=minutes+F(" min"," 分钟");RefreshTiming();});
            UpdateRule();
            bool notify=editing?.notify_receiver??false;
            var notifyButton=ClientButton(options,"",0,.095f,1,.09f,()=>{});
            var notifyLabel=notifyButton.GetComponentInChildren<TMP_Text>();
            notifyLabel.text=F("Notify receiver and client","通知接收人与来访者");
            notifyLabel.rectTransform.offsetMin=new Vector2(72,0);
            notifyLabel.alignment=TextAlignmentOptions.MidlineLeft;
            var trackRect=ClientRect(notifyButton.transform,"Track",0,.5f,0,0);
            trackRect.pivot=new Vector2(0,.5f);trackRect.anchoredPosition=new Vector2(8,0);trackRect.sizeDelta=new Vector2(52,30);
            var track=trackRect.gameObject.AddComponent<Image>();track.sprite=ReceiverSwitchTrack();track.type=Image.Type.Sliced;track.raycastTarget=false;
            var knob=ClientRect(trackRect,"Thumb",.5f,.5f,0,0);knob.sizeDelta=new Vector2(24,24);
            var knobImage=knob.gameObject.AddComponent<Image>();knobImage.sprite=Sandplay.UI.SessionAvatars.Circle();knobImage.color=Color.white;knobImage.raycastTarget=false;
            void NotifyLabel(){track.color=notify?HomePrimary:HomeMuted;knob.anchoredPosition=new Vector2(notify?11:-11,0);}
            notifyButton.onClick.AddListener(()=>{notify=!notify;NotifyLabel();});NotifyLabel();
            ClientText(options,F("Client email is always notified. Enable this to also email the report receiver. Shared addresses receive one email.","始终通知来访者邮箱。启用后也通知报告接收人，相同邮箱仅发一次。"),11,0,0,1,.085f,HomeMuted);
            var status=ClientText(box,"",12,.03f,.025f,.64f,.12f,HomeMuted);
            string requestId=Guid.NewGuid().ToString();
            var participantControls = participants.parent.gameObject.AddComponent<CanvasGroup>();
            var optionControls = options.gameObject.AddComponent<CanvasGroup>();
            var submit = ClientButton(box,editing==null?ScheduleSandtraySessionsLabel:F("Save changes","保存更改"),.70f,.025f,.27f,.07f,null,true);
            void SetBusy(bool value)
            {
                busy = value;
                participantControls.interactable = optionControls.interactable = submit.interactable = !value;
            }
            submit.onClick.AddListener(() =>
            {
                if(busy || !Current())return;
                if(selected.Count==0){status.text=F("Select participants.","请选择参与者。");return;}
                if(TimeZoneInfo.Local.IsInvalidTime(selectedStart)||TimeZoneInfo.Local.IsAmbiguousTime(selectedStart))
                {status.text=F("Choose an unambiguous start time in your time zone.","请选择当地时区内明确有效的开始时间。");return;}
                var start = ScheduleInstant(selectedStart);
                var now=DateTimeOffset.UtcNow;
                if(start<now.AddMinutes(ScheduleLeadMinutes)||start>now.AddDays(366)){status.text=ScheduleStartTimeError();return;}
                var request = new TestScheduleRequest
                {
                    action = "edit", revision = editing?.revision ?? 0, id = requestId, client_ids = selected.ToArray(),
                    starts_at = start.ToString("o"), utc_offset_minutes = (int)start.Offset.TotalMinutes,
                    duration_minutes = minutes, notify_receiver = notify, timing_mode = flexible ? "flexible" : "fixed",
                    ends_at = ScheduleInstant(closing).ToString("o"),
                    table_type = circularTable ? "circle" : "square", table_width = tableWidth, table_height = tableHeight,
                };
                var participantsBeforeSync = LoadScheduleClientRecords().Where(client => request.client_ids.Contains(client.Id)).ToArray();
                if (editing == null && (participantsBeforeSync.Length != request.client_ids.Length ||
                    participantsBeforeSync.Any(client => !CanScheduleTestParticipant(client))))
                {
                    ReviewChangedParticipants();
                    return;
                }
                SetBusy(true);
                if (editing != null) SubmitSchedule(false);
                else SyncParticipants(false);

                void Failed(string error)
                {
                    if (!Current()) return;
                    SetBusy(false);
                    status.text = ScheduleRequestError(error);
                }

                void ReviewChangedParticipants()
                {
                    RefreshParticipants();
                    Failed(F("Client details changed. Review the participants and try again.",
                        "来访者资料已更改，请核对参与者后重试。"));
                }

                void SyncParticipants(bool force)
                {
                    status.text = F("Syncing selected clients…", "正在同步所选来访者…");
                    StartCoroutine(PersonalClientSyncClient.Instance.ConfirmProfilesForScheduling(request.client_ids, request.notify_receiver, force, Current, error =>
                    {
                        if (!Current()) return;
                        if (error != null) { Failed(error); return; }
                        var currentParticipants = LoadScheduleClientRecords();
                        if (participantsBeforeSync.Any(before => !PersonalClientSyncClient.MatchesSchedulingDetails(before,
                            currentParticipants.FirstOrDefault(client => client.Id == before.Id), request.notify_receiver)))
                        {
                            ReviewChangedParticipants();
                            return;
                        }
                        SubmitSchedule(force);
                    }));
                }

                void SubmitSchedule(bool retried)
                {
                    if (!Current()) return;
                    if (start < DateTimeOffset.UtcNow.AddMinutes(1)) { Failed(ScheduleServerStartTimeError); return; }
                    status.text=F("Scheduling…","正在安排…");
                    backend.Schedules(editing == null ? "tests/" : editing.id + "/change/", request, _ =>
                    {
                        if (!Current()) return;
                        CloseClientDialog();
                        ShowSchedules();
                    }, error =>
                    {
                        if (!Current()) return;
                        if (!retried && ScheduleRequiresClientSync(error)) SyncParticipants(true);
                        else if (ScheduleRequiresClientSync(error)) Failed(F("The server still couldn’t find the selected client profiles. Try scheduling again.",
                            "服务器仍找不到所选来访者资料，请重试。"));
                        else Failed(error);
                    });
                }
            });
            StyleWorkspaceAction(submit, true);
            if (CompactWorkspace)
            {
                var card = (RectTransform)box;
                WorkspaceLayout.Top(submit.transform, .05f, .95f, card.rect.height - 62, 48);
                WorkspaceLayout.Top(status.transform, .05f, .95f, card.rect.height - 102, 36);
            }
        }

        private void ShowTestTableDialog(Transform parent, bool currentCircular, float currentWidth, float currentHeight, Action<bool,float,float> selected)
        {
            var overlay=ClientRect(parent,"TestTableDialog",0,0,1,1);
            overlay.gameObject.AddComponent<Image>().color=new Color(0,0,0,.75f);
            Sandplay.UI.DialogBackdrop.Apply(overlay.GetComponent<Image>());
            var box=ClientRect(overlay,"TableTypeCard",.5f,.5f,0,0);
            PlaceWorkspaceDialog(box, 780, 570);
            StylePopupSurface(box.gameObject.AddComponent<Image>());
            ClientText(box,F("Test tray settings", "测试沙盘设置"),24,.06f,.86f,.88f,.10f,HomeText);
            ClientText(box,F("Table type", "沙盘类型"),14,.06f,.75f,.88f,.07f,HomeMuted);
            bool circular=currentCircular;
            var rectangle=ClientRect(box,"RectangleDimensions",.06f,.25f,.88f,.22f);
            var circle=ClientRect(box,"CircleDimensions",.06f,.25f,.88f,.22f);
            TMP_InputField Dimension(Transform root,string label,string value,float x,float width)
            {
                ClientText(root,label,13,x,.62f,width,.32f,HomeMuted);
                var field=ClientInput(root,value,"",x,.04f,width,.54f,8);
                field.contentType=TMP_InputField.ContentType.DecimalNumber;
                return field;
            }
            var width=Dimension(rectangle,F("Width (1–30)","宽度（1–30）"),currentWidth.ToString("0.##",CultureInfo.InvariantCulture),0,.47f);
            var height=Dimension(rectangle,F("Height (1–30)","高度（1–30）"),currentHeight.ToString("0.##",CultureInfo.InvariantCulture),.53f,.47f);
            var radius=Dimension(circle,F("Radius (0.5–15)","半径（0.5–15）"),(currentWidth/2).ToString("0.##",CultureInfo.InvariantCulture),0,1);
            var error=ClientText(box,"",12,.06f,.19f,.88f,.05f,HomeMuted);
            Button square=null,round=null;
            TopViewTrayPreview squarePreview=null;
            void Refresh()
            {
                rectangle.gameObject.SetActive(!circular);circle.gameObject.SetActive(circular);
                if(square==null||round==null)return;
                foreach(var button in new[]{square,round})
                {
                    bool active=button==(circular?round:square);
                    button.GetComponent<Image>().color = active ? WorkspaceSelection : WorkspaceCard;
                    button.GetComponent<Outline>().effectColor = active ? WorkspaceAccent : WorkspaceBorder;
                    button.GetComponentInChildren<TMP_Text>().color = EntryInk;
                }
                if(float.TryParse(width.text,NumberStyles.Float,CultureInfo.InvariantCulture,out float w)&&
                    float.TryParse(height.text,NumberStyles.Float,CultureInfo.InvariantCulture,out float h)&&w>=1&&w<=30&&h>=1&&h<=30)
                    squarePreview?.SetDimensions(w,h);
            }
            Button Shape(string label,float x,bool isCircle)
            {
                var button=ClientButton(box,label,x,.50f,.41f,.21f,()=>{circular=isCircle;error.text="";Refresh();});
                StyleWorkspaceAction(button);
                var previewRect=ClientRect(button.transform,"Preview",.06f,.15f,.30f,.70f);
                var preview=previewRect.gameObject.AddComponent<TopViewTrayPreview>();
                preview.SetDimensions(currentWidth,currentHeight);if(isCircle)preview.SetCircular();else squarePreview=preview;
                preview.raycastTarget=false;
                var labelText=button.GetComponentInChildren<TMP_Text>();
                labelText.rectTransform.anchorMin=new Vector2(.42f,.08f);labelText.rectTransform.anchorMax=new Vector2(.96f,.92f);
                labelText.rectTransform.offsetMin=labelText.rectTransform.offsetMax=Vector2.zero;
                return button;
            }
            square=Shape(F("Square","方形"),.06f,false);round=Shape(F("Circle","圆形"),.53f,true);
            width.onValueChanged.AddListener(_=>Refresh());height.onValueChanged.AddListener(_=>Refresh());Refresh();
            void Close(){overlay.gameObject.SetActive(false);Destroy(overlay.gameObject);}
            ClientButton(box,F("Cancel","取消"),.06f,.055f,.41f,.12f,Close);
            ClientButton(box,F("Apply","应用"),.53f,.055f,.41f,.12f,()=>
            {
                bool Read(TMP_InputField input,float min,float max,out float value)=>
                    float.TryParse(input.text,NumberStyles.Float,CultureInfo.InvariantCulture,out value)&&!float.IsNaN(value)&&!float.IsInfinity(value)&&value>=min&&value<=max;
                float w,h;
                if(circular)
                {
                    if(!Read(radius,.5f,15,out float r)){error.text=F("Enter a radius between 0.5 and 15.","请输入 0.5 至 15 的半径。");return;}
                    w=h=r*2;
                }
                else if(!Read(width,1,30,out w)||!Read(height,1,30,out h))
                {error.text=F("Enter width and height between 1 and 30.","宽度和高度须在 1 至 30 之间。");return;}
                selected(circular,w,h);Close();
            },true);
        }

        private void OpenScheduledTestTable(ScheduledSession item,TMP_Text status)
        {
            FetchTestReview(item,status,board=>
            {
                CloseClientDialog();SetNewBoardHosting(false);EnterSandbox(board,false);
            });
        }

        private void ShowTestWaitingRoom(ScheduledSession item)
        {
            var box=ClientDialog(F("Test waiting room","测试候考室"),620,480);var dialog=_clientDialog;
            var scheduledTime=ClientText(box,ScheduleTime(item),18,.06f,.68f,.88f,.12f,HomeText);
            var countdown=ClientText(box,"",32,.06f,.39f,.88f,.25f,HomePrimary);countdown.alignment=TextAlignmentOptions.Center;
            var status=ClientText(box,TestTimingDescription(item),14,.06f,.16f,.88f,.19f,HomeMuted);
            StartCoroutine(WaitForTest());
            System.Collections.IEnumerator WaitForTest()
            {
                while(dialog!=null&&dialog==_clientDialog)
                {
                    TestAttemptState state=null;bool done=false;string error=null;
                    BackendClient.Instance.Schedules("tests/"+item.id+"/attempt/",new TestAttemptRequest(),json=>{state=JsonUtility.FromJson<TestAttemptState>(json);done=true;},e=>{error=e;done=true;});
                    double sent=Time.realtimeSinceStartupAsDouble;
                    while(!done&&Time.realtimeSinceStartupAsDouble-sent<15)yield return null;
                    if(dialog==null||dialog!=_clientDialog)yield break;
                    if(state==null){status.text=error??F("Connecting…","正在连接…");yield return new WaitForSecondsRealtime(2);continue;}
                    if(!string.IsNullOrEmpty(state.timing_mode))item.timing_mode=state.timing_mode;
                    if(!string.IsNullOrEmpty(state.ends_at))item.ends_at=state.ends_at;
                    if(state.duration_minutes>0)item.duration_minutes=state.duration_minutes;
                    if(!string.IsNullOrEmpty(state.starts_at)) { item.starts_at=state.starts_at; scheduledTime.text=ScheduleTime(item); }
                    if(state.phase=="waiting")status.text=TestTimingDescription(item);
                    if(state.phase=="finished"&&CurrentTestOutbox().Read(item.id)!=null){ShowTestSubmissionStatus(item.id);yield break;}
                    if(state.phase=="finished"||state.phase=="cancelled"){countdown.text=state.phase=="cancelled"?F("Test cancelled","测试已取消"):F("Test finished","测试已结束");status.text="";yield break;}
                    if(state.phase=="running")
                    {
                        CloseClientDialog();
                        _testServerSampleAt=sent;
                        StartCoroutine(RunScheduledTest(item,state));yield break;
                    }
                    if(DateTimeOffset.TryParse(state.starts_at,out var start)&&DateTimeOffset.TryParse(state.server_time,out var now))
                    {
                        var left=start-now;
                        countdown.text=F("Starts in ","距离开始 ")+Math.Max(0,(int)left.TotalHours).ToString("00")+":"+left.Minutes.ToString("00")+":"+left.Seconds.ToString("00");
                    }
                    yield return new WaitForSecondsRealtime(1);
                }
            }
        }

        private double _testUploadNext, _testUploadTimeout;
        private bool _testUploadBusy;
        private int _testUploadOwner=-1, _testUploadEpoch=-1, _testUploadGeneration;
        private string _testUploadId, _testUploadQueueError;
        private string _testUploadPreferredId;
        private Action _refreshTestSubmissionStatus;
        private const int TestUploadAttemptsBeforeDismissal = 3; // Initial upload and two retries.
        private readonly Dictionary<string, (int Attempts, string Error)> _testUploadFailures = new();
        private TestSubmissionOutbox CurrentTestOutbox() => new TestSubmissionOutbox(
            LocalAccountStorage.Root,BackendClient.Instance.UserId,BackendClient.BaseUrl,LocalAccountStorage.CaptureGuard());

        private void RecordTestUploadFailure(string id, string error)
        {
            _testUploadFailures.TryGetValue(id, out var previous);
            _testUploadFailures[id] = (Math.Min(previous.Attempts + 1, TestUploadAttemptsBeforeDismissal), error);
            _refreshTestSubmissionStatus?.Invoke();
        }

        private void UpdatePendingTestSubmissions(string preferredId=null)
        {
            var backend=BackendClient.Instance;
            if(!backend.IsLoggedIn||backend.UserId<=0)return;
            if(_testUploadOwner!=backend.UserId||_testUploadEpoch!=LocalAccountStorage.Epoch)
            {
                _testUploadOwner=backend.UserId;_testUploadEpoch=LocalAccountStorage.Epoch;
                _testUploadBusy=false;_testUploadNext=0;_testUploadGeneration++;_testUploadQueueError=null;
                _testUploadFailures.Clear();
                _testUploadId=_testUploadPreferredId=null;
            }
            if(preferredId!=null)_testUploadPreferredId=preferredId;
            double now=Time.realtimeSinceStartupAsDouble;
            if(_testUploadBusy)
            {
                if(now<_testUploadTimeout)return;
                _testUploadBusy=false;_testUploadGeneration++;_testUploadNext=now+15;
                RecordTestUploadFailure(_testUploadId, F("Upload timed out. Retrying automatically.","上传超时，将自动重试。"));
            }
            if(now<_testUploadNext)return;
            TestSubmissionOutbox outbox;PendingTestSubmission pending;
            try
            {
                outbox=CurrentTestOutbox();
                var requested=_testUploadPreferredId;
                _testUploadPreferredId=null;
                pending=null;
                if(requested!=null)
                {
                    try {pending=outbox.Read(requested);}
                    catch(System.IO.InvalidDataException) { /* Process other intact submissions. */ }
                }
                pending??=outbox.First(_testUploadId);
            }
            catch(Exception e){_testUploadNext=now+30;_testUploadQueueError=e.Message;_refreshTestSubmissionStatus?.Invoke();return;}
            _testUploadQueueError = null;
            _testUploadNext=now+15;if(pending==null)return;
            int generation=++_testUploadGeneration,owner=backend.UserId,epoch=LocalAccountStorage.Epoch;
            _testUploadBusy=true;_testUploadId=pending.Id;
            _testUploadTimeout=now+BackendClient.ScheduledTestUploadWatchdogSeconds;
            bool Current()=>this!=null&&generation==_testUploadGeneration&&owner==backend.UserId&&epoch==LocalAccountStorage.Epoch;
            void Failed(string error)
            {
                if(!Current() || !_testUploadBusy)return;
                _testUploadBusy=false;_testUploadNext=Time.realtimeSinceStartupAsDouble+15;
                RecordTestUploadFailure(pending.Id, error);
            }
            _refreshTestSubmissionStatus?.Invoke();
            backend.Schedules("tests/"+pending.Id+"/attempt/",new TestAttemptRequest{action="submit",snapshot=pending.Snapshot,receipt_only=true},json=>
            {
                if(!Current() || !_testUploadBusy)return;
                try
                {
                    var response=JsonUtility.FromJson<TestAttemptState>(json);
                    if(response==null||response.phase!="finished"||!response.submission_received)
                    {Failed(F("The server has not confirmed this final table.","服务器尚未确认此最终沙盘。"));return;}
                    if(!string.IsNullOrEmpty(response.snapshot_digest))outbox.ConfirmDigest(pending.Id,response.snapshot_digest);
                    else outbox.Confirm(pending.Id,response.snapshot);
                    _testUploadBusy=false;_testUploadNext=Time.realtimeSinceStartupAsDouble+1;
                    _testUploadFailures.Remove(pending.Id);
                    _refreshTestSubmissionStatus?.Invoke();
                    RefreshScheduleBadgeData();
                    if(IsHomeMenuActive&&_activeHomeNav=="schedules")RefreshSchedulesPage();
                }
                catch(Exception e){Failed(e.Message);}
            },Failed);
        }

        private void ShowTestSubmissionStatus(string id,bool endedEarly=false)
        {
            var box=ClientDialog(endedEarly?F("Test ended","测试已结束"):F("Test submission","测试提交"),620,340);
            var dialog = _clientDialog;
            int owner=BackendClient.Instance.UserId,epoch=LocalAccountStorage.Epoch;
            bool Current() => dialog != null && _clientDialog == dialog && owner == BackendClient.Instance.UserId &&
                epoch == LocalAccountStorage.Epoch;

            var check = ClientRect(box, "SavedCheck", .5f, .5f, 0, 0);
            check.sizeDelta = new Vector2(56, 56);
            var background = check.gameObject.AddComponent<Image>();
            background.sprite = SessionAvatars.Circle();
            background.color = HomeIsLight ? new Color(.87f, .96f, .90f) : new Color(.12f, .26f, .20f);
            background.raycastTarget = false;
            SearchIcon(check, RecordSearchGlyph.Kind.Check,
                HomeIsLight ? new Color(.09f, .46f, .25f) : new Color(.39f, .90f, .59f));

            var status = ClientText(box, "", 15, .06f, .31f, .88f, .45f, HomeText);
            status.alignment = TextAlignmentOptions.Center;
            status.enableWordWrapping = true;
            bool confirmed = false, canDismiss = false;
            void DismissFailedUpload()
            {
                if (Current() && canDismiss) CloseClientDialog();
            }
            var close = box.Find("Close").GetComponent<Button>();
            close.onClick.RemoveAllListeners();
            close.onClick.AddListener(DismissFailedUpload);
            dialog.GetComponent<KeyboardFocusScope>().Configure(true, DismissFailedUpload);
            var action = ClientButton(box, "TestUploadAction", .06f, .08f, .88f, .15f, () =>
            {
                if (!Current()) return;
                if (confirmed) { CloseClientDialog(); return; }
                _testUploadNext = 0;
                UpdatePendingTestSubmissions(id);
            }, true);
            var actionText = action.GetComponentInChildren<TMP_Text>();

            void Refresh()
            {
                if (!Current()) return;
                bool ownsUploadQueue = _testUploadOwner == owner && _testUploadEpoch == epoch;
                (int Attempts, string Error) failure = default;
                if (ownsUploadQueue) _testUploadFailures.TryGetValue(id, out failure);
                string error = failure.Error ?? (ownsUploadQueue ? _testUploadQueueError : null);
                bool uploading = _testUploadBusy && _testUploadId == id;
                try { confirmed = CurrentTestOutbox().Confirmed(id); }
                catch (Exception e) { confirmed = false; error = e.Message; }
                canDismiss = !confirmed && failure.Attempts >= TestUploadAttemptsBeforeDismissal;
                close.gameObject.SetActive(canDismiss);
                check.gameObject.SetActive(confirmed);
                status.rectTransform.anchorMin = new Vector2(.06f, confirmed ? .24f : .31f);
                status.rectTransform.anchorMax = new Vector2(.94f, confirmed ? .50f : .77f);
                status.rectTransform.offsetMin = Vector2.zero;
                status.rectTransform.offsetMax = confirmed ? new Vector2(0, -32) : Vector2.zero;
                action.interactable = confirmed || !uploading;
                actionText.text = confirmed ? F("Done", "完成") : uploading ? F("Uploading…", "上传中…") : F("Retry now", "立即重试");
                if (confirmed)
                {
                    status.text = F("Saved to cloud. Your therapist can open this completed test from Schedules.",
                        "已保存到云端，治疗师可在已完成的测试中打开沙盘。");
                    return;
                }
                if (!uploading && failure.Attempts > 0 && !canDismiss) _testUploadPreferredId = id;
                status.text = uploading
                    ? F("Your final table is saved on this device. Uploading to cloud…", "最终沙盘已保存到本机，正在上传到云端…")
                    : canDismiss ? F("Saved on this device. Upload will keep retrying after you close this window.",
                        "已保存到本机。关闭窗口后，应用仍会重试上传。")
                    : string.IsNullOrEmpty(error) ? F("Saved on this device. Waiting to upload…", "已保存到本机，正在等待上传…")
                    : F("Saved on this device. The app will retry the upload automatically.", "已保存到本机，应用将自动重试上传。") + "\n" + error;
            }
            _refreshTestSubmissionStatus = Refresh;
            Refresh();
        }

        private static bool HasFinalTestTable(ScheduledSession item) =>
            item != null && item.status == "completed" && item.has_submission;

        private string TestCloudSaveStatus(ScheduledSession item)
        {
            if (item.auto_submitted && HasFinalTestTable(item)) return F("Auto-submitted from the last saved table.", "已自动提交最后保存的沙盘。");
            if(HasFinalTestTable(item))return item.submission_late?
                F("Final table recovered after a delayed upload.","最终沙盘已在延迟上传后恢复。"):
                F("Final submission available.","最终提交已上传。");
            if(item.status=="cancelled")return F("This test was cancelled.","此测试已取消。");
            if(item.status=="completed")return F("Test ended. Waiting for the client's upload; this status refreshes automatically.","测试已结束，正在等待来访者上传；状态将自动刷新。");
            var now=DateTimeOffset.TryParse(item.server_time,out var server)?server:DateTimeOffset.UtcNow;
            if(DateTimeOffset.TryParse(item.starts_at,out var start)&&now<start)
                return F("This test has not started.","此测试尚未开始。");
            return item.test_live
                ? F("The client is playing now. The saved table opens after final submission.","来访者正在进行测试，最终提交后可打开沙盘。")
                : F("Waiting for the client's final submission.","正在等待来访者最终提交。");
        }

        private void PollTestCloudStatus(ScheduledSession item,GameObject dialog,Button open,Button watch,TMP_Text status,TMP_Text stateLabel)
        {
            StartCoroutine(Poll());
            System.Collections.IEnumerator Poll()
            {
                while(dialog!=null&&dialog==_clientDialog)
                {
                    yield return new WaitForSecondsRealtime(5);
                    if(dialog==null||dialog!=_clientDialog)yield break;
                    BackendClient.Instance.Schedules(item.id+"/",null,json=>
                    {
                        if(dialog==null||dialog!=_clientDialog||open==null||status==null)return;
                        var latest=JsonUtility.FromJson<ScheduledSession>(json);
                        if(latest==null)return;
                        item.has_submission=latest.has_submission;item.status=latest.status;item.submission_late=latest.submission_late;item.auto_submitted=latest.auto_submitted;
                        open.gameObject.SetActive(HasFinalTestTable(latest));
                        if(watch!=null)watch.gameObject.SetActive(CanWatchSchedule(latest,BackendClient.Instance.UserId));
                        status.text=TestCloudSaveStatus(latest);
                        if(stateLabel!=null)stateLabel.text=ScheduleState(latest.status);
                    },_=>{});
                }
            }
        }

        private double _testServerSampleAt;
        private string _runningTestId;
        private bool _finishTestRequested;
        private Button _scheduledTestSubmit;

        private void CreateScheduledTestSubmitButton(RectTransform history)
        {
            var label = F("Submit", "提交");
            var green = new Color(.05f, .47f, .28f);
            _scheduledTestSubmit = CreateMenuButton(history.parent, "SubmitScheduledTest", label,
                history.anchorMin, history.anchorMax, green);
            var rect = (RectTransform)_scheduledTestSubmit.transform;
            rect.pivot = history.pivot;
            rect.sizeDelta = new Vector2(88, history.sizeDelta.y);
            PositionScheduledTestSubmitButton(history);
            var text = _scheduledTestSubmit.GetComponentInChildren<TMP_Text>();
            text.enableWordWrapping = false;
            text.raycastTarget = false;
            _scheduledTestSubmit.onClick.AddListener(RequestScheduledTestSubmission);
            var canvas = rect.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = 50;
            rect.gameObject.AddComponent<GraphicRaycaster>();
            rect.gameObject.SetActive(false);
        }

        private void PositionScheduledTestSubmitButton(RectTransform history)
        {
            if (_scheduledTestSubmit == null) return;
            ((RectTransform)_scheduledTestSubmit.transform).anchoredPosition = history.anchoredPosition + new Vector2(history.rect.width + 6, 0);
        }

        private void RequestScheduledTestSubmission()
        {
            if (string.IsNullOrEmpty(_runningTestId) || _finishTestRequested) return;
            _finishTestRequested = true;
            if (_scheduledTestSubmit != null) _scheduledTestSubmit.interactable = false;
            CloseClientDialog();
        }

        private static string CaptureScheduledTestSnapshot(SessionManager manager, string board)
        {
            var data = manager.CaptureSession(board);
            if (data == null) throw new InvalidOperationException("The test table is unavailable.");
            return JsonUtility.ToJson(data);
        }

        private System.Collections.IEnumerator RunScheduledTest(ScheduledSession item, TestAttemptState initial)
        {
            if(!string.IsNullOrEmpty(_runningTestId))yield break;
            _runningTestId=item.id;_finishTestRequested=false;
            int account=BackendClient.Instance.UserId;
            int epoch=LocalAccountStorage.Epoch;
            bool Current()=>BackendClient.Instance.UserId==account&&LocalAccountStorage.Epoch==epoch;
            string board="Test_"+item.id;
            var manager=SessionManager.Instance;
            SetNewBoardHosting(false);
            if(!string.IsNullOrEmpty(initial.snapshot)) manager.RestoreScheduledTest(board, initial.snapshot, keepNewerAttempt: true);
            bool existing=manager.LoadSessionData(board)!=null;
            EnterAuthorizedSandbox(board,!existing,initial.table_width,initial.table_height,null,null,null,null,initial.table_type=="circle");
            while(_enterSandboxRoutine!=null) yield return null;
            if(!manager.BoardReady) { _runningTestId=null; ShowMainMenu(); yield break; }
            if (_scheduledTestSubmit != null)
            {
                _scheduledTestSubmit.GetComponentInChildren<TMP_Text>(true).text = F("Submit", "提交");
                _scheduledTestSubmit.interactable = !_finishTestRequested;
                _scheduledTestSubmit.gameObject.SetActive(true);
            }
            DateTimeOffset deadline=DateTimeOffset.Parse(initial.deadline), server=DateTimeOffset.Parse(initial.server_time);
            double remaining=(deadline-server).TotalSeconds, origin=Time.realtimeSinceStartupAsDouble, nextSave=0;
            // Preparation time counts toward the same fixed server deadline.
            remaining -= Time.realtimeSinceStartupAsDouble - _testServerSampleAt;
            Sandplay.UI.LiveSessionTimer.BeginTestCountdown(remaining);
            bool fiveMinuteWarning=false,oneMinuteWarning=false;
            var warningRect=ClientRect(_safeArea.transform,"TestTimeWarning",.5f,.9f,0,0);
            var warningBackground=warningRect.gameObject.AddComponent<Image>();warningBackground.color=HomeCard;warningBackground.raycastTarget=false;
            ApplyHomeRoundedCorners(warningBackground,8);
            var warning=ClientText(warningRect,"",13,0,0,1,1,HomeText);
            warning.rectTransform.offsetMin=new Vector2(12,6);warning.rectTransform.offsetMax=new Vector2(-12,-6);
            warning.alignment=TextAlignmentOptions.Center;warning.enableWordWrapping=true;warning.raycastTarget=false;
            void ShowTimeWarning(string message,Color color)
            {
                warning.text=message;warning.color=color;
                float maxWidth=Mathf.Min(560,Mathf.Max(120,((RectTransform)_safeArea.transform).rect.width-32));
                float width=Mathf.Min(maxWidth,warning.GetPreferredValues(message).x+24);
                float height=Mathf.Max(32,warning.GetPreferredValues(message,width-24,0).y+12);
                warningRect.sizeDelta=new Vector2(width,height);
            }
            var warningCanvas=warningRect.gameObject.AddComponent<Canvas>();warningCanvas.overrideSorting=true;warningCanvas.sortingOrder=160;
            double warningUntil=0;warningRect.gameObject.SetActive(false);
            bool saving=false;
            var watchBadge = CreateTestWatchBadge(item);
            var livePreview = StartCoroutine(PublishScheduledTestPreview(item.id, board, manager, watchBadge, Current));
            while(!_finishTestRequested && Current() && Time.realtimeSinceStartupAsDouble-origin<remaining)
            {
                double left=remaining-(Time.realtimeSinceStartupAsDouble-origin);
                if(left<=60&&!oneMinuteWarning)
                {
                    oneMinuteWarning=true;fiveMinuteWarning=true;
                    ShowTimeWarning(F("1 minute remaining. Your table will save and submit automatically.","还剩 1 分钟，沙盘将自动保存并提交。"),new Color(1,.25f,.25f));
                    warningUntil=Time.realtimeSinceStartupAsDouble+8;
                }
                else if(left<=300&&!fiveMinuteWarning)
                {
                    fiveMinuteWarning=true;
                    ShowTimeWarning(F("5 minutes remaining. Your table is being saved automatically.","还剩 5 分钟，沙盘正在自动保存。"),HomeText);
                    warningUntil=Time.realtimeSinceStartupAsDouble+8;
                }
                warningRect.gameObject.SetActive(Time.realtimeSinceStartupAsDouble<warningUntil);
                if(!saving&&Time.realtimeSinceStartupAsDouble>nextSave)
                {
                    nextSave=Time.realtimeSinceStartupAsDouble+10;
                    manager.TrySaveCurrentBoard();
                    try
                    {
                        var snapshot=CaptureScheduledTestSnapshot(manager,board);
                        saving=true;
                        BackendClient.Instance.Schedules("tests/"+item.id+"/attempt/",new TestAttemptRequest{action="save",snapshot=snapshot,receipt_only=true},_=>saving=false,_=>saving=false);
                    }
                    catch(Exception e)
                    {
                        saving=false;
                        Debug.LogWarning("[Scheduled test] Autosave failed: "+e.GetType().Name);
                    }
                }
                yield return null;
            }
            Destroy(warningRect.gameObject);
            // A quick submit during board restoration can finish the preview before its first yield.
            if (livePreview != null) StopCoroutine(livePreview);
            watchBadge.SetActive(false);
            Destroy(watchBadge);
            if (Current()) BackendClient.Instance.Schedules("tests/"+item.id+"/live/",new TestLiveUpdate { leave = true },_=>{},_=>{});
            if (_scheduledTestSubmit != null) _scheduledTestSubmit.gameObject.SetActive(false);
            Sandplay.UI.LiveSessionTimer.EndTestCountdown();
            if (!Current()) { _runningTestId=null; yield break; }

            bool endedEarly = _finishTestRequested;
            _finishTestRequested = true;
            var progress = ClientDialog(F("Test submission","测试提交"),620,370);
            RaiseAboveSandboxToolbar(_clientDialog);
            var close = progress.Find("Close");
            if (close != null) close.gameObject.SetActive(false);
            _clientDialog.GetComponent<Sandplay.UI.KeyboardFocusScope>().Configure(true,()=>{});
            var status = ClientText(progress,F("Saving your final table…","正在保存最终沙盘…"),15,.06f,.32f,.88f,.45f,HomeText);
            bool retry = false;
            var retryButton = ClientButton(progress,F("Retry saving","重试保存"),.06f,.08f,.88f,.16f,()=>retry=true,true);
            retryButton.gameObject.SetActive(false);
            string finalSnapshot = null;
            bool inputWasBlocked = InputHelper.IsInputBlocked;
            InputHelper.SetInputBlocked(true);
            try
            {
                while (Current())
                {
                    // Render the saving state before capturing and writing the table.
                    yield return null;
                    if (!Current()) yield break;
                    try
                    {
                        var outbox = CurrentTestOutbox();
                        if (!outbox.Confirmed(item.id))
                        {
                            finalSnapshot ??= outbox.Read(item.id)?.Snapshot ?? CaptureScheduledTestSnapshot(manager,board);
                            outbox.Enqueue(item.id,board,finalSnapshot);
                        }
                        break;
                    }
                    catch (Exception e)
                    {
                        status.text = F("Your table is still open. Keep the app open and retry saving.\n",
                            "沙盘仍处于打开状态，请保持应用打开并重试保存。\n") + e.Message;
                        retryButton.gameObject.SetActive(true);
                    }
                    while (!retry && Current()) yield return null;
                    retry = false;
                    retryButton.gameObject.SetActive(false);
                    status.text = F("Saving your final table…","正在保存最终沙盘…");
                }
            }
            finally
            {
                _runningTestId = null;
                InputHelper.SetInputBlocked(inputWasBlocked);
            }
            if (!Current()) yield break;
            manager.TrySaveCurrentBoard();
            LeaveSandbox(finalTestSaved: true);
            ShowTestSubmissionStatus(item.id,endedEarly);
            _testUploadNext=0;UpdatePendingTestSubmissions(item.id);
        }


        void ShowScheduleClientPicker() => OpenScheduleClientPicker(null, "");

        private void OpenScheduleClientPicker(ClientRecord selected, string previousQuery)
        {
            var card = WorkspaceDialog(F("Choose client", "选择来访者"), 620, 620, fullPage: true);
            var search = ClientInput(card, "", F("Search client names", "搜索来访者姓名"), 0, 0, 1, 0, 100);
            search.name = "ScheduleClientSearch";
            StyleReportInput(search);
            WorkspaceLayout.Top(search.transform, 0, 1, 66, 48, 16, 16);
            var list = ClientScroll(card, "LinkedClients", 0, 0, 1, 1);
            list.parent.GetComponent<Image>().color = Color.clear;
            var items = ClientStore.GetAll().Where(client => client != null && !client.Archived).ToArray();
            search.SetTextWithoutNotify(previousQuery);
            var submit = WorkspaceAction(card, F("Confirm", "确定"), () =>
            {
                if (selected == null) return;
                var query = search.text;
                ShowScheduleProposal(selected);
                if (!PhoneFullPage || _clientDialog == null) return;
                void Back() => OpenScheduleClientPicker(selected, query);
                var back = _clientDialog.transform.Find("Card/Close").GetComponent<Button>();
                back.onClick.RemoveAllListeners();
                back.onClick.AddListener(Back);
                _clientDialog.GetComponent<KeyboardFocusScope>().Configure(true, Back);
            }, true);
            submit.name = "ConfirmScheduleClient";
            WorkspaceLayout.Bottom(submit.transform, 0, 1, 16, 48, 16, 16);
            bool Eligible(ClientRecord client) => client.Account != null &&
                client.Account.Backend == BackendClient.BaseUrl && Guid.TryParse(client.Account.IdentityCode, out _);

            void Render()
            {
                string query = search.text.Trim();
                ClearClientChildren(list);
                bool eligible = items.Any(Eligible);
                var visible = items.Where(client => query.Length == 0 ||
                    (client.Name ?? "").IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
                    .OrderByDescending(Eligible).ThenBy(client => client.Name).ToArray();
                submit.interactable = selected != null && visible.Any(client => client.Id == selected.Id && Eligible(client));
                if (visible.Length == 0 || !eligible)
                {
                    var row = ClientRow(list, "NoScheduleClients", 68);
                    row.GetComponent<Image>().color = Color.clear;
                    ClientText(row, query.Length > 0 && visible.Length == 0
                            ? F("No matching clients.", "没有匹配的来访者。")
                            : F("Link a client to an account in Clients before scheduling.", "请先在来访者资料中关联账号，再安排会话。"),
                        15, .04f, .05f, .92f, .9f, EntryMuted);
                }
                foreach (var client in visible)
                {
                    bool canSelect = Eligible(client);
                    var row = ClientRow(list, "Client", 64);
                    row.GetComponent<Image>().color = Color.clear;
                    var button = WorkspaceAction(row, "", () => { selected = client; Render(); });
                    WorkspaceLayout.Body(button.transform, 0, 1, 2, 2, 4, 4);
                    button.interactable = canSelect;
                    if (selected != null && selected.Id == client.Id) button.GetComponent<Image>().color = WorkspaceSelection;
                    var avatar = (RectTransform)AddScheduleAvatar(button.transform, client.Account?.UserId ?? 0, null,
                        client.Name, 0, .5f, 38, client);
                    avatar.anchoredPosition = new Vector2(32, 0);
                    foreach (var graphic in avatar.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
                    var label = ClientText(button.transform, canSelect ? client.Name :
                        client.Name + F(" · Account not linked", " · 未关联账号"), 16, 0, 0, 1, 1,
                        canSelect ? EntryInk : EntryMuted);
                    label.rectTransform.offsetMin = new Vector2(62, 0);
                    label.rectTransform.offsetMax = new Vector2(-12, 0);
                    label.enableWordWrapping = false;
                }
            }
            if (_clientDialog != null)
                card.gameObject.AddComponent<KeyboardAwareLayout>().Configure(search, (size, keyboard) =>
                {
                    WorkspaceLayout.Body(list.parent, 0, 1, 122, keyboard + 73, 12, 12);
                    WorkspaceLayout.Bottom(submit.transform, 0, 1, keyboard + 16, 48, 16, 16);
                });
            search.onValueChanged.AddListener(_ => Render());
            Render();
        }
        void ShowScheduleProposal(ClientRecord client)
        {
            if(!CanUsePersonalClientDirectory)return;
            ShowScheduleProposal(client.Name,client.Account.IdentityCode,null,null,client,client.Account.UserId,null);
        }
        void ShowOrganizationScheduleProposal(BackendClient.OrganizationWorkspace workspace,
            BackendClient.OrganizationClient client)
        {
            if(workspace==null||client==null||client.archived)return;
            bool allowed=BackendClient.Instance.IsOrganizationTherapist
                ? BackendClient.Instance.ManagedCanCreateSchedules : workspace.can_create_schedules;
            if(!allowed)return;
            ShowScheduleProposal(client.name,null,workspace.id,client.id,null,client.linked_user_id,client.avatar_url);
        }
        private RectTransform LiveScheduleDuration(Transform parent, Func<DateTime> start, int initialMinutes,
            Action<int> changed, out Action refresh)
        {
            int minutes = initialMinutes;
            var row = ClientRect(parent, "PlannedEnd", .06f, .32f, .88f, .11f);
            var label = ClientText(row, "", 16, .15f, 0, .70f, 1, HomeText);
            label.alignment = TextAlignmentOptions.Center;
            void UpdateLabel()
            {
                var end = ScheduleInstant(start()).AddMinutes(minutes).ToLocalTime();
                label.text = F("Ends at ", "计划结束于 ") + end.ToString("HH:mm") + " · " + minutes + F(" min", " 分钟");
            }
            void Change(int delta)
            {
                minutes = Mathf.Clamp(minutes + delta, 5, 1440);
                changed(minutes);
                UpdateLabel();
            }
            ClientButton(row, "−", 0, 0, .14f, 1, () => Change(-5));
            ClientButton(row, "+", .86f, 0, .14f, 1, () => Change(5));
            refresh = UpdateLabel;
            UpdateLabel();
            return row;
        }

        private void ShowScheduleProposal(string clientName,string clientCode,
            string organizationId,string organizationClientId,ClientRecord client,int participantId,string avatarUrl)
        {
            var box=WorkspaceDialog(ScheduleLiveSessionLabel,620,700, fullPage: true);var dialog=_clientDialog;
            var participant = ClientRect(box, "ScheduleParticipant", 0, 0, 1, 0);
            StyleWorkspaceCard(participant.gameObject.AddComponent<Image>());
            WorkspaceLayout.Top(participant, 0, 1, 78, 54, 18, 18);
            var avatar = (RectTransform)AddScheduleAvatar(participant, participantId, avatarUrl, clientName, 0, .5f, 38, client);
            WorkspaceLayout.Top(avatar, 0, 0, 8, 38, 9, -47);
            var participantName = ClientText(participant, clientName, 18, 0, 0, 1, 1, EntryInk);
            participantName.rectTransform.offsetMin = new Vector2(58, 0);
            participantName.rectTransform.offsetMax = new Vector2(-10, 0);
            participantName.enableWordWrapping = false;
            var timezone = ClientText(box, F("Times use your device time zone.", "时间使用设备时区。"),
                15, 0, 0, 1, 0, EntryMuted);
            DateTime selectedStart = DefaultScheduleStart(ScheduleStartMinimum());
            var dateLabel = ClientText(box, F("Date", "会话日期"), 16, 0, 0, 1, 0, EntryInk);
            var timeLabel = ClientText(box, F("Start time", "开始时间"), 16, 0, 0, 1, 0, EntryInk);
            int minutes = 60;
            var duration = LiveScheduleDuration(box, () => selectedStart, minutes, value => minutes = value, out var refreshEnd);
            Button date = null, time = null;
            void SetStart(DateTime value)
            {
                selectedStart = value;
                refreshEnd();
                date.GetComponentInChildren<TMP_Text>().text = value.ToString("D", Localization.Culture);
                time.GetComponentInChildren<TMP_Text>().text = ScheduleClockLabel(value);
            }
            date = ClientButton(box, selectedStart.ToString("D", Localization.Culture), .05f, .52f, .9f, .065f,
                () => ShowScheduleStartDatePicker(dialog.transform, selectedStart, SetStart));
            time = ClientButton(box, ScheduleClockLabel(selectedStart), .05f, .39f, .9f, .065f,
                () => ShowScheduleTimePicker(dialog.transform, selectedStart, SetStart, ScheduleStartMinimum, ScheduleLeadMinutes));
            var status = ClientText(box, "", 14, 0, 0, 1, 0, EntryMuted);
            bool busy=false;string signature="",requestId="";
            var cancel = ClientButton(box,"dialog.cancel",.05f,.025f,.4f,.065f,()=>{CloseClientDialog();ShowSchedules();});
            var confirm = ClientButton(box,ScheduleLiveSessionLabel,.53f,.025f,.42f,.065f,()=>
            {
                if(busy || dialog==null || dialog!=_clientDialog)return;
                if(TimeZoneInfo.Local.IsInvalidTime(selectedStart)||TimeZoneInfo.Local.IsAmbiguousTime(selectedStart))
                {status.text=F("Choose an unambiguous start time in your time zone.","请选择当地时区内明确有效的开始时间。");return;}
                var start = ScheduleInstant(selectedStart);
                var now=DateTimeOffset.UtcNow;
                if(start<now.AddMinutes(ScheduleLeadMinutes)||start>now.AddDays(366)){status.text=ScheduleStartTimeError();return;}
                string current=start.ToString("o") + "/" + minutes;
                if(current!=signature){signature=current;requestId=Guid.NewGuid().ToString();}
                var body=new ScheduleProposal{id=requestId,client_code=clientCode,
                    organization_id=organizationId,organization_client_id=organizationClientId,
                    starts_at=start.ToString("o"),duration_minutes=minutes,utc_offset_minutes=(int)start.Offset.TotalMinutes};
                busy=true;date.interactable=time.interactable=false;
                var loading=BeginUiOperation(F("Scheduling session…","正在安排会话…"),20f,()=>
                {
                    if(dialog==null||dialog!=_clientDialog)return;
                    busy=false;date.interactable=time.interactable=true;
                    status.text=F("The request timed out. Please try again.","请求超时，请重试。");
                });
                BackendClient.Instance.Schedules("",body,json=>
                {
                    if(!CompleteUiOperation(loading))return;
                    if(dialog!=null&&dialog==_clientDialog)ShowScheduleDetail(JsonUtility.FromJson<ScheduledSession>(json).id);
                },error=>
                {
                    if(!CompleteUiOperation(loading))return;
                    if(dialog!=null&&dialog==_clientDialog){busy=false;date.interactable=time.interactable=true;status.text=ScheduleRequestError(error);}
                });
            },true);
            WorkspaceLayout.Top(dateLabel.transform, 0, 1, 145, 27, 18, 18);
            WorkspaceLayout.Top(date.transform, 0, 1, 176, 48, 18, 18);
            WorkspaceLayout.Top(timeLabel.transform, 0, 1, 234, 27, 18, 18);
            WorkspaceLayout.Top(time.transform, 0, 1, 265, 48, 18, 18);
            WorkspaceLayout.Top(timezone.transform, 0, 1, 320, 35, 18, 18);
            WorkspaceLayout.Top(duration.transform, 0, 1, 355, 42, 18, 18);
            WorkspaceLayout.Bottom(status.transform, 0, 1, 70, 44, 18, 18);
            WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 16, 48, 18, 5);
            WorkspaceLayout.Bottom(confirm.transform, .5f, 1, 16, 48, 5, 18);
            foreach (var control in new[] { date, time, cancel, confirm }) StyleWorkspaceAction(control, control == confirm);
            confirm.GetComponentInChildren<TMP_Text>().enableWordWrapping = CompactWorkspace;
        }

        private const int ScheduleLeadMinutes = 2;
        private const string ScheduleServerStartTimeError = "Choose a start time between 1 minute and one year from now.";

        private static DateTimeOffset ScheduleStartMinimum() => DateTimeOffset.UtcNow.AddMinutes(ScheduleLeadMinutes);
        private static DateTimeOffset ScheduleInstant(DateTime local) =>
            new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local.GetUtcOffset(local));
        private static string ScheduleClockLabel(DateTime local) => local.ToString("HH:mm", CultureInfo.InvariantCulture);
        private static string ScheduleStartTimeError() => F("Choose a start time at least 2 minutes from now and within the next year.",
            "请选择距现在至少 2 分钟且不超过 1 年的开始时间。");
        private static string ScheduleRequestError(string error) => error == ScheduleServerStartTimeError ? ScheduleStartTimeError() : error;

        private static bool ScheduleMinuteAvailable(DateTime local, DateTimeOffset minimum, TimeZoneInfo zone)
        {
            local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            return !zone.IsInvalidTime(local) && !zone.IsAmbiguousTime(local) &&
                new DateTimeOffset(local, zone.GetUtcOffset(local)) >= minimum;
        }

        private static DateTimeOffset RoundUpScheduleMinute(DateTimeOffset instant)
        {
            long remainder = instant.Ticks % TimeSpan.TicksPerMinute;
            return remainder == 0 ? instant : instant.AddTicks(TimeSpan.TicksPerMinute - remainder);
        }

        private static DateTime? FirstScheduleMinute(DateTime date, DateTimeOffset minimum, TimeZoneInfo zone)
        {
            var rounded = TimeZoneInfo.ConvertTime(RoundUpScheduleMinute(minimum), zone).DateTime;
            var candidate = date.Date < rounded ? rounded : date.Date;
            while (candidate.Date == date.Date)
            {
                if (ScheduleMinuteAvailable(candidate, minimum, zone)) return candidate;
                candidate = candidate.AddMinutes(1);
            }
            return null;
        }

        private static DateTime DefaultScheduleStart(DateTimeOffset minimum)
        {
            var zone = TimeZoneInfo.Local;
            var date = TimeZoneInfo.ConvertTime(minimum, zone).Date;
            while (true)
            {
                var candidate = FirstScheduleMinute(date, minimum, zone);
                if (candidate.HasValue) return candidate.Value;
                date = date.AddDays(1);
            }
        }

        private void ShowScheduleStartDatePicker(Transform parent, DateTime current, Action<DateTime> onSelected) =>
            ShowScheduleDatePicker(parent, current, F("Choose date", "选择日期"), ScheduleStartMinimum,
                DateTime.Today.AddYears(1), onSelected);

        private void ShowScheduleDatePicker(Transform parent, DateTime current, string title,
            Func<DateTimeOffset> minimum, DateTime lastDate, Action<DateTime> onSelected)
        {
            var first = DefaultScheduleStart(minimum());
            ShowDatePicker(parent, current.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), title,
                first.Date, lastDate, false, value =>
                {
                    if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return;
                    var cutoff = minimum();
                    if (date == current.Date && ScheduleMinuteAvailable(current, cutoff, TimeZoneInfo.Local)) return;
                    onSelected(FirstScheduleMinute(date, cutoff, TimeZoneInfo.Local) ?? DefaultScheduleStart(cutoff));
                });
        }

        private void ShowScheduleTimePicker(Transform parent, DateTime current, Action<DateTime> onSelected,
            Func<DateTimeOffset> minimum, int visibleLeadMinutes = 0)
        {
            var zone = TimeZoneInfo.Local;
            var day = current.Date;
            int hour = current.Hour, minute = current.Minute;
            var overlay=ClientRect(parent,"TimePicker",0,0,1,1);
            var backdrop=overlay.gameObject.AddComponent<Image>();
            backdrop.color=new Color(0,0,0,HomeIsLight?.42f:.72f);
            Sandplay.UI.DialogBackdrop.Apply(backdrop);
            var card=ClientRect(overlay,"Time",.5f,.5f,0,0);
            PlaceWorkspaceDialog(card, 480, 570);
            StylePopupSurface(card.gameObject.AddComponent<Image>());
            void Close()
            {
                overlay.gameObject.SetActive(false);
                if(Application.isPlaying)Destroy(overlay.gameObject);else DestroyImmediate(overlay.gameObject);
            }
            ClientText(card,F("Choose time","选择时间"),22,.06f,.87f,.70f,.09f,HomeText);
            ClientButton(card,"×",.84f,.88f,.10f,.075f,Close);
            var picked=ClientText(card,"",24,.06f,.78f,.88f,.07f,HomeText);
            picked.alignment=TextAlignmentOptions.Center;
            ClientText(card,F("Hour","小时"),13,.06f,.70f,.56f,.05f,HomeMuted).alignment=TextAlignmentOptions.Center;
            ClientText(card,F("Minute","分钟"),13,.64f,.70f,.30f,.05f,HomeMuted).alignment=TextAlignmentOptions.Center;
            var hours=ClientScroll(card,"Hours",.06f,.18f,.56f,.50f);
            var minutes=ClientScroll(card,"Minutes",.64f,.18f,.30f,.50f);
            Button done = null;
            DateTime renderedMinimum = default;
            DateTime renderedVisibleFrom = default;
            DateTime Choice(int h, int m) => day.AddHours(h).AddMinutes(m);
            DateTime LimitToDay(DateTime time) => time < day ? day : time.Date > day ? day.AddDays(1) : time;
            DateTime MinimumOnDay(DateTimeOffset cutoff) => LimitToDay(TimeZoneInfo.ConvertTime(RoundUpScheduleMinute(cutoff), zone).DateTime);
            DateTime VisibleFrom(DateTimeOffset cutoff)
            {
                var local = TimeZoneInfo.ConvertTime(cutoff.AddMinutes(-visibleLeadMinutes), zone);
                return LimitToDay(local.Date.AddHours(local.Hour));
            }
            int FirstMinuteInHour(int h, DateTimeOffset cutoff)
            {
                for (int m = 0; m < 60; m++)
                    if (ScheduleMinuteAvailable(Choice(h, m), cutoff, zone)) return m;
                return -1;
            }
            void EnableChoice(Button button, bool enabled)
            {
                button.interactable = enabled;
                if (!enabled) button.GetComponentInChildren<TMP_Text>().color = HomeMuted;
            }
            void ScrollTo(Transform content,int count,int selected)
            {
                var scroll=content.parent.GetComponent<ScrollRect>();
                Canvas.ForceUpdateCanvases();
                scroll.verticalNormalizedPosition=count<=1?1f:1f-(float)selected/(count-1);
            }
            void Render(DateTimeOffset cutoff)
            {
                renderedMinimum = MinimumOnDay(cutoff);
                renderedVisibleFrom = VisibleFrom(cutoff);
                ClearClientChildren(hours);ClearClientChildren(minutes);
                var first = FirstScheduleMinute(day, cutoff, zone);
                done.interactable = first.HasValue;
                if (first.HasValue && !ScheduleMinuteAvailable(Choice(hour, minute), cutoff, zone))
                {
                    hour = first.Value.Hour;
                    minute = first.Value.Minute;
                }
                picked.text = first.HasValue ? ScheduleClockLabel(Choice(hour, minute)) :
                    F("No times left on this date", "此日期已无可选时间");
                int firstHour = renderedVisibleFrom.Date > day ? 24 : renderedVisibleFrom.Hour;
                for (int h = firstHour; h < 24; h++)
                {
                    int value = h;
                    bool enabled = FirstMinuteInHour(value, cutoff) >= 0;
                    var row = ClientRow(hours, "Hour", 48);
                    var button = ClientButton(row, value.ToString("00"), .02f, .04f, .96f, .92f, () =>
                    {
                        var now = minimum();
                        int earliestMinute = FirstMinuteInHour(value, now);
                        if (hour != value && earliestMinute >= 0)
                        {
                            hour = value;
                            minute = earliestMinute;
                        }
                        Render(now);
                    }, enabled && hour == value);
                    EnableChoice(button, enabled);
                }
                if (first.HasValue)
                {
                    for (int m = 0; m < 60; m++)
                    {
                        int value = m;
                        var row = ClientRow(minutes, "Minute", 48);
                        var button = ClientButton(row, value.ToString("00"), .02f, .04f, .96f, .92f, () =>
                        {
                            var now = minimum();
                            if (ScheduleMinuteAvailable(Choice(hour, value), now, zone)) minute = value;
                            Render(now);
                        }, minute == value);
                        EnableChoice(button, ScheduleMinuteAvailable(Choice(hour, value), cutoff, zone));
                    }
                }
                ScrollTo(hours, 24 - firstHour, Mathf.Max(0, hour - firstHour));
                ScrollTo(minutes, first.HasValue ? 60 : 0, minute);
            }
            ClientButton(card,"dialog.cancel",.06f,.05f,.42f,.085f,Close);
            done = ClientButton(card,"clients.done",.52f,.05f,.42f,.085f,()=>
            {
                var cutoff = minimum();
                var choice = Choice(hour, minute);
                if (!ScheduleMinuteAvailable(choice, cutoff, zone)) { Render(cutoff); return; }
                onSelected(choice);
                Close();
            },true);
            IEnumerator RefreshOptions()
            {
                var interval = new WaitForSecondsRealtime(1);
                while (overlay != null && overlay.gameObject.activeInHierarchy)
                {
                    var cutoff = minimum();
                    if (MinimumOnDay(cutoff) != renderedMinimum || VisibleFrom(cutoff) != renderedVisibleFrom) Render(cutoff);
                    yield return interval;
                }
            }
            Render(minimum());
            if (Application.isPlaying) StartCoroutine(RefreshOptions());
        }
        void ShowScheduleDetail(string id,bool openReport=false)
        {
            if(!Guid.TryParse(id,out _))return;
            var box=ClientDialog(F("Session details","会话详情"),620,640);var dialog=_clientDialog;
            var status=ClientText(box,F("Loading…","正在加载…"),13,.05f,.105f,.9f,.08f,HomeMuted);
            BackendClient.Instance.Schedules(id+"/",null,json=>
            {
                if(dialog==null||dialog!=_clientDialog)return;
                var item=JsonUtility.FromJson<ScheduledSession>(json);status.text="";
                bool viewerIsTherapist=item.therapist_id==BackendClient.Instance.UserId;
                if(openReport&&viewerIsTherapist&&item.kind=="test"&&item.status=="completed"&&!string.IsNullOrEmpty(item.report_state))
                {
                    CloseClientDialog();
                    ShowHomeSection("reports");
                    if (item.report_state == "done") ViewTestReport(item, _therapistReportStatus);
                    else OpenTestReport(item,_therapistReportStatus);
                    return;
                }
                if (openReport && viewerIsTherapist && !string.IsNullOrEmpty(item.live_report_id))
                {
                    CloseClientDialog();
                    ShowHomeSection("reports");
                    OpenLiveSessionReport(item.live_report_id, _therapistReportStatus);
                    return;
                }
                string participantName=viewerIsTherapist?item.client_name:item.therapist_name;
                var clientRecords=viewerIsTherapist?LoadScheduleClientRecords():Array.Empty<ClientRecord>();
                var portrait = AddScheduledParticipantAvatar(box,item,BackendClient.Instance.UserId,clientRecords,.10f,.76f,58);
                var participantLabel=ClientText(box,participantName,20,.05f,.70f,.9f,.12f,HomeText);
                participantLabel.rectTransform.offsetMin=new Vector2(76,0);
                participantLabel.color = WorkspaceAccent;
                BindScheduledProfile(portrait, participantLabel, item, BackendClient.Instance.UserId);
                ClientText(box,ScheduleTime(item),16,.05f,.57f,.9f,.12f,HomeText);
                var stateLabel=ClientText(box,ScheduledSessionState(item),18,.05f,.48f,.9f,.07f,HomeMuted);
                bool ended = ScheduleHasEnded(item, DateTimeOffset.Now);
                if (item.status == "accepted" && !ended)
                {
                    var check = ClientRect(box, "ScheduleConfirmed", .05f, .515f, 0, 0);
                    check.pivot = new Vector2(0, .5f);
                    check.sizeDelta = new Vector2(16, 16);
                    SearchIcon(check, Sandplay.UI.RecordSearchGlyph.Kind.Check, new Color(.34f, .82f, .56f));
                    stateLabel.rectTransform.offsetMin = new Vector2(23, 0);
                }
                if(viewerIsTherapist&&item.can_manage)
                {
                    ClientButton(box,F("Edit schedule","编辑日程"),.05f,.025f,.42f,.07f,()=>
                    {if(item.kind=="test")ShowTestScheduleDialog(item);else ShowOnlineScheduleEdit(item);});
                    ClientButton(box,F("Cancel schedule","取消日程"),.53f,.025f,.42f,.07f,()=>ConfirmParticipantScheduleCancel(item));
                }
                if(item.kind=="test")
                {
                    ClientText(box,item.duration_minutes+F(" minute test", " 分钟测试"),18,.05f,.37f,.90f,.08f,HomeText);
                    ClientText(box,TestTimingDescription(item),12,.05f,.275f,.90f,.085f,HomeMuted);
                    if(!viewerIsTherapist)
                    {
                        bool pending=CurrentTestOutbox().Read(item.id)!=null;
                        bool confirmed=CurrentTestOutbox().Confirmed(item.id);
                        if (pending || confirmed)
                            ClientButton(box, pending ? F("Upload pending · view status","待上传 · 查看状态") :
                                F("View submission","查看提交状态"), .05f,.19f,.90f,.075f,
                                () => ShowTestSubmissionStatus(item.id), true);
                        else if (!ended && (item.status == "accepted" || item.status == "in_progress"))
                            ClientButton(box, F("Enter test waiting room", "进入测试候考室"), .05f,.19f,.90f,.075f,
                                () => ShowTestWaitingRoom(item), true);
                    }
                    else
                    {
                        var open=ClientButton(box,F("Open saved table", "打开已保存的沙盘"),.05f,.19f,.90f,.075f,()=>OpenScheduledTestTable(item,status),true);
                        open.gameObject.SetActive(HasFinalTestTable(item));
                        var watch=ClientButton(box,F("Watch","实时观看"),.05f,.19f,.90f,.075f,()=>OpenScheduleWatch(item.id),true);
                        watch.gameObject.SetActive(CanWatchSchedule(item,BackendClient.Instance.UserId));
                        status.text=TestCloudSaveStatus(item);
                        PollTestCloudStatus(item,dialog,open,watch,status,stateLabel);
                    }
                    return;
                }
                if (item.status == "accepted" && !ended)
                    ClientText(box,F("Confirmed sessions have reminders one day, one hour and 10 minutes before the start.","预约确认后，将在开始前一天、一小时及十分钟提醒。"),14,.05f,.29f,.9f,.15f,HomeMuted);
                if (viewerIsTherapist && !string.IsNullOrEmpty(item.live_report_id))
                    ClientButton(box, F("Open session report", "打开会话报告"), .05f, .19f, .90f, .075f,
                        () => OpenLiveSessionReport(item.live_report_id, status), true);
                bool busy=false;
                void Act(string action)
                {
                    if(busy||dialog==null||dialog!=_clientDialog)return;busy=true;
                    var loading=BeginUiOperation(F("Updating session…","正在更新会话…"),20f,()=>
                    {
                        if(dialog==null||dialog!=_clientDialog)return;
                        busy=false;status.text=F("The update timed out. Please try again.","更新超时，请重试。");
                    });
                    BackendClient.Instance.Schedules(id+"/",new ScheduleAction{action=action},result=>
                    {
                        if(!CompleteUiOperation(loading))return;
                        if(dialog!=null&&dialog==_clientDialog)ShowScheduleDetail(id);
                    },error=>
                    {
                        if(!CompleteUiOperation(loading))return;
                        if(dialog!=null&&dialog==_clientDialog){busy=false;status.text=error;}
                    });
                }
                if(item.status=="pending"&&item.client_id==BackendClient.Instance.UserId)
                {
                    ClientButton(box,F("Accept","接受"),.53f,.19f,.42f,.07f,()=>Act("accept"),true);
                    ClientButton(box,F("Decline","拒绝"),.05f,.19f,.42f,.07f,()=>Act("decline"));
                }
                if(!viewerIsTherapist&&item.status=="accepted")
                    ClientButton(box,F("Cancel session","取消会话"),.53f,.025f,.42f,.07f,()=>ConfirmScheduleCancellation(id));
                AddScheduledSessionControls(box,dialog,item,status);
            },error=>{if(dialog!=null&&dialog==_clientDialog)status.text=error;});
        }
        private void ConfirmParticipantScheduleCancel(ScheduledSession item)
        {
            var box=ClientDialog(F("Cancel this participant’s schedule?","取消此来访者的日程？"),620,360);var dialog=_clientDialog;
            var status=ClientText(box,F("Only this participant’s schedule will be cancelled. The client and any notified report receiver will receive a cancellation notice.","仅取消此来访者的安排。来访者及已通知的报告接收人将收到取消通知。"),15,.06f,.33f,.88f,.44f,HomeText);
            bool busy=false;
            var keep = ClientButton(box,F("Keep schedule","保留日程"),.06f,.07f,.42f,.16f,()=>ShowScheduleDetail(item.id));
            var cancel = ClientButton(box,F("Cancel schedule","取消日程"),.52f,.07f,.42f,.16f,()=>
            {
                if(busy)return;busy=true;
                BackendClient.Instance.Schedules(item.id+"/change/",new TestScheduleRequest{action="cancel",revision=item.revision},_=>
                {if(dialog!=null&&dialog==_clientDialog){CloseClientDialog();ShowSchedules();}},error=>{if(status!=null){busy=false;status.text=error;}});
            },true);
            StyleWorkspaceAction(keep);
            StyleWorkspaceAction(cancel, true);
            cancel.GetComponent<Image>().color = WorkspaceDanger;
        }

        private void ShowOnlineScheduleEdit(ScheduledSession item)
        {
            var box=WorkspaceDialog(F("Edit online session","编辑在线会话"),620,540, fullPage: true);var dialog=_clientDialog;
            DateTime selectedStart = DateTimeOffset.Parse(item.starts_at).LocalDateTime;
            var reminder = ClientText(box,F("The client will be notified of the new time. Reminders will use the updated schedule.","来访者会收到新时间通知，提醒也将按新日程发送。"),14,.06f,.65f,.88f,.16f,HomeMuted);
            int minutes = item.duration_minutes > 0 ? item.duration_minutes : 60;
            var duration = LiveScheduleDuration(box, () => selectedStart, minutes, value => minutes = value, out var refreshEnd);
            Button dateButton=null,timeButton=null;
            void SetStart(DateTime value)
            {
                selectedStart = value;
                refreshEnd();
                dateButton.GetComponentInChildren<TMP_Text>().text = value.ToString("d", Localization.Culture);
                timeButton.GetComponentInChildren<TMP_Text>().text = ScheduleClockLabel(value);
            }
            dateButton = ClientButton(box, selectedStart.ToString("d", Localization.Culture), .06f, .48f, .55f, .12f,
                () => ShowScheduleStartDatePicker(dialog.transform, selectedStart, SetStart));
            timeButton = ClientButton(box, ScheduleClockLabel(selectedStart), .65f, .48f, .29f, .12f,
                () => ShowScheduleTimePicker(dialog.transform, selectedStart, SetStart, ScheduleStartMinimum, ScheduleLeadMinutes));
            var status=ClientText(box,"",12,.06f,.205f,.88f,.10f,HomeMuted);bool busy=false;
            var save = ClientButton(box,F("Save changes","保存更改"),.06f,.07f,.88f,.13f,()=>
            {
                if(busy)return;
                if (TimeZoneInfo.Local.IsInvalidTime(selectedStart) || TimeZoneInfo.Local.IsAmbiguousTime(selectedStart))
                { status.text = F("Choose an unambiguous start time in your time zone.", "请选择当地时区内明确有效的开始时间。"); return; }
                var start = ScheduleInstant(selectedStart);
                var now=DateTimeOffset.UtcNow;
                if(start<now.AddMinutes(ScheduleLeadMinutes)||start>now.AddDays(366))
                {
                    status.text=ScheduleStartTimeError();
                    return;
                }
                busy = true;
                BackendClient.Instance.Schedules(item.id+"/change/",new LiveScheduleEdit{revision=item.revision,starts_at=start.ToString("o"),utc_offset_minutes=(int)start.Offset.TotalMinutes,live_duration_minutes=minutes},_=>
                {if(dialog!=null&&dialog==_clientDialog)ShowScheduleDetail(item.id);},error=>{if(status!=null){busy=false;status.text=ScheduleRequestError(error);}});
            },true);
            if (PhoneFullPage)
            {
                WorkspaceLayout.Top(reminder.transform, 0, 1, 60, 54, 16, 16);
                WorkspaceLayout.Top(dateButton.transform, 0, .62f, 120, 46, 16, 4);
                WorkspaceLayout.Top(timeButton.transform, .62f, 1, 120, 46, 4, 16);
                WorkspaceLayout.Top(duration, 0, 1, 175, 44, 16, 16);
                WorkspaceLayout.Top(status.transform, 0, 1, 224, 45, 16, 16);
                WorkspaceLayout.Bottom(save.transform, 0, 1, 16, 48, 16, 16);
                StyleWorkspaceAction(save, true);
            }
        }

        void ConfirmScheduleCancellation(string id)
        {
            var box=ClientDialog(F("Cancel this session?","取消此会话？"),540,330);var dialog=_clientDialog;bool busy=false;
            var status=ClientText(box,F("Both participants will be notified. Remaining reminders will stop.","双方将收到通知，后续提醒将停止。"),16,.06f,.36f,.88f,.38f,HomeText);
            var keep = ClientButton(box,F("Keep session","保留会话"),.06f,.06f,.42f,.14f,()=>ShowScheduleDetail(id));
            var cancel = ClientButton(box,F("Cancel session","取消会话"),.52f,.06f,.42f,.14f,()=>
            {
                if(busy)return;busy=true;
                var loading=BeginUiOperation(F("Cancelling session…","正在取消会话…"),20f,()=>
                {
                    if(dialog==null||dialog!=_clientDialog)return;
                    busy=false;status.text=F("The request timed out. Please try again.","请求超时，请重试。");
                });
                BackendClient.Instance.Schedules(id+"/",new ScheduleAction{action="cancel"},json=>
                {
                    if(!CompleteUiOperation(loading))return;
                    if(dialog!=null&&dialog==_clientDialog)ShowScheduleDetail(id);
                },error=>
                {
                    if(!CompleteUiOperation(loading))return;
                    if(dialog!=null&&dialog==_clientDialog){busy=false;status.text=error;}
                });
            },true);
            StyleWorkspaceAction(keep);
            StyleWorkspaceAction(cancel, true);
            cancel.GetComponent<Image>().color = WorkspaceDanger;
        }
    }
}
