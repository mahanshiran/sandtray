using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Sandplay.Core;
using Sandplay.Data;
using Sandplay.Objects;
using Sandplay.Sand;

namespace Sandplay.UI
{
    /// <summary>
    /// Attach to a catalog item row. Supports both local SandplayObject (legacy)
    /// and NetworkCatalogItem (loaded from API).
    /// Taps place near the tray center, vertical drags scroll, and pull-outs place under the pointer.
    /// </summary>
    public class CatalogDragHandler : MonoBehaviour,
        IBeginDragHandler, IDragHandler, IEndDragHandler,
        IInitializePotentialDragHandler, IScrollHandler, IPointerClickHandler
    {
        public static bool IsDragging { get; private set; }
        private static CatalogDragHandler _dragOwner;
        private int _dragGeneration;
        private int _tapGeneration;
        private bool _tapLoading;
        private bool CanEdit => GameManager.Instance == null || !GameManager.Instance.IsSpectator;

        private void OnEnable() { EventBus.Subscribe<NetworkRoleAssignedEvent>(OnRoleChanged); }
        private void OnDisable()
        {
            EventBus.Unsubscribe<NetworkRoleAssignedEvent>(OnRoleChanged);
            CancelDrag();
        }
        private void OnRoleChanged(NetworkRoleAssignedEvent evt)
        {
            if (evt.Role != PlayerRole.Patient) CancelDrag();
        }
        public void CancelDrag()
        {
            _tapGeneration++;
            if (_dragOwner == this) _sand?.ClearFoundationPreview();
            if (_passingToScroll && _parentScroll != null && _activeEvent != null)
                _parentScroll.OnEndDrag(_activeEvent);
            if (_ghost != null) Destroy(_ghost);
            _ghost = null;
            _canPlace = false;
            _dragScale = 1;
            if (_dragOwner == this && GameManager.Instance != null && GameManager.Instance.CurrentTool == ToolMode.ObjectPlace)
                GameManager.Instance.SetToolMode(ToolMode.ObjectSelect);
            ResetDragState();
        }

        // Set one of these — not both
        public SandplayObject ObjectData { get; set; }
        public NetworkCatalogItem NetworkItem { get; set; }
        public Action OnDownloadStarted { get; set; }
        public Action<bool> OnDownloadFinished { get; set; }

        private GameObject _ghost;
        private CatalogPlacementPreview _preview;
        private SandFoundation _foundation;
        private ObjectPlacer _previewPlacer;
        private UnityEngine.Camera _cam;
        private SandMesh _sand;
        private bool _canPlace;
        private float _dragScale = 1f;
        public float PlacementScale => _dragScale;

        private ScrollRect _parentScroll;
        private bool _dragDecided;
        private bool _passingToScroll;
        private bool _objectDragStarted;
        private Vector2 _pressPos;
        private PointerEventData _activeEvent;

        private const float ScaleMin = 1f;
        private const float ScaleMax = 5f;
        private const float ScaleStep = 0.25f;
        private const float DecideThresholdPx = 12f;

        private void Awake()
        {
            _parentScroll = GetComponentInParent<ScrollRect>();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !eventData.eligibleForClick ||
                !CanEdit || IsDragging || _tapLoading)
                return;

            var item = NetworkItem;
            if (item == null || item.LoadedPrefab != null || SmartLinearCatalog.EnsureTemplate(item))
            {
                PlaceTappedItem();
                return;
            }

            int generation = _tapGeneration;
            _tapLoading = true;
            OnDownloadStarted?.Invoke();
            // Keep the model loader alive if the row is hidden or replaced.
            var host = LazyCatalogThumbnail.ModelLoadHost;
            host.StartCoroutine(NetworkCatalogLoader.PreloadGlb(host, item, () =>
            {
                if (this == null) return;
                _tapLoading = false;
                bool loaded = item.LoadedPrefab != null;
                OnDownloadFinished?.Invoke(loaded);
                if (loaded && isActiveAndEnabled && generation == _tapGeneration && NetworkItem == item && CanEdit)
                    PlaceTappedItem();
            }));
        }

