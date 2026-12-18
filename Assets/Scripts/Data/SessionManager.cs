using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Sandplay.Core;
using Sandplay.Objects;
using Sandplay.Sand;

namespace Sandplay.Data
{
    public partial class SessionManager : MonoBehaviour
    {
        public static SessionManager Instance { get; private set; }

        [SerializeField] private ObjectPlacer _objectPlacer;
        [SerializeField] private SandMesh _sandMesh;
        [SerializeField] private ObjectCatalog _catalog;

        private string _savePath;
        private Action _requireWorkspace;
        private void RequireWorkspace()
        {
            if (_requireWorkspace == null) throw new UnauthorizedAccessException("Record workspace is not initialized.");
            _requireWorkspace();
        }
        public bool WorkspaceIsCurrent
        {
            get
            {
                try { RequireWorkspace(); return true; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }
        private string SavePath { get { RequireWorkspace(); return _savePath; } }

        private LocalTableCapacity TableCapacity => new LocalTableCapacity(LocalAccountStorage.ExistingCapacityJournal());
        private void WriteTableRecord(string path, string json)
        {
            RequireWorkspace();
            var data = JsonUtility.FromJson<SessionData>(json);
            if (CapacityEnforced && string.IsNullOrEmpty(data?.LocalCapacityId) && !File.Exists(path) && !File.Exists(path + ".bak") && TableCapacity.Find(Path.GetFileName(path)) == null)
                throw new InvalidOperationException("New tables require a capacity reservation before saving.");
            // Scene durability does not depend on quota bookkeeping.
            LocalRecordFile.Write(path, json);
            if (CurrentBoardName == data?.SessionName) RefreshBoardPersistenceStatus(data);
        }

        public void Initialize(ObjectCatalog catalog, ObjectPlacer objectPlacer, SandMesh sandMesh)
        {
            _catalog = catalog;
            _objectPlacer = objectPlacer;
            _sandMesh = sandMesh;
        }

        private void Awake()
        {
            Instance = this;
            _requireWorkspace = LocalAccountStorage.CaptureGuard();
            _savePath = Path.Combine(LocalAccountStorage.Root, "Sessions");
            if (!Directory.Exists(SavePath))
                Directory.CreateDirectory(SavePath);
        }

        public SessionData CaptureSession(string sessionName)
        {
            RequireWorkspace();
            if (_sandMesh == null || _objectPlacer == null)
            {
                Debug.LogError("[Session] Cannot capture session: required scene references are missing.");
                return null;
            }

            var data = new SessionData
            {
                SessionName = sessionName,
                ClientId = CurrentClientId,
                OrganizationId = CurrentOrganizationId,
                OrganizationClientId = CurrentOrganizationClientId,
                CreatorUserId = CurrentCreatorUserId,
                CreatedAt = DateTime.UtcNow.ToString("o"),
                ModifiedAt = DateTime.UtcNow.ToString("o"),
                SandboxWidth = _sandMesh.Width,
                SandboxDepth = _sandMesh.Depth,
                CircularTray = _sandMesh.IsCircular,
                Environment = GameManager.Instance?.Config?.Environment ?? BoardEnvironment.TherapyRoom,
                HeightmapResolution = _sandMesh.Resolution
            };

            data.EncodeHeightmap(_sandMesh.Heightmap);
            data.EncodeSplatmap();

            foreach (var obj in _objectPlacer.PlacedObjects)
            {
                if (obj != null)
                    data.PlacedObjects.Add(obj.Serialize());
            }

            // Keep unavailable catalog entries in the save, even when they cannot be
            // displayed offline. A background save must never silently remove them.
            data.PlacedObjects.AddRange(_unrestoredObjects);

            return data;
        }

        private SessionData CaptureValidatedSession(string sessionName)
        {
            var data = CaptureSession(sessionName);
            if (data == null) throw new InvalidOperationException("Board is not ready to save.");
            if (!data.HasFiniteObjectTransforms())
                throw new InvalidDataException("Object transforms are invalid; existing saves were preserved.");
            if (_sandMesh.Heightmap != null)
                foreach (float height in _sandMesh.Heightmap)
                    if (float.IsNaN(height) || float.IsInfinity(height))
                        throw new InvalidDataException("Terrain contains non-finite heights; existing saves were preserved.");

            return data;
        }

        public void SaveSession(string sessionName)
        {
            var data = CaptureValidatedSession(sessionName);
            SaveSnapshot(data, SceneSignature(data));
        }

        private void SaveSnapshot(SessionData data, string sceneSignature)
        {
            string sessionName = data.SessionName;
            string sanitized = SanitizeFileName(sessionName);
            string filePath = Path.Combine(SavePath, sanitized + ".json");

            // Preserve organizational metadata and reports on every scene save.
            if (File.Exists(filePath) || File.Exists(filePath + ".bak"))
            {
                var existing = ReadSavedData(sessionName, out _);
                if (existing == null) throw new InvalidDataException("Existing table could not be read.");
                data.Reports = existing.Reports ?? new List<AnalysisReport>();
                data.ClientId = existing.ClientId;
                data.ScheduledReviewId = existing.ScheduledReviewId;
                data.DeletedScheduledReportIds = existing.DeletedScheduledReportIds;
                data.OrganizationId = existing.OrganizationId;
                data.OrganizationClientId = existing.OrganizationClientId;
                data.CreatorUserId = existing.CreatorUserId;
                data.ClientAssignmentHistory = existing.ClientAssignmentHistory ?? new List<ClientAssignmentChange>();
                data.CreatedAt = existing.CreatedAt;
                data.TherapistNotes = existing.TherapistNotes;
                data.Archived = existing.Archived;
                data.BoardHistoryId = existing.BoardHistoryId;
                data.LocalCapacityId = existing.LocalCapacityId;
            }

            string json = JsonUtility.ToJson(data, true);
            WriteTableRecord(filePath, json);
            _boardReady = true;
            _lastSavedContent = sceneSignature;
            RecordLastLocalSave(data.ModifiedAt);
            RefreshBoardPersistenceStatus(data);

            EventBus.Publish(new SessionSavedEvent { SessionName = sessionName });
            Debug.Log($"Session saved: {filePath}");
        }

        public void LoadSession(string sessionName)
        {
            _boardReady = false;
            LastLoadRecovered = false;
            string sanitized = SanitizeFileName(sessionName);
            string filePath = Path.Combine(SavePath, sanitized + ".json");
            if (!File.Exists(filePath) && !File.Exists(filePath + ".bak"))
            {
                Debug.LogError($"Session file not found: {filePath}");
                return;
            }

            try
            {
                var data = ReadSavedData(sessionName, out bool recovered);
                if (data == null)
                {
                    Debug.LogError($"[Session] Failed to parse session file: {filePath}");
                    return;
                }

                ApplySession(data);
                RecordLastLocalSave(data.ModifiedAt);
                _boardReady = _sandMesh != null && _objectPlacer != null;
                LastLoadRecovered = recovered;
                RefreshBoardPersistenceStatus(data);
                EventBus.Publish(new SessionLoadedEvent { SessionName = sessionName });
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Session] Failed to load session '{sessionName}': {ex.Message}");
            }
        }

        public void ApplySession(SessionData data) => ApplySession(data, resizeTray: true);

        internal void ApplyLiveTestFrame(SessionData data, SessionData previous)
        {
            RequireWorkspace();
            bool resize = previous == null || previous.SandboxWidth != data.SandboxWidth ||
                previous.SandboxDepth != data.SandboxDepth || previous.CircularTray != data.CircularTray ||
                previous.HeightmapResolution != data.HeightmapResolution;
            if (resize || !UpdateLiveObjectPoses(data.PlacedObjects, previous.PlacedObjects))
            {
                ApplySession(data, resize);
                return;
            }

            SceneBootstrapper.ApplyEnvironmentState(data.Environment);
            if (data.HeightmapBase64 != previous.HeightmapBase64)
            {
                var heights = data.DecodeHeightmap();
                if (heights != null) _sandMesh.SetHeightmap(heights);
            }
            if (data.SplatmapBase64 != previous.SplatmapBase64) data.DecodeSplatmap();
        }

        private bool UpdateLiveObjectPoses(List<PlacedObjectData> current, List<PlacedObjectData> previous)
        {
            if (current.Count != previous.Count) return false;
            for (int i = 0; i < current.Count; i++)
                if (string.IsNullOrEmpty(current[i].InstanceId) || current[i].InstanceId != previous[i].InstanceId ||
                    current[i].ObjectId != previous[i].ObjectId)
                    return false;

            var poses = new Dictionary<string, PlacedObjectData>();
            foreach (var pose in current)
                if (!poses.TryAdd(pose.InstanceId, pose)) return false;
            foreach (var placed in _objectPlacer.PlacedObjects)
            {
                if (placed == null || !poses.TryGetValue(placed.InstanceId, out var pose)) continue;
                placed.transform.SetPositionAndRotation(pose.Position, Quaternion.Euler(pose.Rotation));
                var prefab = placed.ObjectData?.Prefab ?? placed.NetworkItem?.LoadedPrefab;
                placed.transform.localScale = (prefab != null ? prefab.transform.localScale : Vector3.one) * pose.Scale;
            }
            return true;
        }

        internal void ClearLiveTestFrame()
        {
            EndAutoSave();
            _objectPlacer?.ClearAll();
        }

        private void ApplySession(SessionData data, bool resizeTray)
        {
            RequireWorkspace();
            if (data == null)
            {
                Debug.LogWarning("[Session] ApplySession called with null data.");
                return;
            }

            CurrentClientId = data.ClientId;
            CurrentOrganizationId = data.OrganizationId;
            CurrentOrganizationClientId = data.OrganizationClientId;
            CurrentCreatorUserId = data.CreatorUserId;

            if (_sandMesh == null)
            {
                Debug.LogError("[Session] _sandMesh is NULL — session cannot be applied.");
                return;
            }

            if (data.PlacedObjects == null)
                data.PlacedObjects = new List<PlacedObjectData>();

            PendingNetworkRestores = 0;
            StopAllCoroutines();
            _unrestoredObjects.Clear();

            // Restore board dimensions
            if (resizeTray && data.SandboxWidth > 0 && data.SandboxDepth > 0)
            {
                var config = GameManager.Instance?.Config;
                if (config != null)
                {
                    config.SandboxWidth = data.SandboxWidth;
                    config.SandboxDepth = data.SandboxDepth;
                    config.CircularTray = data.CircularTray;
                }
                if (data.HeightmapResolution > 1 && data.HeightmapResolution != _sandMesh.Resolution)
                    _sandMesh.ReinitializeFromNetwork(data.SandboxWidth, data.SandboxDepth, data.HeightmapResolution);
                else
                    _sandMesh.Reinitialize(data.SandboxWidth, data.SandboxDepth);
                var frame = FindAnyObjectByType<SandboxFrame>();
                frame?.Rebuild();
                var cam = FindAnyObjectByType<Sandplay.Camera.SandboxCamera>();
                cam?.FitToBoard();
                // Notify bootstrapper to update material references
                var bootstrapper = FindAnyObjectByType<SceneBootstrapper>();
                if (bootstrapper != null && frame != null)
                    bootstrapper.UpdateMaterialReferences(frame);
            }

            SceneBootstrapper.ApplyEnvironmentState(data.Environment);

            // Restore heightmap
            float[] heightmap = data.DecodeHeightmap();
            if (heightmap != null)
                _sandMesh.SetHeightmap(heightmap);

            // Restore splatmap paint
            data.DecodeSplatmap();

            // Clear and restore objects
            if (_objectPlacer == null) { Debug.LogError("[Session] _objectPlacer is NULL — objects cannot be restored!"); return; }
            _objectPlacer.ClearAll();

            // Prime the network catalog registry from the on-disk cache BEFORE iterating.
            // Otherwise, on a cold start with no cache yet primed, every network UUID object
            // falls into the 20-second async wait inside RestoreNetworkObjectCoroutine and
            // can be silently dropped if the API fetch is slow or offline.
            if (!NetworkCatalogRegistry.IsLoaded)
            {
                try
                {
                    var cached = Sandplay.Objects.NetworkCatalogCache.LoadCached();
                    if (cached != null && cached.Length > 0)
                    {
                        var placementItems = Sandplay.Objects.NetworkCatalogCache.LoadCachedForPlacement();
                        NetworkCatalogRegistry.Register(placementItems);
                        NetworkCatalogRegistry.RetainDependencies(cached);
                        Debug.Log($"[Session] Primed NetworkCatalogRegistry from disk cache ({cached.Length} items) before restore.");
                    }
                    else
                    {
                        Debug.LogWarning("[Session] NetworkCatalogRegistry not loaded and no on-disk cache available. Network items will wait for live API fetch.");
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[Session] Failed to prime registry from cache: {ex.Message}");
                }
            }

            int localPlaced = 0, networkQueued = 0;
            Debug.Log($"[Session] Restoring {data.PlacedObjects.Count} objects. _catalog={((_catalog == null) ? "NULL" : $"OK ({_catalog.Objects.Count} items)")} registryLoaded={NetworkCatalogRegistry.IsLoaded}");
            foreach (var objData in data.PlacedObjects)
            {
                if (objData == null || string.IsNullOrEmpty(objData.ObjectId))
                {
                    Debug.LogWarning("[Session] Skipping saved object with missing ObjectId.");
                    continue;
                }

                // If the network catalog is already loaded, prioritize it.
                // This handles cases where a saved board contains API objects that also exist
                // (potentially with bad scaling) in the local Resources-based catalog.
                if (NetworkCatalogRegistry.IsLoaded && NetworkCatalogRegistry.TryGet(objData.ObjectId, out _))
                {
                    Debug.Log($"[Session] '{objData.ObjectId}' found in pre-loaded network registry → using coroutine");
                    networkQueued++;
                    PendingNetworkRestores++;
                    _unrestoredObjects.Add(objData);
                    StartCoroutine(RestoreNetworkObjectCoroutine(objData));
                    continue;
                }

                // 1. Try local ScriptableObject catalog (built-in objects).
                var sandplayObj = _catalog != null ? _catalog.GetById(objData.ObjectId) : null;
                if (sandplayObj != null)
                {
                    // Serialize stores a relative multiplier, including very small sizes.
                    // Its magnitude cannot identify a legacy absolute-scale save.
                    float loadScale = objData.Scale;
                    Debug.Log($"[Session] Placing local '{objData.ObjectId}' at {objData.Position} scale={loadScale:F3}");
                    var placed = _objectPlacer.PlaceObject(
                        sandplayObj,
                        objData.Position,
                        Quaternion.Euler(objData.Rotation),
                        loadScale,
                        skipOffset: true, placementFeedback: false
                    );
                    if (placed != null)
                    {
                        placed.Foundation = objData.Foundation;
                        if (!string.IsNullOrEmpty(objData.InstanceId)) placed.InstanceId = objData.InstanceId;
                    }
                    if (placed == null) _unrestoredObjects.Add(objData);
                    localPlaced++;
                    continue;
                }

                // 2. Fallback to API catalog (objectId is a UUID or not-yet-loaded item).
                Debug.Log($"[Session] '{objData.ObjectId}' not in local catalog → trying API registry coroutine");
                networkQueued++;
                PendingNetworkRestores++;
                _unrestoredObjects.Add(objData);
                StartCoroutine(RestoreNetworkObjectCoroutine(objData));
            }
            Debug.Log($"[Session] Restore dispatch complete: {localPlaced} placed locally, {networkQueued} awaiting network catalog (async).");
        }

        /// <summary>
        /// Restore an API catalog object: wait for the registry, then for the GLB
        /// to download/cache, then place it on the sand.
        /// </summary>
        private System.Collections.IEnumerator RestoreNetworkObjectCoroutine(PlacedObjectData objData)
        {
            try
            {
                if (!WorkspaceIsCurrent) yield break;
                if (objData == null || string.IsNullOrEmpty(objData.ObjectId))
                {
                    Debug.LogWarning("[Session] Cannot restore network object with missing ObjectId.");
                    yield break;
                }

                Debug.Log($"[Session] RestoreNetworkObjectCoroutine START id={objData.ObjectId}");
                NetworkCatalogItem item = null;
                if (NetworkCatalogRegistry.TryGet(objData.ObjectId, out var registered))
                    item = registered;

                // New saves carry enough immutable metadata to restore a placed
                // object even when its source catalog is disabled and therefore
                // absent from the active API response.
                if (item == null && !string.IsNullOrEmpty(objData.NetworkModelUrl))
                {
                    item = new NetworkCatalogItem
                    {
                        id = objData.ObjectId,
                        catalog = objData.NetworkCatalogId,
                        display_name = string.IsNullOrEmpty(objData.NetworkDisplayName)
                            ? objData.ObjectId : objData.NetworkDisplayName,
                        model_url = objData.NetworkModelUrl,
                        model_hash = objData.NetworkModelHash,
                        thumbnail_url = objData.NetworkThumbnailUrl,
                        allowFloat = objData.NetworkAllowFloat
                    };
                    Debug.Log($"[Session] Using saved catalog dependency metadata for '{objData.ObjectId}'.");
                }

                // Legacy saves have only an object ID. Wait up to 20 s for the
                // registry in that case, preserving the old fail-soft behavior.
                float elapsed = 0f;
                while (item == null && !NetworkCatalogRegistry.IsLoaded && elapsed < 20f)
                {
                    if (!WorkspaceIsCurrent) yield break;
                    elapsed += Time.deltaTime;
                    yield return null;
                }
                if (!WorkspaceIsCurrent) yield break;
                if (item == null && !NetworkCatalogRegistry.IsLoaded)
                {
                    Debug.LogWarning($"[Session] Catalog not ready for '{objData.ObjectId}' — skipping object, board still loads.");
                    yield break;
                }
                Debug.Log($"[Session] Registry ready after {elapsed:F2}s for id={objData.ObjectId}");

                if (item == null && !NetworkCatalogRegistry.TryGet(objData.ObjectId, out item))
                {
                    Debug.LogWarning($"[Session] Skipping missing catalog object '{objData.ObjectId}' — board still loads.");
                    yield break;
                }

                // Download / load the GLB if needed (fail soft — board continues without it).
                Debug.Log($"[Session] EnsureLoaded for '{item.display_name}' (LoadedPrefab={(item.LoadedPrefab != null ? "ready" : "null")})");
                yield return StartCoroutine(NetworkCatalogRegistry.EnsureLoaded(this, item));
                if (!WorkspaceIsCurrent) yield break;
                Debug.Log($"[Session] EnsureLoaded done for '{item.display_name}' (LoadedPrefab={(item.LoadedPrefab != null ? "ready" : "STILL NULL")})");

                if (item.LoadedPrefab == null)
                {
                    Debug.LogWarning($"[Session] Could not load '{item.display_name}' — skipping object, board still loads.");
                    yield break;
                }

                if (_objectPlacer == null)
                {
                    Debug.LogWarning($"[Session] _objectPlacer is null when trying to place '{item.display_name}' — looking up");
                    _objectPlacer = FindAnyObjectByType<ObjectPlacer>();
                    if (_objectPlacer == null)
                    {
                        Debug.LogError($"[Session] No ObjectPlacer in scene — cannot place '{item.display_name}'");
                        yield break;
                    }
                }

                var placed = _objectPlacer.PlaceNetworkObject(
                    item,
                    objData.Position,
                    Quaternion.Euler(objData.Rotation),
                    objData.Scale,
                    skipOffset: true, placementFeedback: false
                );
                if (placed != null)
                {
                    placed.Foundation = objData.Foundation;
                    if (!string.IsNullOrEmpty(objData.InstanceId)) placed.InstanceId = objData.InstanceId;
                    _unrestoredObjects.Remove(objData);
                }
                Debug.Log($"[Session] PlaceNetworkObject returned {(placed != null ? "OK" : "NULL")} for '{item.display_name}' at {objData.Position} scale={objData.Scale:F3}");
            }
            finally
            {
                if (PendingNetworkRestores > 0)
                    PendingNetworkRestores--;
            }
        }

        public List<SessionListEntry> GetSavedSessions(bool includeArchived = false, bool includeScheduledReviews = false)
            => ReadSavedSessions(includeArchived, includeScheduledReviews).Select(entry => new SessionListEntry
            {
                SessionName = entry.Data.SessionName,
                Archived = entry.Data.Archived,
                FilePath = entry.Path,
                ModifiedAt = entry.Data.ModifiedAt,
                ClientId = entry.Data.ClientId,
                OrganizationId = entry.Data.OrganizationId,
                OrganizationClientId = entry.Data.OrganizationClientId,
                ReportCount = entry.Data.Reports?.Count(report => report != null && !report.Archived) ?? 0
            }).ToList();

        internal IEnumerable<(string Board, string ClientId, AnalysisReport Report)> GetLocalBoardReports()
        {
            foreach (var entry in ReadSavedSessions(false, false))
            {
                if (entry.Data.Reports == null) continue;
                foreach (var report in entry.Data.Reports)
                    if (report != null && !report.Archived && CanEditReport(report))
                        yield return (entry.Data.SessionName, entry.Data.ClientId, report);
            }
        }

        private IEnumerable<(string Path, SessionData Data)> ReadSavedSessions(bool includeArchived, bool includeScheduledReviews)
        {
            if (!Directory.Exists(SavePath)) yield break;

            var files = new HashSet<string>(Directory.GetFiles(SavePath, "*.json"));
            foreach (var backup in Directory.GetFiles(SavePath, "*.json.bak"))
                files.Add(backup.Substring(0, backup.Length - 4));
            foreach (string file in files)
            {
                SessionData data;
                try
                {
                    data = ReadSavedData(Path.GetFileNameWithoutExtension(file), out _, false);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"Failed to read session file: {file} - {e.Message}");
                    continue;
                }
                if (data == null || string.IsNullOrWhiteSpace(data.SessionName) || (!includeArchived && data.Archived)) continue;
                // Cached test submissions are opened through Schedules and Reports.
                if (!includeScheduledReviews && !string.IsNullOrWhiteSpace(data.ScheduledReviewId)) continue;
                yield return (file, data);
            }
        }

        public void DeleteSession(string sessionName)
        {
            if(CapacityEnforced)throw new InvalidOperationException("Use the reserved table deletion flow.");
            DeleteSessionCore(sessionName);
        }
        private void DeleteSessionCore(string sessionName)
        {
            RequireWorkspace();
            var capacity = TableCapacity;
            var deletedData = ReadSavedData(sessionName, out _, false);
            bool localFirst = !string.IsNullOrEmpty(deletedData?.LocalCapacityId);
            string capacityOperation = null;
            if (localFirst) LocalAccountStorage.ExistingCapacityJournal()?.BeginLocalBoardDeletion(deletedData.LocalCapacityId);
            else capacityOperation = capacity.BeginDelete(SanitizeFileName(sessionName) + ".json");
            if (!string.IsNullOrEmpty(deletedData?.BoardHistoryId))
            {
                var history = HistoryPath(deletedData.BoardHistoryId);
                if (Directory.Exists(history)) Directory.Delete(history, true);
            }
            if (CurrentBoardName == sessionName)
            {
                EndAutoSave();
                CurrentBoardName = null;
                _boardReady = false;
            }
            string sanitized = SanitizeFileName(sessionName);
            string filePath = Path.Combine(SavePath, sanitized + ".json");
            if (File.Exists(filePath))
                File.Delete(filePath);
            // Explicit deletion also removes recovery copies, so deleted boards do not return.
            if (File.Exists(filePath + ".bak")) File.Delete(filePath + ".bak");
            capacity.Deleted(capacityOperation);
            foreach (var report in deletedData?.Reports ?? new List<AnalysisReport>())
            {
                ScreenshotManager.DeleteAnalysisImage(report?.ReportId);
                AnalysisArchiveClient.Instance.Cancel(sessionName, report?.ReportId);
            }
            _nextBoardQuotaScan = 0;
        }

        public bool RenameSession(string oldName, string newName)
        {
            string oldSanitized = SanitizeFileName(oldName);
            string oldPath = Path.Combine(SavePath, oldSanitized + ".json");
            if (!File.Exists(oldPath) && !File.Exists(oldPath + ".bak")) return false;

            // Read, update name, write to new file
            var data = ReadSavedData(oldName, out _);
            if (data == null) return false;
            data.SessionName = newName;
            string newSanitized = SanitizeFileName(newName);
            string newPath = Path.Combine(SavePath, newSanitized + ".json");
            if (oldSanitized != newSanitized && (File.Exists(newPath) || File.Exists(newPath + ".bak"))) return false;
            data.ModifiedAt = DateTime.UtcNow.ToString("o");
            if (oldSanitized != newSanitized) TableCapacity.Rename(oldSanitized + ".json", newSanitized + ".json");
            WriteTableRecord(newPath, JsonUtility.ToJson(data, true));

            // Delete old file (unless same sanitized name)
            if (oldSanitized != newSanitized && File.Exists(oldPath))
                File.Delete(oldPath);
            if (oldSanitized != newSanitized && File.Exists(oldPath + ".bak")) File.Delete(oldPath + ".bak");

            // Rename thumbnail if it exists
            string thumbDir = Path.Combine(LocalAccountStorage.Root, "Thumbnails");
            string oldThumb = Path.Combine(thumbDir, oldSanitized + ".png");
            string newThumb = Path.Combine(thumbDir, newSanitized + ".png");
            if (File.Exists(oldThumb) && oldSanitized != newSanitized)
            {
                if (File.Exists(newThumb)) File.Delete(newThumb);
                File.Move(oldThumb, newThumb);
            }
            if (CurrentBoardName == oldName) CurrentBoardName = newName;
            return true;
        }

        /// <summary>The board currently open in the sandbox. Set by SceneBootstrapper on enter.</summary>
        public string CurrentBoardName { get; set; }
        public string CurrentClientId { get; set; }
        public string CurrentOrganizationId { get; set; }
        public string CurrentOrganizationClientId { get; set; }
        public int CurrentCreatorUserId { get; set; }

        public string GetAvailableSessionName(string proposed)
        {
            string name = SanitizeFileName((proposed ?? "").Trim());
            if (string.IsNullOrWhiteSpace(name)) name = "Table";
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var op in LocalAccountStorage.ExistingCapacityJournal()?.Read() ?? Array.Empty<LocalCapacityOperation>())
                    if (op.State != "released")
                    {
                        reserved.Add(op.Path);
                        if (!string.IsNullOrEmpty(op.RenameTarget)) reserved.Add(op.RenameTarget);
                    }
            }
            catch (Exception) { /* Quota recovery must not prevent a local creation. */ }
            string result = name;
            for (int suffix = 2; File.Exists(Path.Combine(SavePath, result + ".json")) || File.Exists(Path.Combine(SavePath, result + ".json.bak")) ||
                reserved.Contains("Sessions/" + result + ".json"); suffix++)
                result = name + " (" + suffix + ")";
            return result;
        }

