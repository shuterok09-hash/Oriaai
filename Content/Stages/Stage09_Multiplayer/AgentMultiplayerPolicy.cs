using OriaAI.Content.Agents;
using Terraria;
using Terraria.ID;

namespace OriaAI.Content.Systems
{
    internal static class AgentMultiplayerPolicy
    {
        private static readonly ulong[] NextAction = new ulong[Main.maxPlayers];
        private static readonly ulong[] NextQuery = new ulong[Main.maxPlayers];
        internal static bool SharedControl { get; set; }
        internal static bool IsHuman(int slot) => slot >= 0 && slot < Main.maxPlayers &&
            Main.player[slot] is Player player && player.active && !(player is AgentPlayerAvatar);
        internal static bool HasAuthority(bool host, bool shared) => host || shared;
        internal static bool CanManage(int slot) => IsHuman(slot) &&
            HasAuthority(NetMessage.DoesPlayerSlotCountAsAHost(slot), SharedControl);

        // Querying the manager cannot cool down an unrelated mutation. Only a
        // live human sender is accepted, never a Player-shaped agent or sentinel.
        internal static bool Accept(int slot, bool query)
        {
            if (!IsHuman(slot) || (!query && !CanManage(slot))) return false;
            ulong[] limits = query ? NextQuery : NextAction;
            ulong now = Main.GameUpdateCount;
            if (limits[slot] > now) return false;
            limits[slot] = now + (query ? 60u : 20u);
            return true;
        }

        internal static bool IsReservedSlot(int slot)
        {
            if (slot < 0 || slot >= Main.maxPlayers || slot == Main.myPlayer) return true;
            if (Main.netMode != NetmodeID.Server) return false;
            // Keep the entire configured human join range free. On a server
            // configured for 255 humans the roster persists and waits for room
            // rather than racing the transport for a human slot.
            if (slot < Main.maxNetPlayers) return true;
            var remote = Netplay.Clients?[slot];
            return remote != null && (remote.IsActive || remote.State > 0);
        }

        internal static void Reset()
        {
            SharedControl = false;
            System.Array.Clear(NextQuery, 0, NextQuery.Length);
            System.Array.Clear(NextAction, 0, NextAction.Length);
        }
    }
}
