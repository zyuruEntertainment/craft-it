using UnityEngine;

namespace CraftIt.Placement
{
    /// <summary>
    /// Runtime grid overlay: one line mesh following the terrain surface,
    /// drawn only while visible. In the Editor, GridPlacementEditorWindow draws
    /// the same grid with Handles instead.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlacementGrid : MonoBehaviour
    {
        [SerializeField] private GridPlacementSettings _settings;
        [SerializeField] private Terrain _terrain;
        [SerializeField] private bool _showInPlay = true;

        private Mesh _mesh;
        private Material _material;
        private bool _built;

        public GridPlacementSettings Settings => _settings;
        public Terrain Terrain => _terrain != null ? _terrain : Terrain.activeTerrain;
        public bool ShowInPlay => _showInPlay;

        private void Awake()
        {
            Rebuild();
        }

        private void Update()
        {
            if (!_built || !_showInPlay || _mesh == null || _material == null)
                return;

            Graphics.DrawMesh(_mesh, Matrix4x4.identity, _material, 0);
        }

        private void OnDestroy()
        {
            if (_mesh != null)
                Destroy(_mesh);

            if (_material != null)
                Destroy(_material);
        }

        public void Rebuild()
        {
            if (_settings == null || Terrain == null || Terrain.terrainData == null)
            {
                _built = false;
                return;
            }

            ReleaseMesh();

            int columns = Mathf.Max(1, _settings.Width) + 1;
            int rows = Mathf.Max(1, _settings.Depth) + 1;
            Vector3[] vertices = new Vector3[columns * rows];

            for (int z = 0; z < rows; z++)
            {
                for (int x = 0; x < columns; x++)
                {
                    Vector3 world = new Vector3(
                        _settings.Origin.x + x * _settings.CellSize,
                        0f,
                        _settings.Origin.z + z * _settings.CellSize);

                    float y = Terrain.SampleHeight(world) + 0.05f;
                    vertices[z * columns + x] = new Vector3(world.x, y, world.z);
                }
            }

            int lineCount = (_settings.Width + 1) * _settings.Depth
                            + (_settings.Depth + 1) * _settings.Width;
            int[] indices = new int[lineCount * 2];
            int index = 0;

            for (int z = 0; z <= _settings.Depth; z++)
            {
                for (int x = 0; x < _settings.Width; x++)
                {
                    indices[index++] = z * columns + x;
                    indices[index++] = z * columns + x + 1;
                }
            }

            for (int x = 0; x <= _settings.Width; x++)
            {
                for (int z = 0; z < _settings.Depth; z++)
                {
                    indices[index++] = z * columns + x;
                    indices[index++] = (z + 1) * columns + x;
                }
            }

            _mesh = new Mesh { name = "Placement Grid" };
            _mesh.SetVertices(vertices);
            _mesh.SetIndices(indices, MeshTopology.Lines, 0);
            _mesh.RecalculateBounds();

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");

            if (shader != null)
            {
                _material = new Material(shader);
                _material.SetColor("_BaseColor", _settings.GridColor);
            }

            _built = _material != null;
        }

        private void ReleaseMesh()
        {
            if (_mesh != null)
            {
                Destroy(_mesh);
                _mesh = null;
            }

            if (_material != null)
            {
                Destroy(_material);
                _material = null;
            }
        }
    }
}
