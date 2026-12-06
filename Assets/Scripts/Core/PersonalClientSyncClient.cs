using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sandplay.Data;
using UnityEngine;

namespace Sandplay.Core
{
    // Durable local records are the offline queue; the acknowledged server copy is the merge baseline.
    public sealed class PersonalClientSyncClient : MonoBehaviour
    {
        static PersonalClientSyncClient instance;
        public static PersonalClientSyncClient Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = new GameObject("PersonalClientSync").AddComponent<PersonalClientSyncClient>();
                    if (Application.isPlaying) DontDestroyOnLoad(instance.gameObject);
                }
                return instance;
            }
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] static void StartSync() { var client = Instance; }
        public sealed class Conflict { public PersonalClientSyncItem local, remote; public string id; }
        public readonly List<Conflict> Conflicts = new List<Conflict>();
        public event Action Changed;
        public string Status { get; private set; } = "";
        public bool Busy { get; private set; }
        int user, epoch = -1, generation;
        string token = "", statePath;
        float next;
        bool checkedLegacy;
        int editHolds, editScope;
        public Action PauseForClientEdit()
        {
            int scope = editScope; editHolds++;
            return () => { if (scope == editScope) { editHolds = Math.Max(0, editHolds - 1); next = 0; } };
        }
        void OnEnable() { ClientRecordStore.LocalChanged += LocalChanged; }
        void OnDisable() { ClientRecordStore.LocalChanged -= LocalChanged; }
        void LocalChanged() { next = 0; Status = Text("Client changes waiting to sync.", "来访者更改等待同步。"); Notify(); }
        ClientRecordStore store;
        PersonalClientSyncState state;
        readonly Dictionary<string, PersonalClientSyncItem> remote = new Dictionary<string, PersonalClientSyncItem>();
        bool Ready => BackendClient.Instance.IsLoggedIn && BackendClient.Instance.UserType == "psychologist" &&
            BackendClient.Instance.UserId > 0 && !LocalAccountStorage.RequiresRestart && LocalAccountStorage.IsIsolated &&
            SessionManager.Instance != null && SessionManager.Instance.WorkspaceIsCurrent;
        string Text(string en, string zh) => FriendsClient.Text(en, zh);
        void Update()
        {
            var backend = BackendClient.Instance;
            if (user != backend.UserId || token != backend.AccessToken || epoch != LocalAccountStorage.Epoch)
            {
                generation++; editScope++; editHolds=0; Busy = false; user = backend.UserId; token = backend.AccessToken; epoch = LocalAccountStorage.Epoch;
                state = null; store = null; checkedLegacy = false; remote.Clear(); Conflicts.Clear(); Status = ""; next = 0; Changed?.Invoke();
            }
            if (!Ready)
            {
                if (Busy) { generation++; Busy=false; store=null; state=null; next=0; Conflicts.Clear(); }
                if (backend.IsLoggedIn && backend.UserType == "psychologist" && !LocalAccountStorage.RequiresRestart && !LocalAccountStorage.IsIsolated)
                {
                    if (!checkedLegacy && backend.UserId > 0 && SessionManager.Instance != null &&
                        SessionManager.Instance.WorkspaceIsCurrent && !SessionManager.Instance.HasOpenBoard &&
                        (NetworkBootstrapper.Instance == null || !NetworkBootstrapper.Instance.IsOnline))
                    {
                        checkedLegacy = true;
                        try
                        {
                            var migration = new LocalOwnershipMigration(Application.persistentDataPath, BackendClient.BaseUrl, backend.UserId,
                                () => backend.IsLoggedIn && backend.UserId == user);
                            if (migration.Preview().Files.Length == 0)
                            { LocalAccountStorage.ActivateEmptyWorkspace(); return; }
                        }
                        catch (Exception) { /* Existing/recovery data must be reviewed, never automatically claimed. */ }
                    }
                    string message = Text("Choose Sync now to confirm ownership of existing records before cloud sync.", "请选择立即同步，确认现有记录归属后启用云同步。");
                    if (Status != message) { Status = message; Notify(); }
                }
                return;
            }
            if (!Busy && Time.unscaledTime >= next) Refresh();
        }
        bool Current(int request) => this != null && request == generation && Ready && user == BackendClient.Instance.UserId &&
            token == BackendClient.Instance.AccessToken && epoch == LocalAccountStorage.Epoch;
        void Notify() => Changed?.Invoke();
        private bool CurrentWorkspace => user == BackendClient.Instance.UserId && token == BackendClient.Instance.AccessToken &&
            epoch == LocalAccountStorage.Epoch;

        public void Refresh() => RefreshDirectory(null);

        private void RefreshDirectory(IReadOnlyCollection<string> priorityClients)
        {
            if (!Ready || Busy || editHolds > 0) return;
            if (!CurrentWorkspace) { next = 0; return; }
            if (Application.internetReachability == NetworkReachability.NotReachable)
            { Status = Text("Offline · changes will sync when connected.", "离线 · 联网后将同步更改。"); next = Time.unscaledTime + 15; Notify(); return; }
            int request = ++generation;
            try
            {
                if (store == null)
                {
                    var guard = LocalAccountStorage.CaptureGuard();
                    string directory = Path.Combine(LocalAccountStorage.Root, "Clients");
                    statePath = Path.Combine(directory, "sync-v1.json");
                    state = PersonalClientSync.ReadState(statePath);
                    store = new ClientRecordStore(directory, guard);
                }
                Busy = true; Status = Text("Syncing clients…", "正在同步来访者…"); Notify(); remote.Clear(); Conflicts.Clear();
                FetchPage(request, "", priorityClients);
            }
            catch (Exception ex) { Fail(request, ex.Message); }
        }
        void Fail(int request, string error)
        {
            if (!Current(request)) return;
            Busy = false; next = Time.unscaledTime + 45;
            Status = Text("Client sync paused: ", "来访者同步暂停：") + error; Notify();
        }
        void FetchPage(int request, string cursor, IReadOnlyCollection<string> priorityClients)
        {
            BackendClient.Instance.CloudRequest<PersonalClientSyncPage>("personal-clients/" + (cursor == "" ? "" : "?after=" + Uri.EscapeDataString(cursor)), null, page =>
            {
                if (!Current(request)) return;
                try
                {
                    foreach (var item in page.items ?? Array.Empty<PersonalClientSyncItem>()) remote.Add(item.id, item);
                    if (!string.IsNullOrEmpty(page.next))
                    {
                        if (string.CompareOrdinal(page.next, cursor) <= 0) throw new InvalidDataException("Invalid client sync cursor.");
                        FetchPage(request, page.next, priorityClients); return;
                    }
                    var ids = store.GetAll().Select(c => c.Id).Union(remote.Keys).Union(state.items.Select(i => i.id)).Distinct().ToArray();
                    Process(request, new Queue<string>(priorityClients == null ? ids : ids.OrderByDescending(priorityClients.Contains)));
                }
                catch (Exception ex) { Fail(request, ex.Message); }
            }, error => Fail(request, error));
        }
        void Acknowledge(PersonalClientSyncItem item)
        {
            var previous = state.items.Find(i => i.id == item.id);
            if (previous != null && previous.revision == item.revision && PersonalClientSync.Same(previous, item)) return;
            var updated = new PersonalClientSyncState { items = state.items.Where(i => i.id != item.id).Concat(new[] { item }).ToList() };
            LocalRecordFile.Write(statePath, JsonUtility.ToJson(updated, true));
            state = updated;
        }
        void Process(int request, Queue<string> ids)
        {
            if (!Current(request)) return;
            if (editHolds > 0) { Busy=false; next=Time.unscaledTime+2; Status=Text("Client edit in progress · sync waiting.", "正在编辑来访者 · 同步等待中。"); Notify(); return; }
            try
            {
                while (ids.Count > 0)
                {
                    string id = ids.Dequeue();
                    var local = PersonalClientSync.Snapshot(store, store.GetAll().Find(c => c.Id == id));
                    remote.TryGetValue(id, out var cloud);
                    var baseline = state.items.Find(i => i.id == id);
                    if (cloud == null && baseline != null) throw new InvalidDataException("Cloud client history is missing; local records are preserved.");
                    switch (PersonalClientSync.Decide(baseline, local, cloud))
                    {
                        case PersonalClientSync.Decision.Equal:
                            if (cloud != null) Acknowledge(cloud);
                            break;
                        case PersonalClientSync.Decision.Download:
                            store.ApplySynced(cloud, local); Acknowledge(cloud); break;
                        case PersonalClientSync.Decision.Conflict:
                            Conflicts.Add(new Conflict { id = id, local = local, remote = cloud }); break;
                        case PersonalClientSync.Decision.Upload:
                            Push(request, id, local, cloud, () => Process(request, ids)); return;
                    }
                }
                var currentRecords = store.GetAll();
                var currentIds = currentRecords.Select(c => c.Id).Union(state.items.Select(i => i.id));
                bool pending = currentIds.Any(id => !PersonalClientSync.Same(
                    PersonalClientSync.Snapshot(store, currentRecords.Find(c => c.Id == id)), state.items.Find(i => i.id == id)));
                Busy = false; next = Time.unscaledTime + (pending && Conflicts.Count == 0 ? 1 : 30);
                Status = Conflicts.Count > 0 ? Text("Client edits need review: ", "来访者更改需要核对：") + Conflicts.Count :
                    pending ? Text("Client changes waiting to sync.", "来访者更改等待同步。") :
                    Text("Clients synced · ", "来访者已同步 · ") + DateTime.Now.ToString("t");
                Notify();
            }
            catch (Exception ex) { Fail(request, ex.Message); }
        }
        void Push(int request, string id, PersonalClientSyncItem local, PersonalClientSyncItem cloud, Action done)
        {
            var payload = new PersonalClientSyncItem { id = id, revision = cloud?.revision ?? 0, deleted = local == null || local.deleted,
                record_json = local?.record_json ?? "", photo_base64 = local?.photo_base64 ?? "" };
            BackendClient.Instance.CloudRequest<PersonalClientSyncResponse>("personal-clients/", JsonUtility.ToJson(payload), result =>
            {
                if (!Current(request)) return;
                try
                {
                    if (result.item == null || result.item.id != id) throw new InvalidDataException("Invalid client sync response.");
                    if (result.conflict)
                        Conflicts.Add(new Conflict { id = id, local = PersonalClientSync.Snapshot(store, store.GetAll().Find(c => c.Id == id)), remote = result.item });
                    else
                    {
                        Acknowledge(result.item);
                        remote[id] = result.item;
                    }
                    done();
                }
                catch (Exception ex) { Fail(request, ex.Message); }
            }, error => Fail(request, error));
        }

        internal IEnumerator ConfirmProfilesForScheduling(IReadOnlyCollection<string> ids, bool notifyReceiver, bool force,
            Func<bool> formCurrent, Action<string> completed)
        {
            if (!Ready)
            {
                completed(!LocalAccountStorage.IsIsolated
                    ? Text("Set up client sync in Clients before scheduling.", "请先在来访者页面设置同步，再安排会话。")
                    : Text("Client sync is unavailable. Reopen the app and try again.", "来访者同步暂不可用，请重新打开应用后重试。"));
                yield break;
            }

            const float timeout = 30f;
            double deadline = Time.realtimeSinceStartupAsDouble + timeout;
            string timedOut = Text("Client sync is taking longer than expected. Try Schedule again shortly.",
                "同步来访者用时较长，请稍后再次安排会话。");
            if (!force && CurrentWorkspace && HasSyncedProfiles(ids, notifyReceiver))
            {
                completed(null);
                yield break;
            }
            while (formCurrent() && Ready && (!CurrentWorkspace || Busy || editHolds > 0) &&
                Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            if (!formCurrent()) yield break;
            if (!force && Ready && CurrentWorkspace && HasSyncedProfiles(ids, notifyReceiver))
            {
                completed(null);
                yield break;
            }
            if (!Ready || !CurrentWorkspace || Busy || editHolds > 0)
            {
                completed(timedOut);
                yield break;
            }
            int before = generation;
            RefreshDirectory(ids);
            bool refreshed = before != generation;
            deadline = Time.realtimeSinceStartupAsDouble + timeout;
            while (formCurrent() && CurrentWorkspace && Ready && Busy &&
                Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            if (!formCurrent()) yield break;

            if (refreshed && Ready && CurrentWorkspace && HasSyncedProfiles(ids, notifyReceiver)) completed(null);
            else if (Conflicts.Any(conflict => ids.Contains(conflict.id)))
                completed(Text("Review the selected clients’ sync conflicts in Clients, then try again.",
                    "请在来访者页面核对所选来访者的同步冲突，然后重试。"));
            else if (Busy) completed(timedOut);
            else completed(Text("Could not sync the selected clients.", "无法同步所选来访者。") +
                (string.IsNullOrWhiteSpace(Status) ? "" : "\n" + Status));
        }

        internal static bool MatchesSchedulingDetails(ClientRecord before, ClientRecord after, bool notifyReceiver)
        {
            if (before == null || after == null || before.Archived != after.Archived ||
                before.Account?.UserId != after.Account?.UserId ||
                before.Account?.Backend != after.Account?.Backend ||
                !string.Equals(before.Email, after.Email, StringComparison.OrdinalIgnoreCase)) return false;

            string ReceiverEmail(ClientRecord client) => client.ReportReceiver?.ClientSelf == true ? client.Email : client.ReportReceiver?.Email;
            return !notifyReceiver || string.Equals(ReceiverEmail(before), ReceiverEmail(after), StringComparison.OrdinalIgnoreCase);
        }

        private bool HasSyncedProfiles(IReadOnlyCollection<string> ids, bool notifyReceiver)
        {
            if (store == null) return false;
            try
            {
                var clients = store.GetAll();
                return ids.All(id => remote.TryGetValue(id, out var cloud) && !cloud.deleted &&
                    MatchesSchedulingDetails(clients.Find(client => client.Id == id),
                        JsonUtility.FromJson<ClientRecord>(cloud.record_json), notifyReceiver));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is ArgumentException || error is Newtonsoft.Json.JsonException)
            { return false; }
        }

        public void Resolve(Conflict conflict, bool useLocal)
        {
            if (!Ready || Busy || !Conflicts.Contains(conflict)) return;
            int request = ++generation;
            try
            {
                var local = PersonalClientSync.Snapshot(store, store.GetAll().Find(c => c.Id == conflict.id));
                if (!PersonalClientSync.Same(local, conflict.local)) { next = 0; Refresh(); return; }
                // Keep an on-device recovery copy of both versions before an explicit resolution.
                string recovery = Path.Combine(Path.GetDirectoryName(statePath), "SyncConflicts", Guid.NewGuid().ToString("N") + ".json");
                LocalRecordFile.Write(recovery, Newtonsoft.Json.JsonConvert.SerializeObject(new { conflict.local, conflict.remote }));
                if (useLocal)
                {
                    Busy = true; Conflicts.Remove(conflict);
                    Push(request, conflict.id, local, conflict.remote, () => { Busy = false; next = 0; Notify(); });
                }
                else
                {
                    store.ApplySynced(conflict.remote, local); Acknowledge(conflict.remote); Conflicts.Remove(conflict); next = 0; Notify();
                }
            }
            catch (Exception ex) { Fail(request, ex.Message); }
        }
        void OnApplicationFocus(bool focused) { if (focused) next = 0; }
    }
}
