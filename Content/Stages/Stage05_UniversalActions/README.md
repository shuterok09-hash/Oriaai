# Stage 05 — Universal item actions

Owns the priority-ordered item-action registry and extension contract. Handlers receive an item from the agent's own inventory and execute only with server/single-player authority.

Implemented vanilla adapters:
- Simple solid terrain blocks and background walls, with reach/occupancy checks, hook-aware consumption, inventory capture and server tile synchronization.
- Dedicated platform placement for vanilla solid-top platforms.
- Vanilla torch placement through TileObjectData, preserving Terraria's style, anchor and orientation rules.
- Multi-tile vanilla workbenches, tables and chairs with full-footprint checks.
- A separate whitelist for common vanilla crafting stations. Automatic crafting routes station placement through this registry.
- Crafting-station use through Terraria's Player.AdjTiles API. The recipe planner checks the active agent Player's real adjacency state, including vanilla adjacency and ModTile.AdjTiles aliases, rather than approximating range with a fixed tile scan.
- Positive buff consumables through a dedicated handler; healing potions and debuffs remain with the survival system. AgentBrain delegates successful buff use to the Stage 5 registry, which runs item hooks, applies the buff, consumes according to mod hooks and captures the agent inventory.

Vanilla closed doors and registered vanilla 2x2 chests are handled by dedicated tile adapters. Door actions verify reach and synchronize tile state. Chest actions verify the full footprint, lock/open state, nearby human players, transfer only safe non-combat vanilla items, synchronize changed slots, and prevent repeat collection. Modded item instances are not transferred because the durable agent inventory currently stores only type/stack/prefix.

## Fishing: unresolved owner-client integration

Fishing is intentionally **not enabled** for synthetic agent Players. This is not just a missing server-side hook call:

- tModLoader documents `ModPlayer.ModifyFishingAttempt`, `CatchFish`, `ModifyCaughtFish`, and `CanConsumeBait` as local-client-only hooks ([ModPlayer API](https://docs.tmodloader.net/docs/stable/class_mod_player.html)).
- `Projectile.owner` identifies the client that owns a projectile; tModLoader says the normal projectile owner should correspond to `Main.myPlayer` ([Projectile API](https://docs.tmodloader.net/docs/stable/class_projectile.html)).
- Agent avatars occupy separate free `Main.player` slots and are not owned by any connected client. Calling a subset of public `PlayerLoader` hook methods directly does not recreate Terraria's projectile ownership, fishing-attempt resolution, bait handling, and item synchronization as one supported pipeline ([PlayerLoader API](https://docs.tmodloader.net/docs/stable/class_player_loader.html)).

The mod must not temporarily replace `Main.player[Main.myPlayer]`, impersonate the human player, call local-only hooks on the dedicated server, or fabricate server-side fish drops. A correct implementation requires a supported owner-client protocol that explicitly carries the agent fishing context and validates the returned result on the server. Until that exists, fishing remains the one unimplemented core Stage 5 action.

## Third-party adapter integration

Register an adapter from the dependent mod's `ModSystem`, and unregister the same stable ID from `Unload`. The built-in registry only replaces OriaAI-owned IDs; it does not clear external registrations during initialization.

Example shape for a consumable mod item that grants a modded buff:

```csharp
public sealed class ExampleActionSystem : ModSystem
{
    private const string HandlerId = "examplemod.items.grant-agent-buff";

    public override void PostSetupContent()
    {
        AgentItemActionSystem.RegisterHandler(new ExampleBuffHandler());
    }

    public override void Unload()
    {
        AgentItemActionSystem.UnregisterHandler(HandlerId);
    }

    private sealed class ExampleBuffHandler : IAgentItemActionHandler
    {
        public string Id => HandlerId;
        public int Priority => 200;

        public bool CanExecute(AgentActionContext context) =>
            context != null &&
            context.Item != null &&
            !context.Item.IsAir &&
            context.Item.consumable &&
            context.Item.type == ModContent.ItemType<ExampleBuffItem>();

        public AgentActionResult Execute(AgentActionContext context)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return AgentActionResult.Rejected("Agent actions are server-authoritative.");

            context.Player.AddBuff(
                ModContent.BuffType<ExampleBuff>(), 60 * 60, quiet: true);

            Item item = context.Item;
            if (ItemLoader.ConsumeItem(item, context.Player))
            {
                ItemLoader.OnConsumeItem(item, context.Player);
                item.stack--;
                if (item.stack <= 0)
                    item.TurnToAir();
            }

            context.Avatar.CaptureCharacterState(context.Character);
            return AgentActionResult.Success("Applied the example mod buff.");
        }
    }
}
```

The example is intentionally limited to an item action that changes the agent's own Player state. World-changing adapters must additionally validate target bounds, interaction range, collision/anchors and tile/entity state, verify the world mutation before consuming the item, and synchronize the affected world area on the server. Use `Unsupported` when an item is not yours; use `Rejected` for a supported item with an invalid target. Do not call local-client-only hooks or mutate `Main.myPlayer`.


## Server-authoritative tile actions

The tile-action registry is separate from the item-action registry. Implementations receive an agent and a tile coordinate, are dispatched only on the server/single-player host, and must own their own reach, footprint, lock, permission and synchronization checks. The built-in chest adapter only accepts the top-left coordinate of a registered vanilla 2x2 chest, refuses locked/open chests and chests near real players, and transfers only vanilla items whose state is fully represented by AgentCharacter. It does not call arbitrary ModTile.RightClick methods.

Third-party mods can register a custom tile-entity adapter through `AgentTileActionSystem.RegisterHandler` and unregister its stable ID in `ModSystem.Unload`. Adapter code should mutate only its own explicitly supported server-side tile entity state and must send the correct tile/entity sync. Do not assume ModTile.RightClick is a server-side interaction API.

Fishing remains disabled for synthetic agent Players. tModLoader documents `ModifyFishingAttempt`, `CatchFish`, `ModifyCaughtFish`, and `CanConsumeBait` as local-client-only hooks. A synthetic agent is not `Main.myPlayer`, and no connected client owns its Player slot. The mod must not impersonate a local player or generate catches on the server, because either approach would bypass vanilla/modded hooks and multiplayer ownership checks. A supported owner-client identity/replication protocol is required before fishing can be enabled.

Passive chest and ground loot is limited to useful non-combat vanilla items. Items with damage, ammo or ammo-use fields are explicitly excluded; modded items remain in containers until durable ModItem/GlobalItem serialization is supported.
