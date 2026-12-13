#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CraftIt.Editor
{
    /// <summary>
    /// The city GLB contains visual meshes (*_Medieval_0) and invisible proxy
    /// meshes (*_Collider_COLLIDER_0). Some building prefabs were created from
    /// the proxy mesh, so they show the transparent COLLIDER material with no
    /// texture. This tool swaps them back to the visual mesh + Medieval material
    /// and keeps the original proxy as a MeshCollider.
    /// </summary>
    public static class CityPrefabFixer
    {
        private const string CityPath = "Assets/Mdels/city.glb";
        private const string PrefabFolder = "Assets/Mdels/prefabs/bangunan";

        [MenuItem("Tools/Craft It/Fix City Building Prefabs")]
        public static void FixBuildingPrefabs()
        {
            Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>(StringComparer.OrdinalIgnoreCase);
            Material medieval = null;

            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(CityPath);
            if (assets == null)
            {
                Debug.LogError($"CityPrefabFixer: model '{CityPath}' not found.");
                return;
            }

            for (int i = 0; i < assets.Length; i++)
            {
                if (assets[i] is Mesh mesh)
                    meshes[mesh.name] = mesh;

                if (assets[i] is Material material && material.name == "Medieval")
                    medieval = material;
            }

            if (medieval == null)
            {
                Debug.LogError("CityPrefabFixer: 'Medieval' material not found in city.glb.");
                return;
            }

            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabFolder });
            int fixedCount = 0;

            for (int g = 0; g < guids.Length; g++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[g]);
                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                bool changed = false;

                MeshFilter[] filters = contents.GetComponentsInChildren<MeshFilter>(true);
                for (int i = 0; i < filters.Length; i++)
                {
                    MeshFilter filter = filters[i];
                    Mesh mesh = filter.sharedMesh;
                    if (mesh == null)
                        continue;

                    if (mesh.name.IndexOf("_Collider_COLLIDER_0", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        string baseName = mesh.name.Replace("_Collider_COLLIDER_0", string.Empty);
                        Mesh visual = FindMesh(meshes, baseName + "_Medieval_0");
                        if (visual == null)
                            continue;

                        Mesh proxy = mesh;
                        filter.sharedMesh = visual;

                        MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                        if (renderer != null)
                        {
                            renderer.sharedMaterial = medieval;
                            renderer.enabled = true;
                        }

                        MeshCollider collider = filter.GetComponent<MeshCollider>();
                        if (collider == null)
                            collider = filter.gameObject.AddComponent<MeshCollider>();
                        collider.sharedMesh = proxy;

                        changed = true;
                    }
                    else if (mesh.name.IndexOf("_Medieval_0", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                        if (renderer != null &&
                            (renderer.sharedMaterial == null || renderer.sharedMaterial.name != "Medieval"))
                        {
                            renderer.sharedMaterial = medieval;
                            renderer.enabled = true;
                            changed = true;
                        }

                        // Prefabs that were already visual may still lack a
                        // collider. Add the matching proxy mesh as MeshCollider.
                        string baseName = mesh.name.Replace("_Medieval_0", string.Empty);
                        Mesh proxy = FindMesh(meshes, baseName + "_Collider_COLLIDER_0");
                        if (proxy != null && filter.GetComponent<MeshCollider>() == null)
                        {
                            MeshCollider collider = filter.gameObject.AddComponent<MeshCollider>();
                            collider.sharedMesh = proxy;
                            changed = true;
                        }
                    }
                }

                if (changed)
                {
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                    fixedCount++;
                    Debug.Log("CityPrefabFixer: fixed " + path);
                }

                PrefabUtility.UnloadPrefabContents(contents);
            }

            Debug.Log($"CityPrefabFixer: fixed {fixedCount} building prefab(s).");
        }

        private static Mesh FindMesh(Dictionary<string, Mesh> meshes, string name)
        {
            Mesh mesh;
            return meshes.TryGetValue(name, out mesh) ? mesh : null;
        }
    }
}
#endif
