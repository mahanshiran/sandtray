using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Sandplay.Data;
using Sandplay.UI;
namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private void StyleReportInput(TMP_InputField input)
        {
            input.GetComponent<Image>().color = HomeIsLight ? new Color(.965f,.972f,.97f) : new Color(.045f,.09f,.11f);
            input.textComponent.color = HomeText;
            if (input.placeholder is TMP_Text hint)
            {
                hint.color = HomeMuted;
                hint.alignment = TextAlignmentOptions.TopLeft;
                hint.fontSize = 14;
            }
            input.customCaretColor = true;
            input.caretColor = HomePrimary;
            input.selectionColor = new Color(HomePrimary.r,HomePrimary.g,HomePrimary.b,.30f);
            var outline = input.GetComponent<Outline>() ?? input.gameObject.AddComponent<Outline>();
            outline.effectColor = HomeCardBorder;
            outline.effectDistance = new Vector2(1,-1);
        }
        private void StyleReportActions(Transform root)
        {
            foreach (var button in root.GetComponentsInChildren<Button>(true))
            {
                var image = button.GetComponent<Image>();
                if (image == null) continue;
                bool primary = button.name == "manual.save";
                Sandplay.UI.SandtrayActionButton.Style(button, HomeIsLight, primary);
            }
        }

        internal static string StructuredReportText(ReportSections sections)
        {
            var text=new StringBuilder();
            void Add(string heading,string value) { if(string.IsNullOrWhiteSpace(value))return; if(text.Length>0)text.Append("\n\n");text.Append(Localization.Get(heading)).Append("\n").Append(value.Trim()); }
            Add("report.observations",sections.Observations); Add("report.client_voice",sections.ClientPerspective);
            Add("report.next_steps",sections.NextSteps);
            Add("report.ai_reflection",sections.AIReflection);
            return text.ToString();
        }
        internal static List<AnalysisReport> ManualReportHistory(SessionData data) =>
            (data?.Reports ?? new List<AnalysisReport>())
                .Where(report => report != null && !report.Archived && report.Source != "ai")
                .OrderByDescending(report => DateTimeOffset.TryParse(report.CreatedAt,out var created)
                    ? created : DateTimeOffset.MinValue).ToList();
        private void OpenReportWorkspace(string board) => OpenReportWorkspaceRecord(board, true);

        private float _testReportDockFraction=Sandplay.UI.ResizableReportDock.DefaultReportFraction;
        private Action<Action> _requestTestReportNavigation;
        private Action _exitBoardReportReview;

        private AnalysisReport FindBoardReport(string board, string id) => string.IsNullOrWhiteSpace(id) ? null :
            SessionManager.Instance?.LoadSessionData(board)?.Reports?.Find(report => report != null && !report.Archived && report.ReportId == id);

        private static void MoveUnassignedReportDraft(string board, AnalysisReport newReport)
        {
            try
            {
                var recovered = RichReportDocument.LoadDraft(board, null);
                if (recovered == null) return;
                recovered.ReportId = newReport.ReportId;
                RichReportDocument.WriteDraft(board, newReport.ReportId, recovered, ReportSharingText.Fingerprint(newReport));
                RichReportDocument.DeleteDraft(board, null);
            }
            catch (Exception error) { Debug.LogWarning("[Reports] Could not move the previous draft: " + error.GetType().Name); }
        }

        private void AddBoardReportRow(Transform list, string board, AnalysisReport report, TMP_Text status,
            string label, string subtitle, bool fromReportsPage = false)
        {
            var row = ClientRow(list, "BoardReport", 82);
            AddLocalReportThumbnail(row, report, board);
            var title = ClientText(row, label, 18, 0, 0, 1, 0, EntryInk);
            title.fontStyle = FontStyles.Bold;
            title.enableWordWrapping = false;
            title.richText = false;
            var meta = ClientText(row, subtitle, 14, 0, 0, 1, 0, HomeMuted);
            meta.enableWordWrapping = false;
            meta.richText = false;
            AddCompletedReportActions(row, title, meta, () => ShowBoardReportPreview(board, report, fromReportsPage),
                () => OpenBoardReportForWriting(board, report.ReportId, status, fromReportsPage),
                () => ConfirmBoardReportDeletion(board, report, fromReportsPage),
                !string.IsNullOrWhiteSpace(report.ReportId) && SessionManager.CanEditReport(report));
        }

        private void AddCompletedReportActions(Transform row, TMP_Text title, TMP_Text meta, Action viewReport,
            Action writeReport, Action deleteReport, bool editable = true)
        {
            var view = WorkspaceAction(row, "report.view", viewReport);
            var write = WorkspaceAction(row, F("Write report", "撰写报告"), writeReport, true);
            var delete = WorkspaceAction(row, "reports.delete", deleteReport);
            delete.GetComponent<Image>().color = WorkspaceDanger;
            delete.GetComponentInChildren<TMP_Text>().color = Color.white;
            write.interactable = delete.interactable = editable;
            LayoutReportRowActions(row, title, meta, null, view, write, delete);
        }

        private void LayoutReportRowActions(Transform row, TMP_Text title, TMP_Text meta,
            Action<bool> updateSubtitle, params Button[] actions)
        {
            const float inset = 10, gap = 6;
            float actionScale = IsPhoneHomeLayout() ? .8f : 1f;
            float height = 30 * actionScale;
            float verticalHitInset = (44 - height) * .5f;
            var widths = new float[actions.Length];
            for (int i = 0; i < actions.Length; i++)
            {
                var label = actions[i].GetComponentInChildren<TMP_Text>(true);
                label.fontSize = label.fontSizeMax = 16 * actionScale * WorkspaceTouchScale(label.transform);
                widths[i] = Mathf.Max(44, Mathf.Ceil(label.GetPreferredValues(label.text).x + 16 * actionScale));
                actions[i].image.raycastPadding = new Vector4(0, -verticalHitInset, 0, -verticalHitInset);
            }
            float buttonsWidth = widths.Sum();
            float gaps = gap * (widths.Length - 1);
            WorkspaceLayout.Track(row, size =>
            {
                bool stacked = size.x < 86 + 180 + buttonsWidth + gaps + 2 * inset;
                float textRight = stacked ? inset : buttonsWidth + gaps + 2 * inset;
                row.GetComponent<LayoutElement>().preferredHeight = stacked ? 116 : 82;
                WorkspaceLayout.Top(title.transform, 0, 1, 10, 31, 86, textRight);
                WorkspaceLayout.Top(meta.transform, 0, 1, 42, 26, 86, textRight);
                float scale = Mathf.Clamp01((size.x - 2 * inset - gaps) / buttonsWidth);
                float right = inset;
                for (int i = actions.Length - 1; i >= 0; i--)
                {
                    float width = widths[i] * scale;
                    WorkspaceLayout.Top(actions[i].transform, 1, 1, (stacked ? 91 : 41) - height * .5f, height, -right - width, right);
                    right += width + gap;
                }
                updateSubtitle?.Invoke(stacked);
            });
        }

        private void ReturnToBoardReportList(string board, bool fromReportsPage)
        {
            if (fromReportsPage)
            {
                CloseClientDialog();
                RefreshTherapistReportsPage();
            }
            else OpenBoardReportList(board);
        }

        private void OpenBoardReportForWriting(string board, string id, TMP_Text status, bool fromReportsPage = false)
        {
            if (!SessionManager.CanEditReport(FindBoardReport(board, id)))
            {
                status.text = Localization.Get("report.author_only");
                return;
            }
            int epoch = LocalAccountStorage.Epoch;
            CloseClientDialog();
            SetNewBoardHosting(false);
            _pendingScheduleStartId = null;

            void ReturnToReports()
            {
                if (_enterSandboxRoutine != null)
                {
                    StopCoroutine(_enterSandboxRoutine);
                    _enterSandboxRoutine = null;
                }
                HideBoardLoadingOverlay();
                SessionManager.Instance?.PrepareBoard(null, null);
                _currentBoardName = null;
                CloseClientDialog();
                ShowMainMenu();
                if (epoch == LocalAccountStorage.Epoch && IsHomeMenuActive && !fromReportsPage) OpenBoardReportList(board);
            }

            EnterAuthorizedSandbox(board, false, 0, 0, null, null, null, null, openBoardReport: () =>
            {
                if (epoch == LocalAccountStorage.Epoch && SessionManager.CanEditReport(FindBoardReport(board, id)))
                    OpenReportWorkspaceRecord(board, false, id);
                else ReturnToReports();
            }, exitBoardReview: ReturnToReports);
        }

        private void ShowBoardReportPreview(string board, AnalysisReport report, bool fromReportsPage)
        {
            var session = SessionManager.Instance?.LoadSessionData(board);
            var fresh = string.IsNullOrWhiteSpace(report.ReportId) ? report :
                session?.Reports?.Find(item => item != null && !item.Archived && item.ReportId == report.ReportId);
            if (fresh == null) { ReturnToBoardReportList(board, fromReportsPage); return; }
            ShowSavedReportPreview(fresh, () => ReturnToBoardReportList(board, fromReportsPage),
                (area, close, status) => TryShowReportRecipientReview(board, session, fresh, area, null, close, status));
        }

        private void ShowSavedReportPreview(AnalysisReport report, Action returnToList,
            Func<Transform, Action, TMP_Text, bool> showRecipients)
        {
            var box = WorkspaceDialog(Localization.Get("report.view"), 865, 690, fullPage: true);
            var dialog = _clientDialog;
            int epoch = LocalAccountStorage.Epoch;
            bool Current() => dialog != null && _clientDialog == dialog && epoch == LocalAccountStorage.Epoch;
            void Back() { if (Current()) returnToList(); }
            var close = box.Find("Close").GetComponent<Button>();
            close.onClick.RemoveAllListeners();
            close.onClick.AddListener(Back);
            dialog.GetComponent<KeyboardFocusScope>().Configure(true, Back);
            if (!PhoneFullPage) WorkspaceLayout.Top(box.GetComponentInChildren<TMP_Text>().transform, 0, 1, 12, 45, 18, 64);
            var area = ClientRect(box, "ReportDocument", 0, 0, 1, 1);
            var status = ClientText(box, "", 14, 0, 0, 1, 1, HomeMuted);
            WorkspaceLayout.Bottom(status.transform, 0, 1, 8, 30, 18, 18);
            WorkspaceLayout.Body(area, 0, 1, 65, 12, 12, 12);
            if (showRecipients(area, Back, status))
            {
                status.gameObject.SetActive(false);
                return;
            }
            WorkspaceLayout.Body(area, 0, 1, 65, 44, 12, 12);
            area.gameObject.AddComponent<RichReportEditor>().Initialize(area, new RichReportEditor.Document
            {
                html = RichReportDocument.PublicHtml(report),
                readOnly = true,
                light = HomeIsLight,
                language = Localization.LanguageCode,
                templateHeadings = RichReportDocument.LocalizedTemplateHeadings(),
            }, Current, null, null, error => { if (Current()) status.text = error; });
        }

        private void LayoutReportWriterActions(RectTransform card, Button reviewPdf, Button send, Button save,
            bool showSend)
        {
            var close = card.Find("Close");
            WorkspaceLayout.Top(close, 1, 1, 8, 34, -44, 8);
            float width = card.rect.width;
            float half = Mathf.Max(0, (width - 66f) * .5f);
            float secondary = showSend ? Mathf.Max(0, (half - 6f) * .5f) : half;
            if (reviewPdf != null) WorkspaceLayout.Top(reviewPdf.transform, 0, 0, 8, 34, 8, -8 - secondary);
            if (send != null)
            {
                send.gameObject.SetActive(showSend);
                WorkspaceLayout.Top(send.transform, 0, 0, 8, 34, 14 + secondary, -8 - half);
            }
            if (save != null) WorkspaceLayout.Top(save.transform, 0, 1, 8, 34, 14 + half, 52);
        }

        private void ConfirmBoardReportDeletion(string board, AnalysisReport report, bool fromReportsPage)
        {
            var box = WorkspaceDialog(F("Delete report?", "删除报告？"), 500, 230,
                fullPage: false, centerOnPhone: true);
            var dialog = _clientDialog;
            int epoch = LocalAccountStorage.Epoch;
            bool Current() => dialog != null && _clientDialog == dialog && epoch == LocalAccountStorage.Epoch;
            void Back() { if (Current()) ReturnToBoardReportList(board, fromReportsPage); }
            var close = box.Find("Close").GetComponent<Button>();
            close.onClick.RemoveAllListeners();
            close.onClick.AddListener(Back);
            dialog.GetComponent<KeyboardFocusScope>().Configure(true, Back);
            WorkspaceLayout.Top(box.GetComponentInChildren<TMP_Text>().transform, 0, 1, 12, 45, 18, 64);
            var message = ClientText(box, F("This removes the report from this board. The board stays in your workspace.",
                "此操作会删除该沙盘的报告，沙盘仍保留在工作空间中。"), 16, 0, 0, 1, 1, HomeMuted);
            WorkspaceLayout.Top(message.transform, 0, 1, 67, 57, 18, 18);
            var cancel = WorkspaceAction(box, Localization.Get("dialog.cancel"), Back);
            var delete = WorkspaceAction(box, Localization.Get("reports.delete"), null);
            delete.GetComponent<Image>().color = WorkspaceDanger;
            delete.GetComponentInChildren<TMP_Text>().color = Color.white;
            WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 14, 44, 18, 5);
            WorkspaceLayout.Bottom(delete.transform, .5f, 1, 14, 44, 5, 18);
            delete.onClick.AddListener(() =>
            {
                if (!Current()) return;
                var fresh = FindBoardReport(board, report.ReportId);
                if (!SessionManager.CanEditReport(fresh)) { Back(); return; }
                delete.interactable = false;
                SessionManager.Instance.DeleteAnalysisReportAsync(board, fresh.ReportId, () =>
                {
                    try { RichReportDocument.DeleteDraft(board, fresh.ReportId); }
                    catch (Exception error) { Debug.LogWarning("[Reports] Draft recovery cleanup failed: " + error.GetType().Name); }
                    _localReportWorkCountsKnown = false;
                    Back();
                }, error =>
                {
                    if (!Current()) return;
                    delete.interactable = true;
                    message.text = error;
                });
            });
        }

        private Transform CreateDockedReportWorkspace(string title)
        {
            CloseClientDialog();
            _clientDialog=ClientRect(_safeArea.transform,"DockedReportWorkspace",.5f,0,.5f,1f).gameObject;
            _clientDialog.AddComponent<Image>().color=HomeCard;
            _clientDialog.AddComponent<Sandplay.UI.KeyboardFocusScope>().Configure(false,CloseClientDialog);
            var card=ClientRect(_clientDialog.transform,"Card",0,0,1,1);
            card.gameObject.AddComponent<Image>().color=HomeCard;
            ClientText(card,title,20,.04f,.88f,.75f,.09f,HomeText);
            var close=CreateMenuButton(card,"Close","×",new Vector2(.86f,.89f),new Vector2(.97f,.97f),HomeChromeButton);
            close.onClick.AddListener(CloseClientDialog);
            var dock=_clientDialog.AddComponent<Sandplay.UI.ResizableReportDock>();
            var pane=_clientDialog;
            EnsureGameViewHud();RegisterGameSidePane(pane,"report");
            dock.Resized=value=>_testReportDockFraction=value;
            dock.Closed=()=>{_requestTestReportNavigation=null;ReleaseGameSidePane(pane);};
            dock.LayoutChanged=()=>ResizeGameViewHud(pane,dock.ReportFraction);
            var divider=ClientRect(_clientDialog.transform,"ReportDivider",0,0,0,1);
            divider.pivot=new Vector2(.5f,.5f);divider.sizeDelta=new Vector2(12,0);
            divider.gameObject.AddComponent<Image>().color=HomeCard;
            var line=ClientRect(divider,"Line",.42f,0,.16f,1).gameObject.AddComponent<Image>();
            line.color=HomeCardBorder;line.raycastTarget=false;
            var grip=ClientRect(divider,"Grip",.25f,.47f,.50f,.06f).gameObject.AddComponent<Image>();
            grip.color=HomeMuted;grip.raycastTarget=false;ApplyHomeRoundedCorners(grip,3);
            var drag=divider.gameObject.AddComponent<Sandplay.UI.ReportDockDivider>();
            drag.Dock=dock;drag.Line=line;drag.Idle=HomeCardBorder;drag.Active=HomePrimary;
            var camera=FindAnyObjectByType<Sandplay.Camera.SandboxCamera>()?.GetComponent<UnityEngine.Camera>();
            dock.Initialize((RectTransform)_safeArea.transform,card,camera,_testReportDockFraction,1f);
            return card;
        }

        private (Button Button, Func<bool> Cancel) AddReportTraySnip(ResizableReportDock dock,
            Func<RichReportEditor> activeEditor, Func<bool> current, Func<bool> canSnip, Action<string> showError)
        {
            if (dock.SceneCamera == null) return (null, () => false);
            Button snip = null;
            Image snipIcon=null;
            RectTransform snipSurface=null;
            void SetSnipActive(bool active)
            {
                snipSurface.gameObject.SetActive(active);
                if(snip==null)return;
                var label=snip.GetComponentInChildren<TMP_Text>();
                label.text=Localization.Get(active?"dialog.cancel":"report.snip");
                if(snipIcon!=null)
                {
                    snipIcon.enabled=!active;
                    label.rectTransform.offsetMin=new Vector2(active?0:27,0);
                    label.rectTransform.offsetMax=new Vector2(active?0:-8,0);
                }
            }
            bool CancelSnip()
            {
                if(snipSurface==null||!snipSurface.gameObject.activeSelf)return false;
                SetSnipActive(false);
                return true;
            }
            var tray=ClientRect(dock.transform,"ReportTrayControls",0,0,0,1);
            void FitTrayControls()
            {
                CancelSnip();
                tray.anchorMin=new Vector2(1f-1f/dock.ReportFraction,0);
            }
            dock.LayoutChanged+=FitTrayControls;
            snipSurface=ClientRect(tray,"Snip selection",0,0,1,1);
            snipSurface.gameObject.AddComponent<Image>().color=new Color(0,0,0,.22f);
            var outline=ClientRect(snipSurface,"Selection outline",0,0,0,0);
            outline.pivot=Vector2.zero;
            var tint=outline.gameObject.AddComponent<Image>();
            tint.color=new Color(.25f,.8f,.8f,.15f);tint.raycastTarget=false;
            void AddEdge(string name,float x,float y,float width,float height,Vector2 thickness)
            {
                var edge=ClientRect(outline,name,x,y,width,height);
                edge.sizeDelta=thickness;
                var image=edge.gameObject.AddComponent<Image>();
                image.color=Color.white;image.raycastTarget=false;
            }
            AddEdge("Top",0,1,1,0,new Vector2(0,2));
            AddEdge("Bottom",0,0,1,0,new Vector2(0,2));
            AddEdge("Left",0,0,0,1,new Vector2(2,0));
            AddEdge("Right",1,0,0,1,new Vector2(2,0));
            outline.gameObject.SetActive(false);
            snipSurface.gameObject.AddComponent<Sandplay.UI.ReportTraySnip>().Initialize(
                outline,dock.SceneCamera,jpeg=>
                {
                    CancelSnip();
                    if(!current()||!canSnip()||!(activeEditor()?.CanInsertTraySnip??false))return;
                    if(jpeg==null||jpeg.Length==0)
                    {
                        showError(Localization.Get("report.snip_failed"));
                        return;
                    }
                    activeEditor().InsertTraySnip(jpeg,Localization.Get("report.snip_alt"));
                });
            var hint=ClientRect(snipSurface,"Snip instructions",1,1,0,0);
            hint.pivot=Vector2.one;hint.anchoredPosition=new Vector2(-12,-58);
            hint.sizeDelta=new Vector2(258,42);
            var hintBackground=hint.gameObject.AddComponent<Image>();
            hintBackground.color=HomeCard;hintBackground.raycastTarget=false;
            ApplyHomeRoundedCorners(hintBackground,6);
            ClientText(hint,Localization.Get("report.snip_hint"),
                13,.05f,0,.9f,1,HomeText).alignment=TextAlignmentOptions.Center;
            FitTrayControls();
            snip=ClientButton(tray,"report.snip",1,1,0,0,()=>
            {
                if(!current()||!canSnip()||!(activeEditor()?.CanInsertTraySnip??false)||CancelSnip())return;
                SetSnipActive(true);
            },true);
            var snipRect=(RectTransform)snip.transform;
            snipRect.pivot=Vector2.one;snipRect.anchoredPosition=new Vector2(-12,-12);
            snipRect.sizeDelta=new Vector2(112,40);
            var sprite=LoadIconRaw("report-snip");
            if(sprite!=null)
            {
                var iconRect=ClientRect(snipRect,"Snip icon",0,.5f,0,0);
                iconRect.anchoredPosition=new Vector2(19,0);
                iconRect.sizeDelta=new Vector2(21,21);
                snipIcon=iconRect.gameObject.AddComponent<Image>();
                snipIcon.sprite=sprite;
                snipIcon.raycastTarget=false;
                snipIcon.preserveAspect=true;
            }
            SetSnipActive(false);
            return (snip, CancelSnip);
        }

        private void OpenReportWorkspaceRecord(string board, bool newReport, string reportId = null)
        {
            if(newReport) { WithLocalCreation(()=>OpenAuthorizedReportWorkspace(board,true,reportId)); return; }
            OpenAuthorizedReportWorkspace(board,false,reportId);
        }

        private void OpenAuthorizedReportWorkspace(string board, bool newReport, string reportId)
        {
            if(IsGameReportBoard(board)&&!_openingReportSidePane)
            {
                RequestGameSidePane("report",()=>
                {
                    _openingReportSidePane=true;
                    try{OpenAuthorizedReportWorkspace(board,newReport,reportId);}
                    finally{_openingReportSidePane=false;}
                });
                return;
            }
            var manager=SessionManager.Instance;
            var backend=BackendClient.Instance;
            if(manager==null || string.IsNullOrEmpty(board)) { ShowClientMessage("report.no_board");return; }
            if(backend==null || !backend.IsLoggedIn) { ShowClientMessage("report.sign_in");return; }
            int author=backend.UserId,workspaceEpoch=LocalAccountStorage.Epoch; string access=backend.AccessToken;
            bool testReport=_testReportBoards.ContainsKey(board);
            bool docked=IsGameReportBoard(board);
            // Give the report workspace most of the safe area on every screen size.
            var box=docked?CreateDockedReportWorkspace(Localization.Get("report.workspace")):ClientDialog(Localization.Get("report.workspace"),920,590);
            box.GetComponent<Image>().color=HomeCard;
            var card=(RectTransform)box;
            card.anchorMin=docked?Vector2.zero:new Vector2(.07f,.025f);
            card.anchorMax=docked?Vector2.one:new Vector2(.94f,.935f);
            card.offsetMin=card.offsetMax=Vector2.zero;
            Canvas.ForceUpdateCanvases();
            var dialog=_clientDialog;
            bool Current()=>dialog!=null && _clientDialog==dialog && manager==SessionManager.Instance && backend==BackendClient.Instance && backend.UserId==author && backend.AccessToken==access && LocalAccountStorage.Epoch==workspaceEpoch;
            bool dirty=false; Action pending=null; GameObject confirmation=null;
            AnalysisReport selected=null; string original="", originalFingerprint=null; ReportSections draft=null;
            Sandplay.UI.RichReportEditor richEditor=null;
            var editorView=ClientRect(box,"Report content",.02f,.12f,.96f,.65f);
            editorView.gameObject.AddComponent<Image>().color=HomeCard;
            var workspaceTitle=box.GetComponentInChildren<TMP_Text>();
            if(workspaceTitle!=null)workspaceTitle.gameObject.SetActive(false);
            var status=ClientText(box,"",12,0,0,1,1,HomeMuted);status.richText=false;
            Button save=null,export=null,share=null;
            Button snip=null;
            Func<bool> CancelSnip = () => false;
            // Fixed-height chrome leaves the rest of the safe area for writing.
            void Place(RectTransform rect,float left,float bottom,float right,float top)
            {
                rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
                rect.offsetMin=new Vector2(left,bottom);rect.offsetMax=new Vector2(-right,-top);
            }
            void Layout()
            {
                float w=card.rect.width;
                float editorTop=50;
                Place(editorView,8,8,8,editorTop);
                status.gameObject.SetActive(false);
                richEditor?.SetStatus(status.text);
                if(snip!=null)
                    snip.interactable=confirmation==null&&(richEditor?.CanInsertTraySnip??false);
                LayoutReportWriterActions(card, export, share, save, BackendClient.Instance.IsTherapistAccount);
                foreach(var button in new[]{export,share,save})
                    if(button!=null)
                    {
                        var label=button.GetComponentInChildren<TMP_Text>();
                        if(label!=null)label.fontSize=w<500?10:12;
                    }
            }
            void GuardChange(Action next)
            {
                if(!Current() || confirmation!=null)return;
                CancelSnip();
                if(!dirty){next();return;}
                pending=next;richEditor?.Suspend(true);
                var overlay=ClientRect(box,"Discard report draft",0,0,1,1);
                confirmation=overlay.gameObject;StylePopupSurface(confirmation.AddComponent<Image>());
                ClientText(overlay,Localization.Get("Discard unsaved changes?"),20,.08f,.48f,.84f,.18f,HomeText);
                ClientButton(overlay,"Keep editing",.06f,.30f,.42f,.10f,()=>{RemoveReportOverlay(confirmation);confirmation=null;pending=null;richEditor?.Suspend(false);});
                ClientButton(overlay,"Discard",.52f,.30f,.42f,.10f,()=>{var action=pending;RemoveReportOverlay(confirmation);confirmation=null;pending=null;dirty=false;RichReportDocument.DeleteDraft(board,selected?.ReportId);action?.Invoke();});
            }
            var close=box.Find("Close")?.GetComponent<Button>();
            void CloseReport()
            {
                if (_exitBoardReportReview != null) { _exitBoardReportReview(); return; }
                CloseClientDialog();
                if (_clientsPage != null && _clientsPage.activeInHierarchy) RefreshClientsPage();
            }
            if(close!=null){close.onClick.RemoveAllListeners();close.onClick.AddListener(()=>GuardChange(CloseReport));}
            if(docked)
            {
                var dock=dialog.GetComponent<Sandplay.UI.ResizableReportDock>();
                _requestTestReportNavigation=next=>GuardChange(()=>{CloseClientDialog();next?.Invoke();});
                dialog.GetComponent<Sandplay.UI.KeyboardFocusScope>().Configure(false,()=>
                {
                    if(!CancelSnip())GuardChange(CloseReport);
                });
                dock.LayoutChanged+=Layout;
                (snip, CancelSnip) = AddReportTraySnip(dock, () => richEditor, Current,
                    () => confirmation == null, message => status.text = message);
            }
            void Render(AnalysisReport report,AnalysisReport recoveredDraft=null)
            {
                CancelSnip();
                var contentReport=recoveredDraft??report;
                selected=report;original=report?.ResultText??"";
                originalFingerprint=report==null?null:ReportSharingText.Fingerprint(report);
                dirty=recoveredDraft!=null;
                if(richEditor!=null) ClearClientChildren(editorView);
                bool editable=report==null||SessionManager.CanEditReport(report);
                var surface=ClientRect(editorView,"Rich document",0,0,1,1);
                richEditor=surface.gameObject.AddComponent<Sandplay.UI.RichReportEditor>();
                draft=contentReport?.Sections;
                richEditor.Initialize(surface,new Sandplay.UI.RichReportEditor.Document {
                    html=RichReportDocument.PublicHtml(contentReport),privateHtml="",
                    readOnly=!editable,light=HomeIsLight,language=Localization.LanguageCode,
                    templateHeadings=RichReportDocument.LocalizedTemplateHeadings()
                },Current,()=>
                {
                    dirty = true;
                    export.interactable = false;
                    if (share != null) share.interactable = false;
                },value=>
                {
                    if(!Current())return;
                    draft=RichReportDocument.Sections(value.html,value.text,"","");
                    if(!dirty||!editable)return;
                    try {
                        RichReportDocument.WriteDraft(board,selected?.ReportId,new AnalysisReport {
                            ReportId=selected?.ReportId,Source="manual",Sections=draft,
                            ResultText=ReportSharingText.PdfDraft(new AnalysisReport {Source="manual",Sections=draft},false,true),
                        },originalFingerprint);
                        status.text=F("Draft saved on this device","草稿已保存到本机");
                    }
                    catch(Exception){status.text=F("Draft backup failed. Keep this report open and save again.","草稿备份失败，请保持报告打开并再次保存。");}
                },message=>{if(Current()){status.text=message;}});
                bool savedContent = !string.IsNullOrWhiteSpace(report?.ResultText);
                save.interactable=editable;export.interactable=savedContent && !dirty;
                if(share!=null)share.interactable=savedContent && editable && !dirty;
                status.text=recoveredDraft!=null?F("Recovered your draft. Save to finish.","已恢复草稿，请保存以完成。"):
                    Localization.Get(!savedContent && BackendClient.Instance.IsTherapistAccount ? "report.save_before_sending" : "report.local_notice");
                Layout();StyleReportActions(box);
                UpdateSaveLabel();
            }
            void UpdateSaveLabel()
            {
                bool pendingTest = testReport && _testReportBoards[board].report_state != "done";
                save.GetComponentInChildren<TMP_Text>().text = pendingTest
                    ? F("Save and complete", "保存并完成") : Localization.Get("manual.save");
            }
            string pendingReportId=Guid.NewGuid().ToString("N");
            void SavedReport(AnalysisReport report)
            {
                dirty=false;RichReportDocument.DeleteDraft(board,selected?.ReportId);
                if(newReport)RichReportDocument.DeleteDraft(board,null);
                Render(report);
                if(!testReport){status.text=Localization.Get("manual.saved");return;}
                save.interactable=false;
                export.interactable=share.interactable=false;
                status.text=F("Saved on this device. Confirming report completion…","已保存到本机，正在确认报告完成…");
                CompleteTestReport(board,report,error=>
                {
                    if(!Current())return;
                    save.interactable=true;
                    export.interactable=share.interactable=string.IsNullOrEmpty(error);
                    UpdateSaveLabel();
                    status.text=string.IsNullOrEmpty(error)?F("Report saved to cloud · Done","报告已保存到云端 · 已完成"):
                        F("Saved on this device. Completion is not confirmed; save again to retry.\n","已保存到本机，尚未确认完成；请再次保存以重试。\n")+error;
                });
            }
            save=ClientButton(box,"manual.save",.02f,.015f,.29f,.065f,()=>
            {
                if(!Current())return;
                if(selected!=null && !SessionManager.CanEditReport(selected)){status.text=Localization.Get("report.author_only");return;}
                CancelSnip();
                richEditor.Snapshot(value=>SaveDocument(value));
            },true);
            void SaveDocument(Sandplay.UI.RichReportEditor.Document value)
            {
                if(!Current())return;
                draft=RichReportDocument.Sections(value.html,value.text,"","");
                string text=ReportSharingText.PdfDraft(new AnalysisReport {Source="manual",Sections=draft},false,true);
                if(!value.hasContent||string.IsNullOrWhiteSpace(text)){status.text=Localization.Get("manual.empty");return;}
                try
                {
                    if(selected==null)
                    {
                        var report=new AnalysisReport {ReportId=pendingReportId,CreatedAt=DateTime.UtcNow.ToString("o"),Source="manual",Sections=draft,ResultText=text};
                        save.interactable=false;
                        manager.AppendAnalysisReportAsync(board,report,()=>
                        {
                            if(!Current())return;selected=report;pendingReportId=Guid.NewGuid().ToString("N");SavedReport(selected);
                        },error=>{if(Current()){status.text=error;save.interactable=true;}});
                        return;
                    }
                    selected=manager.UpdateAnalysisReportText(board,selected.ReportId,original,text,draft,originalFingerprint);
                    SavedReport(selected);
                }
                catch(UnauthorizedAccessException){status.text=Localization.Get("report.author_only");}
                catch(InvalidOperationException){status.text=Localization.Get("reports.edit_stale");}
                catch(Exception){status.text=Localization.Get("clients.storage_error");}
            }
            export=ClientButton(box,"report.export",.68f,.015f,.30f,.065f,()=>GuardChange(() =>
                ExportReportPdf(selected, board, export, (TextMeshProUGUI)status, review: ShowInlinePdfReview)));
            void ShowInlinePdfReview(AnalysisReport report, Action<string, bool, bool> confirmed)
            {
                if (!Current() || confirmation != null || dirty) return;
                var preview = ClientRect(box, "ReportPdfReview", 0, 0, 1, 1);
                confirmation = preview.gameObject;
                StylePopupSurface(confirmation.AddComponent<Image>());
                richEditor.Suspend(true);
                void Close()
                {
                    RemoveReportOverlay(confirmation);
                    confirmation = null;
                    richEditor.Suspend(false);
                }
                confirmation.AddComponent<KeyboardFocusScope>().Configure(true, Close);
                ClientText(preview, Localization.Get("reports.review_title"), 20, .04f, .87f, .92f, .10f, HomeText);
                BuildPrivatePdfReview(preview, report, () => Current() && confirmation == preview.gameObject, Close, confirmed);
            }
            share=ClientButton(box,"report.send",0,0,1,1,()=>GuardChange(()=>SendSavedReportToClient(board,selected,share,status,richEditor)));
            Layout();
            var initialReports = newReport ? null : manager.LoadSessionData(board)?.Reports;
            var requestedReport = newReport || reportId == null ? null : initialReports?
                .FirstOrDefault(r => r != null && !r.Archived && r.ReportId == reportId);
            var initialReport = newReport ? null : requestedReport ?? ManualReportHistory(manager.LoadSessionData(board)).FirstOrDefault();
            AnalysisReport recovered=null;
            if(testReport&&(newReport||(_testReportBoards.TryGetValue(board,out var reportTask)&&reportTask.report_state=="pending")))
                recovered=manager.LoadScheduledReportDraft(board);
            var richDraft=RichReportDocument.LoadDraft(board,initialReport?.ReportId,initialReport==null?null:ReportSharingText.Fingerprint(initialReport));
            if(richDraft!=null)
                Render(initialReport,richDraft);
            else if(recovered!=null){pendingReportId=recovered.ReportId;Render(null,recovered);}
            else Render(initialReport);
            StartCoroutine(WatchReportWorkspace());
            IEnumerator WatchReportWorkspace()
            {
                while(dialog!=null && _clientDialog==dialog)
                {
                    if(!Current()){Destroy(dialog);if(_clientDialog==dialog)_clientDialog=null;yield break;}
                    var recipientReview=box.Find("ReportRecipientReview");
                    richEditor?.Suspend(confirmation!=null||(recipientReview!=null&&recipientReview.gameObject.activeSelf));
                    Layout();
                    yield return new WaitForSeconds(.5f);
                }
            }
        }
    }
}
