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
- Navigation uses bounded A* over coarse 4x4-tile open-space cells. It does not yet fully model multi-level jumping, platforms, ropes, grapples, liquids or all hazard avoidance.
- Biome identification is based on observed tile markers at region granularity, not exact vanilla biome simulation or wall/liquid/NPC influence.
- Chest access is restricted to unlocked containers away from active players; the NPC transfers useful contents directly into its personal inventory rather than opening a player-style chest UI.
- Automatic equipment selection updates the agent's personal equipment model; the visible NPC does not yet receive all combat statistics and equipment effects of a real Terraria Player.
- Potion stock/cooldown and torch placement are implemented, but the current friendly NPC is invulnerable and does not yet receive a complete damage/hazard simulation.
- GitHub Actions compiles and packages the mod but does not boot a Terraria client.

## Next stages

1. Implement actual recipe execution, material consumption, crafting stations and crafting result delivery to the agent's personal inventory.
2. Expand equipment planning to full armor sets, accessory synergies, modifiers and real in-game stat application.
3. Implement a full Terraria Player-like controller with combat, damage, buffs, movement tools, hazard handling and boss strategies.
4. Complete autonomous solo progression through Pre-Hardmode, Hardmode and Moon Lord.
5. Run long-duration single-player and multiplayer runtime tests, including save/load, multiple independent agents and server-authoritative collection.


## Stages 4+5

Global navigation now computes bounded A* routes over sampled open-space cells (4×4 tiles), while the NPC retains Terraria gravity and local collision handling. Each agent independently chooses its next pickaxe upgrade and recursively evaluates live recipe ingredients, including RecipeGroup alternatives, against its own inventory and the global ore index. Crafting, boss combat, and full player controls remain later stages.


## Stage 6 — collection and survival

Agents classify useful vanilla and modded drops from loaded item samples, collect them into their own inventory, and auto-equip better armor, accessories, weapons and tools. Drops near active human players are deliberately left alone. Agents search nearby unlocked chests that are not open by a player, move useful stacks into their own inventory, and synchronize changed chest slots in multiplayer. Each agent remembers searched chest coordinates. Personal healing potions use a 60-second cooldown and cave torches are placed from the agent's own torch supply. This does not yet model every Terraria hazard, buff effect, or full Player interaction.


## Stages 7+8 — crafting and boss progression

Agents now execute live tModLoader recipes against their own personal inventory, including ingredient-group alternatives, recipe conditions, required stations, ingredient quantity callbacks and OnCraft hooks. Crafting never calls Recipe.Create against Main.LocalPlayer. Crafting stations are indexed globally and upgrade chains can navigate to a required station. Better crafted gear is auto-equipped.

The progression planner gates pickaxe upgrades around Skeletron, Wall of Flesh, the mechanical bosses and Plantera, then selects Golem, Cultist and Moon Lord as later milestones. Agents target active bosses and attack using their own equipped weapon and personal ammunition. Summoning items are consumed from the agent's own inventory and NPC.SpawnOnPlayer is used only when an active player is nearby so vanilla server synchronization remains authoritative.

Limitations: NPCs are still not real Terraria Player entities and are currently invulnerable. Boss spawning is a best-effort vanilla encounter handoff; complex arena conditions, Plantera bulb behavior, multi-part bosses, the Lunar Pillars and Moon Lord need runtime validation in a live world. This build proves compilation and source structure, not an end-to-end boss clear.
