using System.Collections.Generic;
using CraftIt.Cameras;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace CraftIt.Placement.Editor
{
    public sealed class GridPlacementEditorWindow : EditorWindow
    {
        private const string SettingsPath = "Assets/GridPlacement/Settings/GridPlacementSettings.asset";
        private const string CatalogPath = "Assets/GridPlacement/Settings/PlacementCatalog.asset";

        private GridPlacementSettings _settings;
        private PlacementCatalog _catalog;
        private int _selectedIndex;
        private float _rotationY;
        private bool _autoRebake = true;

        [MenuItem("Tools/Grid Placement/Placement Window")]
        private static void ShowWindow()
        {
            GetWindow<GridPlacementEditorWindow>("Grid Placement");
        }

        [MenuItem("Tools/Grid Placement/Create Default Assets")]
        public static void CreateDefaultAssets()
        {
            EnsureFolder("Assets/GridPlacement");
            EnsureFolder("Assets/GridPlacement/Settings");

            if (AssetDatabase.LoadAssetAtPath<GridPlacementSettings>(SettingsPath) == null)
            {
                GridPlacementSettings settings = CreateInstance<GridPlacementSettings>();
                AssetDatabase.CreateAsset(settings, SettingsPath);
            }

            if (AssetDatabase.LoadAssetAtPath<PlacementCatalog>(CatalogPath) == null)
            {
                PlacementCatalog catalog = CreateInstance<PlacementCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("NPC Grid Placement: default settings and catalog created.");
        }

        [MenuItem("Tools/Grid Placement/Setup Scene")]
        public static void SetupScene()
        {
            CreateDefaultAssets();

            GameObject root = GameObject.Find("Grid Placement System");
            if (root == null)
                root = new GameObject("Grid Placement System");

            PlacementGrid grid = GetOrAdd<PlacementGrid>(root);
            PlacementController controller = GetOrAdd<PlacementController>(root);

            GridPlacementSettings settings = AssetDatabase.LoadAssetAtPath<GridPlacementSettings>(SettingsPath);
            PlacementCatalog catalog = AssetDatabase.LoadAssetAtPath<PlacementCatalog>(CatalogPath);

            Assign(controller, "_settings", settings);
            Assign(controller, "_catalog", catalog);
            Assign(controller, "_terrain", Terrain.activeTerrain);
            Assign(controller, "_camera", Camera.main);
            Assign(controller, "_playerInput", Object.FindAnyObjectByType<PlayerInput>());
            Assign(controller, "_cameraToggle", Object.FindAnyObjectByType<CameraPerspectiveToggle>());
            Assign(controller, "_navMeshSurface", Object.FindAnyObjectByType<NavMeshSurface>());

            Assign(grid, "_settings", settings);
            Assign(grid, "_terrain", Terrain.activeTerrain);

            grid.Rebuild();
            controller.RebuildRegistry();

            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Debug.Log("NPC Grid Placement: scene system ready. Select a prefab in the catalog to start placing.", root);
        }

        private static T GetOrAdd<T>(GameObject go) where T : Component
        {
            T component = go.GetComponent<T>();
            return component != null ? component : Undo.AddComponent<T>(go);
        }

        private static void Assign(Object target, string field, Object value)
        {
            if (target == null || value == null)
                return;

            SerializedObject serialized = new SerializedObject(target);
            SerializedProperty property = serialized.FindProperty(field);
            if (property == null)
                return;

            property.objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            _settings = AssetDatabase.LoadAssetAtPath<GridPlacementSettings>(SettingsPath);
            _catalog = AssetDatabase.LoadAssetAtPath<PlacementCatalog>(CatalogPath);
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Grid Placement", EditorStyles.boldLabel);

            _settings = (GridPlacementSettings)EditorGUILayout.ObjectField(
                "Settings", _settings, typeof(GridPlacementSettings), false);
            _catalog = (PlacementCatalog)EditorGUILayout.ObjectField(
                "Catalog", _catalog, typeof(PlacementCatalog), false);

            if (_catalog == null)
            {
                EditorGUILayout.HelpBox("Buat/assign PlacementCatalog dulu.", MessageType.Info);
            }
            else
            {
                string[] names = new string[_catalog.Entries.Count];
                for (int i = 0; i < names.Length; i++)
                {
                    PlacementCatalog.Entry entry = _catalog.Entries[i];
                    names[i] = string.IsNullOrEmpty(entry.displayName) ? entry.id : entry.displayName;
                }

                _selectedIndex = EditorGUILayout.Popup("Prefab", _selectedIndex, names);
            }

            _rotationY = EditorGUILayout.FloatField("Rotation Y", _rotationY);
            _autoRebake = EditorGUILayout.Toggle("Auto Rebake NavMesh", _autoRebake);

            EditorGUILayout.Space();

            if (GUILayout.Button("Setup Scene"))
                SetupScene();

            PlacementController controller = Object.FindAnyObjectByType<PlacementController>();

            using (new EditorGUI.DisabledScope(controller == null))
            {
                if (GUILayout.Button("Save Placement"))
                {
                    controller.Save();
                    AssetDatabase.Refresh();
                }

                if (GUILayout.Button("Load Placement"))
                {
                    controller.Load();
                    EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                }

                if (GUILayout.Button("Clear All"))
                    ClearPlacedObjects(controller);

                if (GUILayout.Button("Rebake NavMesh Now"))
                    RebakeNow();
            }

            EditorGUILayout.HelpBox(
                "Klik prefab di daftar, lalu klik di Scene view saat mode top-down/play untuk menaruh objek. " +
                "Di Editor, klik di Scene view langsung memakai snap dan Undo.",
                MessageType.None);
        }

        private void OnSceneGUI(SceneView view)
        {
            PlacementController controller = Object.FindAnyObjectByType<PlacementController>();
            if (controller == null || controller.Settings == null)
                return;

            GridPlacementSettings settings = controller.Settings;
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null)
                return;

            PlacementGridEditor.DrawGrid(settings, terrain);

            if (_catalog == null || !_catalog.TryGetIndex(_selectedIndex, out PlacementCatalog.Entry entry) ||
                entry.prefab == null)
                return;

            Event current = Event.current;
            if (current.type != EventType.MouseMove && current.type != EventType.MouseDown)
                return;

            Ray ray = HandleUtility.GUIPointToWorldRay(current.mousePosition);
            if (!Physics.Raycast(ray, out RaycastHit hit, 1000f, settings.TerrainLayerMask, QueryTriggerInteraction.Ignore))
                return;

            Vector2Int rotated = PlacementMath.RotateFootprint(entry.footprintCells, _rotationY);
            Vector2Int hitCell = PlacementMath.WorldToCell(hit.point, settings);
            Vector2Int baseCell = PlacementMath.ClampBaseCell(
                PlacementMath.CenterBaseCell(hitCell, rotated), rotated, settings);

            Vector3 center = PlacementMath.CellCenterWorld(baseCell, rotated, settings);
            center.y = PlacementMath.SampleGroundHeight(terrain, center, rotated, settings);

            HashSet<Vector2Int> occupied = new HashSet<Vector2Int>(controller.OccupiedCells);
            bool valid = PlacementValidator.CanPlace(
                settings, terrain, center, baseCell, rotated, _rotationY,
                settings.BlockerMask, occupied, new Collider[32], out _);

            PlacementGridEditor.DrawFootprint(settings, terrain, center, rotated,
                valid ? settings.ValidColor : settings.InvalidColor);

            if (current.type == EventType.MouseDown && current.button == 0 && valid)
            {
                EditorPlace(controller, entry, baseCell, rotated, center);
                current.Use();
            }
        }

        private void EditorPlace(
            PlacementController controller,
            PlacementCatalog.Entry entry,
            Vector2Int baseCell,
            Vector2Int footprint,
            Vector3 center)
        {
            GameObject instance = PrefabUtility.InstantiatePrefab(entry.prefab) as GameObject;
            if (instance == null)
                return;

            Undo.RegisterCreatedObjectUndo(instance, "Grid Place " + entry.displayName);
            instance.transform.SetPositionAndRotation(center, Quaternion.Euler(0f, _rotationY, 0f));
            Undo.SetTransformParent(instance.transform, controller.transform, "Grid Place Parent");

            PlacedObject placed = Undo.AddComponent<PlacedObject>(instance);
            placed.Configure(entry.id, baseCell, footprint, _rotationY);

            controller.RebuildRegistry();
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            if (_autoRebake)
                EditorApplication.delayCall += RebakeNow;

            SceneView.RepaintAll();
        }

        private static void ClearPlacedObjects(PlacementController controller)
        {
            if (controller == null)
                return;

            PlacedObject[] placed = controller.GetComponentsInChildren<PlacedObject>();
            for (int i = 0; i < placed.Length; i++)
                Undo.DestroyObjectImmediate(placed[i].gameObject);

            controller.RebuildRegistry();
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        private static void RebakeNow()
        {
            NavMeshSurface surface = Object.FindAnyObjectByType<NavMeshSurface>();
            if (surface != null)
                surface.BuildNavMesh();
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;

            int separator = path.LastIndexOf('/');
            EnsureFolder(path.Substring(0, separator));
            AssetDatabase.CreateFolder(path.Substring(0, separator), path.Substring(separator + 1));
        }
    }
}
