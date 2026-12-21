using System.IO;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Systems
{
    /// <summary>
    /// Stores world-level OriaAI settings alongside the Terraria world save.
    /// Per-agent character data is saved by each agent independently.
    /// </summary>
    public sealed class OriaAIWorldSystem : ModSystem
    {
        private const string SharedTag = "oriaAIMultiplayerSharedControl";
        private const string PauseTag = "oriaAIAgentsPaused";
        private const string LegacyPauseTag = "oriaAIExplorersPaused";

        public override void ClearWorld()
        {
            AgentMultiplayerPolicy.Reset();
            AgentPlayerManager.SetPaused(false);
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (AgentMultiplayerPolicy.SharedControl) tag[SharedTag] = true;
            if (AgentPlayerManager.IsPaused)
                tag[PauseTag] = true;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            AgentMultiplayerPolicy.SharedControl = tag.ContainsKey(SharedTag) && tag.GetBool(SharedTag);
            AgentPlayerManager.SetPaused(tag.ContainsKey(PauseTag)
                ? tag.GetBool(PauseTag)
                : tag.ContainsKey(LegacyPauseTag) && tag.GetBool(LegacyPauseTag));
        }
    }
}