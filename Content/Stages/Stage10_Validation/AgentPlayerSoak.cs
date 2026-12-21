using System;
using System.IO;
using System.Text;
using OriaAI.Content.Systems;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Agents
{
    // Replays the production Player pre/update/post phases, not the whole server clock.
    // Requires an isolated dedicated-server fixture with a single registered agent.
    internal static class AgentPlayerSoak
    {
        private const int Steps = 1200;
        private const int Interval = 300;

        internal static void Run(AgentPlayerAvatar avatar, Action<bool, string> require)
        {
            if (Main.netMode != NetmodeID.Server ||
                AgentPlayerWorldSystem.Agents.Count != 1 ||
                !ReferenceEquals(AgentPlayerWorldSystem.Agents[0], avatar))
            {
                require(false, "Stage 10 soak requires one isolated test agent");
                return;
            }

            var registry = ModContent.GetInstance<AgentPlayerWorldSystem>();
            string id = avatar.Brain.Character.Id;
            int nativeUpdates = 0, checkpoints = 0;

            for (int step = 1; step <= Steps; step++)
            {
                registry.PreUpdateEntities();
                registry.PreUpdatePlayers();
                if (avatar.whoAmI >= 0 && avatar.whoAmI < Main.maxPlayers &&
                    ReferenceEquals(Main.player[avatar.whoAmI], avatar) && avatar.active)
                {
                    avatar.Update(avatar.whoAmI);
                    nativeUpdates++;
                }
                registry.PostUpdatePlayers();
                if (step % Interval != 0)
                    continue;

                bool registeredOrRecovering = avatar.Brain.IsKnockedOut ||
                    (avatar.whoAmI >= 0 && avatar.whoAmI < Main.maxPlayers &&
                    Object.ReferenceEquals(Main.player[avatar.whoAmI], avatar));
                require(registeredOrRecovering && avatar.Brain.Character.Id == id &&
                    float.IsFinite(avatar.position.X) && float.IsFinite(avatar.position.Y),
                    "Stage 10 registered or recovering finite Player at step " + step);
                RoundTripCheckpoint(avatar, step, require);
                checkpoints++;
            }
            require(nativeUpdates > 0 && checkpoints == Steps / Interval,
                "Stage 10 completed 1200 Player phases and four persistence checkpoints");
        }

        private static void RoundTripCheckpoint(AgentPlayerAvatar avatar, int step,
            Action<bool, string> require)
        {
            string id = avatar.Brain.Character.Id;
            // Decode from actual binary TagIO bytes, not the same TagCompound object.
            using var save = new MemoryStream();
            TagIO.ToStream(avatar.SaveAgentData(), save, false);
            using var savedBytes = new MemoryStream(save.ToArray(), writable: false);
            var restored = new AgentPlayerAvatar();
            restored.LoadAgentData(TagIO.FromStream(savedBytes, false));
            require(restored.Brain.Character.Id == id &&
                restored.Brain.Character.InventoryItemCount == avatar.Brain.Character.InventoryItemCount &&
                restored.Brain.IsKnockedOut == avatar.Brain.IsKnockedOut,
                "Stage 10 durable Player checkpoint at step " + step);

            // Match the exact single-agent write/read sequence of the roster protocol.
            using var packet = new MemoryStream();
            using (var writer = new BinaryWriter(packet, Encoding.UTF8, true))
                avatar.WriteAgentNetState(writer);
            packet.Position = 0;
            using var reader = new BinaryReader(packet, Encoding.UTF8, true);
            string envelopeId = reader.ReadString();
            var replica = new AgentPlayerAvatar();
            replica.ReadAgentNetState(reader);
            require(envelopeId == id && replica.Brain.Character.Id == id &&
                replica.Brain.Character.InventoryItemCount == avatar.Brain.Character.InventoryItemCount &&
                replica.position == avatar.position && packet.Position == packet.Length,
                "Stage 10 complete Player network checkpoint at step " + step);
        }
    }
}
