using Terraria.GameInput;
using Terraria.ModLoader;
using OriaAI.UI;

namespace OriaAI.Common.Players
{
    /// <summary>
    /// The manager is opened with a configurable keybind instead of chat commands.
    /// </summary>
    public sealed class OriaAIPlayer : ModPlayer
    {
        public override void OnEnterWorld()
        {
            if (Player.whoAmI == Terraria.Main.myPlayer)
                global::OriaAI.OriaAI.RequestPauseState();
        }

        public override void ProcessTriggers(TriggersSet triggersSet)
        {
            if (global::OriaAI.OriaAI.OpenManagerKeybind?.JustPressed == true)
                ModContent.GetInstance<AgentManagerUISystem>().Toggle();
        }
    }
}
