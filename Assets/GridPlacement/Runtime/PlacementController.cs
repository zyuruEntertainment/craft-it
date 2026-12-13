using System.Collections.Generic;
using CraftIt.Cameras;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

namespace CraftIt.Placement
{
    /// <summary>
    /// Runtime build mode. Only active while the camera is in top-down view so
    /// the unlocked mouse never fights the first-person look controls.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlacementController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private GridPlacementSettings _settings;
        [SerializeField] private PlacementCatalog _catalog;
        [SerializeField] private Terrain _terrain;
        [SerializeField] private Camera _camera;
        [SerializeField] private CameraPerspectiveToggle _cameraToggle;
        [SerializeField] private PlayerInput _playerInput;
        [SerializeField] private NavMeshSurface _navMeshSurface;

        [Header("Save / Load")]
        [SerializeField] private bool _loadOnStart = true;
        [SerializeField] private bool _saveOnPlace;

        [Header("HUD")]
        [SerializeField] private bool _showBuildHud = true;

        private InputAction _buildAction;
        private InputAction _placeAction;
        private InputAction _buildConfirmAction;
        private InputAction _buildMoveAction;
        private InputAction _moveAction;
        private InputAction _rotateLeftAction;
        private InputAction _rotateRightAction;
        private InputAction _removeAction;
        private readonly InputAction[] _selectActions = new InputAction[9];

        private FirstPersonController _firstPersonController;
        private bool _fpcWasEnabled;
        private bool _moveWasEnabled;
        private float _nextBuildMoveTime;

        private readonly HashSet<Vector2Int> _occupied = new HashSet<Vector2Int>();
        private readonly Collider[] _overlapBuffer = new Collider[32];
        private readonly List<Bounds> _playerBounds = new List<Bounds>();
        private readonly Dictionary<string, GameObject> _ghostCache = new Dictionary<string, GameObject>();

        private bool _buildMode;
        private bool _pendingBuildMode;
        private int _selectedIndex = -1;
        private float _rotationY;
        private Quaternion _currentBaseRotation = Quaternion.identity;
        private GameObject _ghost;
        private Renderer[] _ghostRenderers = System.Array.Empty<Renderer>();
        private Material _validMaterial;
        private Material _invalidMaterial;

        private Vector2Int _currentBaseCell;
        private Vector2Int _currentFootprint;
        private Vector3 _currentCenter;
        private bool _currentValid;

        private bool _rebakeRequested;
        private bool _rebakeQueued;
        private AsyncOperation _navMeshUpdate;
        private float _rebakeAt;
        private int _occupancyVersion;

        private Vector2Int _lastValidatedCell;
        private float _lastValidatedRotation;
        private int _lastValidatedOccupancyVersion;
        private bool _validationInitialized;
        private bool _lastGhostValid;
        private float _nextValidationRefresh;

        private string _invalidReason = string.Empty;
        private PlacementBlockReason _blockReason = PlacementBlockReason.None;
        private string _statusMessage = string.Empty;
        private float _statusUntil;

        public bool BuildMode => _buildMode;
        public bool PendingBuildMode => _pendingBuildMode;
        public GridPlacementSettings Settings => _settings;
        public PlacementCatalog Catalog => _catalog;
        public Vector2Int CurrentBaseCell => _currentBaseCell;
        public Vector2Int CurrentFootprint => _currentFootprint;
        public Vector3 CurrentCenter => _currentCenter;
        public bool CurrentValid => _currentValid;
        public float RotationY => _rotationY;
        public int SelectedPrefabIndex => _selectedIndex;
        public string SelectedPrefabName
        {
            get
            {
                if (_catalog == null || !_catalog.TryGetIndex(_selectedIndex, out PlacementCatalog.Entry entry))
                    return "(belum dipilih)";

                return string.IsNullOrEmpty(entry.displayName) ? entry.id : entry.displayName;
            }
        }
        public IReadOnlyCollection<Vector2Int> OccupiedCells => _occupied;

        private Terrain ActiveTerrain => _terrain != null ? _terrain : Terrain.activeTerrain;

