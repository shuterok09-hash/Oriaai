# OriaAI stage architecture

All stage-owned implementation lives under this directory. `StageCatalog.cs` is the canonical index for module IDs, ownership, status and direct dependencies.

| Stage | Module | Owns |
|---|---|---|
| 01 | Player foundation | Agent identity, character model, native Player avatar and world registration |
| 02 | Player controls | Brain orchestration and native Player controls |
| 03 | Extended Player state | Vanity, dyes, accessory slots, immunities, cooldowns and persistence adapters |
| 04 | Navigation and survival | A*, hazards, exploration, safe landing and recovery |
| 05 | Universal item actions | Server-authoritative vanilla actions, station adjacency and adapter contracts |
| 06 | Progression and equipment | Recipes, crafting, upgrades and progression goals |
| 07 | Campaign completion | Boss plans, encounters and late-game progression |
| 08 | World memory and learning | World map, biome/resource/structure knowledge and memory |
| 09 | Multiplayer integration | World settings and multiplayer coordination |
| 10 | Validation and regression | Runtime tests, regression fixtures and CI verification |

## Boundaries

- Each module owns its files and exposes public contracts to dependent modules.
- The root `OriaAI.cs`, UI and `Common` folders are composition/presentation edges, not gameplay rule containers.
- Cross-stage dependencies must be declared in `AgentStageCatalog`.
- `AgentBrain` orchestration is Stage 02; route/exploration/survival policy is Stage 04.
- Extended Player serialization is Stage 03; Stage 01 owns only the base avatar lifecycle.
- New item behavior belongs behind `IAgentItemActionHandler`; do not grow a switch over item types inside `AgentBrain`.
- Every stage change updates its module README, the catalog when dependencies/status change, and regression tests.

The initial move preserves CLR namespaces, save tags and packet layouts. File ownership changes without migrating world-save formats.
