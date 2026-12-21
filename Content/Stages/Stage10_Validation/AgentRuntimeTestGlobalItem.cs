using System;
using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Agents
{
    /// <summary>
    /// Test-only per-entity metadata used to verify non-combat GlobalItem
    /// persistence through the agent character and ItemIO save/network paths.
    /// </summary>
    public sealed class AgentRuntimeTestGlobalItem : GlobalItem
    {
        public int PersistenceMarker;
        public static bool ThrowOnSaveForTest;
        public static int ThrowOnSaveItemType = ItemID.None;
        public static int RejectAccessorySlotItemType = ItemID.None;
        public static int RejectAccessoryPairFirst = ItemID.None;
        public static int RejectAccessoryPairSecond = ItemID.None;
        public static bool RejectAccessoryPairOnlyInFirstDirection;
        public static bool EnableArmorSetBonusTest;

        public override bool InstancePerEntity => true;
        protected override bool CloneNewInstances => true;

        public override bool AppliesToEntity(Item entity, bool lateInstantiation)
        {
            return string.Equals(
                    Environment.GetEnvironmentVariable("ORIAAI_GAMETEST"),
                    "1",
                    StringComparison.Ordinal) &&
                entity != null &&
                (entity.type == ItemID.Mushroom ||
                 entity.type == ItemID.Goggles ||
                 entity.type == ItemID.RedDye ||
                 entity.type == ItemID.CompanionCube ||
                 entity.type == ItemID.LuckyHorseshoe ||
                 entity.type == ItemID.HermesBoots);
        }

        public override GlobalItem Clone(Item from, Item to)
        {
            var clone = (AgentRuntimeTestGlobalItem)MemberwiseClone();
            return clone;
        }

        public override string IsArmorSet(Item head, Item body, Item legs)
        {
            if (!EnableArmorSetBonusTest)
                return string.Empty;

            return head.type == ItemID.WoodHelmet &&
                body.type == ItemID.CopperChainmail &&
                legs.type == ItemID.WoodGreaves
                ? "OriaAI.Stage6.TestMixedArmorSet"
                : string.Empty;
        }

        public override bool CanEquipAccessory(Item item, Player player, int slot, bool modded)
        {
            return RejectAccessorySlotItemType != item.type;
        }

        public override bool CanAccessoryBeEquippedWith(
            Item equippedItem, Item incomingItem, Player player)
        {
            if (RejectAccessoryPairFirst <= ItemID.None ||
                RejectAccessoryPairSecond <= ItemID.None)
                return true;

            bool direct = equippedItem.type == RejectAccessoryPairFirst &&
                incomingItem.type == RejectAccessoryPairSecond;
            bool reverse = equippedItem.type == RejectAccessoryPairSecond &&
                incomingItem.type == RejectAccessoryPairFirst;
            return RejectAccessoryPairOnlyInFirstDirection
                ? !direct
                : !direct && !reverse;
        }

        public override void SaveData(Item item, TagCompound tag)
        {
            if (ThrowOnSaveForTest &&
                (ThrowOnSaveItemType <= ItemID.None || item.type == ThrowOnSaveItemType))
                throw new InvalidOperationException("Injected test-only GlobalItem SaveData failure.");

            if (PersistenceMarker != 0)
                tag["oriaAiTestPersistenceMarker"] = PersistenceMarker;
        }

        public override void LoadData(Item item, TagCompound tag)
        {
            PersistenceMarker = tag.ContainsKey("oriaAiTestPersistenceMarker")
                ? tag.GetInt("oriaAiTestPersistenceMarker")
                : 0;
        }

        public override void NetSend(Item item, BinaryWriter writer)
        {
            writer.Write(PersistenceMarker);
        }

        public override void NetReceive(Item item, BinaryReader reader)
        {
            PersistenceMarker = reader.ReadInt32();
        }
    }
}