        private void Awake()
        {
            if (_camera == null && _cameraToggle != null)
                _camera = _cameraToggle.Camera;

            if (_camera == null)
                _camera = Camera.main;

            if (_camera == null)
                _camera = FindAnyObjectByType<Camera>();

            if (_playerInput == null)
                _playerInput = GetComponent<PlayerInput>();

            if (_playerInput == null)
                _playerInput = FindAnyObjectByType<PlayerInput>();

            if (_playerInput == null || _playerInput.actions == null)
            {
                Debug.LogError($"{nameof(PlacementController)} needs a PlayerInput with placement actions.", this);
                enabled = false;
                return;
            }

            if (_settings == null || _catalog == null)
            {
                Debug.LogError(
                    $"{nameof(PlacementController)} on '{gameObject.name}' needs Settings and Catalog. " +
                    "Run Tools > Grid Placement > Setup Scene.", this);
                enabled = false;
                return;
            }

            _buildAction = _playerInput.actions.FindAction("BuildMode", false);
            _placeAction = _playerInput.actions.FindAction("Place", false);
            _buildConfirmAction = _playerInput.actions.FindAction("BuildConfirm", false);
            _buildMoveAction = _playerInput.actions.FindAction("BuildMove", false);
            _moveAction = _playerInput.actions.FindAction("Move", false);
            _rotateLeftAction = _playerInput.actions.FindAction("RotateLeft", false);
            _rotateRightAction = _playerInput.actions.FindAction("RotateRight", false);
            _removeAction = _playerInput.actions.FindAction("Remove", false);

            for (int i = 0; i < _selectActions.Length; i++)
                _selectActions[i] = _playerInput.actions.FindAction("SelectSlot" + (i + 1), false);

            if (_buildAction == null || _placeAction == null)
            {
                Debug.LogError($"{nameof(PlacementController)}: actions BuildMode/Place are missing in the input asset.", this);
                enabled = false;
                return;
            }

            CreateMaterials();
            RebuildRegistry();
        }

        private void Start()
        {
            if (_loadOnStart)
                Load();
        }

        private void Update()
        {
            HandleRebake();

            if (_buildAction.WasPressedThisFrame())
                ToggleBuildMode();

            if (_pendingBuildMode)
            {
                if (_cameraToggle == null ||
                    (_cameraToggle.CurrentPerspective == CameraPerspectiveToggle.Perspective.TopDown &&
                     !_cameraToggle.IsTransitioning))
                {
                    _pendingBuildMode = false;
                    SetBuildMode(true, true);
                }

                return;
            }

            if (!_buildMode)
                return;

            if (_cameraToggle != null &&
                (_cameraToggle.CurrentPerspective != CameraPerspectiveToggle.Perspective.TopDown ||
                 _cameraToggle.IsTransitioning))
            {
                SetBuildMode(false);
                return;
            }

            for (int i = 0; i < _selectActions.Length; i++)
            {
                if (_selectActions[i] != null && _selectActions[i].WasPressedThisFrame())
                    SelectPrefab(i);
            }

            HandleBuildMove();

            if (_rotateLeftAction != null && _rotateLeftAction.WasPressedThisFrame())
                Rotate(-90f);

            if (_rotateRightAction != null && _rotateRightAction.WasPressedThisFrame())
                Rotate(90f);

            if (Time.time >= _nextValidationRefresh)
            {
                _nextValidationRefresh = Time.time + 0.25f;
                _validationInitialized = false;
            }

            ValidateCurrent();

            bool confirm = (_placeAction != null && _placeAction.WasPressedThisFrame()) ||
                           (_buildConfirmAction != null && _buildConfirmAction.WasPressedThisFrame());

            if (confirm && _currentValid)
                PlaceSelected();

            if (_removeAction != null && _removeAction.WasPressedThisFrame())
                RemoveUnderCursor();
        }

        private void OnDestroy()
        {
            ExitBuildModeDependencies();
            DestroyAllGhosts();

            if (_validMaterial != null)
                Destroy(_validMaterial);

            if (_invalidMaterial != null)
                Destroy(_invalidMaterial);
        }

        private void ShowStatus(string message, float seconds = 2.5f)
        {
            _statusMessage = message;
            _statusUntil = Time.time + seconds;
        }

