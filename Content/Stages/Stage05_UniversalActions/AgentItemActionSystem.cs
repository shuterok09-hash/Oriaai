using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using OriaAI.Content.Agents;

namespace OriaAI.Content.Stages.Stage05_UniversalActions
{
    /// <summary>
    /// Priority-ordered, server-authoritative dispatch for agent-owned item actions.
    /// New item behaviors are adapters, not branches added to the main AgentBrain.
    /// </summary>
    public static class AgentItemActionSystem
    {
        private static readonly List<IAgentItemActionHandler> Handlers =
            new List<IAgentItemActionHandler>();

        public static int HandlerCount => Handlers.Count;

        public static bool RegisterHandler(IAgentItemActionHandler handler)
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
            if (string.IsNullOrWhiteSpace(handlerId)) return false;
            int index = Handlers.FindIndex(h =>
                string.Equals(h.Id, handlerId, StringComparison.Ordinal));
            if (index < 0) return false;
            Handlers.RemoveAt(index);
            return true;
        }

        public static AgentActionResult TryExecute(
            AgentPlayerAvatar avatar, int inventorySlot, int targetX, int targetY)
        {
            if (avatar == null || !avatar.active)
                return AgentActionResult.Rejected("The agent Player is not active.");
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return AgentActionResult.Rejected("Item actions must run on the server or in single-player.");
            if (inventorySlot < 0 || inventorySlot >= AgentCharacter.InventorySlotCount ||
                avatar.inventory == null || inventorySlot >= avatar.inventory.Length)
                return AgentActionResult.Rejected("The requested slot is outside the agent inventory.");

            Item item = avatar.inventory[inventorySlot];
            if (item == null || item.IsAir || item.stack <= 0)
                return AgentActionResult.Rejected("The requested inventory slot is empty.");

            var context = new AgentActionContext(avatar, inventorySlot, item, targetX, targetY);
            IAgentItemActionHandler[] snapshot = Handlers.ToArray();
            foreach (IAgentItemActionHandler handler in snapshot)
            {
                try
                {
                    if (handler == null || !handler.CanExecute(context)) continue;
                    AgentActionResult result = handler.Execute(context);
                    if (result == null)
                        return AgentActionResult.Failed(
                            "Action handler '" + handler.Id + "' returned no result.").WithHandler(handler.Id);
                    if (result.Status == AgentActionStatus.Unsupported) continue;
                    return result.WithHandler(handler.Id);
                }
                catch (Exception exception)
                {
                    return AgentActionResult.Failed(
                        handler.Id + ": " + exception.GetType().Name + " — " + exception.Message)
                        .WithHandler(handler.Id);
                }
            }

            return AgentActionResult.Unsupported("No registered handler supports this item and target.");
        }

        internal static void ClearHandlers() => Handlers.Clear();

        internal static void RegisterBuiltInHandlers()
        {
            // Another mod may register its adapter before this ModSystem is loaded.
            // Replace only our own built-ins so third-party handlers survive regardless
            // of mod load order. Each external mod unregisters its own stable IDs.
            UnregisterHandler("oriaai.vanilla.place-crafting-station");
            UnregisterHandler("oriaai.vanilla.place-torch");
            UnregisterHandler("oriaai.vanilla.place-furniture");
            UnregisterHandler("oriaai.vanilla.place-platform");
            UnregisterHandler("oriaai.vanilla.place-solid-block");
            UnregisterHandler("oriaai.vanilla.place-wall");
            UnregisterHandler("oriaai.vanilla.use-positive-buff-consumable");
            RegisterHandler(new AgentVanillaCraftingStationPlacementHandler());
            RegisterHandler(new AgentVanillaTorchPlacementHandler());
            RegisterHandler(new AgentVanillaFurniturePlacementHandler());
            RegisterHandler(new AgentVanillaPlatformPlacementHandler());
            RegisterHandler(new AgentSolidBlockPlacementHandler());
            RegisterHandler(new AgentWallPlacementHandler());
            RegisterHandler(new AgentPositiveBuffConsumableHandler());
        }
    }

    /// <summary>Resets static adapters and registers built-in handlers for each mod load.</summary>
    public sealed class AgentItemActionRegistrySystem : ModSystem
    {
        public override void OnModLoad() => AgentItemActionSystem.RegisterBuiltInHandlers();
        public override void Unload() => AgentItemActionSystem.ClearHandlers();
    }
}