        /// <summary>Move only the association; retain table data, thumbnail and every report.</summary>
        public void AssignClient(string sessionName, string clientId)
        {
            var data = LoadSessionData(sessionName);
            if (data == null) throw new InvalidDataException("Table could not be read.");
            string previousClientId = data.ClientId ?? "";
            string nextClientId = clientId ?? "";
            if (previousClientId == nextClientId)
            {
                if (CurrentBoardName == sessionName) CurrentClientId = nextClientId;
                return;
            }
            data.ClientAssignmentHistory ??= new List<ClientAssignmentChange>();
            data.ClientAssignmentHistory.Add(new ClientAssignmentChange
            {
                ChangeId = Guid.NewGuid().ToString("N"),
                ChangedAt = DateTime.UtcNow.ToString("o"),
                PreviousClientId = previousClientId,
                ClientId = nextClientId
            });
            data.ClientId = clientId ?? "";
            data.ModifiedAt = DateTime.UtcNow.ToString("o");
            WriteTableRecord(Path.Combine(SavePath, SanitizeFileName(sessionName) + ".json"),
                JsonUtility.ToJson(data, true));
            if (CurrentBoardName == sessionName) CurrentClientId = data.ClientId;
        }

        /// <summary>Network catalog objects still being downloaded/placed after a load.</summary>
        public int PendingNetworkRestores { get; private set; }

