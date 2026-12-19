# OriaAI prototype 0.1

This iteration adds the first in-world autonomous agent.

## Included

- A persistent friendly explorer NPC.
- A server-authoritative decision loop.
- Short obstacle probes and small jumps.
- Ledge avoidance.
- Occasional direction changes on open ground.
- Saved direction and route-change counter.
- Chat commands:
  - `/oriaai spawn [count]`
  - `/oriaai list` or `/oriaai status`
  - `/oriaai clear`
  - `/oriaai help`
- A cap of eight agents per world.
- English and Russian display names.

The explorer reuses Terraria's Guide texture. No model, API key, external service, or custom binary art asset is needed.

## Limitations

This is an early NPC-based prototype, not a fully autonomous Terraria player:
- The explorer is an NPC controlled by the mod, not an independent player client.
- It currently patrols nearby walkable terrain; it does not mine, gather items, craft, or maintain a full player inventory.
- Navigation uses local collision probes, not a full map or pathfinding system.
- The NPC requests world-save persistence, but long-distance/off-screen simulation and dedicated-server behavior still require testing.
- No build has yet been run against the user's local tModLoader installation.

## Next milestones

1. Tile-based route planning through surface terrain and caves.
2. Per-agent memory of visited regions and discoveries.
3. Resource surveying and collection.
4. A simple inventory and non-combat crafting progression.
5. Server-side simulation independent of nearby player visibility.
6. Stress tests for several agents and multiplayer reconnection.
