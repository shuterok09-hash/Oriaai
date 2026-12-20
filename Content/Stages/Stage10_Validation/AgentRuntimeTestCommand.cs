using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI.Content.Agents
{
    /// <summary>
    /// Starts OriaAI's in-game smoke tests from the dedicated-server console.
    /// </summary>
    public sealed class AgentRuntimeTestCommand : ModCommand
    {
        public override string Command => "oriaai-test";
        public override CommandType Type => CommandType.Console;
        public override string Description => "Runs OriaAI Player gameplay smoke tests on this dedicated server.";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode != NetmodeID.Server || Main.gameMenu)
            {
                caller.Reply("OriaAI gameplay tests require a loaded dedicated server world.");
                return;
            }

            AgentRuntimeTestSystem.StartFromConsole();
            caller.Reply("OriaAI gameplay smoke test started. Check the server log for ORIAAI_GAMETEST_PASS/FAIL lines.");
        }
    }
}
