# OriaAI prototype — player model foundation

## Implemented in this stage

- A separate persistent `AgentCharacter` model, independent of the NPC renderer/controller.
- Unique agent ID and name.
- Personal 50-slot inventory with stacks and prefixes.
- Personal 10-slot equipment array.
- Starter tools and supplies.
- Life, mana, goal type, target item/coordinates and progression stage.
- Personal discovery memory for tile types and visited regions.
- Personal boss milestone storage.
- Save/load and multiplayer state serialization.
- NPC resource pickup now enters the agent's own inventory.
- Mining checks the actual pickaxe power represented by the pickaxe item in that inventory.
- Legacy prototype inventory and exploration memory are migrated into the new model.
- No shared warehouse, artificial home base or forced mining expedition loop.

## Current limitations

This is still a foundation, not a fully playable autonomous player:
- The visible agent is still a friendly NPC. It is not yet a complete Player entity with Terraria's real player controller, combat, crafting and interaction systems.
- The current movement and resource search are local; there is no global world graph or full map database yet.
- The knowledge base does not yet contain the complete recipe, loot, biome and boss progression graph.
- Inventory and equipment are internal data structures; item use, crafting and equipment effects are not yet fully executed in the world.
- GitHub Actions compiles the mod and validates source structure, but it does not boot a Terraria client.

## Next stages

1. Complete world knowledge: tile/item/recipe/biome/structure/boss database.
2. Global map scan and memory independent from local NPC visibility.
3. Global navigation and real player movement.
4. Autonomous planner and dependency graph for progression.
5. Gathering, looting, crafting and equipment actions.
6. Complete solo progression through Moon Lord.
7. Runtime tests, persistence, multiplayer and multi-agent simulation.
