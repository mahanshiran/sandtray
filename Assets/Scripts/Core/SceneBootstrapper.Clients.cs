using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sandplay.Data;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private GameObject _clientsPage;
        private Transform _clientList;
        private Transform _clientDetail;
        private TMP_Text _clientStatus;
        private TMP_InputField _clientSearchInput;
        private Button _clientArchivedToggleButton;
        private ClientRecordStore _clientStore;
        private string _selectedClientId = "";
        private string _clientSearch = "";
        private bool _includeArchivedClients;
        private bool _clientReportsTab;
        private bool _clientReplaysTab;
        private GameObject _clientDialog;
        private ClientRecordStore ClientStore => _clientStore ??= CreateClientStore();
        private ClientRecordStore CreateClientStore()
        {
            var guard = LocalAccountStorage.CaptureGuard();
            return new ClientRecordStore(Path.Combine(LocalAccountStorage.Root, "Clients"), guard,
                requireCreation: RequireClientCreationWorkspace, capacityProvider: () =>
                {
                    guard();
                    return SessionManager.Instance != null && SessionManager.Instance.CapacityEnforced && LocalAccountStorage.IsIsolated
                        ? new AggregateCapacityStore(LocalAccountStorage.OpenCapacityJournal(), guard, BackendClient.Instance.RequestLocalCapacity)
                        : null;
                });
        }

        private void BuildClientsPage()
        {
            _clientsPage = CreateHomePrimaryPage("ClientsPage");
            ClientText(_clientsPage.transform, Localization.Get("clients.title"), 30,
                .01f, .91f, .65f, .07f, HomeText);
            _clientStatus = ClientText(_clientsPage.transform, "", 12,
                .01f, 0f, .98f, .022f, HomeMuted);
            ClientButton(_clientsPage.transform, "clients.new", .85f, .91f, .14f, .065f,
                () => ShowClientEditor(null), true);
            var search = ClientInput(_clientsPage.transform, "", Localization.Get("clients.search"),
                .01f, .83f, .225f, .055f, 100);
            _clientSearchInput = search;
            search.SetTextWithoutNotify(_clientSearch);
            search.onValueChanged.AddListener(value => { _clientSearch = value; RefreshClientList(); });
            _clientArchivedToggleButton = CreateMenuButton(_clientsPage.transform, "ArchivedClientsToggle", "",
                new Vector2(.245f,.83f), new Vector2(.285f,.885f), HomeCard);
            ApplyHomeRoundedCorners(_clientArchivedToggleButton.GetComponent<Image>(), 10f);
            var archiveOutline = _clientArchivedToggleButton.gameObject.AddComponent<Outline>();
            archiveOutline.effectColor = HomeCardBorder;
            archiveOutline.effectDistance = new Vector2(1,-1);
            SearchIcon(_clientArchivedToggleButton.transform, Sandplay.UI.RecordSearchGlyph.Kind.Archive, HomeMuted);
            _clientArchivedToggleButton.onClick.AddListener(() =>
            {
                _includeArchivedClients = !_includeArchivedClients;
                RefreshClientsPage();
            });
            _clientList = ClientScroll(_clientsPage.transform, "ClientList", .01f, .025f, .275f, .79f);
            _clientList.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(0, 0, 8, 8);
            _clientDetail = ClientRect(_clientsPage.transform, "ClientDetail", .305f, .025f, .685f, .86f);
            var detailImage = _clientDetail.gameObject.AddComponent<Image>();
            detailImage.color = HomeCard;
            ApplyHomeRoundedCorners(detailImage, 12f);
            var detailOutline = _clientDetail.gameObject.AddComponent<Outline>();
            detailOutline.effectColor = HomeCardBorder;
            detailOutline.effectDistance = new Vector2(1,-1);
            BuildPersonalClientSyncControls();
            _homePages["clients"] = _clientsPage;
            _clientsPage.SetActive(false);
        }

        private void RefreshClientsPage()
        {
            if (_clientsPage == null) return;
            if (BackendClient.Instance.IsOrganizationTherapist)
            {
                RefreshOrganizationTherapistClientsPage();
                return;
            }
            if (_independentOrganizationClientMode &&
                BackendClient.Instance.UserType == "psychologist" &&
                _independentOrganizationWorkspace != null)
            {
                RefreshOrganizationTherapistClientsPage();
                return;
            }
            if (_organizationTherapistClientsPanel != null)
                _organizationTherapistClientsPanel.SetActive(false);
            try
            {
                if (_clientArchivedToggleButton != null)
                {
                    _clientArchivedToggleButton.GetComponent<Image>().color = _includeArchivedClients ? HomePrimary : HomeCard;
                    var archiveGlyph = _clientArchivedToggleButton.GetComponentInChildren<Sandplay.UI.RecordSearchGlyph>();
                    if (archiveGlyph != null) archiveGlyph.color = _includeArchivedClients ? Color.white : HomeMuted;
                }
                _clientStatus.text = ClientStore.RecoveredFromBackup ? Localization.Get("clients.recovered") : "";
                RefreshClientList();
                RefreshClientDetail();
                // Organization workspaces have been retired.
            }
            catch (Exception) { _clientStatus.text = Localization.Get("clients.storage_error"); }
        }

        private List<SessionListEntry> ClientTables(string id)
        {
            var tables = SessionManager.Instance?.GetSavedSessions() ?? new List<SessionListEntry>();
            return FilterClientHistory(tables, id, "");
        }

        public static List<SessionListEntry> FilterClientHistory(IEnumerable<SessionListEntry> tables, string id, string query)
        {
            query = (query ?? "").Trim();
            return tables.Where(t => t != null && (t.ClientId ?? "") == (id ?? "") &&
                    (t.SessionName ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderByDescending(t => DateTimeOffset.TryParse(t.ModifiedAt, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out var date) ? date : DateTimeOffset.MinValue)
                .ThenBy(t => t.SessionName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public sealed class ClientReportEntry
        {
            public string BoardName;
            public AnalysisReport Report;
        }

        public static List<ClientReportEntry> ClientReportHistory(IEnumerable<SessionListEntry> tables, string clientId,
            string query, Func<string, SessionData> load)
        {
            query = (query ?? "").Trim();
            return FilterClientHistory(tables, clientId, "")
                .SelectMany(t => (load(t.SessionName)?.Reports ?? new List<AnalysisReport>())
                    .Where(r => r != null && !r.Archived).Select(r => new ClientReportEntry { BoardName = t.SessionName, Report = r }))
                .Where(e => (e.BoardName ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (e.Report.ResultText ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderByDescending(e => DateTimeOffset.TryParse(e.Report.CreatedAt, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out var date) ? date : DateTimeOffset.MinValue)
                .ThenBy(e => e.BoardName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Report.ReportId, StringComparer.Ordinal).ToList();
        }

        private void ConfirmDeleteClient(ClientRecord client)
        {
            var guard = LocalAccountStorage.CaptureGuard();
            var store = ClientStore;
            var box = ClientDialog(F("Delete client?", "删除来访者？"), 540, 320);
            box.gameObject.AddComponent<FriendViewLifetime>().Released=PersonalClientSyncClient.Instance.PauseForClientEdit();
            var message = ClientText(box, client.Name + "\n\n" + F(
                "Delete this client profile? When sync is enabled, this deletion also applies to your other devices. Tables and reports are kept. This cannot be undone here.",
                "删除该来访者资料？启用同步后，此删除也会同步到其他设备。沙盘与报告将保留。此操作无法在此撤销。"), 16, .07f,.30f,.86f,.48f,HomeText);
            message.richText = false;
            var cancel = ClientButton(box,F("Cancel","取消"),.07f,.07f,.40f,.15f,()=>{if(_clientDialog!=null)Destroy(_clientDialog);_clientDialog=null;});
            Button confirm = null;
            confirm = ClientButton(box,F("Delete client","删除来访者"),.53f,.07f,.40f,.15f,()=>
            {
                try { guard(); } catch (Exception) { return; }
                confirm.interactable = cancel.interactable = false;
                store.DeleteAsync(client.Id, () =>
                {
                    guard();
                    var manager = SessionManager.Instance;
                    if(manager==null)throw new InvalidOperationException("Unable to access saved tables.");
                    foreach(var table in manager.GetSavedSessions(includeArchived:true).Where(t=>t.ClientId==client.Id))
                        manager.AssignClient(table.SessionName, "");
                    if(manager.CurrentClientId==client.Id)manager.CurrentClientId="";
                }, () =>
                {
                    if(box==null)return;
                    if(_clientDialog!=null)Destroy(_clientDialog);_clientDialog=null;
                    _selectedClientId="";RefreshClientsPage();
                }, error =>
                {
                    if(box==null)return;
                    message.text=F("Could not finish deleting the client. No tables or reports were deleted. Please retry.","无法完成删除。未删除任何沙盘或报告，请重试。");
                    confirm.interactable=cancel.interactable=true;
                });
            });
            confirm.GetComponent<Image>().color = new Color(.65f,.18f,.22f);
        }

        private void RefreshClientList()
        {
            if (_clientList == null) return;
            try
            {
                var clients = ClientStore.GetAll();
                if (ClientStore.RecoveredFromBackup && _clientStatus != null)
                    _clientStatus.text = Localization.Get("clients.recovered");
                var tables = SessionManager.Instance?.GetSavedSessions() ?? new List<SessionListEntry>();
                ClearClientChildren(_clientList);
                foreach (var client in clients.Where(c => _includeArchivedClients || !c.Archived)
                    .Where(c => string.IsNullOrWhiteSpace(_clientSearch) ||
                        ((c.Name ?? "") + " " + (c.Reference ?? "") + " " + c.Id + " " + (c.Account?.AccountCode ?? "")).IndexOf(_clientSearch.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
                    AddClientListRow(client, tables);
                if (_clientList.childCount == 0)
                    ClientText(ClientRow(_clientList, "Empty", 80), Localization.Get("clients.empty"), 13,
                        .05f, .05f, .90f, .90f, HomeMuted);
            }
            catch (Exception) { _clientStatus.text = Localization.Get("clients.storage_error"); }
        }

        private void AddClientListRow(ClientRecord client, List<SessionListEntry> allTables)
        {
            string id = client?.Id ?? "";
            var tables = allTables.Where(t => (t.ClientId ?? "") == id).ToList();
            var row = ClientRow(_clientList, "Client", 72);
            bool selected = _selectedClientId == id;
            row.GetComponent<Image>().color = selected ? HomePrimary : HomeCard;
            ApplyHomeRoundedCorners(row.GetComponent<Image>(), 12f);
            var button = row.gameObject.AddComponent<Button>();
            button.onClick.AddListener(() =>
            {
                _selectedClientId = id;
                _clientReportsTab = false; _clientReplaysTab = false;
                RefreshClientsPage();
            });
            ClientRecordAvatar(row, client, .025f, .20f, .18f, .60f);
            ClientText(row, client?.Name ?? Localization.Get("clients.unassigned"), 16,
                .24f, .47f, .72f, .46f, selected ? Color.white : HomeText);
            string detail = client?.Archived == true ? Localization.Get("clients.archived") + " · " : "";
            if (!string.IsNullOrEmpty(client?.Reference)) detail += client.Reference + " · ";
            detail += Localization.Get("clients.counts", tables.Count, tables.Sum(t => t.ReportCount));
            ClientText(row, detail, 11, .24f, .08f, .72f, .36f,
                selected ? new Color(1,1,1,.72f) : HomeMuted);
        }

        private void RefreshClientDetail()
        {
            ClearClientChildren(_clientDetail);
            var client = ClientStore.GetAll().Find(c => c.Id == _selectedClientId);
            if (client == null) _selectedClientId = "";
            // Do not expose unassigned tables from the client workspace.
            var tables = client == null ? new List<SessionListEntry>() : ClientTables(_selectedClientId);
            ClientRecordAvatar(_clientDetail, client, .035f, .865f, .09f, .11f);
            bool hasEmail = !string.IsNullOrWhiteSpace(client?.Email);
            string linkedAccount = client?.Account?.DisplayName;
            if (string.IsNullOrWhiteSpace(linkedAccount)) linkedAccount = client?.Account?.AccountCode;
            bool hasLinkedAccount = !string.IsNullOrWhiteSpace(linkedAccount);
            bool hasHeaderDetails = hasEmail || hasLinkedAccount;
            var clientTitle = ClientText(_clientDetail, client?.Name ?? F("Select a client","请选择来访者"), 24,
                .145f, hasHeaderDetails ? .925f : .865f, client == null ? .50f : .33f, hasHeaderDetails ? .05f : .11f, HomeText);
            if (hasEmail)
            {
                var clientEmail = ClientText(_clientDetail, client.Email, 12, .145f,
                    hasLinkedAccount ? .891f : .88f, .33f, hasLinkedAccount ? .031f : .04f, HomeMuted);
                clientEmail.enableWordWrapping = false;
            }
            if (hasLinkedAccount)
            {
                string accountName = linkedAccount.Trim();
                var row = ClientRect(_clientDetail, "LinkedAccount", .145f, hasEmail ? .86f : .88f, .33f, hasEmail ? .031f : .04f);
                var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                layout.childAlignment = TextAnchor.MiddleLeft;
                layout.childControlWidth = layout.childControlHeight = true;
                layout.childForceExpandWidth = false;
                var accountLabel = ClientText(row, Localization.Get("clients.linked_account", accountName),
                    12, 0f, 0f, 1f, 1f, HomeMuted);
                accountLabel.enableWordWrapping = false;

                var copy = ClientRect(row, "CopyLinkedAccount", 0f, 0f, 0f, 1f);
                copy.gameObject.AddComponent<LayoutElement>().minWidth = 20f;
                var hitArea = copy.gameObject.AddComponent<Image>();
                hitArea.color = Color.clear;
                var icon = ClientRect(copy, "Icon", .5f, .5f, 0f, 0f);
                icon.sizeDelta = new Vector2(11f, 11f);
                var graphic = icon.gameObject.AddComponent<Image>();
                graphic.sprite = LoadIconRaw("copy");
                graphic.color = HomeMuted;
                graphic.raycastTarget = false;
                var button = copy.gameObject.AddComponent<Button>();
                button.targetGraphic = graphic;
                button.onClick.AddListener(() => GUIUtility.systemCopyBuffer = accountName);
            }
            clientTitle.enableWordWrapping = false;
            clientTitle.overflowMode = TextOverflowModes.Ellipsis;
            clientTitle.richText = false;
            if (client == null)
            {
                var emptyPrompt = ClientText(_clientDetail,
                    F("Select a client to view tables and reports.", "请选择来访者以查看沙盘和报告。"),
                    14, .08f, .40f, .84f, .10f, HomeMuted);
                emptyPrompt.alignment = TextAlignmentOptions.Center;
                return;
            }
            // Keep the history controls directly below the last visible profile row.
            // Empty optional fields should not reserve a large blank band.
            float tabsY = .79f;
            if (client != null)
            {
                var deleteClient = ClientButton(_clientDetail, F("Delete client", "删除来访者"), .50f, .885f, .15f, .065f,
                    () => ConfirmDeleteClient(client));
                deleteClient.GetComponentInChildren<TMP_Text>().color = new Color(.94f,.30f,.32f);
                ClientButton(_clientDetail, "clients.edit", .67f, .885f, .135f, .065f,
                    () => ShowClientEditor(client));
                string info = string.Join("  ·  ", new[] { client.Reference,
                    string.IsNullOrEmpty(client.DateOfBirth) ? "" : ClientDateLabel(client.DateOfBirth), client.Phone }
                    .Where(v => !string.IsNullOrWhiteSpace(v)));
                bool hasInfo = !string.IsNullOrWhiteSpace(info);
                bool hasNotes = !string.IsNullOrWhiteSpace(client.Notes);
                if (hasInfo) ClientText(_clientDetail, info, 12, .035f, .815f, .93f, .04f, HomeMuted);
                if (hasNotes) ClientText(_clientDetail, client.Notes, 12, .035f,
                    hasInfo ? .765f : .815f, .93f, .04f, HomeMuted);
                tabsY = hasInfo && hasNotes ? .69f : hasInfo || hasNotes ? .74f : .79f;
            }

            if (client != null)
            {
                ClientButton(_clientDetail, client.Archived ? "clients.restore" : "clients.archive",
                    .825f, .885f, .14f, .065f, () =>
                    {
                        try { client.Archived = !client.Archived; ClientStore.Save(client); RefreshClientsPage(); }
                        catch (Exception) { _clientStatus.text = Localization.Get("clients.storage_error"); }
                    });
            }
            var tablesTab = ClientButton(_clientDetail, "clients.tables", .035f, tabsY, .31f, .06f,
                () => { _clientReportsTab = false; _clientReplaysTab = false; RefreshClientDetail(); });
            var reportsTab = ClientButton(_clientDetail, "clients.reports", .345f, tabsY, .31f, .06f,
                () => { _clientReportsTab = true; _clientReplaysTab = false; RefreshClientDetail(); });
            var replaysTab = ClientButton(_clientDetail, F("Replays", "回放"), .655f, tabsY, .31f, .06f,
                () => { _clientReportsTab = false; _clientReplaysTab = true; RefreshClientDetail(); });
            StyleContentTab(replaysTab, _clientReplaysTab);
            StyleContentTab(tablesTab, !_clientReportsTab && !_clientReplaysTab);
            StyleContentTab(reportsTab, _clientReportsTab);
            float nextRowY = tabsY - .075f;
            if (_clientReportsTab)
            {
                ClientButton(_clientDetail, F("+ New report", "+ 新建报告"), .035f, nextRowY, .93f, .055f,
                    () => NewClientReport(_selectedClientId), true);
                nextRowY -= .07f;
            }
            float searchY = nextRowY;
            var content = ClientScroll(_clientDetail, "TablesAndReports", .035f, .025f, .93f, searchY + .03f);
            ApplyHomeRoundedCorners(content.parent.GetComponent<Image>(), 12f);
            // This cache belongs to the open detail view, never another client/tab.
            var reportCache = new Dictionary<string, SessionData>();
            SessionData LoadHistory(string name)
            {
                if (!reportCache.TryGetValue(name, out var data))
                {
                    data = SessionManager.Instance.LoadSessionData(name);
                    reportCache[name] = data;
                }
                return data;
            }
            void RenderHistory(string query)
            {
                ClearClientChildren(content);
                if (_clientReplaysTab)
                {
                    RenderClientReplays(content, FilterClientHistory(tables, _selectedClientId, ""), query);
                    return;
                }
                if (_clientReportsTab)
                {
                    foreach (var entry in ClientReportHistory(tables, _selectedClientId, query,
                        LoadHistory))
                    {
                            var report = entry.Report;
                            var row = ClientRow(content, "Report", 72);
                            ApplyHomeRoundedCorners(row.GetComponent<Image>(), 12f);
                            ClientText(row, entry.BoardName, 15, .03f, .47f, .67f, .46f, HomeText);
                            string date = DateTimeOffset.TryParse(report.CreatedAt, out var created)
                                ? created.ToLocalTime().ToString("g", Localization.Culture) : report.CreatedAt;
                            ClientText(row, date ?? "", 12, .03f, .08f, .67f, .35f, HomeMuted);
                            ClientButton(row, "clients.view", .73f, .20f, .24f, .60f,
                                () => OpenReportWorkspaceRecord(entry.BoardName, false, report.ReportId));
                    }
                }
                else foreach (var table in FilterClientHistory(tables, _selectedClientId, query)) AddClientTableRow(content, table);
                if (content.childCount == 0)
                    ClientText(ClientRow(content, "Empty", 90), Localization.Get(!string.IsNullOrWhiteSpace(query)
                        ? "clients.history_no_matches" : _clientReportsTab ? "clients.no_reports" : "clients.no_tables"),
                        14, .05f, .05f, .90f, .90f, HomeMuted);
            }
            RenderHistory("");
        }

        private void AddClientTableRow(Transform content, SessionListEntry table)
        {
            var row = ClientRow(content, "Table", 72);
            ApplyHomeRoundedCorners(row.GetComponent<Image>(), 12f);
            var preview = ClientRect(row, "Preview", .015f, .12f, .16f, .76f).gameObject.AddComponent<Image>();
            preview.sprite = ScreenshotManager.LoadThumbnail(table.SessionName);
            preview.preserveAspect = true;
            preview.color = preview.sprite != null ? Color.white : new Color(.20f, .25f, .32f);
            preview.raycastTarget = false;
            ClientText(row, table.SessionName, 15, .20f, .51f, .47f, .40f, HomeText);
            ClientText(row, Localization.Get("clients.report_count", table.ReportCount), 11,
                .20f, .12f, .34f, .33f, HomeMuted);
            var openRow = row.gameObject.AddComponent<Button>();
            openRow.targetGraphic = row.GetComponent<Image>();
            openRow.onClick.AddListener(() =>
            {
                var client = ClientStore.GetAll().Find(item => item.Id == table.ClientId);
                if (client == null || client.Archived) return;
                if (!RequireMultiplayerAccount(() => OpenClientHistoryAsHost(table.SessionName, table.ClientId))) return;
                OpenClientHistoryAsHost(table.SessionName, table.ClientId);
            });
            var reports = ClientButton(row, "board.reports", .69f, .25f, .20f, .50f,
                () => ShowReportsPanel(table.SessionName));
            ApplyHomeRoundedCorners(reports.GetComponent<Image>(), 8f);
            var more = ClientButton(row, "", .915f, .25f, .065f, .50f,
                () => ToggleBoardOverflowMenu(row, table.SessionName, table.SessionName, table.SessionName));
            more.name = "Btn_More";
            ApplyHomeRoundedCorners(more.GetComponent<Image>(), 8f);
            AddHomeIconGraphic(more.transform, "more", new Vector2(.18f,.18f), new Vector2(.82f,.82f), HomeText);
        }

        private void NewClientReport(string clientId)
        {
            if (!BackendClient.Instance.IsLoggedIn) { OpenLoginScreen(() => NewClientReport(clientId)); return; }
            var account = LocalAccountStorage.CaptureGuard();
            var boards = ClientTables(clientId);
            if (boards.Count == 1) { OpenReportWorkspace(boards[0].SessionName); return; }
            var box = ClientDialog(F("New report", "新建报告"), 640, 580);
            var caption = ClientText(box, boards.Count == 0
                ? F("Reports are saved with a table. Create a table for this client first, then open Reports to write your report.", "报告随沙盘保存。请先为此来访者创建沙盘，再打开报告编写。")
                : F("Choose this client's table for the report.", "选择此报告所属的来访者沙盘。"), 16, .05f,.68f,.9f,.13f,HomeText);
            caption.richText = false;
            if (boards.Count == 0)
            {
                ClientButton(box,F("Create table","创建沙盘"),.05f,.50f,.90f,.09f,()=>
                { try { account(); } catch (Exception) { return; } Destroy(_clientDialog); _clientDialog=null; CreateClientTable(clientId); },true);
                return;
            }
            var list = ClientScroll(box,"Report table",.05f,.08f,.90f,.56f);
            foreach(var board in boards)
            {
                var row=ClientRow(list,"Report table",92);
                var button=ClientButton(row,board.SessionName,.025f,.08f,.95f,.84f,()=>
                {
                    try { account(); } catch (Exception) { return; }
                    var current=SessionManager.Instance.LoadSessionData(board.SessionName);
                    if(current==null || (current.ClientId??"")!=(clientId??""))
                    {caption.text=F("The table assignment changed. Reopen the client's reports.","沙盘归属已更改，请重新打开来访者报告。");return;}
                    OpenReportWorkspace(board.SessionName);
                });
                AddBoardChooserThumbnail(button,board.SessionName);
            }
        }

        private void AddBoardChooserThumbnail(Button button, string boardName)
        {
            var label=button.GetComponentInChildren<TMP_Text>();
            label.richText=false;
            label.alignment=TextAlignmentOptions.MidlineLeft;
            label.enableWordWrapping=false;
            label.overflowMode=TextOverflowModes.Ellipsis;
            label.rectTransform.anchorMin=new Vector2(.23f,0);
            label.rectTransform.anchorMax=new Vector2(.97f,1);
            label.rectTransform.offsetMin=label.rectTransform.offsetMax=Vector2.zero;
            var preview=ClientRect(button.transform,"BoardThumbnail",.02f,.08f,.18f,.84f);
            var image=preview.gameObject.AddComponent<Image>();
            image.sprite=ScreenshotManager.LoadThumbnail(boardName);
            image.preserveAspect=true;
            image.raycastTarget=false;
            if(image.sprite!=null)
            {
                var owned=image.sprite;
                preview.gameObject.AddComponent<FriendViewLifetime>().Released=()=>
                {if(owned!=null){Destroy(owned.texture);Destroy(owned);}};
            }
            else
            {
                image.color=HomeCard;
                var fallback=ClientText(preview,F("No preview","暂无预览"),11,0,0,1,1,HomeMuted);
                fallback.alignment=TextAlignmentOptions.Center;
                fallback.raycastTarget=false;
            }
        }

        private void CreateClientTable(string clientId)
        {
            ShowNewBoardDialog("Table " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"), clientId);
        }

        public static string AssignmentClientLabel(string id, IEnumerable<ClientRecord> clients)
        {
            if (string.IsNullOrEmpty(id)) return Localization.Get("clients.history_unassigned");
            var client = clients.FirstOrDefault(c => c.Id == id);
            if (client == null) return Localization.Get("clients.history_missing", id);
            return client.Name + (client.Archived ? " · " + Localization.Get("clients.archived") : "");
        }

        private void ShowClientAssignmentHistory(string tableName)
        {
            var box = ClientDialog(Localization.Get("clients.history"), 660, 520);
            ClientText(box, tableName, 16, .05f, .76f, .9f, .09f, HomeText);
            ClientText(box, Localization.Get("clients.history_local"), 12, .05f, .64f, .9f, .11f, HomeMuted);
            var content = ClientScroll(box, "AssignmentHistory", .05f, .06f, .90f, .56f);
            try
            {
                var data = SessionManager.Instance.LoadSessionData(tableName);
                if (data == null) throw new InvalidDataException("Board unavailable");
                var clients = ClientStore.GetAll();
                var history = data.ClientAssignmentHistory ?? new List<ClientAssignmentChange>();
                // Stored append order remains meaningful even if the device clock changed.
                foreach (var change in history.AsEnumerable().Reverse().Where(c => c != null))
                {
                    var row = ClientRow(content, "AssignmentChange", 104);
                    string from = AssignmentClientLabel(change.PreviousClientId, clients);
                    string to = AssignmentClientLabel(change.ClientId, clients);
                    ClientText(row, Localization.Get("clients.history_change", from, to), 14,
                        .04f, .40f, .92f, .56f, HomeText);
                    string date = DateTimeOffset.TryParse(change.ChangedAt, out var instant)
                        ? instant.ToLocalTime().ToString("g", Localization.Culture)
                        : Localization.Get("clients.history_unknown_date");
                    ClientText(row, date, 12, .04f, .05f, .92f, .30f, HomeMuted);
                }
                if (content.childCount == 0)
                    ClientText(ClientRow(content, "Empty", 80), Localization.Get("clients.history_empty"),
                        14, .04f, .05f, .92f, .90f, HomeMuted);
            }
            catch (Exception)
            {
                ClearClientChildren(content);
                ClientText(ClientRow(content, "Error", 80), Localization.Get("clients.storage_error"),
                    14, .04f, .05f, .92f, .90f, HomeMuted);
            }
        }

        private void CreateHostedClientTable(string clientId)
        {
            if (!RequireMultiplayerAccount(() => CreateHostedClientTable(clientId))) return;
            var client = ClientStore.GetAll().Find(c => c.Id == clientId);
            if (client == null || client.Archived || !CanUsePersonalClientDirectory) return;
            _pendingHostMode = HostMode.None;
            // Practitioner hosts, client waits for explicit editing approval.
            _hostTherapistMode = true;
            ShowNewBoardDialog("Table " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"), clientId, hostOnline: true,
                        inviteTarget: InviteTargetForClient(client));
        }

        private void OpenClientHistoryAsHost(string boardName, string clientId)
        {
            var client = ClientStore.GetAll().Find(item => item.Id == clientId);
            if (client == null || client.Archived || !CanUsePersonalClientDirectory) return;
            _hostTherapistMode = true;
            _pendingHostMode = HostMode.Cloud;
            EnterSandbox(boardName, false, inviteTarget: InviteTargetForClient(client));
        }

        private void ShowMoveTableDialog(string tableName)
        {
            if (!CanUsePersonalClientDirectory) return;
            var box = ClientDialog(Localization.Get("clients.move_title"), 620, 500);
            var title = box.GetComponentInChildren<TMP_Text>();
            if (title != null) title.rectTransform.anchorMax = new Vector2(.47f, title.rectTransform.anchorMax.y);
            var history = ClientButton(box, "clients.history", .49f, .885f, .34f, .065f,
                () => ShowClientAssignmentHistory(tableName));
            ApplyHomeRoundedCorners(history.GetComponent<Image>(), 8f);
            ClientText(box, tableName, 16, .05f, .77f, .90f, .10f, HomeMuted);
            var search = ClientInput(box, "", Localization.Get("clients.search"), .05f, .67f, .90f, .075f, 100);
            var content = ClientScroll(box, "Destinations", .05f, .06f, .90f, .58f);
            var status = ClientText(box, "", 12, .05f, .005f, .9f, .05f, new Color(1f,.65f,.55f));
            string confirmedDestination = null;
            void Populate(string query)
            {
                try
                {
                    var clients = ClientStore.GetAll().Where(c => !c.Archived &&
                        ((c.Name ?? "") + " " + (c.Reference ?? "") + " " + c.Id + " " + (c.Account?.AccountCode ?? "")).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                        .OrderBy(c => c.Name).ToList();
                    ClearClientChildren(content);
                    clients.Insert(0, new ClientRecord { Id = "", Name = Localization.Get("clients.unassigned") });
                    foreach (var client in clients)
                    {
                        var row = ClientRow(content, "Destination", 58);
                        var button = row.gameObject.AddComponent<Button>();
                        ClientText(row, confirmedDestination == client.Id ? Localization.Get("clients.confirm_move", client.Name)
                            : client.Name + (string.IsNullOrEmpty(client.Reference) ? "" : " · " + client.Reference),
                            16, .04f, .05f, .92f, .90f, HomeText);
                        button.onClick.AddListener(() =>
                        {
                            if (confirmedDestination != client.Id)
                            {
                                confirmedDestination = client.Id;
                                Populate(query);
                                return;
                            }
                            try
                            {
                                SessionManager.Instance.AssignClient(tableName, client.Id);
                                CloseClientDialog();
                                RefreshBoardList();
                                RefreshClientsPage();
                            }
                            catch (Exception) { status.text = Localization.Get("clients.storage_error"); }
                        });
                    }
                }
                catch (Exception) { status.text = Localization.Get("clients.storage_error"); }
            }
            search.onValueChanged.AddListener(query => { confirmedDestination = null; Populate(query); });
            Populate("");
        }

        private void ShowClientEditor(ClientRecord original)
        {
            var backend = BackendClient.Instance;
            if (backend != null && backend.IsOrganizationTherapist)
            {
                ShowLockedFeatureDialog(F(
                    "Managed therapist accounts use the organization client directory. That directory is not available in this first release, so personal client records cannot be created or edited here.",
                    "受管理的治疗师账户使用机构来访者目录。首个版本尚未提供该目录，因此无法在此创建或编辑个人来访者记录。"));
                return;
            }
            // Existing records stay editable after downgrade. New records require current access.
            if (original == null) { WithLocalCreation(() => WithAccess("clients.manage", () => ShowAuthorizedClientEditor(null), false, false)); return; }
            ShowAuthorizedClientEditor(original);
        }

        private void ShowAuthorizedClientEditor(ClientRecord original)
        {
            var box = ClientDialog(Localization.Get(original == null ? "clients.new" : "clients.edit"), 780, 740);
            box.gameObject.AddComponent<FriendViewLifetime>().Released=PersonalClientSyncClient.Instance.PauseForClientEdit();
            var content = ClientScroll(box, "ProfileForm", .05f, .14f, .90f, .72f);
            var safeSize = ((RectTransform)_safeArea.transform).rect.size;
            bool narrow = ((RectTransform)box).rect.width < 560 || safeSize.y > safeSize.x;
            var fieldErrors = new Dictionary<string, TMP_Text>();
            Color errorColor = HomeIsLight ? new Color(.66f, .15f, .11f) : new Color(1f, .65f, .55f);
            TMP_Text InlineError(Transform parent, string key, float x, float y, float width, float height)
            {
                var label = ClientText(parent, "", 11, x, y - height, width, height, errorColor);
                label.name = key;
                label.alignment = TextAlignmentOptions.TopLeft;
                fieldErrors.Add(key, label);
                return label;
            }
            var account = original?.Account;
            Transform accountRow = null;
            if (original?.Account == null)
            {
                accountRow = ClientRow(content, "AccountLink", 104);
                var accountImage = accountRow.GetComponent<Image>();
                accountImage.color = HomeCard;
                ApplyHomeRoundedCorners(accountImage, 10f);
                var accountBorder = accountRow.gameObject.AddComponent<Outline>();
                accountBorder.effectColor = HomeCardBorder;
                accountBorder.effectDistance = new Vector2(1f, -1f);
                var accountError = InlineError(accountRow, "clients.invalid_account", .02f, .23f, .96f, .20f);
                fieldErrors.Add("clients.duplicate_account", accountError);
            }
            var form = ClientRow(content, "Fields", narrow ? 940 : 590);
            form.GetComponent<Image>().color = Color.clear;
            float fieldWidth = narrow ? .96f : .46f;
            float fieldHeight = narrow ? .05f : .073f;
            float fieldErrorHeight = narrow ? .026f : .041f;
            Action<string> fieldChanged = _ => {};
            TMP_InputField Field(string key, string value, float x, float y, int limit)
            {
                ClientText(form, Localization.Get(key), 12, x, y + fieldHeight, fieldWidth, narrow ? .034f : .05f, HomeMuted);
                return ClientInput(form, value ?? "", "", x, y, fieldWidth, fieldHeight, limit);
            }
            float nameY = narrow ? .69f : .66f;
            var name = Field("clients.name", original?.Name, .02f, nameY, 100);
            byte[] draftPhoto = null;
            bool photoChanged = false;
            var avatar = ClientAvatar(form, original?.Name, original?.PhotoFile, .42f, .82f, .16f, .16f);
            bool manualPhoto = !string.IsNullOrEmpty(original?.PhotoFile) || original?.AccountPhotoSuppressed == true;
            bool photoLoading = false;
            int photoRequest = 0;
            var editorDialog = _clientDialog;
            int editorEpoch = LocalAccountStorage.Epoch;
            void RefreshPhotoOverlay()
            {
                SetClientPhotoOverlay(avatar, photoChanged ? draftPhoto != null : !string.IsNullOrEmpty(original?.PhotoFile));
            }
            var photoError = ClientText(form, "", 11, .04f, .788f, .92f, .031f, errorColor);
            photoError.alignment = TextAlignmentOptions.Midline;
            RefreshPhotoOverlay();
            void ResetAccountPhoto()
            {
                photoRequest++;
                photoLoading = false;
                if (manualPhoto) return;
                draftPhoto = null;
                photoChanged = false;
                SetClientAvatar(avatar, name.text, null);
                RefreshPhotoOverlay();
            }
            void ImportAccountPhoto(FriendPerson person)
            {
                photoError.text = "";
                ResetAccountPhoto();
                if (manualPhoto || string.IsNullOrWhiteSpace(person.avatar_url)) return;
                int request = photoRequest;
                photoLoading = true;
                Sandplay.UI.AccountAvatar.LoadPublicPhoto(person.avatar_url, bytes =>
                {
                    if (this == null || editorDialog == null || _clientDialog != editorDialog ||
                        editorEpoch != LocalAccountStorage.Epoch || request != photoRequest || manualPhoto) return;
                    photoLoading = false;
                    if (bytes == null) return;
                    var source = new Texture2D(2, 2);
                    try
                    {
                        if (!source.LoadImage(bytes)) return;
                        draftPhoto = Sandplay.UI.ClientPhotoPicker.EncodeAvatar(source);
                        photoChanged = true;
                        SetClientAvatar(avatar, name.text, draftPhoto);
                        RefreshPhotoOverlay();
                    }
                    catch (Exception) { /* Keep initials and allow manual photo selection. */ }
                    finally { if (Application.isPlaying) Destroy(source); else DestroyImmediate(source); }
                });
            }
            void SelectAccount(bool friends)
            {
                ShowClientAccountPicker(_clientDialog.transform, friends, person =>
                {
                    account = new ClientAccountLink { UserId = person.id, IdentityCode = person.code, AccountCode = string.IsNullOrEmpty(person.friend_code) ? person.code : person.friend_code,
                        DisplayName = person.name, Backend = BackendClient.BaseUrl };
                    if (string.IsNullOrWhiteSpace(name.text)) name.text = person.name ?? "";
                    ImportAccountPhoto(person);
                    fieldChanged("account");
                });
            }
            if (accountRow != null)
            {
                bool showNewAccount = BackendClient.Instance.IsTherapistAccount;
                if (showNewAccount)
                    ClientAccountActionButton(accountRow, F("+ New account", "+ 新建账号"), .02f, .26f, .46f, .56f,
                        () => ShowNewClientAccount(_clientDialog.transform, person =>
                        {
                            account = new ClientAccountLink { UserId = person.id, IdentityCode = person.code,
                                AccountCode = person.friend_code, DisplayName = person.name, Backend = BackendClient.BaseUrl };
                            if (string.IsNullOrWhiteSpace(name.text)) name.text = person.name;
                            ImportAccountPhoto(person);
                            fieldChanged("account");
                        }));

                float linkWidth = showNewAccount ? .23f : .30f;
                float friendsX = showNewAccount ? .75f : .35f;
                ClientAccountActionButton(accountRow, F("Add from account ID", "从账号 ID 添加"),
                    showNewAccount ? .50f : .02f, .26f, linkWidth, .56f, () => SelectAccount(false));
                if (BackendClient.Instance.ExternalContactsAllowed)
                    ClientAccountActionButton(accountRow, F("Add from friends", "从好友添加"),
                        friendsX, .26f, linkWidth, .56f, () => SelectAccount(true));
                else
                    ClientText(accountRow, F("Link an account to this client", "为来访者关联账号"),
                        12, showNewAccount ? friendsX : .52f, .26f, showNewAccount ? linkWidth : .45f, .56f, HomeMuted);
            }
            float referenceX = narrow ? .02f : .52f, referenceY = narrow ? .575f : .66f;
            var reference = Field("clients.reference", original?.Reference, referenceX, referenceY, 60);
            InlineError(form, "clients.invalid_name", .02f, nameY, fieldWidth, fieldErrorHeight);
            InlineError(form, "clients.duplicate_reference", referenceX, referenceY, fieldWidth, fieldErrorHeight);
            string dob = original?.DateOfBirth ?? "";
            float dobY = narrow ? .46f : .49f;
            ClientText(form, Localization.Get("clients.dob"), 12, .02f, dobY + fieldHeight, fieldWidth, narrow ? .034f : .05f, HomeMuted);
            Button dateButton = null;
            dateButton = ClientEditorSecondaryButton(form, ClientDateLabel(dob), .02f, dobY, fieldWidth, fieldHeight,
                () => ShowClientDatePicker(_clientDialog.transform, dob, value =>
                {
                    dob = value;
                    dateButton.GetComponentInChildren<TMP_Text>().text = ClientDateLabel(value);
                    fieldChanged(null);
                }));
            InlineError(form, "clients.invalid_dob", .02f, dobY, fieldWidth, fieldErrorHeight);
            var phone = Field("clients.phone", original?.Phone, narrow ? .02f : .52f, narrow ? .345f : dobY, 60);
            float emailY = narrow ? .23f : .32f;
            var email = Field(F("Email *", "邮箱 *"), original?.Email, .02f, emailY, 150);
            InlineError(form, "clients.invalid_email", .02f, emailY, fieldWidth, fieldErrorHeight);
            ClientText(form, Localization.Get("clients.notes"), 12, .02f, narrow ? .17f : .225f, .96f, narrow ? .032f : .05f, HomeMuted);
            var notes = ClientInput(form, original?.Notes ?? "", "", .02f, .03f, .96f, narrow ? .14f : .195f, 2000);
            notes.lineType = TMP_InputField.LineType.MultiLineNewline;
            notes.textComponent.alignment = TextAlignmentOptions.TopLeft;
            var receiverSection = ClientRow(content, "ReportResultReceiver", narrow ? 640 : 390);
            receiverSection.GetComponent<Image>().color = HomeCard;
            ClientText(receiverSection, F("Report result receiver", "报告结果接收人"), 20, .03f, .90f, .94f, .08f, HomeText).fontStyle = FontStyles.Bold;
            var receiver = original?.ReportReceiver;
            // Fixed-size switch inside a full-width, keyboard-accessible click target.
            var toggleRect = ClientRect(receiverSection, "ClientSelfToggle", .03f, .815f, .94f, 0);
            toggleRect.sizeDelta = new Vector2(0, 44);
            var hitArea = toggleRect.gameObject.AddComponent<Image>(); hitArea.color = Color.clear;
            var trackRect = ClientRect(toggleRect, "Track", 0, .5f, 0, 0);
            trackRect.pivot = new Vector2(0, .5f); trackRect.sizeDelta = new Vector2(56, 32);
            var track = trackRect.gameObject.AddComponent<Image>();
            track.sprite = ReceiverSwitchTrack(); track.type = Image.Type.Sliced; track.raycastTarget = false;
            var thumbRect = ClientRect(trackRect, "Thumb", .5f, .5f, 0, 0);
            thumbRect.sizeDelta = new Vector2(26, 26);
            var thumb = thumbRect.gameObject.AddComponent<Image>();
            thumb.sprite = Sandplay.UI.SessionAvatars.Circle(); thumb.color = Color.white; thumb.raycastTarget = false;
            var selfLabel = ClientText(toggleRect, F("Client himself", "来访者本人"), 16, 0, 0, 1, 1, HomeText);
            selfLabel.rectTransform.offsetMin = new Vector2(72, 0);
            selfLabel.rectTransform.offsetMax = new Vector2(-52, 0);
            selfLabel.alignment = TextAlignmentOptions.MidlineLeft;
            selfLabel.raycastTarget = false;
            var switchState = ClientText(toggleRect, "", 12, 1, 0, 0, 1, HomeMuted);
            switchState.rectTransform.pivot = new Vector2(1, .5f);
            switchState.rectTransform.sizeDelta = new Vector2(48, 0);
            switchState.alignment = TextAlignmentOptions.MidlineRight; switchState.raycastTarget = false;
            var selfToggle = toggleRect.gameObject.AddComponent<Toggle>();
            selfToggle.targetGraphic = track; selfToggle.transition = Selectable.Transition.ColorTint;
            var switchColors = selfToggle.colors;
            switchColors.highlightedColor = new Color(1.15f, 1.15f, 1.15f);
            switchColors.selectedColor = new Color(1.15f, 1.15f, 1.15f);
            switchColors.pressedColor = new Color(.8f, .8f, .8f);
            selfToggle.colors = switchColors;
            selfToggle.isOn = receiver?.ClientSelf ?? false;
            Coroutine switchAnimation = null;
            System.Collections.IEnumerator AnimateSwitch(float targetX, Color targetColor)
            {
                float startX = thumbRect.anchoredPosition.x;
                Color startColor = track.color;
                for (float elapsed = 0; elapsed < .16f; elapsed += Time.unscaledDeltaTime)
                {
                    if (thumbRect == null || track == null) yield break;
                    float t = Mathf.SmoothStep(0, 1, elapsed / .16f);
                    thumbRect.anchoredPosition = new Vector2(Mathf.Lerp(startX, targetX, t), 0);
                    track.color = Color.Lerp(startColor, targetColor, t);
                    yield return null;
                }
                if (thumbRect != null) thumbRect.anchoredPosition = new Vector2(targetX, 0);
                if (track != null) track.color = targetColor;
                switchAnimation = null;
            }
            void UpdateSwitch(bool animate)
            {
                float x = selfToggle.isOn ? 12 : -12;
                Color color = selfToggle.isOn ? HomePrimary : HomeIsLight ? new Color(.55f,.62f,.63f) : new Color(.27f,.35f,.38f);
                switchState.text = selfToggle.isOn ? F("On", "开") : F("Off", "关");
                switchState.color = selfToggle.isOn ? HomePrimary : HomeMuted;
                if (switchAnimation != null) StopCoroutine(switchAnimation);
                if (animate && Application.isPlaying) switchAnimation = StartCoroutine(AnimateSwitch(x, color));
                else { thumbRect.anchoredPosition = new Vector2(x, 0); track.color = color; }
            }
            UpdateSwitch(false);
            var receiverHint = ClientText(receiverSection, "", 12, .03f, .69f, .94f, .08f, HomeMuted);
            var receiverFields = ClientRect(receiverSection, "ReceiverFields", .03f, .03f, .94f, .63f);
            float rw = narrow ? 1f : .47f, rh = narrow ? .10f : .19f;
            float receiverErrorHeight = narrow ? .066f : .10f;
            TMP_InputField ReceiverField(string label, string value, float x, float y, int limit, string errorKey)
            {
                ClientText(receiverFields, label, 12, x, y + rh, rw, narrow ? .055f : .12f, HomeMuted);
                InlineError(receiverFields, errorKey, x, y, rw, receiverErrorHeight);
                return ClientInput(receiverFields, value ?? "", "", x, y, rw, rh, limit);
            }
            var receiverName = ReceiverField(F("Receiver name *", "接收人姓名 *"), receiver?.Name, 0, narrow ? .80f : .65f, 100, "clients.invalid_receiver_name");
            var receiverEmail = ReceiverField(F("Receiver email *", "接收人邮箱 *"), receiver?.Email, narrow ? 0 : .53f, narrow ? .56f : .65f, 320, "clients.invalid_receiver_email");
            var receiverPhone = ReceiverField(F("Receiver phone *", "接收人电话 *"), receiver?.Phone, 0, narrow ? .32f : .17f, 100, "clients.invalid_receiver_phone");
            float relationshipX = narrow ? 0 : .53f, relationshipY = narrow ? .08f : .17f;
            ClientText(receiverFields, F("Relationship *", "与来访者关系 *"), 12, relationshipX, relationshipY + rh, rw, narrow ? .055f : .12f, HomeMuted);
            var relationshipRow = ClientRect(receiverFields, "Relationship", relationshipX, relationshipY, rw, rh);
            var relationshipOptions = new[] { F("Select relationship…", "选择关系…"), F("Father", "父亲"), F("Mother", "母亲"), F("Brother", "兄弟"), F("Sister", "姐妹"), F("Guardian", "监护人"), F("Spouse", "配偶"), F("Grandfather", "祖父/外祖父"), F("Grandmother", "祖母/外祖母"), F("Teacher", "老师"), F("Other", "其他") };
            int relationshipIndex = Array.IndexOf(ClientReportReceiver.Relationships, receiver?.Relationship) + 1;
            var relationship = SettingsDropdown(relationshipRow, "ReceiverRelationship", relationshipOptions, relationshipIndex, _ => {}, true);
            InlineError(receiverFields, "clients.invalid_receiver_relationship", relationshipX, relationshipY, rw, receiverErrorHeight);
            var relationshipRect = relationship.GetComponent<RectTransform>();
            relationshipRect.anchorMin = Vector2.zero; relationshipRect.anchorMax = Vector2.one;
            relationshipRect.offsetMin = relationshipRect.offsetMax = Vector2.zero;
            void RefreshReceiver()
            {
                receiverFields.gameObject.SetActive(!selfToggle.isOn);
                receiverHint.text = selfToggle.isOn ? F("Uses the client's email above: ", "使用上方来访者邮箱：") + email.text.Trim()
                    : F("Reports are intended for the receiver below, rather than the client.", "报告接收人为下方指定人员。");
            }
            selfToggle.onValueChanged.AddListener(_ => { UpdateSwitch(true); RefreshReceiver(); });
            email.onValueChanged.AddListener(_ => RefreshReceiver());
            RefreshReceiver();
            var error = ClientText(box, "", 12, .05f, .102f, .90f, .035f, errorColor);
            error.name = "ProfileError";
            ClientReportReceiver ReadReceiver() => new ClientReportReceiver
            {
                ClientSelf = selfToggle.isOn,
                Name = selfToggle.isOn ? "" : receiverName.text.Trim(),
                Email = selfToggle.isOn ? "" : receiverEmail.text.Trim(),
                Phone = selfToggle.isOn ? "" : receiverPhone.text.Trim(),
                Relationship = selfToggle.isOn || relationship.value == 0 ? "" : ClientReportReceiver.Relationships[relationship.value - 1]
            };
            bool showFieldErrors = false;
            string saveFieldError = null;
            TMP_Text RefreshFieldErrors()
            {
                foreach (var label in fieldErrors.Values) label.text = "";
                TMP_Text first = null;
                void Show(string key)
                {
                    var label = fieldErrors[key];
                    label.text = Localization.Get(key);
                    if (first == null) first = label;
                }

                if (!ClientRecord.ValidName(name.text)) Show("clients.invalid_name");
                if (!ClientRecord.ValidBirthDate(dob)) Show("clients.invalid_dob");
                foreach (var key in ReadReceiver().ValidationErrors(email.text.Trim())) Show(key);
                if (saveFieldError != null) Show(saveFieldError);
                error.text = first != null ? first.text : "";
                return first;
            }
            void ScrollToError(TMP_Text label)
            {
                var scroll = content.parent.GetComponent<ScrollRect>();
                Canvas.ForceUpdateCanvases();
                var viewport = scroll.viewport;
                float scrollableHeight = scroll.content.rect.height - viewport.rect.height;
                if (scrollableHeight <= 0f) return;
                var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, label.rectTransform);
                float offset = Mathf.Min(0f, bounds.min.y - viewport.rect.yMin - 8f)
                    + Mathf.Max(0f, bounds.max.y + 52f - viewport.rect.yMax);
                if (offset != 0f)
                    scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition + offset / scrollableHeight);
            }
            fieldChanged = field =>
            {
                if (!showFieldErrors) return;
                if ((field == "reference" && saveFieldError == "clients.duplicate_reference") ||
                    (field == "account" && (saveFieldError == "clients.invalid_account" || saveFieldError == "clients.duplicate_account")))
                    saveFieldError = null;
                RefreshFieldErrors();
            };
            foreach (var input in new[] { name, email, receiverName, receiverEmail, receiverPhone })
                input.onValueChanged.AddListener(_ => fieldChanged(null));
            reference.onValueChanged.AddListener(_ => fieldChanged("reference"));
            selfToggle.onValueChanged.AddListener(_ => fieldChanged(null));
            relationship.onValueChanged.AddListener(_ => fieldChanged(null));

            void ShowSaveFailure(string message)
            {
                if (fieldErrors.ContainsKey(message))
                {
                    saveFieldError = message;
                    ScrollToError(RefreshFieldErrors());
                }
                else error.text = Localization.Get(message);
            }
            var picker = new GameObject("ClientPhotoPicker-" + Guid.NewGuid().ToString("N"))
                .AddComponent<Sandplay.UI.ClientPhotoPicker>();
            picker.transform.SetParent(_clientDialog.transform, false);
            var avatarButton = avatar.gameObject.AddComponent<Button>();
            avatarButton.transition = Selectable.Transition.None;
            avatarButton.onClick.AddListener(() =>
            {
                photoError.text = "";
                if (showFieldErrors) RefreshFieldErrors();
                else error.text = "";
                picker.Pick(bytes =>
                {
                    manualPhoto = true;
                    photoRequest++;
                    photoLoading = false;
                    draftPhoto = bytes;
                    photoChanged = true;
                    SetClientAvatar(avatar, name.text, bytes);
                    RefreshPhotoOverlay();
                }, () =>
                {
                    photoError.text = F("Could not open the photo.", "无法打开照片。");
                    error.text = Localization.Get("clients.photo_error");
                }, Localization.Get("clients.choose_photo"));
            });
            if (!narrow) ClientText(form, F("A valid client email is required. An app account is optional.", "必须填写有效的来访者邮箱。应用账号为选填。"), 12, .52f, .30f, .46f, .10f, HomeMuted);
            ClientEditorSecondaryButton(box, "dialog.cancel", .49f, .035f, .21f, .065f, CloseClientDialog);
            var save = ClientButton(box, "clients.save", .73f, .035f, .22f, .065f, null, true);
            var saveLabel = save.GetComponentInChildren<TMP_Text>();
            var spinner = ClientRect(save.transform, "Spinner", .15f, .5f, 0f, 0f);
            spinner.sizeDelta = new Vector2(14f, 14f);
            var spinnerImage = spinner.gameObject.AddComponent<Image>();
            spinnerImage.sprite = LoadIconRaw("loading");
            spinnerImage.preserveAspect = true;
            spinnerImage.raycastTarget = false;
            spinner.gameObject.AddComponent<Sandplay.UI.LoadingSpinner>();
            spinner.gameObject.SetActive(false);

            ClientRecord pendingClient = null;
            bool savePending = false;
            void SetSavePending(bool pending)
            {
                savePending = pending;
                save.interactable = !pending;
                spinner.gameObject.SetActive(pending);
                saveLabel.text = pending ? Localization.Get("clients.saving") : Localization.Get("clients.save");
                saveLabel.rectTransform.offsetMin = pending ? new Vector2(18f, 0f) : Vector2.zero;
            }
            save.onClick.AddListener(() =>
            {
                if (savePending) return;
                showFieldErrors = true;
                saveFieldError = null;
                var firstError = RefreshFieldErrors();
                if (firstError != null) { ScrollToError(firstError); return; }
                if (photoLoading) { error.text = F("Loading profile photo. Please wait, or remove it to continue.", "正在加载头像，请稍候，或移除头像后继续。"); return; }

                var dialogAtSave = _clientDialog;
                int epoch = LocalAccountStorage.Epoch;
                byte[] photoAtSave = draftPhoto;
                bool replacePhoto = photoChanged;
                pendingClient = new ClientRecord
                {
                    Id = pendingClient?.Id ?? original?.Id, Name = name.text, Reference = reference.text,
                    DateOfBirth = dob, Phone = phone.text.Trim(), Email = email.text.Trim(),
                    Notes = notes.text.Trim(), Archived = original?.Archived ?? false, Account = account,
                    ReportReceiver = ReadReceiver(),
                    AccountPhotoSuppressed = replacePhoto ? photoAtSave == null : original?.AccountPhotoSuppressed ?? false
                };

                bool IsCurrent()
                {
                    if (this == null || dialogAtSave == null || _clientDialog != dialogAtSave) return false;
                    if (epoch == LocalAccountStorage.Epoch) return true;
                    SetSavePending(false);
                    return false;
                }
                void Saved(ClientRecord client)
                {
                    if (!IsCurrent()) return;
                    _selectedClientId = client.Id;
                    _clientSearch = "";
                    _clientSearchInput?.SetTextWithoutNotify("");
                    _includeArchivedClients = client.Archived;
                    CloseClientDialog();
                    RefreshClientsPage();
                    RefreshBoardList();
                }
                void Failed(string message)
                {
                    if (!IsCurrent()) return;
                    SetSavePending(false);
                    ShowSaveFailure(message);
                }
                void SaveProfile()
                {
                    if (!IsCurrent()) return;
                    try { ClientStore.SaveAsync(pendingClient, photoAtSave, replacePhoto, original == null, Saved, Failed); }
                    catch (ArgumentException ex) { Failed(ex.Message); }
                    catch (Exception) { Failed("clients.storage_error"); }
                }
                System.Collections.IEnumerator SaveAfterFrame()
                {
                    // Paint the loading state before a local save can complete synchronously.
                    yield return null;
                    SaveProfile();
                }
                SetSavePending(true);
                if (Application.isPlaying) StartCoroutine(SaveAfterFrame());
                else SaveProfile();
            });
        }

        private Transform ClientDialog(string title, float width, float height)
        {
            CloseClientDialog();
            Canvas.ForceUpdateCanvases();
            _clientDialog = ClientRect(_safeArea.transform, "ClientDialog", 0, 0, 1, 1).gameObject;
            _clientDialog.AddComponent<Sandplay.UI.KeyboardFocusScope>().Configure(true, CloseClientDialog);
            _clientDialog.AddComponent<Image>().color = new Color(0, 0, 0, HomeIsLight ? .42f : .72f);
            Sandplay.UI.DialogBackdrop.Apply(_clientDialog.GetComponent<Image>());
            var card = ClientRect(_clientDialog.transform, "Card", .5f, .5f, 0, 0);
            var available = ((RectTransform)_safeArea.transform).rect.size;
            card.sizeDelta = new Vector2(Mathf.Min(width, available.x - 32), Mathf.Min(height, available.y - 32));
            card.gameObject.AddComponent<Image>().color = HomeCard;
            ApplyHomeRoundedCorners(card.GetComponent<Image>(), 14f);
            var outline = card.gameObject.AddComponent<Outline>();
            outline.effectColor = HomeCardBorder;
            outline.effectDistance = new Vector2(1,-1);
            ClientText(card, title, 24, .05f, .865f, .78f, .10f, HomeText);
            var close = CreateMenuButton(card, "Close", "×", new Vector2(.88f,.89f), new Vector2(.95f,.96f), HomeChromeButton);
            close.GetComponentInChildren<TextMeshProUGUI>().color = HomeText;
            close.onClick.AddListener(CloseClientDialog);
            return card;
        }

        private void CloseClientDialog()
        {
            if (_clientDialog != null)
            {
                _clientDialog.GetComponent<Sandplay.UI.ShortcutKeyCapture>()?.EndSession();
                _clientDialog.SetActive(false);
                if (Application.isPlaying) Destroy(_clientDialog);
                else DestroyImmediate(_clientDialog);
            }
            _clientDialog = null;
        }

        private void ShowClientMessage(string key)
        {
            var box = ClientDialog(Localization.Get("clients.tables"), 540, 260);
            ClientText(box, Localization.Get(key), 16, .05f, .2f, .90f, .60f, HomeText);
        }

        private RectTransform ClientRect(Transform parent, string name, float x, float y, float w, float h)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(x, y);
            rect.anchorMax = new Vector2(x + w, y + h);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        private TMP_Text ClientText(Transform parent, string value, int size, float x, float y, float w, float h, Color color)
        {
            if (IsSecondaryTextColor(color)) size = Mathf.Max(6, size - 2);
            var text = ClientRect(parent, "Text", x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = GetUIFont();
            text.text = value;
            text.fontSize = size;
            text.fontSizeMin = Mathf.Max(6, size - 2);
            text.fontSizeMax = size;
            text.enableAutoSizing = true;
            text.color = color;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.richText = false;
            text.raycastTarget = false;
            return text;
        }

        private bool IsSecondaryTextColor(Color color)
        {
            return SameTextColor(color, HomeMuted) || SameTextColor(color, HomeSidebarMuted);
        }

        private static bool SameTextColor(Color left, Color right)
        {
            const float tolerance = .002f;
            return Mathf.Abs(left.r - right.r) < tolerance &&
                   Mathf.Abs(left.g - right.g) < tolerance &&
                   Mathf.Abs(left.b - right.b) < tolerance &&
                   Mathf.Abs(left.a - right.a) < tolerance;
        }

        private Button ClientButton(Transform parent, string key, float x, float y, float w, float h, Action action, bool primary = false)
        {
            var button = CreateMenuButton(parent, key, Localization.Get(key), new Vector2(x,y), new Vector2(x+w,y+h),
                primary ? HomePrimary : HomeChromeButton);
            ApplyHomeRoundedCorners(button.GetComponent<Image>(), 10f);
            var text = button.GetComponentInChildren<TextMeshProUGUI>();
            text.color = primary ? Color.white : HomeText;
            text.fontSize = 13;
            text.enableAutoSizing = true;
            text.fontSizeMin = 10;
            text.fontSizeMax = 13;
            if (action != null) button.onClick.AddListener(() => action());
            if (key == "report.back" || key == F("Back to notifications", "返回通知中心"))
                Sandplay.UI.RecordSearchGlyph.StyleBackButton(button, HomeText);
            return button;
        }

        private static Sprite _receiverSwitchTrack;
        private static Sprite ReceiverSwitchTrack()
        {
            if (_receiverSwitchTrack != null) return _receiverSwitchTrack;
            var texture = new Texture2D(64, 32, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color[64 * 32];
            for (int y = 0; y < 32; y++) for (int x = 0; x < 64; x++)
            {
                float centerX = Mathf.Clamp(x + .5f, 16, 48);
                float distance = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(centerX, 16));
                pixels[y * 64 + x] = new Color(1, 1, 1, Mathf.Clamp01(16 - distance));
            }
            texture.SetPixels(pixels); texture.Apply();
            _receiverSwitchTrack = Sprite.Create(texture, new Rect(0,0,64,32), Vector2.one * .5f, 100, 0,
                SpriteMeshType.FullRect, new Vector4(16, 16, 16, 16));
            return _receiverSwitchTrack;
        }

        private Button ClientAccountActionButton(Transform parent, string key, float x, float y, float w, float h, Action action)
        {
            var button = ClientButton(parent, key, x, y, w, h, action);
            var image = button.GetComponent<Image>();
            image.color = HomeIsLight ? new Color(.025f, .42f, .39f) : new Color(.035f, .43f, .41f);
            var border = button.gameObject.AddComponent<Outline>();
            border.effectColor = HomeIsLight ? new Color(.015f, .30f, .28f) : new Color(.14f, .67f, .62f);
            border.effectDistance = new Vector2(1, -1);
            var shadow = button.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, .30f);
            shadow.effectDistance = new Vector2(0, -3);
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            label.color = Color.white;
            label.fontStyle = FontStyles.Bold;
            label.fontSize = label.fontSizeMax = 14;
            button.transition = Selectable.Transition.ColorTint;
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.2f, 1.2f, 1.2f);
            colors.selectedColor = new Color(1.12f, 1.12f, 1.12f);
            colors.pressedColor = new Color(.72f, .72f, .72f);
            colors.disabledColor = new Color(.5f, .5f, .5f, .55f);
            colors.fadeDuration = .10f;
            button.colors = colors;
            return button;
        }

        private Button ClientEditorSecondaryButton(Transform parent, string key, float x, float y, float w, float h, Action action)
        {
            var button = ClientButton(parent, key, x, y, w, h, action);
            var image = button.GetComponent<Image>();
            image.color = HomeIsLight ? new Color(.90f,.96f,.95f,1f) : HomeChromeButton;
            var outline = button.gameObject.AddComponent<Outline>();
            outline.effectColor = HomeIsLight ? new Color(.03f,.48f,.46f,.32f) : HomeCardBorder;
            outline.effectDistance = new Vector2(1f,-1f);
            var text = button.GetComponentInChildren<TextMeshProUGUI>();
            if (text != null) text.color = HomeIsLight ? HomePrimary : HomeText;
            return button;
        }

        private TMP_InputField ClientInput(Transform parent, string value, string placeholder,
            float x, float y, float w, float h, int limit)
        {
            var rect = ClientRect(parent, "Input", x,y,w,h);
            rect.gameObject.AddComponent<Image>().color = HomeIsLight ? new Color(.965f,.972f,.97f) : new Color(.045f,.09f,.11f);
            ApplyHomeRoundedCorners(rect.GetComponent<Image>(), 10f);
            var outline = rect.gameObject.AddComponent<Outline>();
            outline.effectColor = HomeCardBorder;
            outline.effectDistance = new Vector2(1,-1);
            var viewport = ClientRect(rect, "Viewport", 0,0,1,1);
            viewport.offsetMin = new Vector2(10,5);
            viewport.offsetMax = new Vector2(-10,-5);
            viewport.gameObject.AddComponent<RectMask2D>();
            var text = ClientText(viewport, "", 15, 0,0,1,1,HomeText);
            text.enableAutoSizing = false;
            text.overflowMode = TextOverflowModes.Overflow;
            var hint = ClientText(viewport, placeholder, 13, 0,0,1,1,HomeMuted);
            var input = rect.gameObject.AddComponent<TMP_InputField>();
            input.textViewport = viewport;
            input.textComponent = text;
            input.placeholder = hint;
            input.characterLimit = limit;
            input.text = value;
            return input;
        }

        private Transform ClientScroll(Transform parent, string name, float x,float y,float w,float h)
        {
            var viewport = ClientRect(parent,name,x,y,w,h);
            viewport.gameObject.AddComponent<Image>().color = HomeIsLight ? new Color(.965f,.972f,.97f,.95f) : new Color(.04f,.08f,.10f,.82f);
            ApplyHomeRoundedCorners(viewport.GetComponent<Image>(), 12f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = ClientRect(viewport,"Content",0,1,1,0);
            content.pivot = new Vector2(.5f,1);
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8;
            layout.padding = new RectOffset(8,16,8,8);
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;
            var track = ClientRect(viewport,"Scrollbar",1,0,0,1);
            track.pivot = new Vector2(1,.5f);
            track.sizeDelta = new Vector2(5,-12);
            track.anchoredPosition = new Vector2(-3,0);
            var handle = ClientRect(track,"Handle",0,0,1,1);
            var handleImage = handle.gameObject.AddComponent<Image>();
            handleImage.color = new Color(.45f,.52f,.64f,.65f);
            var scrollbar = track.gameObject.AddComponent<Scrollbar>();
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = handleImage;
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return content;
        }

        private Transform ClientRow(Transform parent, string name, float height)
        {
            var row = ClientRect(parent,name,0,0,1,0);
            row.gameObject.AddComponent<Image>().color = HomeCard;
            ApplyHomeRoundedCorners(row.GetComponent<Image>(), 12f);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
            return row;
        }

        private void ClearClientChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i).gameObject;
                child.SetActive(false);
                child.transform.SetParent(null, false);
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child);
            }
        }
    }
}
