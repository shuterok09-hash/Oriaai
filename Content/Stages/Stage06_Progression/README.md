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
- The goal planner compares head/body/leg armor as one defensive build. The vanilla set registry covers early wood/ore tiers, Ancient Iron/Gold/Cobalt/Necro/Shadow variants, pre-Hardmode utility/defense sets, Hardmode ore tiers, alternate Hallowed pieces, each separate Old One's Army base/upgraded armor tier, lunar sets, mixed Snow/Pink Snow pieces and both Beetle chest configurations. Armor-piece scoring uses defense and rarity, not shop price; set preservation weights distinguish survival effects (dodge, damage reduction, health regeneration and environmental immunity) from mainly offensive set effects. Armor progression also values completing a set when the agent already owns another matching piece in equipment or inventory, so recipe planning advances one component at a time instead of judging every item in isolation. This remains a prioritization heuristic, not a live simulation of every tooltip effect. Modded set hooks remain optional and are not required for vanilla play.
- All progression recipe plans—mining tools, armor, accessories and weapons—evaluate live recipes in execution order and share recipe availability/conditions, inventory-aware ingredient-group alternatives and ConsumeIngredient hooks with the crafting executor.
- Accessory planning and auto-equipment score class-aligned items against the agent's current combat specialization and honor vanilla accessory slot/pair compatibility.
- Accessory equipment checks the current tModLoader CanEquipAccessory and bidirectional CanAccessoryBeEquippedWith hooks, so slot restrictions and incompatible accessory pairs are respected.
- Existing auto-equipment selection equips a stronger available armor piece and keeps the replaced piece in the agent's inventory.
- Weapon selection compares approximate damage per attack interval, requires compatible ammunition for ammo-dependent weapons, and excludes mana weapons the agent cannot currently use. Auto-equipment leaves unavailable ammo/mana weapons in inventory until their resource requirement is met.
- A lightweight combat specialization is derived from the currently usable equipped weapon (or the strongest usable weapon before one is equipped). Matching-class weapons receive a modest affinity in weapon selection and auto-equipment; the preference is derived at runtime and adds no save/network fields.
- The progression planner now evaluates live craftable weapon recipes against the current usable weapon, using the same class-aware score and filtering out weapons whose ammo or mana requirements cannot currently be met. It gathers missing materials or crafts the upgrade through the agent's own inventory.
- The agent character model now retains full `ItemIO` data for non-combat inventory/equipment items that have per-item `ModItem` or `GlobalItem` state. The compact type/stack/prefix record remains as a compatibility fallback, while additional item tags preserve custom instance data across world saves.
- Non-combat item data is included in agent network snapshots. A serialized-data fingerprint detects changes to custom per-entity item state even when type, stack and prefix remain unchanged, so the roster snapshot is marked dirty only when the item data actually changes.
- Extended Player vanity armor, dye and miscellaneous cosmetic slots also fingerprint supported non-combat per-item mod data; changes to custom fields trigger a network snapshot while unchanged items reuse cached fingerprints between periodic refreshes. Their save/load path keeps a compact identity fallback for supported items when an ItemIO payload is damaged or a mod save hook fails.
- Recipe results are added using the final post-hook `Item` instance, preserving supported non-combat `ModItem`/`GlobalItem` data rather than reducing the output immediately to type, stack and prefix.
- Legacy world saves using schema v4 continue to load their compact inventory/equipment records; unavailable content or failed item-data deserialization falls back to the stored scalar identity without discarding the slot. Failed per-item mod save hooks are isolated to that item's extended data, so compact inventory/equipment records can still be saved.

## Runtime validation

The dedicated-server suite covers native per-item stack caps (including non-stackable armor), combined matching-stack/empty-slot capacity, exact-add rollback, output-full rejection without ingredient loss, successful single- and multi-batch Work Bench crafting, accurate multi-batch material deficits, stronger-armor selection, resource-aware weapon choice, vanilla melee/ranged/magic class inference, class-affinity scoring, class-matched accessory selection, accessory slot/pair compatibility hooks, complete vanilla/modded armor-set detection, armor-upgrade gathering, live alternative recipe-group selection and recipe-condition parity. It also verifies non-combat per-entity `GlobalItem` data through world save/load and network snapshots, change detection when custom data changes in place, item-aware exact-add, compatibility with v4 scalar saves, fallback when an item-data payload is damaged, isolation of a throwing mod `SaveData` hook, custom data preservation plus dirty-state detection for vanity, dye and miscellaneous cosmetic slots, and scalar fallback when a supported cosmetic item payload is damaged or its mod save hook throws.

## Remaining Stage 6 work

- Refine armor preservation weights and check any version-specific vanilla armor additions against the live game catalog.
- Continue expanding accessory-affinity metadata and refine pair-synergy weights from gameplay feedback.
- Extend the non-combat recipe planner to more condition-specific defensive armor and mining-tool progression paths.
- Extend full item-instance persistence to additional item categories with dedicated runtime validation; the current ItemIO slice intentionally covers non-combat items with per-item ModItem/GlobalItem data.
- Validate long progression runs across world difficulty, evil biome and hardmode transitions.
