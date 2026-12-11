using System.Collections.Generic;
using UnityEngine;

namespace CraftIt.Placement
{
    public static class PlacementValidator
    {
        /// <summary>
        /// Returns false with a human-readable reason when the footprint cannot
        /// be placed at this cell. Shared by runtime and Editor.
        /// </summary>
        public static bool CanPlace(
            GridPlacementSettings settings,
            Terrain terrain,
            Vector3 center,
            Vector2Int baseCell,
            Vector2Int rotatedFootprint,
            float rotationY,
            LayerMask blockerMask,
            HashSet<Vector2Int> occupied,
            Collider[] overlapBuffer,
            out string reason)
        {
            reason = string.Empty;

            if (!PlacementMath.IsInside(baseCell, rotatedFootprint, settings))
            {
                reason = "Di luar area grid";
                return false;
            }

            if (occupied != null)
            {
                for (int x = 0; x < rotatedFootprint.x; x++)
                {
                    for (int z = 0; z < rotatedFootprint.y; z++)
                    {
                        if (occupied.Contains(new Vector2Int(baseCell.x + x, baseCell.y + z)))
                        {
                            reason = "Sel sudah terisi";
                            return false;
                        }
                    }
                }
            }

            if (terrain != null && terrain.terrainData != null)
            {
                Vector3 size = PlacementMath.FootprintSizeWorld(rotatedFootprint, settings);
                float hx = size.x * 0.5f;
                float hz = size.z * 0.5f;

                Vector3[] samples =
                {
                    center,
                    center + new Vector3(hx, 0f, hz),
                    center + new Vector3(-hx, 0f, hz),
                    center + new Vector3(hx, 0f, -hz),
                    center + new Vector3(-hx, 0f, -hz)
                };

                for (int i = 0; i < samples.Length; i++)
                {
                    Vector3 normal = PlacementMath.SampleNormal(terrain, samples[i]);
                    if (Vector3.Angle(Vector3.up, normal) > settings.MaxSlope)
                    {
                        reason = "Terrain terlalu miring";
                        return false;
                    }
                }
            }

            Vector3 footprintSize = PlacementMath.FootprintSizeWorld(rotatedFootprint, settings);
            Vector3 extents = new Vector3(
                footprintSize.x * 0.45f,
                Mathf.Max(2f, settings.CellSize),
                footprintSize.z * 0.45f);

            int count = Physics.OverlapBoxNonAlloc(
                center + Vector3.up * extents.y,
                extents,
                overlapBuffer,
                Quaternion.identity,
                blockerMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < count; i++)
            {
                Collider hit = overlapBuffer[i];
                if (hit == null || hit is TerrainCollider)
                    continue;

                if (hit.GetComponentInParent<PlacedObject>() != null)
                {
                    reason = "Bentrok dengan objek lain";
                    return false;
                }
            }

            return true;
        }
    }
}
