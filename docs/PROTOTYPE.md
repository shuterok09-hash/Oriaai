# OriaAI prototype 0.4

## Implemented systems

- Persistent friendly explorer NPCs with individual names.
- Local surface movement with ledge checks, obstacle hops, and a stuck-recovery timer.
- Per-agent exploration memory:
  - estimated distance travelled;
  - distinct terrain tile types;
  - coarse visited world regions.
- Direction selection prefers the less-surveyed side when choosing a new route.
- Nearby loose material-drop pickup for wood, dirt, stone, and common pre-hardmode ores.
- Per-agent carried stock, persisted in the world save and synchronized from server to clients.
- Manager action to transfer all carried material stock into the requesting player's inventory.
- World save/load persistence for the explorers and world-level pause state.
- Server-authoritative spawn, clear, pause, and material-deposit operations.
- Client-side manager panel, opened with the configurable **O** keybind.
- No chat commands, external AI service, subscription, API key, or local LLM required.
- Limit of eight agents per world.

## Known limitations

- Explorers are NPCs, not separate Terraria player clients.
- Resource collection is pickup-only: they collect selected dropped materials they encounter, but do not mine blocks, chop trees, open chests, or craft.
- Movement currently covers local surface patrol; it is not a robust cave pathfinder.
- Region memory is coarse and does not yet create a full map.
- Off-screen simulation and dedicated-server persistence still need runtime testing.
- GitHub Actions compiles and packages the mod. It cannot fully test visual UI interaction without a game client.

## Next milestones

1. Tile-grid pathfinding with slopes, platforms, gaps, doors, and cave entrances.
2. Resource vein detection and autonomous mining.
3. Simulated inventory progression and crafting.
4. Server-side simulation independent of nearby player visibility.
5. Stress tests for several agents and multiplayer reconnection.
