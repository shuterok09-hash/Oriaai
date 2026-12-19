using OriaAI.Content.Systems;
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
        private const string PauseTag = "oriaAIExplorersPaused";

        public override void ClearWorld()
        {
            WorldExplorerManager.SetPaused(false);
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (WorldExplorerManager.IsPaused)
                tag[PauseTag] = true;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            WorldExplorerManager.SetPaused(tag.ContainsKey(PauseTag) && tag.GetBool(PauseTag));
        }
    }
}