        private void OnGUI()
        {
            if (!_showBuildHud || (!_buildMode && !_pendingBuildMode))
                return;

            string text;
            if (_pendingBuildMode)
            {
                text = "BUILD MODE - menunggu kamera ke top-down...";
            }
            else
            {
                text = "BUILD MODE | Prefab: " + SelectedPrefabName +
                       "\nRotasi: " + _rotationY.ToString("0") + "° | Sel: " + _currentBaseCell +
                       "\nWASD pindah objek | Q/E rotasi | Space/Klik kiri pasang | Klik kanan hapus | B keluar";

                if (_selectedIndex < 0)
                    text += "\n>>> Tekan 1-9 untuk memilih prefab <<<";

                if (_camera == null)
                    text += "\nERROR: Camera belum ter-assign (jalankan Setup Scene)";

                if (ActiveTerrain == null)
                    text += "\nERROR: Terrain tidak ditemukan";

                if (!_currentValid && !string.IsNullOrEmpty(_invalidReason))
                    text += "\nTidak valid: " + _invalidReason;

                if (_navMeshUpdate != null && !_navMeshUpdate.isDone)
                    text += "\nNavMesh updating...";
            }

            if (!string.IsNullOrEmpty(_statusMessage) && Time.time < _statusUntil)
                text += "\n" + _statusMessage;

            GUI.Box(new Rect(12f, 12f, 470f, 140f), text);
        }

        // ---------------------------------------------------------------------
        // Build mode
        // ---------------------------------------------------------------------

        public void ToggleBuildMode()
        {
            if (_buildMode || _pendingBuildMode)
            {
                _pendingBuildMode = false;
                SetBuildMode(false);
                return;
            }

            if (_cameraToggle != null &&
                _cameraToggle.CurrentPerspective != CameraPerspectiveToggle.Perspective.TopDown)
            {
                // Auto-switch to top-down, then enable build mode when the
                // transition finishes (handled in Update).
                _cameraToggle.OnToggleCamera();
                _pendingBuildMode = true;
                ShowStatus("Menunggu transisi ke top-down...");
                return;
            }

            if (_cameraToggle != null && _cameraToggle.IsTransitioning)
            {
                _pendingBuildMode = true;
                ShowStatus("Menunggu transisi selesai...");
                return;
            }

            SetBuildMode(true);
        }

        public void SetBuildMode(bool enabled, bool force = false)
        {
            if (enabled && !force && _cameraToggle != null &&
                _cameraToggle.CurrentPerspective != CameraPerspectiveToggle.Perspective.TopDown)
            {
                ShowStatus("Tekan B lagi setelah masuk top-down.");
                return;
            }

            _buildMode = enabled;

            if (!_buildMode)
            {
                _pendingBuildMode = false;
                ExitBuildModeDependencies();
                DestroyGhost();
                return;
            }

            EnterBuildModeDependencies();

            if (_catalog != null && _selectedIndex < 0)
                ShowStatus("Pilih prefab dengan tombol 1-9.");
            else
                PositionGhostInFrontOfCamera();
        }

        private void EnterBuildModeDependencies()
        {
            if (_firstPersonController == null)
                _firstPersonController = FindAnyObjectByType<FirstPersonController>();

            if (_firstPersonController != null && _firstPersonController.enabled)
            {
                _fpcWasEnabled = true;
                _firstPersonController.enabled = false;
            }

            if (_moveAction != null && _moveAction.enabled)
            {
                _moveWasEnabled = true;
                _moveAction.Disable();
            }

            _nextBuildMoveTime = Time.time;
        }

        private void ExitBuildModeDependencies()
        {
            if (_fpcWasEnabled && _firstPersonController != null)
                _firstPersonController.enabled = true;

            if (_moveWasEnabled && _moveAction != null)
                _moveAction.Enable();

            _fpcWasEnabled = false;
            _moveWasEnabled = false;

            if (_cameraToggle != null)
                _cameraToggle.ClearFollowTarget();
        }