        private void PlaceTappedItem()
        {
            var prefab = NetworkItem != null ? NetworkItem.LoadedPrefab : ObjectData?.Prefab;
            var placer = FindAnyObjectByType<ObjectPlacer>();
            var sand = SandMesh.Instance;
            if (prefab == null || placer == null || sand == null || sand.Width <= 0 || sand.Depth <= 0) return;

            float scale = ObjectSizing.Valid(NetworkItem?.objectSize ?? ObjectData?.objectSize ?? 1);
            Quaternion rotation = FacingViewer(UnityEngine.Camera.main, sand.transform.position);
            var model = Instantiate(prefab, Vector3.zero, rotation);
            try
            {
                model.transform.localScale = prefab.transform.localScale * scale;
                model.SetActive(true);
                if (LinearObjectState.TryParse(NetworkItem?.id, out var state))
                    model.GetComponent<SmartLinearObject>()?.Apply(state);
                if (!placer.TryFindCatalogTapPosition(sand, model, out Vector3 position)) return;

                bool footprint = ObjectPlacer.UsesPlacementFootprint(ObjectData, NetworkItem);
                bool allowsFloating = NetworkItem?.AllowsFloating == true || ObjectData?.allowFloat == true;
                position = placer.ResolveFoundationPlacement(position, model, sand, footprint,
                    footprint && !allowsFloating, out _, out var foundation, clampToTray: false);
                model.SetActive(false);
                PlaceAtPosition(placer, position, rotation, scale, foundation);
            }
            finally
            {
                if (Application.isPlaying) Destroy(model);
                else DestroyImmediate(model);
            }
        }

        // ── Drag entry ────────────────────────────────────────────────────────

        public void OnInitializePotentialDrag(PointerEventData eventData)
        {
            _parentScroll?.OnInitializePotentialDrag(eventData);
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (_parentScroll != null)
                ExecuteEvents.Execute(_parentScroll.gameObject, eventData, ExecuteEvents.scrollHandler);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            // The row handles both gestures, so Unity can leave this click eligible.
            eventData.eligibleForClick = false;
            if (!CanEdit) { CancelDrag(); return; }
            _dragGeneration++;
            _pressPos = eventData.position;
            _dragDecided = false;
            _passingToScroll = false;
            _objectDragStarted = false;
            _activeEvent = eventData;
            _canPlace = false;
            // Defer: vertical = scroll list, pull-out = place object.
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!CanEdit) { CancelDrag(); return; }
            _activeEvent = eventData;

            if (!_dragDecided)
            {
                Vector2 delta = eventData.position - _pressPos;
                bool outsideCatalog = IsOutsideCatalogPanel(eventData);

                if (!outsideCatalog && delta.magnitude < DecideThresholdPx)
                    return;

                _dragDecided = true;

                // Prefer scrolling when the gesture is mostly vertical and still
                // inside the catalog panel. Pulling sideways / out of the panel
                // starts an object-placement drag.
                bool preferScroll = _parentScroll != null
                    && !outsideCatalog
                    && Mathf.Abs(delta.y) >= Mathf.Abs(delta.x);

                if (preferScroll)
                {
                    _passingToScroll = true;
                    ExecuteEvents.Execute(_parentScroll.gameObject, eventData,
                        ExecuteEvents.beginDragHandler);
                }
                else
                {
                    BeginObjectDrag();
                }
            }

            if (_passingToScroll && _parentScroll != null)
            {
                ExecuteEvents.Execute(_parentScroll.gameObject, eventData,
                    ExecuteEvents.dragHandler);
                return;
            }

            if (_objectDragStarted && _ghost != null)
                UpdateGhostPosition(eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!CanEdit) { CancelDrag(); return; }
            if (_passingToScroll && _parentScroll != null)
            {
                ExecuteEvents.Execute(_parentScroll.gameObject, eventData,
                    ExecuteEvents.endDragHandler);
            }
            else if (_objectDragStarted)
            {
                FinishObjectDrag(eventData);
            }

