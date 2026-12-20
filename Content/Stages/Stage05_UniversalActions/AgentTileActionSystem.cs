using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using OriaAI.Content.Agents;

namespace OriaAI.Content.Stages.Stage05_UniversalActions
{
    /// <summary>
    /// Server-authoritative dispatch for explicit agent tile interactions.
    /// Generic ModTile.RightClick methods are never invoked by this registry.
    /// </summary>
    public static class AgentTileActionSystem
    {
        private static readonly List<IAgentTileActionHandler> Handlers =
            new List<IAgentTileActionHandler>();

        public static int HandlerCount => Handlers.Count;

        public static bool RegisterHandler(IAgentTileActionHandler handler)
        {
            if (handler == null || string.IsNullOrWhiteSpace(handler.Id))
                return false;
            for (int i = 0; i < Handlers.Count; i++)
                if (string.Equals(Handlers[i].Id, handler.Id, StringComparison.Ordinal))
                    return false;

            Handlers.Add(handler);
            Handlers.Sort((left, right) =>
            {
                int priority = right.Priority.CompareTo(left.Priority);
                return priority != 0 ? priority :
                    string.Compare(left.Id, right.Id, StringComparison.Ordinal);
            });
            return true;
        }

        public static bool UnregisterHandler(string handlerId)
        {
            if (string.IsNullOrWhiteSpace(handlerId))
                return false;
            int index = Handlers.FindIndex(handler =>
                string.Equals(handler.Id, handlerId, StringComparison.Ordinal));
            if (index < 0)
                return false;
            Handlers.RemoveAt(index);
            return true;
        }

        public static AgentTileActionResult TryExecute(
            AgentPlayerAvatar avatar, int targetX, int targetY)
        {
            if (avatar == null || !avatar.active || avatar.dead || avatar.ghost ||
                avatar.Brain?.Character == null)
                return AgentTileActionResult.Rejected("The agent Player is not active.");
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return AgentTileActionResult.Rejected(
                    "Tile actions must be dispatched by the server or single-player host.");
            if (targetX < 2 || targetY < 2 ||
                targetX >= Main.maxTilesX - 2 || targetY >= Main.maxTilesY - 2)
                return AgentTileActionResult.Rejected("The target is outside world bounds.");

            var context = new AgentTileActionContext(avatar, targetX, targetY);
            IAgentTileActionHandler[] snapshot = Handlers.ToArray();
            foreach (IAgentTileActionHandler handler in snapshot)
            {
                try
                {
                    if (handler == null || !handler.CanExecute(context))
                        continue;

                    AgentTileActionResult result = handler.Execute(context);
                    if (result == null)
                        return AgentTileActionResult.Failed(
                            "Tile handler '" + handler.Id + "' returned no result.")
                            .WithHandler(handler.Id);
                    if (result.Status == AgentTileActionStatus.Unsupported)
                        continue;
                    return result.WithHandler(handler.Id);
                }
                catch (Exception exception)
                {
                    return AgentTileActionResult.Failed(
                        handler.Id + ": " + exception.GetType().Name + " — " + exception.Message)
                        .WithHandler(handler.Id);
                }
            }

            return AgentTileActionResult.Unsupported(
                "No registered tile handler supports this target.");
        }

        internal static void ClearHandlers() => Handlers.Clear();

        internal static void RegisterBuiltInHandlers()
        {
            // Preserve registrations from other mods regardless of mod load order.
            UnregisterHandler("oriaai.vanilla.loot-chest");
            UnregisterHandler("oriaai.vanilla.open-door");
            RegisterHandler(new AgentVanillaDoorActionHandler());
            RegisterHandler(new AgentVanillaChestLootHandler());
        }
    }

    public sealed class AgentTileActionRegistrySystem : ModSystem
    {
        public override void OnModLoad() => AgentTileActionSystem.RegisterBuiltInHandlers();
        public override void Unload() => AgentTileActionSystem.ClearHandlers();
    }
}
