# Stage 05 — Server-authoritative vanilla actions

**Status: implemented for the supported Stage 5 scope.**

This stage owns priority-ordered item and tile action registries. Built-in handlers operate on an agent's own inventory and Player state, and world mutations run only in single-player or on the authoritative server. The registries are extension points, not a promise that every vanilla or modded item can be replayed through a synthetic Player.

## Delivered item actions

- Simple solid terrain blocks and background walls, with reach/occupancy checks, hook-aware consumption, inventory capture and server tile synchronization.
- Dedicated placement for vanilla platforms and torches.
- Whitelisted multi-tile workbenches, tables and chairs, plus common vanilla crafting stations. Placement uses `TileObjectData`, verifies the full footprint and consumes the item only after the world confirms placement.
- Vanilla Mythril/Orichalcum Anvil placement through the crafting-station whitelist.
- Positive timed-buff consumables through a dedicated handler. Healing items and debuffs remain owned by the survival system.

Crafting-station availability is checked through Terraria's `Player.AdjTiles()` API, including vanilla adjacency and `ModTile.AdjTiles` aliases. The recipe planner does not approximate crafting range with a hand-written tile scan.

## Delivered tile actions

- Opening ordinary vanilla closed doors through a dedicated tile handler with reach validation and server tile synchronization.
- Collecting safe, useful vanilla items from registered vanilla 2x2 chests. The handler validates the full chest footprint, lock/open state, interaction range and nearby human players; it synchronizes changed slots and records searched chests to prevent duplicate collection.
- Passive collection is restricted to useful non-combat items. Items with damage or ammunition fields are excluded.

The chest adapter does not invoke arbitrary `ModTile.RightClick` methods. Modded chest items are not transferred because the durable agent inventory currently stores only type/stack/prefix, not arbitrary `ModItem`/`GlobalItem` payloads.

## Registry and extension contract

Both registries support stable handler IDs, priority ordering, duplicate rejection, safe unregister and snapshot dispatch. A handler can return `Unsupported` to allow a lower-priority adapter to try; `Rejected` means the handler recognized the action but the requested target/state is invalid. Exceptions are converted to a failed action result rather than escaping the agent update loop.

Third-party mods can register an `IAgentItemActionHandler` or `IAgentTileActionHandler` from their own `ModSystem`, then unregister the same stable ID from `Unload`. Built-in initialization replaces only OriaAI-owned handler IDs and preserves earlier third-party registrations. World-changing adapters must validate their own bounds, reach, footprint, anchors, permissions and tile/entity synchronization. They must not call local-client-only hooks or mutate `Main.myPlayer`.

## Explicitly out of scope

- **Fishing:** tModLoader marks `ModifyFishingAttempt`, `CatchFish`, `ModifyCaughtFish` and `CanConsumeBait` as local-client-only hooks. Synthetic agents occupy separate `Main.player` slots and are not owned by a connected client. Fishing therefore needs a separately designed, supported owner-client protocol. This stage does not impersonate a human player, replace `Main.player[Main.myPlayer]`, call local-only hooks on a dedicated server, or fabricate server-side catches.
- Arbitrary `Player.ItemCheck` use paths that depend on the local cursor/player identity.
- Automatic behavior for every modded item, `ModTile` or tile entity. These require reviewed, mod-specific adapters.
- Transfer of modded chest contents until the agent's durable inventory can preserve complete item payloads.

These are explicit engine/API and adapter boundaries, not silently simulated behaviors. Fishing remains a separate future capability and is not part of the server-authoritative Stage 5 acceptance scope.

## Runtime validation

The dedicated-server runtime suite includes focused checks for item/tile registry ordering and lifecycle, buff consumables, vanilla doors, safe-loot filtering, chest reach/open-state/repeat-collection behavior, block/wall/platform/torch/furniture/station placement, occupied footprints, crafting adjacency and save/synchronization round trips. The suite is run by the repository's GitHub Actions workflow after building against the official stable tModLoader release.

Headless tests do not replace manual graphical-client checks or longer multiplayer play sessions.
