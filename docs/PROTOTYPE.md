# OriaAI prototype 0.1

This iteration adds the first in-world autonomous agent.

## Included now

- A persistent custom NPC named **Explorer**.
- A simple server-authoritative decision loop.
- Local obstacle detection and small hops.
- Ledge avoidance and occasional direction changes.
- NPC world-save persistence through `NeedSaving`, `SaveData`, and `LoadData`.
- Chat commands:
  - `/oriaai spawn [count]`
  - `/oriaai list`
  - `/oriaai clear`
  - `/oriaai help`
- A cap of eight agents per world.
- English and Russian display names.

The first version reuses Terraria's Guide texture. It requires no custom art files, AI model, API key, or external service.

## Known limitations

This is a local exploration prototype, not a fully autonomous Terraria player:
- The explorer is implemented as a friendly NPC, not as a separate player client.
- It currently walks across nearby terrain; it does not mine, gather items, craft, use equipment, or progress through bosses.
- Navigation uses short collision probes, not a full map/pathfinding system.
- NPCs are persisted by the world save; long-distance server simulation and several independent agents still need separate testing.
- No build has yet been run against the user's local tModLoader installation.

## Next engineering milestones

1. Replace local ledge/wall probes with a tile-based route planner.
2. Add a persistent per-agent journal of visited regions and discoveries.
3. Add a safe resource-survey subsystem and inventory representation.
4. Add resource gathering and non-combat crafting progression.
5. Add off-screen/server-side simulation that does not require each agent to remain near the player.
6. Profile and test multiple agents in single-player and dedicated multiplayer.
