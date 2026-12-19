# OriaAI prototype 0.2

## Current prototype

- Persistent friendly explorer NPCs with individual generated names.
- Local surface-wandering behaviour with ledge checks and obstacle hops.
- Basic exploration memory:
  - estimated distance travelled;
  - distinct terrain tile types detected near the explorer.
- World save/load persistence for the above memory and movement state.
- Server-authoritative spawn and remove operations.
- Client-side manager panel, opened with the configurable **O** keybind.
- No chat commands are needed for normal control.
- Limit of eight agents per world.
- No external AI service, subscription, API key, or local LLM required.

## Known limitations

- Explorers are NPCs, not separate Terraria player clients.
- The current movement logic only covers local surface patrol; it is not a robust cave pathfinder.
- Terrain memory records distinct tile types, not a fully mapped world or complete biome discovery.
- No item pickup, mining, inventory, crafting, or progression loop exists yet.
- Off-screen simulation and dedicated-server persistence still need runtime testing.
- GitHub Actions compiles and packages the mod. It cannot fully test visual UI interaction without a game client.

## Next milestones

1. Tile-grid pathfinding with slopes, platforms, gaps, doors, and cave entrances.
2. Region map and durable per-agent exploration journal.
3. Non-combat resource surveying and collection.
4. Simulated inventory and non-combat crafting progression.
5. Server-side simulation independent of nearby player visibility.
6. Stress tests for several agents and multiplayer reconnection.
