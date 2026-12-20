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

Vanilla closed doors are handled by a dedicated tile adapter with reach validation and server tile synchronization. Arbitrary containers, trapdoors, mechanisms, traps, modded doors/tiles and unreviewed multi-tile objects remain unsupported and need dedicated adapters and regression fixtures.

Fishing is deliberately not simulated by the dedicated server. tModLoader marks important fishing hooks such as ModifyFishingAttempt and CanConsumeBait as local-client-only, and player-owned projectile creation must run on the client that owns the source. A synthetic agent Player is not Main.myPlayer; fabricating that identity or rolling fish drops on the server would bypass vanilla/modded hooks and create incorrect multiplayer behavior. Fishing needs a separate owner-client protocol or supported tModLoader adapter before it can be enabled safely.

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
