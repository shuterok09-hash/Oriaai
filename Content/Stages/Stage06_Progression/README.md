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
- Armor auto-equipment compares the complete head/body/legs build and recognizes registered vanilla/modded set bonuses through tModLoader's live ArmorSetBonuses registry. A local armor upgrade is rejected when it would reduce the full-build score by breaking a completed set.
- Functional accessory auto-equipment checks every functional slot and calls tModLoader's CanEquipAccessory and bidirectional CanAccessoryBeEquippedWith hooks, including ModItem and GlobalItem restrictions. Incompatible items and pairs remain in inventory.
- Accessory scoring follows the agent's current combat specialization. Vanilla melee, ranged, magic and summon accessories have class affinities; modded accessories can expose their affinity through DamageType. Unknown custom classes remain adaptive instead of being assigned to an unrelated vanilla class.
- Recipe planning and execution share live RecipeAvailable checks, inventory-aware recipe-group alternative selection and ConsumeIngredient hooks. The planner follows the executor's live recipe order, evaluates alternatives, and recurses through the same dependency choices before requesting materials.
- Weapon selection compares approximate damage per attack interval, requires compatible ammunition for ammo-dependent weapons, and excludes mana weapons the agent cannot currently use. Auto-equipment leaves unavailable ammo/mana weapons in inventory until their resource requirement is met.
- A lightweight combat specialization is derived from the currently usable equipped weapon (or the strongest usable weapon before one is equipped). Matching-class weapons receive a modest affinity in weapon selection and auto-equipment; the preference is derived at runtime and adds no save/network fields.
- The progression planner now evaluates live craftable weapon recipes against the current usable weapon, using the same class-aware score and filtering out weapons whose ammo or mana requirements cannot currently be met. It gathers missing materials or crafts the upgrade through the agent's own inventory.
- The agent character model now retains full `ItemIO` data for non-combat inventory/equipment items that have per-item `ModItem` or `GlobalItem` state. The compact type/stack/prefix record remains as a compatibility fallback, while additional item tags preserve custom instance data across world saves.
- Non-combat item data is included in agent network snapshots. A serialized-data fingerprint detects changes to custom per-entity item state even when type, stack and prefix remain unchanged, so the roster snapshot is marked dirty only when the item data actually changes.
- Extended Player vanity armor, dye and miscellaneous cosmetic slots also fingerprint supported non-combat per-item mod data; changes to custom fields trigger a network snapshot while unchanged items reuse cached fingerprints between periodic refreshes. Their save/load path keeps a compact identity fallback for supported items when an ItemIO payload is damaged or a mod save hook fails.
- Recipe results are added using the final post-hook `Item` instance, preserving supported non-combat `ModItem`/`GlobalItem` data rather than reducing the output immediately to type, stack and prefix.
- Legacy world saves using schema v4 continue to load their compact inventory/equipment records; unavailable content or failed item-data deserialization falls back to the stored scalar identity without discarding the slot. Failed per-item mod save hooks are isolated to that item's extended data, so compact inventory/equipment records can still be saved.

## Runtime validation

The dedicated-server suite covers native per-item stack caps (including non-stackable armor), combined matching-stack/empty-slot capacity, exact-add rollback, output-full rejection without ingredient loss, successful single- and multi-batch Work Bench crafting, accurate multi-batch material deficits, stronger-armor selection, resource-aware weapon choice, vanilla melee/ranged/magic class inference, class-affinity scoring, armor-upgrade gathering and live-recipe accessory-upgrade goals. It also verifies non-combat per-entity `GlobalItem` data through world save/load and network snapshots, change detection when custom data changes in place, item-aware exact-add, compatibility with v4 scalar saves, fallback when an item-data payload is damaged, isolation of a throwing mod `SaveData` hook, custom data preservation plus dirty-state detection for vanity, dye and miscellaneous cosmetic slots, and scalar fallback when a supported cosmetic item payload is damaged or its mod save hook throws.

## Remaining Stage 6 work

- Expand build scoring beyond known class affinities and registered set completion to richer dynamic ModPlayer effects where mods provide a safe metadata contract. Arbitrary third-party runtime effects are not guessed or executed during score calculation.
- Validate long progression runs across world difficulty, evil biome and hardmode transitions.
- Extend full item-instance persistence to additional item categories with dedicated runtime validation; the current ItemIO slice intentionally covers non-combat items with per-item ModItem/GlobalItem data.
- Validate long progression runs across world difficulty, evil biome and hardmode transitions.
