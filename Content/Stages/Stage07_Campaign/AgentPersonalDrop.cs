using OriaAI.Content.Agents;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI.Content.Stages.Stage07_Campaign
{
    // Equipment outside a chest/player's inventory can be claimed only when a
    // real NPC dropped it and only a single agent participated in that kill.
    public sealed class AgentPersonalDrop : GlobalItem
    {
        public override bool InstancePerEntity => true;
        private string _claim;
        public override bool AppliesToEntity(Item item, bool lateInstantiation) =>
            lateInstantiation && item != null && (item.damage > 0 || item.ammo > 0 || item.useAmmo > 0);
        public override void OnSpawn(Item item,IEntitySource source)
        {
            _claim = null;
            if (Main.netMode == NetmodeID.MultiplayerClient || source is not EntitySource_Loot loot ||
                loot.Entity is not NPC npc || npc.playerInteraction == null) return;
            for (int i=0; i<npc.playerInteraction.Length && i<Main.maxPlayers; i++)
            {
                if (!npc.playerInteraction[i]) continue;
                if (Main.player[i] is not AgentPlayerAvatar a || !a.active || _claim != null)
                { _claim = null; return; }
                _claim = a.Brain.Character.Id;
            }
        }
        internal static bool BelongsTo(Item item, AgentPlayerAvatar owner) =>
            owner != null && item.TryGetGlobalItem(out AgentPersonalDrop drop) &&
                drop._claim != null && drop._claim == owner.Brain.Character.Id;
    }
}
