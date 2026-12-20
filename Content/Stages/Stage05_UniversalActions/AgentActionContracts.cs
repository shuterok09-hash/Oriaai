using Terraria;
using OriaAI.Content.Agents;

namespace OriaAI.Content.Stages.Stage05_UniversalActions
{
    public enum AgentActionStatus { Success, Unsupported, Rejected, Failed }

    /// <summary>Immutable target and agent-owned item context passed to an action handler.</summary>
    public sealed class AgentActionContext
    {
        internal AgentActionContext(AgentPlayerAvatar avatar, int inventorySlot, Item item, int targetX, int targetY)
        {
            Avatar = avatar;
            InventorySlot = inventorySlot;
            Item = item;
            TargetX = targetX;
            TargetY = targetY;
        }

        public AgentPlayerAvatar Avatar { get; }
        public Player Player => Avatar;
        public AgentCharacter Character => Avatar?.Brain?.Character;
        public Item Item { get; }
        public int InventorySlot { get; }
        public int TargetX { get; }
        public int TargetY { get; }
    }

    public sealed class AgentActionResult
    {
        public AgentActionStatus Status { get; }
        public string HandlerId { get; }
        public string Message { get; }
        public bool Succeeded => Status == AgentActionStatus.Success;

        private AgentActionResult(AgentActionStatus status, string handlerId, string message)
        {
            Status = status;
            HandlerId = handlerId ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public static AgentActionResult Success(string message = null) =>
            new AgentActionResult(AgentActionStatus.Success, string.Empty, message);
        public static AgentActionResult Unsupported(string message = null) =>
            new AgentActionResult(AgentActionStatus.Unsupported, string.Empty, message);
        public static AgentActionResult Rejected(string message) =>
            new AgentActionResult(AgentActionStatus.Rejected, string.Empty, message);
        public static AgentActionResult Failed(string message) =>
            new AgentActionResult(AgentActionStatus.Failed, string.Empty, message);

        internal AgentActionResult WithHandler(string handlerId) =>
            new AgentActionResult(Status, handlerId, Message);
    }

    /// <summary>
    /// Extension point for vanilla and mod-provided item actions. Implementations
    /// must mutate only the supplied agent state and authoritative world state.
    /// </summary>
    public interface IAgentItemActionHandler
    {
        string Id { get; }
        int Priority { get; }
        bool CanExecute(AgentActionContext context);
        AgentActionResult Execute(AgentActionContext context);
    }
}
