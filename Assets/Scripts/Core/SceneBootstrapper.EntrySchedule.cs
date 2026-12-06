using System;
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
        private ScheduledSession _entryAppointment;
        private TMP_Text _entryScheduleTitle, _entryScheduleStatus;
        private Button _entryScheduleButton, _entryScheduleListButton;
        private bool _entryScheduleLoaded, _entryScheduleFailed, _entryScheduleLoading;
        private int _entryScheduleOwner, _entryScheduleEpoch = -1, _entryScheduleRequest;
        private double _entryScheduleRefreshAt;

        private void TickEntrySchedule()
        {
            if (_entryScheduleStatus == null || !_entryScheduleStatus.gameObject.activeInHierarchy) return;
            var backend = BackendClient.Instance;
            if (!backend.IsLoggedIn || backend.RequiresSignIn) return;
            int epoch = LocalAccountStorage.Epoch;
            int user = backend.UserId;
            if (user <= 0) return;
            if (_entryScheduleOwner != user || _entryScheduleEpoch != epoch)
            {
                _entryScheduleOwner = user;
                _entryScheduleEpoch = epoch;
                _entryScheduleRefreshAt = 0;
                _entryScheduleLoaded = _entryScheduleFailed = false;
                _entryScheduleLoading = false;
                _entryAppointment = null;
                RenderEntrySchedule();
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (_entryScheduleLoading || now < _entryScheduleRefreshAt) return;
            var role = _entryRole;
            _entryScheduleLoading = true;
            _entryScheduleRefreshAt = now + (role == EntryRole.Client ? 8 : 30);
            int request = ++_entryScheduleRequest;
            ScheduleList upcoming = null, ongoing = null;
            int remaining = 2;
            bool failed = false;
            void Finish()
            {
                if (--remaining != 0 || this == null || request != _entryScheduleRequest) return;
                _entryScheduleLoading = false;
                if (!backend.IsLoggedIn || backend.UserId != user || epoch != LocalAccountStorage.Epoch ||
                    role != CurrentEntryRole) return;
                _entryScheduleLoaded = true;
                _entryScheduleFailed = failed;
                _entryAppointment = SelectEntryAppointment(upcoming, ongoing, user, role == EntryRole.Client);
                RenderEntrySchedule();
            }
            void Failed(string _) { failed = true; Finish(); }
            backend.Schedules(ScheduleQuery(0, 0), null, json =>
            {
                upcoming = JsonUtility.FromJson<ScheduleList>(json);
                Finish();
            }, Failed);
            backend.Schedules(ScheduleQuery(0, 1), null, json =>
            {
                ongoing = JsonUtility.FromJson<ScheduleList>(json);
                Finish();
            }, Failed);
        }

        internal static ScheduledSession SelectEntryAppointment(ScheduleList upcoming, ScheduleList ongoing, int user, bool client)
        {
            var now = DateTimeOffset.Now;
            return (ongoing?.items ?? Array.Empty<ScheduledSession>())
                .Concat(upcoming?.items ?? Array.Empty<ScheduledSession>())
                .Where(item => item != null && !string.IsNullOrEmpty(item.id) &&
                    (client ? item.client_id == user : item.therapist_id == user) &&
                    !ScheduleHasEnded(item, now) &&
                    (item.status == "in_progress" || item.status == "accepted" || item.status == "pending"))
                .OrderBy(item => item.kind == "online" && item.status == "in_progress"
                    ? IsValidJoinRoomCode(item.room_code) ? 0 : 1 : 2)
                .ThenBy(item => DateTimeOffset.TryParse(item.starts_at, out var start) ? start : DateTimeOffset.MaxValue)
                .FirstOrDefault();
        }

        private static string EntryScheduleTime(ScheduledSession item)
        {
            if (!DateTimeOffset.TryParse(item.starts_at, out var start)) return Localization.Get("entry.next_session");
            var local = start.ToLocalTime();
            if (local.Date == DateTime.Today) return Localization.Get("entry.today", local.ToString("t", Localization.Culture));
            return local.ToString("f", Localization.Culture);
        }

        private void RenderEntrySchedule()
        {
            if (_entryScheduleStatus == null) return;
            bool sameOwner = _entryScheduleOwner == BackendClient.Instance.UserId &&
                _entryScheduleEpoch == LocalAccountStorage.Epoch;
            var item = sameOwner ? _entryAppointment : null;
            bool client = _entryScheduleTitle != null;
            bool loaded = sameOwner && _entryScheduleLoaded;
            bool failed = sameOwner && _entryScheduleFailed;
            var action = _entryScheduleButton != null ? _entryScheduleButton.GetComponentInChildren<TMP_Text>() : null;
            if (!client)
            {
                _entryScheduleStatus.text = item != null ? EntryScheduleTime(item) :
                    Localization.Get(!loaded ? "entry.schedule_loading" : failed ? "entry.schedule_unavailable" : "entry.no_sessions");
                bool showQuickAction = action != null && (item != null || (loaded && !failed));
                if (action != null)
                {
                    _entryScheduleButton.gameObject.SetActive(showQuickAction);
                    action.text = Localization.Get(CanResumeScheduledSession(item, BackendClient.Instance.UserId) ? "recovery.resume" :
                        item != null ? "entry.session_details" : "entry.schedule_session");
                }
                if (_entryScheduleListButton != null)
                    WorkspaceLayout.Bottom(_entryScheduleListButton.transform, 0, showQuickAction ? .5f : 1f, 7, 35, 15, showQuickAction ? 4 : 15);
                return;
            }

            _entryScheduleTitle.text = item != null ? EntryScheduleTime(item) :
                Localization.Get(!loaded ? "entry.schedule_loading" : failed ? "entry.schedule_unavailable" : "entry.no_upcoming");
            bool ready = item != null && !failed && item.kind == "online" && item.status == "in_progress" &&
                IsValidJoinRoomCode(item.room_code);
            bool interrupted = item?.kind == "online" && item.status == "in_progress" && !IsValidJoinRoomCode(item.room_code);
            bool canRejoin = ScheduledGuestRecovery(item, BackendClient.Instance.UserId) != null;
            _entryScheduleStatus.text = item == null ? "" : ready ? Localization.Get("entry.room_ready") :
                failed ? Localization.Get("entry.room_status_unavailable") :
                interrupted ? Localization.Get("recovery.host_wait") :
                item.kind == "online" && item.status != "pending" ? Localization.Get("entry.room_waiting") :
                ScheduledSessionState(item);
            _entryScheduleButton.gameObject.SetActive(item != null || failed);
            action.text = Localization.Get(canRejoin ? "recovery.rejoin" : ready ? "entry.join" : "entry.view_schedule");
        }

        private void OpenEntrySchedule()
        {
            var backend = BackendClient.Instance;
            if (!backend.IsLoggedIn) return;
            var item = _entryScheduleOwner == backend.UserId && _entryScheduleEpoch == LocalAccountStorage.Epoch
                ? _entryAppointment : null;
            if (item == null)
            {
                if (_entryRole == EntryRole.Client || _entryScheduleFailed)
                    ShowSchedules();
                else if (CanUsePersonalClientDirectory) ShowScheduleClientPicker();
                return;
            }
            if (_entryRole == EntryRole.Therapist && !_entryScheduleFailed && CanResumeScheduledSession(item, backend.UserId))
            {
                ResumeScheduledSession(item);
                return;
            }
            var recovery = _entryRole == EntryRole.Client ? ScheduledGuestRecovery(item, backend.UserId) : null;
            if (recovery != null)
            {
                RejoinScheduledSession(item, recovery);
                return;
            }
            if (_entryRole != EntryRole.Client || _entryScheduleFailed || item.kind != "online" ||
                item.status != "in_progress" || !IsValidJoinRoomCode(item.room_code))
            {
                ShowScheduleDetail(item.id);
                return;
            }
            var operation = BeginUiOperation(Localization.Get("entry.schedule_loading"));
            backend.Schedules(item.id + "/", null, json =>
            {
                if (!CompleteUiOperation(operation) || !UseClientSessionHome(_activeHomeNav) ||
                    _entrySurface == null || !_entrySurface.gameObject.activeInHierarchy) return;
                var fresh = JsonUtility.FromJson<ScheduledSession>(json);
                if (fresh != null && fresh.client_id == backend.UserId && fresh.kind == "online" &&
                    fresh.status == "in_progress" && !ScheduleHasEnded(fresh, DateTimeOffset.Now) &&
                    IsValidJoinRoomCode(fresh.room_code))
                    JoinScheduledRoom(item.id, fresh.room_code);
                else
                    ShowScheduleDetail(item.id);
            }, error =>
            {
                if (CompleteUiOperation(operation) && IsHomeMenuActive)
                    ShowLockedFeatureDialog(error, "entry.join_failed_title", offerUpgrade: false);
            });
        }
    }
}
