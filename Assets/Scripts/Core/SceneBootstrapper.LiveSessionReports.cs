using System;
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
        [Serializable] private sealed class LiveReport
        {
            public string id, client_name, started_at, ended_at, text, rich_html, report_state, appointment_id, hosted_session_id;
            public int client_id, report_revision, duration_minutes;
            public bool can_assign, organization_scoped;
            public bool Done => report_state == "done";
        }

        [Serializable] private sealed class LiveReportAction
        {
            public string action, text, rich_html;
            public int revision, client_id;
        }

        [Serializable] private sealed class LinkedReportClient
        {
            public int id;
            public string name, email;
        }

        [Serializable] private sealed class LinkedReportClients
        {
            public LinkedReportClient[] items;
        }

        private void ConfirmLiveReportDeletion(ScheduledSession item)
        {
            bool done = item.report_state == "done";
            var box = WorkspaceDialog(done ? F("Delete report?", "删除报告？") : F("Delete draft?", "删除草稿？"), 520, 270,
                fullPage: false, centerOnPhone: true);
            var dialog = _clientDialog;
            string participant = item.client_id > 0 ? item.client_name : F("Client to be assigned", "待关联来访者");
            var details = ClientText(box, participant + " · " + ScheduleTime(item), 16, 0, 0, 1, 1, EntryInk);
            WorkspaceLayout.Top(details.transform, 0, 1, 64, 38, 18, 18);
            var message = ClientText(box, done ? F("The session stays in your history. Recipients keep any copies already sent.",
                "会话仍保留在历史记录中。接收人可保留已发送的副本。") : F("The draft will be permanently deleted. The session stays in your history.",
                "草稿将被永久删除，会话仍保留在历史记录中。"), 16, 0, 0, 1, 1, EntryMuted);
            WorkspaceLayout.Top(message.transform, 0, 1, 105, 52, 18, 18);
            var status = ClientText(box, "", 14, 0, 0, 1, 1, EntryMuted);
            WorkspaceLayout.Bottom(status.transform, 0, 1, 62, 39, 18, 18);
            var cancel = WorkspaceAction(box, Localization.Get("dialog.cancel"), CloseClientDialog);
            var confirm = WorkspaceAction(box, Localization.Get("reports.delete"), null);
            confirm.GetComponent<Image>().color = WorkspaceDanger;
            confirm.GetComponentInChildren<TMP_Text>().color = Color.white;
            WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 14, 44, 18, 5);
            WorkspaceLayout.Bottom(confirm.transform, .5f, 1, 14, 44, 5, 18);
            var close = box.Find("Close").GetComponent<Button>();
            var focus = dialog.GetComponent<KeyboardFocusScope>();
            void SetPending(bool pending)
            {
                cancel.interactable = close.interactable = confirm.interactable = !pending;
                focus.Configure(true, pending ? null : (Action)CloseClientDialog);
            }

            void Failed(string error)
            {
                if (dialog == null || _clientDialog != dialog) return;
                SetPending(false);
                status.text = error;
            }

            confirm.onClick.AddListener(() =>
            {
                if (_clientDialog != dialog || !confirm.interactable) return;
                SetPending(true);
                status.text = done ? F("Deleting report…", "正在删除报告…") : F("Deleting draft…", "正在删除草稿…");
                string unconfirmed = F("The server did not confirm deletion. Try again.", "服务器未确认删除，请重试。");
                var operation = BeginUiOperation(status.text, 20f, () => Failed(unconfirmed));
                var request = new LiveReportAction { action = "delete", revision = item.report_revision };
                BackendClient.Instance.Schedules("live-reports/" + item.id + "/", request, json =>
                {
                    if (!CompleteUiOperation(operation)) return;
                    LiveReport receipt;
                    try { receipt = JsonUtility.FromJson<LiveReport>(json); }
                    catch (ArgumentException) { Failed(unconfirmed); return; }
                    if (receipt?.id != item.id || receipt.report_state != "deleted")
                    {
                        Failed(unconfirmed);
                        return;
                    }
                    bool scheduled = !string.IsNullOrEmpty(item.appointment_id);
                    try { if (!done) SessionManager.Instance?.DeleteLiveReview(scheduled ? item.appointment_id : item.hosted_session_id, scheduled); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                    { Debug.LogWarning("[Reports] Could not remove the saved live tray: " + error.GetType().Name); }
                    if (_clientDialog == dialog) CloseClientDialog();
                    RefreshTherapistReportsIfVisible();
                    if (_activeHomeNav != "reports" || _reportWorkClientId > 0) RefreshTherapistReportBadge();
                }, error => { if (CompleteUiOperation(operation)) Failed(error); });
            });
        }

        private void OpenLiveSessionReport(string id, TMP_Text errorStatus, bool write = false)
        {
            if (!Guid.TryParseExact(id, "D", out _)) return;
            var previous = _clientDialog;
            string section = _activeHomeNav;
            var loading = BeginUiOperation(F("Opening report…", "正在打开报告…"));
            BackendClient.Instance.Schedules("live-reports/" + id + "/", null, json =>
            {
                if (!CompleteUiOperation(loading) || _clientDialog != previous || _activeHomeNav != section) return;
                var report = JsonUtility.FromJson<LiveReport>(json);
                if (report?.id == id)
                {
                    if (report.Done && !write)
                        ShowSavedReportPreview(LiveReportDocument(report), CloseClientDialog,
                            (host, close, status) => ShowLiveReportRecipients(report, host, null, close, status));
                    else OpenLiveReportReview(report);
                }
                else ShowError(F("The session report could not be opened.", "无法打开会话报告。"));
            }, message =>
            {
                if (CompleteUiOperation(loading) && _clientDialog == previous) ShowError(message);
            });

            void ShowError(string message)
            {
                if (errorStatus != null && errorStatus.gameObject.activeInHierarchy) errorStatus.text = message;
                else ShowLockedFeatureDialog(message, offerUpgrade: false);
            }
        }

        private static AnalysisReport LiveReportDocument(LiveReport report) => new AnalysisReport
        {
            ReportId = report.id,
            Source = "manual",
            ResultText = report.text,
            Sections = string.IsNullOrEmpty(report.rich_html) ? null : RichReportDocument.Sections(report.rich_html, report.text, "", ""),
        };

        private bool ShowLiveReportRecipients(LiveReport report, Transform host, string title, Action close, TMP_Text status)
        {
            if (!report.Done || report.organization_scoped) return false;
            string FindClientProfile() => LoadScheduleClientRecords().FirstOrDefault(record => record.Account != null &&
                record.Account.UserId == report.client_id && record.Account.Backend == BackendClient.BaseUrl)?.Id;
            return ShowReportRecipientReview(LiveReportDocument(report), new SelectedReportRequest
            {
                live_report_id = report.id,
                live_revision = report.report_revision,
            }, () => true, host, title, close, status, FindClientProfile);
        }

        private void SaveLiveReview(SessionRecoveryEntry entry)
        {
            if (entry == null) return;
            try { SessionManager.Instance?.SaveLiveReview(entry); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is InvalidDataException)
            { Debug.LogWarning("[Reports] Could not save the live tray: " + error.GetType().Name); }
        }

        private SessionData FindLiveReview(LiveReport report)
        {
            var manager = SessionManager.Instance;
            if (manager == null) return null;
            bool scheduled = !string.IsNullOrEmpty(report.appointment_id);
            string sessionId = scheduled ? report.appointment_id : report.hosted_session_id;
            if (!Guid.TryParse(sessionId, out _)) return null;
            try
            {
                var snapshot = manager.LoadLiveReview(sessionId, scheduled);
                if (snapshot != null) return snapshot;
                if (!DateTimeOffset.TryParse(report.ended_at, out var ended)) return null;
                var previous = RecoveryStore()?.FindPreviousHost(sessionId, scheduled);
                return manager.SaveLiveReview(previous, ended);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is InvalidDataException)
            { return null; }
        }

        private void OpenLiveReportReview(LiveReport report)
        {
            var snapshot = FindLiveReview(report);
            if (snapshot == null) { ShowLiveSessionReportEditor(report); return; }

            var backend = BackendClient.Instance;
            int owner = backend.UserId, epoch = LocalAccountStorage.Epoch;
            string section = _activeHomeNav;
            CloseClientDialog();
            SetNewBoardHosting(false);
            _pendingScheduleStartId = null;
            void Exit()
            {
                CloseClientDialog();
                SessionManager.Instance?.PrepareBoard(null, null);
                _currentBoardName = null;
                _activeHomeNav = section;
                ShowMainMenu();
            }
            EnterAuthorizedSandbox(snapshot.SessionName, false, 0, 0, null, null, null, null,
                openBoardReport: () =>
                {
                    if (epoch == LocalAccountStorage.Epoch && backend.UserId == owner && backend.IsLoggedIn)
                        ShowLiveSessionReportEditor(report, Exit);
                    else Exit();
                }, exitBoardReview: Exit, reviewSnapshot: snapshot);
        }

        private void ShowLiveSessionReportEditor(LiveReport report, Action exitReview = null)
        {
            var backend = BackendClient.Instance;
            int owner = backend.UserId, epoch = LocalAccountStorage.Epoch;
            string path = "live-reports/" + report.id + "/";
            string heading = F("Live session report", "在线会话报告");
            var box = exitReview == null ? WorkspaceDialog(heading, 920, 680, fullPage: true) : CreateDockedReportWorkspace(heading);
            var dialog = _clientDialog;
            var title = box.GetComponentInChildren<TMP_Text>();
            if (exitReview != null || !PhoneFullPage)
            {
                WorkspaceLayout.Top(title.transform, 0, 1, 12, 40, 16, 60);
                WorkspaceLayout.Top(box.Find("Close"), 1, 1, 10, 44, -55, 10);
            }
            title.enableWordWrapping = false;
            bool Current() => dialog != null && _clientDialog == dialog && BackendClient.Instance == backend &&
                backend.IsLoggedIn && backend.UserId == owner && LocalAccountStorage.Epoch == epoch;

            var participant = ClientText(box, "", 16, 0, 0, 1, 1, EntryInk);
            WorkspaceLayout.Top(participant.transform, 0, 1, 54, 28, 16, 156);
            var when = ClientText(box, LiveReportTime(report), 14, 0, 0, 1, 1, EntryMuted);
            WorkspaceLayout.Top(when.transform, 0, 1, 83, 22, 16, 16);
            var status = ClientText(box, exitReview == null ? Localization.Get("report.live_tray_unavailable") : "",
                14, 0, 0, 1, 1, EntryMuted);
            WorkspaceLayout.Bottom(status.transform, 0, 1, 62, 31, 16, 16);
            var area = ClientRect(box, "Live report document", 0, 0, 1, 1);
            area.gameObject.AddComponent<Image>().color = HomeCard;
            WorkspaceLayout.Body(area, 0, 1, 111, 98, 10, 10);
            var editor = area.gameObject.AddComponent<RichReportEditor>();
            bool dirty = false, busy = false;
            GameObject overlay = null;
            bool recipientsOpen = false;
            Button snip = null;
            Func<bool> cancelSnip = () => false;
            if (exitReview != null)
                (snip, cancelSnip) = AddReportTraySnip(dialog.GetComponent<ResizableReportDock>(), () => editor,
                    Current, () => !busy && overlay == null && !recipientsOpen, ShowStatus);

            var save = WorkspaceAction(box, "manual.save", null, report.Done);
            var next = WorkspaceAction(box, F("Mark complete", "标记为已完成"), null, true);
            var pdf = WorkspaceAction(box, "report.export", null);
            var sendReport = WorkspaceAction(box, "report.send", null);
            var assign = WorkspaceAction(box, F("Choose client", "选择来访者"), null);
            save.onClick.AddListener(() => SaveDocument(false));
            next.onClick.AddListener(() => SaveDocument(true));
            pdf.onClick.AddListener(ReviewPdf);
            sendReport.onClick.AddListener(OpenRecipients);
            assign.onClick.AddListener(ChooseClient);
            WorkspaceLayout.Top(assign.transform, 1, 1, 53, 36, -144, 14);
            WorkspaceLayout.Bottom(save.transform, 0, .5f, 12, 44, 14, 4);
            WorkspaceLayout.Bottom(next.transform, .5f, 1, 12, 44, 4, 14);
            WorkspaceLayout.Track(box, _ => LayoutActions());

            void LayoutActions()
            {
                if (report.Done)
                {
                    LayoutReportWriterActions((RectTransform)box, pdf, sendReport, save, !report.organization_scoped);
                    WorkspaceLayout.Body(area, 0, 1, 50, 8, 8, 8);
                }
            }

            void RenderActions()
            {
                participant.text = report.client_id > 0 ? report.client_name : F("Client to be assigned", "待关联来访者");
                WorkspaceLayout.Top(participant.transform, 0, 1, 54, 28, 16, report.can_assign ? 156 : 16);
                assign.gameObject.SetActive(report.can_assign);
                title.gameObject.SetActive(!report.Done);
                participant.gameObject.SetActive(!report.Done);
                when.gameObject.SetActive(!report.Done);
                status.gameObject.SetActive(!report.Done);
                var saveLabel = save.GetComponentInChildren<TMP_Text>();
                saveLabel.text = report.Done ? Localization.Get("manual.save") : F("Save draft", "保存草稿");
                saveLabel.fontStyle = report.Done ? FontStyles.Bold : FontStyles.Normal;
                saveLabel.color = report.Done ? Color.white : EntryInk;
                save.GetComponent<Image>().color = report.Done ? WorkspaceAccent : HomeIsLight ? WorkspaceCard : HomeChromeButton;
                next.gameObject.SetActive(!report.Done);
                pdf.gameObject.SetActive(report.Done);
                sendReport.gameObject.SetActive(report.Done && !report.organization_scoped);
                save.interactable = next.interactable = !busy && !recipientsOpen;
                pdf.interactable = sendReport.interactable = !busy && !dirty && !recipientsOpen && overlay == null;
                assign.interactable = !busy;
                if (snip != null) snip.interactable = !busy && overlay == null && !recipientsOpen;
                LayoutActions();
            }

            void ShowStatus(string message)
            {
                status.text = message;
                if (report.Done) editor.SetStatus(message);
            }

            void Submit(LiveReportAction action, Action accepted)
            {
                cancelSnip();
                action.revision = report.report_revision;
                busy = true;
                RenderActions();
                editor.Suspend(true);
                ShowStatus(F("Saving…", "正在保存…"));
                var ticket = BeginUiOperation(status.text, 20f, () => Failed(F("The request timed out. Try again.", "请求超时，请重试。")));
                backend.Schedules(path, action, json =>
                {
                    if (!CompleteUiOperation(ticket) || !Current()) return;
                    var updated = JsonUtility.FromJson<LiveReport>(json);
                    if (updated?.id != report.id)
                    {
                        Failed(F("The server did not confirm the update.", "服务器未确认更新。"));
                        return;
                    }
                    report = updated;
                    busy = false;
                    accepted();
                    editor.Suspend(overlay != null);
                    RenderActions();
                }, message => { if (CompleteUiOperation(ticket)) Failed(message); });

                void Failed(string message)
                {
                    if (!Current()) return;
                    busy = false;
                    editor.Suspend(overlay != null);
                    ShowStatus(message);
                    RenderActions();
                    if (overlay != null && overlay.transform.Find("Feedback") is Transform feedback)
                        feedback.GetComponent<TMP_Text>().text = message;
                }
            }

            void SaveDocument(bool complete)
            {
                if (!Current() || busy || overlay != null) return;
                if (complete && report.client_id == 0)
                {
                    ShowStatus(F("Choose a client before completing the report.", "请先选择来访者，再完成报告。"));
                    return;
                }
                editor.Snapshot(value =>
                {
                    if (!Current() || busy) return;
                    if ((complete || report.Done) && (!value.hasContent || string.IsNullOrWhiteSpace(value.text)))
                    {
                        ShowStatus(Localization.Get("manual.empty"));
                        return;
                    }
                    Submit(new LiveReportAction {
                        action = complete ? "complete" : "save",
                        text = value.hasContent ? value.text : "",
                        rich_html = value.hasContent ? value.html : "",
                    }, () =>
                    {
                        dirty = false;
                        ShowStatus(report.Done ? F("Report saved.", "报告已保存。") : F("Draft saved.", "草稿已保存。"));
                        if (complete) RefreshTherapistReportBadge();
                    });
                });
            }

            Transform ShowOverlay(string heading, bool showCancel = true)
            {
                cancelSnip();
                var view = ClientRect(box, "Live report confirmation", 0, 0, 1, 1);
                overlay = view.gameObject;
                overlay.AddComponent<Image>().color = WorkspaceCard;
                overlay.AddComponent<KeyboardFocusScope>().Configure(true, CloseOverlay);
                var text = ClientText(view, heading, 21, 0, 0, 1, 1, EntryInk);
                text.fontStyle = FontStyles.Bold;
                WorkspaceLayout.Top(text.transform, 0, 1, 15, 42, 16, 16);
                if (showCancel)
                {
                    var cancel = WorkspaceAction(view, "dialog.cancel", CloseOverlay);
                    WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 14, 44, 16, 4);
                }
                editor.Suspend(true);
                RenderActions();
                return view;
            }

            void CloseOverlay()
            {
                if (busy || overlay == null) return;
                RemoveReportOverlay(overlay);
                overlay = null;
                editor.Suspend(false);
                RenderActions();
            }

            void OpenRecipients()
            {
                if (!Current() || !sendReport.interactable) return;
                cancelSnip();
                if (!ShowLiveReportRecipients(report, box, Localization.Get("report.send"), () =>
                {
                    recipientsOpen = false;
                    editor.Suspend(false);
                    RenderActions();
                }, status)) return;
                recipientsOpen = true;
                editor.Suspend(true);
                RenderActions();
            }

            void ReviewPdf()
            {
                if (!Current() || !pdf.interactable) return;
                var document = LiveReportDocument(report);
                int revision = report.report_revision;
                bool ExportCurrent() => Current() && report.report_revision == revision && !dirty;
                var view = ShowOverlay(Localization.Get("reports.review_title"), showCancel: false);
                BuildPrivatePdfReview(view, document, () => ExportCurrent() && overlay == view.gameObject, CloseOverlay,
                    (text, includeAI, includePrivate) =>
                    {
                        if (!ExportCurrent()) return;
                        backend.Schedules(path, null, json =>
                        {
                            if (!ExportCurrent()) return;
                            var saved = JsonUtility.FromJson<LiveReport>(json);
                            if (saved?.id != report.id || saved.report_revision != revision)
                            {
                                ShowStatus(Localization.Get("reports.edit_stale"));
                                return;
                            }
                            ExportReviewedReportPdf(document, null, pdf, (TextMeshProUGUI)status, text,
                                RichReportDocument.ExportHtml(document, includePrivate), ExportCurrent, ShowStatus);
                        }, error => { if (ExportCurrent()) ShowStatus(error); });
                    });
            }

            void ChooseClient()
            {
                if (!Current() || busy || overlay != null || !report.can_assign) return;
                var view = ShowOverlay(F("Choose client", "选择来访者"));
                var search = ClientInput(view, "", F("Search linked clients", "搜索已关联来访者"), 0, 0, 1, 1, 100);
                var find = WorkspaceAction(view, F("Search", "搜索"), null);
                WorkspaceLayout.Top(search.transform, 0, 1, 58, 42, 16, 100);
                WorkspaceLayout.Top(find.transform, 1, 1, 58, 42, -92, 16);
                var feedback = ClientText(view, "", 14, 0, 0, 1, 1, EntryMuted);
                feedback.name = "Feedback";
                WorkspaceLayout.Top(feedback.transform, 0, 1, 102, 32, 16, 16);
                var list = ClientScroll(view, "Linked clients", 0, 0, 1, 1);
                WorkspaceLayout.Body(list.parent, 0, 1, 140, 66, 16, 16);
                int request = 0;
                find.onClick.AddListener(LoadClients);
                search.onSubmit.AddListener(_ => LoadClients());
                LoadClients();

                void LoadClients()
                {
                    if (!Current() || busy) return;
                    int attempt = ++request;
                    ClearClientChildren(list);
                    feedback.text = F("Loading clients…", "正在加载来访者…");
                    bool Relevant() => Current() && view != null && overlay == view.gameObject && attempt == request;
                    backend.Schedules(path + "clients/?q=" + Uri.EscapeDataString(search.text.Trim()), null, json =>
                    {
                        if (!Relevant()) return;
                        var clients = JsonUtility.FromJson<LinkedReportClients>(json)?.items ?? Array.Empty<LinkedReportClient>();
                        feedback.text = clients.Length == 0 ? F("No linked clients found.", "未找到已关联的来访者。") : "";
                        foreach (var client in clients)
                        {
                            var row = ClientRow(list, "Client", 58);
                            var label = string.IsNullOrWhiteSpace(client.name) ? client.email : client.name + "\n" + client.email;
                            ClientButton(row, label, .01f, .05f, .98f, .90f, () =>
                            {
                                if (busy) return;
                                Submit(new LiveReportAction { action = "assign", client_id = client.id }, () =>
                                {
                                    CloseOverlay();
                                    ShowStatus(F("Client linked.", "已关联来访者。"));
                                    RefreshTherapistReportsIfVisible();
                                });
                            });
                        }
                    }, message => { if (Relevant()) feedback.text = message; });
                }
            }

            void GuardClose(Action leave)
            {
                cancelSnip();
                if (busy || recipientsOpen) return;
                if (overlay != null) { CloseOverlay(); return; }
                if (!dirty) { leave(); return; }
                var view = ShowOverlay(F("Discard unsaved changes?", "丢弃未保存的更改？"));
                var discard = WorkspaceAction(view, F("Discard", "丢弃"), leave);
                WorkspaceLayout.Bottom(discard.transform, .5f, 1, 14, 44, 4, 16);
            }

            void RequestClose() => GuardClose(exitReview ?? CloseClientDialog);

            var close = box.Find("Close").GetComponent<Button>();
            close.onClick.RemoveAllListeners();
            close.onClick.AddListener(RequestClose);
            dialog.GetComponent<KeyboardFocusScope>().Configure(true, RequestClose);
            if (exitReview != null) _requestTestReportNavigation = GuardClose;
            editor.Initialize(area, new RichReportEditor.Document
            {
                html = !string.IsNullOrEmpty(report.rich_html) ? report.rich_html :
                    RichReportDocument.PublicHtml(string.IsNullOrEmpty(report.text) ? null : new AnalysisReport { ResultText = report.text }),
                text = report.text,
                light = HomeIsLight,
                language = Localization.LanguageCode,
                templateHeadings = RichReportDocument.LocalizedTemplateHeadings(),
            }, Current, () => { dirty = true; RenderActions(); }, null, ShowStatus);
            RenderActions();
        }

        private static string LiveReportTime(LiveReport report)
        {
            if (!DateTimeOffset.TryParse(report.started_at ?? report.ended_at, out var time)) return "";
            string date = time.ToLocalTime().ToString("g", Localization.Culture);
            return report.duration_minutes > 0 ? date + " · " +
                string.Format(FriendsClient.Text("{0} min", "{0} 分钟"), report.duration_minutes) : date;
        }

        private void RefreshTherapistReportsIfVisible()
        {
            if (IsHomeMenuActive && _activeHomeNav == "reports") RefreshTherapistReportsPage();
        }
    }
}
