using UnityEngine;

namespace CraftIt.Placement
{
    /// <summary>
    /// Shared, allocation-free grid math used by both runtime placement and the
    /// Editor tools, so snapping behaves identically in Play and in the Scene view.
    /// </summary>
    public static class PlacementMath
    {
        public static Vector2Int WorldToCell(Vector3 point, GridPlacementSettings settings)
        {
            return new Vector2Int(
                Mathf.FloorToInt((point.x - settings.Origin.x) / settings.CellSize),
                Mathf.FloorToInt((point.z - settings.Origin.z) / settings.CellSize));
        }

        /// <summary>Centers a footprint on the cell under the cursor.</summary>
        public static Vector2Int CenterBaseCell(Vector2Int hitCell, Vector2Int footprint)
        {
            return hitCell - new Vector2Int(footprint.x / 2, footprint.y / 2);
        }

        /// <summary>90/270 degree rotations swap width and depth.</summary>
        public static Vector2Int RotateFootprint(Vector2Int footprint, float rotationY)
        {
            float angle = Mathf.Repeat(rotationY, 360f);
            bool swapped = (angle >= 45f && angle < 135f) || (angle >= 225f && angle < 315f);
            return swapped ? new Vector2Int(footprint.y, footprint.x) : footprint;
        }

        public static Vector2Int ClampBaseCell(Vector2Int cell, Vector2Int footprint, GridPlacementSettings settings)
        {
            cell.x = Mathf.Clamp(cell.x, 0, Mathf.Max(0, settings.Width - footprint.x));
            cell.y = Mathf.Clamp(cell.y, 0, Mathf.Max(0, settings.Depth - footprint.y));
            return cell;
        }

        public static bool IsInside(Vector2Int cell, Vector2Int footprint, GridPlacementSettings settings)
        {
            return cell.x >= 0 && cell.y >= 0 &&
                   cell.x + footprint.x <= settings.Width &&
                   cell.y + footprint.y <= settings.Depth;
        }

        public static Vector3 CellCenterWorld(Vector2Int baseCell, Vector2Int footprint, GridPlacementSettings settings)
        {
            return new Vector3(
                settings.Origin.x + (baseCell.x + footprint.x * 0.5f) * settings.CellSize,
                0f,
                settings.Origin.z + (baseCell.y + footprint.y * 0.5f) * settings.CellSize);
        }

        public static Vector3 FootprintSizeWorld(Vector2Int footprint, GridPlacementSettings settings)
        {
            return new Vector3(footprint.x * settings.CellSize, 0f, footprint.y * settings.CellSize);
        }

        /// <summary>Highest terrain sample among center and the four corners.</summary>
        public static float SampleGroundHeight(Terrain terrain, Vector3 center, Vector2Int footprint, GridPlacementSettings settings)
        {
            if (terrain == null)
                return 0f;

            Vector3 size = FootprintSizeWorld(footprint, settings);
            float hx = size.x * 0.5f;
            float hz = size.z * 0.5f;

            float height = terrain.SampleHeight(center);
            height = Mathf.Max(height, terrain.SampleHeight(center + new Vector3(hx, 0f, hz)));
            height = Mathf.Max(height, terrain.SampleHeight(center + new Vector3(-hx, 0f, hz)));
            height = Mathf.Max(height, terrain.SampleHeight(center + new Vector3(hx, 0f, -hz)));
            height = Mathf.Max(height, terrain.SampleHeight(center + new Vector3(-hx, 0f, -hz)));
            return height;
        }

        public static Vector3 SampleNormal(Terrain terrain, Vector3 worldPoint)
        {
            if (terrain == null || terrain.terrainData == null)
                return Vector3.up;

            Vector3 local = worldPoint - terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            float u = size.x > 0.0001f ? Mathf.Clamp01(local.x / size.x) : 0f;
            float v = size.z > 0.0001f ? Mathf.Clamp01(local.z / size.z) : 0f;

            Vector3 normal = terrain.terrainData.GetInterpolatedNormal(u, v);
            return terrain.transform.TransformDirection(normal).normalized;
        }
    }
}
