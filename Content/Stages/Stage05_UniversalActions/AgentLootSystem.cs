using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using OriaAI.Content.Agents;
using OriaAI.Content.Systems;

namespace OriaAI.Content.Agents
{
    public struct AgentChestTarget
    {
        public int ChestIndex;
        public int X;
        public int Y;
        public bool ContainsPreferredItem;

        public AgentChestTarget(int chestIndex, int x, int y, bool containsPreferredItem)
        {
            ChestIndex = chestIndex;
            X = x;
            Y = y;
            ContainsPreferredItem = containsPreferredItem;
        }
    }

    /// <summary>
    /// Safe, server-authoritative collection for each independent agent.
    /// It avoids drops close to real players, locked chests, and chests currently
    /// open by a real player.
    /// </summary>
    public static class AgentLootSystem
    {
        public static bool IsUsefulItemType(int itemType)
        {
            if (itemType <= ItemID.None || itemType >= ItemLoader.ItemCount ||
                itemType == ItemID.CopperCoin || itemType == ItemID.SilverCoin ||
                itemType == ItemID.GoldCoin || itemType == ItemID.PlatinumCoin)
                return false;

            Item sample = ContentSamples.ItemsByType[itemType];
            if (sample == null || sample.type <= ItemID.None)
                return false;

            return sample.material ||
                sample.accessory ||
                sample.pick > 0 ||
                sample.axe > 0 ||
                sample.hammer > 0 ||
                sample.defense > 0 ||
                sample.damage > 0 ||
                sample.ammo > 0 ||
                sample.healLife > 0 ||
                sample.buffType > 0 ||
                sample.createTile == TileID.Torches ||
                sample.createTile == TileID.WorkBenches ||
                sample.createTile == TileID.Furnaces ||
                sample.createTile == TileID.Anvils ||
                sample.createTile == TileID.Hellforge ||
                sample.createTile == TileID.MythrilAnvil ||
                sample.createTile == TileID.TinkerersWorkbench ||
                sample.createTile == TileID.ImbuingStation ||
                sample.createTile == TileID.Sawmill ||
                sample.createTile == TileID.Loom ||
                sample.createTile == TileID.CookingPots ||
                sample.createTile == TileID.CrystalBall ||
                sample.createTile == TileID.LunarCraftingStation;
        }

        public static bool CanCollectWorldDrop(Item item)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || item == null ||
                !item.active || item.beingGrabbed || item.type <= ItemID.None ||
                !IsUsefulItemType(item.type))
                return false;

            // Do not compete with players for their immediate drops.
            const float playerExclusionDistance = 20f * 16f;
            float exclusionSquared = playerExclusionDistance * playerExclusionDistance;
            foreach (Player player in Main.player)
            {
                if (player == null || !player.active || player.dead)
                    continue;

                if (Vector2.DistanceSquared(player.Center, item.Center) <= exclusionSquared)
                    return false;
            }

