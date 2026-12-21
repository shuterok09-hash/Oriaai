using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI.Content.Systems
{
    // Console-only: remote clients cannot relax the world's access policy.
    public sealed class AgentControlCommand : ModCommand
    {
        public override string Command => "oriaai-control";
        public override CommandType Type => CommandType.Console;
        public override string Description => "Show or change agent management access; pause, resume, clear, or spawn agents.";
        public override string Usage => "oriaai-control <status|host|shared|pause|resume|clear|spawn PLAYER_SLOT COUNT>";
        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode != NetmodeID.Server || Main.gameMenu) { caller.Reply("Load a world first."); return; }
            _ = Main.RunOnMainThread(() =>
            {
                if (args.Length == 1)
                {
                    switch (args[0].ToLowerInvariant())
                    {
                        case "status":
                            caller.Reply($"Agents: {AgentPlayerManager.Count}; paused: {AgentPlayerManager.IsPaused}; shared: {AgentMultiplayerPolicy.SharedControl}");
                            return;
                        case "host": AgentMultiplayerPolicy.SharedControl = false; break;
                        case "shared": AgentMultiplayerPolicy.SharedControl = true; break;
                        case "pause": AgentPlayerManager.SetPaused(true); break;
                        case "resume": AgentPlayerManager.SetPaused(false); break;
                        case "clear": AgentPlayerManager.Clear(null); break;
                        default: caller.Reply(Usage); return;
                    }
                    NetMessage.SendData(MessageID.WorldData);
                    caller.Reply("OriaAI: " + args[0]);
                }
                else if (args.Length == 3 && args[0] == "spawn" &&
                    int.TryParse(args[1], out int slot) && AgentMultiplayerPolicy.IsHuman(slot) &&
                    int.TryParse(args[2], out int count) && count >= 1 && count <= AgentPlayerManager.MaxAgents)
                    caller.Reply("Agents created: " + AgentPlayerManager.Spawn(Main.player[slot], count));
                else caller.Reply(Usage);
            });
        }
    }
}
