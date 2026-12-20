# Stage 05 — Universal item actions

Owns the priority-ordered item-action registry and extension contract. Handlers receive an item from the agent's own inventory and execute only with server/single-player authority.

Implemented vanilla adapters:
- Simple solid terrain blocks and background walls, with reach/occupancy checks, hook-aware consumption, inventory capture and server tile synchronization.
- Dedicated platform placement for vanilla solid-top platforms.
- Vanilla torch placement through TileObjectData, preserving Terraria's style, anchor and orientation rules.
- Multi-tile vanilla workbenches, tables and chairs with full-footprint checks.
- A separate whitelist for common vanilla crafting stations. Automatic crafting routes station placement through this registry.

Arbitrary containers, doors, mechanisms, traps, modded tiles and unreviewed multi-tile objects remain unsupported and need dedicated adapters and regression fixtures. Fishing and tile-entity interactions remain separate Stage 5 work: the synthetic server-side Player cannot safely be treated as a local client for the vanilla fishing pipeline.
