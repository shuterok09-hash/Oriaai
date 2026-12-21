using System;
using OriaAI.Content.Systems;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI.Content.Agents
{
    // Server authority owns the full journal. Normal network snapshots keep
    // carrying only the active plan; inspecting history does not change it.
    public sealed class AgentJournalCommand : ModCommand
    {
        public override string Command => "oriaai-journal";
        public override CommandType Type => CommandType.World | CommandType.Console;
        public override string Usage => "/oriaai-journal [agent name or ID]";
        public override string Description => "Show recent decisions and setbacks of a world agent.";
        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.gameMenu || Main.netMode == NetmodeID.MultiplayerClient) return;
            string filter = string.Join(" ", args);
            // Console commands can arrive on the input thread. Enumerate
            // roster/history on the game's main thread, like the smoke command.
            _ = Main.RunOnMainThread(() =>
            {
                bool found = false;
                foreach (var avatar in AgentPlayerWorldSystem.Agents)
                {
                    var brain = avatar.Brain;
                    if (filter.Length != 0 &&
                        !string.Equals(brain.Character.Name, filter, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(brain.Character.Id, filter, StringComparison.OrdinalIgnoreCase)) continue;
                    found = true;
                    caller.Reply(brain.Character.Name + " [" + brain.Character.Id + "]: " + brain.GoalPlanSummary);
                    if (filter.Length == 0) continue;
                    var entries = brain.DecisionJournal;
                    for (int i = Math.Max(0, entries.Count - 8); i < entries.Count; i++)
                        caller.Reply("  " + entries[i]);
                }
                if (!found) caller.Reply("No matching world agent.");
            });
        }
    }
}
