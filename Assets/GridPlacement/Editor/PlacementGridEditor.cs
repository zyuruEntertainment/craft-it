using UnityEditor;
using UnityEngine;

namespace CraftIt.Placement.Editor
{
    /// <summary>Scene-view grid drawing shared by the placement window.</summary>
    public static class PlacementGridEditor
    {
        public static void DrawGrid(GridPlacementSettings settings, Terrain terrain)
        {
            if (settings == null || terrain == null || terrain.terrainData == null)
                return;

            int columns = Mathf.Max(1, settings.Width) + 1;
            int rows = Mathf.Max(1, settings.Depth) + 1;
            Vector3[] points = new Vector3[columns * rows];

            for (int z = 0; z < rows; z++)
            {
                for (int x = 0; x < columns; x++)
                {
                    Vector3 world = new Vector3(
                        settings.Origin.x + x * settings.CellSize,
                        0f,
                        settings.Origin.z + z * settings.CellSize);
                    points[z * columns + x] = new Vector3(world.x, terrain.SampleHeight(world) + 0.05f, world.z);
                }
            }

            int segmentCount = (settings.Width + 1) * settings.Depth + (settings.Depth + 1) * settings.Width;
            Vector3[] segments = new Vector3[segmentCount * 2];
            int index = 0;

            for (int z = 0; z <= settings.Depth; z++)
            {
                for (int x = 0; x < settings.Width; x++)
                {
                    segments[index++] = points[z * columns + x];
                    segments[index++] = points[z * columns + x + 1];
                }
            }

            for (int x = 0; x <= settings.Width; x++)
            {
                for (int z = 0; z < settings.Depth; z++)
                {
                    segments[index++] = points[z * columns + x];
                    segments[index++] = points[(z + 1) * columns + x];
                }
            }

            Handles.color = settings.GridColor;
            Handles.DrawLines(segments);
        }

        public static void DrawFootprint(
            GridPlacementSettings settings,
            Terrain terrain,
            Vector3 center,
            Vector2Int footprint,
            Color color)
        {
            if (settings == null || terrain == null)
                return;

            Vector3 size = PlacementMath.FootprintSizeWorld(footprint, settings);
            float hx = size.x * 0.5f;
            float hz = size.z * 0.5f;

            Vector3[] corners =
            {
                center + new Vector3(-hx, 0f, -hz),
                center + new Vector3(hx, 0f, -hz),
                center + new Vector3(hx, 0f, hz),
                center + new Vector3(-hx, 0f, hz)
            };

            for (int i = 0; i < corners.Length; i++)
                corners[i].y = terrain.SampleHeight(corners[i]) + 0.08f;

            Handles.color = color;
            Handles.DrawLines(new[]
            {
                corners[0], corners[1],
                corners[1], corners[2],
                corners[2], corners[3],
                corners[3], corners[0]
            });
        }
    }
}
