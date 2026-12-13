using System.Collections.Generic;
using UnityEngine;

namespace CraftIt.Placement
{
    public enum PlacementBlockReason
    {
        None,
        OutOfGrid,
        Occupied,
        Slope,
        Player,
        Overlap
    }

    public static class PlacementValidator
    {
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
            bool valid = CanPlace(settings, terrain, center, baseCell, rotatedFootprint, rotationY,
                blockerMask, occupied, overlapBuffer, null, out PlacementBlockReason blockReason);
            reason = ReasonText(blockReason);
            return valid;
        }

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
            out PlacementBlockReason blockReason)
        {
            return CanPlace(settings, terrain, center, baseCell, rotatedFootprint, rotationY,
                blockerMask, occupied, overlapBuffer, null, out blockReason);
        }

        /// <summary>
        /// Shared validation. playerBounds can be supplied by the controller to
        /// avoid repeated FindGameObjectsWithTag calls during a grid search.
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
            List<Bounds> playerBounds,
            out PlacementBlockReason blockReason)
        {
            blockReason = PlacementBlockReason.None;

            if (!PlacementMath.IsInside(baseCell, rotatedFootprint, settings))
            {
                blockReason = PlacementBlockReason.OutOfGrid;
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
                            blockReason = PlacementBlockReason.Occupied;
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
                        blockReason = PlacementBlockReason.Slope;
                        return false;
                    }
                }
            }

            Vector3 footprintSize = PlacementMath.FootprintSizeWorld(rotatedFootprint, settings);
            Vector3 extents = new Vector3(
                Mathf.Max(0.1f, footprintSize.x * 0.45f),
                Mathf.Max(2f, settings.CellSize),
                Mathf.Max(0.1f, footprintSize.z * 0.45f));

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

                if (HasTag(hit.transform, settings.PlayerTag))
                {
                    blockReason = PlacementBlockReason.Player;
                    return false;
                }

                if (hit.GetComponentInParent<PlacedObject>() != null)
                {
                    blockReason = PlacementBlockReason.Overlap;
                    return false;
                }
            }

            // Explicit player check by bounds: CharacterController is not always
            // returned by PhysX overlap queries.
            if (playerBounds == null)
            {
                playerBounds = new List<Bounds>();
                CollectPlayerBounds(settings.PlayerTag, playerBounds);
            }

            Bounds area = new Bounds(
                center + Vector3.up * extents.y,
                new Vector3(
                    Mathf.Max(0.1f, footprintSize.x),
                    Mathf.Max(4f, settings.CellSize * 2f),
                    Mathf.Max(0.1f, footprintSize.z)));

            for (int i = 0; i < playerBounds.Count; i++)
            {
                if (playerBounds[i].Intersects(area))
                {
                    blockReason = PlacementBlockReason.Player;
                    return false;
                }
            }

            return true;
        }

        public static void CollectPlayerBounds(string tag, List<Bounds> output)
        {
            output.Clear();

            if (string.IsNullOrEmpty(tag))
                return;

            GameObject[] players = GameObject.FindGameObjectsWithTag(tag);
            for (int i = 0; i < players.Length; i++)
            {
                Collider[] colliders = players[i].GetComponentsInChildren<Collider>();
                if (colliders.Length == 0)
                {
                    output.Add(new Bounds(players[i].transform.position, Vector3.one * 2f));
                    continue;
                }

                for (int c = 0; c < colliders.Length; c++)
                {
                    if (colliders[c].enabled)
                        output.Add(colliders[c].bounds);
                }
            }
        }

        public static string ReasonText(PlacementBlockReason reason)
        {
            switch (reason)
            {
                case PlacementBlockReason.OutOfGrid: return "Di luar area grid";
                case PlacementBlockReason.Occupied: return "Sel sudah terisi";
                case PlacementBlockReason.Slope: return "Terrain terlalu miring";
                case PlacementBlockReason.Player: return "Menimpa player";
                case PlacementBlockReason.Overlap: return "Bentrok dengan objek lain";
                default: return string.Empty;
            }
        }

        private static bool HasTag(Transform target, string tag)
        {
            if (string.IsNullOrEmpty(tag))
                return false;

            Transform current = target;
            while (current != null)
            {
                if (current.CompareTag(tag))
                    return true;

                current = current.parent;
            }

            return false;
        }

        /// <summary>
        /// Searches outward from the desired cell until a valid cell is found
        /// or the whole grid has been checked.
        /// </summary>
        public static bool TryFindNearestValidCell(
            GridPlacementSettings settings,
            Terrain terrain,
            Vector2Int desiredCell,
            Vector2Int rotatedFootprint,
            float rotationY,
            LayerMask blockerMask,
            HashSet<Vector2Int> occupied,
            Collider[] overlapBuffer,
            List<Bounds> playerBounds,
            out Vector2Int result,
            out PlacementBlockReason blockReason)
        {
            int maxRadius = Mathf.Max(settings.Width, settings.Depth);
            blockReason = PlacementBlockReason.OutOfGrid;

            for (int radius = 0; radius <= maxRadius; radius++)
            {
                for (int dz = -radius; dz <= radius; dz++)
                {
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != radius)
                            continue;

                        Vector2Int cell = PlacementMath.ClampBaseCell(
                            desiredCell + new Vector2Int(dx, dz), rotatedFootprint, settings);

                        Vector3 center = PlacementMath.CellCenterWorld(cell, rotatedFootprint, settings);
                        center.y = PlacementMath.SampleGroundHeight(terrain, center, rotatedFootprint, settings);

                        if (CanPlace(settings, terrain, center, cell, rotatedFootprint, rotationY,
                                     blockerMask, occupied, overlapBuffer, playerBounds, out blockReason))
                        {
                            result = cell;
                            blockReason = PlacementBlockReason.None;
                            return true;
                        }
                    }
                }
            }

            result = desiredCell;
            return false;
        }
    }
}
