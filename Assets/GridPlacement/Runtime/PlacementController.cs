using System.Collections.Generic;
using CraftIt.Cameras;
using Unity.AI.Navigation;
using UnityEngine;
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

        private InputAction _buildAction;
        private InputAction _placeAction;
        private InputAction _rotateLeftAction;
        private InputAction _rotateRightAction;
        private InputAction _removeAction;

        private readonly HashSet<Vector2Int> _occupied = new HashSet<Vector2Int>();
        private readonly Collider[] _overlapBuffer = new Collider[32];

        private bool _buildMode;
        private int _selectedIndex = -1;
        private float _rotationY;
        private GameObject _ghost;
        private Renderer[] _ghostRenderers = System.Array.Empty<Renderer>();
        private Material _validMaterial;
        private Material _invalidMaterial;

        private Vector2Int _currentBaseCell;
        private Vector2Int _currentFootprint;
        private Vector3 _currentCenter;
        private bool _currentValid;

        private bool _rebakeRequested;
        private float _rebakeAt;

        public bool BuildMode => _buildMode;
        public GridPlacementSettings Settings => _settings;
        public PlacementCatalog Catalog => _catalog;
        public Vector2Int CurrentBaseCell => _currentBaseCell;
        public Vector2Int CurrentFootprint => _currentFootprint;
        public Vector3 CurrentCenter => _currentCenter;
        public bool CurrentValid => _currentValid;
        public float RotationY => _rotationY;
        public IReadOnlyCollection<Vector2Int> OccupiedCells => _occupied;

        private Terrain ActiveTerrain => _terrain != null ? _terrain : Terrain.activeTerrain;

        private void Awake()
        {
            if (_camera == null)
                _camera = Camera.main;

            if (_playerInput == null)
                _playerInput = GetComponent<PlayerInput>();

            if (_playerInput == null || _playerInput.actions == null)
            {
                Debug.LogError($"{nameof(PlacementController)} needs a PlayerInput with placement actions.", this);
                enabled = false;
                return;
            }

            _buildAction = _playerInput.actions.FindAction("BuildMode", false);
            _placeAction = _playerInput.actions.FindAction("Place", false);
            _rotateLeftAction = _playerInput.actions.FindAction("RotateLeft", false);
            _rotateRightAction = _playerInput.actions.FindAction("RotateRight", false);
            _removeAction = _playerInput.actions.FindAction("Remove", false);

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

            if (!_buildMode)
                return;

            if (_cameraToggle != null &&
                (_cameraToggle.CurrentPerspective != CameraPerspectiveToggle.Perspective.TopDown ||
                 _cameraToggle.IsTransitioning))
            {
                SetBuildMode(false);
                return;
            }

            if (_rotateLeftAction != null && _rotateLeftAction.WasPressedThisFrame())
                Rotate(-90f);

            if (_rotateRightAction != null && _rotateRightAction.WasPressedThisFrame())
                Rotate(90f);

            UpdateGhost();

            if (_placeAction.WasPressedThisFrame() && _currentValid)
                PlaceSelected();

            if (_removeAction != null && _removeAction.WasPressedThisFrame())
                RemoveUnderCursor();
        }

        private void OnDestroy()
        {
            DestroyGhost();

            if (_validMaterial != null)
                Destroy(_validMaterial);

            if (_invalidMaterial != null)
                Destroy(_invalidMaterial);
        }

        // ---------------------------------------------------------------------
        // Build mode
        // ---------------------------------------------------------------------

        public void ToggleBuildMode()
        {
            SetBuildMode(!_buildMode);
        }

        public void SetBuildMode(bool enabled)
        {
            if (enabled && _cameraToggle != null &&
                _cameraToggle.CurrentPerspective != CameraPerspectiveToggle.Perspective.TopDown)
            {
                Debug.Log("Grid placement is only available in top-down view.", this);
                return;
            }

            _buildMode = enabled;
            if (!_buildMode)
                DestroyGhost();
        }

        public void SelectPrefab(int index)
        {
            if (_catalog == null || !_catalog.TryGetIndex(index, out PlacementCatalog.Entry entry))
                return;

            if (index == _selectedIndex)
                return;

            DestroyGhost();
            _selectedIndex = index;

            if (entry.prefab == null)
                return;

            _ghost = Instantiate(entry.prefab);
            _ghost.name = "Placement Ghost";

            Collider[] colliders = _ghost.GetComponentsInChildren<Collider>();
            for (int i = 0; i < colliders.Length; i++)
                colliders[i].enabled = false;

            _ghostRenderers = _ghost.GetComponentsInChildren<Renderer>();
            _ghost.SetActive(false);
        }

        public void Rotate(float deltaDegrees)
        {
            _rotationY = Mathf.Repeat(_rotationY + deltaDegrees, 360f);
        }

        private void UpdateGhost()
        {
            if (_ghost == null || _settings == null || _camera == null)
                return;

            Vector2 mouse = Mouse.current != null
                ? Mouse.current.position.ReadValue()
                : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

            Ray ray = _camera.ScreenPointToRay(new Vector3(mouse.x, mouse.y, 0f));
            if (!Physics.Raycast(ray, out RaycastHit hit, 1000f, _settings.TerrainLayerMask, QueryTriggerInteraction.Ignore))
            {
                _ghost.SetActive(false);
                _currentValid = false;
                return;
            }

            if (!_catalog.TryGetIndex(_selectedIndex, out PlacementCatalog.Entry entry))
                return;

            Vector2Int rotatedFootprint = PlacementMath.RotateFootprint(entry.footprintCells, _rotationY);
            Vector2Int hitCell = PlacementMath.WorldToCell(hit.point, _settings);
            _currentBaseCell = PlacementMath.ClampBaseCell(
                PlacementMath.CenterBaseCell(hitCell, rotatedFootprint), rotatedFootprint, _settings);
            _currentFootprint = rotatedFootprint;

            Vector3 center = PlacementMath.CellCenterWorld(_currentBaseCell, rotatedFootprint, _settings);
            center.y = PlacementMath.SampleGroundHeight(ActiveTerrain, center, rotatedFootprint, _settings);
            _currentCenter = center;

            _currentValid = PlacementValidator.CanPlace(
                _settings,
                ActiveTerrain,
                center,
                _currentBaseCell,
                rotatedFootprint,
                _rotationY,
                _settings.BlockerMask,
                _occupied,
                _overlapBuffer,
                out _);

            _ghost.SetActive(true);
            _ghost.transform.SetPositionAndRotation(center, Quaternion.Euler(0f, _rotationY, 0f));
            SetGhostColor(_currentValid);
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
            if (_ghost != null)
                Destroy(_ghost);

            _ghost = null;
            _ghostRenderers = System.Array.Empty<Renderer>();
            _currentValid = false;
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

            GameObject instance = Instantiate(entry.prefab, center, Quaternion.Euler(0f, rotationY, 0f));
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
        }

        private void UnmarkCells(Vector2Int baseCell, Vector2Int footprint)
        {
            for (int x = 0; x < footprint.x; x++)
                for (int z = 0; z < footprint.y; z++)
                    _occupied.Remove(new Vector2Int(baseCell.x + x, baseCell.y + z));
        }

        public void RebuildRegistry()
        {
            _occupied.Clear();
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

            if (_navMeshSurface != null)
                _navMeshSurface.BuildNavMesh();

            _rebakeRequested = false;
        }

        private void HandleRebake()
        {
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
