using Terraria;
using Terraria.ID;
using OriaAI.Content.Agents;

namespace OriaAI.Content.Stages.Stage05_UniversalActions
{
    /// <summary>
    /// Evaluates whether an agent can use a recipe station at its current position.
    /// Player.AdjTiles is Terraria's canonical path and includes vanilla adjacency,
    /// ModTile.AdjTiles aliases, Player.AdjTile overrides and normal crafting range.
    /// </summary>
    public static class AgentVanillaCraftingStationInteractionHandler
    {
        private static bool TryRefreshAdjacency(AgentPlayerAvatar avatar, out bool[] adjacentTiles)
        {
            adjacentTiles = null;
            if (avatar == null || !avatar.active || avatar.dead || avatar.ghost ||
                Main.netMode == NetmodeID.MultiplayerClient)
                return false;

            adjacentTiles = avatar.adjTile;
            if (adjacentTiles == null || adjacentTiles.Length == 0)
                return false;

            // Do not approximate the station radius with a hand-written tile scan.
            avatar.AdjTiles();
            return true;
        }

        public static bool HasAnyRequiredStation(
            AgentPlayerAvatar avatar, int[] requiredTileTypes)
        {
            if (requiredTileTypes == null || requiredTileTypes.Length == 0 ||
                !TryRefreshAdjacency(avatar, out bool[] adjacentTiles))
                return false;

            foreach (int stationType in requiredTileTypes)
            {
                if (stationType < 0 || stationType >= adjacentTiles.Length)
                    continue;
                if (adjacentTiles[stationType])
                    return true;
            }

            return false;
        }

        public static bool HasAnyRequiredStation(
            AgentPlayerAvatar avatar, ushort[] requiredTileTypes)
        {
            if (requiredTileTypes == null || requiredTileTypes.Length == 0 ||
                !TryRefreshAdjacency(avatar, out bool[] adjacentTiles))
                return false;

            foreach (ushort stationType in requiredTileTypes)
            {
                if (stationType >= adjacentTiles.Length)
                    continue;
                if (adjacentTiles[stationType])
                    return true;
            }

            return false;
        }
    }
}
