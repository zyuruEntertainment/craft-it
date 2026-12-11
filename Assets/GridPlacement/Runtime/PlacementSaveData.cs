using System;
using System.Collections.Generic;
using UnityEngine;

namespace CraftIt.Placement
{
    [Serializable]
    public sealed class PlacementSaveData
    {
        public string sceneName = string.Empty;
        public string settingsId = string.Empty;
        public List<PlacementEntry> entries = new List<PlacementEntry>();
    }

    [Serializable]
    public sealed class PlacementEntry
    {
        public string prefabId = string.Empty;
        public int cellX;
        public int cellZ;
        public int footprintX;
        public int footprintY;
        public float rotationY;
    }
}
