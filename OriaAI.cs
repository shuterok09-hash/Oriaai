using System.IO;
using OriaAI.Content.Systems;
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

        public static ModKeybind OpenManagerKeybind { get; private set; }

        public override void Load()
        {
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

            count = System.Math.Max(1, System.Math.Min(count, WorldExplorerManager.MaxExplorers));
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<OriaAI>().GetPacket();
                packet.Write(SpawnAgentsPacket);
                packet.Write((byte)count);
                packet.Send();
                return;
            }

            WorldExplorerManager.Spawn(player, count);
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

            WorldExplorerManager.Clear(player);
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

            WorldExplorerManager.TogglePaused();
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
            packet.Write(WorldExplorerManager.IsPaused);
            packet.Send(toClient);
        }

        public override void HandlePacket(BinaryReader reader, int whoAmI)
        {
            byte message = reader.ReadByte();

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (message == PauseStatePacket)
                    WorldExplorerManager.SetPaused(reader.ReadBoolean());
                return;
            }

            if (Main.netMode != NetmodeID.Server ||
                whoAmI < 0 || whoAmI >= Main.maxPlayers || !Main.player[whoAmI].active)
                return;

            switch (message)
            {
                case SpawnAgentsPacket:
                    WorldExplorerManager.Spawn(Main.player[whoAmI], reader.ReadByte());
                    break;
                case ClearAgentsPacket:
                    WorldExplorerManager.Clear(Main.player[whoAmI]);
                    break;
                case TogglePausePacket:
                    WorldExplorerManager.TogglePaused();
                    SendPauseState();
                    break;
                case RequestPauseStatePacket:
                    SendPauseState(whoAmI);
                    break;
            }
        }
    }
}