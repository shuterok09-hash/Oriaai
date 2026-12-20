# Stage 05 — Universal item actions

Owns the priority-ordered item-action registry and extension contract. Handlers receive an item from the agent's own inventory and execute only with server/single-player authority.

Implemented vanilla adapters:
- Simple solid terrain blocks and background walls, with reach/occupancy checks, hook-aware consumption, inventory capture and server tile synchronization.
- A dedicated multi-tile furniture adapter for vanilla workbenches, tables and chairs. It uses each style's TileObjectData origin/footprint, checks reach and collision across the full footprint, refuses occupied cells, verifies every placed cell before consuming an item, and synchronizes the complete object.

The furniture adapter is intentionally a whitelist. Containers, doors, mechanisms, traps, modded tiles and arbitrary multi-tile objects are not handled by it; each needs a dedicated adapter and regression fixture. Fishing and tile-entity/station interactions remain planned Stage 5 slices.

Do not call generic Player.ItemCheck paths that depend on Main.myPlayer.
