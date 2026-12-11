# Grid Placement

Grid snapping for houses/props, usable in Play (top-down build mode) and in the Editor.

## Setup

1. `Tools > Grid Placement > Create Default Assets` (only needed once).
2. `Tools > Grid Placement > Setup Scene` — creates/uses the `Grid Placement System` object and wires Terrain, Camera, PlayerInput, CameraPerspectiveToggle and NavMeshSurface.
3. Open `Tools > Grid Placement > Placement Window`, then add prefabs to `PlacementCatalog` with their footprint in cells (1 cell = 4 m by default).

## Play

- Press `V` to enter top-down view.
- Press `B` to toggle build mode.
- Select a prefab in `PlacementController` (or via the window), then:
  - `Left Click` = place
  - `Q` / `E` = rotate 90°
  - `Right Click` = remove
- Green ghost = valid, red = invalid (slope, overlap, occupied cells, out of grid).

Placement is saved to `Assets/GridPlacement/Saves/<SceneName>.json`. NavMesh is rebaked 1 second after the last change.

## Editor

With the Placement Window open, pick a prefab and click in the Scene view. Grid lines and footprint outline follow the terrain. `Ctrl+Z` works. Use the window buttons to Save / Load / Clear / Rebake.
