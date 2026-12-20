# Stage 05 — Universal item actions

Owns the priority-ordered item-action registry and extension contract. Handlers receive an item from the agent's own inventory and execute only with server/single-player authority.

Implemented vanilla adapters:
- Simple solid terrain blocks and background walls, with reach/occupancy checks, hook-aware consumption, inventory capture and server tile synchronization.
- Dedicated platform placement for vanilla solid-top platforms.
- Vanilla torch placement through TileObjectData, preserving Terraria's style, anchor and orientation rules.
- Multi-tile vanilla workbenches, tables and chairs with full-footprint checks.
- A separate whitelist for common vanilla crafting stations. Automatic crafting routes station placement through this registry.
- Crafting-station use through Terraria's Player.AdjTiles API. The recipe planner checks the active agent Player's real adjacency state, including vanilla adjacency and ModTile.AdjTiles aliases, rather than approximating range with a fixed tile scan.

Arbitrary containers, doors, mechanisms, traps, modded tiles and unreviewed multi-tile objects remain unsupported and need dedicated adapters and regression fixtures.

Fishing is deliberately not simulated by the dedicated server. tModLoader marks important fishing hooks such as ModifyFishingAttempt and CanConsumeBait as local-client-only, and player-owned projectile creation must run on the client that owns the source. A synthetic agent Player is not Main.myPlayer; fabricating that identity or rolling fish drops on the server would bypass vanilla/modded hooks and create incorrect multiplayer behavior. Fishing needs a separate owner-client protocol or supported tModLoader adapter before it can be enabled safely.
