using System;
using Microsoft.Xna.Framework;
using OriaAI.Content.Agents;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using OriaAI.Content.Systems;

namespace OriaAI.Content.Stages.Stage05_UniversalActions
{
    /// <summary>
    /// Transfers useful vanilla items from a nearby, unlocked vanilla chest into
    /// one agent's durable inventory. Modded items are excluded because AgentCharacter
    /// does not yet serialize arbitrary ModItem/GlobalItem payloads.
    /// </summary>
    public sealed class AgentVanillaChestLootHandler : IAgentTileActionHandler
    {
        public string Id => "oriaai.vanilla.loot-chest";
        public int Priority => 100;

        public static bool IsVanillaChest(Chest chest, int chestIndex)
        {
            if (chest == null || chest.item == null || Main.chest == null ||
                chestIndex < 0 || chestIndex >= Main.chest.Length ||
                !ReferenceEquals(Main.chest[chestIndex], chest) ||
                chest.x < 1 || chest.y < 1 ||
                chest.x >= Main.maxTilesX - 2 || chest.y >= Main.maxTilesY - 2)
                return false;

            Tile topLeft = Framing.GetTileSafely(chest.x, chest.y);
            if (!topLeft.HasTile ||
                (topLeft.TileType != TileID.Containers &&
                 topLeft.TileType != TileID.Containers2))
                return false;

            for (int dx = 0; dx < 2; dx++)
                for (int dy = 0; dy < 2; dy++)
                {
                    Tile part = Framing.GetTileSafely(chest.x + dx, chest.y + dy);
                    if (!part.HasTile || part.TileType != topLeft.TileType)
                        return false;
                }

            return true;
        }

        private static bool TryGetChest(
            AgentTileActionContext context, out int chestIndex, out Chest chest)
        {
            chestIndex = -1;
            chest = null;
            if (context == null || context.Avatar == null || context.Character == null)
                return false;

            chestIndex = Chest.FindChest(context.TargetX, context.TargetY);
            if (chestIndex < 0 || Main.chest == null || chestIndex >= Main.chest.Length)
                return false;

            chest = Main.chest[chestIndex];
            return chest != null &&
                chest.x == context.TargetX &&
                chest.y == context.TargetY &&
                IsVanillaChest(chest, chestIndex);
        }

        public bool CanExecute(AgentTileActionContext context) =>
            TryGetChest(context, out _, out _);

        private static bool IsWithinReach(Player player, int x, int y)
        {
            if (player == null)
                return false;

            // Vanilla chests occupy a 2x2 footprint; every cell must be reachable.
            for (int dx = 0; dx < 2; dx++)
                for (int dy = 0; dy < 2; dy++)
                    if (!player.IsInTileInteractionRange(
                        x + dx, y + dy, TileReachCheckSettings.Simple))
                        return false;

            return true;
        }

        private static bool IsProtectedByPlayer(Player agent, Chest chest, int chestIndex)
        {
            if (Chest.UsingChest(chestIndex) >= 0)
                return true;

            const float exclusionDistance = 10f * 16f;
            float exclusionSquared = exclusionDistance * exclusionDistance;
            Vector2 chestCenter = new Vector2(
                chest.x * 16f + 16f, chest.y * 16f + 16f);

            foreach (Player player in Main.player)
            {
                if (player == null || !player.active || player.dead ||
                    ReferenceEquals(player, agent) || player is AgentPlayerAvatar)
                    continue;

                if (player.chest == chestIndex ||
                    Vector2.DistanceSquared(player.Center, chestCenter) <= exclusionSquared)
                    return true;
            }

            return false;
        }

        public AgentTileActionResult Execute(AgentTileActionContext context)
        {
            if (!TryGetChest(context, out int chestIndex, out Chest chest))
                return AgentTileActionResult.Rejected(
                    "The target is no longer a registered vanilla chest.");

            if (Chest.IsLocked(chest.x, chest.y))
                return AgentTileActionResult.Rejected("The chest is locked.");

            if (!IsWithinReach(context.Player, chest.x, chest.y))
                return AgentTileActionResult.Rejected(
                    "The complete chest footprint is outside Terraria interaction range.");

            if (IsProtectedByPlayer(context.Player, chest, chestIndex))
                return AgentTileActionResult.Rejected(
                    "The chest is open or inside a real player's protected area.");

            AgentCharacter character = context.Character;
            if (character.HasSearchedChest(chest.x, chest.y))
                return AgentTileActionResult.Success(
                    0, "This chest has already been searched by this agent.");

            int transferred = 0;
            bool inventoryBlocked = false;
            bool chestChanged = false;

            for (int slot = 0; slot < chest.item.Length; slot++)
            {
                Item item = chest.item[slot];
                if (item == null || item.IsAir || item.stack <= 0 ||
                    item.ModItem != null ||
                    !AgentLootSystem.IsSafePassiveLootItem(item) ||
                    !AgentLootSystem.IsUsefulItemType(item.type))
                    continue;

                int originalStack = item.stack;
                int accepted = character.TryAddItem(
                    item.type, originalStack, (byte)item.prefix);
                if (accepted <= 0)
                {
                    inventoryBlocked = true;
                    continue;
                }

                item.stack -= accepted;
                if (item.stack <= 0)
                    item.TurnToAir();

                transferred += accepted;
                chestChanged = true;
                if (accepted < originalStack)
                    inventoryBlocked = true;

                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(
                        MessageID.SyncChestItem,
                        number: chestIndex,
                        number2: slot);
            }

            if (chestChanged)
                WorldKnowledgeSystem.MarkChestLootDirty();

            // Keep the chest searchable when inventory capacity prevented a full transfer.
            if (!inventoryBlocked)
                character.RecordSearchedChest(chest.x, chest.y);

            // The transfer mutated AgentCharacter directly; refresh the synthetic
            // Player inventory from that durable model instead of capturing stale Player slots.
            context.Avatar.SynchronizeCharacter(character);
            return AgentTileActionResult.Success(
                transferred,
                transferred > 0
                    ? "Collected " + transferred + " item(s) from a vanilla chest."
                    : "The chest contained no supported useful vanilla items.");
        }
    }
}
