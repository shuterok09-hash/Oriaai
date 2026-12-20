# Stage 06 — Progression and equipment

**Status: active.** Stage 6 owns personal recipe execution, dependency planning, upgrade goals and equipment selection. It consumes Stage 5 action contracts for world mutations and does not own navigation, server transport or multiplayer coordination.

## Implemented slice

- Live tModLoader recipes are executed against the agent's private inventory; the human player's `Main.LocalPlayer` inventory is never used.
- Ingredient reservations are checked as a complete set before removal.
- Recipe hooks run against the resulting output. If a hook fails, returns an invalid output, or changes the output into a stack that cannot fit, the original agent inventory is restored.
- Inventory capacity checks aggregate the free space in matching type/prefix stacks and all empty slots.
- Exact inventory adds are all-or-nothing and restore inventory/counters on an unexpected partial add.
- Existing upgrade planning selects the next pickaxe tier and expands recipe dependencies toward gatherable materials.
- Existing auto-equipment selection equips a stronger available armor piece and keeps the replaced piece in the agent's inventory.

## Runtime validation

The dedicated-server suite covers exact stack capacity, combining compatible stack space with empty slots, rejection without mutation when the output cannot fit, successful personal crafting of a vanilla workbench, and stronger-armor selection without regressing on a later pass.

## Remaining Stage 6 work

- Extend progression targets beyond pickaxes to useful weapons, armor sets, accessories and class-aware loadouts.
- Evaluate alternate recipes and recipe conditions consistently between planning and execution.
- Improve modded-item inventory serialization/identity where the character model still stores only type, stack and prefix.
- Validate long progression runs across world difficulty, evil biome and hardmode transitions.
