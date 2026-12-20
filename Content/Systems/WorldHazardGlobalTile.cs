using Terraria;
using Terraria.ModLoader;
using OriaAI.Content.Systems;

namespace OriaAI.Content.Systems
{
    /// <summary>
    /// Remembers when a wired vanilla hazard receives a signal. This hook observes
    /// Terraria's authoritative wiring pass; it does not alter wiring or trap behavior.
    /// </summary>
    public sealed class WorldHazardGlobalTile : GlobalTile
    {
        public override void HitWire(int i, int j, int type)
        {
            WorldNavigationSystem.RecordWireHazardActivation(i, j, type);
        }
    }

    /// <summary>
    /// Dynamic hazard memory is world-local and must never leak across world loads.
    /// </summary>
    public sealed class WorldHazardMemorySystem : ModSystem
    {
        public override void OnWorldLoad()
        {
            WorldNavigationSystem.ClearHazardMemory();
        }

        public override void OnWorldUnload()
        {
            WorldNavigationSystem.ClearHazardMemory();
        }
    }
}
