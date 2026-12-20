using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using OriaAI.Content.Agents;

namespace OriaAI.Content.Systems
{
    /// <summary>
    /// Owns autonomous Terraria Player instances directly. Agents are stored as
    /// Player objects in Main.player and are not represented by ModNPC entities.
    /// This system owns creation, persistence, recovery, slot registration and
    /// server-to-client snapshots for the complete agent roster.
    /// </summary>
    public sealed class AgentPlayerWorldSystem : ModSystem
    {
        private const string AgentsTag = "oriaAIAgentPlayers";
        private static readonly List<AgentPlayerAvatar> AgentsInternal = new List<AgentPlayerAvatar>();
        private static readonly Dictionary<AgentPlayerAvatar, int> PlayerSlots = new Dictionary<AgentPlayerAvatar, int>();
        private static readonly Dictionary<AgentPlayerAvatar, Player> OriginalSlots = new Dictionary<AgentPlayerAvatar, Player>();
        private static readonly Dictionary<AgentPlayerAvatar, int> PreviousWhoAmI = new Dictionary<AgentPlayerAvatar, int>();
        private int _snapshotTimer;

        public static IReadOnlyList<AgentPlayerAvatar> Agents => AgentsInternal;
        public static int AgentCount => AgentsInternal.Count;

        public static int ActivePlayerCount
        {
            get
            {
                int count = 0;
                foreach (AgentPlayerAvatar avatar in AgentsInternal)
                    if (IsAvatarRegistered(avatar))
                        count++;
                return count;
            }
        }

        public static int UnassignedAgentCount
        {
            get
            {
                int count = 0;
                foreach (AgentPlayerAvatar avatar in AgentsInternal)
                    if (!avatar.Brain.IsKnockedOut && !IsAvatarRegistered(avatar))
                        count++;
                return count;
            }
        }

        public static bool RegisterAgent(AgentPlayerAvatar avatar)
        {
            if (avatar == null || FindAgent(avatar.Brain.Character.Id) != null)
                return false;

            AgentsInternal.Add(avatar);
            EnsurePlayerSlot(avatar);
            return true;
        }

        public static int RemoveAllAgents()
        {
            int removed = AgentsInternal.Count;
            for (int i = AgentsInternal.Count - 1; i >= 0; i--)
                ReleasePlayerSlot(AgentsInternal[i]);

            AgentsInternal.Clear();
            return removed;
        }

        public static bool RemoveAgent(AgentPlayerAvatar avatar)
        {
            if (avatar == null || !AgentsInternal.Remove(avatar))
                return false;

            ReleasePlayerSlot(avatar);
            return true;
        }

        public override void PreUpdateEntities()
        {
            if (Main.player == null)
                return;

            foreach (AgentPlayerAvatar avatar in AgentsInternal)
            {
                if (avatar.Brain.IsKnockedOut)
                {
                    ReleasePlayerSlot(avatar);
                    if (Main.netMode != NetmodeID.MultiplayerClient)
                        avatar.Brain.TickRecovery();
                }

                if (!avatar.Brain.IsKnockedOut)
                    EnsurePlayerSlot(avatar);
            }
        }

        public override void PreUpdatePlayers()
        {
            foreach (AgentPlayerAvatar avatar in AgentsInternal)
            {
                if (avatar.Brain.IsKnockedOut || !EnsurePlayerSlot(avatar))
                    continue;

                avatar.Brain.UpdateAI();
            }
        }

        public override void PostUpdatePlayers()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                foreach (AgentPlayerAvatar avatar in AgentsInternal)
                {
                    if (IsAvatarRegistered(avatar))
                        avatar.Brain.PostPlayerUpdate();
                }
            }

