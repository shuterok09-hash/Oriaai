using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using OriaAI.Content.Agents;
using OriaAI.Content.NPCs;

namespace OriaAI.Content.Systems
{
    /// <summary>
    /// Temporarily exposes each agent's Player-derived avatar to vanilla NPC
    /// and projectile updates. Original human Player slots are restored after
    /// each phase and are never permanently replaced.
    /// </summary>
    public sealed class AgentPlayerWorldSystem : ModSystem
    {
        private sealed class MaskedPlayer
        {
            public int Slot;
            public Player Original;
            public int PreviousWhoAmI;
            public AgentPlayerAvatar Avatar;
            public WorldExplorer Explorer;
        }

        private static readonly List<MaskedPlayer> PlayerPlayers = new List<MaskedPlayer>();
        private static readonly List<MaskedPlayer> NpcPlayers = new List<MaskedPlayer>();
        private static readonly List<MaskedPlayer> ProjectilePlayers = new List<MaskedPlayer>();

        public override void PreUpdateEntities()
        {
            RestorePlayers(PlayerPlayers);
            RestorePlayers(NpcPlayers);
            RestorePlayers(ProjectilePlayers);
        }

        public override void PreUpdatePlayers()
        {
            // Terraria automatically invokes Player.Update for each active entry
            // in Main.player. Insert the avatar only for that normal update phase.
            MaskActiveAgents(PlayerPlayers, runPlayerUpdate: true);
        }

        public override void PostUpdatePlayers()
        {
            try
            {
                CaptureAgentPlayerState(PlayerPlayers);
                if (Main.netMode != NetmodeID.MultiplayerClient)
                {
                    foreach (MaskedPlayer entry in PlayerPlayers)
                        entry.Explorer?.CapturePlayerAvatarMovement(entry.Avatar);
                }
                else
                {
                    foreach (MaskedPlayer entry in PlayerPlayers)
                        entry.Explorer?.CapturePlayerAvatarMovement(entry.Avatar);
                }
            }
            finally
            {
                RestorePlayers(PlayerPlayers);
            }
        }

        public override void PreUpdateNPCs()
        {
            MaskActiveAgents(NpcPlayers);
        }

        public override void PostUpdateNPCs()
        {
            try
            {
                CaptureAgentPlayerState(NpcPlayers);
            }
            finally
            {
                RestorePlayers(NpcPlayers);
            }
        }

        public override void PreUpdateProjectiles()
        {
            MaskActiveAgents(ProjectilePlayers);
        }

        public override void PostUpdateProjectiles()
        {
            try
            {
                CaptureAgentPlayerState(ProjectilePlayers);
            }
            finally
            {
                RestorePlayers(ProjectilePlayers);
            }
        }

        public override void PostUpdateEverything()
        {
            RestorePlayers(PlayerPlayers);
            RestorePlayers(NpcPlayers);
            RestorePlayers(ProjectilePlayers);
        }

        public override void OnWorldUnload()
        {
            RestorePlayers(PlayerPlayers);
            RestorePlayers(NpcPlayers);
            RestorePlayers(ProjectilePlayers);
        }

        public override void Unload()
        {
            RestorePlayers(PlayerPlayers);
            RestorePlayers(NpcPlayers);
            RestorePlayers(ProjectilePlayers);
        }

        private static void MaskActiveAgents(List<MaskedPlayer> destination, bool runPlayerUpdate = false)
        {
            RestorePlayers(destination);
            if (Main.player == null || Main.npc == null)
                return;

            var reserved = new HashSet<int>();
            for (int npcIndex = 0; npcIndex < Main.maxNPCs; npcIndex++)
            {
                NPC npc = Main.npc[npcIndex];
                if (npc == null || !npc.active || !(npc.ModNPC is WorldExplorer explorer))
                    continue;

                AgentPlayerAvatar avatar = explorer.PlayerAvatar;
                if (avatar == null || explorer.IsKnockedOut)
                    continue;

                int slot = FindUnusedPlayerSlot(reserved);
                if (slot < 0)
                    break;

                Player original = Main.player[slot];
                int previousWhoAmI = avatar.whoAmI;

                avatar.Synchronize(
                    explorer.Character,
                    npc,
                    explorer.IsKnockedOut,
                    explorer.PlayerPhysicalVelocity,
                    runPlayerUpdate ? explorer.PlayerIntentVelocity : (Vector2?)null,
                    runPlayerUpdate && explorer.PlayerJumpRequested);
                avatar.whoAmI = slot;
                Main.player[slot] = avatar;
                reserved.Add(slot);

                destination.Add(new MaskedPlayer
                {
                    Slot = slot,
                    Original = original,
                    PreviousWhoAmI = previousWhoAmI,
                    Avatar = avatar,
                    Explorer = explorer
                });
            }
        }

        private static int FindUnusedPlayerSlot(HashSet<int> reserved)
        {
            int limit = Main.player == null ? 0 : Math.Min(Main.maxPlayers, Main.player.Length);
            for (int slot = limit - 1; slot >= 0; slot--)
            {
                if (reserved.Contains(slot))
                    continue;

                Player candidate = Main.player[slot];
                if (candidate == null || !candidate.active)
                    return slot;
            }

            return -1;
        }

        private static void CaptureAgentPlayerState(List<MaskedPlayer> source)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            foreach (MaskedPlayer entry in source)
            {
                if (entry.Explorer != null && entry.Avatar != null)
                    entry.Explorer.CapturePlayerAvatarState(entry.Avatar);
            }
        }

        private static void RestorePlayers(List<MaskedPlayer> source)
        {
            for (int i = source.Count - 1; i >= 0; i--)
            {
                MaskedPlayer entry = source[i];
                if (entry.Slot >= 0 && entry.Slot < Main.player.Length &&
                    ReferenceEquals(Main.player[entry.Slot], entry.Avatar))
                    Main.player[entry.Slot] = entry.Original;

                if (entry.Avatar != null)
                    entry.Avatar.whoAmI = entry.PreviousWhoAmI;
            }

            source.Clear();
        }

        public static bool DrawPlayerAvatar(AgentPlayerAvatar avatar)
        {
            if (avatar == null || Main.dedServ || Main.PlayerRenderer == null ||
                Main.player == null)
                return false;

            int slot = FindUnusedPlayerSlot(new HashSet<int>());
            if (slot < 0)
                return false;

            Player original = Main.player[slot];
            int previousWhoAmI = avatar.whoAmI;
            avatar.whoAmI = slot;
            Main.player[slot] = avatar;

            try
            {
                PlayerLoader.UpdateVisibleAccessories(avatar);
                PlayerLoader.UpdateVisibleVanityAccessories(avatar);
                Main.PlayerRenderer.DrawPlayer(
                    Main.Camera,
                    avatar,
                    avatar.position,
                    avatar.fullRotation,
                    avatar.fullRotationOrigin);
                return true;
            }
            finally
            {
                if (ReferenceEquals(Main.player[slot], avatar))
                    Main.player[slot] = original;
                avatar.whoAmI = previousWhoAmI;
            }
        }
    }
}