        public bool IsRestoringNetworkObjects => PendingNetworkRestores > 0;

        /// <summary>Load and return session data without applying it to the scene.</summary>
        public void RestoreScheduledTest(string boardName, string snapshot, string clientId = null, string[] deletedReportIds = null,
            bool keepNewerAttempt = false)
        {
            var data = JsonUtility.FromJson<SessionData>(snapshot);
            if(data == null) throw new InvalidDataException("Invalid test recovery data.");
            string path=Path.Combine(SavePath,SanitizeFileName(boardName)+".json");
            SessionData existing=null;
            if(File.Exists(path)||File.Exists(path+".bak"))
            {
                existing=ReadSavedData(boardName,out _);
                if(existing==null)throw new InvalidDataException("The existing test table needs recovery before it can be refreshed.");
            }
            bool review=!string.IsNullOrWhiteSpace(data.ScheduledReviewId);
            // A local autosave can reach disk while its upload is still in flight when the player exits.
            if (keepNewerAttempt && !review && existing != null && string.IsNullOrEmpty(existing.ScheduledReviewId) &&
                existing.SessionName == boardName && data.SessionName == boardName &&
                existing.CreatorUserId > 0 && existing.CreatorUserId == BackendClient.Instance.UserId &&
                existing.CreatorUserId == data.CreatorUserId && existing.HasFiniteObjectTransforms() &&
                DateTimeOffset.TryParse(existing.ModifiedAt, out var localSave) &&
                DateTimeOffset.TryParse(data.ModifiedAt, out var cloudSave) && localSave > cloudSave)
                return;
            // The local review owns its own identity; never import the client's storage slot.
            data.BoardHistoryId=!string.IsNullOrWhiteSpace(existing?.BoardHistoryId)?existing.BoardHistoryId:
                review||string.IsNullOrWhiteSpace(data.BoardHistoryId)?Guid.NewGuid().ToString("N"):data.BoardHistoryId;
            if(review)
            {
                data.LocalCapacityId=existing?.LocalCapacityId;
                data.CreatorUserId=BackendClient.Instance.UserId;
                data.TherapistNotes=existing?.TherapistNotes;
                data.Reports??=new List<AnalysisReport>();
                foreach(var report in existing?.Reports??new List<AnalysisReport>())
                    if(report!=null&&!data.Reports.Any(r=>r!=null&&r.ReportId==report.ReportId))data.Reports.Add(report);
                data.DeletedScheduledReportIds = (existing?.DeletedScheduledReportIds ?? Array.Empty<string>())
                    .Union(deletedReportIds ?? Array.Empty<string>()).ToArray();
                data.Reports.RemoveAll(report => report != null && data.DeletedScheduledReportIds.Contains(report.ReportId));
            }
            data.SessionName = boardName;
            if(!string.IsNullOrEmpty(clientId)) data.ClientId = clientId;
            var saved = JsonUtility.ToJson(data);
            TableCapacity.Write(path,saved);
            if (review && deletedReportIds?.Length > 0)
            {
                // An atomic write rotates the old primary into the backup.
                // Replace that backup too if it still contains a deleted report.
                var backup = ReadValidCopy(path + ".bak", boardName);
                if (backup?.Reports?.Any(report => report != null && data.DeletedScheduledReportIds.Contains(report.ReportId)) == true)
                    TableCapacity.Write(path, saved);
                foreach (var reportId in deletedReportIds) RichReportDocument.DeleteDraft(boardName, reportId);
            }
        }

