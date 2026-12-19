# OriaAI prototype — player model, knowledge catalogue and world map

## Implemented

- Separate persistent `AgentCharacter` model with unique ID, personal inventory/equipment, base and effective life/mana maxima, goal state, progression stage and individual discovery memory.
- A per-agent `AgentPlayerAvatar : Terraria.Player` used for native player-model rendering and temporary Player-array participation.
- Native `Main.PlayerRenderer.DrawPlayer` rendering with synced inventory, armor/accessory draw slots and stable individual appearance derived from the character ID.
- Temporary `Main.player` slot masking during `PreUpdatePlayers`/ `PostUpdatePlayers`; Terraria's regular update loop consequently calls `Player.Update(slot)` for the agent, and the original player slot is restored afterwards.
- The NPC remains a persistent/network shell; the Player avatar supplies real player collision, gravity, movement physics, liquid exposure, buff ticking and standard equipment/accessory update logic. The existing goal planner sends simple left/right/jump controller input to it.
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

- The persistent/network shell remains `WorldExplorer : ModNPC`, but the actual visible model and physical movement are supplied by `AgentPlayerAvatar : Player`. The avatar temporarily occupies an unused `Main.player` slot during `PreUpdatePlayers`/ `PostUpdatePlayers`, so Terraria runs the normal `Player.Update(slot)` lifecycle for it. Position and velocity are then mirrored back to the NPC shell for persistence and network synchronization. During NPC and projectile phases, the avatar is temporarily exposed again so vanilla target selection and damage handling can treat it as a Player. The original slot reference is restored after every phase.
- The item/recipe catalogue drives live crafting from the agent's personal inventory. Some modded tile items with custom placement logic, TileEntity stations, and recipe conditions that require a real Player may still need dedicated handling.
- Navigation uses bounded A* over coarse 4x4-tile open-space cells. It does not yet fully model multi-level jumping, platforms, ropes, grapples, liquids or all hazard avoidance.
- Biome identification is based on observed tile markers at region granularity, not exact vanilla biome simulation or wall/liquid/NPC influence.
- Chest access is restricted to unlocked containers away from active players; the NPC transfers useful contents directly into its personal inventory rather than opening a player-style chest UI.
- The standard 50-slot personal inventory, all seven standard accessory slots, armor, and independent weapon/tool model slots are synchronized into Player.inventory/Player.armor. Since the regular `Player.Update` path runs, standard functional equipment modifiers, buff/debuff timers, ordinary gravity/collision and liquid handling are processed by Terraria. The planner currently only drives left/right and jump controls; hooks/ropes, wings/flight, mounts, opening doors, controlled item-use, fishing and other player actions still need dedicated AI behaviours. Buff state is currently held by the runtime Player object and is not yet fully serialized to AgentCharacter.
- Vanilla NPC/projectile damage is applied to the Player avatar during the normal world phases and captured back into the agent's persistent health. The avatar owns ordinary movement, physics, liquids, equipment and buff ticking; the NPC shell remains the persistence/network/recovery anchor. The temporary Main.player masking and multiplayer damage routing still require runtime validation, especially with other mods that also patch player slots.
- GitHub Actions compiles and packages the mod but does not boot a Terraria client.

## Remaining stages and acceptance criteria

1. Extend Player action selection: platform fall-through, grapple/rope use, wings/flight, mounts, door/open interaction, item-use, fishing and other environment actions. The core Player.Update loop, ordinary physics, collisions, liquids, standard accessory updates and buff ticking already run.
2. Persist/synchronize complete Player state: active buffs/debuffs, immunity/cooldowns, food, equipment dyes/vanity, all standard functional and vanity slots and modded extra accessory slots.
3. Harden navigation/survival planning: hazard awareness, liquid/temperature environment, fall strategy and recovery decisions.
4. Expand objective planning beyond pickaxe gates: armor set choices, weapons/class loadouts, accessories, potion/buff preparation, exploration, events, town NPC dependencies and adaptive boss prerequisites.
5. Harden crafting integration for modded recipes: Player-dependent conditions, custom item-use placement, TileEntity stations, mod-specific stations and safe OnCraft/ConsumeIngredient contexts.
6. Finish autonomous boss progression, lunar tower phases and Moon Lord; validate every encounter in-world rather than only checking the plan source.
7. Add long-term event memory, learned failure recovery and plan persistence.
8. Harden multi-agent and multiplayer operation: temporary Player-slot masking, ownership/authority, damage sync, projectile ownership and compatibility with other mods.
9. Add client/server runtime test scenarios and long unattended play tests through endgame.

The current implementation uses a persistent NPC/network shell plus a Player subclass that participates in the actual vanilla Player.Update loop and native renderer. The avatar is updated by Terraria, but high-level AI still only issues basic directional/jump input; complete player action planning, state persistence and in-game acceptance tests remain outstanding.


## Stages 4+5

Global navigation computes bounded A* routes over sampled open-space cells (4×4 tiles). The planner sends horizontal/jump intent to the Player avatar; the normal Terraria Player update loop owns gravity, tile collision and physical movement, while the NPC remains the persistence/network shell. Each agent independently chooses its next pickaxe upgrade and recursively evaluates live recipe ingredients, including RecipeGroup alternatives, against its own inventory and the global ore index. Live crafting and a basic boss progression/combat loop are implemented; class-specific equipment plans, mechanics-aware boss combat and full player-action controls remain later stages.


## Stage 6 — collection and survival

Agents classify useful vanilla and modded drops from loaded item samples, collect them into their own inventory, and auto-equip better armor, accessories, weapons and tools. Drops near active human players are deliberately left alone. Agents search nearby unlocked chests that are not open by a player, move useful stacks into their own inventory, and synchronize changed chest slots in multiplayer. Each agent remembers searched chest coordinates. Personal healing potions use a 60-second cooldown and cave torches are placed from the agent's own torch supply. This does not yet model every Terraria hazard, buff effect, or full Player interaction.


## Stages 7+8 — crafting and boss progression

Agents now execute live tModLoader recipes against their own personal inventory, including ingredient-group alternatives, recipe conditions, required stations, ingredient quantity callbacks and OnCraft hooks. Crafting never calls Recipe.Create against Main.LocalPlayer. Crafting stations are indexed globally; when a required station is missing, an agent can place a station item from its own inventory or recursively craft the station item and gather its missing materials. Better crafted gear is auto-equipped.

The progression planner gates pickaxe upgrades around Skeletron, Wall of Flesh, the mechanical bosses and Plantera, then selects Golem, Cultist and Moon Lord as later milestones. Agents target active bosses and attack using their own equipped weapon and personal ammunition. Summoning items are consumed from the agent's own inventory; the vanilla `NPC.SpawnOnPlayer` API is invoked with that agent's own temporary Player avatar. Vanilla NPC/boss targeting uses the normal Player target-selection path while the avatar is inserted into Main.player. The complete encounter behavior and autonomous victory still require in-world validation.

Player model and update loop: the active model is a real `AgentPlayerAvatar : Player` rendered by Terraria's native PlayerRenderer. The avatar participates in the standard Player.Update loop and uses ordinary Player physics/equipment/buff calculations. The NPC shell remains for persistent state and network replication. The AI controller currently supplies only left/right/jump intent; controlled item-use, weapon/consumable use through Player controls, platform fall-through, hooks/ropes, wings/flight, mounts, doors and class/loadout behavior remain incomplete. The own-avatar boss summon change is compiled but not yet game-tested. Player-slot masking, damage forwarding, targeting, multiplayer, multi-part bosses, lunar towers and Moon Lord need live runtime validation.
