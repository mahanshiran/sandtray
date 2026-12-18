using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Sandplay.Core;
using Sandplay.Data;
using Sandplay.Sand;

namespace Sandplay.Objects
{
    public partial class ObjectPlacer : MonoBehaviour
    {
        private const string AllowObjectsInAirPrefKey = "sandplay_allow_objects_in_air";

        public static bool AllowObjectsInAir
        {
            get => PlayerPrefs.GetInt(AllowObjectsInAirPrefKey, 0) == 1;
            set
            {
                PlayerPrefs.SetInt(AllowObjectsInAirPrefKey, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        [SerializeField] private ObjectCatalog _catalog;
        [SerializeField] private SandMesh _sandMesh;
        [SerializeField] private UnityEngine.Camera _cam;

        private SandplayObject _selectedCatalogObject;
        private GameObject _ghostPreview;
        private PlacedObject _selectedPlaced;

        private readonly List<PlacedObject> _placedObjects = new();
        public IReadOnlyList<PlacedObject> PlacedObjects => _placedObjects;
        public ObjectCatalog Catalog => _catalog;

        private bool _isDraggingObject;
        public bool IsDraggingSelection => (_isDraggingObject && _dragStarted) || (_movingGroup && _gestureMoved);
        private bool _dragStarted; // true once pointer exceeds drag threshold
        private Vector2 _pointerDownPos;
        private const float DragThreshold = 10f; // pixels
        private Vector3 _dragOffset;

        private Sandplay.UI.ObjectActionPanel _actionPanel;

        // Undo tracking for move/rotate/vertical
        private Vector3 _moveStartPos;
        private bool _dragRetainsHeight;
        private bool _dragPositionChanged;
        private SandFoundation _dragFoundation;
        private Quaternion _moveStartRot;

        // Copy/paste clipboard

        public void Initialize(ObjectCatalog catalog)
        {
            _catalog = catalog;
        }

        private void OnEnable()
        {
            EventBus.Subscribe<CatalogObjectSelectedEvent>(OnCatalogObjectSelected);
            EventBus.Subscribe<ToolModeChangedEvent>(OnToolModeChanged);
            EventBus.Subscribe<NetworkRoleAssignedEvent>(OnEditingRoleChanged);
        }

        private void OnDisable()
        {
            if (_sandMesh != null) _sandMesh.ClearFoundationPreview();
            CancelSelectionGesture();
            EventBus.Unsubscribe<CatalogObjectSelectedEvent>(OnCatalogObjectSelected);
            EventBus.Unsubscribe<ToolModeChangedEvent>(OnToolModeChanged);
            EventBus.Unsubscribe<NetworkRoleAssignedEvent>(OnEditingRoleChanged);
        }

        private void OnEditingRoleChanged(NetworkRoleAssignedEvent evt)
        {
            if (evt.Role != PlayerRole.Patient) StopEditingGesture();
        }

        public void StopEditingGesture()
        {
            _isDraggingObject = _dragStarted = false;
            _dragFoundation = null;
            _sandMesh?.ClearFoundationPreview();
            // Do not restore old poses over state received from the new editor.
            _groupStart = null;
            _boxSelecting = _movingGroup = false;
            if (_selectionRectangle != null) _selectionRectangle.gameObject.SetActive(false);
            _selectedCatalogObject = null;
            if (_ghostPreview != null) Destroy(_ghostPreview);
        }

        private void Start()
        {
            if (_sandMesh == null) _sandMesh = SandMesh.Instance;
            if (_cam == null) _cam = UnityEngine.Camera.main;
        }

        private void Update()
        {
            if (_cam == null || _sandMesh == null) return;
            if (InputHelper.IsInputBlocked || InputHelper.IsTextInputFocused) { CancelSelectionGesture(); return; }
            if (Sandplay.UI.ObjectTransformGizmo.BlocksWorldInput) return;
            if (HandleObjectDoubleTap()) return;
            if (HandleActiveSelectionGesture()) return;

            // Handle keyboard shortcuts first (works globally when keyboard is available)
            HandleKeyboardShortcuts();

            // Psychologists can only select objects, not modify them
            bool isPsychologist = GameManager.Instance != null && GameManager.Instance.IsPsychologist;
            // Observers cannot interact at all
            bool isObserver = GameManager.Instance != null && GameManager.Instance.IsObserver;

            if (isObserver) return;

            // Skip world input while the floating toolbar handles a transform drag.
            if (_actionPanel == null)
                _actionPanel = FindAnyObjectByType<Sandplay.UI.ObjectActionPanel>();
            if (_actionPanel != null && _actionPanel.IsActionActive) return;

            if (InputHelper.IsPointerOverUI())
            {
                if (_isDraggingObject && InputHelper.GetPointerUp()) CancelSelectionGesture();
                else if (_ghostPreview != null) _sandMesh.ClearFoundationPreview();
                return;
            }
            if (Sandplay.UI.CatalogDragHandler.IsDragging) return;
            var sandTool = FindAnyObjectByType<Sandplay.Sand.SandToolController>();
            if (sandTool != null && sandTool.IsDrawing) return;
            if (Sandplay.Camera.WalkModeController.Instance != null && Sandplay.Camera.WalkModeController.Instance.IsActive) return;

            // Psychologists cannot drag or modify objects
            if (!isPsychologist && HandleMultiSelectionPointer()) return;

            // Psychologists cannot drag or modify objects
            if (isPsychologist)
            {
                // Only allow selection
                if (InputHelper.GetPointerDown())
                {
                    Ray ray = _cam.ScreenPointToRay(InputHelper.GetPointerPosition());
                    if (Physics.Raycast(ray, out RaycastHit hit, 100f))
                    {
                        var placed = hit.collider.GetComponentInParent<PlacedObject>();
                        if (placed != null)
                        {
                            SelectObject(placed);
                            NetworkBootstrapper.Instance?.SendObjectSelection(_selectedPlaced != null ? _selectedPlaced.NetworkId : 0);
                        }
                        else if (_selectedPlaced != null)
                        {
                            SelectObject(null);
                            NetworkBootstrapper.Instance?.SendObjectSelection(0);
                        }
                    }
                    else if (_selectedPlaced != null)
                    {
                        SelectObject(null);
                        NetworkBootstrapper.Instance?.SendObjectSelection(0);
                    }
                }
                return;
            }

            // Handle horizontal drag in progress regardless of mode
            if (_isDraggingObject && _selectedPlaced != null)
            {
                if (InputHelper.GetPointerHeld())
                {
                    // Only begin moving once pointer exceeds drag threshold
                    if (!_dragStarted)
                    {
                        float dist = Vector2.Distance(InputHelper.GetPointerPosition(), _pointerDownPos);
                        if (dist < DragThreshold) return;
                        _dragStarted = true;
                    }

                    Ray dragRay = _cam.ScreenPointToRay(InputHelper.GetPointerPosition());

                    // Temporarily disable dragged object's colliders
                    var selfColliders = Array.FindAll(_selectedPlaced.GetComponentsInChildren<Collider>(), collider => collider.enabled);
                    foreach (var c in selfColliders) c.enabled = false;

                    // Use RaycastAll to find both sand and object hits
                    var hits = Physics.RaycastAll(dragRay, 100f);
                    PlacedObject hitPlaced = null;
                    RaycastHit sandHit = default;
                    bool foundSand = false;

                    foreach (var h in hits)
                    {
                        if (h.collider.gameObject == _sandMesh.gameObject)
                        {
                            sandHit = h;
                            foundSand = true;
                        }
                        else
                        {
                            var p = h.collider.GetComponentInParent<PlacedObject>();
                            if (p != null && p != _selectedPlaced)
                                hitPlaced = p;
                        }
                    }

                    if (hitPlaced != null && !_dragRetainsHeight)
                    {
                        // Stack on top of the other object
                        float topY = GetObjectTopY(hitPlaced);
                        float bottomOffset = GetObjectBottomOffset(_selectedPlaced);
                        Vector3 newPos = new Vector3(
                            hitPlaced.transform.position.x,
                            topY + bottomOffset,
                            hitPlaced.transform.position.z);
                        newPos = ClampToBounds(newPos, _selectedPlaced.gameObject);
                        _selectedPlaced.transform.position = newPos;
                        _dragFoundation = null;
                        _dragPositionChanged = true;
                        if (_selectedPlaced.Foundation != null)
                            _sandMesh.ShowFoundationPreview(null, _selectedPlaced.Foundation);
                    }
                    else if (foundSand)
                    {
                        Vector3 newPos = sandHit.point + new Vector3(_dragOffset.x, 0, _dragOffset.z);
                        newPos.y = _sandMesh.SampleWorldHeight(newPos);
                        bool footprint = UsesPlacementFootprint(_selectedPlaced.ObjectData, _selectedPlaced.NetworkItem);
                        newPos = ResolveFoundationPlacement(newPos, _selectedPlaced.gameObject, _sandMesh,
                            footprint, footprint && !_selectedPlaced.AllowsFloating && !_dragRetainsHeight,
                            out _, out _dragFoundation, _selectedPlaced);
                        if (_dragRetainsHeight) newPos.y = Mathf.Max(_moveStartPos.y, newPos.y);
                        _selectedPlaced.transform.position = newPos;
                        _dragPositionChanged = true;
                        if (_dragFoundation != null || _selectedPlaced.Foundation != null)
                            _sandMesh.ShowFoundationPreview(_dragFoundation, _selectedPlaced.Foundation);
                    }

                    // Re-enable colliders
                    foreach (var c in selfColliders) c.enabled = true;

                    return;
                }
                if (InputHelper.GetPointerUp())
                {
                    _isDraggingObject = false;
                    _sandMesh.ClearFoundationPreview();
                    if (_selectedPlaced != null && _selectedPlaced.transform.position != _moveStartPos)
                    {
                        var oldFoundation = _selectedPlaced.Foundation;
                        if (_dragPositionChanged) SetFoundation(_selectedPlaced, _dragFoundation);
                        var cmd = new MoveObjectCommand(_selectedPlaced, _moveStartPos, _moveStartRot,
                            _selectedPlaced.transform.position, _selectedPlaced.transform.rotation,
                            this, oldFoundation, _selectedPlaced.Foundation);
                        UndoManager.Instance?.Record(cmd);
                    }
                    _dragFoundation = null;
                    EventBus.Publish(new ObjectTransformedEvent { PlacedObject = _selectedPlaced });
                    return;
                }
            }

            // Tap on any object to select it (works in any tool mode)
            if (InputHelper.GetPointerDown())
            {
                // On mobile, skip object interaction when 2+ fingers are down (pinch/zoom)
                bool isMobile = Application.platform == RuntimePlatform.IPhonePlayer ||
                                Application.platform == RuntimePlatform.Android;
                if (isMobile && Input.touchCount >= 2) { /* let camera handle it */ }
                else
                {
                    Ray ray = _cam.ScreenPointToRay(InputHelper.GetPointerPosition());
                    if (Physics.Raycast(ray, out RaycastHit hit, 100f))
                    {
                        var placed = hit.collider.GetComponentInParent<PlacedObject>();
                        if (placed != null)
                        {
                            // On mobile: first tap selects, drag only starts if object was already selected
                            bool wasAlreadySelected = (placed == _selectedPlaced);
                            SelectObject(placed);
                            // Don't start dragging in walk mode — no free cursor
                            bool inWalkMode = GameManager.Instance != null &&
                                             GameManager.Instance.CurrentTool == ToolMode.WalkMode;
                            if (!inWalkMode && (!isMobile || wasAlreadySelected))
                            {
                                _isDraggingObject = true;
                                _dragStarted = false;
                                _pointerDownPos = InputHelper.GetPointerPosition();
                                _dragOffset = placed.transform.position - hit.point;
                                _moveStartPos = placed.transform.position;
                                _moveStartRot = placed.transform.rotation;
                                _dragFoundation = null;
                                _dragPositionChanged = false;
                                _dragRetainsHeight = placed.AllowsFloating && _sandMesh != null &&
                                    _moveStartPos.y > GetGroundedPosition(placed).y + .02f;
                            }
                            return; // Don't run sand tools on this click
                        }
                        else
                        {
                            // Clicked anything that isn't an object — deselect
                            if (_selectedPlaced != null)
                                SelectObject(null);
                        }
                    }
                    else
                    {
                        // Clicked empty space — deselect
                        if (_selectedPlaced != null)
                            SelectObject(null);
                    }
                } // end mobile multi-touch check
            }

            var mode = GameManager.Instance.CurrentTool;

            switch (mode)
            {
                case ToolMode.ObjectPlace:
                    HandlePlacementMode();
                    break;
                case ToolMode.ObjectRotate:
                    HandleRotateMode();
                    break;
            }
        }

        private void HandlePlacementMode()
        {
            if (_selectedCatalogObject == null || _selectedCatalogObject.Prefab == null) return;

            Ray ray = _cam.ScreenPointToRay(InputHelper.GetPointerPosition());
            if (Physics.Raycast(ray, out RaycastHit hit, 100f) && hit.collider.gameObject == _sandMesh.gameObject)
            {
                // Update ghost preview position
                if (_ghostPreview == null)
                    CreateGhostPreview();

                Vector3 pos = hit.point;
                pos.y = _sandMesh.SampleWorldHeight(pos);
                bool footprint = UsesPlacementFootprint(_selectedCatalogObject, null);
                pos = ResolveFoundationPlacement(pos, _ghostPreview, _sandMesh, footprint,
                    footprint && !_selectedCatalogObject.allowFloat, out _, out var foundation);
                _ghostPreview.transform.position = pos;
                _sandMesh.ShowFoundationPreview(foundation);

                if (InputHelper.GetPointerDown())
                {
                    _sandMesh.ClearFoundationPreview();
                    var cmd = new PlaceObjectCommand(this, _selectedCatalogObject, pos, Quaternion.identity,
                        ObjectSizing.Valid(_selectedCatalogObject.objectSize), skipOffset: true, foundation: foundation);
                    UndoManager.Instance?.Execute(cmd);
                }
            }
            else _sandMesh.ClearFoundationPreview();
        }

        private void HandleRotateMode()
        {
            if (_selectedPlaced == null) return;

            if (InputHelper.GetPointerDown())
            {
                _moveStartPos = _selectedPlaced.transform.position;
                _moveStartRot = _selectedPlaced.transform.rotation;
            }

            if (InputHelper.GetPointerHeld())
            {
                Vector2 delta = InputHelper.GetPointerDelta();
                var config = GameManager.Instance.Config;
                _selectedPlaced.transform.Rotate(Vector3.up, delta.x * config.ObjectRotationSpeed * Time.deltaTime, Space.World);
            }

            if (InputHelper.GetPointerUp())
            {
                if (_selectedPlaced != null && _selectedPlaced.transform.rotation != _moveStartRot)
                {
                    var cmd = new MoveObjectCommand(_selectedPlaced, _moveStartPos, _moveStartRot,
                        _selectedPlaced.transform.position, _selectedPlaced.transform.rotation);
                    UndoManager.Instance?.Record(cmd);
                }
                EventBus.Publish(new ObjectTransformedEvent { PlacedObject = _selectedPlaced });
            }
        }

        /// <summary>
        /// Handle keyboard shortcuts for copy/paste/delete operations.
        /// Works when keyboard is available (desktop/iPad with keyboard).
        /// </summary>
        private void HandleKeyboardShortcuts()
        {
            if (!Input.anyKeyDown) return;
            if (InputHelper.IsInputBlocked || InputHelper.IsTextInputFocused) return;
            if (_isDraggingObject || Sandplay.UI.CatalogDragHandler.IsDragging) return;
            if (Sandplay.Camera.WalkModeController.Instance != null && Sandplay.Camera.WalkModeController.Instance.IsActive) return;
            var sandTool = FindAnyObjectByType<Sandplay.Sand.SandToolController>();
            if (sandTool != null && sandTool.IsDrawing) return;
            if (_actionPanel == null) _actionPanel = FindAnyObjectByType<Sandplay.UI.ObjectActionPanel>();
            if (_actionPanel != null && !_actionPanel.transform.parent.gameObject.activeInHierarchy) return;
            if (_actionPanel != null && _actionPanel.IsActionActive) return;
            // Do not steal arrow keys from other UI controls. Toolbar buttons are allowed.
            var focused = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
            if (focused != null && focused.activeInHierarchy &&
                focused.GetComponentInParent<Sandplay.UI.ObjectActionPanel>() == null) return;
            if (InputHelper.IsPointerOverUI())
            {
                var events = UnityEngine.EventSystems.EventSystem.current;
                var hits = new List<UnityEngine.EventSystems.RaycastResult>();
                events.RaycastAll(new UnityEngine.EventSystems.PointerEventData(events)
                    { position = Input.mousePosition }, hits);
                if (hits.Count == 0 || hits[0].gameObject.GetComponentInParent<Sandplay.UI.ObjectActionPanel>() == null) return;
            }

            // Check if user is psychologist or observer (no edit permissions)
            bool isPsychologist = GameManager.Instance != null && GameManager.Instance.IsPsychologist;
            bool isObserver = GameManager.Instance != null && GameManager.Instance.IsObserver;
            if (isPsychologist || isObserver) return;

            if (KeyboardShortcuts.Pressed(ShortcutAction.Copy))
            {
                CopySelection();
                return;
            }
            if (KeyboardShortcuts.Pressed(ShortcutAction.Paste))
            {
                PasteSelection();
                return;
            }
            if (KeyboardShortcuts.Pressed(ShortcutAction.Duplicate))
            {
                if (_selectedPlaced != null)
                {
                    _actionPanel?.ShowKeyboardHints();
                    if (_selection.Count > 1) DuplicateSelection();
                    else DuplicateObject(_selectedPlaced);
                }
                return;
            }
            if (KeyboardShortcuts.Pressed(ShortcutAction.Delete))
            {
                if (_selectedPlaced != null && (_selectedPlaced.ObjectData != null || _selectedPlaced.NetworkItem != null))
                    DeleteSelection();
                return;
            }
            if (_selectedPlaced == null || _actionPanel == null || !_actionPanel.isActiveAndEnabled) return;
            bool fine = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (KeyboardShortcuts.Pressed(ShortcutAction.Raise)) _actionPanel.ApplyKeyboardStep(0, 1, fine);
            else if (KeyboardShortcuts.Pressed(ShortcutAction.Lower)) _actionPanel.ApplyKeyboardStep(0, -1, fine);
            else if (KeyboardShortcuts.Pressed(ShortcutAction.RotateLeft)) _actionPanel.ApplyKeyboardStep(1, -1, fine);
            else if (KeyboardShortcuts.Pressed(ShortcutAction.RotateRight)) _actionPanel.ApplyKeyboardStep(1, 1, fine);
            else if (KeyboardShortcuts.Pressed(ShortcutAction.Enlarge)) _actionPanel.ApplyKeyboardStep(2, 1, fine);
            else if (KeyboardShortcuts.Pressed(ShortcutAction.Shrink)) _actionPanel.ApplyKeyboardStep(2, -1, fine);
        }

        public PlacedObject PlaceObject(SandplayObject data, Vector3 position, Quaternion rotation, float scale, bool skipOffset = false, bool placementFeedback = true)
        {
            if (data == null || data.Prefab == null) return null;

            GameObject go = Instantiate(data.Prefab, position, rotation);
            go.SetActive(true);
            // Preserve the template's pre-baked scale; multiply by the placement scale factor
            go.transform.localScale = data.Prefab.transform.localScale * scale;

            if (!skipOffset)
                go.transform.position = ResolveSandPlacement(position, go, _sandMesh, UsesPlacementFootprint(data, null), out _);

            var placed = go.GetComponent<PlacedObject>();
            if (placed == null)
                placed = go.AddComponent<PlacedObject>();
            placed.ObjectData = data;

            // Ensure all renderers cast and receive shadows
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                r.receiveShadows = true;
            }

            // Ensure a collider on the ROOT for selection raycasting.
            // GLB imports may have child colliders that don't cover the full model,
            // so always add a fitted BoxCollider on the root.
            var rootCol = go.GetComponent<BoxCollider>();
            if (rootCol == null)
                rootCol = go.AddComponent<BoxCollider>();
            // Auto-fit to combined renderer bounds
            var collRenderers = go.GetComponentsInChildren<Renderer>();
            if (collRenderers.Length > 0)
            {
                Bounds bounds = collRenderers[0].bounds;
                foreach (var r in collRenderers)
                    bounds.Encapsulate(r.bounds);
                rootCol.center = go.transform.InverseTransformPoint(bounds.center);
                // Transform world-space size into local space
                rootCol.size = new Vector3(
                    bounds.size.x / go.transform.lossyScale.x,
                    bounds.size.y / go.transform.lossyScale.y,
                    bounds.size.z / go.transform.lossyScale.z);
            }

            ModelCollision.Install(go);
            _placedObjects.Add(placed);
            EventBus.Publish(new ObjectPlacedEvent { PlacedObject = placed, PlacementFeedback = placementFeedback });
            if (placementFeedback) Sandplay.UI.UITapHaptics.ObjectPlaced();

            return placed;
        }

        /// <summary>
        /// Place a network-loaded GameObject (no SandplayObject ScriptableObject).
        /// The <paramref name="item"/> reference is stored on the resulting PlacedObject
        /// so the session serializer can record the API UUID.
        /// </summary>
        public PlacedObject PlaceNetworkObject(NetworkCatalogItem item, Vector3 position, Quaternion rotation, float scale, bool skipOffset = false, bool placementFeedback = true)
        {
            if (item == null) return null;
            SmartLinearCatalog.EnsureTemplate(item);
            if (item.LoadedPrefab == null) return null;

            GameObject go = Instantiate(item.LoadedPrefab, position, rotation);
            go.hideFlags = HideFlags.None;
            go.SetActive(true);
            go.transform.localScale = item.LoadedPrefab.transform.localScale * scale;
            if (LinearObjectState.TryParse(item.id, out var linearState))
                go.GetComponent<SmartLinearObject>().Apply(linearState);

            if (!skipOffset)
                go.transform.position = ResolveSandPlacement(position, go, _sandMesh, UsesPlacementFootprint(null, item), out _);

            var placed = go.GetComponent<PlacedObject>();
            if (placed == null) placed = go.AddComponent<PlacedObject>();
            placed.NetworkItem = item;

            // Root collider for selection raycasting.
            // Use Unity-aware null check (not ??) to handle destroyed/stale components
            // that the GLB importer may have left behind.
            var rootCol = go.GetComponent<BoxCollider>();
            if (rootCol == null) rootCol = go.AddComponent<BoxCollider>();
            var collRenderers = go.GetComponentsInChildren<Renderer>();
            if (collRenderers.Length > 0 && rootCol != null)
            {
                Bounds b = collRenderers[0].bounds;
                foreach (var r in collRenderers) b.Encapsulate(r.bounds);
                rootCol.center = go.transform.InverseTransformPoint(b.center);
                rootCol.size = new Vector3(
                    b.size.x / go.transform.lossyScale.x,
                    b.size.y / go.transform.lossyScale.y,
                    b.size.z / go.transform.lossyScale.z);
            }

            ModelCollision.Install(go);
            _placedObjects.Add(placed);
            EventBus.Publish(new ObjectPlacedEvent { PlacedObject = placed, PlacementFeedback = placementFeedback });
            if (placementFeedback) Sandplay.UI.UITapHaptics.ObjectPlaced();
            return placed;
        }

        /// <summary>
        /// Duplicate a local or downloaded catalog object beside the source. The copy keeps
        /// the exact rotation, scale, and vertical placement; it prefers screen-right and
        /// automatically uses screen-left when the right side is too close to a tray wall.
        /// </summary>
        public PlacedObject DuplicateObject(PlacedObject source, Vector3? sharedOffset = null, bool select = true)
        {
            if (source == null || source.gameObject == null) return null;
            if (SmartLinearObject.AwaitingConfirmation(source)) return null;
            if (source.ObjectData == null && source.NetworkItem == null) return null;

            Vector3 screenRight = _cam != null
                ? Vector3.ProjectOnPlane(_cam.transform.right, Vector3.up).normalized
                : Vector3.right;
            if (screenRight.sqrMagnitude < 0.001f) screenRight = Vector3.right;

            var renderers = source.GetComponentsInChildren<Renderer>();
            float separation = 0.5f;
            if (renderers.Length > 0)
            {
                Bounds bounds = renderers[0].bounds;
                foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                separation = Mathf.Max(0.35f, Mathf.Max(bounds.size.x, bounds.size.z) + 0.12f);
            }

            Vector3 right = ClampToBounds(source.transform.position + screenRight * separation, source.gameObject);
            Vector3 left = ClampToBounds(source.transform.position - screenRight * separation, source.gameObject);
            float rightDistance = Vector2.Distance(
                new Vector2(source.transform.position.x, source.transform.position.z),
                new Vector2(right.x, right.z));
            float leftDistance = Vector2.Distance(
                new Vector2(source.transform.position.x, source.transform.position.z),
                new Vector2(left.x, left.z));
            Vector3 duplicatePosition = rightDistance >= leftDistance ? right : left;
            if (sharedOffset.HasValue) duplicatePosition = source.transform.position + sharedOffset.Value;

            float relativeScale = source.Serialize().Scale;
            PlacedObject duplicate;
            if (source.ObjectData != null)
            {
                var command = new PlaceObjectCommand(this, source.ObjectData, duplicatePosition,
                    source.transform.rotation, relativeScale, skipOffset: true);
                ExecutePlacementCommand(command);
                duplicate = command.PlacedObject;
            }
            else
            {
                var command = new PlaceNetworkObjectCommand(this, source.NetworkItem, duplicatePosition,
                    source.transform.rotation, relativeScale, skipOffset: true);
                ExecutePlacementCommand(command);
                duplicate = command.PlacedObject;
            }

            if (duplicate != null)
            {
                if (select) SelectObject(duplicate);
                if (duplicate.NetworkId != 0)
                    NetworkBootstrapper.Instance?.SendObjectSelection(duplicate.NetworkId);
                Debug.Log($"[ObjectPlacer] Duplicated object: {GetObjectDisplayName(source)}");
            }
            return duplicate;
        }

        private static void ExecutePlacementCommand(ICommand command)
        {
            if (UndoManager.Instance != null)
                UndoManager.Instance.Execute(command);
            else
                command.Execute();
        }

        private static string GetObjectDisplayName(PlacedObject obj)
        {
            if (obj == null) return "Object";
            if (obj.ObjectData != null) return obj.ObjectData.DisplayName;
            if (obj.NetworkItem != null) return obj.NetworkItem.display_name;
            return "Object";
        }

        public void RemoveObject(PlacedObject obj)
        {
            if (obj == null) return;
            SetFoundation(obj, null);
            if (_selection.Contains(obj))
            {
                var remaining = new List<PlacedObject>(_selection);
                remaining.Remove(obj);
                SetSelection(remaining);
            }
            _placedObjects.Remove(obj);
            EventBus.Publish(new ObjectRemovedEvent { PlacedObject = obj });

            // Disable colliders before destroying so settle raycasts ignore it
            foreach (var c in obj.GetComponentsInChildren<Collider>())
                c.enabled = false;
            if (Application.isPlaying)
                Destroy(obj.gameObject);
            else
                DestroyImmediate(obj.gameObject);

            if (!_batchMembership) SettleFloatingObjects();
        }

        /// <summary>
        /// Re-settles any objects left floating after a removal.
        /// Processes lowest-Y first so cascading stacks resolve correctly.
        /// </summary>
        private void SettleFloatingObjects()
        {
            if (_sandMesh == null || AllowObjectsInAir) return;

            var sorted = new List<PlacedObject>(_placedObjects);
            sorted.Sort((a, b) => a.transform.position.y.CompareTo(b.transform.position.y));

            foreach (var obj in sorted)
            {
                if (obj == null || obj.AllowsFloating) continue;

                var grounded = GetGroundedPosition(obj);

                // Only check objects whose bottom is above the sand surface
                if (obj.transform.position.y <= grounded.y + 0.01f) continue;

                // Raycast downward to see if still supported by another object
                var selfColliders = Array.FindAll(obj.GetComponentsInChildren<Collider>(), collider => collider.enabled);
                foreach (var c in selfColliders) c.enabled = false;

                bool supported = false;
                Ray ray = new Ray(obj.transform.position, Vector3.down);
                foreach (var hit in Physics.RaycastAll(ray, obj.transform.position.y + 10f))
                {
                    var p = hit.collider.GetComponentInParent<PlacedObject>();
                    if (p != null && p != obj)
                    {
                        supported = true;
                        break;
                    }
                }

                foreach (var c in selfColliders) c.enabled = true;

                if (!supported)
                    obj.transform.position = grounded;
            }
        }

        public void RemoveSelected()
        {
            if (_selectedPlaced != null)
                RemoveObject(_selectedPlaced);
        }

        public void SelectObject(PlacedObject obj)
        {
            SetSelection(obj == null ? new PlacedObject[0] : new[] { obj });
        }

        /// <summary>
        /// Called by NetworkBootstrapper to show an object selection from another client.
        /// Does not send a network message (avoid loops).
        /// </summary>
        public void SelectNetworkObject(PlacedObject obj)
        {
            SetSelection(obj == null ? new PlacedObject[0] : new[] { obj }, false);
        }

        /// <summary>
        /// Called by NetworkBootstrapper to clear network selection.
        /// </summary>
        public void DeselectNetworkSelection()
        {
            SetSelection(new PlacedObject[0], false);
        }

        private float GetObjectTopY(PlacedObject obj)
        {
            var renderers = obj.GetComponentsInChildren<Renderer>();
            float maxY = obj.transform.position.y + 0.3f;
            foreach (var r in renderers)
            {
                if (r.bounds.max.y > maxY)
                    maxY = r.bounds.max.y;
            }
            return maxY;
        }

        /// <summary>
        /// Move an object from the tray floor to a short distance above the sand.
        /// On release, the toolbar decides whether it should fall or remain in air.
        /// </summary>
        public void MoveObjectVertically(PlacedObject obj, float worldDeltaY)
        {
            if (obj == null || _sandMesh == null) return;

            float bottomOffset = GetObjectBottomOffset(obj);
            float sandY = _sandMesh.SampleWorldHeight(obj.transform.position);
            float minY = bottomOffset;
            float liftRange = GameManager.Instance != null && GameManager.Instance.Config != null
                ? Mathf.Max(1f, GameManager.Instance.Config.SandMaxHeight)
                : 2f;
            float maxY = sandY + bottomOffset + liftRange;

            Vector3 pos = obj.transform.position;
            pos.y = Mathf.Clamp(pos.y + worldDeltaY, minY, maxY);
            obj.transform.position = pos;
        }

        /// <summary>
        /// Drops an object onto the highest object beneath it, or onto the sand.
        /// Rotation is intentionally preserved so uneven sand does not unexpectedly tip models.
        /// </summary>
        public void DropObject(PlacedObject obj, Action onComplete = null)
        {
            if (obj == null || _sandMesh == null || AllowObjectsInAir || obj.AllowsFloating)
            {
                onComplete?.Invoke();
                return;
            }
            StartCoroutine(DropObjectRoutine(obj, onComplete));
        }

        private IEnumerator DropObjectRoutine(PlacedObject obj, Action onComplete)
        {
            float bottomOffset = GetObjectBottomOffset(obj);
            float landingY = GetGroundedPosition(obj).y;
            float currentBottom = obj.transform.position.y - bottomOffset;

            // Ignore the falling object's own colliders while finding support below it.
            var selfColliders = Array.FindAll(obj.GetComponentsInChildren<Collider>(), collider => collider.enabled);
            foreach (var collider in selfColliders)
                collider.enabled = false;

            var rayOrigin = obj.transform.position + Vector3.up * 0.1f;
            foreach (var hit in Physics.RaycastAll(
                rayOrigin, Vector3.down, rayOrigin.y + 10f))
            {
                var support = hit.collider.GetComponentInParent<PlacedObject>();
                if (support == null || support == obj) continue;
                if (hit.point.y > currentBottom + 0.05f) continue;
                landingY = Mathf.Max(landingY, hit.point.y + bottomOffset);
            }

            foreach (var collider in selfColliders)
                collider.enabled = true;

            if (obj == null)
            {
                onComplete?.Invoke();
                yield break;
            }

            Vector3 pos = obj.transform.position;
            if (pos.y <= landingY)
            {
                // The user intentionally pushed it into the sand; keep that depth.
                onComplete?.Invoke();
                yield break;
            }

            float fallSpeed = 0f;
            const float gravity = 18f;
            while (obj != null && obj.transform.position.y > landingY + 0.001f)
            {
                fallSpeed += gravity * Time.deltaTime;
                pos = obj.transform.position;
                pos.y = Mathf.Max(landingY, pos.y - fallSpeed * Time.deltaTime);
                obj.transform.position = pos;
                yield return null;
            }

            if (obj != null)
            {
                pos = obj.transform.position;
                pos.y = landingY;
                obj.transform.position = pos;
            }
            onComplete?.Invoke();
        }

        /// <summary>
        /// Returns the offset from the object's pivot to its bottom (always >= 0).
        /// Repositions a placed object so its bottom sits on the sand surface.
        /// </summary>
        public void SnapToGround(PlacedObject obj)
        {
            if (obj == null || _sandMesh == null) return;
            obj.transform.position = GetGroundedPosition(obj);
        }

        private Vector3 GetGroundedPosition(PlacedObject obj)
        {
            Vector3 pos = obj.transform.position;
            pos.y = _sandMesh.SampleWorldHeight(pos);
            bool footprint = UsesPlacementFootprint(obj.ObjectData, obj.NetworkItem);
            return ResolveSandPlacement(pos, obj.gameObject, _sandMesh, footprint, out _, clampToTray: false);
        }

        /// <summary>
        /// Used to ensure the object's lowest point touches the floor/sand.
        /// </summary>
        private float GetObjectBottomOffset(PlacedObject obj)
            => GetModelBottomOffset(obj.gameObject);

        private static float GetModelBottomOffset(GameObject model)
        {
            var renderers = model.GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                Bounds bounds = renderers[0].bounds;
                foreach (var r in renderers)
                    bounds.Encapsulate(r.bounds);
                return model.transform.position.y - bounds.min.y;
            }
            return 0f;
        }

        /// <summary>
        /// Clamps a position so the object's renderer bounds stay inside the sandbox walls.
        /// </summary>
        public Vector3 ClampPlacementToBounds(Vector3 pos, GameObject obj) => ClampToBounds(pos, obj);

        internal static bool UsesPlacementFootprint(SandplayObject data, NetworkCatalogItem item) =>
            item != null ? string.Equals(item.category, "buildings", StringComparison.OrdinalIgnoreCase)
                : data != null && data.Category == ObjectCategory.Buildings;

        internal bool TryFindCatalogTapPosition(SandMesh sand, GameObject model, out Vector3 position)
        {
            const float objectClearance = .06f;
            const float rimClearance = .02f;
            var bounds = ModelBounds(model);
            Vector3 trayCenter = sand.transform.position;
            Vector2 halfTray = new Vector2(sand.Width, sand.Depth) * .5f - Vector2.one * rimClearance;
            float radius = Mathf.Min(halfTray.x, halfTray.y);
            Vector2 halfSize = new Vector2(bounds.extents.x, bounds.extents.z);
            var blocked = new List<Rect>(_placedObjects.Count);
            var xs = new List<float> { 0f };
            foreach (var placed in _placedObjects)
            {
                if (placed == null || !placed.gameObject.activeInHierarchy) continue;
                Bounds existing = ObjectBounds(placed);
                var area = Rect.MinMaxRect(
                    existing.min.x - trayCenter.x - halfSize.x - objectClearance,
                    existing.min.z - trayCenter.z - halfSize.y - objectClearance,
                    existing.max.x - trayCenter.x + halfSize.x + objectClearance,
                    existing.max.z - trayCenter.z + halfSize.y + objectClearance);
                blocked.Add(area);
                xs.Add(area.xMin);
                xs.Add(area.xMax);
            }

            // The nearest clear footprint center lies on an axis or the edge
            // of an expanded obstacle. The tray limit can only remove candidates.
            xs.Sort((a, b) => Mathf.Abs(a).CompareTo(Mathf.Abs(b)));
            blocked.Sort((a, b) => a.yMin.CompareTo(b.yMin));
            float bestDistance = float.PositiveInfinity;
            Vector2 best = default;
            foreach (float x in xs)
            {
                if (x * x >= bestDistance || Mathf.Abs(x) + halfSize.x > halfTray.x) break;
                float z = ClosestClearZ(x);
                var center = new Vector2(x, z);
                if (center.sqrMagnitude >= bestDistance || Mathf.Abs(z) + halfSize.y > halfTray.y) continue;
                var farCorner = new Vector2(Mathf.Abs(x), Mathf.Abs(z)) + halfSize;
                if (sand.IsCircular && farCorner.sqrMagnitude > radius * radius) continue;
                bestDistance = center.sqrMagnitude;
                best = center;
            }

            position = default;
            if (float.IsPositiveInfinity(bestDistance)) return false;
            Vector3 offset = bounds.center - model.transform.position;
            position = trayCenter + new Vector3(best.x - offset.x, 0f, best.y - offset.z);
            position.y = sand.SampleWorldHeight(position);
            return true;

            float ClosestClearZ(float x)
            {
                // Merge the blocked spans at this x. Only the span covering zero
                // can move the nearest point away from the centerline.
                float start = float.NegativeInfinity;
                float end = float.NegativeInfinity;
                foreach (var area in blocked)
                {
                    if (x <= area.xMin || x >= area.xMax) continue;
                    if (area.yMin >= end)
                    {
                        if (end > 0f) break;
                        if (area.yMin >= 0f) return 0f;
                        start = area.yMin;
                    }
                    end = Mathf.Max(end, area.yMax);
                }
                return end <= 0f ? 0f : (-start < end ? start : end);
            }
        }

        internal Vector3 ResolveFoundationPlacement(Vector3 pos, GameObject model, SandMesh sand, bool footprint,
            bool levelSand, out bool uneven, out SandFoundation foundation, PlacedObject moving = null, bool clampToTray = true)
        {
            pos = ResolveSandPlacement(pos, model, sand, footprint, out uneven, clampToTray);
            foundation = null;
            if (!levelSand || sand == null) return pos;
            var reserved = new HashSet<int>();
            foreach (var placed in _placedObjects)
                if (placed != null && placed != moving) placed.Foundation?.ProtectCells(sand, reserved);
            float bottom = GetModelBottomOffset(model);
            var old = moving != null ? moving.Foundation : null;
            foundation = SandFoundation.Build(sand, model, pos, bottom, reserved, old?.Fits(sand) == true ? old : null);
            if (foundation != null)
            {
                pos.y = foundation.WorldHeight(sand) + bottom;
                uneven = false;
            }
            return pos;
        }

        internal void SetFoundation(PlacedObject placed, SandFoundation foundation)
        {
            if (placed == null || placed.Foundation == foundation) return;
            placed.Foundation?.Apply(_sandMesh, restore: true);
            placed.Foundation = foundation;
            foundation?.Apply(_sandMesh, restore: false);
        }

        internal Vector3 ResolveSandPlacement(Vector3 pos, GameObject model, SandMesh sand, bool useFootprint,
            out bool uneven, bool clampToTray = true)
        {
            uneven = false;
            var renderers = model.GetComponentsInChildren<Renderer>();
            var root = model.transform;
            Bounds worldBounds = new Bounds(root.position, Vector3.zero);
            if (renderers.Length > 0)
            {
                worldBounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++) worldBounds.Encapsulate(renderers[i].bounds);
            }
            if (clampToTray) pos = ClampToBounds(pos, model, worldBounds, useFootprint);
            if (renderers.Length == 0) return pos;
            if (useFootprint && sand != null)
            {
                // Measure in model space so a rotated building doesn't sample the
                // empty corners of its world-aligned bounds.
                var footprint = default(Bounds);
                bool first = true;
                foreach (var renderer in renderers)
                {
                    var toRoot = root.worldToLocalMatrix * renderer.localToWorldMatrix;
                    var bounds = renderer.localBounds;
                    Vector3 min = bounds.min, max = bounds.max;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        var point = toRoot.MultiplyPoint3x4(new Vector3(
                            (corner & 1) == 0 ? min.x : max.x,
                            (corner & 2) == 0 ? min.y : max.y,
                            (corner & 4) == 0 ? min.z : max.z));
                        if (first) { footprint = new Bounds(point, Vector3.zero); first = false; }
                        else footprint.Encapsulate(point);
                    }
                }

                Vector3 nearLeft = pos + root.TransformVector(footprint.min);
                Vector3 across = root.TransformVector(new Vector3(footprint.size.x, 0, 0));
                Vector3 along = root.TransformVector(new Vector3(0, 0, footprint.size.z));
                float spacing = Mathf.Max(.001f, .5f * Mathf.Min(sand.Width, sand.Depth) / Mathf.Max(1, sand.Resolution - 1));
                int columns = Mathf.Clamp(Mathf.CeilToInt(across.magnitude / spacing), 4, 24);
                int rows = Mathf.Clamp(Mathf.CeilToInt(along.magnitude / spacing), 4, 24);
                float highest = float.NegativeInfinity;
                float lowest = float.PositiveInfinity;
                for (int row = 0; row <= rows; row++)
                    for (int column = 0; column <= columns; column++)
                    {
                        var sample = nearLeft + across * (column / (float)columns) + along * (row / (float)rows);
                        float height = sand.SampleWorldHeight(sample);
                        highest = Mathf.Max(highest, height);
                        lowest = Mathf.Min(lowest, height);
                    }
                pos.y = highest;
                uneven = highest - lowest > Mathf.Max(.06f, worldBounds.size.y * .08f);
            }
            pos.y += root.position.y - worldBounds.min.y;
            return pos;
        }