            return true;
        }

        public static bool TryFindNearestLootableChest(
            AgentCharacter character,
            int fromTileX,
            int fromTileY,
            int maximumDistanceTiles,
            int preferredItemType,
            out AgentChestTarget result)
        {
            result = default;
            if (character == null || Main.netMode == NetmodeID.MultiplayerClient ||
                Main.chest == null || maximumDistanceTiles <= 0)
                return false;

            long maximumDistanceSquared = (long)maximumDistanceTiles * maximumDistanceTiles;
            long bestScore = long.MaxValue;
            bool found = false;

            for (int chestIndex = 0; chestIndex < Main.chest.Length; chestIndex++)
            {
                Chest chest = Main.chest[chestIndex];
                if (chest == null || chest.item == null || chest.x < 1 || chest.y < 1 ||
                    chest.x >= Main.maxTilesX - 1 || chest.y >= Main.maxTilesY - 1)
                    continue;

                long dx = chest.x - fromTileX;
                long dy = chest.y - fromTileY;
                long distanceSquared = dx * dx + dy * dy;
                if (distanceSquared > maximumDistanceSquared)
                    continue;

                if (!IsUsableChest(chest, chestIndex) ||
                    character.HasSearchedChest(chest.x, chest.y))
                    continue;

                bool hasUsefulItem = false;
                bool containsPreferred = false;
                foreach (Item item in chest.item)
                {
                    if (item == null || item.type <= ItemID.None || item.stack <= 0 ||
                        !IsUsefulItemType(item.type) ||
                        !character.CanAcceptItem(item.type, item.stack, (byte)item.prefix))
                        continue;

                    hasUsefulItem = true;
                    if (preferredItemType > ItemID.None && item.type == preferredItemType)
                        containsPreferred = true;
                }

                if (!hasUsefulItem)
                    continue;

                long score = distanceSquared;
                if (containsPreferred)
                    score = Math.Max(0L, score - maximumDistanceSquared / 2L);

                if (score >= bestScore)
                    continue;

                bestScore = score;
                result = new AgentChestTarget(chestIndex, chest.x, chest.y, containsPreferred);
                found = true;
            }

            return found;
        }

        public static int LootNearbyChests(AgentCharacter character, Player player, int rangeTiles)
        {
            if (character == null || player == null || !player.active ||
                Main.netMode == NetmodeID.MultiplayerClient || Main.chest == null)
                return 0;

            long rangeSquared = (long)rangeTiles * rangeTiles;
            int playerTileX = (int)(player.Center.X / 16f);
            int playerTileY = (int)((player.position.Y + player.height) / 16f);
            int collectedTotal = 0;
            bool anyChestChanged = false;

            for (int chestIndex = 0; chestIndex < Main.chest.Length; chestIndex++)
            {
                Chest chest = Main.chest[chestIndex];
                if (chest == null || chest.item == null || chest.x < 1 || chest.y < 1 ||
                    chest.x >= Main.maxTilesX - 1 || chest.y >= Main.maxTilesY - 1)
                    continue;

                long dx = chest.x - playerTileX;
                long dy = chest.y - playerTileY;
                if (dx * dx + dy * dy > rangeSquared)
                    continue;

                if (!IsUsableChest(chest, chestIndex) ||
                    character.HasSearchedChest(chest.x, chest.y))
                    continue;

                bool inventoryBlocked = false;
                bool chestChanged = false;

                for (int slot = 0; slot < chest.item.Length; slot++)
                {
                    Item item = chest.item[slot];
                    if (item == null || item.type <= ItemID.None || item.stack <= 0 ||
                        !IsUsefulItemType(item.type))
                        continue;

                    int originalStack = item.stack;
                    int accepted = character.TryAddItem(item.type, originalStack, (byte)item.prefix);
                    if (accepted <= 0)
                    {
                        inventoryBlocked = true;
                        continue;
                    }

                    item.stack -= accepted;
                    if (item.stack <= 0)
                        item.TurnToAir();

                    collectedTotal += accepted;
                    chestChanged = true;

                    if (accepted < originalStack)
                        inventoryBlocked = true;

                    if (Main.netMode == NetmodeID.Server)
                        NetMessage.SendData(MessageID.SyncChestItem, number: chestIndex, number2: slot);
                }

                if (chestChanged)
                    anyChestChanged = true;

                // Mark fully searched chests so an agent does not keep revisiting
                // containers that have no useful items or have been emptied.
                if (!inventoryBlocked)
                    character.RecordSearchedChest(chest.x, chest.y);

                if (collectedTotal >= 9999)
                    break;
            }

            if (anyChestChanged)
                WorldKnowledgeSystem.MarkChestLootDirty();

            return collectedTotal;
        }

        private static bool IsUsableChest(Chest chest, int chestIndex)
        {
            if (chest == null || chest.item == null || chest.x < 1 || chest.y < 1 ||
                chest.x >= Main.maxTilesX - 1 || chest.y >= Main.maxTilesY - 1)
                return false;

            if (Chest.IsLocked(chest.x, chest.y))
                return false;

            // Keep a small personal space around players: nearby chests are left for them.
            const float chestPlayerExclusionDistance = 10f * 16f;
            float exclusionSquared = chestPlayerExclusionDistance * chestPlayerExclusionDistance;
            Vector2 chestCenter = new Vector2(chest.x * 16f + 16f, chest.y * 16f + 16f);
            foreach (Player player in Main.player)
            {
                if (player == null || !player.active || player.dead)
                    continue;
                if (player.chest == chestIndex ||
                    Vector2.DistanceSquared(player.Center, chestCenter) <= exclusionSquared)
                    return false;
            }

            return true;
        }
    }
}