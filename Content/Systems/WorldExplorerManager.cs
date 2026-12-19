using System;
using Microsoft.Xna.Framework;
using OriaAI.Content.NPCs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI.Content.Systems
{
    /// <summary>
    /// Server-authoritative lifecycle operations for the autonomous explorers.
    /// </summary>
    public static class WorldExplorerManager
    {
        public const int MaxExplorers = 8;
        private static bool _isPaused;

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
