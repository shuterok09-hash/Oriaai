using System;
using System.IO;
using System.Text;
using System.Text.Json;
using OriaAI.Content.Systems;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI.Content.Agents
{
    /// <summary>
    /// Opt-in, bounded observer of actual world ticks. It never advances time, creates
    /// an agent, modifies progression, or writes to Terraria's save/world structures.
    /// </summary>
    public sealed class AgentCampaignProbe : ModSystem
    {
        private const int SampleEvery = 600;
        private const int MaxBudget = 5184000;
        private StreamWriter _trace;
        private int _budget, _ticks, _waitingTicks, _flags;
        private string _agentId;
        private string _status = "off";

        public override void PostWorldLoad()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient ||
                Environment.GetEnvironmentVariable("ORIAAI_GAMETEST") == "1") return;
            string path = Environment.GetEnvironmentVariable("ORIAAI_CAMPAIGN_TRACE");
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!Path.IsPathFullyQualified(path) ||
                !int.TryParse(Environment.GetEnvironmentVariable("ORIAAI_CAMPAIGN_TICKS"), out _budget) ||
                _budget < 60 || _budget > MaxBudget)
            {
                Console.WriteLine("ORIAAI_CAMPAIGN: requires a new absolute trace path and 60..5184000 ticks");
                return;
            }
            try
            {
                _trace = new StreamWriter(new FileStream(path, FileMode.CreateNew,
                    FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
                _agentId = null;
                _ticks = _waitingTicks = 0;
                _flags = ReadFlags();
                _status = "waiting_for_agent";
                Emit("world_loaded", null);
                if (_flags != 0 || AgentPlayerWorldSystem.AgentCount != 0)
                    Stop("ineligible_existing_progress_or_agents");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Close("trace_unavailable");
                Console.WriteLine("ORIAAI_CAMPAIGN: " + ex.Message);
            }
        }

        public override void PostUpdateEverything()
        {
            if (_trace == null) return;
            var agents = AgentPlayerWorldSystem.Agents;
            if (_agentId == null)
            {
                if (ReadFlags() != 0 || agents.Count > 1) { Stop("ineligible_start"); return; }
                if (agents.Count == 0)
                {
                    if (++_waitingTicks % SampleEvery == 0) Emit("waiting_for_agent", null);
                    if (_waitingTicks >= _budget) Stop("no_agent_within_budget");
                    return;
                }
                _agentId = agents[0].Brain.Character.Id;
                _status = "observing";
                Emit("agent_started", agents[0]);
            }
            if (agents.Count != 1 || agents[0].Brain.Character.Id != _agentId)
            {
                Stop("agent_changed_or_removed");
                return;
            }
            _ticks++;
            var agent = agents[0];
            int now = ReadFlags();
            if (now != _flags)
            {
                _flags = now;
                Emit("world_milestone_changed", agent);
            }
            if (NPC.downedMoonlord) { Stop("moon_lord_flag_observed", agent); return; }
            if (_ticks >= _budget) { Stop("tick_budget_exhausted", agent); return; }
            if (_ticks % SampleEvery == 0) Emit("checkpoint", agent);
        }

        // Stable trace format; bit order is documented alongside the JSONL protocol.
        private static int ReadFlags() =>
            (NPC.downedBoss1 ? 1 : 0) | (NPC.downedBoss2 ? 2 : 0) | (NPC.downedBoss3 ? 4 : 0) |
            (Main.hardMode ? 8 : 0) | (NPC.downedMechBoss1 ? 16 : 0) |
            (NPC.downedMechBoss2 ? 32 : 0) | (NPC.downedMechBoss3 ? 64 : 0) |
            (NPC.downedPlantBoss ? 128 : 0) | (NPC.downedGolemBoss ? 256 : 0) |
            (NPC.downedAncientCultist ? 512 : 0) | (NPC.downedTowerSolar ? 1024 : 0) |
            (NPC.downedTowerVortex ? 2048 : 0) | (NPC.downedTowerNebula ? 4096 : 0) |
            (NPC.downedTowerStardust ? 8192 : 0) | (NPC.downedMoonlord ? 16384 : 0);

        private void Emit(string eventName, AgentPlayerAvatar agent)
        {
            if (_trace == null) return;
            int humans = 0;
            for (int i = 0; i < Main.maxPlayers; i++)
                if (Main.player[i]?.active == true && !(Main.player[i] is AgentPlayerAvatar)) humans++;
            try
            {
                var brain = agent?.Brain;
                _trace.WriteLine(JsonSerializer.Serialize(new {
                    schema = 1, @event = eventName, status = _status,
                    utc = DateTime.UtcNow.ToString("O"), seed = Main.ActiveWorldFileData?.SeedText,
                    nativeWorldTick = Main.GameUpdateCount, observedTicks = _ticks, waitingTicks = _waitingTicks,
                    budget = _budget, worldFlags = _flags, humanPlayers = humans,
                    agentId = _agentId, life = brain?.Character.Life, stage = brain?.Character.ProgressionStage.ToString(),
                    activity = brain?.CurrentActivity, tileX = agent == null ? (int?)null : (int)(agent.Center.X / 16),
                    tileY = agent == null ? (int?)null : (int)(agent.Center.Y / 16),
                    items = brain?.InventoryItemCount, pickaxePower = brain?.PickaxePower,
                    regions = brain?.VisitedRegions, tilesMined = brain?.TilesMined, oreMined = brain?.OresMined
                }));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Close("trace_write_failed");
                Console.WriteLine("ORIAAI_CAMPAIGN: " + ex.Message);
            }
        }

        private void Stop(string reason, AgentPlayerAvatar agent = null)
        {
            if (_trace == null) return;
            _status = reason;
            Emit("end", agent);
            Close(reason);
        }

        private void Close(string reason)
        {
            try { _trace?.Dispose(); } catch (IOException) { }
            _trace = null;
            _status = reason;
        }

        public override void OnWorldUnload() => Stop("world_unloaded_before_completion");
        public override void Unload() => Stop("mod_unloaded_before_completion");
        internal string Summary => "OriaAI campaign observer: " + _status +
            "; actual entity-loop ticks with agent: " + _ticks + "/" + _budget +
            "; waiting ticks: " + _waitingTicks + "; world milestone flags: " + _flags;
    }

    public sealed class AgentCampaignStatusCommand : ModCommand
    {
        public override string Command => "oriaai-campaign";
        public override CommandType Type => CommandType.Console;
        public override string Description => "Report the optional campaign observer state; never starts or advances the game.";
        public override void Action(CommandCaller caller, string input, string[] args) =>
            caller.Reply(ModContent.GetInstance<AgentCampaignProbe>().Summary);
    }
}
