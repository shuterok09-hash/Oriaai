# Stage 05 — Universal item actions

Owns the priority-ordered item-action registry and extension contract for vanilla and mod-provided adapters. All handlers receive an agent-owned item and execute only with server/single-player authority.

## Implemented slices

- Priority-ordered handler registry with stable IDs, duplicate rejection and safe unregister.
- Vanilla solid-block placement for simple terrain tiles only (no frame-important or multi-tile objects).
- Vanilla wall placement into an empty wall slot.
- Reach checks, occupied-target checks, post-placement verification, inventory capture and server tile synchronization.
- The item is consumed only after the world confirms placement; mod consumption hooks are respected.

## Explicitly deferred

Furniture, doors, chests and all other multi-tile objects need dedicated handlers that respect `TileObjectData`, origins, anchors, styles and orientation. Wands, custom `ModTile` / `ModWall` behaviors and modded item actions also need dedicated adapters. Fishing and tile-entity/station interactions remain upcoming slices.

Do not call generic Player.ItemCheck paths that depend on `Main.myPlayer`.