        public void ApplyScheduledReportDeletions(string boardName, string[] deletedReportIds)
        {
            var path = Path.Combine(SavePath, SanitizeFileName(boardName) + ".json");
            if (File.Exists(path) || File.Exists(path + ".bak"))
            {
                var review = ReadSavedData(boardName, out _);
                if (string.IsNullOrWhiteSpace(review?.ScheduledReviewId))
                    throw new InvalidDataException("The cached test could not be updated.");
                RestoreScheduledTest(boardName, JsonUtility.ToJson(review), deletedReportIds: deletedReportIds);
            }
            else
            {
                foreach (var reportId in deletedReportIds) RichReportDocument.DeleteDraft(boardName, reportId);
            }
        }

        public SessionData LoadSessionData(string sessionName)
        {
            string sanitized = SanitizeFileName(sessionName);
            string filePath = Path.Combine(SavePath, sanitized + ".json");
            try { return ReadSavedData(sessionName, out _); }
            catch (Exception e) { Debug.LogWarning($"Failed to read session data: {e.Message}"); return null; }
        }

        /// <summary>Append an analysis report to the board's saved session file.</summary>
        public bool AppendAnalysisReport(string sessionName, AnalysisReport report)
        {
            string sanitized = SanitizeFileName(sessionName);
            string filePath = Path.Combine(SavePath, sanitized + ".json");
            if (!File.Exists(filePath) && !File.Exists(filePath + ".bak")) { Debug.LogWarning($"Session file not found for report append: {filePath}"); return false; }
            try
            {
                if (string.IsNullOrWhiteSpace(report?.ResultText) || !PersistNewReport(sessionName, report)) return false;
                if(Application.isPlaying)
                {
                    ReportDeliveryClient.Instance.Queue(sessionName,report);
                    AnalysisArchiveClient.Instance.Queue(sessionName,report);
                }
                return true;
            }
            catch (Exception e) { Debug.LogWarning($"Failed to append analysis report: {e.Message}"); return false; }
        }

