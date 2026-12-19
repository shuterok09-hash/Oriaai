using System.IO;
using OriaAI.Content.Systems;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI
{
    /// <summary>
    /// Main mod entry point and client/server bridge used by the manager UI.
    /// No external AI service, account, or API key is required.
    /// </summary>
    public sealed class OriaAI : Mod
    {
        private const byte SpawnAgentsPacket = 1;
        private const byte ClearAgentsPacket = 2;
        private const byte TogglePausePacket = 3;
        private const byte PauseStatePacket = 4;
        private const byte RequestPauseStatePacket = 5;
        private const byte DepositResourcesPacket = 6;
        private const byte WithdrawWarehousePacket = 7;
        private const byte WarehouseStatePacket = 8;
        private const byte RequestWarehouseStatePacket = 9;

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

        public static void RequestDeposit(Player player)
        {
            if (player == null || !player.active)
                return;

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<OriaAI>().GetPacket();
                packet.Write(DepositResourcesPacket);
                packet.Send();
                return;
            }

            WorldExplorerManager.DepositToPlayer(player);
        }

        public static void RequestWithdrawWarehouse(Player player)
        {
            if (player == null || !player.active)
                return;

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<OriaAI>().GetPacket();
                packet.Write(WithdrawWarehousePacket);
                packet.Send();
                return;
            }

            WorldExplorerManager.WithdrawWarehouseToPlayer(player);
        }

        public static void RequestWarehouseState()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
                return;

            ModPacket packet = ModContent.GetInstance<OriaAI>().GetPacket();
            packet.Write(RequestWarehouseStatePacket);
            packet.Send();
        }

        public static void NotifyWarehouseChanged()
        {
            if (Main.netMode != NetmodeID.Server)
                return;

            ModPacket packet = ModContent.GetInstance<OriaAI>().GetPacket();
            packet.Write(WarehouseStatePacket);
            WorldExplorerManager.WriteWarehouseState(packet);
            packet.Send();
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

        private void BroadcastPauseState()
        {
            SendPauseState();
        }

        public override void HandlePacket(BinaryReader reader, int whoAmI)
        {
            byte message = reader.ReadByte();

            // Clients only accept authoritative pause state updates from the server.
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (message == PauseStatePacket)
                    WorldExplorerManager.SetPaused(reader.ReadBoolean());
                else if (message == WarehouseStatePacket)
                    WorldExplorerManager.ReadWarehouseState(reader);

                return;
            }

            if (Main.netMode != NetmodeID.Server)
                return;

            if (whoAmI < 0 || whoAmI >= Main.maxPlayers || !Main.player[whoAmI].active)
                return;

            switch (message)
            {
                case SpawnAgentsPacket:
                    int count = reader.ReadByte();
                    WorldExplorerManager.Spawn(Main.player[whoAmI], count);
                    break;

                case ClearAgentsPacket:
                    WorldExplorerManager.Clear(Main.player[whoAmI]);
                    break;

                case TogglePausePacket:
                    WorldExplorerManager.TogglePaused();
                    BroadcastPauseState();
                    break;

                case RequestPauseStatePacket:
                    SendPauseState(whoAmI);
                    break;

                case DepositResourcesPacket:
                    WorldExplorerManager.DepositToPlayer(Main.player[whoAmI]);
                    break;

                case WithdrawWarehousePacket:
                    WorldExplorerManager.WithdrawWarehouseToPlayer(Main.player[whoAmI]);
                    break;

                case RequestWarehouseStatePacket:
                    ModPacket warehousePacket = GetPacket();
                    warehousePacket.Write(WarehouseStatePacket);
                    WorldExplorerManager.WriteWarehouseState(warehousePacket);
                    warehousePacket.Send(whoAmI);
                    break;
            }
        }
    }
}