        public void SelectPrefab(int index)
        {
            if (_catalog == null || !_catalog.TryGetIndex(index, out PlacementCatalog.Entry entry))
            {
                ShowStatus("Slot " + (index + 1) + " kosong.");
                return;
            }

            if (index == _selectedIndex && _ghost != null)
                return;

            DestroyGhost();
            _selectedIndex = index;
            _currentBaseRotation = entry.prefab != null
                ? entry.prefab.transform.localRotation
                : Quaternion.identity;

            if (entry.prefab == null)
                return;

            string key = string.IsNullOrEmpty(entry.id) ? "slot_" + index : entry.id;

            if (!_ghostCache.TryGetValue(key, out _ghost) || _ghost == null)
            {
                _ghost = Instantiate(entry.prefab);
                _ghost.name = "Placement Ghost";

                Collider[] colliders = _ghost.GetComponentsInChildren<Collider>();
                for (int i = 0; i < colliders.Length; i++)
                    colliders[i].enabled = false;

                // A ghost must not run gameplay scripts (e.g. BotAI) or navigation.
                MonoBehaviour[] behaviours = _ghost.GetComponentsInChildren<MonoBehaviour>();
                for (int i = 0; i < behaviours.Length; i++)
                    behaviours[i].enabled = false;

                NavMeshAgent[] agents = _ghost.GetComponentsInChildren<NavMeshAgent>();
                for (int i = 0; i < agents.Length; i++)
                    agents[i].enabled = false;

                _ghostCache[key] = _ghost;
            }

            _ghostRenderers = _ghost.GetComponentsInChildren<Renderer>();
            _ghost.SetActive(false);
            _validationInitialized = false;

            if (_buildMode)
            {
                PositionGhostInFrontOfCamera();
                AutoSearchFreeCell();
            }
        }

        public void Rotate(float deltaDegrees)
        {
            _rotationY = Mathf.Repeat(_rotationY + deltaDegrees, 360f);

            if (_ghost == null || !_catalog.TryGetIndex(_selectedIndex, out PlacementCatalog.Entry entry))
                return;

            _currentFootprint = PlacementMath.RotateFootprint(entry.footprintCells, _rotationY);
            _currentBaseCell = PlacementMath.ClampBaseCell(_currentBaseCell, _currentFootprint, _settings);
            SyncGhostTransform();
            ValidateCurrent();
        }

        private void PositionGhostInFrontOfCamera()
        {
            if (_ghost == null || _settings == null || _camera == null ||
                !_catalog.TryGetIndex(_selectedIndex, out PlacementCatalog.Entry entry))
            {
                ShowStatus("Ghost belum siap (prefab / camera / settings).");
                return;
            }

            _currentFootprint = PlacementMath.RotateFootprint(entry.footprintCells, _rotationY);

            Vector3 forward = Vector3.ProjectOnPlane(_camera.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f)
                forward = _camera.transform.up;

            forward.Normalize();

            Transform player = _cameraToggle != null ? _cameraToggle.Player : null;
            Vector3 origin = player != null ? player.position : _camera.transform.position;
            float distance = _settings.BuildSpawnDistanceCells * _settings.CellSize;
            Vector3 spawnPoint = origin + forward * distance;

            Vector2Int hitCell = PlacementMath.WorldToCell(spawnPoint, _settings);
            _currentBaseCell = PlacementMath.ClampBaseCell(
                PlacementMath.CenterBaseCell(hitCell, _currentFootprint), _currentFootprint, _settings);

            SyncGhostTransform();
            ValidateCurrent();
            AutoSearchFreeCell();
        }

        private void AutoSearchFreeCell()
        {
            if (_currentValid || _settings == null)
                return;

            // Only auto-relocate for collisions (player/other objects), not for
            // slope or out-of-grid issues the user may want to inspect.
            if (_blockReason != PlacementBlockReason.Player &&
                _blockReason != PlacementBlockReason.Overlap)
            {
                return;
            }

            PlacementValidator.CollectPlayerBounds(_settings.PlayerTag, _playerBounds);

            if (!PlacementValidator.TryFindNearestValidCell(
                    _settings,
                    ActiveTerrain,
                    _currentBaseCell,
                    _currentFootprint,
                    _rotationY,
                    _settings.BlockerMask,
                    _occupied,
                    _overlapBuffer,
                    _playerBounds,
                    out Vector2Int found,
                    out _blockReason))
            {
                _invalidReason = PlacementValidator.ReasonText(_blockReason);
                return;
            }

            if (found == _currentBaseCell)
                return;

            _currentBaseCell = found;
            SyncGhostTransform();
            ValidateCurrent();
        }

