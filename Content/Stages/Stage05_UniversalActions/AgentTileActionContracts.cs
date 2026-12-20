using Terraria;
using OriaAI.Content.Agents;

namespace OriaAI.Content.Stages.Stage05_UniversalActions
{
    public enum AgentTileActionStatus { Success, Unsupported, Rejected, Failed }

    /// <summary>
    /// Read-only location context for explicit server-authoritative tile interactions.
    /// This deliberately does not invoke ModTile.RightClick or emulate a mouse cursor.
    /// </summary>
    public sealed class AgentTileActionContext
    {
        internal AgentTileActionContext(AgentPlayerAvatar avatar, int targetX, int targetY)
        {
            Avatar = avatar;
            TargetX = targetX;
            TargetY = targetY;
        }

        public AgentPlayerAvatar Avatar { get; }
        public Player Player => Avatar;
        public AgentCharacter Character => Avatar?.Brain?.Character;
        public int TargetX { get; }
        public int TargetY { get; }
        public Tile TargetTile => Framing.GetTileSafely(TargetX, TargetY);
    }

    public sealed class AgentTileActionResult
    {
        public AgentTileActionStatus Status { get; }
        public string HandlerId { get; }
        public string Message { get; }
        public int ItemsTransferred { get; }
        public bool Succeeded => Status == AgentTileActionStatus.Success;

        private AgentTileActionResult(
            AgentTileActionStatus status, string handlerId, string message, int itemsTransferred)
        {
            Status = status;
            HandlerId = handlerId ?? string.Empty;
            Message = message ?? string.Empty;
            ItemsTransferred = System.Math.Max(0, itemsTransferred);
        }

        public static AgentTileActionResult Success(
            int itemsTransferred = 0, string message = null) =>
            new AgentTileActionResult(
                AgentTileActionStatus.Success, string.Empty, message, itemsTransferred);

        public static AgentTileActionResult Unsupported(string message = null) =>
            new AgentTileActionResult(
                AgentTileActionStatus.Unsupported, string.Empty, message, 0);

        public static AgentTileActionResult Rejected(string message) =>
            new AgentTileActionResult(
                AgentTileActionStatus.Rejected, string.Empty, message, 0);

        public static AgentTileActionResult Failed(string message) =>
            new AgentTileActionResult(
                AgentTileActionStatus.Failed, string.Empty, message, 0);

        internal AgentTileActionResult WithHandler(string handlerId) =>
            new AgentTileActionResult(Status, handlerId, Message, ItemsTransferred);
    }

    /// <summary>
    /// Extension point for reviewed tile and tile-entity interactions. Implementations
    /// validate their own footprint, reach, permissions, lock state and network sync.
    /// </summary>
    public interface IAgentTileActionHandler
    {
        string Id { get; }
        int Priority { get; }
        bool CanExecute(AgentTileActionContext context);
        AgentTileActionResult Execute(AgentTileActionContext context);
    }
}
