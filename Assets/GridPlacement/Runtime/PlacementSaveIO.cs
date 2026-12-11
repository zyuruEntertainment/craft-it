using System.IO;
using UnityEngine;

namespace CraftIt.Placement
{
    public static class PlacementSaveIO
    {
        public static string GetPath(string sceneName)
        {
            string root = Application.isEditor
                ? Path.Combine(Application.dataPath, "GridPlacement", "Saves")
                : Path.Combine(Application.persistentDataPath, "GridPlacement", "Saves");

            Directory.CreateDirectory(root);
            return Path.Combine(root, sceneName + ".json");
        }

        public static void Save(PlacementSaveData data, string sceneName)
        {
            if (data == null || string.IsNullOrEmpty(sceneName))
                return;

            File.WriteAllText(GetPath(sceneName), JsonUtility.ToJson(data, true));
        }

        public static bool TryLoad(string sceneName, out PlacementSaveData data)
        {
            data = null;
            if (string.IsNullOrEmpty(sceneName))
                return false;

            string path = GetPath(sceneName);
            if (!File.Exists(path))
                return false;

            string json = File.ReadAllText(path);
            data = JsonUtility.FromJson<PlacementSaveData>(json);
            return data != null;
        }
    }
}