        public AnalysisReport CreateBoardReportDraft(string board)
        {
            var draft = new AnalysisReport
            {
                Source = "manual",
                CreatedAt = DateTime.UtcNow.ToString("o"),
                ResultText = "",
                Sections = new ReportSections(),
            };
            if (!PersistNewReport(board, draft)) throw new InvalidOperationException("The board report could not be created.");
            return draft;
        }

        private bool PersistNewReport(string board, AnalysisReport report)
        {
            var author = BackendClient.Instance;
            if (!author.IsLoggedIn || author.UserId <= 0) return false;
            var data = ReadSavedData(board, out _);
            if (data == null) return false;
            if (string.IsNullOrWhiteSpace(report.ReportId)) report.ReportId = Guid.NewGuid().ToString("N");
            data.Reports ??= new List<AnalysisReport>();
            if (data.Reports.Exists(existing => existing != null && existing.ReportId == report.ReportId)) return false;
            report.AuthorUserId = author.UserId;
            report.AuthorName = author.UserName;
            data.Reports.Add(report);
            WriteTableRecord(Path.Combine(SavePath, SanitizeFileName(board) + ".json"), JsonUtility.ToJson(data, true));
            return true;
        }

        public static bool CanEditReport(AnalysisReport report)
        {
            var user = BackendClient.Instance;
            return report != null && report.AuthorUserId > 0 && user != null && user.IsLoggedIn && user.UserId == report.AuthorUserId;
        }

