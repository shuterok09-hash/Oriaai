# OriaAI prototype 0.3

## Implemented systems

- Persistent friendly explorer NPCs with individual names.
- Local surface movement with ledge checks, obstacle hops, and a stuck-recovery timer.
- Per-agent exploration memory:
  - estimated distance travelled;
  - distinct terrain tile types;
  - coarse visited world regions.
- Direction selection prefers the less-surveyed side when choosing a new route.
- World save/load persistence for the explorers and world-level pause state.
- Server-authoritative spawn, clear, and pause operations.
- Pause state is sent to clients when they open the manager, and broadcast to all clients when it changes.
- Client-side manager panel, opened with the configurable **O** keybind.
- No chat commands are needed for normal control.
- Limit of eight agents per world.
- No external AI service, subscription, API key, or local LLM required.

## Known limitations

- Explorers are NPCs, not separate Terraria player clients.
- Movement currently covers local surface patrol; it is not a robust cave pathfinder.
- Region memory is coarse and does not yet create a full map.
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
