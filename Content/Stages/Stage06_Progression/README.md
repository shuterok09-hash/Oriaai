# Stage 06 — Progression and equipment

**Status: active.** Stage 6 owns personal recipe execution, dependency planning, upgrade goals and equipment selection. It consumes Stage 5 action contracts for world mutations and does not own navigation, server transport or multiplayer coordination.

## Implemented slice

- Live tModLoader recipes are executed against the agent's private inventory; the human player's `Main.LocalPlayer` inventory is never used.
- Ingredient reservations are checked as a complete set before removal.
- Recipe hooks run against the resulting output. If a hook fails, returns an invalid output, or changes the output into a stack that cannot fit, the original agent inventory is restored.
- Inventory capacity uses each loaded Terraria item's native `maxStack`, aggregating room across matching type/prefix stacks and empty slots. This applies to inventory, equipment, save and network snapshots.
- Exact inventory adds are all-or-nothing and restore inventory/counters on an unexpected partial add.
- Batch crafting scales every ingredient reservation before mutation, reports the complete material deficit, and propagates inventory/hook failures instead of hiding them as an unavailable recipe.
- Existing upgrade planning selects the next pickaxe tier and expands recipe dependencies toward gatherable materials.
- The goal planner also evaluates craftable head/body/leg armor upgrades against the currently equipped slot, filters disabled/unavailable recipes and chooses a material-gathering goal by upgrade value relative to material cost.
- The goal planner also evaluates crafted accessories against the weakest of the seven functional accessory slots, filters unavailable recipes and creates material-gather goals for upgrades with a better equipment score.
- Existing auto-equipment selection equips a stronger available armor piece and keeps the replaced piece in the agent's inventory.
- Weapon selection compares approximate damage per attack interval, requires compatible ammunition for ammo-dependent weapons, and excludes mana weapons the agent cannot currently use. Auto-equipment leaves unavailable ammo/mana weapons in inventory until their resource requirement is met.
- A lightweight combat specialization is derived from the currently usable equipped weapon (or the strongest usable weapon before one is equipped). Matching-class weapons receive a modest affinity in weapon selection and auto-equipment; the preference is derived at runtime and adds no save/network fields.
- The progression planner now evaluates live craftable weapon recipes against the current usable weapon, using the same class-aware score and filtering out weapons whose ammo or mana requirements cannot currently be met. It gathers missing materials or crafts the upgrade through the agent's own inventory.

## Runtime validation

The dedicated-server suite covers native per-item stack caps (including non-stackable armor), combined matching-stack/empty-slot capacity, exact-add rollback, output-full rejection without ingredient loss, successful single- and multi-batch Work Bench crafting, accurate multi-batch material deficits, stronger-armor selection, resource-aware weapon choice, vanilla melee/ranged/magic class inference, class-affinity scoring, armor-upgrade gathering and live-recipe accessory-upgrade goals.

## Remaining Stage 6 work

- Extend class awareness from weapon affinity to complete armor/set-bonus and accessory-synergy evaluation. Current class-aware weapon planning is a first slice, not a full build optimizer.
- Evaluate alternate recipes and recipe conditions consistently between planning and execution.
- Improve modded-item inventory serialization/identity where the character model still stores only type, stack and prefix.
- Validate long progression runs across world difficulty, evil biome and hardmode transitions.