        private void HandleBuildMove()
        {
            if (_buildMoveAction == null || _ghost == null || _settings == null || _camera == null)
                return;

            Vector2 input = _buildMoveAction.ReadValue<Vector2>();
            if (input.sqrMagnitude < 0.01f || Time.time < _nextBuildMoveTime)
                return;

            Vector2Int delta = CameraRelativeCellDelta(input, _currentFootprint);
            _nextBuildMoveTime = Time.time + _settings.BuildMoveRepeatInterval;

            if (delta == Vector2Int.zero)
                return;

            Vector2Int next = PlacementMath.ClampBaseCell(
                _currentBaseCell + delta, _currentFootprint, _settings);

            if (next == _currentBaseCell)
                return;

            _currentBaseCell = next;
            SyncGhostTransform();
            ValidateCurrent();
        }

        private Vector2Int CameraRelativeCellDelta(Vector2 input, Vector2Int footprint)
        {
            Vector3 forward = Vector3.ProjectOnPlane(_camera.transform.forward, Vector3.up).normalized;
            Vector3 right = Vector3.ProjectOnPlane(_camera.transform.right, Vector3.up).normalized;

            Vector3 direction = Mathf.Abs(input.y) >= Mathf.Abs(input.x)
                ? forward * Mathf.Sign(input.y)
                : right * Mathf.Sign(input.x);

            // Step size follows the footprint: 1x1 moves 1 cell, 2x2 moves 2,
            // 1x3 moves 3 along Z and 1 along X.
            return Mathf.Abs(direction.x) >= Mathf.Abs(direction.z)
                ? new Vector2Int((direction.x > 0f ? 1 : -1) * footprint.x, 0)
                : new Vector2Int(0, (direction.z > 0f ? 1 : -1) * footprint.y);
        }

        private void SyncGhostTransform()
        {
            if (_ghost == null || _settings == null)
                return;

            Vector3 center = PlacementMath.CellCenterWorld(_currentBaseCell, _currentFootprint, _settings);
            center.y = PlacementMath.SampleGroundHeight(ActiveTerrain, center, _currentFootprint, _settings);
            _currentCenter = center;

            _ghost.SetActive(true);
            _ghost.transform.SetPositionAndRotation(
                center, Quaternion.Euler(0f, _rotationY, 0f) * _currentBaseRotation);

            UpdateCameraFocus();
        }

        private void UpdateCameraFocus()
        {
            if (_cameraToggle == null || _ghost == null || !_ghost.activeSelf)
                return;

            Bounds bounds = new Bounds(_ghost.transform.position, Vector3.zero);
            for (int i = 0; i < _ghostRenderers.Length; i++)
            {
                Renderer renderer = _ghostRenderers[i];
                if (renderer != null && renderer.enabled)
                    bounds.Encapsulate(renderer.bounds);
            }

            if (bounds.size == Vector3.zero)
                return;

            _cameraToggle.SetPlacementFocus(_ghost.transform, bounds);
        }

        private void ValidateCurrent()
        {
            if (_ghost == null || _settings == null)
                return;

            if (_validationInitialized &&
                _lastValidatedCell == _currentBaseCell &&
                Mathf.Approximately(_lastValidatedRotation, _rotationY) &&
                _lastValidatedOccupancyVersion == _occupancyVersion)
            {
                return;
            }

            bool firstValidation = !_validationInitialized;

            PlacementValidator.CollectPlayerBounds(_settings.PlayerTag, _playerBounds);

            _currentValid = PlacementValidator.CanPlace(
                _settings,
                ActiveTerrain,
                _currentCenter,
                _currentBaseCell,
                _currentFootprint,
                _rotationY,
                _settings.BlockerMask,
                _occupied,
                _overlapBuffer,
                _playerBounds,
                out _blockReason);

            _invalidReason = PlacementValidator.ReasonText(_blockReason);

            _lastValidatedCell = _currentBaseCell;
            _lastValidatedRotation = _rotationY;
            _lastValidatedOccupancyVersion = _occupancyVersion;
            _validationInitialized = true;

            if (firstValidation || _currentValid != _lastGhostValid)
            {
                _lastGhostValid = _currentValid;
                SetGhostColor(_currentValid);
            }
        }

