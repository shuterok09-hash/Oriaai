# OriaAI prototype — player model, knowledge catalogue and world map

## Implemented

- Separate persistent `AgentCharacter` model with unique ID, personal inventory/equipment, life/mana, goal state, progression stage and individual discovery memory.
- A per-agent `AgentPlayerAvatar : Terraria.Player` used for native player-model rendering and temporary Player-array participation in NPC/projectile targeting phases.
- Native `Main.PlayerRenderer.DrawPlayer` rendering with synced armor/accessory draw slots and stable individual appearance derived from the character ID.
- Temporary `Main.player` slot masking that restores original slot references after the NPC/projectile update phases; active human player slots are skipped.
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

- The autonomous actor and movement/physics brain are still a `WorldExplorer : ModNPC`. A separate `AgentPlayerAvatar : Player` now supplies the native Terraria player model, synced life/mana/defence and armor/accessory draw slots, and is temporarily exposed in an unused `Main.player` slot during NPC/projectile phases so vanilla target selection can see it. This is a compatibility bridge, not yet a full Player controller.
- The item/recipe catalogue drives live crafting from the agent's personal inventory. Some modded tile items with custom placement logic, TileEntity stations, and recipe conditions that require a real Player may still need dedicated handling.
- Navigation uses bounded A* over coarse 4x4-tile open-space cells. It does not yet fully model multi-level jumping, platforms, ropes, grapples, liquids or all hazard avoidance.
- Biome identification is based on observed tile markers at region granularity, not exact vanilla biome simulation or wall/liquid/NPC influence.
- Chest access is restricted to unlocked containers away from active players; the NPC transfers useful contents directly into its personal inventory rather than opening a player-style chest UI.
- The Player avatar is drawn through Terraria's native player renderer and receives armor/accessory objects for the corresponding draw layers. However, the avatar's full `Player.Update` lifecycle is not yet executed: functional accessory effects, buff ticking, set bonuses, player item-use, hooks, wings/flight, swimming, mounts, ropes, doors and player-style interactions remain incomplete. Physical locomotion still comes from the NPC actor.
- Damage from vanilla NPC targeting/projectile phases can be forwarded through the temporary Player avatar to the agent's persistent health, while the NPC actor remains the movement and recovery proxy. The temporary Main.player masking and multiplayer damage routing require runtime validation, especially with other mods that also patch player slots.
- GitHub Actions compiles and packages the mod but does not boot a Terraria client.

## Remaining stages and acceptance criteria

1. Finish a complete Player lifecycle: controlled `Player.Update`-equivalent phases, equipment effects, buff/debuff timers, life/mana regeneration, food, immunity and player-only hooks.
2. Move locomotion off the NPC proxy: collision, jump state, platforms, ropes/grapples, wings/flight, liquids, drowning, swimming, mounts, doors, fall damage and hazard avoidance.
3. Apply the functional inventory/equipment model: personal Player inventory and hotbar, all armor/accessory and vanity slots, functional accessories/set bonuses/dyes/prefixes, modded extra accessory slots and correct save/network sync.
4. Expand objective planning beyond pickaxe gates: armor set choices, weapons/class loadouts, accessories, potion/buff preparation, exploration, events, town NPC dependencies and adaptive boss prerequisites.
5. Harden crafting integration for modded recipes: Player-dependent conditions, custom item-use placement, TileEntity stations, mod-specific stations and safe OnCraft/ConsumeIngredient contexts.
6. Finish autonomous boss progression, lunar tower phases and Moon Lord; validate every encounter in-world rather than only checking the plan source.
7. Add long-term event memory, learned failure recovery and plan persistence.
8. Harden multi-agent and multiplayer operation: temporary Player-slot masking, ownership/authority, damage sync, projectile ownership and compatibility with other mods.
9. Add client/server runtime test scenarios and long unattended play tests through endgame.

The current implementation uses an NPC actor plus Player avatar bridge. It is intentionally not described as a completed Player controller until the real player update/movement/equipment loops and in-game acceptance tests pass.


## Stages 4+5

Global navigation now computes bounded A* routes over sampled open-space cells (4×4 tiles), while the NPC retains Terraria gravity and local collision handling. Each agent independently chooses its next pickaxe upgrade and recursively evaluates live recipe ingredients, including RecipeGroup alternatives, against its own inventory and the global ore index. Crafting, boss combat, and full player controls remain later stages.


## Stage 6 — collection and survival

Agents classify useful vanilla and modded drops from loaded item samples, collect them into their own inventory, and auto-equip better armor, accessories, weapons and tools. Drops near active human players are deliberately left alone. Agents search nearby unlocked chests that are not open by a player, move useful stacks into their own inventory, and synchronize changed chest slots in multiplayer. Each agent remembers searched chest coordinates. Personal healing potions use a 60-second cooldown and cave torches are placed from the agent's own torch supply. This does not yet model every Terraria hazard, buff effect, or full Player interaction.


## Stages 7+8 — crafting and boss progression

Agents now execute live tModLoader recipes against their own personal inventory, including ingredient-group alternatives, recipe conditions, required stations, ingredient quantity callbacks and OnCraft hooks. Crafting never calls Recipe.Create against Main.LocalPlayer. Crafting stations are indexed globally; when a required station is missing, an agent can place a station item from its own inventory or recursively craft the station item and gather its missing materials. Better crafted gear is auto-equipped.

The progression planner gates pickaxe upgrades around Skeletron, Wall of Flesh, the mechanical bosses and Plantera, then selects Golem, Cultist and Moon Lord as later milestones. Agents target active bosses and attack using their own equipped weapon and personal ammunition. Summoning items are consumed from the agent's own inventory. The previous 120-tile player proximity gate is removed; the vanilla spawn API uses an active player anywhere in the world. Vanilla bosses still target real Player entities, so this is not yet a truly independent Player entity.

Player model bridge: the active appearance is now a real `Player` subclass rendered with the native PlayerRenderer. A temporary slot mask exposes it to vanilla NPC and projectile target scans, then restores the original Main.player slot. The NPC remains the authority for movement, life recovery, exploration and autonomous logic; the bridge is not a full Player.Update implementation. Player-slot masking, Player Hurt routing, boss targeting and multiplayer behavior must be tested in a live client/server before they can be called complete. Boss spawning remains a best-effort encounter handoff; multi-part bosses, the Lunar Pillars and Moon Lord need full runtime validation.
