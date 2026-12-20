using Microsoft.Xna.Framework;
using OriaAI.Content.Agents;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace OriaAI.Content.Stages.Stage05_UniversalActions
{
    internal static class AgentPlacementHelper
    {
        public static bool IsValidContext(AgentActionContext context)
        {
            if (context == null || context.Avatar == null || context.Character == null ||
                context.Item == null || context.Item.IsAir || !context.Item.consumable)
                return false;

            int slot = context.InventorySlot;
            return slot >= 0 && slot < context.Avatar.inventory.Length &&
                ReferenceEquals(context.Avatar.inventory[slot], context.Item);
        }

        public static bool CanUseAt(AgentActionContext context)
        {
            Player player = context.Player;
            int x = context.TargetX;
            int y = context.TargetY;
            if (x < 2 || y < 2 || x >= Main.maxTilesX - 2 || y >= Main.maxTilesY - 2)
                return false;

            return player.IsInTileInteractionRange(x, y, TileReachCheckSettings.Simple) &&
                !player.Hitbox.Intersects(new Rectangle(x * 16, y * 16, 16, 16)) &&
                ItemLoader.CanUseItem(context.Item, player);
        }

        public static void ConsumeSuccessfulPlacement(AgentActionContext context)
        {
            Item item = context.Item;
            if (item.consumable && ItemLoader.ConsumeItem(item, context.Player))
            {
                ItemLoader.OnConsumeItem(item, context.Player);
                item.stack--;
                if (item.stack <= 0)
                    item.TurnToAir();
            }

            // Keep the character model and synthetic Player inventory in lockstep.
            context.Avatar.CaptureCharacterState(context.Character);
        }

        public static void SynchronizePlacement(int x, int y)
        {
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendTileSquare(-1, x, y, 1, 1);
        }
    }

    /// <summary>
    /// Places only ordinary solid terrain blocks. Multi-tile objects, platforms,
    /// frame-important tiles, wands and custom ModTile objects are left to dedicated
    /// adapters so their origin/anchor/footprint rules cannot be bypassed.
    /// </summary>
    public sealed class AgentSolidBlockPlacementHandler : IAgentItemActionHandler
    {
        public string Id => "oriaai.vanilla.place-solid-block";
        public int Priority => 100;

        public bool CanExecute(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return false;

            Item item = context.Item;
            int type = item.createTile;
            return type >= 0 && type < TileLoader.TileCount &&
                item.tileWand <= 0 &&
                type < Main.tileSolid.Length && Main.tileSolid[type] &&
                type < Main.tileSolidTop.Length && !Main.tileSolidTop[type] &&
                type < Main.tileFrameImportant.Length && !Main.tileFrameImportant[type] &&
                TileObjectData.GetTileData(type, item.placeStyle) == null &&
                TileLoader.GetTile(type) == null;
        }

        public AgentActionResult Execute(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return AgentActionResult.Rejected("The block item is no longer available.");
            if (!CanExecute(context))
                return AgentActionResult.Unsupported("This tile requires a dedicated placement adapter.");
            if (!AgentPlacementHelper.CanUseAt(context))
                return AgentActionResult.Rejected("The target is outside placement reach or the item cannot be used.");

            int x = context.TargetX;
            int y = context.TargetY;
            Tile before = Framing.GetTileSafely(x, y);
            if (before.HasTile)
                return AgentActionResult.Rejected("The target tile is already occupied.");

            int tileType = context.Item.createTile;
            WorldGen.PlaceTile(
                x, y, tileType, mute: true, forced: false,
                plr: context.Player.whoAmI, style: context.Item.placeStyle);

            Tile placed = Framing.GetTileSafely(x, y);
            if (!placed.HasTile || placed.TileType != tileType)
                return AgentActionResult.Failed("Terraria rejected the block placement.");

            AgentPlacementHelper.ConsumeSuccessfulPlacement(context);
            AgentPlacementHelper.SynchronizePlacement(x, y);
            return AgentActionResult.Success("Placed solid block at " + x + "," + y + ".");
        }
    }

    /// <summary>
    /// Places a wall into an empty background slot. Existing walls are never
    /// overwritten by this generic handler.
    /// </summary>
    public sealed class AgentWallPlacementHandler : IAgentItemActionHandler
    {
        public string Id => "oriaai.vanilla.place-wall";
        public int Priority => 90;

        public bool CanExecute(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return false;

            int type = context.Item.createWall;
            return type > 0 && type < WallLoader.WallCount &&
                WallLoader.GetWall(type) == null;
        }

        public AgentActionResult Execute(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return AgentActionResult.Rejected("The wall item is no longer available.");
            if (!CanExecute(context))
                return AgentActionResult.Unsupported("This wall requires a dedicated placement adapter.");
            if (!AgentPlacementHelper.CanUseAt(context))
                return AgentActionResult.Rejected("The target is outside placement reach or the item cannot be used.");

            int x = context.TargetX;
            int y = context.TargetY;
            Tile target = Framing.GetTileSafely(x, y);
            if (target.WallType != 0)
                return AgentActionResult.Rejected("The target already has a wall.");

            int wallType = context.Item.createWall;
            if (!WallLoader.CanPlace(x, y, wallType))
                return AgentActionResult.Rejected("Terraria rejected this wall at the target.");

            WorldGen.PlaceWall(x, y, wallType, mute: true);
            Tile placed = Framing.GetTileSafely(x, y);
            if (placed.WallType != wallType)
                return AgentActionResult.Failed("Terraria did not place the requested wall.");

            AgentPlacementHelper.ConsumeSuccessfulPlacement(context);
            AgentPlacementHelper.SynchronizePlacement(x, y);
            return AgentActionResult.Success("Placed wall at " + x + "," + y + ".");
        }
    }
}
