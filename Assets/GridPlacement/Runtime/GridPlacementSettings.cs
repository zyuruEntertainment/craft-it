using UnityEngine;

namespace CraftIt.Placement
{
    [CreateAssetMenu(menuName = "Craft It/Grid Placement/Settings", fileName = "GridPlacementSettings")]
    public sealed class GridPlacementSettings : ScriptableObject
    {
        [Header("Grid")]
        [SerializeField, Min(0.5f)] private float _cellSize = 1f;
        [SerializeField] private Vector3 _origin = Vector3.zero;
        [SerializeField, Min(1)] private int _width = 128;
        [SerializeField, Min(1)] private int _depth = 128;

        [Header("Terrain & Validation")]
        [SerializeField] private LayerMask _terrainLayerMask = ~0;
        [SerializeField, Range(0f, 89f)] private float _maxSlope = 45f;
        [SerializeField] private LayerMask _blockerMask = ~0;
        [Tooltip("Colliders with this tag block placement (player).")]
        [SerializeField] private string _playerTag = "Player";

        [Header("Visuals")]
        [SerializeField] private Color _gridColor = new Color(0.2f, 0.9f, 1f, 0.65f);
        [SerializeField] private Color _validColor = new Color(0.2f, 1f, 0.3f, 0.55f);
        [SerializeField] private Color _invalidColor = new Color(1f, 0.25f, 0.2f, 0.55f);

        [Header("Build Mode")]
        [Tooltip("How many cells in front of the camera a new ghost spawns.")]
        [SerializeField, Min(1)] private int _buildSpawnDistanceCells = 2;
        [Tooltip("Repeat interval when a WASD key is held down.")]
        [SerializeField, Min(0.05f)] private float _buildMoveRepeatInterval = 0.18f;

        [Header("NavMesh")]
        [SerializeField, Min(0f)] private float _rebakeDelay = 1f;

        public float CellSize => _cellSize;
        public Vector3 Origin => _origin;
        public int Width => _width;
        public int Depth => _depth;
        public LayerMask TerrainLayerMask => _terrainLayerMask;
        public LayerMask BlockerMask => _blockerMask;
        public string PlayerTag => _playerTag;
        public float MaxSlope => _maxSlope;
        public Color GridColor => _gridColor;
        public Color ValidColor => _validColor;
        public Color InvalidColor => _invalidColor;
        public int BuildSpawnDistanceCells => _buildSpawnDistanceCells;
        public float BuildMoveRepeatInterval => _buildMoveRepeatInterval;
        public float RebakeDelay => _rebakeDelay;
    }
}
