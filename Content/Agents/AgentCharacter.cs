using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Agents
{
    public enum AgentGoalType : byte
    {
        ExploreWorld,
        GatherResource,
        FindStructure,
        CraftUpgrade,
        PrepareForBoss,
        DefeatBoss,
        Recover
    }

    public enum AgentProgressionStage : byte
    {
        NewWorld,
        EarlyGame,
        PreHardmode,
        Hardmode,
        PostMechBosses,
        PostPlantera,
        PostGolem,
        Endgame
    }

    public struct AgentItemStack
    {
        public int ItemType;
        public int Stack;
        public byte Prefix;

        public AgentItemStack(int itemType, int stack, byte prefix = 0)
        {
            ItemType = itemType;
            Stack = stack;
            Prefix = prefix;
        }

        public bool IsEmpty => ItemType <= ItemID.None || Stack <= 0;
    }

    /// <summary>
    /// Persistent player-like state. This is deliberately separate from the
    /// NPC that currently renders and moves the agent in the Terraria world.
    /// </summary>
    public sealed class AgentCharacter
    {
        public const int InventorySlotCount = 50;
        public const int EquipmentSlotCount = 10;
        public const int MaximumStack = 9999;
        private const int SaveSchemaVersion = 1;

        private readonly AgentItemStack[] _inventory = new AgentItemStack[InventorySlotCount];
        private readonly AgentItemStack[] _equipment = new AgentItemStack[EquipmentSlotCount];
        private readonly HashSet<int> _knownTileTypes = new HashSet<int>();
        private readonly HashSet<int> _visitedRegions = new HashSet<int>();
        private readonly HashSet<int> _defeatedBossTypes = new HashSet<int>();

        public string Id { get; private set; }
        public string Name { get; set; }
        public int Life { get; set; }
        public int MaxLife { get; set; }
        public int Mana { get; set; }
        public int MaxMana { get; set; }
        public AgentGoalType CurrentGoal { get; private set; }
        public int GoalItemType { get; private set; }
        public int GoalWorldX { get; private set; }
        public int GoalWorldY { get; private set; }
        public AgentProgressionStage ProgressionStage { get; private set; }
        public int ResourcesCollected { get; private set; }
        public int ItemsCrafted { get; private set; }
        public int BossesDefeated => _defeatedBossTypes.Count;
        public int KnownTileTypeCount => _knownTileTypes.Count;
        public int VisitedRegionCount => _visitedRegions.Count;
        public IReadOnlyCollection<int> DefeatedBossTypes => _defeatedBossTypes;

        public AgentCharacter() : this(string.Empty, false)
        {
        }

        public AgentCharacter(string name) : this(name, true)
        {
        }

        private AgentCharacter(string name, bool createStarterInventory)
        {
            Id = Guid.NewGuid().ToString("N");
            Name = string.IsNullOrWhiteSpace(name) ? "Explorer" : name;
            Life = 100;
            MaxLife = 100;
            Mana = 20;
            MaxMana = 20;
            CurrentGoal = AgentGoalType.ExploreWorld;
            GoalItemType = ItemID.None;
            GoalWorldX = -1;
            GoalWorldY = -1;
            ProgressionStage = AgentProgressionStage.NewWorld;

            if (createStarterInventory)
            {
                AddStarterInventory();
                ResourcesCollected = 0;
            }
        }

        public AgentItemStack GetInventorySlot(int slot)
        {
            return slot >= 0 && slot < _inventory.Length ? _inventory[slot] : default;
        }

        public AgentItemStack GetEquipmentSlot(int slot)
        {
            return slot >= 0 && slot < _equipment.Length ? _equipment[slot] : default;
        }

        public int InventoryItemCount
        {
            get
            {
                int count = 0;
                foreach (AgentItemStack item in _inventory)
                    count += item.Stack;
                return count;
            }
        }

        public int UsedInventorySlots
        {
            get
            {
                int count = 0;
                foreach (AgentItemStack item in _inventory)
                {
                    if (!item.IsEmpty)
                        count++;
                }
                return count;
            }
        }

        public int BestPickaxeItemType
        {
            get
            {
                int bestType = ItemID.None;
                int bestPower = 0;

                foreach (AgentItemStack item in _inventory)
                {
                    if (item.IsEmpty)
                        continue;

                    int power = GetPickaxePower(item.ItemType);
                    if (power > bestPower)
                    {
                        bestPower = power;
                        bestType = item.ItemType;
                    }
                }

                return bestType;
            }
        }

        public int BestPickaxePower
        {
            get
            {
                int bestPower = 0;
                foreach (AgentItemStack item in _inventory)
                {
                    if (!item.IsEmpty)
                        bestPower = Math.Max(bestPower, GetPickaxePower(item.ItemType));
                }
                return bestPower;
            }
        }

        public string BestPickaxeName
        {
            get
            {
                int itemType = BestPickaxeItemType;
                return itemType > ItemID.None ? Lang.GetItemNameValue(itemType) : "No pickaxe";
            }
        }

        private void AddStarterInventory()
        {
            TryAddItem(ItemID.CopperPickaxe, 1);
            TryAddItem(ItemID.CopperAxe, 1);
            TryAddItem(ItemID.CopperShortsword, 1);
            TryAddItem(ItemID.Torch, 20);
            TryAddItem(ItemID.Wood, 30);
        }

        public int TryAddItem(int itemType, int amount, byte prefix = 0)
        {
            if (itemType <= ItemID.None || amount <= 0)
                return 0;

            int remaining = Math.Min(amount, InventorySlotCount * MaximumStack);
            int original = remaining;

            for (int i = 0; i < _inventory.Length && remaining > 0; i++)
            {
                AgentItemStack slot = _inventory[i];
                if (slot.IsEmpty || slot.ItemType != itemType || slot.Prefix != prefix || slot.Stack >= MaximumStack)
                    continue;

                int accepted = Math.Min(remaining, MaximumStack - slot.Stack);
                slot.Stack += accepted;
                _inventory[i] = slot;
                remaining -= accepted;
            }

            for (int i = 0; i < _inventory.Length && remaining > 0; i++)
            {
                if (!_inventory[i].IsEmpty)
                    continue;

                int accepted = Math.Min(remaining, MaximumStack);
                _inventory[i] = new AgentItemStack(itemType, accepted, prefix);
                remaining -= accepted;
            }

            int added = original - remaining;
            if (added > 0)
                ResourcesCollected += added;

            return added;
        }

        public int CountItem(int itemType)
        {
            int total = 0;
            foreach (AgentItemStack item in _inventory)
            {
                if (!item.IsEmpty && item.ItemType == itemType)
                    total += item.Stack;
            }
            return total;
        }

        public int RemoveItem(int itemType, int amount)
        {
            if (amount <= 0)
                return 0;

            int remaining = amount;
            for (int i = 0; i < _inventory.Length && remaining > 0; i++)
            {
                AgentItemStack slot = _inventory[i];
                if (slot.IsEmpty || slot.ItemType != itemType)
                    continue;

                int removed = Math.Min(remaining, slot.Stack);
                slot.Stack -= removed;
                remaining -= removed;
                if (slot.Stack <= 0)
                    slot = default;
                _inventory[i] = slot;
            }

            return amount - remaining;
        }

        public bool TryEquip(int equipmentSlot, int inventorySlot)
        {
            if (equipmentSlot < 0 || equipmentSlot >= _equipment.Length ||
                inventorySlot < 0 || inventorySlot >= _inventory.Length ||
                _inventory[inventorySlot].IsEmpty)
                return false;

            AgentItemStack swap = _equipment[equipmentSlot];
            _equipment[equipmentSlot] = _inventory[inventorySlot];
            _inventory[inventorySlot] = swap;
            return true;
        }

        public void SetGoal(AgentGoalType goal, int itemType = ItemID.None, int worldX = -1, int worldY = -1)
        {
            CurrentGoal = goal;
            GoalItemType = itemType;
            GoalWorldX = worldX;
            GoalWorldY = worldY;
        }

        public void SetProgressionStage(AgentProgressionStage stage)
        {
            if (stage > ProgressionStage)
                ProgressionStage = stage;
        }

        public void RecordCraftedItem(int amount = 1)
        {
            if (amount > 0)
                ItemsCrafted += amount;
        }

        public void RecordBossDefeated(int npcType)
        {
            if (npcType > 0)
                _defeatedBossTypes.Add(npcType);
        }

        public bool HasDefeatedBoss(int npcType)
        {
            return _defeatedBossTypes.Contains(npcType);
        }

        public bool RecordKnownTile(int tileType)
        {
            return tileType >= 0 && _knownTileTypes.Add(tileType);
        }

        public bool RecordVisitedRegion(int regionKey)
        {
            return regionKey >= 0 && _visitedRegions.Add(regionKey);
        }

        public bool HasVisitedRegion(int regionKey)
        {
            return _visitedRegions.Contains(regionKey);
        }

        public string GetGoalDescription()
        {
            switch (CurrentGoal)
            {
                case AgentGoalType.GatherResource:
                    return GoalItemType > ItemID.None
                        ? "Gather " + Lang.GetItemNameValue(GoalItemType)
                        : "Gather resources";
                case AgentGoalType.FindStructure: return "Find structure";
                case AgentGoalType.CraftUpgrade:
                    return GoalItemType > ItemID.None
                        ? "Craft " + Lang.GetItemNameValue(GoalItemType)
                        : "Craft an upgrade";
                case AgentGoalType.PrepareForBoss: return "Prepare for boss";
                case AgentGoalType.DefeatBoss: return "Defeat boss";
                case AgentGoalType.Recover: return "Recover";
                default: return "Explore world";
            }
        }

        public string GetInventorySummary(int maximumTypes = 4)
        {
            var summary = new System.Text.StringBuilder();
            int shown = 0;

            for (int i = 0; i < _inventory.Length && shown < maximumTypes; i++)
            {
                AgentItemStack slot = _inventory[i];
                if (slot.IsEmpty)
                    continue;

                bool alreadyShown = false;
                for (int j = 0; j < i; j++)
                {
                    if (_inventory[j].ItemType == slot.ItemType && _inventory[j].Stack > 0)
                    {
                        alreadyShown = true;
                        break;
                    }
                }

                if (alreadyShown)
                    continue;

                int total = CountItem(slot.ItemType);
                if (shown > 0)
                    summary.Append(", ");
                summary.Append(Lang.GetItemNameValue(slot.ItemType));
                summary.Append(" x");
                summary.Append(total);
                shown++;
            }

            if (shown == 0)
                return "empty";
            if (UsedInventorySlots > maximumTypes)
                summary.Append(", ...");
            return summary.ToString();
        }

        private static int GetPickaxePower(int itemType)
        {
            switch (itemType)
            {
                case ItemID.CopperPickaxe: return 35;
                case ItemID.TinPickaxe: return 35;
                case ItemID.IronPickaxe: return 40;
                case ItemID.LeadPickaxe: return 40;
                case ItemID.SilverPickaxe: return 45;
                case ItemID.TungstenPickaxe: return 50;
                case ItemID.GoldPickaxe: return 55;
                case ItemID.PlatinumPickaxe: return 59;
                case ItemID.NightmarePickaxe: return 65;
                case ItemID.DeathbringerPickaxe: return 70;
                case ItemID.MoltenPickaxe: return 100;
                case ItemID.CobaltPickaxe: return 100;
                case ItemID.PalladiumPickaxe: return 100;
                case ItemID.MythrilPickaxe: return 150;
                case ItemID.OrichalcumPickaxe: return 165;
                case ItemID.AdamantitePickaxe: return 180;
                case ItemID.TitaniumPickaxe: return 190;
                case ItemID.ChlorophytePickaxe: return 200;
                case ItemID.Picksaw: return 210;
                default: return 0;
            }
        }

        public TagCompound Save()
        {
            var inventory = new List<int>();
            for (int i = 0; i < _inventory.Length; i++)
            {
                AgentItemStack item = _inventory[i];
                if (item.IsEmpty)
                    continue;

                inventory.Add(i);
                inventory.Add(item.ItemType);
                inventory.Add(item.Stack);
                inventory.Add(item.Prefix);
            }

            var equipment = new List<int>();
            for (int i = 0; i < _equipment.Length; i++)
            {
                AgentItemStack item = _equipment[i];
                if (item.IsEmpty)
                    continue;

                equipment.Add(i);
                equipment.Add(item.ItemType);
                equipment.Add(item.Stack);
                equipment.Add(item.Prefix);
            }

            return new TagCompound
            {
                ["schemaVersion"] = SaveSchemaVersion,
                ["id"] = Id ?? string.Empty,
                ["name"] = Name ?? string.Empty,
                ["life"] = Life,
                ["maxLife"] = MaxLife,
                ["mana"] = Mana,
                ["maxMana"] = MaxMana,
                ["goal"] = (int)CurrentGoal,
                ["goalItem"] = GoalItemType,
                ["goalX"] = GoalWorldX,
                ["goalY"] = GoalWorldY,
                ["stage"] = (int)ProgressionStage,
                ["resourcesCollected"] = ResourcesCollected,
                ["itemsCrafted"] = ItemsCrafted,
                ["inventory"] = inventory,
                ["equipment"] = equipment,
                ["knownTiles"] = new List<int>(_knownTileTypes),
                ["visitedRegions"] = new List<int>(_visitedRegions),
                ["defeatedBosses"] = new List<int>(_defeatedBossTypes)
            };
        }

        public void Load(TagCompound tag)
        {
            if (tag == null)
                return;

            if (tag.ContainsKey("id") && !string.IsNullOrWhiteSpace(tag.GetString("id")))
                Id = tag.GetString("id");
            if (tag.ContainsKey("name"))
                Name = tag.GetString("name");

            Life = Math.Max(1, tag.ContainsKey("life") ? tag.GetInt("life") : 100);
            MaxLife = Math.Max(Life, tag.ContainsKey("maxLife") ? tag.GetInt("maxLife") : 100);
            Mana = Math.Max(0, tag.ContainsKey("mana") ? tag.GetInt("mana") : 20);
            MaxMana = Math.Max(Mana, tag.ContainsKey("maxMana") ? tag.GetInt("maxMana") : 20);
            CurrentGoal = (AgentGoalType)ClampEnum(tag.ContainsKey("goal") ? tag.GetInt("goal") : 0, 0, (int)AgentGoalType.Recover);
            GoalItemType = tag.ContainsKey("goalItem") ? Math.Max(0, tag.GetInt("goalItem")) : ItemID.None;
            GoalWorldX = tag.ContainsKey("goalX") ? tag.GetInt("goalX") : -1;
            GoalWorldY = tag.ContainsKey("goalY") ? tag.GetInt("goalY") : -1;
            ProgressionStage = (AgentProgressionStage)ClampEnum(tag.ContainsKey("stage") ? tag.GetInt("stage") : 0, 0, (int)AgentProgressionStage.Endgame);
            ResourcesCollected = Math.Max(0, tag.ContainsKey("resourcesCollected") ? tag.GetInt("resourcesCollected") : 0);
            ItemsCrafted = Math.Max(0, tag.ContainsKey("itemsCrafted") ? tag.GetInt("itemsCrafted") : 0);

            Array.Clear(_inventory, 0, _inventory.Length);
            Array.Clear(_equipment, 0, _equipment.Length);
            LoadSlots(tag, "inventory", _inventory);
            LoadSlots(tag, "equipment", _equipment);
            LoadIntSet(tag, "knownTiles", _knownTileTypes);
            LoadIntSet(tag, "visitedRegions", _visitedRegions);
            LoadIntSet(tag, "defeatedBosses", _defeatedBossTypes);

            if (string.IsNullOrWhiteSpace(Id))
                Id = Guid.NewGuid().ToString("N");
            if (string.IsNullOrWhiteSpace(Name))
                Name = "Explorer";
        }

        private static int ClampEnum(int value, int minimum, int maximum)
        {
            return Math.Max(minimum, Math.Min(maximum, value));
        }

        private static void LoadSlots(TagCompound tag, string key, AgentItemStack[] slots)
        {
            if (!tag.ContainsKey(key))
                return;

            IList<int> values = tag.GetList<int>(key);
            for (int i = 0; i + 3 < values.Count; i += 4)
            {
                int index = values[i];
                int itemType = values[i + 1];
                int stack = values[i + 2];
                byte prefix = (byte)ClampEnum(values[i + 3], 0, byte.MaxValue);

                if (index >= 0 && index < slots.Length && itemType > ItemID.None && stack > 0)
                    slots[index] = new AgentItemStack(itemType, Math.Min(MaximumStack, stack), prefix);
            }
        }

        private static void LoadIntSet(TagCompound tag, string key, HashSet<int> target)
        {
            target.Clear();
            if (!tag.ContainsKey(key))
                return;

            IList<int> values = tag.GetList<int>(key);
            foreach (int value in values)
            {
                if (value >= 0)
                    target.Add(value);
            }
        }

        public void WriteNetState(BinaryWriter writer)
        {
            writer.Write(Id ?? string.Empty);
            writer.Write(Name ?? string.Empty);
            writer.Write(Life);
            writer.Write(MaxLife);
            writer.Write(Mana);
            writer.Write(MaxMana);
            writer.Write((byte)CurrentGoal);
            writer.Write(GoalItemType);
            writer.Write(GoalWorldX);
            writer.Write(GoalWorldY);
            writer.Write((byte)ProgressionStage);
            writer.Write(ResourcesCollected);
            writer.Write(ItemsCrafted);
            WriteSlots(writer, _inventory);
            WriteSlots(writer, _equipment);
            WriteIntSet(writer, _knownTileTypes);
            WriteIntSet(writer, _visitedRegions);
            WriteIntSet(writer, _defeatedBossTypes);
        }

        public void ReadNetState(BinaryReader reader)
        {
            Id = reader.ReadString();
            Name = reader.ReadString();
            Life = Math.Max(1, reader.ReadInt32());
            MaxLife = Math.Max(Life, reader.ReadInt32());
            Mana = Math.Max(0, reader.ReadInt32());
            MaxMana = Math.Max(Mana, reader.ReadInt32());
            CurrentGoal = (AgentGoalType)ClampEnum(reader.ReadByte(), 0, (int)AgentGoalType.Recover);
            GoalItemType = Math.Max(0, reader.ReadInt32());
            GoalWorldX = reader.ReadInt32();
            GoalWorldY = reader.ReadInt32();
            ProgressionStage = (AgentProgressionStage)ClampEnum(reader.ReadByte(), 0, (int)AgentProgressionStage.Endgame);
            ResourcesCollected = Math.Max(0, reader.ReadInt32());
            ItemsCrafted = Math.Max(0, reader.ReadInt32());
            ReadSlots(reader, _inventory);
            ReadSlots(reader, _equipment);
            ReadIntSet(reader, _knownTileTypes);
            ReadIntSet(reader, _visitedRegions);
            ReadIntSet(reader, _defeatedBossTypes);
        }

        private static void WriteIntSet(BinaryWriter writer, HashSet<int> values)
        {
            int count = Math.Min(255, values.Count);
            writer.Write((byte)count);
            int written = 0;
            foreach (int value in values)
            {
                if (written >= count)
                    break;
                writer.Write(value);
                written++;
            }
        }

        private static void ReadIntSet(BinaryReader reader, HashSet<int> values)
        {
            values.Clear();
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
            {
                int value = reader.ReadInt32();
                if (value >= 0)
                    values.Add(value);
            }
        }

        private static void WriteSlots(BinaryWriter writer, AgentItemStack[] slots)
        {
            writer.Write((byte)slots.Length);
            foreach (AgentItemStack item in slots)
            {
                writer.Write(item.ItemType);
                writer.Write(item.Stack);
                writer.Write(item.Prefix);
            }
        }

        private static void ReadSlots(BinaryReader reader, AgentItemStack[] slots)
        {
            Array.Clear(slots, 0, slots.Length);
            int count = Math.Min(slots.Length, reader.ReadByte());
            for (int i = 0; i < count; i++)
            {
                int itemType = reader.ReadInt32();
                int stack = reader.ReadInt32();
                byte prefix = reader.ReadByte();

                if (itemType > ItemID.None && stack > 0)
                    slots[i] = new AgentItemStack(itemType, Math.Min(MaximumStack, stack), prefix);
            }
        }
    }
}