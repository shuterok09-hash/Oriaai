using System;
using OriaAI.Content.Agents;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI.Content.Stages.Stage05_UniversalActions
{
    /// <summary>
    /// Uses consumables whose only effect is a positive timed buff.
    /// Healing items and debuffs stay with their dedicated survival systems.
    /// </summary>
    public sealed class AgentPositiveBuffConsumableHandler : IAgentItemActionHandler
    {
        public string Id => "oriaai.vanilla.use-positive-buff-consumable";
        public int Priority => 80;

        public bool CanExecute(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return false;

            Item item = context.Item;
            int buffType = item.buffType;
            return buffType > 0 &&
                item.buffTime >= 60 &&
                item.healLife <= 0 &&
                item.healMana <= 0 &&
                buffType < Main.debuff.Length &&
                !Main.debuff[buffType] &&
                Array.IndexOf(context.Player.buffType, buffType) < 0 &&
                ItemLoader.CanUseItem(item, context.Player);
        }

        public AgentActionResult Execute(AgentActionContext context)
        {
            if (!AgentPlacementHelper.IsValidContext(context))
                return AgentActionResult.Rejected(
                    "The positive-buff consumable is no longer available.");

            if (!CanExecute(context))
                return AgentActionResult.Unsupported(
                    "This adapter accepts only unused positive-buff consumables.");

            Item item = context.Item;
            Player player = context.Player;
            int buffType = item.buffType;
            int buffTime = item.buffTime;

            if (ItemLoader.UseItem(item, player) == false)
                return AgentActionResult.Rejected(
                    "Terraria or a mod rejected the consumable use.");

            if (Array.IndexOf(player.buffType, buffType) < 0)
                player.AddBuff(buffType, buffTime, quiet: true);

            if (ItemLoader.ConsumeItem(item, player))
            {
                ItemLoader.OnConsumeItem(item, player);
                item.stack--;
                if (item.stack <= 0)
                    item.TurnToAir();
            }

            context.Avatar.CaptureCharacterState(context.Character);
            return AgentActionResult.Success("Applied a positive buff.");
        }
    }
}
