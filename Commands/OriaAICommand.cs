using System;
using Microsoft.Xna.Framework;
using OriaAI.Content.NPCs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI.Commands
{
    /// <summary>
    /// In-game controls for the first OriaAI prototype.
    /// Usage: /oriaai spawn [count], /oriaai list, /oriaai clear
    /// </summary>
    public sealed class OriaAICommand : ModCommand
    {
        private const int MaxExplorers = 8;
        private static readonly string[] ExplorerNames =
        {
            "Ari", "Mira", "Kiro", "Nika", "Sora", "Theo", "Rin", "Noah"
        };

        public override string Command => "oriaai";
        public override CommandType Type => CommandType.World;
        public override string Description => "Manage autonomous OriaAI world explorers.";
        public override string Usage => "/oriaai spawn [count] | list | clear";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            if (args.Length == 0)
            {
                ReplyHelp(caller);
                return;
            }

            switch (args[0])
            {
                case "spawn":
                    SpawnExplorers(caller, args);
                    break;

                case "list":
                case "status":
                    ListExplorers(caller);
                    break;

                case "clear":
                    ClearExplorers(caller);
                    break;

                case "help":
                    ReplyHelp(caller);
                    break;

                default:
                    caller.Reply("Unknown action. Use /oriaai help.");
                    break;
            }
        }

        private static void SpawnExplorers(CommandCaller caller, string[] args)
        {
            Player player = caller.Player;
            if (player == null || !player.active)
            {
                caller.Reply("Spawn explorers from an in-game player chat.");
                return;
            }

            int requested = 1;
            if (args.Length >= 2 && !int.TryParse(args[1], out requested))
            {
                caller.Reply("Usage: /oriaai spawn [count]");
                return;
            }

            requested = Math.Max(1, Math.Min(requested, MaxExplorers));
            int current = CountExplorers();
            int amount = Math.Min(requested, MaxExplorers - current);

            if (amount <= 0)
            {
                caller.Reply($"The world already has the maximum of {MaxExplorers} explorers.");
                return;
            }

            int npcType = ModContent.NPCType<WorldExplorer>();
            int created = 0;

            for (int i = 0; i < amount; i++)
            {
                int side = i % 2 == 0 ? 1 : -1;
                int offset = 56 + (i / 2) * 34;
                Vector2 spawnPosition = player.Center + new Vector2(side * offset, -20f);

                int index = NPC.NewNPC(
                    player.GetSource_FromThis(),
                    (int)spawnPosition.X,
                    (int)spawnPosition.Y,
                    npcType
                );

                if (index < 0 || index >= Main.maxNPCs)
                    continue;

                NPC explorer = Main.npc[index];
                explorer.ai[1] = side;
                explorer.GivenName = ExplorerNames[Main.rand.Next(ExplorerNames.Length)];
                explorer.netUpdate = true;
                created++;
            }

            caller.Reply($"Created {created} explorer(s). Use /oriaai list to see the count.");
        }

        private static void ListExplorers(CommandCaller caller)
        {
            int found = 0;

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active || npc.ModNPC is not WorldExplorer)
                    continue;

                found++;
                int tileX = (int)(npc.Center.X / 16f);
                int tileY = (int)(npc.Center.Y / 16f);
                int steps = (int)npc.ai[2];
                caller.Reply($"{npc.FullName}: tile {tileX}, {tileY}; route changes: {steps}.");
            }

            caller.Reply($"Total: {found} / {MaxExplorers} explorers.");
        }

        private static void ClearExplorers(CommandCaller caller)
        {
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

            caller.Reply($"Removed {removed} OriaAI explorer(s).");
        }

        private static int CountExplorers()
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

        private static void ReplyHelp(CommandCaller caller)
        {
            caller.Reply("OriaAI commands:");
            caller.Reply("/oriaai spawn [count] - create 1 to 8 explorers.");
            caller.Reply("/oriaai list - show explorer positions and travel activity.");
            caller.Reply("/oriaai clear - remove all OriaAI explorers.");
        }
    }
}