            ResetDragState();
        }

        private void BeginObjectDrag()
        {
            if (_objectDragStarted || !CanEdit) return;
            if (_dragOwner != null && _dragOwner != this) _dragOwner.CancelDrag();
            _dragOwner = this;
            _objectDragStarted = true;
            IsDragging = true;
            _cam = UnityEngine.Camera.main;
            _sand = SandMesh.Instance;
            _canPlace = false;
            _dragScale = ObjectSizing.Valid(NetworkItem != null ? NetworkItem.objectSize : ObjectData != null ? ObjectData.objectSize : 1);

            if (NetworkItem != null)
            {
                if (NetworkItem.LoadedPrefab != null)
                {
                    StartDragWithGO(NetworkItem.LoadedPrefab);
                }
                else
                {
                    // A drag is also an explicit request to use the object.
                    // Start the same cache/network load used by the download
                    // button; once it finishes, the ghost is created at the
                    // current pointer position and the drag can continue.
                    OnDownloadStarted?.Invoke();
                    StartCoroutine(LoadThenDrag(NetworkItem, _dragGeneration));
                }
                return;
            }

            if (ObjectData?.Prefab != null)
                StartDragWithGO(ObjectData.Prefab);
            else
            {
                IsDragging = false;
                _objectDragStarted = false;
            }
        }

        private void FinishObjectDrag(PointerEventData eventData)
        {
            IsDragging = false;
            if (_ghost == null) return;
            UpdateGhostPosition(eventData);
            _sand?.ClearFoundationPreview();

            if (_canPlace && _previewPlacer != null)
                PlaceAtPosition(_previewPlacer, _ghost.transform.position, _ghost.transform.rotation, PlacementScale, _foundation);

            Destroy(_ghost);
            _ghost = null;
            _dragScale = 1f;
            if (GameManager.Instance != null && GameManager.Instance.CurrentTool == ToolMode.ObjectPlace)
                GameManager.Instance.SetToolMode(ToolMode.ObjectSelect);
        }

        private void ResetDragState()
        {
            _dragGeneration++;
            if (_dragOwner == this) { IsDragging = false; _dragOwner = null; }
            _dragDecided = false;
            _passingToScroll = false;
            _objectDragStarted = false;
            _activeEvent = null;
            _foundation = null;
        }

        private bool IsOutsideCatalogPanel(PointerEventData eventData)
        {
            if (_parentScroll == null) return false;
            var panel = _parentScroll.transform as RectTransform;
            if (panel == null) return false;
            return !RectTransformUtility.RectangleContainsScreenPoint(
                panel, eventData.position, eventData.pressEventCamera);
        }

        private IEnumerator LoadThenDrag(NetworkCatalogItem item, int generation)
        {
            yield return StartCoroutine(
                NetworkCatalogLoader.PreloadGlb(this, item, null));
            bool loaded = item.LoadedPrefab != null;
            OnDownloadFinished?.Invoke(loaded);
            if (generation != _dragGeneration || _dragOwner != this || !CanEdit) yield break;
            if (loaded && IsDragging && _objectDragStarted)
                StartDragWithGO(item.LoadedPrefab);
            else
                IsDragging = false;
        }

        private void Update()
        {
            if (_ghost == null) return;
            if (Input.GetKeyDown(KeyCode.Escape)) { CancelDrag(); return; }
            if (_activeEvent != null) UpdateGhostPosition(_activeEvent);
            float scroll = Input.GetAxis("Mouse ScrollWheel");
            if (scroll != 0f)
            {
                _dragScale = Mathf.Clamp(_dragScale + Mathf.Sign(scroll) * ScaleStep, ScaleMin, ScaleMax);
                ApplyScaleToGhost();
            }
        }

        // ── Internal helpers ──────────────────────────────────────────────────

        private void StartDragWithGO(GameObject prefab)
        {
            if (!CanEdit || !_objectDragStarted || _dragOwner != this) return;
            GameManager.Instance?.SetToolMode(ToolMode.ObjectPlace);

            _ghost = Instantiate(prefab);
            _ghost.SetActive(true);
            _ghost.name = "DragGhost";
            _ghost.transform.localScale = prefab.transform.localScale * PlacementScale;

            _preview = _ghost.AddComponent<CatalogPlacementPreview>();
            _preview.Initialize();
            _previewPlacer = FindAnyObjectByType<ObjectPlacer>();
            foreach (var col in _ghost.GetComponentsInChildren<Collider>())
                col.enabled = false;

            if (_activeEvent != null)
                UpdateGhostPosition(_activeEvent);
        }

        private void ApplyScaleToGhost()
        {
            if (_ghost == null) return;
            GameObject src = NetworkItem?.LoadedPrefab ?? ObjectData?.Prefab;
            Vector3 baseScale = src != null ? src.transform.localScale : Vector3.one;
            _ghost.transform.localScale = baseScale * PlacementScale;
            if (_activeEvent != null) UpdateGhostPosition(_activeEvent);
        }

        private void PlaceAtPosition(ObjectPlacer placer, Vector3 pos, Quaternion rotation, float scale, SandFoundation foundation)
        {
            if (!CanEdit) return;

            PlacedObject placed = null;
            if (NetworkItem?.LoadedPrefab != null)
            {
                var cmd = new PlaceNetworkObjectCommand(placer, NetworkItem, pos, rotation, scale, skipOffset: true, foundation: foundation);
                if (UndoManager.Instance != null) UndoManager.Instance.Execute(cmd); else cmd.Execute();
                placed = cmd.PlacedObject;
            }
            else if (ObjectData != null)
            {
                var cmd = new PlaceObjectCommand(placer, ObjectData, pos, rotation, scale, skipOffset: true, foundation: foundation);
                if (UndoManager.Instance != null) UndoManager.Instance.Execute(cmd); else cmd.Execute();
                placed = cmd.PlacedObject;
            }

            if (placed != null && !IsDragging)
            {
                GameManager.Instance?.SetToolMode(ToolMode.ObjectSelect);
                placer.SelectObject(placed);
            }
        }

        private void UpdateGhostPosition(PointerEventData eventData)
        {
            _canPlace = false;
            _foundation = null;
            if (_cam == null || _sand == null || _ghost == null || _previewPlacer == null) return;

            bool uneven = false;
            Ray ray = _cam.ScreenPointToRay(eventData.position);
            if (!InputHelper.IsPointerOverUI() && Physics.Raycast(ray, out RaycastHit hit, 100f) &&
                hit.collider.gameObject == _sand.gameObject)
            {
                Vector3 pos = hit.point;
                pos.y = _sand.SampleWorldHeight(pos);
                _ghost.transform.rotation = FacingViewer(_cam, pos);

                bool footprint = ObjectPlacer.UsesPlacementFootprint(ObjectData, NetworkItem);
                bool allowsFloating = NetworkItem?.AllowsFloating == true || ObjectData?.allowFloat == true;
                _ghost.transform.position = _previewPlacer.ResolveFoundationPlacement(pos, _ghost, _sand,
                    footprint, footprint && !allowsFloating, out uneven, out _foundation);
                _canPlace = true;
            }
            _sand.ShowFoundationPreview(_foundation);
            _preview?.ShowFeedback(_sand, _canPlace, eventData.position, uneven, _foundation != null);
        }

        private static Quaternion FacingViewer(UnityEngine.Camera camera, Vector3 position)
        {
            if (camera == null) return Quaternion.identity;
            var view = camera.transform;
            var viewHeading = Vector3.ProjectOnPlane(-view.forward, Vector3.up);
            var direction = Vector3.ProjectOnPlane(view.position - position, Vector3.up);
            // At a straight-down view, use the bottom of the screen as the viewer's side.
            if (viewHeading.sqrMagnitude < .0001f)
                direction = Vector3.ProjectOnPlane(-view.up, Vector3.up);
            else if (camera.orthographic || direction.sqrMagnitude < .0001f)
                direction = viewHeading;
            return Quaternion.LookRotation(direction, Vector3.up);
        }

    }
}