        /// <summary>Save the current report text atomically; invalidate the previous cloud PDF.</summary>
        public AnalysisReport UpdateAnalysisReportText(string sessionName, string reportId, string expectedText, string text, ReportSections sections = null, string expectedFingerprint = null)
        {
            if (string.IsNullOrWhiteSpace(reportId) || string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("A report ID and non-empty report text are required.");
            var data = ReadSavedData(sessionName, out _);
            var report = data?.Reports?.Find(r => r != null && r.ReportId == reportId);
            if (report == null) throw new InvalidDataException("Report no longer exists.");
            if (!CanEditReport(report)) throw new UnauthorizedAccessException("Only the report author can edit this report.");
            if (!string.Equals(report.ResultText, expectedText, StringComparison.Ordinal))
                throw new InvalidOperationException("Report changed. Reopen it before editing.");
            if (expectedFingerprint != null && ReportSharingText.Fingerprint(report) != expectedFingerprint)
                throw new InvalidOperationException("Report changed. Reopen it before editing.");
            if (string.Equals(report.ResultText, text, StringComparison.Ordinal) &&
                (sections == null || JsonUtility.ToJson(report.Sections ?? new ReportSections()) == JsonUtility.ToJson(sections))) return report;
            string now = DateTime.UtcNow.ToString("o");
            report.Sections = sections;
            report.ResultText = text;
            report.EditedAt = now;
            report.ReviewedAt = null;
            report.SharedText = report.SharedReviewFingerprint = report.SharedReviewedAt = null;
            report.PdfReviewText = report.PdfReviewFingerprint = report.PdfReviewedAt = null;
            report.CloudId = null;
            data.ModifiedAt = now;
            WriteTableRecord(Path.Combine(SavePath, SanitizeFileName(sessionName) + ".json"), JsonUtility.ToJson(data, true));
            if(Application.isPlaying) ReportDeliveryClient.Instance.Queue(sessionName,report);
            return report;
        }

        public bool IsCurrentReportText(string sessionName, string reportId, string expectedText)
        {
            try
            {
                var data = ReadSavedData(sessionName, out _, false);
                var report = data?.Reports?.Find(r => r != null && r.ReportId == reportId);
                return report != null && string.Equals(report.ResultText, expectedText, StringComparison.Ordinal);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public string ConfirmReportReview(string sessionName, string reportId, string expectedText)
        {
            var data = ReadSavedData(sessionName, out _);
            var report = data?.Reports?.Find(r => r != null && r.ReportId == reportId);
            if (report == null || !string.Equals(report.ResultText, expectedText, StringComparison.Ordinal))
                throw new InvalidOperationException("Report changed. Reopen and review it again.");
            report.ReviewedAt = DateTime.UtcNow.ToString("o");
            WriteTableRecord(Path.Combine(SavePath, SanitizeFileName(sessionName) + ".json"), JsonUtility.ToJson(data, true));
            return report.ReviewedAt;
        }

        /// <summary>Remove a report entry by ReportId from the saved session file.</summary>
        public void DeleteAnalysisReport(string sessionName, string reportId)
        {
            try { DeleteAnalysisReportCore(sessionName, reportId); }
            catch (UnauthorizedAccessException) { throw; }
            catch (Exception e) { Debug.LogWarning($"Failed to delete analysis report: {e.Message}"); }
        }

        private void DeleteAnalysisReportCore(string sessionName, string reportId)
        {
            string path = Path.Combine(SavePath, SanitizeFileName(sessionName) + ".json");
            if (!File.Exists(path) && !File.Exists(path + ".bak")) return;
            var data = ReadSavedData(sessionName, out _);
            if (data?.Reports == null || data.Reports.RemoveAll(r => r?.ReportId == reportId) == 0) return;
            WriteTableRecord(path, JsonUtility.ToJson(data, true));
            ScreenshotManager.DeleteAnalysisImage(reportId);
            AnalysisArchiveClient.Instance.Cancel(sessionName, reportId);
        }

        /// <summary>Persist a cloud record ID onto an existing local report entry.</summary>
        public bool TryAttachReportCloudId(string sessionName, string reportId, string expectedText, string cloudId)
        {
            if (string.IsNullOrWhiteSpace(reportId) || string.IsNullOrWhiteSpace(cloudId)) return false;
            var data = ReadSavedData(sessionName, out _);
            var report = data?.Reports?.Find(r => r != null && r.ReportId == reportId);
            if (report == null || !string.Equals(report.ResultText, expectedText, StringComparison.Ordinal)) return false;
            if (report.CloudId == cloudId) return true;
            report.CloudId = cloudId;
            WriteTableRecord(Path.Combine(SavePath, SanitizeFileName(sessionName) + ".json"), JsonUtility.ToJson(data, true));
            return true;
        }

        /// <summary>Legacy caller compatibility; new exports must use the expected-text overload.</summary>
        public void AppendCloudId(string sessionName, string reportId, string cloudId)
        {
            string sanitized = SanitizeFileName(sessionName);
            string filePath = Path.Combine(SavePath, sanitized + ".json");
            if (!File.Exists(filePath) && !File.Exists(filePath + ".bak")) return;
            try
            {
                var data = ReadSavedData(sessionName, out _);
                if (data.Reports == null) return;
                foreach (var r in data.Reports)
                {
                    if (r.ReportId == reportId) { r.CloudId = cloudId; break; }
                }
                WriteTableRecord(filePath, JsonUtility.ToJson(data, true));
            }
            catch (Exception e) { Debug.LogWarning($"Failed to persist CloudId: {e.Message}"); }
        }

        internal static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }
    }
}

namespace Sandplay.Data
{
    [Serializable]
    public sealed class PendingTestSubmission
    {
        public string Id, Board, Snapshot, Authority, CreatedAt, Checksum;
        public int Owner;
    }

