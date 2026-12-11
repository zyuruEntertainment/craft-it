using UnityEngine;

namespace CraftIt.Placement
{
    /// <summary>Metadata attached to every object placed on the grid.</summary>
    [DisallowMultipleComponent]
    public sealed class PlacedObject : MonoBehaviour
    {
        [SerializeField] private string _prefabId = string.Empty;
        [SerializeField] private Vector2Int _baseCell;
        [SerializeField] private Vector2Int _footprint = Vector2Int.one;
        [SerializeField] private float _rotationY;

        public string PrefabId => _prefabId;
        public Vector2Int BaseCell => _baseCell;
        public Vector2Int Footprint => _footprint;
        public float RotationY => _rotationY;

        public void Configure(string prefabId, Vector2Int baseCell, Vector2Int footprint, float rotationY)
        {
            _prefabId = prefabId ?? string.Empty;
            _baseCell = baseCell;
            _footprint = footprint;
            _rotationY = rotationY;
        }
    }
}
