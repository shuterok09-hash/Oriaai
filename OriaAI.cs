using System.IO;
using OriaAI.Content.Systems;
using OriaAI.Content.Stages;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI
{
    /// <summary>
    /// Entry point and server-authoritative bridge for agent creation and pause control.
    /// </summary>
    public sealed class OriaAI : Mod
    {
        private const byte SpawnAgentsPacket = 1;
        private const byte ClearAgentsPacket = 2;
        private const byte TogglePausePacket = 3;
        private const byte PauseStatePacket = 4;
        private const byte RequestPauseStatePacket = 5;
        public const byte AgentSnapshotPacket = 6;

        public static ModKeybind OpenManagerKeybind { get; private set; }

        public override void Load()
        {
            AgentStageCatalog.ValidateArchitecture();
            OpenManagerKeybind = KeybindLoader.RegisterKeybind(this, "OpenManager", "O");
        }

        public override void Unload()
        {
            OpenManagerKeybind = null;
        }

        public static void RequestSpawn(Player player, int count)
        {
            if (player == null || !player.active)
                return;

            count = System.Math.Max(1, System.Math.Min(count, AgentPlayerManager.MaxAgents));
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<OriaAI>().GetPacket();
                packet.Write(SpawnAgentsPacket);
                packet.Write((byte)count);
                packet.Send();
                return;
            }

            AgentPlayerManager.Spawn(player, count);
        }

        public static void RequestClear(Player player)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<OriaAI>().GetPacket();
                packet.Write(ClearAgentsPacket);
                packet.Send();
                return;
            }

            AgentPlayerManager.Clear(player);
        }

        public static void RequestTogglePause()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<OriaAI>().GetPacket();
                packet.Write(TogglePausePacket);
                packet.Send();
                return;
            }

            AgentPlayerManager.TogglePaused();
        }

        public static void RequestPauseState()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
                return;

            ModPacket packet = ModContent.GetInstance<OriaAI>().GetPacket();
            packet.Write(RequestPauseStatePacket);
            packet.Send();
        }

        private void SendPauseState(int toClient = -1)
        {
            ModPacket packet = GetPacket();
            packet.Write(PauseStatePacket);
            packet.Write(AgentPlayerManager.IsPaused);
            packet.Send(toClient);
        }

        public override void HandlePacket(BinaryReader reader, int whoAmI)
        {
            if (reader.BaseStream.Position >= reader.BaseStream.Length) return;
            byte message = reader.ReadByte();

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (message == PauseStatePacket)
                    AgentPlayerManager.SetPaused(reader.ReadBoolean());
                else if (message == AgentSnapshotPacket)
                    AgentPlayerWorldSystem.ReceiveAgentSnapshot(reader);
                return;
            }

            if (Main.netMode != NetmodeID.Server ||
                !AgentMultiplayerPolicy.IsHuman(whoAmI))
                return;

            if (message < SpawnAgentsPacket || message > RequestPauseStatePacket || message == PauseStatePacket) return;
            if (message == SpawnAgentsPacket && reader.BaseStream.Position >= reader.BaseStream.Length) return;
            if (!AgentMultiplayerPolicy.Accept(whoAmI, message == RequestPauseStatePacket)) return;

            switch (message)
            {
                case SpawnAgentsPacket:
                    AgentPlayerManager.Spawn(Main.player[whoAmI], reader.ReadByte());
                    break;
                case ClearAgentsPacket:
                    AgentPlayerManager.Clear(Main.player[whoAmI]);
                    break;
                case TogglePausePacket:
                    AgentPlayerManager.TogglePaused();
                    SendPauseState();
                    break;
                case RequestPauseStatePacket:
                    SendPauseState(whoAmI);
                    AgentPlayerWorldSystem.SendAgentSnapshot(whoAmI);
                    break;
            }
        }
    }
}