        private Vector3 ClampToBounds(Vector3 pos, GameObject obj, Bounds? modelBounds = null, bool fitOffset = false)
        {
            var config = GameManager.Instance?.Config;
            if (config == null) return pos;
            float halfW = config.SandboxWidth * 0.5f;
            float halfD = config.SandboxDepth * 0.5f;

            if (!modelBounds.HasValue)
            {
                var renderers = obj.GetComponentsInChildren<Renderer>();
                var bounds = renderers.Length > 0 ? renderers[0].bounds : new Bounds(obj.transform.position, Vector3.zero);
                for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
                modelBounds = bounds;
            }
            var extentX = modelBounds.Value.extents.x;
            var extentZ = modelBounds.Value.extents.z;
            var offset = modelBounds.Value.center - obj.transform.position;

            if (config.CircularTray)
            {
                // Keep the renderer's full footprint inside the round rim, including off-center pivots.
                float available = Mathf.Max(0, Mathf.Min(halfW, halfD) - new Vector2(extentX, extentZ).magnitude);
                Vector2 center = Vector2.ClampMagnitude(new Vector2(pos.x + offset.x, pos.z + offset.z), available);
                pos.x = center.x - offset.x; pos.z = center.y - offset.z;
                return pos;
            }
            if (fitOffset || obj.GetComponent<SmartLinearObject>() != null)
            {
                float marginX = Mathf.Max(0, halfW - extentX);
                float marginZ = Mathf.Max(0, halfD - extentZ);
                pos.x = Mathf.Clamp(pos.x + offset.x, -marginX, marginX) - offset.x;
                pos.z = Mathf.Clamp(pos.z + offset.z, -marginZ, marginZ) - offset.z;
                return pos;
            }
            pos.x = Mathf.Clamp(pos.x, -halfW + extentX, halfW - extentX);
            pos.z = Mathf.Clamp(pos.z, -halfD + extentZ, halfD - extentZ);
            return pos;
        }

