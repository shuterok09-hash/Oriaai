# Stage 05 — Universal item actions

Owns the priority-ordered item-action registry and extension contract. Handlers receive an item from the agent's own inventory and execute only with server/single-player authority.

Implemented vanilla adapters:
- Simple solid terrain blocks and background walls, with reach/occupancy checks, hook-aware consumption, inventory capture and server tile synchronization.
- Multi-tile vanilla workbenches, tables and chairs. The adapter uses each style's TileObjectData origin/footprint, checks reach and collision across the full footprint, refuses occupied cells, verifies every placed cell before consuming an item, and synchronizes the complete object.
- A separate whitelist for common vanilla crafting stations. Automatic crafting now routes station placement through this registry.

Arbitrary containers, doors, mechanisms, traps, modded tiles and unreviewed multi-tile objects are not accepted by these handlers; each needs its own dedicated adapter and regression fixture. Fishing and tile-entity interactions remain separate Stage 5 work because they require stateful vanilla interactions beyond safe placement.