    // Immutable, account-scoped final snapshots. Cloud confirmation is the only removal path.
    public sealed class TestSubmissionOutbox
    {
        private readonly string directory, authority;
        private readonly int owner;
        private readonly Action guard;
        public TestSubmissionOutbox(string root, int account, string backend, Action requireCurrent = null)
        { directory=Path.Combine(root,"TestSubmissions");owner=account;authority=backend;guard=requireCurrent; }
        private string PathFor(string id)
        {
            if(!Guid.TryParse(id,out var parsed))throw new ArgumentException("Invalid test identity.");
            return Path.Combine(directory,parsed.ToString("D")+".json");
        }
        private static string Hash(string text)
        {
            using var sha=System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text))).Replace("-","");
        }
        public void Enqueue(string id,string board,string snapshot)
        {
            guard?.Invoke();
            if(string.IsNullOrWhiteSpace(snapshot))throw new ArgumentException("The final table is empty.");
            string path=PathFor(id);
            if(File.Exists(path+".receipt"))return;
            var existing=Read(id);
            if(existing!=null)
            {
                if(existing.Snapshot!=snapshot)throw new InvalidOperationException("A different final snapshot is already queued.");
                return;
            }
            var pending=new PendingTestSubmission { Id=Guid.Parse(id).ToString("D"),Board=board,Snapshot=snapshot,
                Authority=authority,Owner=owner,CreatedAt=DateTimeOffset.UtcNow.ToString("o"),Checksum=Hash(snapshot) };
            LocalRecordFile.Write(path,JsonUtility.ToJson(pending),true);
        }
        public PendingTestSubmission Read(string id)
        {
            guard?.Invoke();string path=PathFor(id);
            if(File.Exists(path+".receipt"))return null;
            bool found=false;
            foreach(var candidate in new[]{path,path+".bak",path+".tmp"})
            {
                if(!File.Exists(candidate))continue;
                found=true;
                try
                {
                    var pending=JsonUtility.FromJson<PendingTestSubmission>(File.ReadAllText(candidate));
                    if(pending!=null&&Guid.Parse(pending.Id)==Guid.Parse(id)&&pending.Owner==owner&&pending.Authority==authority&&pending.Checksum==Hash(pending.Snapshot))return pending;
                }
                catch(Exception) { }
            }
            if(found)throw new InvalidDataException("The pending test save needs recovery. Its files have been preserved.");
            return null;
        }
        public PendingTestSubmission First(string afterId=null)
        {
            guard?.Invoke();if(!Directory.Exists(directory))return null;
            var ids=new SortedSet<string>(StringComparer.Ordinal);
            foreach(var path in Directory.GetFiles(directory,"*.json*"))
            {
                string file=Path.GetFileName(path);int suffix=file.IndexOf(".json",StringComparison.Ordinal);
                if(suffix<0||!Guid.TryParse(file.Substring(0,suffix),out var id))continue;
                ids.Add(id.ToString("D"));
            }
            InvalidDataException damaged=null;
            foreach(var id in ids.OrderBy(id=>afterId!=null && string.CompareOrdinal(id,afterId)<=0))
            {
                try {var pending=Read(id);if(pending!=null)return pending;}
                catch(InvalidDataException e){damaged=e;}
            }
            if(damaged!=null)throw damaged;
            return null;
        }
        public void Confirm(string id,string snapshot)
        {
            guard?.Invoke();var pending=Read(id);if(pending==null)return;
            if(pending.Snapshot!=snapshot)throw new InvalidDataException("Cloud confirmation does not match the saved table.");
            WriteReceipt(id,pending);
        }
        public void ConfirmDigest(string id,string digest)
        {
            guard?.Invoke();var pending=Read(id);if(pending==null)return;
            if(!string.Equals(pending.Checksum,digest,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Cloud confirmation does not match the saved table.");
            WriteReceipt(id,pending);
        }
        private void WriteReceipt(string id,PendingTestSubmission pending)
        {
            string path=PathFor(id);
            LocalRecordFile.Write(path+".receipt",pending.Checksum);
            foreach(var file in new[]{path,path+".bak",path+".tmp"})if(File.Exists(file))File.Delete(file);
        }
        public bool Confirmed(string id) { guard?.Invoke();return File.Exists(PathFor(id)+".receipt"); }
    }
}
