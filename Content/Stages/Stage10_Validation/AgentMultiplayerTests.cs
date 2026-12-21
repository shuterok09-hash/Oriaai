using System;
using System.IO;
using Microsoft.Xna.Framework;
using OriaAI.Content.Systems;
using Terraria;
using Terraria.ModLoader;
using Terraria.ID;

namespace OriaAI.Content.Agents
{
    internal static class AgentMultiplayerTests
    {
        internal static void Run(AgentPlayerAvatar subject, Action<bool, string> check)
        {
            check(!AgentMultiplayerPolicy.HasAuthority(false, false) &&
                AgentMultiplayerPolicy.HasAuthority(false, true) &&
                AgentMultiplayerPolicy.HasAuthority(true, false),
                "Stage 9 host-only default and opt-in shared management");
            check(!AgentMultiplayerPolicy.Accept(subject.whoAmI, false) &&
                !AgentMultiplayerPolicy.Accept(-1, true) && !AgentMultiplayerPolicy.Accept(Main.maxPlayers, false),
                "Stage 9 roster members and non-player senders cannot issue manager commands");
            check(AgentMultiplayerPolicy.IsReservedSlot(0) &&
                !AgentMultiplayerPolicy.IsReservedSlot(subject.whoAmI) &&
                subject.whoAmI >= Main.maxNetPlayers,
                "Stage 9 agent slots leave the configured human join range free");

            var joiner = new AgentPlayerAvatar();
            joiner.InitializeCharacter("stage9 replica fixture", subject.position);
            var expected = joiner.Brain.Character;
            expected.Life = 37; expected.MaxLife = 140; expected.EffectiveMaxLife = 173;
            expected.Mana = 11; expected.MaxMana = 60; expected.EffectiveMaxMana = 85;
            using var state = new MemoryStream();
            using (var writer = new BinaryWriter(state, System.Text.Encoding.UTF8, true))
                expected.WriteNetState(writer);
            state.Position = 0;
            var remote = new AgentCharacter();
            using (var reader = new BinaryReader(state, System.Text.Encoding.UTF8, true))
                remote.ReadNetState(reader);
            check(remote.Id == expected.Id && remote.Life == 37 && remote.MaxLife == 140 &&
                remote.EffectiveMaxLife == 173 && remote.Mana == 11 && remote.MaxMana == 60 &&
                remote.EffectiveMaxMana == 85 && state.Position == state.Length,
                "Stage 9 late-join character preserves unequal current/base/effective vitals");

            // Two independent client decoders on the actual transport frame layout.
            byte[] data = new byte[AgentSnapshotFrames.FrameSize * 3 + 17];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 13);
            var first = new AgentSnapshotFrames.Receiver(); var second = new AgentSnapshotFrames.Receiver();
            byte[] gotA = null, gotB = null;
            for (int offset = 0; offset < data.Length; offset += AgentSnapshotFrames.FrameSize)
            {
                gotA = Feed(first, data, 17, offset); gotB = Feed(second, data, 17, offset);
                if (offset + AgentSnapshotFrames.FrameSize < data.Length)
                    check(gotA == null && gotB == null, "Stage 9 incomplete snapshot is not published");
            }
            check(gotA != null && gotB != null && data.AsSpan().SequenceEqual(gotA) &&
                data.AsSpan().SequenceEqual(gotB), "Stage 9 two replica receivers reconstruct roster larger than one ModPacket");
            Feed(first, data, 18, 0);
            check(Feed(first, data, 19, AgentSnapshotFrames.FrameSize) == null &&
                Feed(first, data, 18, AgentSnapshotFrames.FrameSize * 2) == null,
                "Stage 9 mixed revisions and missing frames never publish partial state");

            // Install a temporary, distinct occupant in this fixture's slot. The
            // reconciler may move only the agent, never the active other Player.
            if (AgentPlayerWorldSystem.RegisterAgent(joiner))
            {
                int oldSlot = joiner.whoAmI;
                var occupant = new Player { whoAmI = oldSlot, active = true };
                Player original = AgentPlayerWorldSystem.GetOriginalSlot(joiner);
                try
                {
                    Main.player[oldSlot] = occupant;
                    AgentPlayerWorldSystem.EnsurePlayerSlot(joiner);
                    check(ReferenceEquals(Main.player[oldSlot], occupant) &&
                        joiner.whoAmI != oldSlot && ReferenceEquals(Main.player[joiner.whoAmI], joiner),
                        "Stage 9 foreign occupant survives and agent relocates into a distinct slot");
                }
                finally
                {
                    AgentPlayerWorldSystem.RemoveAgent(joiner);
                    if (ReferenceEquals(Main.player[oldSlot], occupant)) Main.player[oldSlot] = original;
                }
            }
            else check(false, "Stage 9 fixture registered");

            var drop = new Item(ItemID.Wood, 1) { active = true, position = subject.position };
            drop.playerIndexTheItemIsReservedFor = Main.maxPlayers;
            check(AgentLootSystem.CanCollectWorldDrop(drop),
                "Stage 9 agents are not mistaken for humans competing for their own drops");
            drop.playerIndexTheItemIsReservedFor = 0;
            check(!AgentLootSystem.CanCollectWorldDrop(drop), "Stage 9 reserved human drops remain untouched");
        }

        private static byte[] Feed(AgentSnapshotFrames.Receiver receiver, byte[] payload, uint revision, int offset)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                AgentSnapshotFrames.Write(writer, revision, payload, offset);
            stream.Position = 0;
            using var reader = new BinaryReader(stream);
            return receiver.Read(reader);
        }
    }
}