        private void SetGhostColor(bool valid)
        {
            Material material = valid ? _validMaterial : _invalidMaterial;
            if (material == null)
                return;

            for (int i = 0; i < _ghostRenderers.Length; i++)
            {
                if (_ghostRenderers[i] != null)
                    _ghostRenderers[i].sharedMaterial = material;
            }
        }

        private void DestroyGhost()
        {
            // Ghosts are cached per prefab; just hide them here.
            if (_ghost != null)
                _ghost.SetActive(false);

            _ghost = null;
            _ghostRenderers = System.Array.Empty<Renderer>();
            _currentValid = false;
            _validationInitialized = false;
        }

        private void DestroyAllGhosts()
        {
            Dictionary<string, GameObject>.Enumerator enumerator = _ghostCache.GetEnumerator();
            while (enumerator.MoveNext())
            {
                if (enumerator.Current.Value != null)
                    Destroy(enumerator.Current.Value);
            }

            _ghostCache.Clear();
            _ghost = null;
            _ghostRenderers = System.Array.Empty<Renderer>();
        }

        // ---------------------------------------------------------------------
        // Placement
        // ---------------------------------------------------------------------

        private PlacedObject Spawn(string prefabId, Vector2Int baseCell, Vector2Int footprint, float rotationY)
        {
            if (_catalog == null || !_catalog.TryGet(prefabId, out PlacementCatalog.Entry entry) || entry.prefab == null)
                return null;

            Vector3 center = PlacementMath.CellCenterWorld(baseCell, footprint, _settings);
            center.y = PlacementMath.SampleGroundHeight(ActiveTerrain, center, footprint, _settings);

            // Preserve the prefab's authored orientation (e.g. X=-90 conversion
            // from Z-up glTF) and add the user's yaw on top in world space.
            Quaternion baseRotation = entry.prefab.transform.localRotation;
            Quaternion finalRotation = Quaternion.Euler(0f, rotationY, 0f) * baseRotation;

            GameObject instance = Instantiate(entry.prefab, center, finalRotation);
            instance.transform.SetParent(transform, true);

            PlacedObject placed = instance.GetComponent<PlacedObject>();
            if (placed == null)
                placed = instance.AddComponent<PlacedObject>();

            placed.Configure(prefabId, baseCell, footprint, rotationY);
            MarkCells(baseCell, footprint);
            return placed;
        }

        private void PlaceSelected()
        {
            if (_catalog == null || !_catalog.TryGetIndex(_selectedIndex, out PlacementCatalog.Entry entry))
                return;

            PlacedObject placed = Spawn(entry.id, _currentBaseCell, _currentFootprint, _rotationY);
            if (placed == null)
                return;

            RequestRebake();

            if (_saveOnPlace)
                Save();
        }

        private void RemoveUnderCursor()
        {
            if (_camera == null || _settings == null)
                return;

            Vector2 mouse = Mouse.current != null
                ? Mouse.current.position.ReadValue()
                : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

            Ray ray = _camera.ScreenPointToRay(new Vector3(mouse.x, mouse.y, 0f));
            if (!Physics.Raycast(ray, out RaycastHit hit, 1000f, ~0, QueryTriggerInteraction.Ignore))
                return;

            PlacedObject placed = hit.collider.GetComponentInParent<PlacedObject>();
            if (placed == null)
                return;

            UnmarkCells(placed.BaseCell, placed.Footprint);
            Destroy(placed.gameObject);
            RequestRebake();
        }

        private void MarkCells(Vector2Int baseCell, Vector2Int footprint)
        {
            for (int x = 0; x < footprint.x; x++)
                for (int z = 0; z < footprint.y; z++)
                    _occupied.Add(new Vector2Int(baseCell.x + x, baseCell.y + z));

            _occupancyVersion++;
        }

        private void UnmarkCells(Vector2Int baseCell, Vector2Int footprint)
        {
            for (int x = 0; x < footprint.x; x++)
                for (int z = 0; z < footprint.y; z++)
                    _occupied.Remove(new Vector2Int(baseCell.x + x, baseCell.y + z));

            _occupancyVersion++;
        }

