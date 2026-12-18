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
        [Serializable] private class ReportRecipient { public string name, email, digest; public bool client_self; }
        [Serializable] private sealed class ProfileReportRecipients : ReportRecipient
        {
            public bool supports_rich_reports, supports_recipient_selection, supports_live_report_delivery;
            public string review_digest;
            public ReportRecipient[] recipients;
        }

        [Serializable] private class ProfileReportDelivery { public string id, status, email; }
        [Serializable] private sealed class ReportDeliveryResult : ProfileReportDelivery
        {
            public ProfileReportDelivery[] deliveries;
        }

        [Serializable] private class ProfileReportRequest
        {
            public string client_id, local_id, table_name, source, text, rich_html, recipient_digest, schedule_id;
        }

        [Serializable] private sealed class SelectedReportRequest : ProfileReportRequest
        {
            public bool standalone, profile_optional;
            public string review_digest, live_report_id;
            public int live_revision, schedule_revision = -1;
            public string[] recipient_digests, additional_emails;
        }

        private sealed class ReportDeliveryChoice
        {
            public ReportRecipient Recipient;
            public Toggle Toggle;
            public TMP_Text Detail;
        }

        private Toggle ReportRecipientCheckbox(RectTransform row, bool selected)
        {
            if (row.GetComponent<Image>() == null) row.gameObject.AddComponent<Image>().color = Color.clear;
            var square = ClientRect(row, "Checkbox", 0, .5f, 0, 0);
            square.anchoredPosition = new Vector2(19, 0);
            square.sizeDelta = new Vector2(20, 20);
            var background = square.gameObject.AddComponent<Image>();
            ApplyHomeRoundedCorners(background, 4);
            var border = square.gameObject.AddComponent<Outline>();
            border.effectColor = HomeMuted;
            border.effectDistance = new Vector2(1, -1);
            SearchIcon(square, RecordSearchGlyph.Kind.Check, Color.white);
            var toggle = row.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = background;
            toggle.graphic = square.GetComponentInChildren<RecordSearchGlyph>();
            toggle.toggleTransition = Toggle.ToggleTransition.None;
            toggle.SetIsOnWithoutNotify(selected);
            background.color = selected ? HomePrimary : HomeChromeButton;
            toggle.onValueChanged.AddListener(value => background.color = value ? HomePrimary : HomeChromeButton);
            return toggle;
        }

        private void SendSavedReportToClient(string board, AnalysisReport report, Button open,
            TMP_Text status, RichReportEditor editor)
        {
            if (report == null || !BackendClient.Instance.IsTherapistAccount || !SessionManager.CanEditReport(report)) return;
            var manager = SessionManager.Instance;
            var session = manager.LoadSessionData(board);
            if (session == null) return;
            if (!string.IsNullOrEmpty(session.OrganizationId))
            {
                SendSavedReportToClientLegacy(board, report, open, status);
                return;
            }
            var dialog = _clientDialog;
            var host = dialog != null ? dialog.transform.Find("Card") : null;
            if (!TryShowReportRecipientReview(board, session, report, host, Localization.Get("report.send"), RestoreEditor, status)) return;
            editor?.Suspend(true);
            open.interactable = false;

            void RestoreEditor()
            {
                if (open != null) open.interactable = true;
                editor?.Suspend(false);
            }
        }

        private bool TryShowReportRecipientReview(string board, SessionData session, AnalysisReport report,
            Transform host, string title, Action onClose, TMP_Text status)
        {
            var dialog = _clientDialog;
            var manager = SessionManager.Instance;
            if (dialog == null || host == null || session == null || !string.IsNullOrEmpty(session.OrganizationId) ||
                !BackendClient.Instance.IsTherapistAccount || !SessionManager.CanEditReport(report) ||
                string.IsNullOrWhiteSpace(report.ReportId)) return false;

            string fingerprint = ReportSharingText.Fingerprint(report);
            bool SavedCurrent()
            {
                var currentSession = manager.LoadSessionData(board);
                var saved = currentSession?.Reports?.Find(item => item != null && item.ReportId == report.ReportId);
                return saved != null && SessionManager.CanEditReport(saved) && ReportSharingText.Fingerprint(saved) == fingerprint &&
                    currentSession.ClientId == session.ClientId && currentSession.ScheduledReviewId == session.ScheduledReviewId &&
                    currentSession.OrganizationId == session.OrganizationId;
            }
            string tableName = board;
            if (!string.IsNullOrEmpty(session.ScheduledReviewId))
            {
                string name = LoadScheduleClientRecords().FirstOrDefault(item => item.Id == session.ClientId)?.Name;
                tableName = string.IsNullOrWhiteSpace(name) ? F("Sandtray session report", "沙盘会话报告") :
                    name + F(" · Test report", " · 测试报告");
            }
            return ShowReportRecipientReview(report, new SelectedReportRequest
            {
                client_id = session.ClientId, schedule_id = session.ScheduledReviewId, table_name = tableName,
                schedule_revision = _testReportBoards.TryGetValue(board, out var task) ? task.report_revision : -1,
            }, SavedCurrent, host, title, onClose, status);
        }

        private bool ShowReportRecipientReview(AnalysisReport report, SelectedReportRequest delivery, Func<bool> savedCurrent,
            Transform host, string title, Action onClose, TMP_Text status, Func<string> findClientProfile = null)
        {
            var dialog = _clientDialog;
            if (dialog == null || host == null || !BackendClient.Instance.IsTherapistAccount) return false;
            if (!ReportSharingText.TryPublication(report, out var text, out _))
                text = ReportSharingText.PdfDraft(report, includeAI: report.Source == "ai", includePrivate: false);
            bool hasContent = !string.IsNullOrWhiteSpace(text);
            string recipientClientId = delivery.client_id;
            bool live = !string.IsNullOrEmpty(delivery.live_report_id);
            bool hasSession = live || !string.IsNullOrEmpty(delivery.schedule_id);
            bool standalone = !hasSession && string.IsNullOrEmpty(delivery.client_id);
            delivery.local_id = report.ReportId;
            delivery.source = report.Source == "ai" ? "ai" : "manual";
            delivery.text = text;
            delivery.rich_html = RichReportDocument.ExportHtml(report);
            delivery.profile_optional = true;

            var overlay = ClientRect(host, "ReportRecipientReview", 0, 0, 1, 1);
            StylePopupSurface(overlay.gameObject.AddComponent<Image>());
            var reviewTitle = title == null ? null : ClientText(overlay, title, 20, .035f, .90f, .93f, .08f, HomeText);
            var preview = ClientRect(overlay, "ReportToSend", .035f, .045f, .441f, .84f);
            var sidebar = ClientRect(overlay, "Recipients", .501f, .045f, .464f, .84f);
            var heading = ClientText(sidebar, Localization.Get("report.recipients"), 16, 0, .92f, 1, .08f, HomeText);
            heading.fontStyle = FontStyles.Bold;
            var list = ClientScroll(sidebar, "RecipientList", 0, .35f, 1, .56f);
            var message = ClientText(sidebar, Localization.Get(standalone ? "report.local_send_notice" : "report.loading_recipients"),
                12, 0, .115f, 1, .12f, HomeMuted);
            string html = delivery.rich_html;
            int author = BackendClient.Instance.UserId, epoch = LocalAccountStorage.Epoch;
            bool Current() => overlay != null && overlay.gameObject.activeInHierarchy && _clientDialog == dialog &&
                BackendClient.Instance.IsLoggedIn && BackendClient.Instance.UserId == author && LocalAccountStorage.Epoch == epoch;

            var reviewedDocument = preview.gameObject.AddComponent<RichReportEditor>();
            reviewedDocument.Initialize(preview, new RichReportEditor.Document
            {
                html = html ?? RichReportDocument.PublicHtml(new AnalysisReport { ResultText = text }),
                readOnly = true, light = true, zoom = 100, language = Localization.LanguageCode,
            }, Current, null, null, failure => { if (Current()) message.text = failure; });

            var choices = new List<ReportDeliveryChoice>();
            ProfileReportRecipients profile = null;
            bool manualOnly = standalone;
            bool busy = false, submitted = false;
            RectTransform addDialog = null;
            void Close()
            {
                if (overlay == null) return;
                RemoveReportOverlay(overlay.gameObject);
                onClose();
            }

            if (title != null) overlay.gameObject.AddComponent<KeyboardFocusScope>().Configure(true, Close);
            var cancel = ClientButton(sidebar, title == null ? "report.close_view" : "dialog.cancel", 0, 0, .48f, .10f, Close);
            Button send = null, add = null;
            void RefreshSelection()
            {
                bool available = !busy && !submitted && addDialog == null;
                foreach (var choice in choices) choice.Toggle.interactable = available;
                send.interactable = hasContent && available && (manualOnly || profile != null) && choices.Any(choice => choice.Toggle.isOn);
                add.interactable = available && (profile == null || profile.supports_recipient_selection);
            }

            void AddChoice(ReportRecipient recipient)
            {
                if (string.IsNullOrWhiteSpace(recipient?.email) ||
                    choices.Any(choice => string.Equals(choice.Recipient.email, recipient.email, StringComparison.OrdinalIgnoreCase))) return;
                var row = (RectTransform)ClientRow(list, "Recipient", 64);
                var toggle = ReportRecipientCheckbox(row, true);
                var label = ClientText(row, recipient.email, 13, 0, .37f, 1, .59f, HomeText);
                label.rectTransform.offsetMin = new Vector2(38, 0);
                label.rectTransform.offsetMax = new Vector2(-8, 0);
                label.overflowMode = TextOverflowModes.Overflow;
                label.enableWordWrapping = true;
                string description = Localization.Get(string.IsNullOrEmpty(recipient.digest) ? "report.added_email" :
                    recipient.client_self ? "report.client_recipient" : "report.profile_recipient");
                if (!string.IsNullOrWhiteSpace(recipient.name) &&
                    !string.Equals(recipient.name, recipient.email, StringComparison.OrdinalIgnoreCase))
                    description = recipient.name + " · " + description;
                var detail = ClientText(row, description, 11, 0, .055f, 1, .32f, HomeMuted);
                detail.rectTransform.offsetMin = new Vector2(38, 0);
                detail.rectTransform.offsetMax = new Vector2(-8, 0);
                float width = Mathf.Max(70, ((RectTransform)list.parent).rect.width - 72);
                row.GetComponent<LayoutElement>().preferredHeight = Mathf.Max(64, label.GetPreferredValues(recipient.email, width, 0).y / .59f + 15);
                choices.Add(new ReportDeliveryChoice { Recipient = recipient, Toggle = toggle, Detail = detail });
                toggle.onValueChanged.AddListener(_ => RefreshSelection());
            }

            void OpenAddRecipient()
            {
                if (!Current() || !add.interactable) return;
                addDialog = ClientRect(overlay, "AddReportRecipientDialog", 0, 0, 1, 1);
                addDialog.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .60f);
                reviewedDocument.Suspend(true);
                RefreshSelection();
                void CloseAdd()
                {
                    if (addDialog == null) return;
                    RemoveReportOverlay(addDialog.gameObject);
                    addDialog = null;
                    reviewedDocument.Suspend(false);
                    RefreshSelection();
                }

                addDialog.gameObject.AddComponent<KeyboardFocusScope>().Configure(true, CloseAdd);
                var card = ClientRect(addDialog, "EmailCard", .10f, .32f, .80f, .36f);
                var cardImage = card.gameObject.AddComponent<Image>();
                cardImage.color = HomeCard;
                ApplyHomeRoundedCorners(cardImage, 12);
                ClientText(card, Localization.Get("report.add_recipient"), 18, .06f, .80f, .88f, .14f, HomeText);
                var email = ClientInput(card, "", Localization.Get("report.recipient_email"), .06f, .53f, .88f, .20f, 320);
                email.contentType = TMP_InputField.ContentType.EmailAddress;
                StyleReportInput(email);
                var feedback = ClientText(card, "", 12, .06f, .31f, .88f, .16f, HomeMuted);
                ClientButton(card, "dialog.cancel", .06f, .08f, .42f, .18f, CloseAdd);
                ClientButton(card, "report.add_recipient", .52f, .08f, .42f, .18f, () =>
                {
                    if (!Current()) return;
                    var address = email.text.Trim();
                    if (!ClientReportReceiver.ValidEmail(address))
                    {
                        feedback.text = Localization.Get("clients.invalid_receiver_email");
                        return;
                    }
                    var match = choices.Find(choice => string.Equals(choice.Recipient.email, address, StringComparison.OrdinalIgnoreCase));
                    if (match != null) match.Toggle.isOn = true;
                    else if (choices.Count(choice => string.IsNullOrEmpty(choice.Recipient.digest)) < 20)
                        AddChoice(new ReportRecipient { email = address });
                    else
                    {
                        feedback.text = Localization.Get("report.recipient_limit");
                        return;
                    }
                    CloseAdd();
                }, true);
            }

            add = ClientButton(sidebar, "report.add_recipient", 0, .255f, 1, .075f, OpenAddRecipient);
            send = ClientButton(sidebar, "report.send", .52f, 0, .48f, .10f, () =>
            {
                if (!Current() || !send.interactable) return;
                var selected = choices.Where(choice => choice.Toggle.isOn).Select(choice => choice.Recipient).ToArray();
                if (!savedCurrent())
                {
                    message.text = F("The report changed. Reopen it before sending.", "报告已更改，请重新打开后发送。");
                    return;
                }

                delivery.standalone = manualOnly && !hasSession;
                delivery.client_id = manualOnly ? null : recipientClientId;
                delivery.review_digest = profile?.review_digest;
                delivery.recipient_digests = selected.Where(recipient => !string.IsNullOrEmpty(recipient.digest)).Select(recipient => recipient.digest).ToArray();
                delivery.additional_emails = selected.Where(recipient => string.IsNullOrEmpty(recipient.digest)).Select(recipient => recipient.email).ToArray();
                delivery.recipient_digest = profile?.digest;
                ProfileReportRequest request = delivery;
                if (profile != null && !profile.supports_recipient_selection)
                {
                    request = new ProfileReportRequest
                    {
                        client_id = recipientClientId, local_id = delivery.local_id, table_name = delivery.table_name,
                        source = delivery.source, text = text, rich_html = html, schedule_id = delivery.schedule_id,
                        recipient_digest = delivery.recipient_digest
                    };
                }
                busy = true;
                RefreshSelection();
                message.text = F("Queuing report…", "正在加入报告发送队列…");
                FriendsClient.Instance.Request<ReportDeliveryResult>("reports/deliver/", request, result =>
                {
                    if (!Current()) return;
                    busy = false;
                    submitted = true;
                    RefreshSelection();
                    cancel.GetComponentInChildren<TMP_Text>().text = F("Done", "完成");
                    var jobs = result.deliveries ?? new ProfileReportDelivery[] { result };
                    foreach (var job in jobs) ShowDelivery(job);
                    message.text = Localization.Get("report.delivery_status");
                    if (status != null) status.text = message.text;
                    StartCoroutine(Poll(jobs));
                }, failure =>
                {
                    if (!Current()) return;
                    busy = false;
                    message.text = failure;
                    RefreshSelection();
                });
            }, true);
            StyleWorkspaceAction(cancel);
            StyleWorkspaceAction(add);
            StyleWorkspaceAction(send, true);
            RefreshSelection();
            WorkspaceLayout.Track(overlay, size =>
                {
                    bool compact = reviewTitle == null || Application.isMobilePlatform
                        ? WorkspaceLayout.Compact(size) : size.x < 440;
                    float top = reviewTitle == null ? 0 : 56;
                    float margin = reviewTitle == null ? 0 : 14;
                    if (reviewTitle != null) WorkspaceLayout.Top(reviewTitle.transform, 0, 1, 8, 40, margin, margin);
                    float previewHeight = Mathf.Min((size.y - top) * .44f, Mathf.Max(0, size.y - top - 224));
                    if (compact)
                        WorkspaceLayout.Top(preview, 0, 1, top, previewHeight, margin, margin);
                    else
                        WorkspaceLayout.Body(preview, 0, .47f, top, margin, margin, 8);
                    WorkspaceLayout.Body(sidebar, compact ? 0 : .47f, 1, top + (compact ? previewHeight + 10 : 0),
                        margin, compact ? margin : 8, margin);
                    WorkspaceLayout.Top(heading.transform, 0, 1, 0, 25);
                    WorkspaceLayout.Body(list.parent, 0, 1, 29, 125);
                    WorkspaceLayout.Bottom(add.transform, 0, 1, 82, 38);
                    WorkspaceLayout.Bottom(message.transform, 0, 1, 42, 38);
                    WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 0, 40, insetRight: 5);
                    WorkspaceLayout.Bottom(send.transform, .5f, 1, 0, 40, insetLeft: 5);
                });

            void ShowDelivery(ProfileReportDelivery job)
            {
                var choice = choices.Find(row => string.Equals(row.Recipient.email, job.email, StringComparison.OrdinalIgnoreCase));
                if (choice == null) return;
                string delivery = job.status == "sent" ? F("Sent", "已发送") :
                    job.status == "pending" || job.status == "sending" ? F("Queued", "已排队") :
                    job.status == "cancelled" ? F("Cancelled · receiver settings changed", "已取消 · 接收人设置已更改") :
                    F("Delivery unconfirmed", "尚未确认送达");
                choice.Detail.text = delivery;
            }

            IEnumerator Poll(ProfileReportDelivery[] jobs)
            {
                double until = Time.realtimeSinceStartupAsDouble + 45;
                var pending = jobs.Where(job => job.status == "pending" || job.status == "sending").ToList();
                while (Current() && pending.Count > 0 && Time.realtimeSinceStartupAsDouble < until)
                {
                    yield return new WaitForSecondsRealtime(8);
                    foreach (var job in pending.ToArray())
                    {
                        if (!Current() || Time.realtimeSinceStartupAsDouble >= until) yield break;
                        bool done = false;
                        FriendsClient.Instance.Request<ProfileReportDelivery>("reports/deliver/" + job.id + "/", null, result =>
                        {
                            done = true;
                            if (!Current()) return;
                            ShowDelivery(result);
                            if (result.status != "pending" && result.status != "sending") pending.Remove(job);
                        }, _ => done = true);
                        double deadline = Time.realtimeSinceStartupAsDouble + 5;
                        while (Current() && !done && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                    }
                }
            }

            if (!standalone) StartCoroutine(LoadRecipients());
            void UseManualRecipients()
            {
                manualOnly = true;
                message.text = Localization.Get("report.local_send_notice");
                RefreshSelection();
            }
            IEnumerator LoadRecipients()
            {
                if (!string.IsNullOrEmpty(recipientClientId) || findClientProfile != null)
                {
                    var sync = PersonalClientSyncClient.Instance;
                    sync.Refresh();
                    double start = Time.realtimeSinceStartupAsDouble;
                    while (Current() && sync.Busy && Time.realtimeSinceStartupAsDouble - start < 20) yield return null;
                    if (!Current()) yield break;
                    if (sync.Busy)
                    {
                        UseManualRecipients();
                        yield break;
                    }
                    if (findClientProfile != null) recipientClientId = findClientProfile();
                }

                string path = "reports/deliver/?profile_optional=true&client_id=" + Uri.EscapeDataString(recipientClientId ?? "");
                if (live) path += "&live_report_id=" + Uri.EscapeDataString(delivery.live_report_id);
                FriendsClient.Instance.Request<ProfileReportRecipients>(path, null, value =>
                {
                    if (!Current()) return;
                    if ((html != null && !value.supports_rich_reports) || (live && !value.supports_live_report_delivery))
                    {
                        UseManualRecipients();
                        return;
                    }
                    profile = value;
                    Canvas.ForceUpdateCanvases();
                    foreach (var recipient in value.recipients ?? new ReportRecipient[] { value }) AddChoice(recipient);
                    message.text = Localization.Get(choices.Count == 0 ? "report.local_send_notice" :
                        value.supports_recipient_selection ? "report.selection_notice" : "report.older_recipient_notice");
                    RefreshSelection();
                }, failure => { if (Current()) UseManualRecipients(); });
            }
            return true;
        }
    }
}
