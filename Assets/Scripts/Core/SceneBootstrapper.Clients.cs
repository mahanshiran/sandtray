using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sandplay.Data;
using Sandplay.UI;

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

        private bool _clientProfileOpen;
        private GameObject _clientDirectoryChrome;
        private Button _clientActiveFilter;
        private bool _compactClientPage;

        private void BuildClientsPage()
        {
            _clientProfileOpen = false;
            _clientsPage = CreateHomePrimaryPage("ClientsPage");
            var page = _clientsPage.transform;
            var chrome = ClientRect(page, "DirectoryControls", 0, 0, 1, 1);
            _clientDirectoryChrome = chrome.gameObject;
            var heading = AddHomePageTitle(chrome, Localization.Get("clients.title"), Vector2.zero, Vector2.one);
            _clientStatus = ClientText(chrome, "", 14, 0, 0, 0, 0, HomeMuted);
            var create = ClientButton(chrome, "clients.new", 0, 0, 0, 0, () => ShowClientEditor(null), true);
            StyleWorkspaceAction(create, true);
            var settings = WorkspaceSettings(chrome);
            var chats = BuildClientChatShortcut(chrome, "ClientChats", () => ShowHomeSection("chats"), showUnread: true);
            _clientSearchInput = ClientInput(chrome, _clientSearch, Localization.Get("clients.search"), 0, 0, 0, 0, 100);
            _clientSearchInput.onValueChanged.AddListener(value => { _clientSearch = value; RefreshClientList(); });
            StyleWorkspaceCard(_clientSearchInput.GetComponent<Image>());
            var archiveFilters = CreateWorkspaceFilterRow(chrome, "ClientArchiveFilters", 0, 0, 1, 1);
            _clientActiveFilter = CreateWorkspaceFilterChip(archiveFilters, F("Active", "在访"), F("Active", "在访"),
                () => SetClientArchiveFilter(false), !_includeArchivedClients);
            _clientArchivedToggleButton = CreateWorkspaceFilterChip(archiveFilters, "clients.archived", Localization.Get("clients.archived"),
                () => SetClientArchiveFilter(true), _includeArchivedClients);
            _clientList = ClientScroll(chrome, "ClientList", 0, 0, 1, 1);
            _clientList.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(3, 10, 4, 8);
            _clientList.parent.GetComponent<Image>().color = Color.clear;
            _clientDetail = ClientRect(page, "ClientDetail", 0, 0, 1, 1);
            StyleWorkspaceCard(_clientDetail.gameObject.AddComponent<Image>());
            var sync = BuildPersonalClientSyncControls(chrome, out var syncStatus, out var pullToSync);
            UseMobileList(_clientList, pullToSync, layout: mobile => RenderClientSyncAction(sync, mobile), layoutRoot: page);
            WorkspaceLayout.Track(page, size =>
            {
                bool compact = WorkspaceLayout.Compact(size);
                bool modeChanged = _compactClientPage != compact;
                _compactClientPage = compact;
                float left = compact ? 1 : .35f;
                float unit = compact ? WorkspaceLayout.PhoneUnit(size) : 1;
                chats.gameObject.SetActive(CanShowChats);
                WorkspaceLayout.Top(heading.transform, 0, 1, 0, 48 * unit, 0, compact ? 206 * unit : 356);
                settings.gameObject.SetActive(compact);
                WorkspaceLayout.Top(settings.transform, 1, 1, 1, 44 * unit, -44 * unit);
                WorkspaceLayout.Top(chats.transform, 1, 1, 1, 44 * unit, compact ? -94 * unit : -44, compact ? 50 * unit : 0);
                WorkspaceLayout.Top(create.transform, compact ? 0 : 1, 1, compact ? 55 * unit : 1,
                    46 * unit, compact ? 0 : -222, compact ? 0 : 52);
                WorkspaceLayout.Top(sync.transform, 1, 1, 1, 44 * unit,
                    compact ? -202 * unit : -354, compact ? 100 * unit : 234);
                WorkspaceLayout.Top(syncStatus.transform, 0, compact ? 1 : left, compact ? 105 * unit : 49,
                    30 * unit, 0, compact ? 0 : 8);
                WorkspaceLayout.Top(_clientSearchInput.transform, 0, left, compact ? 141 * unit : 88,
                    46 * unit, 0, compact ? 0 : 8);
                float filterTop = compact ? 195 * unit : 142;
                WorkspaceLayout.Top(archiveFilters, 0, left, filterTop, 44 * unit, 0, compact ? 0 : 8);
                WorkspaceLayout.Body(_clientList.parent, 0, left, filterTop + 52 * unit, 20, 0, compact ? 0 : 8);
                WorkspaceLayout.Body(_clientDetail, compact ? 0 : left, 1, compact ? 0 : 57, 0, compact ? 0 : 12);
                WorkspaceLayout.Top(_clientStatus.transform, 0, left, Mathf.Max(0, size.y - 20), 20);
                UpdateClientDirectoryVisibility();
                if (modeChanged && _clientsPage.activeInHierarchy && CanUsePersonalClientDirectory && !_independentOrganizationClientMode)
                    RefreshClientDetail();
            });
            _homePages["clients"] = _clientsPage;
        }

        private void SetClientArchiveFilter(bool archived)
        {
            if (_includeArchivedClients == archived) return;
            _includeArchivedClients = archived;
            _selectedClientId = "";
            _clientProfileOpen = false;
            RefreshClientsPage();
        }

        private void UpdateClientDirectoryVisibility()
        {
            bool showProfile = _compactClientPage && _clientProfileOpen && !string.IsNullOrEmpty(_selectedClientId);
            _clientDirectoryChrome.SetActive(!showProfile);
            _clientDetail.gameObject.SetActive(!_compactClientPage || showProfile);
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
                StyleWorkspaceFilterChip(_clientActiveFilter, !_includeArchivedClients);
                StyleWorkspaceFilterChip(_clientArchivedToggleButton, _includeArchivedClients);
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
                    foreach(var table in manager.GetSavedSessions(includeArchived:true, includeScheduledReviews:true).Where(t=>t.ClientId==client.Id))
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
            StyleWorkspaceAction(cancel);
            StyleWorkspaceAction(confirm, true);
            confirm.GetComponent<Image>().color = WorkspaceDanger;
        }

        private void ShowClientActions(ClientRecord client)
        {
            var box = ClientDialog(client.Name, 460, 310);
            var archive = ClientButton(box, client.Archived ? "clients.restore" : "clients.archive", .06f, .52f, .88f, .19f, () =>
            {
                try
                {
                    client.Archived = !client.Archived;
                    ClientStore.Save(client);
                    CloseClientDialog();
                    _includeArchivedClients = client.Archived;
                    RefreshClientsPage();
                }
                catch (Exception) { _clientStatus.text = Localization.Get("clients.storage_error"); }
            });
            StyleWorkspaceAction(archive);
            var delete = ClientButton(box, F("Delete client", "删除来访者"), .06f, .26f, .88f, .19f,
                () => ConfirmDeleteClient(client));
            StyleWorkspaceAction(delete);
            delete.GetComponentInChildren<TMP_Text>().color = WorkspaceDanger;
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
                foreach (var client in clients.Where(c => c.Archived == _includeArchivedClients)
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
            var row = ClientRow(_clientList, "Client", 76 * WorkspaceTouchScale);
            bool selected = _selectedClientId == id;
            StyleWorkspaceCard(row.GetComponent<Image>(), selected ? WorkspaceSelection : WorkspaceCard);
            var button = row.gameObject.AddComponent<Button>();
            button.onClick.AddListener(() =>
            {
                _selectedClientId = id;
                _clientProfileOpen = true;
                _clientReportsTab = false; _clientReplaysTab = false;
                RefreshClientsPage();
            });
            RenderClientRecordAvatar(row, client, .035f, .19f, .15f, .62f, null, circular: true);
            var name = ClientText(row, client?.Name ?? Localization.Get("clients.unassigned"), 19,
                .22f, .47f, .64f, .46f, EntryInk);
            name.fontStyle = FontStyles.Bold;
            name.enableWordWrapping = false;
            var chevron = ClientText(row, "›", 23, .88f, .16f, .09f, .68f, HomeMuted);
            chevron.alignment = TextAlignmentOptions.Center;
            string detail = client?.Archived == true ? Localization.Get("clients.archived") + " · " : "";
            if (!string.IsNullOrEmpty(client?.Reference)) detail += client.Reference + " · ";
            detail += Localization.Get("clients.counts", tables.Count, tables.Sum(t => t.ReportCount));
            ClientText(row, detail, 14, .22f, .13f, .66f, .34f, HomeMuted);
        }

        private void RefreshClientDetail()
        {
            ClearClientChildren(_clientDetail);
            var client = ClientStore.GetAll().Find(c => c.Id == _selectedClientId);
            if (client == null)
            {
                _selectedClientId = "";
                _clientProfileOpen = false;
            }
            UpdateClientDirectoryVisibility();
            // Do not expose unassigned tables from the client workspace.
            var tables = client == null ? new List<SessionListEntry>() : ClientTables(_selectedClientId);
            if (client == null)
            {
                var title = ClientText(_clientDetail, F("Select a client", "请选择来访者"), 24,
                    .06f, .865f, .88f, .11f, EntryInk);
                title.fontStyle = FontStyles.Bold;
                title.alignment = TextAlignmentOptions.Center;
                var icon = ClientRect(_clientDetail, "EmptyClientIcon", .46f, .54f, .08f, .10f);
                AddHomeIconGraphic(icon, "join", Vector2.zero, Vector2.one, HomeMuted);
                var emptyPrompt = ClientText(_clientDetail,
                    F("Select a client to view boards, reports, and replays.", "选择后查看沙盘、报告和回放。"),
                    16, .08f, .40f, .84f, .10f, HomeMuted);
                emptyPrompt.alignment = TextAlignmentOptions.Center;
                return;
            }
            float inset = _compactClientPage ? 14 : 18;
            float tabsTop = RenderClientHeader(client, inset);
            var tablesTab = ClientButton(_clientDetail, "clients.tables", 0, 0, 0, 0,
                () => { _clientReportsTab = false; _clientReplaysTab = false; RefreshClientDetail(); });
            var reportsTab = ClientButton(_clientDetail, "clients.reports", 0, 0, 0, 0,
                () => { _clientReportsTab = true; _clientReplaysTab = false; RefreshClientDetail(); });
            var replaysTab = ClientButton(_clientDetail, F("Replays", "回放"), 0, 0, 0, 0,
                () => { _clientReportsTab = false; _clientReplaysTab = true; RefreshClientDetail(); });
            WorkspaceLayout.Top(tablesTab.transform, 0, 1f / 3, tabsTop, 42, inset, 0);
            WorkspaceLayout.Top(reportsTab.transform, 1f / 3, 2f / 3, tabsTop, 42);
            WorkspaceLayout.Top(replaysTab.transform, 2f / 3, 1, tabsTop, 42, 0, inset);
            StyleContentTab(replaysTab, _clientReplaysTab);
            StyleContentTab(tablesTab, !_clientReportsTab && !_clientReplaysTab);
            StyleContentTab(reportsTab, _clientReportsTab);
            float historyTop = tabsTop + 50;
            if (!_clientReplaysTab && !client.Archived)
            {
                bool reports = _clientReportsTab;
                var create = ClientButton(_clientDetail, reports ? F("+ New report", "+ 新建报告") : "clients.new_table",
                    0, 0, 0, 0, () => { if (reports) NewClientReport(client.Id); else CreateClientTable(client.Id); }, true);
                StyleWorkspaceAction(create, true);
                WorkspaceLayout.Top(create.transform, 0, 1, historyTop, 42, inset, inset);
                historyTop += 50;
            }
            if (_clientReportsTab && client.Account?.UserId > 0 && client.Account.Backend == BackendClient.BaseUrl)
            {
                var liveReports = WorkspaceAction(_clientDetail, F("View pending and completed reports", "查看待完成及已完成的报告"),
                    () => OpenClientReportWork(client));
                WorkspaceLayout.Top(liveReports.transform, 0, 1, historyTop, 42, inset, inset);
                historyTop += 50;
            }
            var content = ClientScroll(_clientDetail, "TablesAndReports", 0, 0, 1, 1);
            WorkspaceLayout.Body(content.parent, 0, 1, historyTop, 12, inset, inset);
            content.parent.GetComponent<Image>().color = Color.clear;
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
            var row = ClientRow(content, "Table", 82);
            StyleWorkspaceCard(row.GetComponent<Image>());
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
            var reports = ClientButton(row, "board.reports", .66f, .21f, .20f, .58f,
                () => ShowReportsPanel(table.SessionName));
            StyleWorkspaceAction(reports);
            var more = ClientButton(row, "", .88f, .21f, .11f, .58f,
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
            if (original == null) { WithLocalCreation(() => WithAccess("clients.manage", StartNewClientSetup, false, false)); return; }
            ShowAuthorizedClientEditor(original);
        }

        private void StartNewClientSetup()
        {
            var store = ClientStore;
            List<ClientAccountLink> pending;
            try { pending = store.PendingNewClientAccounts(); }
            catch (Exception) { ShowClientMessage("clients.storage_error"); return; }
            ShowNewClientAccount(null, person =>
            {
                var account = LinkClientAccount(person);
                bool recoverable = true;
                try { store.RememberNewClientAccount(account); }
                catch (Exception) { recoverable = false; }
                ShowAuthorizedClientEditor(null, account, recoverable);
            }, pending);
        }

        private static ClientAccountLink LinkClientAccount(FriendPerson person) => new ClientAccountLink
        {
            UserId = person.id,
            IdentityCode = person.code,
            AccountCode = string.IsNullOrWhiteSpace(person.friend_code) ? person.code : person.friend_code,
            DisplayName = person.name,
            Backend = BackendClient.BaseUrl,
        };

        private void ShowAuthorizedClientEditor(ClientRecord original, ClientAccountLink createdAccount = null, bool recoverable = true)
        {
            string defaultReference;
            try { defaultReference = original == null ? ClientStore.SuggestReference() : original.Reference; }
            catch (Exception) { ShowClientMessage("clients.storage_error"); return; }
            var box = WorkspaceDialog(Localization.Get("clients.profile"), 780, 740, fullPage: true);
            box.gameObject.AddComponent<FriendViewLifetime>().Released=PersonalClientSyncClient.Instance.PauseForClientEdit();
            var safeSize = ((RectTransform)_safeArea.transform).rect.size;
            float headerTop = WorkspaceLayout.Compact(safeSize) ? 14 : 8;
            const float headerHeight = 40;
            float formTop = headerTop + headerHeight + 8;
            var heading = box.GetComponentInChildren<TMP_Text>();
            heading.enableWordWrapping = false;
            WorkspaceLayout.Top(heading.transform, .05f, 1, headerTop, headerHeight, insetRight: 64);
            WorkspaceLayout.Top(box.Find("Close"), 1, 1, headerTop, headerHeight, -56, 12);

            var content = ClientScroll(box, "ProfileForm", .05f, .14f, .90f, .86f);
            ((RectTransform)content.parent).offsetMax = new Vector2(0, -formTop);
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
            var account = original?.Account ?? createdAccount;
            Transform accountRow = null;
            TMP_Text accountSummary = null;
            void RefreshAccountSummary()
            {
                if (accountSummary == null) return;
                string identity = account == null ? "" : string.Join(" · ", new[] { account.DisplayName, account.AccountCode }
                    .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct());
                accountSummary.text = identity.Length == 0 ? F("Link an account", "关联账号")
                    : Localization.Get("clients.linked_account", identity);
            }
            if (original != null && original.Account == null)
            {
                accountRow = ClientRow(content, "AccountLink", narrow ? 244 : 119);
                accountSummary = ClientText(accountRow, "", 16, .04f, .78f, .92f, .18f, EntryInk);
                accountSummary.fontStyle = FontStyles.Bold;
                if (narrow) WorkspaceLayout.Top(accountSummary.transform, .04f, .96f, 8, 30);
                RefreshAccountSummary();
                var accountImage = accountRow.GetComponent<Image>();
                accountImage.color = HomeCard;
                ApplyHomeRoundedCorners(accountImage, 10f);
                var accountBorder = accountRow.gameObject.AddComponent<Outline>();
                accountBorder.effectColor = HomeCardBorder;
                accountBorder.effectDistance = new Vector2(1f, -1f);
                var accountError = InlineError(accountRow, "clients.invalid_account", .02f, .23f, .96f, .20f);
                if (narrow) WorkspaceLayout.Top(accountError.transform, .04f, .96f, 209, 28);
                fieldErrors.Add("clients.duplicate_account", accountError);
            }
            var refreshLogin = AddClientAccountLogin(content, _clientDialog, narrow);
            refreshLogin(account);
            float formHeight = narrow ? 803 : 520;
            var form = ClientRow(content, "Fields", formHeight);
            form.GetComponent<Image>().color = Color.clear;
            float fieldWidth = narrow ? .96f : .46f;
            float fieldHeight = (narrow ? 47f : 43f) / formHeight;
            float labelHeight = 20f / formHeight;
            float fieldErrorHeight = 22f / formHeight;
            float rowStep = (narrow ? 89f : 86f) / formHeight;
            Action<string> fieldChanged = _ => {};
            TMP_InputField Field(string key, string value, float x, float y, int limit)
            {
                ClientText(form, Localization.Get(key), 12, x, y + fieldHeight, fieldWidth, labelHeight, HomeMuted);
                var input = ClientInput(form, value ?? "", "", x, y, fieldWidth, fieldHeight, limit);
                input.name = key;
                if (narrow) StyleReportInput(input);
                return input;
            }
            string accountName = createdAccount?.DisplayName?.Trim() ?? "";
            string suggestedEmail = ClientReportReceiver.ValidEmail(accountName) ? accountName : "";
            string suggestedName = suggestedEmail.Length > 0 ? suggestedEmail.Substring(0, suggestedEmail.LastIndexOf('@')) : accountName;
            float nameY = 1f - (narrow ? 169f : 175f) / formHeight;
            var name = Field("clients.name", original?.Name ?? suggestedName, .02f, nameY, 100);
            byte[] draftPhoto = null;
            bool photoChanged = false;
            var avatar = original == null ? ClientAvatar(form, name.text, null, .42f, .82f, .16f, .16f)
                : RenderClientRecordAvatar(form, original, .42f, .82f, .16f, .16f, null, circular: false);
            if (narrow) WorkspaceLayout.Top(avatar.parent, .5f, .5f, 16, 64, -32, -32);
            bool manualPhoto = !string.IsNullOrEmpty(original?.PhotoFile) || original?.AccountPhotoSuppressed == true;
            bool photoLoading = false;
            int photoRequest = 0;
            var editorDialog = _clientDialog;
            int editorEpoch = LocalAccountStorage.Epoch;
            Button removePhoto = null;
            void RefreshPhotoOverlay()
            {
                bool hasPhoto = photoChanged ? draftPhoto != null : !string.IsNullOrEmpty(original?.PhotoFile);
                SetClientPhotoOverlay(avatar, hasPhoto);
                if (removePhoto != null) removePhoto.gameObject.SetActive(hasPhoto || photoLoading);
            }
            var photoError = ClientText(form, "", 11, .04f, .788f, .92f, .031f, errorColor);
            photoError.alignment = TextAlignmentOptions.Midline;
            if (narrow) WorkspaceLayout.Top(photoError.transform, .02f, .98f, 82, 18);
            removePhoto = ClientEditorSecondaryButton(form, "clients.remove_photo", .63f, .865f, .31f, .053f, () =>
            {
                manualPhoto = true;
                photoRequest++;
                photoLoading = false;
                draftPhoto = null;
                photoChanged = true;
                photoError.text = "";
                SetClientAvatar(avatar, name.text, null);
                RefreshPhotoOverlay();
            });
            if (narrow) WorkspaceLayout.Top(removePhoto.transform, .64f, .98f, 29, 40);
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
                RefreshPhotoOverlay();
                Sandplay.UI.AccountAvatar.LoadPublicPhoto(person.avatar_url, bytes =>
                {
                    if (this == null || editorDialog == null || _clientDialog != editorDialog ||
                        editorEpoch != LocalAccountStorage.Epoch || request != photoRequest || manualPhoto) return;
                    photoLoading = false;
                    RefreshPhotoOverlay();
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
            void ApplyLinkedAccount(FriendPerson person)
            {
                account = LinkClientAccount(person);
                if (string.IsNullOrWhiteSpace(name.text)) name.text = person.name ?? "";
                ImportAccountPhoto(person);
                RefreshAccountSummary();
                refreshLogin(account);
                fieldChanged("account");
            }
            if (accountRow != null)
            {
                int index = 0;
                void LinkAction(string title, float x, float width, Action action)
                {
                    var button = ClientAccountActionButton(accountRow, title, x, .26f, width, .47f, action);
                    if (narrow) WorkspaceLayout.Top(button.transform, .04f, .96f, 43 + index * 54, 46);
                    index++;
                }
                bool showNewAccount = BackendClient.Instance.IsTherapistAccount;
                if (showNewAccount)
                    LinkAction(F("+ New account", "+ 新建账号"), .02f, .40f,
                        () => ShowNewClientAccount(_clientDialog.transform, ApplyLinkedAccount));
                LinkAction(F("Add from account ID", "从账号 ID 添加"), showNewAccount ? .44f : .02f, .26f,
                    () => ShowClientAccountPicker(_clientDialog.transform, false, ApplyLinkedAccount));
                if (BackendClient.Instance.ExternalContactsAllowed)
                    LinkAction(F("Add from friends", "从好友添加"), showNewAccount ? .72f : .30f, .26f,
                        () => ShowClientAccountPicker(_clientDialog.transform, true, ApplyLinkedAccount));
            }
            float referenceX = narrow ? .02f : .52f, referenceY = narrow ? nameY - rowStep : nameY;
            var reference = Field("clients.reference", defaultReference, referenceX, referenceY, 60);
            InlineError(form, "clients.invalid_name", .02f, nameY, fieldWidth, fieldErrorHeight);
            InlineError(form, "clients.duplicate_reference", referenceX, referenceY, fieldWidth, fieldErrorHeight);
            string dob = original?.DateOfBirth ?? "";
            float dobY = referenceY - rowStep;
            ClientText(form, Localization.Get("clients.dob"), 12, .02f, dobY + fieldHeight, fieldWidth, labelHeight, HomeMuted);
            Button dateButton = null;
            dateButton = ClientEditorSecondaryButton(form, ClientDateLabel(dob), .02f, dobY, fieldWidth, fieldHeight,
                () => ShowClientDatePicker(_clientDialog.transform, dob, value =>
                {
                    dob = value;
                    dateButton.GetComponentInChildren<TMP_Text>().text = ClientDateLabel(value);
                    fieldChanged(null);
                }));
            InlineError(form, "clients.invalid_dob", .02f, dobY, fieldWidth, fieldErrorHeight);
            float genderY = narrow ? dobY - rowStep : dobY;
            float genderX = narrow ? .02f : .52f;
            ClientText(form, Localization.Get("clients.gender"), 12, genderX, genderY + fieldHeight, fieldWidth, labelHeight, HomeMuted);
            var genderRow = ClientRect(form, "Gender", genderX, genderY, fieldWidth, fieldHeight);
            var genders = new[] { "", "male", "female" };
            var genderOptions = new[] { Localization.Get("clients.gender_select"), ClientGenderLabel("male"), ClientGenderLabel("female") };
            var gender = SettingsDropdown(genderRow, "GenderDropdown", genderOptions, Mathf.Max(0, Array.IndexOf(genders, original?.Gender)), null, true);
            var genderRect = (RectTransform)gender.transform;
            genderRect.anchorMin = Vector2.zero;
            genderRect.anchorMax = Vector2.one;
            genderRect.offsetMin = genderRect.offsetMax = Vector2.zero;
            float emailY = genderY - rowStep;
            var email = Field("clients.email_required", original == null ? suggestedEmail : original.Email, .02f, emailY, 320);
            email.contentType = TMP_InputField.ContentType.EmailAddress;
            InlineError(form, "clients.invalid_email", .02f, emailY, fieldWidth, fieldErrorHeight);
            float phoneY = narrow ? emailY - rowStep : emailY;
            var phone = Field("clients.phone", original?.Phone, narrow ? .02f : .52f, phoneY, 60);
            float notesTop = phoneY - fieldErrorHeight - labelHeight;
            float notesHeight = (narrow ? 132f : 115f) / formHeight;
            ClientText(form, Localization.Get("clients.notes"), 12, .02f, notesTop, .96f, labelHeight, HomeMuted);
            var notes = ClientInput(form, original?.Notes ?? "", "", .02f, notesTop - notesHeight, .96f, notesHeight, 2000);
            notes.lineType = TMP_InputField.LineType.MultiLineNewline;
            notes.textComponent.alignment = TextAlignmentOptions.TopLeft;
            var receiverSection = ClientRow(content, "ReportResultReceiver", narrow ? 680 : 430);
            receiverSection.GetComponent<Image>().color = HomeCard;
            ClientText(receiverSection, F("Report result receiver", "报告结果接收人"), 20, .03f, .90f, .94f, .08f, HomeText).fontStyle = FontStyles.Bold;
            var receiver = original?.ReportReceiver;
            // Fixed-size switch inside a full-width, keyboard-accessible click target.
            var toggleRect = ClientRect(receiverSection, "ClientSelfToggle", .03f, .825f, .94f, 0);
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
            var includeClientRow = ClientRect(receiverSection, "IncludeClientRecipient", .03f, .685f, .94f, .075f);
            var includeClient = ReportRecipientCheckbox(includeClientRow, receiver?.IncludeClient ?? false);
            var includeLabel = ClientText(includeClientRow, Localization.Get("report.include_client"), 13, 0, 0, 1, 1, HomeText);
            includeLabel.rectTransform.offsetMin = new Vector2(38, 0);
            includeLabel.raycastTarget = false;
            var receiverHint = ClientText(receiverSection, "", 12, .03f, .61f, .94f, .065f, HomeMuted);
            var receiverFields = ClientRect(receiverSection, "ReceiverFields", .03f, .03f, .94f, .57f);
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
                includeClientRow.gameObject.SetActive(!selfToggle.isOn);
                receiverHint.text = selfToggle.isOn ? F("Uses the client's email above: ", "使用上方来访者邮箱：") + email.text.Trim()
                    : includeClient.isOn ? Localization.Get("report.receiver_both")
                    : F("Reports are intended for the receiver below, rather than the client.", "报告接收人为下方指定人员。");
            }
            selfToggle.onValueChanged.AddListener(_ => { UpdateSwitch(true); RefreshReceiver(); });
            includeClient.onValueChanged.AddListener(_ => RefreshReceiver());
            email.onValueChanged.AddListener(_ => RefreshReceiver());
            RefreshReceiver();
            var error = ClientText(box, recoverable ? "" : Localization.Get("clients.account_draft_error"),
                12, .05f, .102f, .90f, .035f, errorColor);
            error.name = "ProfileError";
            ClientReportReceiver ReadReceiver() => new ClientReportReceiver
            {
                ClientSelf = selfToggle.isOn,
                IncludeClient = !selfToggle.isOn && includeClient.isOn,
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
            string closeLabel = createdAccount != null && recoverable ? "clients.finish_later" : "dialog.cancel";
            var cancel = ClientEditorSecondaryButton(box, closeLabel, .49f, .035f, .21f, .065f, CloseClientDialog);
            var save = ClientButton(box, "clients.save", .73f, .035f, .22f, .065f, null, true);
            StyleWorkspaceAction(save, true);
            if (narrow)
            {
                float touch = 48 * WorkspaceTouchScale;
                _clientDialog.AddComponent<KeyboardAwareLayout>().Configure(null, (size, keyboard) =>
                {
                    WorkspaceLayout.Body(content.parent, 0, 1, formTop, keyboard + touch + 36, 14, 14);
                    WorkspaceLayout.Bottom(cancel.transform, 0, .5f, 14 + keyboard, touch, 16, 5);
                    WorkspaceLayout.Bottom(save.transform, .5f, 1, 14 + keyboard, touch, 5, 16);
                });
            }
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
                var storeAtSave = ClientStore;
                int epoch = LocalAccountStorage.Epoch;
                byte[] photoAtSave = draftPhoto;
                bool replacePhoto = photoChanged;
                pendingClient = new ClientRecord
                {
                    Id = pendingClient?.Id ?? original?.Id, Name = name.text, Reference = reference.text,
                    DateOfBirth = dob, Gender = genders[gender.value], Phone = phone.text.Trim(), Email = email.text.Trim(),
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
                    if (createdAccount != null)
                    {
                        try { storeAtSave.CompleteNewClientAccount(createdAccount); }
                        catch (Exception ex) { Debug.LogWarning("[Clients] Could not clear the account draft: " + ex.GetType().Name); }
                    }
                    if (!IsCurrent()) return;
                    _selectedClientId = client.Id;
                    _clientProfileOpen = true;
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
                    try { storeAtSave.SaveAsync(pendingClient, photoAtSave, replacePhoto, original == null, Saved, Failed); }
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

        private Transform ClientDialog(string title, float width, float height) =>
            WorkspaceDialog(title, width, height, fullPage: false);

        private Transform WorkspaceDialog(string title, float width, float height, bool fullPage, bool centerOnPhone = false)
        {
            CloseClientDialog();
            Canvas.ForceUpdateCanvases();
            _clientDialog = ClientRect(_safeArea.transform, "ClientDialog", 0, 0, 1, 1).gameObject;
            _clientDialog.AddComponent<Sandplay.UI.KeyboardFocusScope>().Configure(true, CloseClientDialog);
            _clientDialog.AddComponent<Image>().color = new Color(0, 0, 0, HomeIsLight ? .42f : .72f);
            Sandplay.UI.DialogBackdrop.Apply(_clientDialog.GetComponent<Image>());
            var card = ClientRect(_clientDialog.transform, "Card", .5f, .5f, 0, 0);
            PlaceWorkspaceDialog(card, width, height, fullPage, centerOnPhone);
            StyleWorkspaceCard(card.gameObject.AddComponent<Image>());
            var heading = ClientText(card, title, 25, .05f, .865f, .78f, .105f, EntryInk);
            heading.fontStyle = FontStyles.Bold;
            var close = CreateMenuButton(card, "Close", "×", Vector2.zero, Vector2.one, WorkspaceCard);
            WorkspaceLayout.Top(close.transform, 1, 1, 17, 44, -56, 12);
            close.GetComponentInChildren<TextMeshProUGUI>().color = EntryInk;
            close.onClick.AddListener(CloseClientDialog);
            if (CompactWorkspace)
            {
                heading.fontSizeMin = 16;
                heading.fontSizeMax = 21;
                heading.enableWordWrapping = false;
                WorkspaceLayout.Top(heading.transform, 0, 1, centerOnPhone ? 10 : 15, 44, 18, 62);
                WorkspaceLayout.Top(close.transform, 1, 1, centerOnPhone ? 10 : 15, 44, -56, 10);
            }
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
            var border = button.GetComponent<Outline>() ?? button.gameObject.AddComponent<Outline>();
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
            var outline = button.GetComponent<Outline>() ?? button.gameObject.AddComponent<Outline>();
            outline.effectColor = HomeIsLight ? new Color(.03f,.48f,.46f,.32f) : DarkActionStyle.Border;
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
            var input = RuntimeTextInput.Add(rect, viewport, text, hint);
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