        public void RebuildRegistry()
        {
            _occupied.Clear();
            _occupancyVersion++;
            PlacedObject[] placed = GetComponentsInChildren<PlacedObject>();
            for (int i = 0; i < placed.Length; i++)
                MarkCells(placed[i].BaseCell, placed[i].Footprint);
        }

        // ---------------------------------------------------------------------
        // NavMesh debounce
        // ---------------------------------------------------------------------

        public void RequestRebake()
        {
            if (_settings == null)
                return;

            _rebakeRequested = true;
            _rebakeAt = Time.time + _settings.RebakeDelay;
        }

        public void RebakeNow()
        {
            if (_navMeshSurface == null)
                _navMeshSurface = FindAnyObjectByType<NavMeshSurface>();

            if (_navMeshSurface == null)
            {
                _rebakeRequested = false;
                _rebakeQueued = false;
                return;
            }

            if (_navMeshUpdate != null && !_navMeshUpdate.isDone)
            {
                // An update is already running; run one more when it finishes.
                _rebakeQueued = true;
                return;
            }

            if (_navMeshSurface.navMeshData == null)
            {
                // One-time synchronous fallback: there is no data to update yet.
                _navMeshSurface.BuildNavMesh();
                _rebakeRequested = false;
                _rebakeQueued = false;
                return;
            }

            // Async update: does not block the main thread.
            _navMeshUpdate = _navMeshSurface.UpdateNavMesh(_navMeshSurface.navMeshData);
            _rebakeRequested = false;
        }

        private void HandleRebake()
        {
            if (_navMeshUpdate != null && !_navMeshUpdate.isDone)
                return;

            if (_rebakeQueued)
            {
                _rebakeQueued = false;
                RebakeNow();
                return;
            }

            if (!_rebakeRequested || Time.time < _rebakeAt)
                return;

            RebakeNow();
        }

        // ---------------------------------------------------------------------
        // Save / Load
        // ---------------------------------------------------------------------

        public void Save()
        {
            if (_settings == null)
                return;

            PlacementSaveData data = new PlacementSaveData
            {
                sceneName = gameObject.scene.name,
                settingsId = _settings.name
            };

            PlacedObject[] placed = GetComponentsInChildren<PlacedObject>();
            for (int i = 0; i < placed.Length; i++)
            {
                PlacedObject po = placed[i];
                data.entries.Add(new PlacementEntry
                {
                    prefabId = po.PrefabId,
                    cellX = po.BaseCell.x,
                    cellZ = po.BaseCell.y,
                    footprintX = po.Footprint.x,
                    footprintY = po.Footprint.y,
                    rotationY = po.RotationY
                });
            }

            PlacementSaveIO.Save(data, data.sceneName);
        }

        public void Load()
        {
            if (!PlacementSaveIO.TryLoad(gameObject.scene.name, out PlacementSaveData data))
                return;

            PlacedObject[] existing = GetComponentsInChildren<PlacedObject>();
            for (int i = 0; i < existing.Length; i++)
                Destroy(existing[i].gameObject);

            _occupied.Clear();

            for (int i = 0; i < data.entries.Count; i++)
            {
                PlacementEntry entry = data.entries[i];
                Spawn(entry.prefabId,
                    new Vector2Int(entry.cellX, entry.cellZ),
                    new Vector2Int(Mathf.Max(1, entry.footprintX), Mathf.Max(1, entry.footprintY)),
                    entry.rotationY);
            }
        }

        public void ClearAll()
        {
            PlacedObject[] placed = GetComponentsInChildren<PlacedObject>();
            for (int i = 0; i < placed.Length; i++)
                Destroy(placed[i].gameObject);

            _occupied.Clear();
            RequestRebake();
        }

        private void CreateMaterials()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");

            if (shader == null || _settings == null)
                return;

            _validMaterial = new Material(shader);
            _validMaterial.SetColor("_BaseColor", _settings.ValidColor);

            _invalidMaterial = new Material(shader);
            _invalidMaterial.SetColor("_BaseColor", _settings.InvalidColor);
        }
    }
}
