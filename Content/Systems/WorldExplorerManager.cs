using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Xna.Framework;
using OriaAI.Content.NPCs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Systems
{
    /// <summary>
    /// Server-authoritative lifecycle operations for the autonomous explorers.
    /// </summary>
    public static class WorldExplorerManager
    {
        public const int MaxExplorers = 8;
        private static bool _isPaused;
        private static readonly Dictionary<int, int> _warehouseStock = new Dictionary<int, int>();

        public static int TotalWarehouseResources
        {
            get
            {
                int total = 0;
                foreach (int amount in _warehouseStock.Values)
                    total += amount;
                return total;
            }
        }

        public static string GetWarehouseSummary()
        {
            if (_warehouseStock.Count == 0)
                return "empty";

            var summary = new StringBuilder();
            int shown = 0;
            foreach (KeyValuePair<int, int> item in _warehouseStock)
            {
                if (item.Value <= 0)
                    continue;

                if (shown > 0)
                    summary.Append(", ");
                summary.Append(Lang.GetItemNameValue(item.Key));
                summary.Append(" x");
                summary.Append(item.Value);
                shown++;
                if (shown >= 4)
                    break;
            }

            return summary.ToString();
        }

        public static int DepositExplorerToWarehouse(WorldExplorer explorer)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || explorer == null)
                return 0;

            int deposited = explorer.TransferStoredResourcesToWarehouse(_warehouseStock);
            if (deposited > 0 && Main.netMode == NetmodeID.Server)
                global::OriaAI.OriaAI.NotifyWarehouseChanged();
            return deposited;
        }

        public static int WithdrawWarehouseToPlayer(Player player)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || player == null || !player.active)
                return 0;

            int withdrawn = 0;
            foreach (KeyValuePair<int, int> resource in _warehouseStock)
            {
                if (resource.Value <= 0)
                    continue;

                player.QuickSpawnItem(player.GetSource_FromThis(), resource.Key, resource.Value);
                withdrawn += resource.Value;
            }

            _warehouseStock.Clear();
            if (withdrawn > 0 && Main.netMode == NetmodeID.Server)
                global::OriaAI.OriaAI.NotifyWarehouseChanged();
            return withdrawn;
        }

        public static void SaveWarehouse(TagCompound tag)
        {
            var stock = new List<int>();
            foreach (KeyValuePair<int, int> resource in _warehouseStock)
            {
                stock.Add(resource.Key);
                stock.Add(resource.Value);
            }
            tag["warehouseStock"] = stock;
        }

        public static void LoadWarehouse(TagCompound tag)
        {
            _warehouseStock.Clear();
            if (!tag.ContainsKey("warehouseStock"))
                return;

            IList<int> stock = tag.GetList<int>("warehouseStock");
            for (int i = 0; i + 1 < stock.Count; i += 2)
            {
                int itemType = stock[i];
                int amount = stock[i + 1];
                if (WorldExplorer.IsResourceItemType(itemType) && amount > 0)
                    _warehouseStock[itemType] = Math.Min(999999, amount);
            }
        }

        public static void ClearWarehouse()
        {
            _warehouseStock.Clear();
        }

        public static void WriteWarehouseState(BinaryWriter writer)
        {
            writer.Write((byte)Math.Min(255, _warehouseStock.Count));
            int written = 0;
            foreach (KeyValuePair<int, int> resource in _warehouseStock)
            {
                if (written >= 255)
                    break;
                writer.Write(resource.Key);
                writer.Write(resource.Value);
                written++;
            }
        }

        public static void ReadWarehouseState(BinaryReader reader)
        {
            _warehouseStock.Clear();
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
            {
                int itemType = reader.ReadInt32();
                int amount = reader.ReadInt32();
                if (WorldExplorer.IsResourceItemType(itemType) && amount > 0)
                    _warehouseStock[itemType] = Math.Min(999999, amount);
            }
        }

        private static readonly string[] Names =
        {
            "Ari", "Mika", "Niko", "Lena", "Sora", "Kai", "Eli", "Mira"
        };

        public static bool IsPaused => _isPaused;

        public static void SetPaused(bool paused)
        {
            _isPaused = paused;
        }

        public static void TogglePaused()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            _isPaused = !_isPaused;
        }

        public static int Count
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    NPC npc = Main.npc[i];
                    if (npc.active && npc.ModNPC is WorldExplorer)
                        count++;
                }

                return count;
            }
        }

        public static int TotalCarriedResources
        {
            get
            {
                int total = 0;
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    NPC npc = Main.npc[i];
                    if (npc.active && npc.ModNPC is WorldExplorer explorer)
                        total += explorer.CarriedResourceTotal;
                }

                return total;
            }
        }

        public static int DepositToPlayer(Player player)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || player == null || !player.active)
                return 0;

            int deposited = 0;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active || npc.ModNPC is not WorldExplorer explorer)
                    continue;

                deposited += explorer.TransferStoredResourcesTo(player);
            }

            return deposited;
        }

        public static int Spawn(Player player, int requested)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || player == null || !player.active)
                return 0;

            int available = MaxExplorers - Count;
            int amount = Math.Max(0, Math.Min(requested, available));
            int created = 0;
            int npcType = ModContent.NPCType<WorldExplorer>();

            for (int i = 0; i < amount; i++)
            {
                int side = i % 2 == 0 ? 1 : -1;
                int row = i / 2;
                Vector2 spawnPosition = player.Center + new Vector2(side * (52 + row * 28), -20f);

                int index = NPC.NewNPC(
                    player.GetSource_FromThis(),
                    (int)spawnPosition.X,
                    (int)spawnPosition.Y,
                    npcType
                );

                if (index < 0 || index >= Main.maxNPCs)
                    continue;

                NPC explorer = Main.npc[index];
                explorer.GivenName = Names[Main.rand.Next(Names.Length)];
                explorer.ai[1] = side;
                if (explorer.ModNPC is WorldExplorer worldExplorer)
                    worldExplorer.InitializeHome(player.Center);
                explorer.netUpdate = true;
                created++;
            }

            return created;
        }

        public static int Clear(Player recipient)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return 0;

            // Clearing explorers must not delete the resources they have mined.
            if (recipient != null && recipient.active)
                DepositToPlayer(recipient);

            int removed = 0;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active || npc.ModNPC is not WorldExplorer)
                    continue;

                npc.active = false;
                npc.netUpdate = true;

                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncNPC, number: i);

                removed++;
            }

            return removed;
        }
    }
}
