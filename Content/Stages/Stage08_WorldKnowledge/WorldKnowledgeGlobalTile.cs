using Terraria;
using Terraria.ModLoader;
using OriaAI.Content.Systems;

namespace OriaAI.Content.Knowledge
{
    /// <summary>
    /// Marks affected map regions for re-indexing when the world changes.
    /// </summary>
    public sealed class WorldKnowledgeGlobalTile : GlobalTile
    {
        public override void KillTile(int i, int j, int type, ref bool fail, ref bool effectOnly, ref bool noItem)
        {
            if (!fail && !effectOnly)
                WorldKnowledgeSystem.MarkTileDirty(i, j);
        }

        public override void PlaceInWorld(int i, int j, int type, Item item)
        {
            WorldKnowledgeSystem.MarkTileDirty(i, j);
        }
    }
}