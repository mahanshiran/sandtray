using System;
using System.Collections.Generic;
using Sandplay.Data;
using Sandplay.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private RectTransform _agendaMonthPanel;
        private RectTransform _agendaDateStrip;
        private DateTime? _agendaSelectedDate;
        private DateTime? _agendaMonth;
        private bool _agendaIsPaged;
        private readonly Dictionary<DateTime, RectTransform> _agendaDays = new();
        private readonly Dictionary<DateTime, int> _agendaCounts = new();

        private static DateTime? AgendaDate(ScheduledSession session) =>
            DateTimeOffset.TryParse(session.starts_at, out var start) ? start.ToLocalTime().Date : (DateTime?)null;

        private static void AddScheduleKindGlyph(RectTransform icon, bool sandtray, Color tint)
        {
            Graphic glyph;
            if (sandtray)
            {
                var tray = icon.gameObject.AddComponent<RecordSearchGlyph>();
                tray.Icon = RecordSearchGlyph.Kind.Tray;
                glyph = tray;
            }
            else
            {
                var camera = icon.gameObject.AddComponent<MeetingHudGlyph>();
                camera.Icon = MeetingHudGlyph.Kind.Camera;
                glyph = camera;
            }
            glyph.color = tint;
            glyph.raycastTarget = false;
        }

        private (RectTransform Icon, TMP_Text Label) AddScheduleType(Transform row, bool test)
        {
            var icon = ClientRect(row, test ? "TestIcon" : "LiveSessionIcon", 0, 0, 0, 0);
            WorkspaceLayout.Top(icon, 0, 0, 40, 16, 61, -77);
            AddScheduleKindGlyph(icon, test, HomeMuted);
            var type = ClientText(row, test ? F("Test", "测试") : F("Live session", "在线会话"),
                15, 0, 0, 0, 0, HomeMuted);
            type.enableWordWrapping = false;
            WorkspaceLayout.Top(type.transform, 0, .53f, 37, 24, 82, 3);
            return (icon, type);
        }

        private void BuildAgendaRow(Transform list, ScheduledSession item, int viewerId, ClientRecord[] records, double elapsed)
        {
            var row = ClientRow(list, "Session", 112);
            StyleWorkspaceCard(row.GetComponent<Image>());
            var open = row.gameObject.AddComponent<Button>();
            open.targetGraphic = row.GetComponent<Image>();
            open.onClick.AddListener(() => ShowScheduleDetail(item.id));
            var avatar = AddScheduledParticipantAvatar(row, item, viewerId, records, 0, 1, 38);
            WorkspaceLayout.Top(avatar, 0, 0, 9, 38, 12, -50);

            string participant = item.therapist_id == viewerId ? item.client_name : item.therapist_name;
            var heading = ClientText(row, participant, 19, 0, 0, 0, 0, EntryInk);
            heading.fontStyle = FontStyles.Bold;
            heading.enableWordWrapping = false;
            WorkspaceLayout.Top(heading.transform, 0, 1, 7, 28, 62, 85);
            string startTime = DateTimeOffset.TryParse(item.starts_at, out var start)
                ? start.ToLocalTime().ToString("t", Localization.Culture) : "—";
            var time = ClientText(row, startTime, 15, 0, 0, 0, 0, EntryInk);
            time.alignment = TextAlignmentOptions.MidlineRight;
            WorkspaceLayout.Top(time.transform, 1, 1, 8, 26, -83, 10);

            var type = AddScheduleType(row, item.kind == "test");
            var statusPill = ClientRect(row, "AgendaStatus", 0, 0, 0, 0);
            var pill = statusPill.gameObject.AddComponent<Image>();
            ApplyHomeRoundedCorners(pill, 9);
            pill.raycastTarget = false;
            var status = ClientText(statusPill, "", 14, .06f, 0, .88f, 1, EntryInk);
            status.enableWordWrapping = false;
            status.alignment = TextAlignmentOptions.Center;
            WorkspaceLayout.Top(statusPill, .61f, 1, 34, 25, 3, 10);

            var view = ClientButton(row, F("View", "查看"), 0, 0, 0, 0, () => ShowScheduleDetail(item.id));
            StyleWorkspaceAction(view);
            WorkspaceLayout.Top(view.transform, 1, 1, 62, 44, -75, 9);
            var action = ClientButton(row, F("Watch", "实时观看"), 0, 0, 0, 0, () =>
            {
                var backend = BackendClient.Instance;
                if (backend == null || !_scheduleRowActions.TryGetValue(item.id, out var current)) return;
                if (CanStartScheduleRow(current.Session, backend, DateTimeOffset.Now) ||
                    Time.realtimeSinceStartupAsDouble < _scheduleWatchFreshUntil &&
                    CanResumeScheduledSession(current.Session, backend.UserId))
                    StartScheduleFromList(item.id, backend);
                else if (ScheduledGuestRecovery(current.Session, backend.UserId) is SessionRecoveryEntry recovery)
                    RejoinScheduledSession(current.Session, recovery);
                else if (Time.realtimeSinceStartupAsDouble < _scheduleWatchFreshUntil &&
                    CanWatchSchedule(current.Session, backend.UserId))
                    OpenScheduleWatch(item.id);
            }, true);
            StyleWorkspaceAction(action, true);
            WorkspaceLayout.Top(action.transform, 1, 1, 62, 44, -177, 83);
            Button end = null;
            if (CanEndScheduledSession(item, viewerId))
            {
                end = ClientButton(row, F("End session", "结束会话"), 0, 0, 0, 0, () =>
                {
                    if (_scheduleRowActions.TryGetValue(item.id, out var current))
                        ConfirmScheduledSessionEnd(current.Session);
                });
                end.name = "EndScheduledSession";
                StyleWorkspaceAction(end);
                end.GetComponentInChildren<TMP_Text>().color = WorkspaceDanger;
                WorkspaceLayout.Top(end.transform, 1, 1, 62, 44, -270, 185);
            }
            WorkspaceLayout.Track(row, size =>
            {
                bool wide = size.x >= 545;
                row.GetComponent<LayoutElement>().preferredHeight = wide ? 89 : 112;
                int actionY = wide ? 38 : 62;
                if (wide)
                {
                    WorkspaceLayout.Top(heading.transform, 0, .52f, 7, 30, 62, 4);
                    WorkspaceLayout.Top(type.Icon, .54f, .54f, 14, 16, 0, -16);
                    WorkspaceLayout.Top(type.Label.transform, .54f, .79f, 8, 28, 22, 0);
                    WorkspaceLayout.Top(statusPill, 0, .44f, 41, 28, 62, 20);
                }
                else
                {
                    WorkspaceLayout.Top(heading.transform, 0, 1, 7, 28, 62, 85);
                    WorkspaceLayout.Top(type.Icon, 0, 0, 40, 16, 61, -77);
                    WorkspaceLayout.Top(type.Label.transform, 0, .57f, 37, 24, 82, 3);
                    WorkspaceLayout.Top(statusPill, .61f, 1, 34, 25, 3, 10);
                }
                WorkspaceLayout.Top(view.transform, 1, 1, actionY, 44, -75, 9);
                WorkspaceLayout.Top(action.transform, 1, 1, actionY, 44, -177, 83);
                if (end != null) WorkspaceLayout.Top(end.transform, 1, 1, actionY, 44, -270, 185);
            });
            _scheduleRowActions[item.id] = (action, status, item);
            UpdateScheduleRowAction(action, status, item, BackendClient.Instance, DateTimeOffset.Now,
                elapsed < _scheduleWatchFreshUntil);
        }

        private void RenderAgendaCalendars()
        {
            if (_agendaMonthPanel == null || _agendaDateStrip == null) return;
            var selected = _agendaSelectedDate ?? DateTime.Today;
            var month = _agendaMonth ?? selected;
            FillAgendaMonth(_agendaMonthPanel, new DateTime(month.Year, month.Month, 1));
            ClearClientChildren(_agendaDateStrip);
            var calendar = ClientButton(_agendaDateStrip, "", .01f, .10f, .13f, .80f, () =>
            {
                var box = ClientDialog(F("Calendar", "日历"), 490, 470);
                var inner = ClientRect(box, "CalendarMonth", .025f, .03f, .95f, .81f);
                var current = _agendaSelectedDate ?? DateTime.Today;
                FillAgendaMonth(inner, new DateTime(current.Year, current.Month, 1), sheet: true);
            });
            StyleWorkspaceAction(calendar);
            AddHomeIconGraphic(calendar.transform, "calendar", new Vector2(.23f, .18f), new Vector2(.77f, .82f), EntryInk);
            var label = ClientText(_agendaDateStrip, selected.ToString(F("MMM", "M月"), Localization.Culture),
                17, .16f, .13f, .13f, .75f, EntryInk);
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center;
            int weekOffset = (7 + (int)selected.DayOfWeek - (int)Localization.Culture.DateTimeFormat.FirstDayOfWeek) % 7;
            long weekStart = selected.Ticks - weekOffset * TimeSpan.TicksPerDay;
            const float dayWidth = .70f / 7;
            for (int i = 0; i < 7; i++)
            {
                long ticks = weekStart + i * TimeSpan.TicksPerDay;
                if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks) continue;
                var date = new DateTime(ticks);
                string day = date.Day.ToString(Localization.Culture);
                var button = CreateMenuButton(_agendaDateStrip, day, day,
                    new Vector2(.29f + dayWidth * i, .12f), new Vector2(.28f + dayWidth * (i + 1), .88f), Color.clear);
                ConfigureWorkspaceFilterChip(button);
                StyleWorkspaceFilterChip(button, date == selected);
                var dayLabel = button.GetComponentInChildren<TMP_Text>();
                dayLabel.fontSizeMax = 16 * WorkspaceTouchScale;
                dayLabel.margin = new Vector4(2, 0, 2, 0);
                button.onClick.AddListener(() => SelectAgendaDate(date));
                if (_agendaCounts.TryGetValue(date, out int count) && count > 0) AddScheduleDot(button);
            }
        }

        private void FillAgendaMonth(Transform parent, DateTime month, bool sheet = false)
        {
            ClearClientChildren(parent);
            var previous = ClientButton(parent, "‹", .04f, .84f, .15f, .13f, () => Shift(-1));
            var next = ClientButton(parent, "›", .81f, .84f, .15f, .13f, () => Shift(1));
            StyleWorkspaceAction(previous);
            StyleWorkspaceAction(next);
            previous.interactable = month > DateTime.MinValue;
            next.interactable = month < new DateTime(9999, 12, 1);
            void Shift(int months)
            {
                var target = month.AddMonths(months);
                _agendaMonth = target;
                FillAgendaMonth(parent, target, sheet);
            }
            var heading = ClientText(parent, month.ToString("Y", Localization.Culture), 19, .20f, .84f, .60f, .13f, EntryInk);
            heading.alignment = TextAlignmentOptions.Center;
            heading.fontStyle = FontStyles.Bold;
            var culture = Localization.Culture.DateTimeFormat;
            int firstDay = (int)culture.FirstDayOfWeek;
            int offset = (7 + (int)month.DayOfWeek - firstDay) % 7;
            const float left = .025f;
            const float width = .95f / 7;
            for (int col = 0; col < 7; col++)
            {
                var weekday = ClientText(parent, culture.GetShortestDayName((DayOfWeek)((firstDay + col) % 7)),
                    13, left + col * width, .745f, width, .085f, HomeMuted);
                weekday.alignment = TextAlignmentOptions.Center;
            }
            var selected = _agendaSelectedDate ?? DateTime.Today;
            int last = DateTime.DaysInMonth(month.Year, month.Month);
            for (int day = 1; day <= last; day++)
            {
                DateTime date = month.AddDays(day - 1);
                int position = offset + day - 1;
                float x = left + position % 7 * width;
                float y = .625f - position / 7 * .094f;
                var button = ClientButton(parent, day.ToString(), x + .005f, y, width - .01f, .091f, () =>
                {
                    if (sheet) CloseClientDialog();
                    SelectAgendaDate(date);
                });
                StyleCalendarDate(button, date, selected);
            }
            _agendaCounts.TryGetValue(selected, out int count);
            string countLabel = count == 1 ? F("1 appointment", "1 项日程") : count + F(" appointments", " 项日程");
            if (_agendaIsPaged) countLabel += F(" on this page", "（此页）");
            var summary = ClientText(parent, selected.ToString("M", Localization.Culture) + "  ·  " + countLabel,
                15, .05f, .018f, .90f, .102f, HomeMuted);
            summary.alignment = TextAlignmentOptions.Center;
        }

        private void StyleCalendarDate(Button button, DateTime date, DateTime selected)
        {
            bool hasSchedule = _agendaCounts.TryGetValue(date, out int count) && count > 0;
            StyleWorkspaceAction(button, date == selected);
            var surface = button.GetComponent<Image>();
            if (date != selected) surface.color = hasSchedule ? WorkspaceSelection : Color.clear;
            button.GetComponent<Outline>().enabled = date == selected;

            if (hasSchedule) AddScheduleDot(button);
        }

        private void AddScheduleDot(Button button)
        {
            var dot = ClientRect(button.transform, "ScheduleDot", .5f, .16f, 0, 0);
            dot.sizeDelta = new Vector2(5, 5);
            var marker = dot.gameObject.AddComponent<Image>();
            marker.sprite = SessionAvatars.Circle();
            marker.color = new Color(.8f, .18f, .19f);
            marker.raycastTarget = false;
        }

        private void SelectAgendaDate(DateTime date)
        {
            _agendaSelectedDate = date;
            _agendaMonth = date;
            RenderAgendaCalendars();
            if (_agendaDays.TryGetValue(date, out var row) && row != null)
            {
                Canvas.ForceUpdateCanvases();
                var scroll = _scheduleListContent.parent.GetComponent<ScrollRect>();
                float overflow = scroll.content.rect.height - scroll.viewport.rect.height;
                scroll.verticalNormalizedPosition = overflow > 0
                    ? Mathf.Clamp01(1 + row.anchoredPosition.y / overflow) : 1;
            }
        }
    }
}