            ReconcilePlayerSlots();
        }

        public override void PostUpdateEverything()
        {
            ReconcilePlayerSlots();
            if (Main.netMode != NetmodeID.Server)
                return;

            _snapshotTimer++;
            if (_snapshotTimer < 10)
                return;

            _snapshotTimer = 0;
            bool changed = false;
            foreach (AgentPlayerAvatar avatar in AgentsInternal)
                if (avatar.Brain.ConsumeDirtyState())
                    changed = true;

            if (changed)
                SendAgentSnapshot();
        }

        public override void SaveWorldData(TagCompound tag)
        {
            var savedAgents = new List<TagCompound>(AgentsInternal.Count);
            foreach (AgentPlayerAvatar avatar in AgentsInternal)
                savedAgents.Add(avatar.SaveAgentData());

            tag[AgentsTag] = savedAgents;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            RemoveAllAgents();
            if (!tag.ContainsKey(AgentsTag))
                return;

            IList<TagCompound> savedAgents = tag.GetList<TagCompound>(AgentsTag);
            foreach (TagCompound saved in savedAgents)
            {
                var avatar = new AgentPlayerAvatar();
                avatar.LoadAgentData(saved);
                if (!string.IsNullOrWhiteSpace(avatar.Brain.Character.Id))
                    RegisterAgent(avatar);
            }
        }

        public override void NetSend(BinaryWriter writer)
        {
            WriteAgentRoster(writer);
        }

        public override void NetReceive(BinaryReader reader)
        {
            ReadAgentRoster(reader);
        }

        public override void ClearWorld()
        {
            ResetRegistry();
        }

        public override void OnWorldUnload()
        {
            ResetRegistry();
        }

        public override void Unload()
        {
            ResetRegistry();
        }

        private static AgentPlayerAvatar FindAgent(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return null;

            foreach (AgentPlayerAvatar avatar in AgentsInternal)
                if (string.Equals(avatar.Brain.Character.Id, id, StringComparison.Ordinal))
                    return avatar;
            return null;
        }

        private static bool EnsurePlayerSlot(AgentPlayerAvatar avatar)
        {
            if (avatar == null || avatar.Brain.IsKnockedOut || Main.player == null)
                return false;

            if (IsAvatarRegistered(avatar))
            {
                avatar.active = true;
                return true;
            }

            if (PlayerSlots.TryGetValue(avatar, out int oldSlot) &&
                oldSlot >= 0 && oldSlot < Main.player.Length)
            {
                Player occupant = Main.player[oldSlot];
                if (occupant == null || !occupant.active)
                {
                    Main.player[oldSlot] = avatar;
                    avatar.whoAmI = oldSlot;
                    avatar.active = true;
                    return true;
                }

                PlayerSlots.Remove(avatar);
                OriginalSlots.Remove(avatar);
            }

            int freeSlot = FindUnusedPlayerSlot();
            if (freeSlot < 0)
            {
                avatar.active = false;
                return false;
            }

            PlayerSlots[avatar] = freeSlot;
            OriginalSlots[avatar] = Main.player[freeSlot];
            PreviousWhoAmI.TryAdd(avatar, avatar.whoAmI);
            Main.player[freeSlot] = avatar;
            avatar.whoAmI = freeSlot;
            avatar.active = true;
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
                if (candidate != null && !candidate.active)
                    return slot;
            }

            return -1;
        }

        private static bool IsAvatarRegistered(AgentPlayerAvatar avatar)
        {
            return avatar != null &&
                PlayerSlots.TryGetValue(avatar, out int slot) &&
                Main.player != null &&
                slot >= 0 && slot < Main.player.Length &&
                ReferenceEquals(Main.player[slot], avatar) &&
                avatar.active;
        }

        private static void ReleasePlayerSlot(AgentPlayerAvatar avatar)
        {
            if (avatar == null)
                return;

            if (PlayerSlots.TryGetValue(avatar, out int slot))
            {
                if (Main.player != null && slot >= 0 && slot < Main.player.Length &&
                    ReferenceEquals(Main.player[slot], avatar))
                {
                    Main.player[slot] = OriginalSlots.TryGetValue(avatar, out Player original) && original != null
                        ? original
                        : new Player();
                }
                PlayerSlots.Remove(avatar);
            }

            OriginalSlots.Remove(avatar);
            avatar.active = false;
            avatar.dead = false;
            if (PreviousWhoAmI.TryGetValue(avatar, out int previous))
                avatar.whoAmI = previous;
        }

        private static void ReconcilePlayerSlots()
        {
            foreach (AgentPlayerAvatar avatar in AgentsInternal)
            {
                if (avatar.Brain.IsKnockedOut)
                    ReleasePlayerSlot(avatar);
                else
                    EnsurePlayerSlot(avatar);
            }
        }

        private static void ResetRegistry()
        {
            RemoveAllAgents();
            PreviousWhoAmI.Clear();
        }

        private void SendAgentSnapshot()
        {
            ModPacket packet = ModContent.GetInstance<global::OriaAI.OriaAI>().GetPacket();
            packet.Write(global::OriaAI.OriaAI.AgentSnapshotPacket);
            WriteAgentRoster(packet);
            packet.Send();
        }

        public static void ReceiveAgentSnapshot(BinaryReader reader)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
                return;

            ReadAgentRoster(reader);
        }

        private static void WriteAgentRoster(BinaryWriter writer)
        {
            writer.Write((byte)Math.Min(byte.MaxValue, AgentsInternal.Count));
            foreach (AgentPlayerAvatar avatar in AgentsInternal)
                avatar.WriteAgentNetState(writer);
        }

        private static void ReadAgentRoster(BinaryReader reader)
        {
            int count = reader.ReadByte();
            var receivedIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < count; i++)
            {
                string id = reader.ReadString();
                if (string.IsNullOrWhiteSpace(id))
                    id = Guid.NewGuid().ToString("N");

                AgentPlayerAvatar avatar = FindAgent(id);
                if (avatar == null)
                {
                    avatar = new AgentPlayerAvatar();
                    AgentsInternal.Add(avatar);
                }

                avatar.ReadAgentNetState(reader);
                receivedIds.Add(avatar.Brain.Character.Id);
                if (avatar.Brain.IsKnockedOut)
                    ReleasePlayerSlot(avatar);
                else
                    EnsurePlayerSlot(avatar);
            }

            for (int i = AgentsInternal.Count - 1; i >= 0; i--)
            {
                AgentPlayerAvatar avatar = AgentsInternal[i];
                if (receivedIds.Contains(avatar.Brain.Character.Id))
                    continue;

                ReleasePlayerSlot(avatar);
                AgentsInternal.RemoveAt(i);
            }
        }
    }
}