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

        public static bool CanUseObjectAt(
            AgentActionContext context, TileObjectData data, out Rectangle footprint)
        {
            footprint = Rectangle.Empty;
            if (context == null || data == null || context.Player == null)
                return false;

            int width = data.Width;
            int height = data.Height;
            if (width <= 0 || height <= 0 ||
                data.Origin.X < 0 || data.Origin.Y < 0 ||
                data.Origin.X >= width || data.Origin.Y >= height)
                return false;

            int left = context.TargetX - data.Origin.X;
            int top = context.TargetY - data.Origin.Y;
            if (left < 2 || top < 2 ||
                left + width > Main.maxTilesX - 2 ||
                top + height > Main.maxTilesY - 2)
                return false;

            footprint = new Rectangle(left * 16, top * 16, width * 16, height * 16);
            Player player = context.Player;
            if (player.Hitbox.Intersects(footprint))
                return false;

            for (int x = left; x < left + width; x++)
                for (int y = top; y < top + height; y++)
                    if (!player.IsInTileInteractionRange(
                        x, y, TileReachCheckSettings.Simple))
                        return false;

            return ItemLoader.CanUseItem(context.Item, player);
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

        public static void SynchronizePlacement(int x, int y) =>
            SynchronizePlacement(x, y, 1, 1);

        public static void SynchronizePlacement(int x, int y, int width, int height)
        {
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendTileSquare(-1, x, y, width, height);
        }
    }

    /// <summary>
    /// Places vanilla platforms through their dedicated placement path. Platforms
    /// are solid-top tiles and must not be handled by the generic terrain adapter.
    /// </summary>
    public sealed class AgentVanillaPlatformPlacementHandler : IAgentItemActionHandler
    {
        public string Id => "oriaai.vanilla.place-platform";
        public int Priority => 105;

        public bool CanExecute(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return false;

            return context.Item.createTile == TileID.Platforms &&
                context.Item.tileWand <= 0 &&
                TileLoader.GetTile(TileID.Platforms) == null;
        }

        public AgentActionResult Execute(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return AgentActionResult.Rejected("The platform item is no longer available.");
            if (!CanExecute(context))
                return AgentActionResult.Unsupported("This item is not a vanilla platform.");

            if (!AgentPlacementHelper.CanUseAt(context))
                return AgentActionResult.Rejected(
                    "The platform target is outside reach or the item cannot be used.");

            int x = context.TargetX;
            int y = context.TargetY;
            if (Framing.GetTileSafely(x, y).HasTile)
                return AgentActionResult.Rejected("The platform target is already occupied.");

            WorldGen.PlaceTile(
                x, y, TileID.Platforms, mute: true, forced: false,
                plr: context.Player.whoAmI, style: context.Item.placeStyle);

            Tile placed = Framing.GetTileSafely(x, y);
            if (!placed.HasTile || placed.TileType != TileID.Platforms)
                return AgentActionResult.Failed("Terraria rejected the platform placement.");

            AgentPlacementHelper.ConsumeSuccessfulPlacement(context);
            AgentPlacementHelper.SynchronizePlacement(x, y);
            return AgentActionResult.Success("Placed platform at " + x + "," + y + ".");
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
    /// Places the ordinary vanilla torch fixture using TileObjectData anchors and
    /// origin. Wall/floor placement style is left to Terraria's placement rules.
    /// </summary>
    public sealed class AgentVanillaTorchPlacementHandler : IAgentItemActionHandler
    {
        public string Id => "oriaai.vanilla.place-torch";
        public int Priority => 108;

        private static TileObjectData GetPlacementData(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context) ||
                context.Item.createTile != TileID.Torches ||
                context.Item.tileWand > 0 ||
                TileLoader.GetTile(TileID.Torches) != null)
                return null;

            return TileObjectData.GetTileData(
                TileID.Torches, context.Item.placeStyle);
        }

        public bool CanExecute(AgentActionContext context)
        {
            TileObjectData data = GetPlacementData(context);
            return data != null && data.Width > 0 && data.Height > 0 &&
                data.Origin.X >= 0 && data.Origin.Y >= 0 &&
                data.Origin.X < data.Width && data.Origin.Y < data.Height;
        }

        public AgentActionResult Execute(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return AgentActionResult.Rejected("The torch item is no longer available.");

            TileObjectData data = GetPlacementData(context);
            if (data == null)
                return AgentActionResult.Unsupported(
                    "Only vanilla torches use this placement adapter.");

            if (!AgentPlacementHelper.CanUseObjectAt(context, data, out Rectangle footprint))
                return AgentActionResult.Rejected(
                    "The torch footprint is outside reach or intersects the agent.");

            int left = footprint.X / 16;
            int top = footprint.Y / 16;
            for (int x = left; x < left + data.Width; x++)
                for (int y = top; y < top + data.Height; y++)
                    if (Framing.GetTileSafely(x, y).HasTile)
                        return AgentActionResult.Rejected(
                            "The torch footprint contains an occupied tile.");

            bool placed = WorldGen.PlaceObject(
                context.TargetX, context.TargetY, TileID.Torches,
                mute: true, style: context.Item.placeStyle,
                direction: context.Player.direction);
            if (!placed)
                return AgentActionResult.Rejected("Terraria rejected the torch placement.");

            bool complete = true;
            for (int x = left; x < left + data.Width; x++)
                for (int y = top; y < top + data.Height; y++)
                {
                    Tile tile = Framing.GetTileSafely(x, y);
                    if (!tile.HasTile || tile.TileType != TileID.Torches)
                        complete = false;
                }
            if (!complete)
                return AgentActionResult.Failed(
                    "Terraria did not create the complete torch footprint.");

            AgentPlacementHelper.ConsumeSuccessfulPlacement(context);
            AgentPlacementHelper.SynchronizePlacement(left, top, data.Width, data.Height);
            return AgentActionResult.Success("Placed torch at " + left + "," + top + ".");
        }
    }

    /// <summary>
    /// Places only ordinary vanilla furniture with well-defined multi-tile
    /// footprints. Containers, doors, mechanisms, traps and modded tiles are
    /// deliberately excluded and need their own reviewed adapters.
    /// </summary>
    public sealed class AgentVanillaFurniturePlacementHandler : IAgentItemActionHandler
    {
        public string Id => "oriaai.vanilla.place-furniture";
        public int Priority => 110;

        private static bool IsAllowedFurniture(int tileType) =>
            tileType == TileID.WorkBenches ||
            tileType == TileID.Tables ||
            tileType == TileID.Chairs;

        private static TileObjectData GetPlacementData(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return null;

            int type = context.Item.createTile;
            if (type < 0 || type >= TileLoader.TileCount ||
                context.Item.tileWand > 0 ||
                !IsAllowedFurniture(type) ||
                TileLoader.GetTile(type) != null)
                return null;

            return TileObjectData.GetTileData(type, context.Item.placeStyle);
        }

        public bool CanExecute(AgentActionContext context)
        {
            TileObjectData data = GetPlacementData(context);
            return data != null && data.Width > 0 && data.Height > 0 &&
                data.Origin.X >= 0 && data.Origin.Y >= 0 &&
                data.Origin.X < data.Width && data.Origin.Y < data.Height;
        }

        public AgentActionResult Execute(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return AgentActionResult.Rejected("The furniture item is no longer available.");

            TileObjectData data = GetPlacementData(context);
            if (data == null)
                return AgentActionResult.Unsupported(
                    "Only vanilla workbenches, tables and chairs use this furniture adapter.");

            if (!AgentPlacementHelper.CanUseObjectAt(context, data, out Rectangle footprint))
                return AgentActionResult.Rejected(
                    "The furniture footprint is outside reach or intersects the agent.");

            int left = footprint.X / 16;
            int top = footprint.Y / 16;
            int width = data.Width;
            int height = data.Height;

            for (int x = left; x < left + width; x++)
                for (int y = top; y < top + height; y++)
                    if (Framing.GetTileSafely(x, y).HasTile)
                        return AgentActionResult.Rejected(
                            "The furniture footprint contains an occupied tile.");

            WorldGen.PlaceObject(
                context.TargetX, context.TargetY, context.Item.createTile,
                mute: true, style: context.Item.placeStyle,
                direction: context.Player.direction);

            bool placedEveryCell = true;
            for (int x = left; x < left + width; x++)
                for (int y = top; y < top + height; y++)
                {
                    Tile placed = Framing.GetTileSafely(x, y);
                    if (!placed.HasTile || placed.TileType != context.Item.createTile)
                        placedEveryCell = false;
                }

            if (!placedEveryCell)
                return AgentActionResult.Failed(
                    "Terraria did not create the complete furniture footprint.");

            AgentPlacementHelper.ConsumeSuccessfulPlacement(context);
            AgentPlacementHelper.SynchronizePlacement(left, top, width, height);
            return AgentActionResult.Success(
                "Placed vanilla furniture at " + left + "," + top + ".");
        }
    }

    /// <summary>
    /// Places a reviewed set of vanilla crafting stations. Arbitrary multi-tile
    /// objects remain unsupported and must use dedicated adapters.
    /// </summary>
    public sealed class AgentVanillaCraftingStationPlacementHandler : IAgentItemActionHandler
    {
        public string Id => "oriaai.vanilla.place-crafting-station";
        public int Priority => 120;

        private static bool IsAllowedStation(int type) =>
            type == TileID.Anvils ||
            type == TileID.MythrilAnvil ||
            type == TileID.Furnaces ||
            type == TileID.Hellforge ||
            type == TileID.AdamantiteForge ||
            type == TileID.Sawmill ||
            type == TileID.Loom ||
            type == TileID.CookingPots ||
            type == TileID.TinkerersWorkbench ||
            type == TileID.ImbuingStation ||
            type == TileID.AlchemyTable ||
            type == TileID.Solidifier ||
            type == TileID.HeavyWorkBench ||
            type == TileID.DyeVat ||
            type == TileID.CrystalBall ||
            type == TileID.LunarCraftingStation ||
            type == TileID.IceMachine ||
            type == TileID.SkyMill;

        private static TileObjectData GetPlacementData(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return null;
            int type = context.Item.createTile;
            if (type <= 0 || type >= TileLoader.TileCount ||
                context.Item.tileWand > 0 || !IsAllowedStation(type) ||
                TileLoader.GetTile(type) != null)
                return null;
            return TileObjectData.GetTileData(type, context.Item.placeStyle);
        }

        public bool CanExecute(AgentActionContext context)
        {
            TileObjectData data = GetPlacementData(context);
            return data != null && data.Width > 0 && data.Height > 0 &&
                data.Origin.X >= 0 && data.Origin.Y >= 0 &&
                data.Origin.X < data.Width && data.Origin.Y < data.Height;
        }

        public AgentActionResult Execute(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return AgentActionResult.Rejected("The crafting-station item is no longer available.");
            TileObjectData data = GetPlacementData(context);
            if (data == null)
                return AgentActionResult.Unsupported(
                    "This item is not in the vanilla crafting-station whitelist.");
            if (!AgentPlacementHelper.CanUseObjectAt(context, data, out Rectangle footprint))
                return AgentActionResult.Rejected(
                    "The station footprint is outside reach or intersects the agent.");

            int left = footprint.X / 16;
            int top = footprint.Y / 16;
            int width = data.Width;
            int height = data.Height;
            for (int x = left; x < left + width; x++)
                for (int y = top; y < top + height; y++)
                    if (Framing.GetTileSafely(x, y).HasTile)
                        return AgentActionResult.Rejected(
                            "The station footprint contains an occupied tile.");

            bool placed = WorldGen.PlaceObject(
                context.TargetX, context.TargetY, context.Item.createTile,
                mute: true, style: context.Item.placeStyle,
                direction: context.Player.direction);
            if (!placed)
                return AgentActionResult.Rejected(
                    "Terraria rejected the crafting-station placement.");

            bool complete = true;
            for (int x = left; x < left + width; x++)
                for (int y = top; y < top + height; y++)
                {
                    Tile tile = Framing.GetTileSafely(x, y);
                    if (!tile.HasTile || tile.TileType != context.Item.createTile)
                        complete = false;
                }
            if (!complete)
                return AgentActionResult.Failed(
                    "Terraria did not create the complete crafting-station footprint.");

            AgentPlacementHelper.ConsumeSuccessfulPlacement(context);
            AgentPlacementHelper.SynchronizePlacement(left, top, width, height);
            return AgentActionResult.Success(
                "Placed crafting station at " + left + "," + top + ".");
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
