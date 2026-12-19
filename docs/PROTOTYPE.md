# OriaAI prototype — player model, knowledge catalogue and world map

## Implemented

- Separate persistent `AgentCharacter` model with unique ID, personal inventory/equipment, life/mana, goal state, progression stage and individual discovery memory.
- Vanilla/modded item catalogue built from tModLoader loaded content samples, including tool powers, equipment stats, item categories and placement types.
- Recipe catalogue built from the live tModLoader recipe registry, with outputs, stacks, ingredients, recipe groups, crafting stations and conditions count.
- Boss progression catalogue with current-world defeated flags.
- Town NPC service catalogue and a starter catalogue of world events.
- Incremental whole-world tile scan in bounded batches to avoid a single large frame stall.
- Region summaries at 64x64 tiles for surface/underground/cavern/underworld layers and observed biome types.
- Exact ore tile coordinates, chest positions and chest item contents; structure markers for dungeon, temple, sky islands, shadow orbs and altars.
- Map index and scan cursor persist with the world save; incomplete scans resume after loading.
- Changed tile regions are re-indexed after tile placement/destruction; chest loot index is refreshed periodically.
- In-game manager displays catalogue counts and global map indexing status.
- Per-agent collection of useful world drops (materials, equipment, weapons, tools, ammo and consumables) with nearby-player exclusion.
- Autonomous looting of unlocked, unoccupied chests into personal inventory, including chest-slot multiplayer synchronization and per-agent searched-chest memory.
- Automatic best-item selection for armor, accessories, weapons and tools; equipped pickaxes remain eligible for mining.
- Personal healing-potion cooldown management and automatic torch placement from the agent's own inventory.
- No shared warehouse, artificial home base or forced mining expedition loop.

## Current limitations

- The visible agent is still a friendly NPC. It is not yet a full Terraria Player controller with genuine movement, combat, crafting and all interactions.
- The item/recipe catalogue is a knowledge layer; the current planner chooses tool targets and missing ingredients but crafting is not yet executed.
- The world map is a tile/region index, not yet a connected navigation graph. It can locate ore and landmarks, but pathfinding to them is a later stage.
- Biome identification is based on observed tile markers at region granularity, not exact vanilla biome simulation or wall/liquid/NPC influence.
- Chest and ore coordinates are world facts; access routes and safety are not yet evaluated.
- GitHub Actions compiles and packages the mod but does not boot a Terraria client.

## Next stages

1. Build global navigation over the indexed world and reachable cave passages.
2. Create a goal planner that uses item/recipe and world knowledge together.
3. Implement safe collection, chest looting, crafting station use and equipment decisions.
4. Complete autonomous solo progression through Moon Lord.
5. Runtime tests, persistence, multiplayer and multi-agent simulation.


## Stages 4+5

Global navigation now computes bounded A* routes over sampled open-space cells (4×4 tiles), while the NPC retains Terraria gravity and local collision handling. Each agent independently chooses its next pickaxe upgrade and recursively evaluates live recipe ingredients, including RecipeGroup alternatives, against its own inventory and the global ore index. Crafting, boss combat, and full player controls remain later stages.


## Stage 6 — collection and survival

Agents classify useful vanilla and modded drops from loaded item samples, collect them into their own inventory, and auto-equip better armor, accessories, weapons and tools. Drops near active human players are deliberately left alone. Agents search nearby unlocked chests that are not open by a player, move useful stacks into their own inventory, and synchronize changed chest slots in multiplayer. Each agent remembers searched chest coordinates. Personal healing potions use a 60-second cooldown and cave torches are placed from the agent's own torch supply. This does not yet model every Terraria hazard, buff effect, or full Player interaction.
