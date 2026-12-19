using System;
using Microsoft.Xna.Framework;
using OriaAI.Content.Agents;
using Terraria;
using Terraria.ID;

namespace OriaAI.Content.Systems
{
    /// <summary>
    /// Server-authoritative lifecycle for standalone Player agents.
    /// </summary>
    public static class AgentPlayerManager
    {
        public const int MaxAgents = 8;
        private static bool _isPaused;

        private static readonly string[] Names =
        {
            "Ari", "Mika", "Niko", "Lena", "Sora", "Kai", "Eli", "Mira"
        };

        public static bool IsPaused => _isPaused;
        public static void SetPaused(bool paused) => _isPaused = paused;

        public static void TogglePaused()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
                _isPaused = !_isPaused;
        }

        public static int Count => AgentPlayerWorldSystem.AgentCount;

        public static int Spawn(Player requester, int requested)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || requester == null || !requester.active)
                return 0;

            int amount = Math.Max(0, Math.Min(requested, MaxAgents - Count));
            int created = 0;
            for (int i = 0; i < amount; i++)
            {
                int side = i % 2 == 0 ? 1 : -1;
                int row = i / 2;
                Vector2 spawnPosition = requester.Center + new Vector2(side * (52 + row * 28), -20f);
                spawnPosition.X = Math.Max(16f, Math.Min(Main.maxTilesX * 16f - 32f, spawnPosition.X));
                spawnPosition.Y = Math.Max(16f, Math.Min(Main.maxTilesY * 16f - 64f, spawnPosition.Y));

                var avatar = new AgentPlayerAvatar();
                avatar.InitializeCharacter(Names[Main.rand.Next(Names.Length)], spawnPosition, side);
                if (AgentPlayerWorldSystem.RegisterAgent(avatar))
                    created++;
            }

            if (created > 0 && Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
            return created;
        }

        public static int Clear(Player requester)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return 0;

            int removed = AgentPlayerWorldSystem.RemoveAllAgents();
            if (removed > 0 && Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
            return removed;
        }
    }
}