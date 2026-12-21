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
        private static readonly Dictionary<AgentPlayerAvatar, int> ServerSlots = new Dictionary<AgentPlayerAvatar, int>();
        private static readonly AgentSnapshotFrames.Receiver SnapshotReader = new AgentSnapshotFrames.Receiver();
        private static bool _rosterChanged;
        private static uint _revision;
        private int _snapshotTimer;
        private int _heartbeatTimer;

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
            if (avatar == null || AgentsInternal.Count >= AgentPlayerManager.MaxAgents || FindAgent(avatar.Brain.Character.Id) != null)
                return false;

            AgentsInternal.Add(avatar);
            _rosterChanged = true;
            EnsurePlayerSlot(avatar);
            return true;
        }

        public static int RemoveAllAgents()
        {
            int removed = AgentsInternal.Count;
            for (int i = AgentsInternal.Count - 1; i >= 0; i--)
                ReleasePlayerSlot(AgentsInternal[i]);

            AgentsInternal.Clear();
            ServerSlots.Clear();
            _rosterChanged |= removed > 0;
            return removed;
        }

        public static bool RemoveAgent(AgentPlayerAvatar avatar)
        {
            if (avatar == null || !AgentsInternal.Remove(avatar))
                return false;

            ReleasePlayerSlot(avatar);
            ServerSlots.Remove(avatar);
            _rosterChanged = true;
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
            _heartbeatTimer++;
            if (_snapshotTimer < 20)
                return;

            _snapshotTimer = 0;
            bool changed = _rosterChanged || _heartbeatTimer >= 300;
            foreach (AgentPlayerAvatar avatar in AgentsInternal)
                if (avatar.Brain.ConsumeDirtyState())
                    changed = true;

            if (changed)
            {
                _rosterChanged = false;
                _heartbeatTimer = 0;
                SendAgentSnapshot();
            }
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
            // WorldData is sent during the join handshake and must remain small:
            // request the framed roster after OnEnterWorld (plus periodic heartbeat).
            writer.Write(AgentPlayerManager.IsPaused);
            writer.Write(AgentMultiplayerPolicy.SharedControl);
        }

        public override void NetReceive(BinaryReader reader)
        {
            AgentPlayerManager.SetPaused(reader.ReadBoolean());
            AgentMultiplayerPolicy.SharedControl = reader.ReadBoolean();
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

        internal static bool EnsurePlayerSlot(AgentPlayerAvatar avatar)
        {
            if (avatar == null || avatar.Brain.IsKnockedOut || Main.player == null)
                return false;

            bool replica = Main.netMode == NetmodeID.MultiplayerClient;
            int assigned = replica && ServerSlots.TryGetValue(avatar, out int preferred) ? preferred : -1;
            if (PlayerSlots.TryGetValue(avatar, out int oldSlot))
            {
                if (oldSlot >= 0 && oldSlot < Main.player.Length &&
                    ReferenceEquals(Main.player[oldSlot], avatar) &&
                    !AgentMultiplayerPolicy.IsReservedSlot(oldSlot) && (!replica || assigned == oldSlot))
                {
                    avatar.whoAmI = oldSlot;
                    avatar.active = true;
                    return true;
                }
                // Restore only if this exact avatar still owns the array entry.
                // A foreign replacement (including another mod) is never erased.
                ReleasePlayerSlot(avatar);
            }

            int freeSlot = replica ? assigned : FindUnusedPlayerSlot();
            if (freeSlot >= 0 && (freeSlot >= Main.player.Length ||
                AgentMultiplayerPolicy.IsReservedSlot(freeSlot) ||
                Main.player[freeSlot] == null || Main.player[freeSlot].active))
                freeSlot = -1;
            if (freeSlot < 0)
            {
                avatar.active = false;
                return false;
            }

            _rosterChanged = true;
            PlayerSlots[avatar] = freeSlot;
            OriginalSlots[avatar] = Main.player[freeSlot];
            PreviousWhoAmI.TryAdd(avatar, avatar.whoAmI);
            Main.player[freeSlot] = avatar;
            avatar.whoAmI = freeSlot;
            avatar.active = true;
            return true;
        }

        internal static Player GetOriginalSlot(AgentPlayerAvatar avatar) =>
            OriginalSlots.TryGetValue(avatar, out var original) ? original : null;

        private static int FindUnusedPlayerSlot()
        {
            if (Main.player == null)
                return -1;

            int limit = Math.Min(Main.maxPlayers, Main.player.Length);
            for (int slot = limit - 1; slot >= 0; slot--)
            {
                Player candidate = Main.player[slot];
                if (candidate != null && !candidate.active && !AgentMultiplayerPolicy.IsReservedSlot(slot))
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
                _rosterChanged = true;
            }

            OriginalSlots.Remove(avatar);
            avatar.active = false;
            avatar.dead = false;
            if (PreviousWhoAmI.Remove(avatar, out int previous))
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
            ServerSlots.Clear();
            SnapshotReader.Reset();
            _rosterChanged = false;
            _revision = 0;
        }

        internal static void SendAgentSnapshot(int toClient = -1)
        {
            if (Main.netMode != NetmodeID.Server) return;
            if (toClient >= 0 && !AgentMultiplayerPolicy.IsHuman(toClient)) return;
            if (toClient < 0 && !Netplay.HasClients) return;
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                WriteAgentRoster(writer);
            if (stream.Length > AgentSnapshotFrames.MaximumSize)
            {
                // Refuse a pathological third-party item payload rather than
                // overflowing a Terraria packet or allocating it on every client.
                return;
            }
            byte[] data = stream.ToArray();
            uint revision = ++_revision;
            for (int offset = 0; offset < data.Length; offset += AgentSnapshotFrames.FrameSize)
            {
                ModPacket packet = ModContent.GetInstance<global::OriaAI.OriaAI>().GetPacket();
                packet.Write(global::OriaAI.OriaAI.AgentSnapshotPacket);
                AgentSnapshotFrames.Write(packet, revision, data, offset);
                packet.Send(toClient);
            }
        }

        public static void ReceiveAgentSnapshot(BinaryReader reader)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient) return;
            byte[] roster = SnapshotReader.Read(reader);
            if (roster == null) return;
            using var stream = new MemoryStream(roster, false);
            using var payload = new BinaryReader(stream);
            ReadAgentRoster(payload);
        }

        private static void WriteAgentRoster(BinaryWriter writer)
        {
            writer.Write((byte)AgentsInternal.Count);
            foreach (AgentPlayerAvatar avatar in AgentsInternal)
            {
                writer.Write((short)(IsAvatarRegistered(avatar) ? avatar.whoAmI : -1));
                avatar.WriteAgentNetState(writer);
            }
        }

        private static void ReadAgentRoster(BinaryReader reader)
        {
            int count = reader.ReadByte();
            if (count > AgentPlayerManager.MaxAgents) throw new InvalidDataException("Agent roster limit exceeded");
            var receivedIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < count; i++)
            {
                int assigned = reader.ReadInt16();
                string id = reader.ReadString();
                if (string.IsNullOrWhiteSpace(id) || !receivedIds.Add(id) ||
                    assigned < -1 || assigned >= Main.maxPlayers)
                    throw new InvalidDataException("Invalid authoritative agent roster");

                AgentPlayerAvatar avatar = FindAgent(id);
                if (avatar == null)
                {
                    avatar = new AgentPlayerAvatar();
                    AgentsInternal.Add(avatar);
                }

                avatar.ReadAgentNetState(reader);
                if (!string.Equals(id, avatar.Brain.Character.Id, StringComparison.Ordinal))
                    throw new InvalidDataException("Agent identity changed inside snapshot");
                ServerSlots[avatar] = assigned;
            }

            for (int i = AgentsInternal.Count - 1; i >= 0; i--)
            {
                AgentPlayerAvatar avatar = AgentsInternal[i];
                if (receivedIds.Contains(avatar.Brain.Character.Id))
                    continue;

                ReleasePlayerSlot(avatar);
                ServerSlots.Remove(avatar);
                AgentsInternal.RemoveAt(i);
            }
            ReconcilePlayerSlots();
        }
    }
}