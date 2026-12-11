using System;
using System.Collections.Generic;
using UnityEngine;

namespace CraftIt.Placement
{
    [CreateAssetMenu(menuName = "Craft It/Grid Placement/Catalog", fileName = "PlacementCatalog")]
    public sealed class PlacementCatalog : ScriptableObject
    {
        [Serializable]
        public struct Entry
        {
            public string id;
            public string displayName;
            public GameObject prefab;
            public Vector2Int footprintCells;
        }

        [SerializeField] private Entry[] _entries = Array.Empty<Entry>();

        public IReadOnlyList<Entry> Entries => _entries ?? Array.Empty<Entry>();

        public bool TryGet(string id, out Entry entry)
        {
            IReadOnlyList<Entry> entries = Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].id, id, StringComparison.Ordinal))
                {
                    entry = entries[i];
                    return true;
                }
            }

            entry = default;
            return false;
        }

        public bool TryGetIndex(int index, out Entry entry)
        {
            IReadOnlyList<Entry> entries = Entries;
            if (index >= 0 && index < entries.Count)
            {
                entry = entries[index];
                return true;
            }

            entry = default;
            return false;
        }
    }
}
