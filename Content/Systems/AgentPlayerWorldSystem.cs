using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ModLoader;
using OriaAI.Content.Agents;
using OriaAI.Content.NPCs;

namespace OriaAI.Content.Systems
{
    /// <summary>
    /// Keeps each autonomous character registered as a real active Player slot.
    /// The avatar remains in Main.player for the entire world tick, so vanilla
    /// Player, NPC and projectile systems all see the same Player instance.
    /// The hidden WorldExplorer NPC is only the current AI/save/network carrier.
    /// </summary>
    public sealed class AgentPlayerWorldSystem : ModSystem
    {
        private sealed class RegisteredPlayer
        {
            public int Slot = -1;
            public Player Original;
            public int PreviousWhoAmI;
            public AgentPlayerAvatar Avatar;
            public WorldExplorer Explorer;
        }

        private static readonly List<RegisteredPlayer> RegisteredPlayers =
            new List<RegisteredPlayer>();

        public static int ActivePlayerCount
        {
            get
            {
                int count = 0;
                foreach (RegisteredPlayer entry in RegisteredPlayers)
                {
                    if (IsAvatarInSlot(entry))
                        count++;
                }

                return count;
            }
        }

        public static int UnassignedAgentCount
        {
            get
            {
                int count = 0;
                foreach (RegisteredPlayer entry in RegisteredPlayers)
                {
                    if (entry.Slot < 0 || !IsAvatarInSlot(entry))
                        count++;
                }

                return count;
            }
        }

        public override void PreUpdateEntities()
        {
            ReconcileRegisteredPlayers();
        }

        public override void PreUpdatePlayers()
        {
            ReconcileRegisteredPlayers();

            foreach (RegisteredPlayer entry in RegisteredPlayers)
            {
                if (!EnsurePlayerSlot(entry))
                    continue;

                NPC controller = entry.Explorer.NPC;
                entry.Avatar.Synchronize(
                    entry.Explorer.Character,
                    controller,
                    entry.Explorer.IsKnockedOut,
                    entry.Explorer.PlayerPhysicalVelocity,
                    entry.Explorer.PlayerIntentVelocity,
                    entry.Explorer.PlayerJumpRequested);
            }
        }

        public override void PostUpdatePlayers()
        {
            foreach (RegisteredPlayer entry in RegisteredPlayers)
            {
                if (!IsAvatarInSlot(entry))
                    continue;

                entry.Explorer.CapturePlayerAvatarState(entry.Avatar);
                entry.Explorer.CapturePlayerAvatarMovement(entry.Avatar);
            }
        }

        public override void PostUpdateNPCs()
        {
            // An agent may have been removed or knocked out during NPC AI.
            // Release its synthetic Player slot before projectiles are updated.
            ReconcileRegisteredPlayers();
        }

        public override void PostUpdateEverything()
        {
            ReconcileRegisteredPlayers();
        }

        public override void OnWorldUnload()
        {
            ClearRegisteredPlayers();
        }

        public override void ClearWorld()
        {
            ClearRegisteredPlayers();
        }

        public override void Unload()
        {
            ClearRegisteredPlayers();
        }

        private static void ReconcileRegisteredPlayers()
        {
            if (Main.player == null || Main.npc == null)
                return;

            for (int i = RegisteredPlayers.Count - 1; i >= 0; i--)
            {
                RegisteredPlayer entry = RegisteredPlayers[i];
                if (!IsExplorerActive(entry.Explorer) || entry.Explorer.IsKnockedOut)
                {
                    ReleasePlayerSlot(entry);
                    RegisteredPlayers.RemoveAt(i);
                }
            }

            for (int npcIndex = 0; npcIndex < Main.maxNPCs; npcIndex++)
            {
                NPC npc = Main.npc[npcIndex];
                if (npc == null || !npc.active || !(npc.ModNPC is WorldExplorer explorer) ||
                    explorer.IsKnockedOut || FindRegisteredPlayer(explorer) != null)
                    continue;

                RegisteredPlayers.Add(new RegisteredPlayer
                {
                    Avatar = explorer.PlayerAvatar,
                    Explorer = explorer,
                    PreviousWhoAmI = explorer.PlayerAvatar.whoAmI
                });
            }

            foreach (RegisteredPlayer entry in RegisteredPlayers)
                EnsurePlayerSlot(entry);
        }

        private static RegisteredPlayer FindRegisteredPlayer(WorldExplorer explorer)
        {
            foreach (RegisteredPlayer entry in RegisteredPlayers)
            {
                if (ReferenceEquals(entry.Explorer, explorer))
                    return entry;
            }

            return null;
        }

        private static bool IsExplorerActive(WorldExplorer explorer)
        {
            if (explorer == null)
                return false;

            NPC controller = explorer.NPC;
            return controller != null &&
                controller.active &&
                ReferenceEquals(controller.ModNPC, explorer);
        }

        private static bool EnsurePlayerSlot(RegisteredPlayer entry)
        {
            if (entry == null || entry.Avatar == null || Main.player == null)
                return false;

            if (IsAvatarInSlot(entry))
            {
                entry.Avatar.active = true;
                entry.Avatar.whoAmI = entry.Slot;
                return true;
            }

            if (entry.Slot >= 0 && entry.Slot < Main.player.Length)
            {
                Player occupant = Main.player[entry.Slot];
                if (occupant == null || !occupant.active)
                {
                    entry.Original = occupant;
                }
                else
                {
                    // Another system/player claimed the slot. Never overwrite
                    // an active Player; move this agent to a different free slot.
                    entry.Slot = -1;
                    entry.Original = null;
                }
            }

            if (entry.Slot < 0)
            {
                int freeSlot = FindUnusedPlayerSlot();
                if (freeSlot < 0)
                {
                    entry.Avatar.active = false;
                    return false;
                }

                entry.Slot = freeSlot;
                entry.Original = Main.player[freeSlot];
            }

            entry.Avatar.active = true;
            entry.Avatar.whoAmI = entry.Slot;
            Main.player[entry.Slot] = entry.Avatar;
            return true;
        }

        private static int FindUnusedPlayerSlot()
        {
            if (Main.player == null)
                return -1;

            int limit = Math.Min(Main.maxPlayers, Main.player.Length);
            for (int slot = limit - 1; slot >= 0; slot--)
            {
                Player candidate = Main.player[slot];
                if (candidate == null || !candidate.active)
                    return slot;
            }

            return -1;
        }

        private static bool IsAvatarInSlot(RegisteredPlayer entry)
        {
            return entry != null &&
                entry.Avatar != null &&
                entry.Slot >= 0 &&
                Main.player != null &&
                entry.Slot < Main.player.Length &&
                ReferenceEquals(Main.player[entry.Slot], entry.Avatar) &&
                entry.Avatar.active;
        }

        private static void ReleasePlayerSlot(RegisteredPlayer entry)
        {
            if (entry == null)
                return;

            if (entry.Slot >= 0 && Main.player != null &&
                entry.Slot < Main.player.Length &&
                ReferenceEquals(Main.player[entry.Slot], entry.Avatar))
            {
                Main.player[entry.Slot] = entry.Original;
            }

            if (entry.Avatar != null)
            {
                entry.Avatar.active = false;
                entry.Avatar.dead = false;
                entry.Avatar.whoAmI = entry.PreviousWhoAmI;
            }

            entry.Slot = -1;
            entry.Original = null;
        }

        private static void ClearRegisteredPlayers()
        {
            for (int i = RegisteredPlayers.Count - 1; i >= 0; i--)
                ReleasePlayerSlot(RegisteredPlayers[i]);

            RegisteredPlayers.Clear();
        }
    }
}