        public PlacedObject GetSelected() => _selectedPlaced;

        public void ClearAll()
        {
            SelectObject(null);
            foreach (var obj in _placedObjects.ToArray())
            {
                if (obj != null) Destroy(obj.gameObject);
            }
            _placedObjects.Clear();
        }

        private void OnCatalogObjectSelected(CatalogObjectSelectedEvent evt)
        {
            _selectedCatalogObject = evt.ObjectData;
            DestroyGhostPreview();
            if (_selectedCatalogObject != null)
                GameManager.Instance.SetToolMode(ToolMode.ObjectPlace);
        }

        private void OnToolModeChanged(ToolModeChangedEvent evt)
        {
            if (evt.NewMode != ToolMode.ObjectSelect && evt.NewMode != ToolMode.None)
                CancelSelectionGesture();
            if (evt.NewMode != ToolMode.ObjectPlace)
            {
                _selectedCatalogObject = null;
                DestroyGhostPreview();
            }
        }

        private void CreateGhostPreview()
        {
            if (_selectedCatalogObject == null || _selectedCatalogObject.Prefab == null) return;
            _ghostPreview = Instantiate(_selectedCatalogObject.Prefab);
            _ghostPreview.SetActive(true);
            _ghostPreview.name = "GhostPreview";
            _ghostPreview.transform.rotation = Quaternion.identity;
            _ghostPreview.transform.localScale = _selectedCatalogObject.Prefab.transform.localScale * ObjectSizing.Valid(_selectedCatalogObject.objectSize);

            // Make translucent
            foreach (var r in _ghostPreview.GetComponentsInChildren<Renderer>())
            {
                foreach (var mat in r.materials)
                {
                    Color c = mat.color;
                    c.a = 0.5f;
                    mat.color = c;
                    mat.SetFloat("_Mode", 3); // Transparent
                    mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    mat.SetInt("_ZWrite", 0);
                    mat.DisableKeyword("_ALPHATEST_ON");
                    mat.EnableKeyword("_ALPHABLEND_ON");
                    mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    mat.renderQueue = 3000;
                }
            }

            // Disable colliders on ghost
            foreach (var col in _ghostPreview.GetComponentsInChildren<Collider>())
                col.enabled = false;
        }

        private void DestroyGhostPreview()
        {
            if (_ghostPreview != null)
            {
                _sandMesh?.ClearFoundationPreview();
                Destroy(_ghostPreview);
                _ghostPreview = null;
            }
        }
    }
}
