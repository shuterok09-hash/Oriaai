using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using OriaAI.Content.Agents;

namespace OriaAI.Content.Stages.Stage05_UniversalActions
{
    /// <summary>
    /// Opens only ordinary vanilla closed doors. Modded doors, trapdoors,
    /// mechanisms and arbitrary ModTile interaction hooks are not invoked.
    /// </summary>
    public sealed class AgentVanillaDoorActionHandler : IAgentTileActionHandler
    {
        public string Id => "oriaai.vanilla.open-door";
        public int Priority => 120;

        public bool CanExecute(AgentTileActionContext context)
        {
            if (context == null || context.Player == null)
                return false;

            Tile tile = context.TargetTile;
            return tile.HasTile && tile.TileType == TileID.ClosedDoor;
        }

        public AgentTileActionResult Execute(AgentTileActionContext context)
        {
            if (!CanExecute(context))
                return AgentTileActionResult.Unsupported(
                    "This adapter opens only ordinary vanilla closed doors.");

            Player player = context.Player;
            int x = context.TargetX;
            int y = context.TargetY;
            if (!player.IsInTileInteractionRange(
                x, y, TileReachCheckSettings.Simple))
                return AgentTileActionResult.Rejected(
                    "The door is outside Terraria's interaction range.");

            ushort closedType = context.TargetTile.TileType;
            int direction = player.direction >= 0 ? 1 : -1;

            WorldGen.OpenDoor(x, y, direction);
            Tile opened = Framing.GetTileSafely(x, y);
            if (opened.HasTile && opened.TileType == closedType)
            {
                WorldGen.OpenDoor(x, y, -direction);
                opened = Framing.GetTileSafely(x, y);
            }

            if (opened.HasTile && opened.TileType == closedType)
                return AgentTileActionResult.Rejected(
                    "Terraria could not open this vanilla door.");

            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendTileSquare(-1, x, y, 4);

            return AgentTileActionResult.Success(
                0, "Opened vanilla door at " + x + "," + y + ".");
        }
    }
}
